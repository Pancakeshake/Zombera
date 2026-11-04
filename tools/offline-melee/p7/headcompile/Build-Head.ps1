<#
  Offline compile proof for ONE source tree (Windows PowerShell 5.1). NO Unity.

  Adapted from tools\offline-melee\compile\Build-Melee.ps1 + Build-Melee.Downstream.ps1 (originals
  untouched). Difference: instead of "LIVE + a diff's changed files", this builds a whole EXPORTED
  tree of sources from scratch:

    -SourceRoot <dir>   an exported tree (HEAD alone, or HEAD + the combat-commit set)

  Every first-party asmdef under <SourceRoot>\Assets (03_ThirdParty excluded) is built from the
  LIVE repo-root <Name>.csproj template, plus Assembly-CSharp and Assembly-CSharp-Editor. Each
  template's Compile items are remapped to the source tree and FILTERED to files that exist there
  (so Tree A simply has no untracked new files), and its ProjectReferences / Library\ScriptAssemblies
  hints are pointed at the DLLs built earlier in this same run (falling back to the read-only
  reference snapshot tools\offline-world\compile\refs).

  Usage:
      powershell -NoProfile -File ...\headcompile\Build-Head.ps1 -SourceRoot C:\...\treeA -Label A
  Exit: 0 = every assembly built, 1 = at least one failed, 2 = harness failure.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$SourceRoot,
    [Parameter(Mandatory = $true)][string]$Label,
    [string]$OutRoot = '',
    # Every generated csproj/obj/log is a lab tree: keep it off C: and under the slot's temp root.
    [string]$WorkRoot = 'A:\ZomberaTemp\melee-p7\headcompile',
    # Extra source files compiled into Assembly-CSharp-Editor (the runtime probe + its harness).
    [string[]]$EditorScript = @(),
    # p8's probe needs Unity.InputSystem, which Zombera.Editor does not reference; compile it into
    # Assembly-CSharp-Editor instead. Default keeps the p7 KO probe in Zombera.Editor.
    [string]$EditorScriptAssembly = 'Zombera.Editor'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

# -File cannot carry a string[]; accept a ';'-separated list as well.
$EditorScript = @($EditorScript | ForEach-Object { $_ -split ';' } | Where-Object { $_ })

$HeadRoot = $PSScriptRoot
$LiveRoot = 'A:\Zombera'
$RefsDir = Join-Path $LiveRoot 'tools\offline-world\compile\refs'
$Ns = 'http://schemas.microsoft.com/developer/msbuild/2003'
if (-not $OutRoot) { $OutRoot = Join-Path $WorkRoot ('out\' + $Label) }
$GenRoot = Join-Path $WorkRoot ('gen\' + $Label)
$OverlayRoot = Join-Path $WorkRoot ('overlay\' + $Label)
$script:Warnings = New-Object System.Collections.Generic.List[string]
$SourceRoot = (Resolve-Path $SourceRoot).Path

function Warn([string]$m) { $script:Warnings.Add($m); Write-Host ('WARN  ' + $m) }

function Set-Prop {
    param($Doc, $Nsm, [string]$Name, [string]$Value)
    $nodes = @($Doc.SelectNodes("//m:PropertyGroup/m:$Name", $Nsm))
    if ($nodes.Count -gt 0) { foreach ($n in $nodes) { $n.InnerText = $Value }; return }
    $group = $Doc.SelectSingleNode('//m:PropertyGroup', $Nsm)
    if (-not $group) { throw "no PropertyGroup for $Name" }
    $el = $Doc.CreateElement($Name, $Ns); $el.InnerText = $Value; [void]$group.AppendChild($el)
}

function Get-Rel([string]$p) {
    $full = $p.Replace('/', '\')
    if ($full.StartsWith($SourceRoot + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
        return $full.Substring($SourceRoot.Length).TrimStart('\')
    }
    return $null
}

function Set-RefHint {
    param($Doc, $Nsm, [string]$Name, [string]$Hint)
    $node = $Doc.SelectSingleNode("//m:Reference[@Include='$Name']", $Nsm)
    if (-not $node) {
        $group = $Doc.SelectSingleNode('//m:ItemGroup', $Nsm)
        $node = $Doc.CreateElement('Reference', $Ns)
        $node.SetAttribute('Include', $Name)
        [void]$group.AppendChild($node)
    }
    $hp = $node.SelectSingleNode('m:HintPath', $Nsm)
    if (-not $hp) { $hp = $Doc.CreateElement('HintPath', $Ns); [void]$node.AppendChild($hp) }
    $hp.InnerText = $Hint
    $pv = $node.SelectSingleNode('m:Private', $Nsm)
    if (-not $pv) { $pv = $Doc.CreateElement('Private', $Ns); [void]$node.AppendChild($pv) }
    $pv.InnerText = 'False'
}

function Read-Diagnostics {
    param([string]$LogPath)
    $errors = @()
    if (-not (Test-Path $LogPath)) { return $errors }
    $pattern = '^(?<file>.*?)\((?<line>\d+),(?<col>\d+)\):\s+error\s+(?<code>[A-Z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    $bare = '^(?<file>[^()]+?)\s*:\s*error\s+(?<code>[A-Za-z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    $seen = @{}
    foreach ($line in Get-Content $LogPath) {
        $m = [regex]::Match($line, $pattern)
        if (-not $m.Success) { $m = [regex]::Match($line, $bare) }
        if (-not $m.Success) { continue }
        $file = $m.Groups['file'].Value.Trim()
        $rel = Get-Rel $file
        if ($rel) { $file = $rel }
        $e = [pscustomobject]@{ Code = $m.Groups['code'].Value; File = $file; Line = [int]$m.Groups['line'].Value; Message = $m.Groups['message'].Value.Trim() }
        $k = "$($e.Code)|$($e.File)|$($e.Line)|$($e.Message)"
        if ($seen.ContainsKey($k)) { continue }
        $seen[$k] = $true
        $errors += $e
    }
    return $errors
}

# --- discovery ---------------------------------------------------------------
if (-not (Test-Path $RefsDir)) { throw "reference snapshot missing: $RefsDir" }
if (-not (Test-Path (Join-Path $SourceRoot 'Assets'))) { throw "not a source tree: $SourceRoot" }
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK not found on PATH.' }

$script:NetFrameworkRoot = $null
$cands = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.netframework.referenceassemblies.net461') -Directory -ErrorAction SilentlyContinue |
    Sort-Object Name -Descending
foreach ($c in $cands) {
    $b = Join-Path $c.FullName 'build'
    if (Test-Path (Join-Path $b '.NETFramework\v4.6.1\mscorlib.dll')) { $script:NetFrameworkRoot = (Resolve-Path $b).Path.TrimEnd('\') + '\'; break }
}
if (-not $script:NetFrameworkRoot) { throw 'net461 reference assemblies not found in the NuGet cache.' }

$refIndex = @{}
foreach ($dll in Get-ChildItem $RefsDir -Filter *.dll -File) { $refIndex[$dll.Name] = $dll.FullName }

$names = New-Object System.Collections.Generic.List[string]
foreach ($f in Get-ChildItem (Join-Path $SourceRoot 'Assets') -Recurse -Filter *.asmdef -File -ErrorAction SilentlyContinue) {
    $rel = $f.FullName.Substring($SourceRoot.Length).TrimStart('\')
    if ($rel -like 'Assets\03_ThirdParty\*') { continue }
    try { $j = Get-Content $f.FullName -Raw | ConvertFrom-Json } catch { Warn "asmdef unreadable: $rel"; continue }
    if (-not $j.PSObject.Properties['name'] -or -not $j.name) { continue }
    if (-not $names.Contains([string]$j.name)) { $names.Add([string]$j.name) }
}
foreach ($extra in @('Assembly-CSharp', 'Assembly-CSharp-Editor')) { if (-not $names.Contains($extra)) { $names.Add($extra) } }

$specs = @()
$noTemplate = @()
foreach ($n in $names) {
    $tpl = Join-Path $LiveRoot ($n + '.csproj')
    if (-not (Test-Path $tpl)) { $noTemplate += $n; continue }
    $deps = @()
    $doc = New-Object System.Xml.XmlDocument
    $doc.Load($tpl)
    $xns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable); $xns.AddNamespace('m', $Ns)
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $xns))) {
        $nn = $node.SelectSingleNode('m:Name', $xns)
        if ($nn) { $deps += $nn.InnerText } else { $deps += [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include')) }
    }
    $specs += [pscustomobject]@{ Name = $n; Template = $tpl; Dependencies = $deps }
}

# Kahn order, ties by name; Assembly-CSharp last but before Assembly-CSharp-Editor.
# Only dependencies that are themselves in the spec set can block: a ProjectReference to a package
# or third-party assembly (UMA_Core, Unity.PerformanceTesting, ...) resolves through the snapshot.
$specNames = @{}
foreach ($s in $specs) { $specNames[$s.Name] = $true }
$pending = @{}
foreach ($s in $specs) { $pending[$s.Name] = $s }
$ordered = @(); $done = @{}
while ($pending.Count -gt 0) {
    $ready = @($pending.Values | Where-Object {
        @($_.Dependencies | Where-Object { $specNames.ContainsKey($_) -and -not $done.ContainsKey($_) }).Count -eq 0
    } | Sort-Object Name)
    if ($ready.Count -eq 0) { Warn ('dependency cycle: ' + ((@($pending.Keys) | Sort-Object) -join ', ')); $ready = @($pending.Values | Sort-Object Name) }
    foreach ($s in $ready) { $ordered += $s; $done[$s.Name] = $true; $pending.Remove($s.Name) }
}
# Force Assembly-CSharp / -Editor to the end.
$tail = @($ordered | Where-Object { $_.Name -in @('Assembly-CSharp', 'Assembly-CSharp-Editor') })
$ordered = @($ordered | Where-Object { $_.Name -notin @('Assembly-CSharp', 'Assembly-CSharp-Editor') }) + @($tail | Sort-Object Name)

Write-Host ("{0,-8} assemblies: {1} asmdef+builtin, {2} with LIVE template, {3} without: {4}" -f
    $Label.ToUpper(), $names.Count, $ordered.Count, $noTemplate.Count, (($noTemplate | Sort-Object) -join ', '))
foreach ($w in $script:Warnings) { Write-Host ('  warn ' + $w) }
Write-Host ('ORDER: ' + (($ordered | ForEach-Object Name) -join ' -> '))

# --- build -------------------------------------------------------------------
if (Test-Path $GenRoot) { Remove-Item -Recurse -Force $GenRoot }
if (Test-Path $OverlayRoot) { Remove-Item -Recurse -Force $OverlayRoot }
if (Test-Path $OutRoot) { Remove-Item -Recurse -Force $OutRoot }
New-Item -ItemType Directory -Force -Path $GenRoot, $OverlayRoot, $OutRoot | Out-Null

$built = @{}
$rows = @()
foreach ($spec in $ordered) {
    $projName = $spec.Name
    $projDir = Join-Path (Join-Path $OverlayRoot $projName) $projName
    $genDir = Join-Path (Join-Path $GenRoot $projName) $projName
    New-Item -ItemType Directory -Force -Path $projDir, $genDir | Out-Null

    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.Load($spec.Template)
    $xns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable); $xns.AddNamespace('m', $Ns)

    Set-Prop $doc $xns 'AssemblyName' $projName
    Set-Prop $doc $xns 'TargetFrameworkVersion' 'v4.6.1'
    Set-Prop $doc $xns 'TargetFrameworkRootPath' $script:NetFrameworkRoot
    Set-Prop $doc $xns 'OutputPath' ((Join-Path $genDir 'bin').TrimEnd('\') + '\')
    Set-Prop $doc $xns 'IntermediateOutputPath' ((Join-Path $genDir 'obj').TrimEnd('\') + '\')
    Set-Prop $doc $xns 'BaseIntermediateOutputPath' ((Join-Path $genDir 'obj').TrimEnd('\') + '\')
    Set-Prop $doc $xns 'TreatWarningsAsErrors' 'False'
    Set-Prop $doc $xns 'LangVersion' 'latest'
    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $xns))) { [void]$node.ParentNode.RemoveChild($node) }

    $deps = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $xns))) {
        $nn = $node.SelectSingleNode('m:Name', $xns)
        if ($nn) { $deps += $nn.InnerText } else { $deps += [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include')) }
        [void]$node.ParentNode.RemoveChild($node)
    }
    foreach ($d in $deps) {
        if ($d -eq $projName) { continue }
        $hint = $null
        if ($built.ContainsKey($d)) { $hint = $built[$d] } elseif ($refIndex.ContainsKey($d + '.dll')) { $hint = $refIndex[$d + '.dll'] }
        if ($hint) { Set-RefHint $doc $xns $d $hint } else { Warn "$projName : no DLL for project reference '$d'" }
    }

    foreach ($refNode in @($doc.SelectNodes('//m:Reference', $xns))) {
        $pv = $refNode.SelectSingleNode('m:Private', $xns)
        if (-not $pv) { $pv = $doc.CreateElement('Private', $Ns); [void]$refNode.AppendChild($pv) }
        $pv.InnerText = 'False'
        $hp = $refNode.SelectSingleNode('m:HintPath', $xns)
        if (-not $hp) { continue }
        $leaf = [System.IO.Path]::GetFileName($hp.InnerText)
        $nameOnly = [System.IO.Path]::GetFileNameWithoutExtension($leaf)
        if ($built.ContainsKey($nameOnly)) { $hp.InnerText = $built[$nameOnly]; continue }
        if ($refIndex.ContainsKey($leaf)) { $hp.InnerText = $refIndex[$leaf]; continue }
        if ($hp.InnerText -match '\\Library\\ScriptAssemblies\\') { Warn "$projName : snapshot has no '$leaf'" }
    }

    $kept = 0; $dropped = 0
    foreach ($node in @($doc.SelectNodes('//m:Compile', $xns))) {
        $inc = $node.GetAttribute('Include')
        if ([System.IO.Path]::IsPathRooted($inc)) {
            if (Test-Path $inc) { $kept++ } else { [void]$node.ParentNode.RemoveChild($node); $dropped++ }
            continue
        }
        $mapped = Join-Path $SourceRoot $inc
        if (Test-Path $mapped) { $node.SetAttribute('Include', $mapped); $kept++ }
        else { [void]$node.ParentNode.RemoveChild($node); $dropped++ }
    }

    if (-not $doc.SelectSingleNode('//m:Import[contains(@Project, "Microsoft.CSharp.targets")]', $xns)) { throw "no CSharp targets in $($spec.Template)" }

    $projPath = Join-Path $projDir ($projName + '.csproj')
    $doc.Save($projPath)

    # p7c adds files the LIVE template cannot know about. The generated Gameplay csproj is an
    # explicit file list, so append the new sources here; every other assembly builds unchanged.
    if ($projName -eq 'Zombera.Gameplay') {
        $p7cExtra = @(
            'Assets\01_Game\05_Combat\Core\UnitRestraint.cs',
            'Assets\01_Game\05_Combat\Core\UnitIncapacitation.cs',
            'Assets\01_Game\05_Combat\Core\RestraintEvents.cs',
            'Assets\01_Game\05_Combat\Management\CombatEncounterManager.KoBody.cs',
            'Assets\01_Game\01_Core\Interaction\KoBodyRules.cs',
            'Assets\01_Game\01_Core\Interaction\KoBodyInteractionProvider.cs',
            'Assets\01_Game\01_Core\Interaction\KoBodyPressTracker.cs',
            'Assets\01_Game\01_Core\Interaction\KoBodyChoiceModel.cs',
            'Assets\01_Game\05_Combat\Management\CombatEncounterManager.MoveLeavers.cs'
        )
        $extraXml = '<ItemGroup>'
        foreach ($rel in $p7cExtra) {
            $full = Join-Path $SourceRoot $rel
            if (Test-Path $full) { $extraXml += '<Compile Include="' + $full + '" />' }
        }
        $extraXml += '</ItemGroup>'
        $projText = [System.IO.File]::ReadAllText($projPath)
        $projText = $projText.Replace('</Project>', $extraXml + '</Project>')
        [System.IO.File]::WriteAllText($projPath, $projText)
    }

    # p7d adds a HUD partial the LIVE World template cannot know about; the E5a adapter is a new
    # Zombera.World file too (EconomyService.OpenLoot lives there).
    if ($projName -eq 'Zombera.World') {
        $p7dExtra = @(
            'Assets\01_Game\02_World\UI\HUD\WorldHUDController.KoBodyChoice.cs',
            'Assets\01_Game\02_World\Economy\Scripts\Runtime\KoBodyLootAdapter.cs'
        )
        $extraXml = '<ItemGroup>'
        foreach ($rel in $p7dExtra) {
            $full = Join-Path $SourceRoot $rel
            if (Test-Path $full) { $extraXml += '<Compile Include="' + $full + '" />' }
        }
        $extraXml += '</ItemGroup>'
        $projText = [System.IO.File]::ReadAllText($projPath)
        $projText = $projText.Replace('</Project>', $extraXml + '</Project>')
        [System.IO.File]::WriteAllText($projPath, $projText)
    }

    # The runtime probe + reflection harness are authored OUTSIDE Assets, so the LIVE template cannot
    # carry them. They are Editor code and need Zombera.Editor's own scope (PlayTestHarness is in that
    # assembly, whose asmdef is autoReferenced=false, so Assembly-CSharp-Editor cannot see it).
    if ($projName -eq $EditorScriptAssembly -and @($EditorScript).Count -gt 0) {
        $extraXml = '<ItemGroup>'
        foreach ($path in @($EditorScript)) {
            if (-not (Test-Path $path)) { throw "EditorScript missing: $path" }
            $extraXml += '<Compile Include="' + (Resolve-Path $path).Path + '" />'
        }
        $extraXml += '</ItemGroup>'
        $projText = [System.IO.File]::ReadAllText($projPath)
        $projText = $projText.Replace('</Project>', $extraXml + '</Project>')
        [System.IO.File]::WriteAllText($projPath, $projText)
    }

    $log = Join-Path $OutRoot ($projName + '.log')
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $out = & dotnet build $projPath -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $code = $LASTEXITCODE
    $sw.Stop()
    $out | Set-Content -Path $log -Encoding UTF8
    $errs = @(Read-Diagnostics $log)
    $dll = Join-Path (Join-Path $genDir 'bin') ($projName + '.dll')
    if ($code -eq 0 -and (Test-Path $dll)) { $built[$projName] = $dll }
    if ($code -ne 0 -and $errs.Count -eq 0) { Warn "$projName : build failed with no parsed diagnostic (see $log)" }

    $rows += [pscustomobject]@{
        Assembly = $projName; Ok = ($code -eq 0); Errors = $errs.Count
        Kept = $kept; Filtered = $dropped; Seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1)
        ErrorItems = $errs
    }
    Write-Host ("{0,-8} {1,-36} {2,-6} errors={3,-3} files={4}/{5} {6:N1}s" -f $Label.ToUpper(), $projName,
        $(if ($code -eq 0) { 'OK' } else { 'FAIL' }), $errs.Count, $kept, ($kept + $dropped), $sw.Elapsed.TotalSeconds)
}

$totalErrors = ($rows | Measure-Object -Property Errors -Sum).Sum
$summary = [pscustomobject]@{
    generatedUtc = (Get-Date).ToUniversalTime().ToString('o')
    label = $Label
    sourceRoot = $SourceRoot
    assemblies = $rows.Count
    failed = @($rows | Where-Object { -not $_.Ok }).Count
    errorTotal = $totalErrors
    noTemplate = @($noTemplate | Sort-Object)
    harnessWarnings = @($script:Warnings)
    rows = @($rows | Select-Object Assembly, Ok, Errors, Kept, Filtered, Seconds)
}
$summary | ConvertTo-Json -Depth 6 | Set-Content -Path (Join-Path $OutRoot 'summary.json') -Encoding UTF8
$plain = @()
foreach ($r in $rows) { foreach ($e in $r.ErrorItems) { $plain += ("{0}|{1}|{2}|{3}|{4}" -f $r.Assembly, $e.File, $e.Line, $e.Code, $e.Message) } }
[System.IO.File]::WriteAllText((Join-Path $OutRoot 'errors.txt'), (($plain -join "`r`n") + $(if ($plain.Count) { "`r`n" } else { '' })), (New-Object System.Text.UTF8Encoding($false)))
Write-Host ''
Write-Host ("{0}: assemblies={1} failed={2} errors={3}" -f $Label.ToUpper(), $rows.Count, $summary.failed, $totalErrors)
if ($summary.failed -gt 0) { exit 1 }
exit 0
