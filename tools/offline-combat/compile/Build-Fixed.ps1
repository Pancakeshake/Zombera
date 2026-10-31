<#
  Offline compile proof for artifacts\offline-combat\fix.diff (Windows PowerShell 5.1).

  NO UNITY. It reads the generated repo-root *.csproj files as templates, rewrites their
  Compile items so every file touched by fix.diff resolves to tools\offline-combat\fixed\src,
  and builds with the .NET SDK against a snapshot of Library\ScriptAssemblies that another
  layer owns (tools\offline-world\compile\refs, read-only).

  Each target is built twice, in dependency order:
      baseline -- the current Assets tree (the diff's pre-image)
      fixed    -- the same project with the changed/new files sourced from fixed\src

  Usage:
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-combat\compile\Build-Fixed.ps1
      ... -SkipBaseline        # fixed only
      ... -SkipPlayer          # skip Zombera.Gameplay's player flavour

  Exit codes: 0 = fixed build has zero errors, 1 = fixed errors, 2 = harness failure.
#>
[CmdletBinding()]
param(
    [switch]$SkipBaseline,
    [switch]$SkipPlayer,
    [string]$DiffPath = '',
    [string]$SrcDir = '',
    [string]$EditorScript = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$CompileRoot = $PSScriptRoot
$Workspace = (Resolve-Path (Join-Path $CompileRoot '..\..\..')).Path
$FixedSrc = if ($SrcDir) {
    (Resolve-Path (Join-Path $CompileRoot $SrcDir)).Path
}
else {
    (Resolve-Path (Join-Path $CompileRoot '..\fixed\src')).Path
}
$DiffPath = if ($DiffPath) {
    (Resolve-Path (Join-Path $CompileRoot $DiffPath)).Path
}
else {
    Join-Path $Workspace 'artifacts\offline-combat\fix.diff'
}
$EditorScriptPath = if ($EditorScript) { (Resolve-Path (Join-Path $CompileRoot $EditorScript)).Path } else { $null }
$RefsDir = Join-Path $Workspace 'tools\offline-world\compile\refs'
$OverlayDir = Join-Path $CompileRoot 'overlay'
$GenDir = Join-Path $CompileRoot 'gen'
$OutRoot = Join-Path $CompileRoot 'out'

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
    param([string]$Path, [string]$Root)
    if ($Path.StartsWith($Root, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $Path.Substring($Root.Length).TrimStart('\', '/')
    }
    return $Path
}

# --- diff -------------------------------------------------------------------

function Get-ChangedFiles {
    param([string]$Path)

    if (-not (Test-Path $Path)) { throw "fix.diff not found: $Path" }
    $changed = @()
    foreach ($line in Get-Content $Path) {
        if ($line -match '^\+\+\+ b/(.+)$') {
            $relative = Normalize-Relative $Matches[1]
            # Non-source products (e.g. the catalog .asset) are in the patch but are not compiled.
            if ($relative -notmatch '\.cs$') { continue }
            $changed += $relative
        }
    }
    if ($changed.Count -eq 0) { throw 'fix.diff contains no +++ b/ paths.' }
    return $changed
}

function Get-AssemblyForPath {
    param([string]$RelativePath)

    # A nearer asmdef owns its folder. Assets\01_Game\Zombera.Gameplay.asmdef owns
    # everything under 01_Game that no nested asmdef claims (01_Core, 03_Characters, 05_Combat).
    $dir = Split-Path (Join-Path $Workspace $RelativePath) -Parent
    while ($dir -and $dir.StartsWith($Workspace, [System.StringComparison]::OrdinalIgnoreCase)) {
        $asmdef = Get-ChildItem $dir -Filter *.asmdef -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($asmdef) {
            return (Get-Content $asmdef.FullName -Raw | ConvertFrom-Json).name
        }
        $parent = Split-Path $dir -Parent
        if ($parent -eq $dir) { break }
        $dir = $parent
    }
    return 'Assembly-CSharp'
}

# --- project graph ----------------------------------------------------------

function Get-ProjectInfo {
    param([string]$Name)

    $path = Join-Path $Workspace ($Name + '.csproj')
    $info = [pscustomobject]@{
        Name = $Name
        Path = $path
        EditorTemplate = $(if (Test-Path $path) { $path } else { $null })
        PlayerTemplate = $(if (Test-Path (Join-Path $Workspace ($Name + '.Player.csproj'))) { Join-Path $Workspace ($Name + '.Player.csproj') } else { $null })
        Dependencies = @()
    }
    if ($info.EditorTemplate) {
        $raw = Get-Content $path -Raw
        $info.Dependencies = @([regex]::Matches($raw, '<ProjectReference Include="([^"]+)"') | ForEach-Object {
            [System.IO.Path]::GetFileNameWithoutExtension($_.Groups[1].Value)
        })
    }
    return $info
}

function Get-TargetSpecs {
    param([string[]]$ChangedFiles, [string[]]$ChangedAssemblies)

    $infoByName = @{}
    $names = @()
    foreach ($file in Get-ChildItem $Workspace -Filter *.csproj -File) {
        if ($file.Name -like '*.Player.csproj') { continue }
        $name = [System.IO.Path]::GetFileNameWithoutExtension($file.Name)
        $infoByName[$name] = Get-ProjectInfo $name
        $names += $name
    }

    # Direct referencers of the changed assemblies, kept to first-party gameplay projects.
    # Test assemblies are excluded: they are not callers of the changed API and need the
    # NUnit/TestRunner wiring the offline-world layer does not snapshot.
    $wanted = @{}
    foreach ($name in $ChangedAssemblies) { $wanted[$name] = $true }

    foreach ($candidate in $names) {
        if ($wanted.ContainsKey($candidate)) { continue }
        if ($candidate -notmatch '^(Zombera\.|Assembly-CSharp)') { continue }
        if ($candidate -like 'Zombera.Tests.*') { continue }
        foreach ($dependency in $ChangedAssemblies) {
            if ($infoByName[$candidate].Dependencies -contains $dependency) {
                $wanted[$candidate] = $true
                break
            }
        }
    }

    # The brief requires these even if a stale csproj graph hides an edge.
    foreach ($required in @('Assembly-CSharp', 'Assembly-CSharp-Editor')) {
        if ((Test-Path (Join-Path $Workspace ($required + '.csproj'))) -and -not $wanted.ContainsKey($required)) {
            $wanted[$required] = $true
        }
    }

    # Dependency-first order (Kahn over the wanted subset; ties by name for reproducibility).
    $ordered = New-Object System.Collections.Generic.List[string]
    $remaining = @($wanted.Keys | Sort-Object)
    $guard = 0
    while ($remaining.Count -gt 0) {
        $progress = $false
        foreach ($candidate in @($remaining)) {
            $deps = @($infoByName[$candidate].Dependencies | Where-Object { $wanted.ContainsKey($_) -and $_ -ne $candidate })
            $ready = $true
            foreach ($dep in $deps) { if ($ordered -notcontains $dep) { $ready = $false; break } }
            if (-not $ready) { continue }
            $ordered.Add($candidate)
            $remaining = @($remaining | Where-Object { $_ -ne $candidate })
            $progress = $true
        }
        if (-not $progress) {
            foreach ($candidate in $remaining) { $ordered.Add($candidate) }
            break
        }
        $guard++
        if ($guard -gt 100) { throw 'Dependency sort did not converge.' }
    }

    $specs = @()
    foreach ($name in $ordered) {
        $specs += $infoByName[$name]
    }
    return $specs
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
        [string]$FlavourName,
        [string[]]$ChangedFiles,
        [hashtable]$FixedByName,
        [hashtable]$BuiltDlls,
        [hashtable]$RefIndex,
        [string]$EditorScriptFile
    )

    $suffix = ''
    $template = $Spec.EditorTemplate
    if ($FlavourName -eq 'player') {
        $suffix = '.Player'
        $template = $Spec.PlayerTemplate
    }
    if (-not $template) { return $null }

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

    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    $dependencyNames = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $nameNode = $node.SelectSingleNode('m:Name', $ns)
        if ($nameNode) { $dependencyNames += $nameNode.InnerText }
        else { $dependencyNames += [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include')) }
        [void]$node.ParentNode.RemoveChild($node)
    }

    # Every Library\ScriptAssemblies hint becomes the read-only snapshot. Prebuilt project
    # DLLs are handled below, after this pass, so a built dependency always wins.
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
        if ($FlavourName -eq 'player' -and $lookup.EndsWith('.Player', [System.StringComparison]::OrdinalIgnoreCase)) {
            $lookup = $lookup.Substring(0, $lookup.Length - '.Player'.Length)
        }
        if ($lookup -eq $Spec.Name) { continue }

        $hint = $null
        # Flavour-keyed: the player build of a target must not replace its editor DLL for
        # editor dependents (the editor assembly exposes members the player one does not).
        $builtKey = "$FlavourName|$lookup"
        if ($BuiltDlls.ContainsKey($builtKey)) { $hint = $BuiltDlls[$builtKey] }
        elseif ($RefIndex.ContainsKey($lookup + '.dll')) { $hint = $RefIndex[$lookup + '.dll'] }
        if ($hint) { Set-ReferenceHint $doc $ns $lookup $hint }
        else { Write-HarnessWarning "No DLL for dependency '$dependency' (target $projectName)." }
    }

    $changedSet = @{}
    foreach ($relative in $ChangedFiles) { $changedSet[$relative.ToLowerInvariant()] = $true }

    $compileNodes = @($doc.SelectNodes('//m:Compile', $ns))
    $seen = @{}
    foreach ($node in $compileNodes) {
        $include = Normalize-Relative $node.GetAttribute('Include')
        $seen[$include.ToLowerInvariant()] = $true
        $leaf = Split-Path $include -Leaf
        if ($changedSet.ContainsKey($include.ToLowerInvariant()) -and $Label -eq 'fixed' -and $FixedByName.ContainsKey($leaf)) {
            $node.SetAttribute('Include', $FixedByName[$leaf])
        }
        elseif (-not [System.IO.Path]::IsPathRooted($include)) {
            # A copied csproj resolves relative items against the overlay folder, not the repo.
            $node.SetAttribute('Include', (Join-Path $Workspace $include))
        }
    }

    # New files are absent from the generated csproj; the fixed overlay adds them.
    if ($Label -eq 'fixed') {
        $compileGroup = $null
        foreach ($relative in $ChangedFiles) {
            $leaf = Split-Path $relative -Leaf
            if (-not $FixedByName.ContainsKey($leaf)) { continue }
            if ($seen.ContainsKey($relative.ToLowerInvariant())) { continue }
            # Only the owning assembly gets the new file; every dependent would otherwise
            # compile a partial copy of Zombera.Gameplay's sources.
            if ((Get-AssemblyForPath $relative) -ne $Spec.Name) { continue }
            if (-not $compileGroup) {
                $compileGroup = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
                $importNode = $doc.SelectSingleNode('//m:Import', $ns)
                if ($importNode) { [void]$doc.DocumentElement.InsertBefore($compileGroup, $importNode) }
                else { [void]$doc.DocumentElement.AppendChild($compileGroup) }
            }
            $compile = $doc.CreateElement('Compile', $script:MsbuildNs)
            $compile.SetAttribute('Include', $FixedByName[$leaf])
            [void]$compileGroup.AppendChild($compile)
        }
    }

    if (-not $doc.SelectSingleNode('//m:Import[contains(@Project, "Microsoft.CSharp.targets")]', $ns)) {
        throw "Template $template has no Microsoft.CSharp.targets import."
    }

    # The F7 apply script lives outside Assets\ by design (run_script source); compile it into the editor
    # assembly overlay only, so nothing is written into the product tree.
    if ($Label -eq 'fixed' -and $EditorScriptFile -and $Spec.Name -eq 'Assembly-CSharp-Editor') {
        $editorGroup = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
        $editorCompile = $doc.CreateElement('Compile', $script:MsbuildNs)
        $editorCompile.SetAttribute('Include', $EditorScriptFile)
        [void]$editorGroup.AppendChild($editorCompile)
        $importNode = $doc.SelectSingleNode('//m:Import', $ns)
        if ($importNode) { [void]$doc.DocumentElement.InsertBefore($editorGroup, $importNode) }
        else { [void]$doc.DocumentElement.AppendChild($editorGroup) }
    }

    $projectPath = Join-Path $overlayProjectDir ($projectName + '.csproj')
    $doc.Save($projectPath)
    return [pscustomobject]@{ Path = $projectPath; ProjectName = $projectName; OutputDir = (Join-Path $genProjectDir 'bin') }
}

# --- build + diagnostics ----------------------------------------------------

function Read-Diagnostics {
    param([string]$LogPath, [hashtable]$PathMap)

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
        $file = $match.Groups['file'].Value.Trim()
        if ($PathMap.ContainsKey($file)) { $file = $PathMap[$file] }
        elseif ($file.StartsWith($FixedSrc, [System.StringComparison]::OrdinalIgnoreCase)) { $file = 'fixed\src\' + (Split-Path $file -Leaf) }
        else { $file = Convert-ToRelative $file $Workspace }

        $code = $match.Groups['code'].Value
        $kind = $match.Groups['kind'].Value
        # MSB3277 assembly-unification noise is an SDK artefact, not a source warning.
        if ($kind -eq 'warning' -and $code.StartsWith('MSB', [System.StringComparison]::OrdinalIgnoreCase)) { continue }

        $lineNumber = 0
        $lineGroup = $match.Groups['line']
        if ($null -ne $lineGroup -and $lineGroup.Success) { $lineNumber = [int]$lineGroup.Value }
        $entry = [pscustomobject]@{
            Code    = $code
            File    = $file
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
    if ($Items.Count -eq 0) { Set-Content -Path $Path -Value '' -Encoding UTF8; return }
    $lines = $Items | ForEach-Object { "$($_.File):$($_.Line) $($_.Code): $($_.Message)" }
    Set-Content -Path $Path -Value $lines -Encoding UTF8
}

function Invoke-AssemblyBuild {
    param(
        [pscustomobject]$Spec,
        [string]$Label,
        [string]$FlavourName,
        [string[]]$ChangedFiles,
        [hashtable]$FixedByName,
        [hashtable]$BuiltDlls,
        [hashtable]$RefIndex,
        [hashtable]$PathMap,
        [string]$EditorScriptFile
    )

    $suffix = ''
    if ($FlavourName -eq 'player') { $suffix = '.Player' }
    $outDir = Join-Path $OutRoot $Label
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    $overlay = New-OverlayProject $Spec $Label $FlavourName $ChangedFiles $FixedByName $BuiltDlls $RefIndex $EditorScriptFile
    if (-not $overlay) {
        return [pscustomobject]@{
            Name = $Spec.Name; Flavour = $FlavourName; Label = $Label; Skipped = $true; Ok = $true
            ErrorCount = 0; Warnings = @(); Errors = @(); Log = $null; Seconds = 0.0
        }
    }

    $logPath = Join-Path $outDir ($Spec.Name + $suffix + '.log')
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $output = & dotnet build $overlay.Path -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $buildExit = $LASTEXITCODE
    $watch.Stop()
    $output | Set-Content -Path $logPath -Encoding UTF8

    $diag = Read-Diagnostics $logPath $PathMap
    Write-DiagnosticFile (Join-Path $outDir ($Spec.Name + $suffix + '.errors.txt')) $diag.Errors
    Write-DiagnosticFile (Join-Path $outDir ($Spec.Name + $suffix + '.warnings.txt')) $diag.Warnings

    $dllPath = Join-Path $overlay.OutputDir ($Spec.Name + '.dll')
    if ($buildExit -eq 0 -and (Test-Path $dllPath)) { $BuiltDlls["$FlavourName|$($Spec.Name)"] = $dllPath }

    return [pscustomobject]@{
        Name = $Spec.Name; Flavour = $FlavourName; Label = $Label; Skipped = $false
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

$exitCode = 2
$targetRows = @()

try {
    if (-not (Test-Path $RefsDir)) {
        throw "Reference snapshot missing: $RefsDir (owned by tools\offline-world\compile; do not create it here)."
    }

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
    if (-not $script:NetFrameworkRoot) {
        throw 'net461 reference assemblies not found in the NuGet cache.'
    }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK not found on PATH.' }

    $refIndex = @{}
    foreach ($dll in Get-ChildItem $RefsDir -Filter *.dll -File) { $refIndex[$dll.Name] = $dll.FullName }

    $changedFiles = Get-ChangedFiles $DiffPath
    $fixedByName = @{}
    foreach ($relative in $changedFiles) {
        $leaf = Split-Path $relative -Leaf
        $fixedPath = Join-Path $FixedSrc $leaf
        if (-not (Test-Path $fixedPath)) { throw "fixed\src has no '$leaf' for $relative" }
        $fixedByName[$leaf] = $fixedPath
    }

    # Path map lets diagnostics from fixed\src read as the file the diff touches.
    $pathMap = @{}
    foreach ($relative in $changedFiles) {
        $leaf = Split-Path $relative -Leaf
        if ($fixedByName.ContainsKey($leaf)) {
            $pathMap[$fixedByName[$leaf]] = $relative
            $pathMap[(Resolve-Path $fixedByName[$leaf]).Path] = $relative
        }
    }

    $changedAssemblies = @()
    foreach ($relative in $changedFiles) {
        $assembly = Get-AssemblyForPath $relative
        if ($changedAssemblies -notcontains $assembly) { $changedAssemblies += $assembly }
    }

    # The player flavour must be built for the gameplay assembly even when the diff also touches Zombera.AI.
    $primaryAssembly = if ($changedAssemblies -contains 'Zombera.Gameplay') { 'Zombera.Gameplay' } else { $changedAssemblies[0] }

    Write-Host ("changed files: {0}   assemblies: {1}" -f $changedFiles.Count, ($changedAssemblies -join ', '))
    foreach ($relative in $changedFiles) { Write-Host ("  {0}  -> {1}" -f $relative, (Get-AssemblyForPath $relative)) }

    $specs = Get-TargetSpecs $changedFiles $changedAssemblies
    Write-Host ("targets: {0}" -f (($specs | ForEach-Object { $_.Name }) -join ', '))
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
            $flavours = @('editor')
            if (-not $SkipPlayer -and $spec.Name -eq $primaryAssembly -and $spec.PlayerTemplate) {
                $flavours += 'player'
            }
            # A player build of an assembly without a player template is simply skipped.
            foreach ($flavour in $flavours) {
                if ($flavour -eq 'player' -and -not $spec.PlayerTemplate) { continue }
                $result = Invoke-AssemblyBuild $spec $label $flavour $changedFiles $fixedByName $builtDlls $refIndex $pathMap $EditorScriptPath
                $results["$label|$($spec.Name)|$flavour"] = $result
                Write-BuildLine $result
            }
        }
        Write-Host ''
    }

    # Per assembly: compare the fixed run with the baseline run.
    $baselineWarnings = @{}
    foreach ($key in $results.Keys) {
        if ($key.StartsWith('baseline|')) {
            foreach ($warning in $results[$key].Warnings) {
                $baselineWarnings["$($warning.Code)|$($warning.File)|$($warning.Message)"] = $true
            }
        }
    }

    $fixedErrorTotal = 0
    $preExistingErrorTotal = 0
    $fixedInfraFailure = $false
    Write-Host '=== RESULTS ==='
    foreach ($spec in $specs) {
        $flavours = @('editor')
        if (-not $SkipPlayer -and $spec.Name -eq $primaryAssembly -and $spec.PlayerTemplate) { $flavours += 'player' }
        foreach ($flavour in $flavours) {
            $fixedKey = "fixed|$($spec.Name)|$flavour"
            if (-not $results.ContainsKey($fixedKey)) { continue }
            $fixed = $results[$fixedKey]
            $baseline = $null
            $baselineKey = "baseline|$($spec.Name)|$flavour"
            if ($results.ContainsKey($baselineKey)) { $baseline = $results[$baselineKey] }

            $newWarnings = @()
            foreach ($warning in $fixed.Warnings) {
                $wkey = "$($warning.Code)|$($warning.File)|$($warning.Message)"
                if (-not $baselineWarnings.ContainsKey($wkey)) { $newWarnings += $warning }
            }

            # A pre-existing error in an assembly this diff does not touch (the live Zombera.World
            # LoadFlowAb breakage) must be reported, never counted as this diff's failure.
            $baselineErrorKeys = @{}
            if ($baseline) {
                foreach ($errorItem in $baseline.Errors) {
                    $baselineErrorKeys["$($errorItem.Code)|$($errorItem.Message)"] = $true
                }
            }
            $assemblyTouched = $changedAssemblies -contains $spec.Name
            $countedErrors = @()
            $preExistingErrors = @()
            foreach ($errorItem in $fixed.Errors) {
                $errorKey = "$($errorItem.Code)|$($errorItem.Message)"
                if ($assemblyTouched -or -not $baselineErrorKeys.ContainsKey($errorKey)) {
                    $countedErrors += $errorItem
                }
                else {
                    $preExistingErrors += $errorItem
                }
            }

            $fixedErrorTotal += $countedErrors.Count
            $preExistingErrorTotal += $preExistingErrors.Count
            if (-not $fixed.Ok -and $fixed.ErrorCount -eq 0) { $fixedInfraFailure = $true }

            $name = $spec.Name
            if ($flavour -eq 'player') { $name = $name + ' (player)' }
            $baselineText = 'SKIPPED'
            if ($baseline) { $baselineText = $(if ($baseline.Ok) { 'OK' } else { 'FAIL' }) }
            $fixedText = $(if ($fixed.Ok) { 'OK' } else { 'FAIL' })
            Write-Host ("{0,-34} baseline {1,-7}, fixed {2,-4}, errors {3}, pre-existing {4}, new warnings {5}" -f $name, $baselineText, $fixedText, $countedErrors.Count, $preExistingErrors.Count, $newWarnings.Count)

            $targetRows += [pscustomobject]@{
                Assembly = $name; Flavour = $flavour
                Baseline = $baselineText; Fixed = $fixedText
                Errors = $countedErrors.Count; PreExisting = $preExistingErrors.Count
                NewWarnings = $newWarnings.Count
                NewWarningItems = $newWarnings; FixedErrors = $countedErrors
                PreExistingErrors = $preExistingErrors
            }
        }
    }

    # Editor and player report the same source warning; count and list it once.
    $allNewWarnings = @()
    $warningSeen = @{}
    foreach ($row in $targetRows) {
        foreach ($warning in $row.NewWarningItems) {
            $wkey = "$($warning.Code)|$($warning.File)|$($warning.Message)"
            if ($warningSeen.ContainsKey($wkey)) { continue }
            $warningSeen[$wkey] = $true
            $allNewWarnings += $warning
        }
    }

    Write-Host ''
    if ($fixedErrorTotal -gt 0) {
        Write-Host '--- fixed errors ---'
        foreach ($row in $targetRows) {
            foreach ($errorItem in $row.FixedErrors) {
                Write-Host ("  {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
            }
        }
    }
    if ($preExistingErrorTotal -gt 0) {
        Write-Host ''
        Write-Host '--- pre-existing errors (not counted; untouched assemblies) ---'
        foreach ($row in $targetRows) {
            foreach ($errorItem in $row.PreExistingErrors) {
                Write-Host ("  {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
            }
        }
    }
    if ($allNewWarnings.Count -gt 0) {
        Write-Host '--- new warnings (fixed, not in baseline) ---'
        foreach ($warning in $allNewWarnings) {
            Write-Host ("  {0}:{1} {2}: {3}" -f $warning.File, $warning.Line, $warning.Code, $warning.Message)
        }
    }

    $summary = [pscustomobject]@{
        generatedUtc = (Get-Date).ToUniversalTime().ToString('o')
        workspace = $Workspace
        diff = $DiffPath
        changedFiles = $changedFiles
        changedAssemblies = $changedAssemblies
        labels = $labels
        rows = $targetRows
        fixedErrors = $fixedErrorTotal
        preExistingErrors = $preExistingErrorTotal
        newWarnings = $allNewWarnings.Count
        harnessWarnings = @($script:Warnings)
        exitCode = $(if ($fixedErrorTotal -gt 0) { 1 } elseif ($fixedInfraFailure) { 2 } else { 0 })
    }
    $summary | ConvertTo-Json -Depth 6 | Set-Content -Path (Join-Path $OutRoot 'summary.json') -Encoding UTF8

    if ($script:Warnings.Count -gt 0) {
        Write-Host ''
        Write-Host '--- harness warnings ---'
        foreach ($warning in $script:Warnings) { Write-Host ('  ' + $warning) }
    }

    $exitCode = $summary.exitCode
    Write-Host ''
    Write-Host ("fixed errors: {0}   pre-existing errors: {1}   new warnings: {2}   exit: {3}" -f $fixedErrorTotal, $preExistingErrorTotal, $allNewWarnings.Count, $exitCode)
}
catch {
    Write-Host ('HARNESS FAILURE: ' + $_.Exception.Message)
    Write-Host $_.ScriptStackTrace
    $exitCode = 2
}

exit $exitCode
