<#
  Offline compile proof for artifacts\melee\p1\p1.diff (Windows PowerShell 5.1).

  NO UNITY. It reads LIVE's generated repo-root *.csproj files as templates, rewrites their Compile
  items so every P1 target resolves to tools\offline-melee\p1\src, and builds with the .NET SDK
  against the read-only snapshot A:\Zombera\tools\offline-world\compile\refs.

  Fixed additionally compiles the WT P0 melee files, the WT shared Skills files and WH's
  Core\Random\*.cs + Core\Skills\SkillProgressionCurve.cs into their owning assemblies (Core vs
  Zombera.Gameplay, from LIVE's asmdefs).

  Each label is built in dependency order:
      baseline -- LIVE as-is (the diff's pre-image), so pre-existing errors are visible
      fixed    -- LIVE + P1 sources + the WT/WH prerequisites

  Usage:
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-melee\compile\Build-Melee.ps1
      ... -SkipBaseline
      ... -SkipAI
      ... -Downstream   (also build every LIVE assembly whose asmdef consumes Core/Gameplay/AI)

  Exit codes: 0 = zero NEW errors, 1 = new errors, 2 = harness failure.
#>
[CmdletBinding()]
param(
    [switch]$SkipBaseline,
    [switch]$SkipAI,
    [switch]$Downstream,
    [ValidateSet('p1', 'p2')]
    [string]$Stage = 'p1',
    [string]$EditorScript = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$CompileRoot = $PSScriptRoot
$LabRoot = Split-Path -Parent $CompileRoot
$WtRoot = (Resolve-Path (Join-Path $CompileRoot '..\..\..')).Path
$LiveRoot = 'A:\Zombera'
$P1Src = Join-Path $LabRoot 'p1\src'
$P2Src = Join-Path $LabRoot 'p2\src'
$P1Diff = Join-Path $WtRoot 'artifacts\melee\p1\p1.diff'
$StageDiff = Join-Path $WtRoot ('artifacts\melee\' + $Stage + '\' + $Stage + '.diff')
$RefsDir = Join-Path $LiveRoot 'tools\offline-world\compile\refs'
$WhRoot = 'A:\Zombera\.claude\worktrees\peaceful-raman-1460ce'
$GenDir = Join-Path $CompileRoot 'gen'
$OverlayDir = Join-Path $CompileRoot ('overlay\' + $Stage)
$OutRoot = Join-Path $CompileRoot ('out\' + $Stage)
$DiffPath = $StageDiff
# -EditorScript compiles ONE run_script source into a dedicated editor-assembly overlay against the
# patched runtime DLLs and LIVE's real Unity install references. It is not a product-tree file.
$EditorScriptPath = if ($EditorScript) { (Resolve-Path $EditorScript).Path } else { $null }
# Editor-script checks keep their summary under artifacts\melee\slot (the slot-prep write scope).
$ArtifactDir = if ($EditorScriptPath) { Join-Path $WtRoot 'artifacts\melee\slot\compile' } else { Join-Path $WtRoot ('artifacts\melee\' + $Stage) }

$script:MsbuildNs = 'http://schemas.microsoft.com/developer/msbuild/2003'
$script:Warnings = New-Object System.Collections.Generic.List[string]

function Write-HarnessWarning {
    param([string]$Message)
    $script:Warnings.Add($Message)
    Write-Host ('WARN  ' + $Message)
}

function Normalize-Relative {
    param([string]$Path)
    return ($Path -replace '/', '\').Trim()
}

function Convert-ToRelative {
    param([string]$Path)
    if ($Path.StartsWith($P2Src, [System.StringComparison]::OrdinalIgnoreCase)) {
        return 'p2\src\' + $Path.Substring($P2Src.Length).TrimStart('\', '/')
    }
    if ($Path.StartsWith($P1Src, [System.StringComparison]::OrdinalIgnoreCase)) {
        return 'p1\src\' + $Path.Substring($P1Src.Length).TrimStart('\', '/')
    }
    if ($Path.StartsWith($WtRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $Path.Substring($WtRoot.Length).TrimStart('\', '/')
    }
    if ($Path.StartsWith($LiveRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $Path.Substring($LiveRoot.Length).TrimStart('\', '/')
    }
    if ($Path.StartsWith($WhRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        return 'WH\' + $Path.Substring($WhRoot.Length).TrimStart('\', '/')
    }
    return $Path
}

# --- inputs -----------------------------------------------------------------

function Get-DiffTargets {
    param([string]$Path)
    if (-not (Test-Path $Path)) { throw "diff not found: $Path" }
    $targets = @()
    foreach ($line in Get-Content $Path) {
        if ($line -match '^\+\+\+ b/(.+\.cs)$') {
            $relative = Normalize-Relative $Matches[1]
            if ($targets -notcontains $relative) { $targets += $relative }
        }
    }
    return $targets
}

function Get-StageTargets {
    $targets = @(Get-DiffTargets $P1Diff)
    if ($Stage -ne 'p2') { return $targets }
    foreach ($relative in @(Get-DiffTargets $DiffPath)) {
        if ($targets -notcontains $relative) { $targets += $relative }
    }
    return $targets
}

# Source map: P2 wins for a leaf it owns, otherwise P1; LIVE is the template for the rest.
function Get-StageSources {
    $map = @{}
    foreach ($root in @($P1Src, $(if ($Stage -eq 'p2') { $P2Src } else { $null }))) {
        if (-not $root -or -not (Test-Path $root)) { continue }
        foreach ($file in Get-ChildItem $root -Recurse -File -Filter *.cs) {
            $map[$file.Name] = $file.FullName
        }
    }
    return $map
}

# A nearer asmdef owns its folder. LIVE is the authority even for the WT/WH additions.
function Get-AssemblyForPath {
    param([string]$RelativePath)

    $dir = Split-Path (Join-Path $LiveRoot $RelativePath) -Parent
    while ($dir -and $dir.StartsWith($LiveRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        $asmdef = Get-ChildItem $dir -Filter *.asmdef -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($asmdef) { return (Get-Content $asmdef.FullName -Raw | ConvertFrom-Json).name }
        $parent = Split-Path $dir -Parent
        if ($parent -eq $dir) { break }
        $dir = $parent
    }
    return 'Assembly-CSharp'
}

function New-AdditionalFile {
    param([string]$Path, [string]$RelativePath, [string]$Source)
    if (-not (Test-Path $Path)) { throw "Prerequisite source missing: $Path" }
    return [pscustomobject]@{
        Path = (Resolve-Path $Path).Path
        Relative = Normalize-Relative $RelativePath
        Assembly = Get-AssemblyForPath (Normalize-Relative $RelativePath)
        Source = $Source
    }
}

function Get-AdditionalFiles {
    $files = @()

    $p0Dir = Join-Path $WtRoot 'Assets\01_Game\05_Combat\Core\Melee'
    foreach ($file in Get-ChildItem $p0Dir -Filter *.cs -File) {
        # MeleeWeaponDefaults is a P1 target, delivered from p1\src; do not add it twice.
        if ($file.Name -eq 'MeleeWeaponDefaults.cs') { continue }
        $files += New-AdditionalFile $file.FullName ('Assets/01_Game/05_Combat/Core/Melee/' + $file.Name) 'WT P0'
    }

    foreach ($leaf in @('SkillXpCost.cs', 'TargetXpFalloff.cs')) {
        $path = Join-Path $WtRoot ('Assets\01_Game\00_Framework\Core\Skills\' + $leaf)
        $files += New-AdditionalFile $path ('Assets/01_Game/00_Framework/Core/Skills/' + $leaf) 'WT shared Skills'
    }

    foreach ($file in Get-ChildItem (Join-Path $WhRoot 'Assets\01_Game\00_Framework\Core\Random') -Filter *.cs -File) {
        $files += New-AdditionalFile $file.FullName ('Assets/01_Game/00_Framework/Core/Random/' + $file.Name) 'WH Core'
    }

    $curve = Join-Path $WhRoot 'Assets\01_Game\00_Framework\Core\Skills\SkillProgressionCurve.cs'
    $files += New-AdditionalFile $curve 'Assets/01_Game/00_Framework/Core/Skills/SkillProgressionCurve.cs' 'WH Core'

    return $files
}

# --- project graph ----------------------------------------------------------

$script:Specs = @(
    [pscustomobject]@{ Name = 'Zombera.Core'; Dependencies = @() }
    [pscustomobject]@{ Name = 'Zombera.Gameplay'; Dependencies = @('Zombera.Core', 'UMA_Core') }
    [pscustomobject]@{ Name = 'Zombera.AI'; Dependencies = @('Zombera.Core', 'Zombera.Gameplay', 'UMA_Core') }
)
if ($EditorScriptPath) {
    # The template supplies UnityEditor/UnityEngine references; every Compile item is removed so only
    # the single run_script source is checked.
    $script:Specs += [pscustomobject]@{ Name = 'OfflineMeleeEditorProbe'; Dependencies = @('Zombera.Core', 'Zombera.Gameplay'); Probe = $true }
}

function Get-ProjectTemplate {
    param([string]$Name, [string]$Flavour)
    $suffix = ''
    if ($Flavour -eq 'player') { $suffix = '.Player' }
    $path = Join-Path $LiveRoot ($Name + $suffix + '.csproj')
    if (Test-Path $path) { return $path }
    return $null
}

# --- overlay project --------------------------------------------------------

function Set-ProjectProperty {
    param($Doc, $Ns, [string]$Name, [string]$Value)

    $nodes = @($Doc.SelectNodes("//m:PropertyGroup/m:$Name", $Ns))
    if ($nodes.Count -gt 0) {
        foreach ($node in $nodes) { $node.InnerText = $Value }
        return
    }
    $group = $Doc.SelectSingleNode('//m:PropertyGroup', $Ns)
    if (-not $group) { throw "Template has no PropertyGroup to hold $Name." }
    $element = $Doc.CreateElement($Name, $script:MsbuildNs)
    $element.InnerText = $Value
    [void]$group.AppendChild($element)
}

function Set-ReferenceHint {
    param($Doc, $Ns, [string]$Name, [string]$HintPath)

    $existing = $Doc.SelectSingleNode("//m:Reference[@Include='$Name']", $Ns)
    if (-not $existing) {
        $group = $Doc.SelectSingleNode('//m:ItemGroup', $Ns)
        if (-not $group) { throw 'Template has no ItemGroup for references.' }
        $existing = $Doc.CreateElement('Reference', $script:MsbuildNs)
        $existing.SetAttribute('Include', $Name)
        [void]$group.AppendChild($existing)
    }
    $hp = $existing.SelectSingleNode('m:HintPath', $Ns)
    if (-not $hp) {
        $hp = $Doc.CreateElement('HintPath', $script:MsbuildNs)
        [void]$existing.AppendChild($hp)
    }
    $hp.InnerText = $HintPath
    $private = $existing.SelectSingleNode('m:Private', $Ns)
    if (-not $private) {
        $private = $Doc.CreateElement('Private', $script:MsbuildNs)
        [void]$existing.AppendChild($private)
    }
    $private.InnerText = 'False'
}

function New-OverlayProject {
    param(
        [pscustomobject]$Spec,
        [string]$Label,
        [string]$Flavour,
        [string[]]$ChangedFiles,
        [hashtable]$ChangedByName,
        [object[]]$AdditionalFiles,
        [hashtable]$BuiltDlls,
        [hashtable]$RefIndex,
        [string]$EditorScriptFile
    )

    $isProbe = ($Spec.PSObject.Properties['Probe'] -ne $null) -and $Spec.Probe
    $template = Get-ProjectTemplate $Spec.Name $Flavour
    if (-not $template -and $isProbe) { $template = Join-Path $LiveRoot 'Zombera.Editor.csproj' }
    if (-not $template) { return $null }

    $suffix = ''
    if ($Flavour -eq 'player') { $suffix = '.Player' }
    $projectName = $Spec.Name + $suffix
    $overlayProjectDir = Join-Path (Join-Path $OverlayDir $Label) $projectName
    $genProjectDir = Join-Path (Join-Path $GenDir $Label) $projectName
    New-Item -ItemType Directory -Force -Path $overlayProjectDir | Out-Null
    New-Item -ItemType Directory -Force -Path $genProjectDir | Out-Null

    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.Load($template)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)

    Set-ProjectProperty $doc $ns 'AssemblyName' $Spec.Name
    Set-ProjectProperty $doc $ns 'TargetFrameworkVersion' 'v4.6.1'
    Set-ProjectProperty $doc $ns 'TargetFrameworkRootPath' $script:NetFrameworkRoot
    Set-ProjectProperty $doc $ns 'OutputPath' ((Join-Path $genProjectDir 'bin').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'IntermediateOutputPath' ((Join-Path $genProjectDir 'obj').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'BaseIntermediateOutputPath' ((Join-Path $genProjectDir 'obj').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'TreatWarningsAsErrors' 'False'
    Set-ProjectProperty $doc $ns 'LangVersion' 'latest'

    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    if ($isProbe) {
        # Only the run_script source compiles; the template is a reference map, not a source list.
        foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) { [void]$node.ParentNode.RemoveChild($node) }
    }

    $dependencyNames = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $nameNode = $node.SelectSingleNode('m:Name', $ns)
        if ($nameNode) { $dependencyNames += $nameNode.InnerText }
        else { $dependencyNames += [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include')) }
        [void]$node.ParentNode.RemoveChild($node)
    }

    foreach ($referenceNode in @($doc.SelectNodes('//m:Reference', $ns))) {
        $private = $referenceNode.SelectSingleNode('m:Private', $ns)
        if (-not $private) {
            $private = $doc.CreateElement('Private', $script:MsbuildNs)
            [void]$referenceNode.AppendChild($private)
        }
        $private.InnerText = 'False'

        $hp = $referenceNode.SelectSingleNode('m:HintPath', $ns)
        if ($hp) {
            $hint = $hp.InnerText
            if ($hint.IndexOf('\Library\ScriptAssemblies\', [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $leaf = [System.IO.Path]::GetFileName($hint)
                if ($RefIndex.ContainsKey($leaf)) { $hp.InnerText = $RefIndex[$leaf] }
                else { Write-HarnessWarning "Snapshot has no '$leaf' (referenced by $projectName)." }
            }
        }
    }

    foreach ($dependency in $dependencyNames) {
        if ($dependency -eq $projectName) { continue }
        $lookup = $dependency
        if ($Flavour -eq 'player' -and $lookup.EndsWith('.Player', [System.StringComparison]::OrdinalIgnoreCase)) {
            $lookup = $lookup.Substring(0, $lookup.Length - '.Player'.Length)
        }
        if ($lookup -eq $Spec.Name) { continue }

        $hint = $null
        $builtKey = "$Flavour|$lookup"
        if ($BuiltDlls.ContainsKey($builtKey)) { $hint = $BuiltDlls[$builtKey] }
        elseif ($RefIndex.ContainsKey($lookup + '.dll')) { $hint = $RefIndex[$lookup + '.dll'] }
        if ($hint) { Set-ReferenceHint $doc $ns $lookup $hint }
        else { Write-HarnessWarning "No DLL for dependency '$dependency' (target $projectName)." }
    }

    if ($isProbe) {
        # PlayTestHarness + SceneDirtiness live in Zombera.Editor; reference the read-only snapshot.
        if ($RefIndex.ContainsKey('Zombera.Editor.dll')) { Set-ReferenceHint $doc $ns 'Zombera.Editor' $RefIndex['Zombera.Editor.dll'] }
        else { Write-HarnessWarning "Snapshot has no Zombera.Editor.dll; the editor probe cannot see PlayTestHarness." }
    }

    $changedSet = @{}
    foreach ($relative in $ChangedFiles) { $changedSet[$relative.ToLowerInvariant()] = $true }

    $seen = @{}
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) {
        $include = Normalize-Relative $node.GetAttribute('Include')
        $leaf = Split-Path $include -Leaf
        $absolute = $null

        if ($Label -eq 'fixed' -and $changedSet.ContainsKey($include.ToLowerInvariant()) -and $ChangedByName.ContainsKey($leaf)) {
            $absolute = $ChangedByName[$leaf]
        }
        elseif (-not [System.IO.Path]::IsPathRooted($include)) {
            $absolute = Join-Path $LiveRoot $include
        }
        else {
            $absolute = $include
        }

        $node.SetAttribute('Include', $absolute)
        $seen[$absolute.ToLowerInvariant()] = $true
    }

    if ($Label -eq 'fixed') {
        $additions = @()
        if ($isProbe) {
            if (-not $EditorScriptFile) { throw 'The editor probe spec needs -EditorScript.' }
            $additions += $EditorScriptFile
        }
        else {
            foreach ($relative in $ChangedFiles) {
                $leaf = Split-Path $relative -Leaf
                if (-not $ChangedByName.ContainsKey($leaf)) { continue }
                $source = $ChangedByName[$leaf]
                if ($seen.ContainsKey($source.ToLowerInvariant())) { continue }
                if ((Get-AssemblyForPath $relative) -ne $Spec.Name) { continue }
                $additions += $source
                $seen[$source.ToLowerInvariant()] = $true
            }

            foreach ($additional in $AdditionalFiles) {
                if ($additional.Assembly -ne $Spec.Name) { continue }
                if ($seen.ContainsKey($additional.Path.ToLowerInvariant())) { continue }
                $additions += $additional.Path
                $seen[$additional.Path.ToLowerInvariant()] = $true
            }
        }

        if ($additions.Count -gt 0) {
            $group = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
            foreach ($source in $additions) {
                $compile = $doc.CreateElement('Compile', $script:MsbuildNs)
                $compile.SetAttribute('Include', $source)
                [void]$group.AppendChild($compile)
            }
            $importNode = $doc.SelectSingleNode('//m:Import', $ns)
            if ($importNode) { [void]$doc.DocumentElement.InsertBefore($group, $importNode) }
            else { [void]$doc.DocumentElement.AppendChild($group) }
        }
    }

    if (-not $doc.SelectSingleNode('//m:Import[contains(@Project, "Microsoft.CSharp.targets")]', $ns)) {
        throw "Template $template has no Microsoft.CSharp.targets import."
    }

    $projectPath = Join-Path $overlayProjectDir ($projectName + '.csproj')
    $doc.Save($projectPath)
    return [pscustomobject]@{
        Path = $projectPath
        ProjectName = $projectName
        OutputDir = (Join-Path $genProjectDir 'bin')
    }
}

# --- build + diagnostics ----------------------------------------------------

function Read-Diagnostics {
    param([string]$LogPath)

    $errors = @()
    $warnings = @()
    if (-not (Test-Path $LogPath)) { return @{ Errors = $errors; Warnings = $warnings } }

    $pattern = '^(?<file>.*?)\((?<line>\d+),(?<col>\d+)\):\s+(?<kind>error|warning)\s+(?<code>[A-Z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    $bare = '^(?<file>[^()]+?)\s*:\s*(?<kind>error|warning)\s+(?<code>[A-Za-z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    $seen = @{}
    foreach ($line in Get-Content $LogPath) {
        $match = [regex]::Match($line, $pattern)
        if (-not $match.Success) { $match = [regex]::Match($line, $bare) }
        if (-not $match.Success) { continue }

        $code = $match.Groups['code'].Value
        $kind = $match.Groups['kind'].Value
        if ($kind -eq 'warning' -and $code.StartsWith('MSB', [System.StringComparison]::OrdinalIgnoreCase)) { continue }

        $lineNumber = 0
        $lineGroup = $match.Groups['line']
        if ($null -ne $lineGroup -and $lineGroup.Success) { $lineNumber = [int]$lineGroup.Value }

        $entry = [pscustomobject]@{
            Code    = $code
            File    = Convert-ToRelative $match.Groups['file'].Value.Trim()
            Line    = $lineNumber
            Message = $match.Groups['message'].Value.Trim()
        }
        $key = "$($entry.Code)|$($entry.File)|$($entry.Line)|$($entry.Message)"
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        if ($kind -eq 'error') { $errors += $entry } else { $warnings += $entry }
    }
    return @{ Errors = $errors; Warnings = $warnings }
}

function Write-DiagnosticFile {
    param([string]$Path, $Items)
    if ($Items.Count -eq 0) { [System.IO.File]::WriteAllText($Path, '', (New-Object System.Text.UTF8Encoding($false))); return }
    $lines = $Items | ForEach-Object { "$($_.File):$($_.Line) $($_.Code): $($_.Message)" }
    [System.IO.File]::WriteAllText($Path, (($lines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
}

function Invoke-AssemblyBuild {
    param(
        [pscustomobject]$Spec,
        [string]$Label,
        [string]$Flavour,
        [string[]]$ChangedFiles,
        [hashtable]$ChangedByName,
        [object[]]$AdditionalFiles,
        [hashtable]$BuiltDlls,
        [hashtable]$RefIndex,
        [string]$EditorScriptFile
    )

    $outDir = Join-Path $OutRoot $Label
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    $overlay = New-OverlayProject $Spec $Label $Flavour $ChangedFiles $ChangedByName $AdditionalFiles $BuiltDlls $RefIndex $EditorScriptFile
    if (-not $overlay) {
        return [pscustomobject]@{
            Name = $Spec.Name; Flavour = $Flavour; Label = $Label; Skipped = $true; Ok = $true
            ErrorCount = 0; Warnings = @(); Errors = @(); Log = $null; Seconds = 0.0
        }
    }

    $suffix = ''
    if ($Flavour -eq 'player') { $suffix = '.Player' }
    $logPath = Join-Path $outDir ($Spec.Name + $suffix + '.log')
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $output = & dotnet build $overlay.Path -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $buildExit = $LASTEXITCODE
    $watch.Stop()
    $output | Set-Content -Path $logPath -Encoding UTF8

    $diag = Read-Diagnostics $logPath
    Write-DiagnosticFile (Join-Path $outDir ($Spec.Name + $suffix + '.errors.txt')) $diag.Errors
    Write-DiagnosticFile (Join-Path $outDir ($Spec.Name + $suffix + '.warnings.txt')) $diag.Warnings

    $dllPath = Join-Path $overlay.OutputDir ($Spec.Name + '.dll')
    if ($buildExit -eq 0 -and (Test-Path $dllPath)) { $BuiltDlls["$Flavour|$($Spec.Name)"] = $dllPath }

    return [pscustomobject]@{
        Name = $Spec.Name; Flavour = $Flavour; Label = $Label; Skipped = $false
        Ok = ($buildExit -eq 0); ErrorCount = $diag.Errors.Count; Errors = $diag.Errors; Warnings = $diag.Warnings
        Log = $logPath; Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1)
    }
}

function Write-BuildLine {
    param($Result)
    $name = $Result.Name
    if ($Result.Flavour -eq 'player') { $name = $name + ' (player)' }
    if ($Result.Skipped) { Write-Host ("{0,-8} {1,-34} n/a (no template)" -f $Result.Label.ToUpper(), $name); return }
    if ($Result.Ok) { Write-Host ("{0,-8} {1,-34} OK ({2:N1}s)" -f $Result.Label.ToUpper(), $name, $Result.Seconds) }
    else { Write-Host ("{0,-8} {1,-34} FAIL ({2} error(s), {3:N1}s)" -f $Result.Label.ToUpper(), $name, $Result.ErrorCount, $Result.Seconds) }
}

# --- main -------------------------------------------------------------------

if ($Downstream) { . (Join-Path $CompileRoot 'Build-Melee.Downstream.ps1') }

$exitCode = 2
$targetRows = @()
$runStartedAt = Get-Date

try {
    if (-not (Test-Path $RefsDir)) {
        throw "Reference snapshot missing: $RefsDir (owned by tools\offline-world\compile; do not create it here)."
    }
    if (-not (Test-Path $P1Src)) { throw "P1 source tree missing: $P1Src" }

    $script:NetFrameworkRoot = $null
    $candidates = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.netframework.referenceassemblies.net461') -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending
    foreach ($candidate in $candidates) {
        $buildDir = Join-Path $candidate.FullName 'build'
        if (Test-Path (Join-Path $buildDir '.NETFramework\v4.6.1\mscorlib.dll')) {
            $script:NetFrameworkRoot = (Resolve-Path $buildDir).Path.TrimEnd('\') + '\'
            break
        }
    }
    if (-not $script:NetFrameworkRoot) { throw 'net461 reference assemblies not found in the NuGet cache.' }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK not found on PATH.' }

    $refIndex = @{}
    foreach ($dll in Get-ChildItem $RefsDir -Filter *.dll -File) { $refIndex[$dll.Name] = $dll.FullName }

    # -Downstream: discover the consumers of Core/Gameplay/AI once, then build them per label below.
    $downstreamSpecs = @()
    $downstreamResults = @{}
    $downstreamRows = @()
    $downstreamNewTotal = 0
    if ($Downstream) {
        $downstreamSpecs = @(Get-DownstreamSpecs)
        $testSpecs = @($downstreamSpecs | Where-Object { $_.IsTest })
        $gapSpecs = @($downstreamSpecs | Where-Object { -not $_.TemplatePath })
        Write-Host ("downstream assemblies: {0} (test {1}, NO TEMPLATE {2})" -f $downstreamSpecs.Count, $testSpecs.Count, $gapSpecs.Count)
        foreach ($spec in $downstreamSpecs) {
            $flavourText = $(if ($spec.TemplatePath) { @($spec.Flavours) -join '+' } else { 'NO TEMPLATE' })
            Write-Host ("  {0,-34} {1,-8} {2}" -f $spec.Name, $spec.Kind, $flavourText)
        }
        Write-Host ''
    }

    $changedFiles = Get-StageTargets
    if ($changedFiles.Count -eq 0) { throw "diff contains no .cs targets: $DiffPath" }
    $changedByName = Get-StageSources
    foreach ($relative in $changedFiles) {
        $leaf = Split-Path $relative -Leaf
        if (-not $changedByName.ContainsKey($leaf)) { throw "stage source is missing $relative" }
    }

    $additionalFiles = @(Get-AdditionalFiles)
    $specs = @($script:Specs)
    if ($SkipAI) { $specs = @($specs | Where-Object { $_.Name -ne 'Zombera.AI' }) }

    Write-Host ("changed files: {0}" -f $changedFiles.Count)
    foreach ($relative in $changedFiles) { Write-Host ("  {0}  -> {1}" -f $relative, (Get-AssemblyForPath $relative)) }
    Write-Host ("additional prerequisites: {0}" -f $additionalFiles.Count)
    foreach ($additional in $additionalFiles) { Write-Host ("  {0}  -> {1}" -f $additional.Relative, $additional.Assembly) }
    Write-Host ''

    if (Test-Path $GenDir) { Remove-Item -Recurse -Force $GenDir }
    if (Test-Path $OverlayDir) { Remove-Item -Recurse -Force $OverlayDir }
    if (Test-Path $OutRoot) { Remove-Item -Recurse -Force $OutRoot }
    New-Item -ItemType Directory -Force -Path $GenDir | Out-Null
    New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null

    $labels = @()
    if (-not $SkipBaseline) { $labels += 'baseline' }
    $labels += 'fixed'

    $results = @{}
    foreach ($label in $labels) {
        $builtDlls = @{}
        foreach ($spec in $specs) {
            if (($spec.PSObject.Properties['Probe'] -ne $null) -and $spec.Probe -and $label -eq 'baseline') { continue }
            $flavours = @('editor')
            if ($spec.Name -in @('Zombera.Core', 'Zombera.Gameplay')) { $flavours += 'player' }
            foreach ($flavour in $flavours) {
                if ($flavour -eq 'player' -and -not (Get-ProjectTemplate $spec.Name $flavour)) { continue }
                $result = Invoke-AssemblyBuild $spec $label $flavour $changedFiles $changedByName $additionalFiles $builtDlls $refIndex $EditorScriptPath
                $results["$label|$($spec.Name)|$flavour"] = $result
                Write-BuildLine $result
            }
        }
        if ($Downstream -and $downstreamSpecs.Count -gt 0) {
            Invoke-DownstreamBuilds $label $downstreamSpecs $changedFiles $changedByName $additionalFiles $builtDlls $refIndex $EditorScriptPath $downstreamResults
        }
        Write-Host ''
    }

    if ($Downstream -and $downstreamSpecs.Count -gt 0) {
        $downstreamRows = @(Compare-DownstreamResults $downstreamSpecs $downstreamResults)
        foreach ($row in $downstreamRows) { $downstreamNewTotal += $row.NewErrorCount }
        Write-Host ('=== DOWNSTREAM ({0} assemblies, {1} test) ===' -f $downstreamRows.Count, @($downstreamRows | Where-Object { $_.IsTest }).Count)
        foreach ($row in $downstreamRows) {
            Write-Host ("{0,-34} baseline {1,-11}, fixed {2,-11}, new errors {3}" -f $row.Name, $row.Baseline, $row.Fixed, $row.New)
        }
        Write-Host ''
    }

    $baselineErrorKeys = @{}
    $baselineWarningKeys = @{}
    foreach ($key in $results.Keys) {
        if (-not $key.StartsWith('baseline|')) { continue }
        foreach ($errorItem in $results[$key].Errors) {
            $baselineErrorKeys["$($errorItem.Code)|$($errorItem.Message)"] = $true
        }
        foreach ($warning in $results[$key].Warnings) {
            $baselineWarningKeys["$($warning.Code)|$($warning.Message)"] = $true
        }
    }

    $newErrorTotal = 0
    $preExistingErrorTotal = 0
    $newWarningTotal = 0
    $infraFailure = $false
    if ($Downstream) {
        foreach ($spec in $downstreamSpecs) {
            foreach ($flavour in @($spec.Flavours)) {
                $fixedResult = $downstreamResults["fixed|$($spec.Name)|$flavour"]
                if ($fixedResult -and -not $fixedResult.Ok -and $fixedResult.ErrorCount -eq 0) { $infraFailure = $true }
            }
        }
    }

    Write-Host '=== RESULTS ==='
    foreach ($spec in $specs) {
        $flavours = @('editor')
        if ($spec.Name -in @('Zombera.Core', 'Zombera.Gameplay')) { $flavours += 'player' }
        foreach ($flavour in $flavours) {
            $fixedKey = "fixed|$($spec.Name)|$flavour"
            if (-not $results.ContainsKey($fixedKey)) { continue }
            $fixed = $results[$fixedKey]
            $baseline = $null
            if ($results.ContainsKey("baseline|$($spec.Name)|$flavour")) { $baseline = $results["baseline|$($spec.Name)|$flavour"] }

            $newErrors = @()
            $preExistingErrors = @()
            foreach ($errorItem in $fixed.Errors) {
                $errorKey = "$($errorItem.Code)|$($errorItem.Message)"
                if ($baselineErrorKeys.ContainsKey($errorKey)) { $preExistingErrors += $errorItem }
                else { $newErrors += $errorItem }
            }

            $newWarnings = @()
            foreach ($warning in $fixed.Warnings) {
                $warningKey = "$($warning.Code)|$($warning.Message)"
                if (-not $baselineWarningKeys.ContainsKey($warningKey)) { $newWarnings += $warning }
            }

            $newErrorTotal += $newErrors.Count
            $preExistingErrorTotal += $preExistingErrors.Count
            $newWarningTotal += $newWarnings.Count
            if (-not $fixed.Ok -and $fixed.ErrorCount -eq 0) { $infraFailure = $true }

            $baselineText = 'SKIPPED'
            if ($baseline) { $baselineText = $(if ($baseline.Ok) { 'OK' } else { 'FAIL' }) }
            $fixedText = $(if ($fixed.Ok) { 'OK' } else { 'FAIL' })
            $name = $spec.Name
            if ($flavour -eq 'player') { $name = $name + ' (player)' }
            Write-Host ("{0,-34} baseline {1,-7}, fixed {2,-4}, new errors {3}, pre-existing {4}, new warnings {5}" -f $name, $baselineText, $fixedText, $newErrors.Count, $preExistingErrors.Count, $newWarnings.Count)

            $targetRows += [pscustomobject]@{
                Assembly = $name; Flavour = $flavour
                Baseline = $baselineText; Fixed = $fixedText
                FixedErrors = $fixed.ErrorCount
                NewErrors = $newErrors.Count; PreExisting = $preExistingErrors.Count
                NewWarnings = $newWarnings.Count
                NewErrorItems = $newErrors; NewWarningItems = $newWarnings
            }
        }
    }

    Write-Host ''
    if ($newErrorTotal -gt 0) {
        Write-Host '--- new errors ---'
        foreach ($row in $targetRows) {
            foreach ($errorItem in $row.NewErrorItems) {
                Write-Host ("  {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
            }
        }
    }
    if ($preExistingErrorTotal -gt 0) {
        Write-Host ''
        Write-Host ("pre-existing errors in the fixed build: {0} (not counted)" -f $preExistingErrorTotal)
    }
    if ($newWarningTotal -gt 0) {
        Write-Host '--- new warnings ---'
        foreach ($row in $targetRows) {
            foreach ($warning in $row.NewWarningItems) {
                Write-Host ("  {0}:{1} {2}: {3}" -f $warning.File, $warning.Line, $warning.Code, $warning.Message)
            }
        }
    }

    $downstreamReportPath = $null
    if ($Downstream) {
        $runFinishedAt = Get-Date
        $downstreamReportPath = Write-DownstreamReport $downstreamSpecs $downstreamRows $runStartedAt $runFinishedAt
        Write-Host ('downstream report: ' + $downstreamReportPath)
        Write-Host ('downstream new errors: {0}' -f $downstreamNewTotal)
        Write-Host ''
    }

    $summary = [pscustomobject]@{
        generatedUtc = (Get-Date).ToUniversalTime().ToString('o')
        workspace = $WtRoot
        live = $LiveRoot
        diff = $DiffPath
        changedFiles = $changedFiles
        additions = @($additionalFiles | ForEach-Object { [pscustomobject]@{ file = $_.Relative; assembly = $_.Assembly; source = $_.Source } })
        labels = $labels
        rows = $targetRows
        newErrors = $newErrorTotal
        preExistingErrors = $preExistingErrorTotal
        newWarnings = $newWarningTotal
        downstream = $(if ($Downstream) { [pscustomobject]@{
            assemblies = $downstreamSpecs.Count
            tests = @($downstreamRows | Where-Object { $_.IsTest }).Count
            noTemplate = @($downstreamRows | Where-Object { $_.Gap } | ForEach-Object { $_.Name })
            newErrors = $downstreamNewTotal
            report = $downstreamReportPath
            rows = @($downstreamRows | Select-Object Name, Kind, IsTest, Flavours, Baseline, Fixed, New)
        } } else { $null })
        harnessWarnings = @($script:Warnings)
        exitCode = $(if (($newErrorTotal + $downstreamNewTotal) -gt 0) { 1 } elseif ($infraFailure) { 2 } else { 0 })
    }
    $summary | ConvertTo-Json -Depth 8 | Set-Content -Path (Join-Path $OutRoot 'summary.json') -Encoding UTF8

    if (-not (Test-Path $ArtifactDir)) { New-Item -ItemType Directory -Force -Path $ArtifactDir | Out-Null }
    $markdown = New-Object System.Collections.Generic.List[string]
    $markdown.Add('# Melee ' + $Stage.ToUpper() + ' offline compile')
    $markdown.Add('')
    $markdown.Add(('Generated {0} from `{1}` (LIVE template root `{2}`).' -f $summary.generatedUtc, $DiffPath, $LiveRoot))
    $markdown.Add('')
    $markdown.Add(('| Assembly | Baseline | {0} fixed | Fixed errors | New errors | Pre-existing | New warnings |' -f $Stage.ToUpper()))
    $markdown.Add('|---|---|---|---:|---:|---:|---:|')
    foreach ($row in $targetRows) {
        $markdown.Add(('| {0} | {1} | {2} | {3} | {4} | {5} | {6} |' -f $row.Assembly, $row.Baseline, $row.Fixed, $row.FixedErrors, $row.NewErrors, $row.PreExisting, $row.NewWarnings))
    }
    $markdown.Add('')
    $markdown.Add(('New errors: **{0}**. Pre-existing errors not counted: {1}. New warnings: {2}. Exit: {3}.' -f $newErrorTotal, $preExistingErrorTotal, $newWarningTotal, $summary.exitCode))
    if ($Downstream) {
        $markdown.Add('')
        $markdown.Add(('Downstream: **{0}** assemblies built ({1} test), **{2}** new errors. See `compile-downstream.md`.' -f $downstreamSpecs.Count, @($downstreamRows | Where-Object { $_.IsTest }).Count, $downstreamNewTotal))
    }
    if ($newErrorTotal -gt 0) {
        $markdown.Add('')
        $markdown.Add('## New errors')
        foreach ($row in $targetRows) {
            foreach ($errorItem in $row.NewErrorItems) {
                $markdown.Add(('- `{0}:{1}` {2}: {3}' -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message))
            }
        }
    }
    if ($script:Warnings.Count -gt 0) {
        $markdown.Add('')
        $markdown.Add('## Harness warnings')
        foreach ($warning in $script:Warnings) { $markdown.Add('- ' + $warning) }
    }
    [System.IO.File]::WriteAllText((Join-Path $ArtifactDir 'compile.md'), (($markdown -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))

    $exitCode = $summary.exitCode
    Write-Host ''
    Write-Host ("new errors: {0}   pre-existing: {1}   new warnings: {2}   exit: {3}" -f $newErrorTotal, $preExistingErrorTotal, $newWarningTotal, $exitCode)
    if ($Downstream) {
        Write-Host ("downstream new errors: {0}   report: {1}" -f $downstreamNewTotal, $downstreamReportPath)
    }
}
catch {
    Write-Host ('HARNESS FAILURE: ' + $_.Exception.Message)
    Write-Host $_.ScriptStackTrace
    $exitCode = 2
}

exit $exitCode
