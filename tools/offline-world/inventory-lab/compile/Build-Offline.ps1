<#
  Offline compile check for the Zombera World Builder assemblies (Windows PowerShell 5.1).

  What it does
  ------------
  Builds, with the .NET SDK's Roslyn and Unity's own reference assemblies, the world-builder
  assemblies twice: once from this workspace's working tree ("ours") and once from HEAD
  ("baseline", exported with `git archive` -- .cs and .asmdef only). Each runtime assembly is
  built in two flavours when Unity generated a player csproj for it:
      editor  (<Asm>.csproj)         -- UNITY_EDITOR defined
      player  (<Asm>.Player.csproj)  -- no UNITY_EDITOR define (catches editor-API leaks)
  Diagnostics from the two runs are diffed, so only errors introduced by the uncommitted work
  are reported.

  NO UNITY. NOT EVER.
  -------------------
  This harness never invokes Unity in any form (no CLI, MCP, recompile, play mode, build).
  It only READS Unity's generated csproj files as templates (LangVersion / DefineConstants /
  NoWarn / references) and Library\ScriptAssemblies as a one-shot snapshot of prebuilt DLLs.
  Nothing is written outside this script's own folder (gen, out, baseline, refs).

  LAB COPY
  --------
  This is LIVE's tools\offline-world\compile\Build-Offline.ps1, copied into the inventory lab so
  the live-snapshot proof never writes into A:\Zombera. The only change is -LiveWorkspace: the
  workspace that supplies Unity's csproj templates and Library snapshot defaults to A:\Zombera,
  while every generated file still lands under this lab's compile\ folder.

  Entire-other-tree compile (-SourceRoot)
  ---------------------------------------
  -SourceRoot <dir> compiles the asmdefs of ANOTHER tree instead of this one:
      * the Compile list is globbed from <dir>\Assets\01_Game, <dir>\Assets\Editor and
        <dir>\Assets\Tests (so new files appear and deleted files drop out);
      * the asmdefs themselves are read from <dir>, and every asmdef found in those three
        roots is built -- including ones missing from the default target list;
      * Unity's generated csproj templates and the prebuilt DLL snapshot still come from
        -LiveWorkspace (read-only), because the worktree has no Library/ or *.csproj;
      * format / define constants / references are the workspace Unity project files;
      * a missing csproj template is synthesised from a sibling template of the same kind.
  All output goes to gen\src-<hash8 of the normalised source path>\ and nothing is written
  to gen\ours, gen\baseline, out\ or refs\.  There is no HEAD baseline in this mode: every
  error belongs to the source tree.  Exit 0 when it has 0 errors, else 1.
  Prints one "ASM <name> errors=<n> warnings=<n>" line per assembly flavour, then the
  first 30 error CS lines (paths relative to the source root), then SOURCE= and OUT=.

  Usage
  -----
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-world\compile\Build-Offline.ps1
      ... -Targets Zombera.World,Zombera.Editor
      ... -Flavour Editor            # or Player / Both (default Both)
      ... -SkipBaseline              # ours only
      ... -SourceRoot A:\Zombera\.claude\worktrees\<name>
      ... -SourceRoot A:\Zombera -Targets Zombera.Core,Zombera.World

  Exit codes: 0 = no ours-only errors, 1 = ours-only errors, 2 = harness/baseline failure.
              -SourceRoot: 0 = 0 errors in the source tree, 1 = errors or harness failure.
  Output: out\<label>\<assembly>[.Player].{log,errors.txt,warnings.txt}, out\summary.json
#>
[CmdletBinding()]
param(
    [string[]]$Targets,
    [switch]$SkipBaseline,
    [ValidateSet('Editor', 'Player', 'Both')]
    [string]$Flavour = 'Both',
    [string]$SourceRoot,
    [string]$LiveWorkspace = 'A:\Zombera'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$CompileRoot = $PSScriptRoot
$Workspace = (Resolve-Path $LiveWorkspace).Path
$GenDir = Join-Path $CompileRoot 'gen'
$OutRoot = Join-Path $CompileRoot 'out'
$RefsDir = Join-Path $CompileRoot 'refs'
$BaselineDir = Join-Path $CompileRoot 'baseline'
$ScriptAssemblies = Join-Path $Workspace 'Library\ScriptAssemblies'

# -SourceRoot state. The default (empty) mode keeps every historical path and behaviour.
# NOTE: $SourceRoot itself is the parameter; at script scope "$script:SourceRoot" is the same
# variable, so it must not be re-initialised here.
$script:SourceMode = $false
$script:SourceLabel = $null
$script:RunRoot = $null
$script:OutDir = $null
$script:SummaryPath = Join-Path $OutRoot 'summary.json'
$script:GenLabelRoot = $null
$script:OutLabelRoot = $null
$script:RunMutex = $null
$script:RunMutexHeld = $false

# World-builder assemblies, dependencies first: a target consumes the DLL built earlier in
# the same run, so World.City must precede World, and World.City.Editor must follow both.
# Support dependencies first: World consumes Core/Gameplay types, and a stale Library snapshot
# must not be able to fake a "missing member" error in World (see the report).
$DefaultTargets = @(
    'Zombera.Core',
    'Zombera.Gameplay',
    'Zombera.World.City',
    'Zombera.World',
    'Zombera.World.City.Editor',
    'Zombera.Editor'
)

# The SDK's MSBuild has no .NET Framework targeting pack. The net461 reference pack from the
# NuGet cache only satisfies GetReferenceAssemblyPaths; Unity's csproj sets NoStdLib=true, so
# the compiler consumes Unity's own mscorlib/System facades exactly as the editor does.
$NetFrameworkRoot = $null
$candidates = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.netframework.referenceassemblies.net461') -Directory -ErrorAction SilentlyContinue |
    Sort-Object Name -Descending
foreach ($candidate in $candidates) {
    $buildDir = Join-Path $candidate.FullName 'build'
    if (Test-Path (Join-Path $buildDir '.NETFramework\v4.6.1\mscorlib.dll')) {
        $NetFrameworkRoot = (Resolve-Path $buildDir).Path.TrimEnd('\') + '\'
        break
    }
}

$script:MsbuildNs = 'http://schemas.microsoft.com/developer/msbuild/2003'
$script:HarnessWarnings = New-Object System.Collections.Generic.List[string]
$script:SnapshotUtc = (Get-Date).ToUniversalTime().ToString('o')

function Write-HarnessWarning {
    param([string]$Message)
    $script:HarnessWarnings.Add($Message)
    Write-Host ("WARN  " + $Message)
}

function Get-SourceFiles {
    param([string]$WorkspaceRoot, [string]$RelativeRoot)

    $absRoot = Join-Path $WorkspaceRoot $RelativeRoot
    if (-not (Test-Path $absRoot)) { return @() }
    $absRoot = (Resolve-Path $absRoot).Path

    # Every nearer asmdef owns its folder, so this assembly does not compile it.
    $nestedRoots = @()
    foreach ($asmdef in Get-ChildItem $absRoot -Recurse -Filter *.asmdef -File) {
        $dir = $asmdef.DirectoryName.TrimEnd('\')
        if ($dir -ne $absRoot) { $nestedRoots += $dir }
    }

    $files = @()
    foreach ($file in Get-ChildItem $absRoot -Recurse -Filter *.cs -File) {
        $path = $file.FullName
        $owned = $false
        foreach ($dir in $nestedRoots) {
            if ($path.StartsWith($dir + '\', [System.StringComparison]::OrdinalIgnoreCase)) { $owned = $true; break }
        }
        if (-not $owned) { $files += $path }
    }
    return $files
}

function Resolve-TargetRoot {
    param([string]$Name)

    foreach ($base in @('Assets\01_Game', 'Assets\Editor')) {
        $found = Get-ChildItem (Join-Path $Workspace $base) -Recurse -Filter ($Name + '.asmdef') -File -ErrorAction SilentlyContinue |
            Select-Object -First 1
        if ($found) {
            return Convert-ToRelative $found.DirectoryName $Workspace
        }
    }
    return $null
}

function Set-ProjectProperty {
    param($Doc, $Ns, [string]$Name, [string]$Value)

    $xpath = "//m:PropertyGroup/m:$Name"
    $nodes = @($Doc.SelectNodes($xpath, $Ns))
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

function Add-Reference {
    param($Doc, $ItemGroup, $Ns, [string]$Name, [string]$HintPath)

    if (-not (Test-Path $HintPath)) {
        Write-HarnessWarning "Reference '$Name' not found: $HintPath"
        return
    }

    # Existing Reference: retarget it (a freshly built dependency beats the snapshot).
    $existing = $Doc.SelectSingleNode("//m:Reference[@Include='$Name']", $Ns)
    if (-not $existing) {
        $existing = $Doc.CreateElement('Reference', $script:MsbuildNs)
        $existing.SetAttribute('Include', $Name)
        [void]$ItemGroup.AppendChild($existing)
    }

    $hp = $existing.SelectSingleNode('m:HintPath', $Ns)
    if (-not $hp) {
        $hp = $Doc.CreateElement('HintPath', $script:MsbuildNs)
        [void]$existing.AppendChild($hp)
    }
    $hp.InnerText = $HintPath

    # Type-checking only: do not copy every reference DLL next to the output.
    $private = $existing.SelectSingleNode('m:Private', $Ns)
    if (-not $private) {
        $private = $Doc.CreateElement('Private', $script:MsbuildNs)
        [void]$existing.AppendChild($private)
    }
    $private.InnerText = 'False'
}

function New-OfflineProject {
    param(
        [hashtable]$Target,
        [string]$Label,
        [string]$FlavourName,
        [string]$WorkspaceRoot,
        [string[]]$Files,
        [hashtable]$BuiltDlls,
        [hashtable]$RefIndex
    )

    $suffix = ''
    $template = $Target.EditorTemplate
    if ($FlavourName -eq 'player') {
        $suffix = '.Player'
        $template = $Target.PlayerTemplate
    }
    if (-not $template) { throw "No csproj template for '$($Target.Name)' ($FlavourName)." }

    $templatePath = Join-Path $Workspace $template
    if (-not (Test-Path $templatePath)) { throw "Template not found: $templatePath" }

    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.Load($templatePath)

    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)

    $projectName = $Target.Name + $suffix
    $projectDir = Join-Path $script:GenLabelRoot $projectName
    New-Item -ItemType Directory -Force -Path $projectDir | Out-Null
    $objDir = (Join-Path $projectDir 'obj').TrimEnd('\') + '\'
    $binDir = (Join-Path $projectDir 'bin').TrimEnd('\') + '\'

    # The assembly name stays the asmdef name in both flavours, so references by name resolve.
    Set-ProjectProperty $doc $ns 'AssemblyName' $Target.Name
    Set-ProjectProperty $doc $ns 'RootNamespace' $Target.Name
    Set-ProjectProperty $doc $ns 'TargetFrameworkVersion' 'v4.6.1'
    Set-ProjectProperty $doc $ns 'TargetFrameworkRootPath' $NetFrameworkRoot
    Set-ProjectProperty $doc $ns 'OutputPath' $binDir
    Set-ProjectProperty $doc $ns 'IntermediateOutputPath' $objDir
    Set-ProjectProperty $doc $ns 'BaseIntermediateOutputPath' $objDir
    Set-ProjectProperty $doc $ns 'TreatWarningsAsErrors' 'False'

    # The Unity source generators cannot load in the SDK Roslyn and are not needed to type-check.
    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    # Replace the template's compile list and drop its project references / old outputs.
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    $dependencyNames = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $nameNode = $node.SelectSingleNode('m:Name', $ns)
        if ($nameNode) {
            $dependencyNames += $nameNode.InnerText
        } else {
            $dependencyNames += [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include'))
        }
        [void]$node.ParentNode.RemoveChild($node)
    }

    # -SourceRoot: the tree's own asmdef is the authority on what this assembly references.
    # The template came from this workspace, so a dependency added in the other tree would
    # otherwise be missing and surface as a false "type not found".
    if ($script:SourceMode -and $Target.ContainsKey('References')) {
        foreach ($reference in @($Target.References)) {
            if ($reference -and $reference -ne $Target.Name -and ($dependencyNames -notcontains $reference)) {
                $dependencyNames += $reference
            }
        }
    }

    # Type-checking only: no reference is copied next to the output.
    foreach ($referenceNode in @($doc.SelectNodes('//m:Reference', $ns))) {
        $private = $referenceNode.SelectSingleNode('m:Private', $ns)
        if (-not $private) {
            $private = $doc.CreateElement('Private', $script:MsbuildNs)
            [void]$referenceNode.AppendChild($private)
        }
        $private.InnerText = 'False'

        # Repoint prebuilt project DLLs at this run's snapshot, never at the live editor output.
        $hp = $referenceNode.SelectSingleNode('m:HintPath', $ns)
        if ($hp) {
            $hint = $hp.InnerText
            if ($hint.IndexOf('\Library\ScriptAssemblies\', [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $leaf = [System.IO.Path]::GetFileName($hint)
                if ($RefIndex.ContainsKey($leaf)) { $hp.InnerText = $RefIndex[$leaf] }
                else { Write-HarnessWarning "Snapshot has no '$leaf' (referenced by $($Target.Name) $FlavourName)." }
            }
        }
    }

    $importNode = $doc.SelectSingleNode('//m:Import', $ns)
    $newItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($newItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($newItems) }

    foreach ($dependency in $dependencyNames) {
        if ($dependency -eq $projectName) { continue }
        $lookup = $dependency
        if ($FlavourName -eq 'player' -and $lookup.EndsWith('.Player', [System.StringComparison]::OrdinalIgnoreCase)) {
            $lookup = $lookup.Substring(0, $lookup.Length - '.Player'.Length)
        }
        if ($lookup -eq $Target.Name) { continue }

        $hint = $null
        if ($BuiltDlls.ContainsKey($lookup)) { $hint = $BuiltDlls[$lookup] }
        elseif ($RefIndex.ContainsKey($lookup + '.dll')) { $hint = $RefIndex[$lookup + '.dll'] }
        elseif (Test-Path (Join-Path $ScriptAssemblies ($lookup + '.dll'))) { $hint = Join-Path $ScriptAssemblies ($lookup + '.dll') }
        if ($hint) { Add-Reference $doc $newItems $ns $lookup $hint }
        else { Write-HarnessWarning "No DLL for dependency '$dependency' (target $projectName)." }
    }

    $compileItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    foreach ($file in $Files) {
        $compile = $doc.CreateElement('Compile', $script:MsbuildNs)
        $compile.SetAttribute('Include', $file)
        [void]$compileItems.AppendChild($compile)
    }
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($compileItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($compileItems) }

    if (-not $doc.SelectSingleNode('//m:Import[contains(@Project, "Microsoft.CSharp.targets")]', $ns)) {
        throw "Template $template has no Microsoft.CSharp.targets import."
    }

    $projectPath = Join-Path $projectDir ($projectName + '.csproj')
    $doc.Save($projectPath)
    return $projectPath
}

function Convert-ToRelative {
    param([string]$Path, [string]$Root)
    if ($Path.StartsWith($Root, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $Path.Substring($Root.Length).TrimStart('\', '/')
    }
    return $Path
}

function Read-Diagnostics {
    param([string]$LogPath, [string]$WorkspaceRoot)

    $errors = @()
    $warnings = @()
    if (-not (Test-Path $LogPath)) { return @{ Errors = $errors; Warnings = $warnings } }

    $pattern = '^(?<file>.*?)\((?<line>\d+),(?<col>\d+)\):\s+(?<kind>error|warning)\s+(?<code>[A-Z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    $seen = @{}
    foreach ($line in Get-Content $LogPath) {
        $match = [regex]::Match($line, $pattern)
        if (-not $match.Success) { continue }
        $entry = [pscustomobject]@{
            Code    = $match.Groups['code'].Value
            File    = Convert-ToRelative $match.Groups['file'].Value $WorkspaceRoot
            Line    = [int]$match.Groups['line'].Value
            Message = $match.Groups['message'].Value.Trim()
        }
        # MSBuild prints each diagnostic inline and again in its summary; count it once.
        $key = "$($entry.Code)|$($entry.File)|$($entry.Line)|$($entry.Message)"
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        if ($match.Groups['kind'].Value -eq 'error') { $errors += $entry } else { $warnings += $entry }
    }
    return @{ Errors = $errors; Warnings = $warnings }
}

function Write-DiagnosticFile {
    param([string]$Path, $Items)
    if ($Items.Count -eq 0) {
        Set-Content -Path $Path -Value '' -Encoding UTF8
        return
    }
    $lines = $Items | ForEach-Object { "$($_.File):$($_.Line) $($_.Code): $($_.Message)" }
    Set-Content -Path $Path -Value $lines -Encoding UTF8
}

function Get-ErrorKey {
    param($ErrorItem)
    return "$($ErrorItem.Code)|$($ErrorItem.File)|$($ErrorItem.Message)"
}

function Invoke-AssemblyBuild {
    param(
        [hashtable]$Target,
        [string]$Label,
        [string]$FlavourName,
        [string]$WorkspaceRoot,
        [hashtable]$BuiltDlls,
        [hashtable]$RefIndex
    )

    $suffix = ''
    if ($FlavourName -eq 'player') { $suffix = '.Player' }

    $files = @(Get-SourceFiles $WorkspaceRoot $Target.Root)
    $outDir = $script:OutLabelRoot
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    if ($files.Count -eq 0) {
        return [pscustomobject]@{
            Name = $Target.Name; Flavour = $FlavourName; Label = $Label; Skipped = $true; Ok = $true
            ErrorCount = 0; WarningCount = 0; Errors = @(); Warnings = @(); Log = $null; Seconds = 0.0
        }
    }

    $projectPath = New-OfflineProject $Target $Label $FlavourName $WorkspaceRoot $files $BuiltDlls $RefIndex
    $logPath = Join-Path $outDir ($Target.Name + $suffix + '.log')
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $output = & dotnet build $projectPath -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $exitCode = $LASTEXITCODE
    $watch.Stop()
    $output | Set-Content -Path $logPath -Encoding UTF8

    $diag = Read-Diagnostics $logPath $WorkspaceRoot
    $dllPath = Join-Path (Join-Path $script:GenLabelRoot ($Target.Name + $suffix)) ('bin\' + $Target.Name + '.dll')
    if ($exitCode -eq 0 -and (Test-Path $dllPath)) { $BuiltDlls[$Target.Name] = $dllPath }

    Write-DiagnosticFile (Join-Path $outDir ($Target.Name + $suffix + '.errors.txt')) $diag.Errors
    Write-DiagnosticFile (Join-Path $outDir ($Target.Name + $suffix + '.warnings.txt')) $diag.Warnings

    return [pscustomobject]@{
        Name = $Target.Name; Flavour = $FlavourName; Label = $Label; Skipped = $false
        Ok = ($exitCode -eq 0); ErrorCount = $diag.Errors.Count; WarningCount = $diag.Warnings.Count
        Errors = $diag.Errors; Warnings = $diag.Warnings; Log = $logPath; Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1)
    }
}

function Invoke-Label {
    param([string]$Label, [string]$WorkspaceRoot, [hashtable]$RefIndex, [bool]$WantEditor, [bool]$WantPlayer)

    if ($script:SourceMode) {
        $script:GenLabelRoot = $script:RunRoot
        $script:OutLabelRoot = $script:OutDir
    } else {
        $script:GenLabelRoot = Join-Path $GenDir $Label
        $script:OutLabelRoot = Join-Path $OutRoot $Label
    }

    $results = @()
    $builtEditor = @{}
    $builtPlayer = @{}
    foreach ($target in $script:TargetSpecs) {
        if ($WantEditor) {
            $result = Invoke-AssemblyBuild $target $Label 'editor' $WorkspaceRoot $builtEditor $RefIndex
            $results += $result
            Write-BuildLine $result
        }
        if ($WantPlayer -and $target.PlayerTemplate) {
            $result = Invoke-AssemblyBuild $target $Label 'player' $WorkspaceRoot $builtPlayer $RefIndex
            $results += $result
            Write-BuildLine $result
        }
    }
    return $results
}

function Write-BuildLine {
    param($Result)
    $name = $Result.Name
    if ($Result.Flavour -eq 'player') { $name = $name + ' (player)' }
    if ($Result.Skipped) {
        Write-Host ("{0,-8} {1,-32} n/a (no sources at HEAD)" -f $Result.Label.ToUpper(), $name)
    } elseif ($Result.Ok) {
        Write-Host ("{0,-8} {1,-32} OK ({2:N1}s)" -f $Result.Label.ToUpper(), $name, $Result.Seconds)
    } else {
        Write-Host ("{0,-8} {1,-32} FAIL ({2} error(s), {3:N1}s)" -f $Result.Label.ToUpper(), $name, $Result.ErrorCount, $Result.Seconds)
    }
}

function Update-Snapshot {
    if (-not (Test-Path $ScriptAssemblies)) {
        throw "Library\ScriptAssemblies not found: $ScriptAssemblies"
    }
    if (Test-Path $RefsDir) {
        $resolved = (Resolve-Path $RefsDir).Path
        if ($resolved -ne $RefsDir.TrimEnd('\')) { throw "Refusing to remove unexpected refs path: $resolved" }
        Remove-Item -Recurse -Force $RefsDir
    }
    New-Item -ItemType Directory -Force -Path $RefsDir | Out-Null

    $index = @{}
    $count = 0
    foreach ($dll in Get-ChildItem $ScriptAssemblies -Filter *.dll -File) {
        $destination = Join-Path $RefsDir $dll.Name
        Copy-Item -Path $dll.FullName -Destination $destination -Force
        $index[$dll.Name] = $destination
        $count++
    }
    Write-Host ("refs snapshot: {0} DLL(s) at {1}" -f $count, $script:SnapshotUtc)
    return $index
}

function Update-Baseline {
    if (Test-Path $BaselineDir) {
        $resolved = (Resolve-Path $BaselineDir).Path
        if ($resolved -ne $BaselineDir.TrimEnd('\')) { throw "Refusing to remove unexpected baseline path: $resolved" }
        Remove-Item -Recurse -Force $BaselineDir
    }
    New-Item -ItemType Directory -Force -Path $BaselineDir | Out-Null

    # Only sources and asmdefs are needed; archiving whole folders pulls ~1.5 GB of assets.
    $archive = Join-Path $BaselineDir 'baseline.tar'
    $specs = @(
        ':(glob)Assets/01_Game/**/*.cs', ':(glob)Assets/01_Game/**/*.asmdef',
        ':(glob)Assets/Editor/**/*.cs', ':(glob)Assets/Editor/**/*.asmdef'
    )
    & git -C $Workspace archive --format=tar -o $archive HEAD -- $specs
    if ($LASTEXITCODE -ne 0) { throw 'git archive HEAD failed for the baseline.' }
    # Git's MSYS tar shadows the Windows bsdtar on PATH and cannot read an "A:\..." path.
    $tar = Join-Path $env:SystemRoot 'System32\tar.exe'
    if (-not (Test-Path $tar)) { $tar = 'tar' }
    & $tar -xf $archive -C $BaselineDir
    if ($LASTEXITCODE -ne 0) { throw 'tar extraction of the baseline archive failed.' }
    Remove-Item -Force $archive
    Set-Content -Path (Join-Path $BaselineDir '.prepared') -Value (Get-Date -Format o) -Encoding UTF8
}

function Resolve-Targets {
    param([string[]]$Names)

    $list = @()
    $flat = @()
    foreach ($entry in $Names) { foreach ($part in ($entry -split ',')) { if ($part.Trim()) { $flat += $part.Trim() } } }
    foreach ($name in $flat) {
        $root = Resolve-TargetRoot $name
        if (-not $root) { throw "No asmdef found for target '$name' under Assets\01_Game or Assets\Editor." }
        $editorTemplate = $name + '.csproj'
        if (-not (Test-Path (Join-Path $Workspace $editorTemplate))) {
            throw "Unity csproj template not found for '$name': $editorTemplate"
        }
        $playerTemplate = $null
        if (Test-Path (Join-Path $Workspace ($name + '.Player.csproj'))) { $playerTemplate = $name + '.Player.csproj' }
        $list += @{
            Name = $name
            Root = $root
            EditorTemplate = $editorTemplate
            PlayerTemplate = $playerTemplate
        }
    }
    return $list
}

function Get-NormalisedPathHash8 {
    param([string]$Path)

    # Windows paths are case-insensitive, so normalise case and separators before hashing:
    # A:\Zombera, a:\zombera\ and A:/Zombera/ must all address the same output folder.
    $full = [System.IO.Path]::GetFullPath($Path).TrimEnd('\', '/').Replace('/', '\').ToLowerInvariant()
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = $sha.ComputeHash([System.Text.Encoding]::UTF8.GetBytes($full))
    } finally {
        $sha.Dispose()
    }
    $hex = -join ($bytes | ForEach-Object { $_.ToString('x2') })
    return $hex.Substring(0, 8)
}

function Read-AsmdefInfo {
    param([string]$Path)

    $doc = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    $name = $null
    if ($doc.PSObject.Properties['name']) { $name = [string]$doc.name }
    if (-not $name) { throw "asmdef has no name: $Path" }

    $references = @()
    if ($doc.PSObject.Properties['references']) { $references = @($doc.references | ForEach-Object { [string]$_ }) }

    $platforms = @()
    if ($doc.PSObject.Properties['includePlatforms']) { $platforms = @($doc.includePlatforms | ForEach-Object { [string]$_ }) }

    return [pscustomobject]@{ Name = $name; References = $references; IncludePlatforms = $platforms }
}

function Get-AsmdefGuidMap {
    param([string]$Root)

    # asmdef references are names in this project, but Unity can store "GUID:<hex>".
    $map = @{}
    $assets = Join-Path $Root 'Assets'
    if (-not (Test-Path -LiteralPath $assets)) { return $map }

    foreach ($asmdef in @(Get-ChildItem -LiteralPath $assets -Recurse -Filter *.asmdef -File -ErrorAction SilentlyContinue)) {
        $meta = $asmdef.FullName + '.meta'
        if (-not (Test-Path -LiteralPath $meta)) { continue }
        $hit = Select-String -LiteralPath $meta -Pattern '^guid:\s*([0-9a-fA-F]+)' | Select-Object -First 1
        if (-not $hit) { continue }
        try { $info = Read-AsmdefInfo $asmdef.FullName }
        catch { continue }  # a malformed third-party asmdef must not break reference discovery
        $map[$hit.Matches[0].Groups[1].Value.ToLowerInvariant()] = $info.Name
    }
    return $map
}

function Resolve-AsmdefReferenceName {
    param([string]$Reference, [hashtable]$GuidMap)

    if ($Reference.StartsWith('GUID:', [System.StringComparison]::OrdinalIgnoreCase)) {
        $guid = $Reference.Substring(5).Trim().ToLowerInvariant()
        if ($GuidMap.ContainsKey($guid)) { return $GuidMap[$guid] }
        return $null
    }
    return $Reference
}

function Resolve-SourceTargets {
    param([string]$Root)

    # First-party asmdef forest: game, editor, and EditMode/PlayMode tests. Third-party
    # (Assets\03_ThirdParty), UMA and packages stay out of scope, as they are for the
    # default target list; test assemblies are included because a worktree can add one.
    $asmdefFiles = @()
    foreach ($base in @('Assets\01_Game', 'Assets\Editor', 'Assets\Tests')) {
        $abs = Join-Path $Root $base
        if (Test-Path -LiteralPath $abs) {
            $asmdefFiles += @(Get-ChildItem -LiteralPath $abs -Recurse -Filter *.asmdef -File -ErrorAction SilentlyContinue)
        }
    }
    if ($asmdefFiles.Count -eq 0) {
        throw "No asmdef found under $Root\Assets\01_Game, $Root\Assets\Editor or $Root\Assets\Tests."
    }

    $guidMap = @{}
    foreach ($mapRoot in @($Root, $Workspace)) {
        foreach ($entry in (Get-AsmdefGuidMap $mapRoot).GetEnumerator()) { $guidMap[$entry.Key] = $entry.Value }
    }

    $list = @()
    $seen = @{}
    foreach ($asmdef in $asmdefFiles) {
        $info = Read-AsmdefInfo $asmdef.FullName
        if ($seen.ContainsKey($info.Name)) {
            Write-HarnessWarning "Duplicate asmdef name '$($info.Name)'; keeping $($seen[$info.Name]), ignoring $($asmdef.FullName)."
            continue
        }
        $seen[$info.Name] = $asmdef.FullName

        $references = @()
        foreach ($reference in $info.References) {
            $resolved = Resolve-AsmdefReferenceName $reference $guidMap
            if ($resolved) { $references += $resolved }
            else { Write-HarnessWarning "Unresolved GUID reference '$reference' in $($info.Name)." }
        }

        $editorOnly = ($info.IncludePlatforms -contains 'Editor')
        $editorTemplate = $info.Name + '.csproj'
        $synthesized = -not (Test-Path -LiteralPath (Join-Path $Workspace $editorTemplate))
        if ($synthesized) {
            # A new asmdef in the other tree has no Unity-generated csproj here. Clone a
            # sibling template of the same kind; its Unity references / defines are a superset.
            if ($info.Name.StartsWith('Zombera.Tests.', [System.StringComparison]::OrdinalIgnoreCase) -and
                (Test-Path -LiteralPath (Join-Path $Workspace 'Zombera.Tests.Environment.csproj'))) {
                $editorTemplate = 'Zombera.Tests.Environment.csproj'
            } elseif ($editorOnly) {
                $editorTemplate = 'Zombera.Editor.csproj'
            } else {
                $editorTemplate = 'Zombera.Core.csproj'
            }
            if (-not (Test-Path -LiteralPath (Join-Path $Workspace $editorTemplate))) {
                throw "No csproj template for '$($info.Name)' and base template '$editorTemplate' is missing."
            }
        }

        $playerTemplate = $null
        if (-not $synthesized -and -not $editorOnly -and (Test-Path -LiteralPath (Join-Path $Workspace ($info.Name + '.Player.csproj')))) {
            $playerTemplate = $info.Name + '.Player.csproj'
        }

        $list += @{
            Name = $info.Name
            Root = Convert-ToRelative $asmdef.DirectoryName $Root
            EditorTemplate = $editorTemplate
            PlayerTemplate = $playerTemplate
            References = $references
            Synthesized = $synthesized
        }
    }
    return $list
}

function Sort-TargetsByDependency {
    param($Targets)

    $byName = @{}
    foreach ($target in $Targets) { $byName[$target.Name] = $target }

    # Kahn-style: emit a target only once every in-set asmdef dependency has been emitted,
    # so a dependent project can consume the DLL built earlier in this same run.
    $remaining = @($Targets)
    $sorted = @()
    $placed = @{}
    while ($remaining.Count -gt 0) {
        $progress = $false
        foreach ($target in @($remaining)) {
            $ready = $true
            foreach ($reference in @($target.References)) {
                if ($reference -ne $target.Name -and $byName.ContainsKey($reference) -and -not $placed.ContainsKey($reference)) {
                    $ready = $false
                    break
                }
            }
            if (-not $ready) { continue }
            $sorted += $target
            $placed[$target.Name] = $true
            $remaining = @($remaining | Where-Object { $_.Name -ne $target.Name })
            $progress = $true
        }
        if (-not $progress) {
            $left = ($remaining | ForEach-Object { $_.Name }) -join ', '
            Write-HarnessWarning "asmdef reference cycle (or unresolved in-set dependency) among: $left. Keeping discovery order."
            foreach ($target in $remaining) { $sorted += $target }
            break
        }
    }
    return $sorted
}

function Write-SourceSummary {
    param($Results)

    Write-Host ''
    $seen = @{}
    $allErrors = @()
    $totalWarnings = 0
    foreach ($result in $Results) {
        $name = $result.Name
        if ($result.Flavour -eq 'player') { $name += ' (player)' }
        Write-Host ("ASM {0} errors={1} warnings={2}" -f $name, $result.ErrorCount, $result.WarningCount)
        $totalWarnings += $result.WarningCount
        foreach ($errorItem in $result.Errors) {
            $key = Get-ErrorKey $errorItem
            if (-not $seen.ContainsKey($key)) { $seen[$key] = $true; $allErrors += $errorItem }
        }
    }
    Write-Host ("TOTAL errors={0} warnings={1}" -f $allErrors.Count, $totalWarnings)

    if ($allErrors.Count -gt 0) {
        Write-Host '--- first 30 error CS lines (paths relative to the source root) ---'
        foreach ($errorItem in @($allErrors | Select-Object -First 30)) {
            Write-Host ("{0}:{1} error {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
        }
    }

    Write-Host ("SOURCE={0}" -f $script:SourceRoot)
    Write-Host ("OUT={0}" -f $script:RunRoot)
    return $allErrors
}

function Write-Summary {
    param($BaselineResults, $OursResults, [int]$ExitCode)

    $baselineKeys = @{}
    foreach ($result in $BaselineResults) {
        foreach ($errorItem in $result.Errors) { $baselineKeys[(Get-ErrorKey $errorItem)] = $true }
    }
    $baselineWarningKeys = @{}
    foreach ($result in $BaselineResults) {
        foreach ($warningItem in $result.Warnings) { $baselineWarningKeys[(Get-ErrorKey $warningItem)] = $true }
    }

    # An error seen in both flavours is one error; count and list it once.
    $oursOnly = @()
    $known = @()
    $oursOnlyWarnings = @()
    $seenOurs = @{}
    $seenKnown = @{}
    $seenWarn = @{}
    foreach ($result in $OursResults) {
        foreach ($errorItem in $result.Errors) {
            $key = Get-ErrorKey $errorItem
            if ($baselineKeys.ContainsKey($key)) {
                if (-not $seenKnown.ContainsKey($key)) { $seenKnown[$key] = $true; $known += $errorItem }
            } elseif (-not $seenOurs.ContainsKey($key)) {
                $seenOurs[$key] = $true; $oursOnly += $errorItem
            }
        }
        foreach ($warningItem in $result.Warnings) {
            $key = Get-ErrorKey $warningItem
            if ($baselineWarningKeys.ContainsKey($key)) { continue }
            if (-not $seenWarn.ContainsKey($key)) { $seenWarn[$key] = $true; $oursOnlyWarnings += $warningItem }
        }
    }

    # Player-only errors: the assembly compiles for the editor but not for the player.
    $playerOnly = @()
    foreach ($ourResult in $OursResults) {
        if ($ourResult.Flavour -ne 'player' -or $ourResult.Errors.Count -eq 0) { continue }
        $editorKeys = @{}
        foreach ($other in $OursResults) {
            if ($other.Name -eq $ourResult.Name -and $other.Flavour -eq 'editor') {
                foreach ($errorItem in $other.Errors) { $editorKeys[(Get-ErrorKey $errorItem)] = $true }
            }
        }
        $seenPlayer = @{}
        foreach ($errorItem in $ourResult.Errors) {
            $key = Get-ErrorKey $errorItem
            if (-not $editorKeys.ContainsKey($key) -and -not $seenPlayer.ContainsKey($key)) {
                $seenPlayer[$key] = $true; $playerOnly += $errorItem
            }
        }
    }

    $records = @()
    foreach ($result in ($BaselineResults + $OursResults)) {
        $records += [pscustomobject]@{
            label     = $result.Label
            assembly  = $result.Name
            flavour   = $result.Flavour
            skipped   = $result.Skipped
            ok        = $result.Ok
            seconds   = $result.Seconds
            errors    = $result.ErrorCount
            warnings  = $result.WarningCount
            log       = $result.Log
        }
    }

    $summary = [pscustomobject]@{
        generatedUtc        = (Get-Date).ToUniversalTime().ToString('o')
        snapshotUtc         = $script:SnapshotUtc
        workspace           = $Workspace
        flavour             = $Flavour
        skipBaseline        = [bool]$SkipBaseline
        targets             = @($script:TargetSpecs | ForEach-Object { $_.Name })
        exitCode            = $ExitCode
        harnessWarnings     = @($script:HarnessWarnings)
        results             = $records
        oursOnlyErrors      = @($oursOnly)
        alsoInBaselineErrors = @($known)
        oursOnlyWarnings    = @($oursOnlyWarnings)
        playerOnlyErrors    = @($playerOnly)
        counts              = [pscustomobject]@{
            oursOnly     = $oursOnly.Count
            alsoInBaseline = $known.Count
            oursOnlyWarnings = $oursOnlyWarnings.Count
            playerOnly   = $playerOnly.Count
        }
    }
    $summary | ConvertTo-Json -Depth 6 | Set-Content -Path $script:SummaryPath -Encoding UTF8
    return $summary
}

# ---------------------------------------------------------------------------

$exitCode = 2
$baselineResults = @()
$oursResults = @()

try {
    if (-not $NetFrameworkRoot) {
        throw 'net461 reference assemblies not found in the NuGet cache (microsoft.netframework.referenceassemblies.net461).'
    }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK not found on PATH.' }

    if ($PSBoundParameters.ContainsKey('SourceRoot') -and $SourceRoot) {
        $script:SourceMode = $true
        if (-not (Test-Path -LiteralPath $SourceRoot)) { throw "SourceRoot not found: $SourceRoot" }
        $SourceRoot = (Resolve-Path -LiteralPath $SourceRoot).Path.TrimEnd('\')
        if (-not (Test-Path -LiteralPath (Join-Path $SourceRoot 'Assets'))) {
            throw "SourceRoot has no Assets folder: $($script:SourceRoot)"
        }
        $script:SourceLabel = 'src-' + (Get-NormalisedPathHash8 $script:SourceRoot)
        $script:RunRoot = Join-Path $GenDir $script:SourceLabel
        $script:OutDir = Join-Path $script:RunRoot 'out'
        $script:SummaryPath = Join-Path $script:RunRoot 'summary.json'
        $RefsDir = Join-Path $script:RunRoot 'refs'

        # Two labs may ask for the same source tree at once; the run root is shared, so
        # serialise instead of deleting each other's logs/projects mid-build.
        $mutexName = 'Local\ZomberaOfflineCompile-' + $script:SourceLabel
        $script:RunMutex = New-Object System.Threading.Mutex($false, $mutexName)
        try {
            $script:RunMutexHeld = $script:RunMutex.WaitOne([TimeSpan]::FromMinutes(20))
        } catch [System.Threading.AbandonedMutexException] {
            # A crashed prior run leaves the mutex abandoned; we now own it.
            $script:RunMutexHeld = $true
            Write-Host 'WARN  previous source-root run abandoned its lock; continuing.'
        }
        if (-not $script:RunMutexHeld) {
            throw "Timed out waiting for another '$($script:SourceLabel)' compile run (mutex $mutexName)."
        }
        Write-Host ("source lock : {0}" -f $mutexName)

        New-Item -ItemType Directory -Force -Path $GenDir | Out-Null
        if (Test-Path -LiteralPath $script:RunRoot) {
            $resolvedRun = (Resolve-Path -LiteralPath $script:RunRoot).Path
            $resolvedGen = (Resolve-Path -LiteralPath $GenDir).Path.TrimEnd('\')
            if (-not $resolvedRun.StartsWith($resolvedGen + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "Refusing to clean unexpected source-run path: $resolvedRun"
            }
            Remove-Item -Recurse -Force -LiteralPath $resolvedRun
        }
        New-Item -ItemType Directory -Force -Path $script:RunRoot | Out-Null
        New-Item -ItemType Directory -Force -Path $script:OutDir | Out-Null
        Write-Host ("source root : {0}" -f $script:SourceRoot)
        Write-Host ("source out  : {0}" -f $script:RunRoot)
    }

    if ($script:SourceMode) {
        $discovered = @(Resolve-SourceTargets $script:SourceRoot)
        if ($PSBoundParameters.ContainsKey('Targets') -and $Targets) {
            $flat = @()
            foreach ($entry in $Targets) { foreach ($part in ($entry -split ',')) { if ($part.Trim()) { $flat += $part.Trim() } } }

            # A named target must take its SOURCE dependencies with it: the point of
            # -SourceRoot is to type-check the other tree, and falling back to this
            # workspace's snapshot for a dependency fakes "missing type" errors.
            $selected = @()
            $selectedNames = @{}
            $queue = @($flat)
            while ($queue.Count -gt 0) {
                $name = $queue[0]
                $queue = @($queue | Select-Object -Skip 1)
                if ($selectedNames.ContainsKey($name)) { continue }
                $match = @($discovered | Where-Object { $_.Name -eq $name })
                if ($match.Count -eq 0) { throw "No asmdef named '$name' in source root $($script:SourceRoot)." }
                $selectedNames[$name] = $true
                $selected += $match[0]
                foreach ($reference in @($match[0].References)) {
                    if (-not $selectedNames.ContainsKey($reference) -and @($discovered | Where-Object { $_.Name -eq $reference }).Count -gt 0) {
                        $queue += $reference
                    }
                }
            }
            $script:TargetSpecs = @(Sort-TargetsByDependency $selected)
        } else {
            $script:TargetSpecs = @(Sort-TargetsByDependency $discovered)
        }
    } else {
        $script:TargetSpecs = @(Resolve-Targets ($(if ($PSBoundParameters.ContainsKey('Targets')) { $Targets } else { $DefaultTargets })))
        New-Item -ItemType Directory -Force -Path $GenDir | Out-Null
        New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null
    }

    $refIndex = Update-Snapshot

    $wantEditor = ($Flavour -eq 'Both' -or $Flavour -eq 'Editor')
    $wantPlayer = ($Flavour -eq 'Both' -or $Flavour -eq 'Player')

    if ($script:SourceMode) {
        # No HEAD baseline: every diagnostic belongs to the source tree.
        $baselineResults = @()
        $oursResults = @(Invoke-Label $script:SourceLabel $script:SourceRoot $refIndex $wantEditor $wantPlayer)
    } else {
        if (-not $SkipBaseline) {
            Update-Baseline
            $baselineResults = @(Invoke-Label 'baseline' $BaselineDir $refIndex $true $wantPlayer)
        }
        $oursResults = @(Invoke-Label 'ours' $Workspace $refIndex $wantEditor $wantPlayer)
    }

    $summary = Write-Summary $baselineResults $oursResults $exitCode

    if ($script:SourceMode) {
        $allErrors = @(Write-SourceSummary $oursResults)
        $exitCode = if ($allErrors.Count -gt 0) { 1 } else { 0 }
    } else {
        $oursOnly = @($summary.oursOnlyErrors)
        $playerOnly = @($summary.playerOnlyErrors)

        Write-Host ''
        Write-Host ("ours-only errors: {0}   also-in-baseline errors: {1}   ours-only warnings: {2}" -f $oursOnly.Count, @($summary.alsoInBaselineErrors).Count, @($summary.oursOnlyWarnings).Count)

        if ($oursOnly.Count -gt 0) {
            Write-Host '--- ours-only errors ---'
            foreach ($errorItem in $oursOnly) {
                Write-Host ("  {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
            }
        }
        if ($playerOnly.Count -gt 0) {
            Write-Host '--- player-flavour-only errors (editor-API-in-runtime leaks) ---'
            foreach ($errorItem in $playerOnly) {
                Write-Host ("  {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
            }
        }

        # Exit 2 is reserved for a harness/baseline INFRASTRUCTURE failure: a baseline target that
        # produced no diagnostics and still did not build. Baseline compile errors are data (the
        # diff exists to tolerate them), not a harness failure.
        $baselineBroken = $false
        foreach ($result in $baselineResults) {
            if (-not $result.Ok -and -not $result.Skipped -and $result.ErrorCount -eq 0) { $baselineBroken = $true }
        }

        if ($baselineBroken) { $exitCode = 2 }
        elseif ($oursOnly.Count -gt 0) { $exitCode = 1 }
        else { $exitCode = 0 }
    }

    # Rewrite the summary with the final exit code.
    $summary.exitCode = $exitCode
    $summary | ConvertTo-Json -Depth 6 | Set-Content -Path $script:SummaryPath -Encoding UTF8
}
catch {
    Write-Host ("HARNESS FAILURE: " + $_.Exception.Message)
    Write-Host $_.ScriptStackTrace
    $exitCode = if ($script:SourceMode) { 1 } else { 2 }
}
finally {
    if ($script:RunMutexHeld -and $script:RunMutex) {
        try { [void]$script:RunMutex.ReleaseMutex() } catch { }
        $script:RunMutexHeld = $false
    }
    if ($script:RunMutex) { $script:RunMutex.Dispose(); $script:RunMutex = $null }
}

exit $exitCode






