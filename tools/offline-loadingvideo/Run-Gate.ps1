<#
  Offline gate for the staged loading-screen video patch (Windows PowerShell 5.1).

  It never writes into A:\Zombera's Assets, Library, ProjectSettings, root csproj files or scenes.
  All scratch output goes under artifacts\loading-video\gate, and the staged patch is read from
  artifacts\loading-video\patch.

  Usage:
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-loadingvideo\Run-Gate.ps1

  Exit: 0 when every check passes, 1 otherwise.
#>
[CmdletBinding()]
param(
    [string]$LiveRoot = 'A:\Zombera',
    # Pre-patch 08_UI sources. Defaults to the live folder; pass a `git archive HEAD` export once the patch is applied live.
    # (Not named BaselineUi: PowerShell names are case-insensitive and $baselineUi is the tree-copy path below.)
    [string]$PrePatchUi,
    [string]$UnityManaged = 'C:\Program Files\Unity\Hub\Editor\6000.3.10f1-x86_64\Editor\Data\Managed\UnityEngine'
)

$ErrorActionPreference = 'Stop'
$script:MsbuildNs = 'http://schemas.microsoft.com/developer/msbuild/2003'

$LiveRoot = (Resolve-Path -LiteralPath $LiveRoot).Path
$RepoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$GateRoot = Join-Path $RepoRoot 'artifacts\loading-video\gate'
$PatchRoot = Join-Path $RepoRoot 'artifacts\loading-video\patch'
$Logs = Join-Path $GateRoot 'logs'
$Refs = Join-Path $GateRoot 'refs'
$TreeRoot = Join-Path $GateRoot 'tree'
$GenRoot = Join-Path $GateRoot 'gen'
$BuildRoot = Join-Path $GateRoot 'build'
$LiveScriptAssemblies = Join-Path $LiveRoot 'Library\ScriptAssemblies'
$LiveUi = Join-Path $LiveRoot 'Assets\01_Game\08_UI'
if (-not [string]::IsNullOrWhiteSpace($PrePatchUi)) { $LiveUi = (Resolve-Path -LiteralPath $PrePatchUi).Path }

New-Item -ItemType Directory -Force -Path $GateRoot | Out-Null
$GateFull = [System.IO.Path]::GetFullPath($GateRoot).TrimEnd('\') + '\'

function Reset-GateDirectory {
    param([string]$Path)

    $full = [System.IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($GateFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to reset a directory outside the gate root: $full"
    }
    if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $Path | Out-Null
}

foreach ($dir in @($Logs, $TreeRoot, $GenRoot, $BuildRoot)) { Reset-GateDirectory $dir }
New-Item -ItemType Directory -Force -Path $Refs | Out-Null

$script:GateLog = Join-Path $Logs 'gate.log'
$script:GateChecks = New-Object System.Collections.ArrayList

function Add-CheckResult {
    param([string]$Name, [bool]$Ok, [string]$Detail)

    $oneLine = ($Detail -replace "`r", ' ' -replace "`n", ' ').Trim()
    $state = if ($Ok) { 'PASS' } else { 'FAIL' }
    $line = '{0,-24} {1}  {2}' -f $Name, $state, $oneLine
    Write-Host $line
    Add-Content -LiteralPath $script:GateLog -Value $line -Encoding UTF8
    [void]$script:GateChecks.Add([pscustomobject]@{ Name = $Name; Ok = $Ok; Detail = $oneLine })
}

function Get-LineCount {
    param([string]$Path)

    $text = [System.IO.File]::ReadAllText($Path)
    if ($text.Length -eq 0) { return 0 }

    $count = [regex]::Matches($text, "`n").Count
    if (-not $text.EndsWith("`n")) { $count++ }
    return $count
}

function Get-SourceFiles {
    param([string]$Root)

    if (-not (Test-Path -LiteralPath $Root)) { return @() }
    return @(Get-ChildItem -LiteralPath $Root -Recurse -Filter *.cs -File |
        Sort-Object FullName | ForEach-Object { $_.FullName })
}

function Copy-SourceTree {
    param([string]$SourceRoot, [string]$DestinationRoot)

    if (-not (Test-Path -LiteralPath $SourceRoot)) { return 0 }

    $sourceFull = (Resolve-Path -LiteralPath $SourceRoot).Path
    $copied = 0
    foreach ($file in Get-ChildItem -LiteralPath $sourceFull -Recurse -Filter *.cs -File) {
        $relative = $file.FullName.Substring($sourceFull.Length).TrimStart('\')
        $destination = Join-Path $DestinationRoot $relative
        $parent = Split-Path -Parent $destination
        New-Item -ItemType Directory -Force -Path $parent | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination -Force
        $copied++
    }
    return $copied
}

function Get-RelativePath {
    param([string]$Root, [string]$Path)

    $rootFull = (Resolve-Path -LiteralPath $Root).Path
    return $Path.Substring($rootFull.Length).TrimStart('\')
}

function Set-ProjectProperty {
    param($Doc, $Ns, [string]$Name, [string]$Value)

    $nodes = @($Doc.SelectNodes("//m:PropertyGroup/m:$Name", $Ns))
    if ($nodes.Count -gt 0) {
        foreach ($node in $nodes) { $node.InnerText = $Value }
        return
    }
    $group = $Doc.SelectSingleNode('//m:PropertyGroup', $Ns)
    $element = $Doc.CreateElement($Name, $script:MsbuildNs)
    $element.InnerText = $Value
    [void]$group.AppendChild($element)
}

function Add-Reference {
    param($Doc, $ItemGroup, $Ns, [string]$Name, [string]$HintPath)

    if (-not (Test-Path -LiteralPath $HintPath)) { throw "Reference '$Name' not found: $HintPath" }

    $existing = $Doc.SelectSingleNode("//m:Reference[@Include='$Name']", $Ns)
    if (-not $existing) {
        $existing = $Doc.CreateElement('Reference', $script:MsbuildNs)
        $existing.SetAttribute('Include', $Name)
        [void]$ItemGroup.AppendChild($existing)
    }

    $hint = $existing.SelectSingleNode('m:HintPath', $Ns)
    if (-not $hint) {
        $hint = $Doc.CreateElement('HintPath', $script:MsbuildNs)
        [void]$existing.AppendChild($hint)
    }
    $hint.InnerText = $HintPath

    $private = $existing.SelectSingleNode('m:Private', $Ns)
    if (-not $private) {
        $private = $Doc.CreateElement('Private', $script:MsbuildNs)
        [void]$existing.AppendChild($private)
    }
    $private.InnerText = 'False'
}

function New-GateProject {
    param(
        [string]$TemplatePath,
        [string]$Label,
        [string]$AssemblyName,
        [string[]]$Files,
        [switch]$MapTemplateProjectReferences,
        [hashtable]$ExtraReferences
    )

    if (-not (Test-Path -LiteralPath $TemplatePath)) { throw "Template not found: $TemplatePath" }

    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.Load($TemplatePath)

    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)

    $projectDir = Join-Path (Join-Path $GenRoot $Label) $AssemblyName
    New-Item -ItemType Directory -Force -Path $projectDir | Out-Null
    $outDir = Join-Path (Join-Path $BuildRoot $Label) 'out'
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    Set-ProjectProperty $doc $ns 'AssemblyName' $AssemblyName
    Set-ProjectProperty $doc $ns 'RootNamespace' $AssemblyName
    Set-ProjectProperty $doc $ns 'TargetFrameworkVersion' 'v4.6.1'
    Set-ProjectProperty $doc $ns 'TargetFrameworkRootPath' $script:NetFrameworkRoot
    Set-ProjectProperty $doc $ns 'OutputPath' ($outDir.TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'IntermediateOutputPath' ((Join-Path $projectDir 'obj').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'TreatWarningsAsErrors' 'False'

    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    $dependencyNames = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $nameNode = $node.SelectSingleNode('m:Name', $ns)
        if ($nameNode) { $dependencyNames += $nameNode.InnerText }
        [void]$node.ParentNode.RemoveChild($node)
    }

    foreach ($referenceNode in @($doc.SelectNodes('//m:Reference', $ns))) {
        $private = $referenceNode.SelectSingleNode('m:Private', $ns)
        if (-not $private) {
            $private = $doc.CreateElement('Private', $script:MsbuildNs)
            [void]$referenceNode.AppendChild($private)
        }
        $private.InnerText = 'False'

        # The Unity template points package references at the live ScriptAssemblies folder too.
        # Retarget every one of those at the private snapshot, never at the live folder.
        $hint = $referenceNode.SelectSingleNode('m:HintPath', $ns)
        if ($hint -and $hint.InnerText.StartsWith($LiveScriptAssemblies, [System.StringComparison]::OrdinalIgnoreCase)) {
            $fileName = [System.IO.Path]::GetFileName($hint.InnerText)
            $snapshotPath = Join-Path $Refs $fileName
            if (-not (Test-Path -LiteralPath $snapshotPath)) {
                throw "Snapshot is missing reference '$fileName' ($snapshotPath)"
            }
            $hint.InnerText = $snapshotPath
        }
    }

    $importNode = $doc.SelectSingleNode('//m:Import', $ns)
    $referenceItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($referenceItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($referenceItems) }

    if ($MapTemplateProjectReferences) {
        foreach ($dependency in $dependencyNames) {
            if ($dependency -eq $AssemblyName) { continue }
            $hint = Join-Path $Refs ($dependency + '.dll')
            if (-not (Test-Path -LiteralPath $hint)) {
                throw "Snapshot is missing ProjectReference '$dependency' ($hint)"
            }
            Add-Reference $doc $referenceItems $ns $dependency $hint
        }
    }

    if ($ExtraReferences) {
        foreach ($name in $ExtraReferences.Keys) {
            Add-Reference $doc $referenceItems $ns $name $ExtraReferences[$name]
        }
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
        throw "Template $TemplatePath has no Microsoft.CSharp.targets import."
    }

    $projectPath = Join-Path $projectDir ($AssemblyName + '.csproj')
    $doc.Save($projectPath)

    $projectText = [System.IO.File]::ReadAllText($projectPath)
    if ($projectText.IndexOf($LiveScriptAssemblies, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "Generated project references the live ScriptAssemblies folder: $projectPath"
    }
    return $projectPath
}

function Get-BuildDiagnostics {
    param([string]$LogPath)

    $errors = @()
    $warnings = @()
    $seen = @{}
    $summaryErrors = $null
    $summaryWarnings = $null
    $pattern = '^(?<file>.*?)\((?<line>\d+),(?<col>\d+)\):\s+(?<kind>error|warning)\s+(?<code>[A-Z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    if (Test-Path -LiteralPath $LogPath) {
        foreach ($line in [System.IO.File]::ReadAllLines($LogPath)) {
            $summary = [regex]::Match($line, '^\s*(?<count>\d+)\s+(?<kind>Warning|Error)\(s\)\s*$')
            if ($summary.Success) {
                if ($summary.Groups['kind'].Value -eq 'Warning') {
                    $summaryWarnings = [int]$summary.Groups['count'].Value
                } else {
                    $summaryErrors = [int]$summary.Groups['count'].Value
                }
                continue
            }

            $match = [regex]::Match($line, $pattern)
            if (-not $match.Success) { continue }

            $key = $match.Groups['code'].Value + '|' + $match.Groups['file'].Value + '|' +
                   $match.Groups['line'].Value + '|' + $match.Groups['message'].Value
            if ($seen.ContainsKey($key)) { continue }
            $seen[$key] = $true

            if ($match.Groups['kind'].Value -eq 'error') { $errors += $line }
            else { $warnings += $line }
        }
    }

    # MSBuild's summary is the authoritative count; the diagnostic lines are only a fallback
    # for a build that aborted before printing one.
    $errorCount = if ($null -ne $summaryErrors) { $summaryErrors } else { $errors.Count }
    $warningCount = if ($null -ne $summaryWarnings) { $summaryWarnings } else { $warnings.Count }
    return [pscustomobject]@{ ErrorCount = $errorCount; WarningCount = $warningCount }
}

function Invoke-GateBuild {
    param([string]$ProjectPath, [string]$LogPath)

    $output = & dotnet build $ProjectPath -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $exitCode = $LASTEXITCODE
    if ($null -eq $output) { Set-Content -LiteralPath $LogPath -Value '' -Encoding UTF8 }
    else { $output | Set-Content -LiteralPath $LogPath -Encoding UTF8 }

    $diag = Get-BuildDiagnostics $LogPath
    return [pscustomobject]@{
        ExitCode = $exitCode
        ErrorCount = $diag.ErrorCount
        WarningCount = $diag.WarningCount
        LogPath = $LogPath
    }
}

function Invoke-UICompile {
    param([string]$Label, [string]$SourceRoot)

    $files = @(Get-SourceFiles $SourceRoot)
    if ($files.Count -eq 0) { throw "No .cs files under $SourceRoot" }

    $project = New-GateProject -TemplatePath (Join-Path $LiveRoot 'Zombera.UI.csproj') -Label $Label `
        -AssemblyName 'Zombera.UI' -Files $files -MapTemplateProjectReferences
    $logPath = Join-Path $Logs ("compile-$Label.log")
    $result = Invoke-GateBuild $project $logPath
    $result | Add-Member -NotePropertyName ProjectPath -NotePropertyValue $project -Force
    $result | Add-Member -NotePropertyName DllPath -NotePropertyValue `
        (Join-Path (Join-Path $BuildRoot $Label) 'out\Zombera.UI.dll') -Force
    return $result
}

function Invoke-SlotCompile {
    $scriptPaths = @(
        (Join-Path $PatchRoot 'AgentScripts\CreateLoadingScreenVideoPrefab.cs'),
        (Join-Path $PatchRoot 'AgentScripts\IntroSlotProbe.cs')
    )
    foreach ($scriptPath in $scriptPaths) {
        if (-not (Test-Path -LiteralPath $scriptPath)) { throw "Slot script not found: $scriptPath" }
    }

    $uiDll = Join-Path $BuildRoot 'patched\out\Zombera.UI.dll'
    if (-not (Test-Path -LiteralPath $uiDll)) {
        throw "Patched Zombera.UI.dll is missing; the patched compile must pass first"
    }

    $extra = @{ 'Zombera.UI' = $uiDll }
    foreach ($name in @('Unity.InputSystem', 'Zombera.Core', 'Zombera.World')) {
        $referencePath = Join-Path $Refs ($name + '.dll')
        if (-not (Test-Path -LiteralPath $referencePath)) {
            throw "Slot probe needs reference '$name', missing from the snapshot: $referencePath"
        }
        $extra[$name] = $referencePath
    }

    $project = New-GateProject -TemplatePath (Join-Path $LiveRoot 'Zombera.Editor.csproj') `
        -Label 'slot' -AssemblyName 'Gate.LoadingVideo.Editor' -Files $scriptPaths -ExtraReferences $extra
    return Invoke-GateBuild $project (Join-Path $Logs 'compile-slot.log')
}

# --- prerequisites ---------------------------------------------------------

if (-not (Test-Path -LiteralPath $LiveScriptAssemblies)) {
    Add-CheckResult 'refs-snapshot' $false "missing $LiveScriptAssemblies"
} else {
    try {
        $liveNewest = Get-ChildItem -LiteralPath $LiveScriptAssemblies -Filter *.dll -File |
            Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
        if (-not $liveNewest) { throw "no DLLs under $LiveScriptAssemblies" }

        $snapshotNewest = Get-ChildItem -LiteralPath $Refs -Filter *.dll -File -ErrorAction SilentlyContinue |
            Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
        $refreshed = $false
        if (-not $snapshotNewest -or $snapshotNewest.LastWriteTimeUtc -lt $liveNewest.LastWriteTimeUtc) {
            Copy-Item -Path (Join-Path $LiveScriptAssemblies '*.dll') -Destination $Refs -Force
            $refreshed = $true
        }

        $snapshotCount = @(Get-ChildItem -LiteralPath $Refs -Filter *.dll -File).Count
        if ($snapshotCount -eq 0) { throw "snapshot is empty after refresh" }

        $state = if ($refreshed) { 'refreshed' } else { 'current' }
        Add-CheckResult 'refs-snapshot' $true "$snapshotCount DLLs ($state)"
    } catch {
        Add-CheckResult 'refs-snapshot' $false $_.Exception.Message
    }
}

$netFrameworkCandidates = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.netframework.referenceassemblies.net461') `
    -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending
$script:NetFrameworkRoot = $null
foreach ($candidate in $netFrameworkCandidates) {
    $buildDir = Join-Path $candidate.FullName 'build'
    if (Test-Path (Join-Path $buildDir '.NETFramework\v4.6.1\mscorlib.dll')) {
        $script:NetFrameworkRoot = (Resolve-Path $buildDir).Path.TrimEnd('\') + '\'
        break
    }
}
if (-not $script:NetFrameworkRoot) {
    Add-CheckResult 'compile-ui' $false 'net461 reference assemblies not found in the NuGet cache'
    exit 1
}

# --- tree copy -------------------------------------------------------------

$baselineUi = Join-Path $TreeRoot 'baseline\Assets\01_Game\08_UI'
$patchedUi = Join-Path $TreeRoot 'patched\Assets\01_Game\08_UI'
$patchUi = Join-Path $PatchRoot 'Assets\01_Game\08_UI'
try {
    if (-not (Test-Path -LiteralPath $LiveUi)) { throw "missing $LiveUi" }
    if (-not (Test-Path -LiteralPath $patchUi)) { throw "missing $patchUi" }

    $baselineCopied = Copy-SourceTree $LiveUi $baselineUi
    $patchedCopied = Copy-SourceTree $LiveUi $patchedUi
    $overlayCopied = Copy-SourceTree $patchUi $patchedUi

    $baselineCount = @(Get-ChildItem -LiteralPath $baselineUi -Recurse -Filter *.cs -File).Count
    $patchedCount = @(Get-ChildItem -LiteralPath $patchedUi -Recurse -Filter *.cs -File).Count
    $videoFile = Join-Path $patchedUi 'Scripts\Menus\LoadingScreenVideo.cs'
    $partialFile = Join-Path $patchedUi 'Scripts\Menus\LoadingScreenOverlay.Video.cs'

    if ($baselineCopied -le 0 -or $patchedCopied -le 0 -or $overlayCopied -le 0) {
        throw "copy counts baseline=$baselineCopied patched=$patchedCopied overlay=$overlayCopied"
    }
    if (-not (Test-Path -LiteralPath $videoFile) -or -not (Test-Path -LiteralPath $partialFile)) {
        throw "patched tree is missing the new video files"
    }

    Add-CheckResult 'tree-copy' $true "baseline=$baselineCount patched=$patchedCount overlay=$overlayCopied"
} catch {
    Add-CheckResult 'tree-copy' $false $_.Exception.Message
}

# --- compile both labels ---------------------------------------------------

$baselineResult = $null
$patchedResult = $null
try {
    $baselineResult = Invoke-UICompile 'baseline' $baselineUi
    $patchedResult = Invoke-UICompile 'patched' $patchedUi

    $ok = $baselineResult.ExitCode -eq 0 -and $patchedResult.ExitCode -eq 0 -and
          $baselineResult.ErrorCount -eq 0 -and $patchedResult.ErrorCount -eq 0 -and
          $patchedResult.WarningCount -le $baselineResult.WarningCount
    $detail = "baseline errors=$($baselineResult.ErrorCount) warnings=$($baselineResult.WarningCount); " +
              "patched errors=$($patchedResult.ErrorCount) warnings=$($patchedResult.WarningCount)"
    Add-CheckResult 'compile-ui' $ok $detail
} catch {
    Add-CheckResult 'compile-ui' $false $_.Exception.Message
}

# --- slot editor script ----------------------------------------------------

try {
    $slotResult = Invoke-SlotCompile
    $ok = $slotResult.ExitCode -eq 0 -and $slotResult.ErrorCount -eq 0
    Add-CheckResult 'compile-slot-script' $ok ("errors={0} warnings={1}" -f $slotResult.ErrorCount, $slotResult.WarningCount)
} catch {
    Add-CheckResult 'compile-slot-script' $false $_.Exception.Message
}

# --- dependents ------------------------------------------------------------
# Every project whose Unity csproj references Zombera.UI is compiled from the LIVE sources twice: once against the
# baseline Zombera.UI.dll, once against the patched one. The patch must not add a single error or warning to any of
# them. Sources stay where they are (read only); only the generated csproj and build output land under the gate.

$DependentTemplates = @('Assembly-CSharp', 'Assembly-CSharp-Editor', 'Zombera.Editor', 'Zombera.World',
    'Zombera.World.City.Editor', 'Zombera.Tests.Social.Host')

function Get-TemplateSources {
    param([string]$TemplatePath)

    $doc = New-Object System.Xml.XmlDocument
    $doc.Load($TemplatePath)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)
    $files = @()
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) {
        $path = Join-Path $LiveRoot $node.GetAttribute('Include')
        if (Test-Path -LiteralPath $path) { $files += $path }
    }
    return $files
}

function Invoke-DependentCompile {
    param([string]$Name, [string]$Label, [string]$UiDll)

    $template = Join-Path $LiveRoot ($Name + '.csproj')
    $files = @(Get-TemplateSources $template)
    if ($files.Count -eq 0) { throw "no sources in $template" }

    $project = New-GateProject -TemplatePath $template -Label ("dep-$Label-$Name") -AssemblyName $Name `
        -Files $files -MapTemplateProjectReferences -ExtraReferences @{ 'Zombera.UI' = $UiDll }
    return Invoke-GateBuild $project (Join-Path $Logs ("dep-$Label-$Name.log"))
}

try {
    if (-not $baselineResult -or -not $patchedResult) { throw 'compile-ui did not produce both DLLs' }
    $parts = @()
    $allOk = $true
    foreach ($name in $DependentTemplates) {
        $before = Invoke-DependentCompile $name 'baseline' $baselineResult.DllPath
        $after = Invoke-DependentCompile $name 'patched' $patchedResult.DllPath
        $same = $after.ErrorCount -le $before.ErrorCount -and $after.WarningCount -le $before.WarningCount -and
                $after.ErrorCount -eq 0
        if (-not $same) { $allOk = $false }
        $parts += ('{0} e{1}/w{2}->e{3}/w{4}' -f $name, $before.ErrorCount, $before.WarningCount,
            $after.ErrorCount, $after.WarningCount)
    }
    Add-CheckResult 'compile-dependents' $allOk ($parts -join '; ')
} catch {
    Add-CheckResult 'compile-dependents' $false $_.Exception.Message
}

# --- negative control ------------------------------------------------------

try {
    $brokenUi = Join-Path $TreeRoot 'broken\Assets\01_Game\08_UI'
    [void](Copy-SourceTree $patchedUi $brokenUi)

    $brokenFile = Join-Path $brokenUi 'Scripts\Menus\LoadingScreenVideo.cs'
    $brokenText = [System.IO.File]::ReadAllText($brokenFile)
    $lastBrace = $brokenText.LastIndexOf('}')
    if ($lastBrace -lt 0) { throw "cannot find namespace close in $brokenFile" }

    $addition = "`n    internal sealed class __GateBroken`n    {`n        private void M()`n        {`n            int x = `"no`";`n        }`n    }"
    $brokenText = $brokenText.Substring(0, $lastBrace) + $addition + $brokenText.Substring($lastBrace)
    [System.IO.File]::WriteAllText($brokenFile, $brokenText, (New-Object System.Text.UTF8Encoding($false)))

    $brokenResult = Invoke-UICompile 'broken' $brokenUi
    $brokenLog = [System.IO.File]::ReadAllText($brokenResult.LogPath)
    $expectedError = $brokenLog.IndexOf('CS0029', [System.StringComparison]::OrdinalIgnoreCase) -ge 0
    $ok = $brokenResult.ExitCode -ne 0 -and $brokenResult.ErrorCount -gt 0 -and $expectedError
    Add-CheckResult 'negative-control' $ok ("expected build failure observed: exit={0} errors={1} CS0029={2}" -f `
        $brokenResult.ExitCode, $brokenResult.ErrorCount, $expectedError)
} catch {
    Add-CheckResult 'negative-control' $false $_.Exception.Message
}

# --- line limits -----------------------------------------------------------

try {
    $changedFiles = @(
        @{ Relative = 'Assets\01_Game\08_UI\Scripts\Menus\LoadingScreenOverlay.cs'; Label = 'overlay'; MaxGrowth = 11 },
        @{ Relative = 'Assets\01_Game\08_UI\Scripts\Menus\MainMenuController.StartFlow.cs'; Label = 'StartFlow'; MaxGrowth = 10 },
        @{ Relative = 'Assets\01_Game\08_UI\Scripts\Menus\MainMenuController.InputFallback.cs'; Label = 'InputFallback'; MaxGrowth = 2 }
    )
    $changedSet = @{}
    foreach ($entry in $changedFiles) { $changedSet[$entry.Relative] = $true }

    $newFiles = @(Get-ChildItem -LiteralPath $PatchRoot -Recurse -Filter *.cs -File |
        Where-Object { -not $changedSet.ContainsKey((Get-RelativePath $PatchRoot $_.FullName)) } |
        Sort-Object FullName)

    $ok = $true
    $parts = @()
    foreach ($file in $newFiles) {
        $count = Get-LineCount $file.FullName
        $parts += ("{0}={1}" -f $file.Name, $count)
        if ($count -ge 500) { $ok = $false }
    }
    if ($newFiles.Count -eq 0) { $ok = $false; $parts += 'no-new-cs-files' }

    # The three changed files are measured against HEAD, not against the live tree, which already carries the
    # previous loading-video patch. Only this patch's own growth is budgeted.
    foreach ($entry in $changedFiles) {
        $patchedPath = Join-Path $PatchRoot $entry.Relative
        if (-not (Test-Path -LiteralPath $patchedPath)) { throw "missing $patchedPath" }

        $relativeGit = $entry.Relative.Replace('\', '/')
        $headText = & git -C $LiveRoot show ("HEAD:" + $relativeGit) 2>$null
        if ($LASTEXITCODE -ne 0) { throw "git show HEAD:$relativeGit failed" }
        $headLines = @($headText).Count
        $patchedLines = Get-LineCount $patchedPath
        $growth = $patchedLines - $headLines
        $parts += ("{0} {1}->{2} (+{3})" -f $entry.Label, $headLines, $patchedLines, $growth)
        if ($growth -gt $entry.MaxGrowth) { $ok = $false }
    }

    Add-CheckResult 'line-limits' $ok ($parts -join '; ')
} catch {
    Add-CheckResult 'line-limits' $false $_.Exception.Message
}

# --- diff scope ------------------------------------------------------------

try {
    $diffPath = Join-Path $RepoRoot 'artifacts\loading-video\loading-video.patch'
    if (-not (Test-Path -LiteralPath $diffPath)) { throw "missing $diffPath" }

    $expectedPaths = @(
        'Assets/01_Game/08_UI/Scripts/Menus/LoadingScreenOverlay.cs',
        'Assets/01_Game/08_UI/Scripts/Menus/MainMenuController.StartFlow.cs',
        'Assets/01_Game/08_UI/Scripts/Menus/MainMenuController.InputFallback.cs',
        'Assets/01_Game/08_UI/Scripts/Menus/LoadingScreenVideo.cs',
        'Assets/01_Game/08_UI/Scripts/Menus/LoadingScreenOverlay.Video.cs',
        'Assets/01_Game/08_UI/Scripts/Menus/NewGameIntroTiming.cs',
        'Assets/01_Game/08_UI/Scripts/Menus/NewGameIntro.cs'
    )
    $existingPaths = @(
        'Assets/01_Game/08_UI/Scripts/Menus/LoadingScreenOverlay.cs',
        'Assets/01_Game/08_UI/Scripts/Menus/MainMenuController.StartFlow.cs',
        'Assets/01_Game/08_UI/Scripts/Menus/MainMenuController.InputFallback.cs'
    )

    $diffText = [System.IO.File]::ReadAllText($diffPath)
    $stats = @{}
    $current = $null
    foreach ($line in ($diffText -split "`r?`n")) {
        if ($line.StartsWith('+++ ')) {
            $path = $line.Substring(4).Trim()
            if ($path -eq '/dev/null') { $current = $null; continue }
            if ($path.StartsWith('b/')) { $path = $path.Substring(2) }
            $current = $path
            if (-not $stats.ContainsKey($path)) { $stats[$path] = @{ Added = 0; Removed = 0 } }
            continue
        }
        if ($null -eq $current -or $line.StartsWith('--- ')) { continue }
        if ($line.StartsWith('+')) { $stats[$current].Added++ }
        elseif ($line.StartsWith('-')) { $stats[$current].Removed++ }
    }

    $touched = @($stats.Keys | Sort-Object)
    $expectedSorted = @($expectedPaths | Sort-Object)
    $exact = $touched.Count -eq $expectedSorted.Count -and
        @($touched | Where-Object { $expectedSorted -notcontains $_ }).Count -eq 0

    $ok = $exact
    $parts = @()
    foreach ($path in $existingPaths) {
        $leaf = Split-Path -Leaf $path
        if (-not $stats.ContainsKey($path)) { $ok = $false; $parts += ($leaf + '=missing'); continue }
        $parts += ("{0} +{1}/-{2}" -f $leaf, $stats[$path].Added, $stats[$path].Removed)
    }
    if (-not $exact) { $parts += ('files=' + ($touched -join ',')) }

    Add-CheckResult 'diff-scope' $ok ("{0}; touched={1}" -f ($parts -join '; '), $touched.Count)
} catch {
    Add-CheckResult 'diff-scope' $false $_.Exception.Message
}

# --- video flags -----------------------------------------------------------

try {
    $videoSource = Join-Path $PatchRoot 'Assets\01_Game\08_UI\Scripts\Menus\LoadingScreenVideo.cs'
    $slotSource = Join-Path $PatchRoot 'AgentScripts\CreateLoadingScreenVideoPrefab.cs'
    if (-not (Test-Path -LiteralPath $videoSource)) { throw "missing $videoSource" }
    if (-not (Test-Path -LiteralPath $slotSource)) { throw "missing $slotSource" }

    $videoText = [System.IO.File]::ReadAllText($videoSource)
    $slotText = [System.IO.File]::ReadAllText($slotSource)

    $loopDefault = [regex]::IsMatch($videoText, '_loop\s*=\s*false\s*;')
    $audioDefault = [regex]::IsMatch($videoText, '_playAudio\s*=\s*false\s*;')
    $loadDefault = [regex]::IsMatch($videoText, '_playDuringLoad\s*=\s*false\s*;')
    $introDefault = [regex]::IsMatch($videoText, '_playAsNewGameIntro\s*=\s*true\s*;')
    $slotLoop = [regex]::IsMatch($slotText, 'FindProperty\("_loop"\)\.boolValue\s*=\s*false\s*;')
    $slotAudio = [regex]::IsMatch($slotText, 'FindProperty\("_playAudio"\)\.boolValue\s*=\s*false\s*;')
    $slotLoad = [regex]::IsMatch($slotText, 'FindProperty\("_playDuringLoad"\)\.boolValue\s*=\s*false\s*;')
    $slotIntro = [regex]::IsMatch($slotText, 'FindProperty\("_playAsNewGameIntro"\)\.boolValue\s*=\s*true\s*;')
    $slotSummary = $slotText.IndexOf('duringLoad=False intro=True', [System.StringComparison]::Ordinal) -ge 0

    $ok = $loopDefault -and $audioDefault -and $loadDefault -and $introDefault -and
          $slotLoop -and $slotAudio -and $slotLoad -and $slotIntro -and $slotSummary
    $flagDetail = ("defaults loop:{0} audio:{1} duringLoad:{2} intro:{3}; " +
        "slot loop:{4} audio:{5} duringLoad:{6} intro:{7} summary:{8}") -f `
        $loopDefault, $audioDefault, $loadDefault, $introDefault, `
        $slotLoop, $slotAudio, $slotLoad, $slotIntro, $slotSummary
    Add-CheckResult 'video-flags' $ok $flagDetail
} catch {
    Add-CheckResult 'video-flags' $false $_.Exception.Message
}

# --- intro timing tests ----------------------------------------------------
# Compiles the staged NewGameIntroTiming.cs alone (no UnityEngine reference) and runs the offline NUnit suite.

try {
    $testProject = Join-Path $RepoRoot 'artifacts\loading-video\intro-tests\IntroTimingTests.csproj'
    if (-not (Test-Path -LiteralPath $testProject)) { throw "missing $testProject" }

    $testOutput = & dotnet test $testProject -nologo -v:minimal 2>&1
    $testExit = $LASTEXITCODE
    $testText = ($testOutput | Out-String)
    Set-Content -LiteralPath (Join-Path $Logs 'intro-timing-tests.log') -Value $testText -Encoding UTF8

    $passedMatch = [regex]::Match($testText, 'Passed:\s*(\d+)')
    $failedMatch = [regex]::Match($testText, 'Failed:\s*(\d+)')
    $totalMatch = [regex]::Match($testText, 'Total:\s*(\d+)')
    $passed = if ($passedMatch.Success) { [int]$passedMatch.Groups[1].Value } else { 0 }
    $failedTests = if ($failedMatch.Success) { [int]$failedMatch.Groups[1].Value } else { 0 }
    $totalTests = if ($totalMatch.Success) { [int]$totalMatch.Groups[1].Value } else { 0 }

    $ok = $testExit -eq 0 -and $failedTests -eq 0 -and $totalTests -gt 0 -and $passed -eq $totalTests
    Add-CheckResult 'intro-timing-tests' $ok ("passed={0}/{1} failed={2} exit={3}" -f `
        $passed, $totalTests, $failedTests, $testExit)
} catch {
    Add-CheckResult 'intro-timing-tests' $false $_.Exception.Message
}

# --- apply check -----------------------------------------------------------
# The incremental patch is CURRENT LIVE tree -> final. --check only reads; nothing in the live tree is written.

try {
    $incrementalPatch = Join-Path $RepoRoot 'artifacts\loading-video\loading-video.incremental.patch'
    if (-not (Test-Path -LiteralPath $incrementalPatch)) { throw "missing $incrementalPatch" }

    Push-Location $LiveRoot
    try {
        $applyOutput = & git apply --check $incrementalPatch 2>&1
        $applyExit = $LASTEXITCODE
    } finally {
        Pop-Location
    }

    $detail = if ($applyExit -eq 0) { 'clean' } else { (($applyOutput | Out-String).Trim()) }
    Add-CheckResult 'apply-check' ($applyExit -eq 0) ("exit={0} {1}" -f $applyExit, $detail)
} catch {
    Add-CheckResult 'apply-check' $false $_.Exception.Message
}

# --- video file ------------------------------------------------------------
# The staged clip must be what VideoPlayer plays reliably on Windows: H.264 Constrained Baseline, no B-frames,
# 8-bit 4:2:0, square pixels, the cropped 1080p cut, and no audio track. Its timestamps must also be strictly
# presentation-ordered (pts == dts) with one exact 1/24 s step per frame, because a skewed stream froze on
# frame 0 once already. Watermark removal itself is proven by eye: artifacts\loading-video\crop-proof\after-*.png.

try {
    $clip = Join-Path $PSScriptRoot '..\..\artifacts\loading-video\Loading_Screen_h264.mp4'
    $ffprobe = Get-Command ffprobe -ErrorAction SilentlyContinue
    if (-not $ffprobe) { throw 'ffprobe not on PATH' }

    $probe = & $ffprobe.Source -v error -select_streams v:0 `
        -show_entries stream=codec_name,profile,has_b_frames,pix_fmt,width,height,sample_aspect_ratio,nb_frames `
        -of default=nw=1 $clip
    $info = @{}
    foreach ($line in $probe) {
        $kv = "$line" -split '=', 2
        if ($kv.Count -eq 2) { $info[$kv[0]] = $kv[1].Trim() }
    }

    $audioProbe = @(& $ffprobe.Source -v error -select_streams a -show_entries stream=index -of csv=p=0 $clip)
    $audioStreams = @($audioProbe | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count

    $interval = 1.0 / 24.0
    $tolerance = 0.0007
    $invariant = [System.Globalization.CultureInfo]::InvariantCulture
    $packets = @(& $ffprobe.Source -v error -select_streams v:0 `
        -show_entries packet=pts_time,dts_time -of csv=p=0 $clip)

    $ptsValues = New-Object System.Collections.Generic.List[double]
    $ptsNotDts = 0
    $badPackets = 0
    foreach ($line in $packets) {
        $parts = "$line" -split ','
        if ($parts.Count -ne 2) { $badPackets++; continue }

        $pts = 0.0
        $dts = 0.0
        if (-not [double]::TryParse($parts[0], [System.Globalization.NumberStyles]::Float, $invariant, [ref]$pts) -or
            -not [double]::TryParse($parts[1], [System.Globalization.NumberStyles]::Float, $invariant, [ref]$dts)) {
            $badPackets++
            continue
        }
        if ([Math]::Abs($pts - $dts) -gt 0.0000005) { $ptsNotDts++ }
        $ptsValues.Add($pts)
    }

    $irregularSteps = 0
    for ($i = 1; $i -lt $ptsValues.Count; $i++) {
        $step = $ptsValues[$i] - $ptsValues[$i - 1]
        if ([Math]::Abs($step - $interval) -gt $tolerance) { $irregularSteps++ }
    }

    $ok = $info.codec_name -eq 'h264' -and $info.profile -like '*Baseline*' -and
        $info.has_b_frames -eq '0' -and $info.pix_fmt -eq 'yuv420p' -and
        $info.width -eq '1920' -and $info.height -eq '1080' -and
        $info.sample_aspect_ratio -eq '1:1' -and $info.nb_frames -eq '721' -and
        $audioStreams -eq 0 -and
        $badPackets -eq 0 -and $ptsNotDts -eq 0 -and $irregularSteps -eq 0 -and
        $ptsValues.Count -eq 721 -and $ptsValues.Count -gt 1

    Add-CheckResult 'video-file' $ok (("{0} profile='{1}' {2}x{3} {4} sar={5} frames={6} audio={7} " +
        "irregularSteps={8} ptsNotDts={9} badPackets={10}") -f `
        $info.codec_name, $info.profile, $info.width, $info.height, $info.pix_fmt, $info.sample_aspect_ratio,
        $info.nb_frames, $audioStreams, $irregularSteps, $ptsNotDts, $badPackets)
} catch {
    Add-CheckResult 'video-file' $false $_.Exception.Message
}

$failed = @($script:GateChecks | Where-Object { -not $_.Ok })
if ($failed.Count -gt 0) { exit 1 }
exit 0
