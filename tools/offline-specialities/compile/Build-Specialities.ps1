<#
  Offline compile proof for the combat-specialities brief (Windows PowerShell 5.1).

  NO UNITY. It reads LIVE's generated repo-root *.csproj files as templates, rewrites every Compile item
  so product files resolve to THIS WORKTREE's sources (a file absent from the worktree is dropped, never
  substituted from LIVE), and builds with the .NET SDK against a private reference snapshot. It never reads
  or writes A:\Zombera\Library\ScriptAssemblies during the build; Snapshot-Refs.ps1 copies it once.

  The overlay lives under tools\offline-specialities\compile\ (gen, overlay, out, refs) - never under any
  Assets folder.

  Default mode: take a fresh reference snapshot, discover EVERY first-party assembly that owns one of this
  brief's files or references (transitively) an assembly that does - Assets\Tests and Assets\Editor
  included, plus the predefined Assembly-CSharp / Assembly-CSharp-Editor - and build each from source in
  dependency order.

  GATE: zero errors in the fixed build. If the fixed build has errors, the same tree WITHOUT our changes
  (git HEAD copies of the edited files, new files absent) is compiled and diffed, to separate pre-existing
  errors from ours.

  Usage:
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-specialities\Compile.ps1
      ... -NoFreshRefs     reuse the newest snapshot under compile\refs
      ... -NoBaseline      never run the baseline comparison

  Exit codes: 0 = gate passed, 1 = our errors remain, 2 = harness failure.
#>
[CmdletBinding()]
param(
    [switch]$NoFreshRefs,
    [switch]$NoBaseline
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$CompileRoot = $PSScriptRoot
$LabRoot = Split-Path -Parent $CompileRoot
$WtRoot = (Resolve-Path (Join-Path $CompileRoot '..\..\..')).Path
$LiveRoot = 'A:\Zombera'
$RefsRoot = Join-Path $CompileRoot 'refs'
$LegacyRefsDir = Join-Path $LiveRoot 'tools\offline-world\compile\refs'
$GenDir = Join-Path $CompileRoot 'gen'
$OverlayDir = Join-Path $CompileRoot 'overlay'
$OutRoot = Join-Path $CompileRoot 'out'

$script:MsbuildNs = 'http://schemas.microsoft.com/developer/msbuild/2003'
$script:Warnings = New-Object System.Collections.Generic.List[string]
$script:NetFrameworkRoot = $null

# Every file this brief creates or changes, worktree-relative. New files must be listed so the overlay
# adds them: a generated csproj from LIVE cannot know about them.
$ChangedFiles = @(
    'Assets\01_Game\00_Framework\Core\Skills\CombatSpecialityTuning.cs'
    'Assets\01_Game\00_Framework\Core\Skills\SpecialityRules.cs'
    'Assets\01_Game\05_Combat\Core\CombatSpecialityMap.cs'
    'Assets\01_Game\05_Combat\Core\CombatSpecialityStats.cs'
    'Assets\01_Game\05_Combat\Weapons_System\Firearms\WeaponSystem.Firearm.Speciality.cs'
    'Assets\01_Game\05_Combat\Management\CombatEncounterManager.Speciality.cs'
    'Assets\01_Game\05_Combat\Weapons_System\Firearms\WeaponSystem.Firearm.Shot.cs'
    'Assets\01_Game\05_Combat\Weapons_System\Firearms\WeaponSystem.Firearm.cs'
    'Assets\01_Game\05_Combat\Weapons_System\Firearms\WeaponSystem.Firearm.Explosive.cs'
    'Assets\01_Game\05_Combat\Core\DamageSystem.cs'
    'Assets\01_Game\05_Combat\Management\CombatEncounterManager.Melee.cs'
    'Assets\01_Game\05_Combat\Management\CombatSwingProfile.cs'
    'Assets\01_Game\01_Core\Data\GameEvents.cs'
    'Assets\01_Game\05_Combat\Management\CombatEncounterManager.Resolution.cs'
    'Assets\01_Game\05_Combat\Management\CombatEncounterManager.Swing.cs'
    'Assets\01_Game\05_Combat\Management\CombatEncounterManager.DirectControl.cs'
    'Assets\01_Game\05_Combat\Visuals\CombatSwingAnimator.cs'
    'Assets\01_Game\05_Combat\Core\CombatSpecialityText.cs'
    'Assets\01_Game\02_World\UI\HUD\SquadTabUnitStatsController.cs'
    'Assets\01_Game\03_Characters\Stats\UnitStatTypes.cs'
    'Assets\01_Game\03_Characters\Stats\UnitStatDefinition.cs'
    'Assets\01_Game\03_Characters\Stats\UnitStatCatalog.Extended.cs'
    'Assets\01_Game\03_Characters\Stats\UnitStatCatalog.Definitions.cs'
    'Assets\01_Game\03_Characters\Stats\UnitStats.Extended.cs'
)

# The files that already exist at HEAD; the baseline pass compiles their pre-image.
$EditedFiles = @(
    'Assets\01_Game\05_Combat\Weapons_System\Firearms\WeaponSystem.Firearm.Shot.cs'
    'Assets\01_Game\05_Combat\Weapons_System\Firearms\WeaponSystem.Firearm.cs'
    'Assets\01_Game\05_Combat\Weapons_System\Firearms\WeaponSystem.Firearm.Explosive.cs'
    'Assets\01_Game\05_Combat\Core\DamageSystem.cs'
    'Assets\01_Game\05_Combat\Management\CombatEncounterManager.Melee.cs'
    'Assets\01_Game\05_Combat\Management\CombatSwingProfile.cs'
    'Assets\01_Game\01_Core\Data\GameEvents.cs'
    'Assets\01_Game\05_Combat\Management\CombatEncounterManager.Resolution.cs'
    'Assets\01_Game\05_Combat\Management\CombatEncounterManager.Swing.cs'
    'Assets\01_Game\05_Combat\Management\CombatEncounterManager.DirectControl.cs'
    'Assets\01_Game\05_Combat\Visuals\CombatSwingAnimator.cs'
    'Assets\01_Game\02_World\UI\HUD\SquadTabUnitStatsController.cs'
    'Assets\01_Game\03_Characters\Stats\UnitStatTypes.cs'
    'Assets\01_Game\03_Characters\Stats\UnitStatCatalog.Definitions.cs'
)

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
    if ($Path.StartsWith($WtRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $Path.Substring($WtRoot.Length).TrimStart('\', '/')
    }
    if ($Path.StartsWith($GenDir, [System.StringComparison]::OrdinalIgnoreCase)) {
        return 'gen\' + $Path.Substring($GenDir.Length).TrimStart('\', '/')
    }
    return $Path
}

function Get-NewestSnapshot {
    param([string]$Root)
    if (-not (Test-Path $Root)) { return $null }
    $candidates = @(Get-ChildItem $Root -Directory -ErrorAction SilentlyContinue |
        Where-Object { Test-Path (Join-Path $_.FullName 'snapshot.json') } |
        Sort-Object Name -Descending)
    if ($candidates.Count -eq 0) { return $null }
    return $candidates[0]
}

function Get-ProjectTemplate {
    param($Spec, [string]$Flavour)
    if ($null -ne $Spec -and $Spec.PSObject.Properties['Templates'] -and $Spec.Templates) {
        if ($Spec.Templates.ContainsKey($Flavour)) { return $Spec.Templates[$Flavour] }
        return $null
    }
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
    $specific = $existing.SelectSingleNode('m:SpecificVersion', $Ns)
    if (-not $specific) {
        $specific = $Doc.CreateElement('SpecificVersion', $script:MsbuildNs)
        [void]$existing.AppendChild($specific)
    }
    $specific.InnerText = 'False'
}

# Copy every DLL a LIVE template hints at under Library\ into the snapshot. ScriptAssemblies is already
# there; this covers PackageCache and the other Library folders, so a build never opens live Library.
function Add-TemplateLibraryRefs {
    param([string]$TemplateRoot, [string]$SnapshotDir, [hashtable]$RefIndex)

    $copied = 0
    $pattern = [regex]'<HintPath>([^<]+)</HintPath>'
    foreach ($template in @(Get-ChildItem $TemplateRoot -Filter *.csproj -File -ErrorAction SilentlyContinue)) {
        $text = Get-Content $template.FullName -Raw
        foreach ($match in $pattern.Matches($text)) {
            $hint = $match.Groups[1].Value
            if (-not $hint.StartsWith($TemplateRoot + '\Library\', [System.StringComparison]::OrdinalIgnoreCase)) { continue }
            $leaf = [System.IO.Path]::GetFileName($hint)
            if ($RefIndex.ContainsKey($leaf)) { continue }
            if (-not (Test-Path $hint)) { continue }
            $destination = Join-Path $SnapshotDir $leaf
            Copy-Item -LiteralPath $hint -Destination $destination -Force
            $RefIndex[$leaf] = (Resolve-Path $destination).Path
            $copied++
        }
    }
    Write-Host ("snapshot: +{0} template Library DLL(s)" -f $copied)
}

function New-OverlayProject {
    param(
        [pscustomobject]$Spec,
        [string]$Label,
        [string]$Flavour,
        [hashtable]$SourceMap,
        [string[]]$Additions,
        [hashtable]$BuiltDlls,
        [hashtable]$RefIndex
    )

    $template = Get-ProjectTemplate $Spec $Flavour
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

    # Unity's source generators target a Roslyn version the SDK build does not load.
    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    $dependencyNames = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $nameNode = $node.SelectSingleNode('m:Name', $ns)
        if ($nameNode) { $dependencyNames += $nameNode.InnerText }
        else { $dependencyNames += [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include')) }
        [void]$node.ParentNode.RemoveChild($node)
    }

    $dropReferences = @()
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
            if ($hint.IndexOf('\Library\', [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
                $leaf = [System.IO.Path]::GetFileName($hint)
                if ($RefIndex.ContainsKey($leaf)) { $hp.InnerText = $RefIndex[$leaf] }
                else {
                    # The package that shipped this DLL is gone. Dropping the reference lets a genuine use
                    # surface as CS0246 instead of a bare missing-file error.
                    $dropReferences += $referenceNode
                    Write-HarnessWarning "Snapshot has no '$leaf' (referenced by $projectName); reference dropped."
                }
            }
        }
    }
    foreach ($node in $dropReferences) { [void]$node.ParentNode.RemoveChild($node) }

    foreach ($hintNode in @($doc.SelectNodes('//m:HintPath', $ns))) {
        if ($hintNode.InnerText -match '\\Library\\') {
            throw "Overlay project $projectName still references LIVE Library: $($hintNode.InnerText)"
        }
    }

    foreach ($dependency in $dependencyNames) {
        if ($dependency -eq $projectName) { continue }
        $lookup = $dependency
        if ($lookup.EndsWith('.Player', [System.StringComparison]::OrdinalIgnoreCase)) {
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

    $seen = @{}
    $remove = @()
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) {
        $include = Normalize-Relative $node.GetAttribute('Include')
        $key = $include.ToLowerInvariant()
        $absolute = $null

        if ($SourceMap.ContainsKey($key)) {
            $absolute = $SourceMap[$key]
        }
        elseif ([System.IO.Path]::IsPathRooted($include)) {
            $absolute = $include
        }
        else {
            $candidate = Join-Path $WtRoot $include
            if (Test-Path $candidate) {
                $absolute = (Resolve-Path $candidate).Path
            }
            elseif ($include.StartsWith('Assets\', [System.StringComparison]::OrdinalIgnoreCase)) {
                # A file LIVE has but this worktree does not: it is not part of this tree, so it is not
                # compiled. Substituting the LIVE copy would mix two source trees in one assembly.
                $remove += $node
                continue
            }
            else {
                $fallback = Join-Path $LiveRoot $include
                if (Test-Path $fallback) { $absolute = (Resolve-Path $fallback).Path }
                else {
                    $remove += $node
                    continue
                }
            }
        }

        $node.SetAttribute('Include', $absolute)
        $seen[$absolute.ToLowerInvariant()] = $true
    }
    foreach ($node in $remove) { [void]$node.ParentNode.RemoveChild($node) }

    # NB: PowerShell variable names are case-insensitive, so this accumulator must NOT be called
    # $additions - that would overwrite the $Additions parameter with an empty array.
    $additionSources = @()
    foreach ($relative in $Additions) {
        $normalized = Normalize-Relative $relative
        if (-not $SourceMap.ContainsKey($normalized.ToLowerInvariant())) { continue }
        $source = $SourceMap[$normalized.ToLowerInvariant()]
        if ($seen.ContainsKey($source.ToLowerInvariant())) { continue }
        if ((Get-OwnerAssembly $normalized $WtRoot) -ne $Spec.Name) { continue }
        $additionSources += $source
        $seen[$source.ToLowerInvariant()] = $true
    }

    if ($additionSources.Count -gt 0) {
        $group = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
        foreach ($source in $additionSources) {
            $compile = $doc.CreateElement('Compile', $script:MsbuildNs)
            $compile.SetAttribute('Include', $source)
            [void]$group.AppendChild($compile)
        }
        $importNode = $doc.SelectSingleNode('//m:Import', $ns)
        if ($importNode) { [void]$doc.DocumentElement.InsertBefore($group, $importNode) }
        else { [void]$doc.DocumentElement.AppendChild($group) }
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
        Additions = $additionSources.Count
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
        [hashtable]$SourceMap,
        [string[]]$Additions,
        [hashtable]$BuiltDlls,
        [hashtable]$RefIndex
    )

    $outDir = Join-Path $OutRoot $Label
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    $overlay = New-OverlayProject $Spec $Label $Flavour $SourceMap $Additions $BuiltDlls $RefIndex
    if (-not $overlay) {
        return [pscustomobject]@{
            Name = $Spec.Name; Flavour = $Flavour; Label = $Label; Skipped = $true; Ok = $true
            ErrorCount = 0; Errors = @(); Warnings = @(); Seconds = 0.0; Additions = 0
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
        Ok = ($buildExit -eq 0); ErrorCount = $diag.Errors.Count; Errors = $diag.Errors
        Warnings = $diag.Warnings; Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1)
        Additions = $overlay.Additions
    }
}

function Invoke-Pass {
    param(
        [string]$Label,
        [hashtable]$SourceMap,
        [string[]]$Additions,
        [object[]]$Specs,
        [hashtable]$RefIndex
    )

    $builtDlls = @{}
    $rows = @()
    $errorTotal = 0
    $additionsSeen = 0
    foreach ($spec in $Specs) {
        foreach ($flavour in @($spec.Flavours)) {
            if (-not (Get-ProjectTemplate $spec $flavour)) { continue }
            $result = Invoke-AssemblyBuild $spec $Label $flavour $SourceMap $Additions $builtDlls $RefIndex
            $rows += $result
            $errorTotal += $result.ErrorCount
            $additionsSeen += $result.Additions
            $name = $result.Name
            if ($result.Flavour -eq 'player') { $name = $name + ' (player)' }
            if ($result.Ok) {
                Write-Host ("{0,-8} {1,-40} OK ({2:N1}s)" -f $result.Label.ToUpper(), $name, $result.Seconds)
            }
            else {
                Write-Host ("{0,-8} {1,-40} FAIL ({2} error(s), {3:N1}s)" -f
                    $result.Label.ToUpper(), $name, $result.ErrorCount, $result.Seconds)
            }
        }
    }
    return [pscustomobject]@{
        Label = $Label
        Rows = $rows
        ErrorCount = $errorTotal
        Additions = $additionsSeen
    }
}

function New-BaselineSources {
    param([string[]]$Relatives)
    $dir = Join-Path $GenDir 'baseline-src'
    $map = @{}
    foreach ($relative in $Relatives) {
        $normalized = Normalize-Relative $relative
        $target = Join-Path $dir $normalized
        New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
        $spec = 'HEAD:' + ($normalized -replace '\\', '/')
        $text = & git -C $WtRoot show $spec
        if ($LASTEXITCODE -ne 0) { throw "git show $spec failed (is HEAD the pre-image?)" }
        [System.IO.File]::WriteAllText($target, (($text -join "`n") + "`n"),
            (New-Object System.Text.UTF8Encoding($false)))
        $map[$normalized.ToLowerInvariant()] = (Resolve-Path $target).Path
    }
    return $map
}

# --- main -------------------------------------------------------------------

$exitCode = 2
try {
    if (-not (Test-Path $WtRoot)) { throw "Worktree missing: $WtRoot" }
    foreach ($relative in $ChangedFiles) {
        if (-not (Test-Path (Join-Path $WtRoot $relative))) { throw "Changed file missing: $relative" }
    }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK not found on PATH.' }
    if (-not (Test-Path $LegacyRefsDir)) { throw "Legacy snapshot missing: $LegacyRefsDir" }

    # --- reference snapshot -------------------------------------------------
    if (-not $NoFreshRefs) {
        $snapshotScript = Join-Path $CompileRoot 'Snapshot-Refs.ps1'
        if (-not (Test-Path $snapshotScript)) { throw "Snapshot script missing: $snapshotScript" }
        Write-Host 'taking a fresh reference snapshot (waits for Library\ScriptAssemblies to stay quiet 30s)...'
        $snapshotOutput = & powershell -NoProfile -ExecutionPolicy Bypass -File $snapshotScript -OutRoot $RefsRoot 2>&1
        $snapshotExit = $LASTEXITCODE
        foreach ($line in @($snapshotOutput)) { Write-Host ('  ' + $line) }
        if ($snapshotExit -ne 0) { throw "Snapshot-Refs.ps1 failed (exit $snapshotExit)." }
    }
    $newest = Get-NewestSnapshot $RefsRoot
    if (-not $newest) { throw "No private reference snapshot under $RefsRoot. Run without -NoFreshRefs." }
    $RefsDir = $newest.FullName
    $snapshotStamp = $newest.Name
    Write-Host ("mode: FRESH+ALL-AFFECTED (snapshot {0})" -f $snapshotStamp)

    $snapshotMeta = $null
    $snapshotJsonPath = Join-Path $RefsDir 'snapshot.json'
    if (Test-Path $snapshotJsonPath) { $snapshotMeta = Get-Content $snapshotJsonPath -Raw | ConvertFrom-Json }

    # --- net461 reference assemblies ---------------------------------------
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

    $refIndex = @{}
    foreach ($dll in Get-ChildItem $RefsDir -Filter *.dll -File) { $refIndex[$dll.Name] = $dll.FullName }
    Add-TemplateLibraryRefs -TemplateRoot $LiveRoot -SnapshotDir $RefsDir -RefIndex $refIndex

    # --- affected assemblies ------------------------------------------------
    . (Join-Path $CompileRoot 'Affected-Assemblies.ps1')
    $shipping = @(Get-ShippingPaths -Paths $ChangedFiles)
    $discovery = Get-AffectedBuildSpecs -TreeRoot $WtRoot -LiveRoot $LiveRoot -ShippingPaths $shipping
    $buildSpecs = @($discovery.Specs)
    Write-Host ("shipping paths: {0}   owner assemblies: {1}" -f $shipping.Count, ($discovery.Owners -join ', '))
    Write-Host ("affected assemblies: {0}" -f $buildSpecs.Count)
    $gapCount = 0
    foreach ($spec in $buildSpecs) {
        $flavourText = $(if ($spec.MissingTemplate) { 'NO TEMPLATE' } else { @($spec.Flavours) -join '+' })
        if ($spec.MissingTemplate) { $gapCount++ }
        Write-Host ("  {0,-40} {1,-8} {2}" -f $spec.Name, $spec.Kind, $flavourText)
    }
    Write-Host ''

    if (Test-Path $GenDir) { Remove-Item -Recurse -Force $GenDir }
    if (Test-Path $OverlayDir) { Remove-Item -Recurse -Force $OverlayDir }
    if (Test-Path $OutRoot) { Remove-Item -Recurse -Force $OutRoot }
    New-Item -ItemType Directory -Force -Path $GenDir | Out-Null
    New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null

    $fixedMap = @{}
    foreach ($relative in $ChangedFiles) {
        $normalized = Normalize-Relative $relative
        $fixedMap[$normalized.ToLowerInvariant()] = (Resolve-Path (Join-Path $WtRoot $normalized)).Path
    }

    Write-Host '--- fixed build ---'
    $fixed = Invoke-Pass -Label 'fixed' -SourceMap $fixedMap -Additions $ChangedFiles -Specs $buildSpecs -RefIndex $refIndex
    Write-Host ''

    $baseline = $null
    if ($fixed.ErrorCount -gt 0 -and -not $NoBaseline) {
        Write-Host '--- baseline build (same tree without our changes) ---'
        $baselineMap = New-BaselineSources $EditedFiles
        $baseline = Invoke-Pass -Label 'baseline' -SourceMap $baselineMap -Additions @() -Specs $buildSpecs -RefIndex $refIndex
        Write-Host ''
    }

    $baselineKeys = @{}
    if ($baseline) {
        foreach ($row in $baseline.Rows) {
            foreach ($errorItem in @($row.Errors)) {
                $baselineKeys["$($row.Name)|$($row.Flavour)|$($errorItem.Code)|$($errorItem.File)|$($errorItem.Message)"] = $true
            }
        }
    }
    $ours = @()
    foreach ($row in $fixed.Rows) {
        foreach ($errorItem in @($row.Errors)) {
            $key = "$($row.Name)|$($row.Flavour)|$($errorItem.Code)|$($errorItem.File)|$($errorItem.Message)"
            if (-not $baseline) { $ours += $errorItem; continue }
            if (-not $baselineKeys.ContainsKey($key)) { $ours += $errorItem }
        }
    }

    Write-Host '=== RESULTS ==='
    if ($fixed.ErrorCount -gt 0) {
        Write-Host ("fixed errors: {0} (ours: {1})" -f $fixed.ErrorCount, $ours.Count)
        foreach ($row in $fixed.Rows) {
            foreach ($errorItem in @($row.Errors)) {
                Write-Host ("  [{0}/{1}] {2}:{3} {4}: {5}" -f $row.Name, $row.Flavour,
                    $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
            }
        }
        if ($baseline -and $baseline.ErrorCount -gt 0) {
            Write-Host ("baseline (pre-existing) errors: {0}" -f $baseline.ErrorCount)
            foreach ($row in $baseline.Rows) {
                foreach ($errorItem in @($row.Errors)) {
                    Write-Host ("  [{0}/{1}] {2}:{3} {4}: {5}" -f $row.Name, $row.Flavour,
                        $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
                }
            }
        }
    }

    $summary = [pscustomobject]@{
        generatedUtc = (Get-Date).ToUniversalTime().ToString('o')
        mode = 'fresh-all-affected'
        snapshotStamp = $snapshotStamp
        snapshotPath = $RefsDir
        snapshotCreatedUtc = $(if ($snapshotMeta) { $snapshotMeta.createdAtUtc } else { $null })
        workspace = $WtRoot
        live = $LiveRoot
        shippingPaths = @($shipping)
        owners = @($discovery.Owners)
        assemblies = $buildSpecs.Count
        fixedErrors = $fixed.ErrorCount
        ourErrors = $ours.Count
        baselineErrors = $(if ($baseline) { $baseline.ErrorCount } else { $null })
        gaps = $gapCount
        additions = $fixed.Additions
        rows = $fixed.Rows
        harnessWarnings = @($script:Warnings)
    }
    $summary | ConvertTo-Json -Depth 6 | Set-Content -Path (Join-Path $OutRoot 'summary.json') -Encoding UTF8

    $gatePassed = ($fixed.ErrorCount -eq 0 -and $gapCount -eq 0)
    if ($fixed.ErrorCount -gt 0 -and $ours.Count -eq 0 -and $baseline) { $gatePassed = ($gapCount -eq 0) }

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('# Combat specialities: offline compile')
    $lines.Add('')
    $lines.Add(('Snapshot: **{0}** (`{1}`).' -f $snapshotStamp, $RefsDir))
    $lines.Add(('Mode: `fresh-all-affected`; sources from `{0}`; templates from `{1}`.' -f $WtRoot, $LiveRoot))
    $lines.Add(('Shipping paths: {0}; owners: {1}; assemblies: {2}; additions: {3}.' -f
        $shipping.Count, ($discovery.Owners -join ', '), $buildSpecs.Count, $fixed.Additions))
    $lines.Add('')
    $lines.Add('| Assembly | Flavour | Result | Errors | Additions |')
    $lines.Add('|---|---|---|---:|---:|')
    foreach ($row in $fixed.Rows) {
        $lines.Add(('| {0} | {1} | {2} | {3} | {4} |' -f $row.Name, $row.Flavour,
            $(if ($row.Ok) { 'OK' } else { 'FAIL' }), $row.ErrorCount, $row.Additions))
    }
    $lines.Add('')
    $lines.Add(('**assemblies={0} errors={1}** (ours: {2}; baseline: {3}; gaps: {4}).' -f
        $buildSpecs.Count, $fixed.ErrorCount, $ours.Count, $(if ($baseline) { $baseline.ErrorCount } else { 'n/a' }), $gapCount))
    if ($script:Warnings.Count -gt 0) {
        $lines.Add('')
        $lines.Add('## Harness warnings')
        foreach ($warning in $script:Warnings) { $lines.Add('- ' + $warning) }
    }
    [System.IO.File]::WriteAllText((Join-Path $OutRoot 'compile.md'),
        (($lines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))

    Write-Host ''
    Write-Host ("assemblies={0} errors={1}" -f $buildSpecs.Count, $fixed.ErrorCount)
    if ($baseline) { Write-Host ("baselineErrors={0} ourErrors={1}" -f $baseline.ErrorCount, $ours.Count) }
    Write-Host ("gaps={0} warnings={1} snapshot={2}" -f $gapCount, $script:Warnings.Count, $snapshotStamp)

    $exitCode = $(if ($gatePassed) { 0 } else { 1 })
}
catch {
    Write-Host ('HARNESS FAILURE: ' + $_.Exception.Message)
    Write-Host $_.ScriptStackTrace
    $exitCode = 2
}

exit $exitCode
