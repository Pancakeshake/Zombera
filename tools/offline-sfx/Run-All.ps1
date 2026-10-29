#requires -Version 5.1
<#
    One-command offline build + test for the staged SFX service (v1/v1b, v2a, v2b, v2c, v3a, v3c, v3d, v3e, v3f, v3g, v3h, v3i, live).
    No Unity, no dotnet test.

      -Stage v1 (default) reads artifacts\sfx\stage; -Stage v2a reads stage-v2a; -Stage v2b reads stage-v2b;
      -Stage v2c reads stage-v2c; -Stage v3a reads stage-v3a; -Stage v3c reads stage-v3c; -Stage v3d reads stage-v3d.
      -Stage v3e reads stage-v3e and points ZOMBERA_SFX_MAPPING at stage-v3e\mapping.md (40 rows).
      -Stage v3f reads stage-v3f, points ZOMBERA_SFX_MAPPING at stage-v3f\mapping.md (40 rows) and adds the
      harness-only Zombera.AI.StealthContract stub from tools\offline-sfx\contract ONLY while the live
      Zombera.AI.dll lacks StealthActionEvent (it now defines it, so the stub is skipped and CS0433 avoided).
      v3d also points ZOMBERA_SFX_MAPPING at stage-v3d\mapping.md (38 rows).
      -Stage v3g reads stage-v3g, points ZOMBERA_SFX_MAPPING at stage-v3g\mapping.md (50 rows) and loads the
      harness-only Zombera.Gameplay.WeaponContract stub (WeaponEvents.cs; the live Zombera.Gameplay.dll lacks
      those types); the stealth stub is skipped for the same reason as v3f.
      -Stage v3h reads stage-v3h (stage-v3d + graze routing) and points ZOMBERA_SFX_MAPPING at
      stage-v3h\mapping.md (38 rows); no harness-only stub is needed (v3h has no stealth/weapon partial).
      -Stage v3i reads stage-v3i (live folders + v3e + block/break wiring) and points ZOMBERA_SFX_MAPPING at
      stage-v3i\mapping.md (40 rows).
      -Stage live compiles and tests the CURRENT live Assets\...\Audio folders as-is (no patches), with
      ZOMBERA_SFX_MAPPING unset (the manifest test then reads the live 38-row artifacts\sfx\mapping.md).

      v3i and live additionally compile-check every AgentScripts\sfx\*.cs against the stage assemblies
      (one build per file; a run_script body is compiled inside a generated method).

      -RunRootOverride <path> redirects every build/log/test output (and the legacy test root) under that path,
      so an earlier frozen stage can be re-verified without writing its own runs\<stage> folder.

      Frozen stages read a clipped copy of the live artifacts\sfx\mapping.md through a legacy root, because
      their manifest tests pin the row count they were authored against: pre-v3a stages expect 27 rows and
      v3a/v3c expect 33 (both predate the A2/A3 rows). Newer stages point ZOMBERA_SFX_MAPPING at their own
      stage mapping.md.

      1. Compiles the staged runtime, bridges, editor and probe sources against the real
         Library\ScriptAssemblies + Unity managed/editor DLLs (probe = AgentScripts\sfx\SfxProbe.cs).
      2. Builds and runs the SAME EditMode test sources through NUnitLite.
      3. Exit 0 only when every build has 0 errors and every test passes.
#>
[CmdletBinding()]
param(
    [ValidateSet('v1', 'v2a', 'v2b', 'v2c', 'v3a', 'v3c', 'v3d', 'v3e', 'v3f', 'v3g', 'v3h', 'v3i', 'live')] [string]$Stage = 'v1',
    [string]$RunRootOverride = ''
)

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$compileRoot = Join-Path $labRoot 'compile'
if ($Stage -eq 'v3i') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3i'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3i'
}
elseif ($Stage -eq 'live') {
    $stageRoot = $repoRoot
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\live'
}
elseif ($Stage -eq 'v3h') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3h'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3h'
}
elseif ($Stage -eq 'v3g') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3g'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3g'
}
elseif ($Stage -eq 'v3f') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3f'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3f'
}
elseif ($Stage -eq 'v3e') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3e'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3e'
}
elseif ($Stage -eq 'v3d') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3d'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3d'
}
elseif ($Stage -eq 'v3c') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3c'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3c'
}
elseif ($Stage -eq 'v3a') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v3a'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v3a'
}
elseif ($Stage -eq 'v2c') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v2c'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v2c'
}
elseif ($Stage -eq 'v2b') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v2b'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v2b'
}
elseif ($Stage -eq 'v2a') {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage-v2a'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v2a'
}
else {
    $stageRoot = Join-Path $repoRoot 'artifacts\sfx\stage'
    $runRoot = Join-Path $repoRoot 'artifacts\sfx\runs\v1b'
}
if (-not [string]::IsNullOrWhiteSpace($RunRootOverride)) {
    $runRoot = [System.IO.Path]::GetFullPath($(if ([System.IO.Path]::IsPathRooted($RunRootOverride)) {
        $RunRootOverride
    }
    else {
        Join-Path $repoRoot $RunRootOverride
    }))
}
$buildRoot = Join-Path $runRoot 'build'
$logRoot = Join-Path $runRoot 'logs'
$legacyRoot = if ([string]::IsNullOrWhiteSpace($RunRootOverride)) {
    Join-Path $repoRoot 'artifacts\sfx\runs\v3a\legacy-root'
}
else {
    Join-Path $runRoot 'legacy-root'
}

# Frozen stages were authored against smaller mapping snapshots, and their manifest tests assert that row
# count. Keep them green by giving each a legacy root whose mapping.md is the live file clipped to the row
# ceiling that stage was written for: pre-v3a stages pin the 27 A0 rows, v3a/v3c pin the 33 v1+A1 rows.
function Initialize-LegacyTestRoot([string]$SourceRoot, [string]$LegacyRoot, [int]$KeepRows = 27) {
    $assets = Join-Path $LegacyRoot 'Assets'
    $mappingDir = Join-Path $LegacyRoot 'artifacts\sfx'
    New-Item -ItemType Directory -Force -Path $LegacyRoot, $mappingDir, $assets | Out-Null
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText((Join-Path $LegacyRoot 'AGENTS.md'), "# Legacy SFX mapping root`n", $utf8)
    $mapping = Get-Content (Join-Path $repoRoot 'artifacts\sfx\mapping.md')
    $legacyMapping = $mapping | Where-Object {
        if ($_ -match '^\|\s*(\d+)\s*\|') { [int]$Matches[1] -le $KeepRows } else { $true }
    }
    [System.IO.File]::WriteAllLines((Join-Path $mappingDir 'mapping.md'), $legacyMapping, $utf8)

    $thirdParty = Join-Path $assets '03_ThirdParty'
    New-Item -ItemType Directory -Force -Path $thirdParty | Out-Null
    $packLink = Join-Path $thirdParty 'Universal Sound FX'
    if (-not (Test-Path -LiteralPath $packLink)) {
        New-Item -ItemType Junction -Path $packLink `
            -Target (Join-Path $repoRoot 'Assets\03_ThirdParty\Universal Sound FX') | Out-Null
    }

    # Copy the stage's own manifest; never read the (possibly applied) Assets copy.
    $editorAudio = Join-Path $assets 'Editor\Audio'
    $existing = Get-Item -LiteralPath $editorAudio -Force -ErrorAction SilentlyContinue
    if ($existing -and $existing.LinkType -eq 'Junction') {
        & cmd.exe /c rmdir "$editorAudio" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'could not remove legacy Audio junction' }
    }

    New-Item -ItemType Directory -Force -Path $editorAudio | Out-Null
    Copy-Item -LiteralPath (Join-Path $SourceRoot 'Assets\Editor\Audio\sfx-manifest.json') `
        -Destination (Join-Path $editorAudio 'sfx-manifest.json') -Force

    return $LegacyRoot
}

# True when the compiled assembly already carries that type name in its metadata. Used to decide whether a
# harness-only contract stub is still needed: the live assemblies keep gaining those types, and referencing
# both the stub and the real assembly duplicates every enum/event (CS0433). Read bytes only, never load.
function Test-AssemblyTypeName([string]$AssemblyPath, [string]$TypeName) {
    if (-not (Test-Path $AssemblyPath)) { return $false }
    $text = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($AssemblyPath))
    return $text.IndexOf($TypeName, [StringComparison]::Ordinal) -ge 0
}

# v3i/live: compile-check every AgentScripts\sfx\*.cs, one build per file. A run_script body (top-level
# statements, no type declaration) is compiled inside a generated method, exactly as run_script wraps it.
function Invoke-AgentSfxProbeAllBuilds([string]$StageRootPath, [string]$BuildRootPath, [string]$ProbeLogRoot) {
    $project = Join-Path $compileRoot 'probeall\Zombera.Audio.ProbeAll.csproj'
    $generatedDir = Join-Path $BuildRootPath 'probeall\generated'
    New-Item -ItemType Directory -Force -Path $generatedDir, $ProbeLogRoot | Out-Null
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $rows = New-Object 'System.Collections.Generic.List[object]'
    $allOk = $true
    $sourceDir = Join-Path $repoRoot 'AgentScripts\sfx'
    foreach ($file in @(Get-ChildItem $sourceDir -Filter *.cs | Sort-Object Name)) {
        $text = [System.IO.File]::ReadAllText($file.FullName)
        $source = $file.FullName
        $label = $file.Name
        $typePattern = '(?m)^\s*(?:(?:public|internal|private)\s+)?(?:(?:static|sealed|abstract|partial)\s+)*(?:class|struct|interface|enum|record)\s'
        if (-not [regex]::IsMatch($text, $typePattern)) {
            $source = Join-Path $generatedDir ($file.BaseName + '.wrapped.cs')
            $indented = (($text -replace "`r`n", "`n") -replace '(?m)^', '        ')
            $wrapped = '// generated by Run-All.ps1: ' + $file.Name +
                ' is a run_script body (top-level statements), so it compiles inside a method.' + "`n" +
                'public static class SfxProbeAllGenerated' + "`n{" + "`n" +
                '    public static object Run()' + "`n" + '    {' + "`n" + $indented + "`n" + '    }' + "`n}" + "`n"
            [System.IO.File]::WriteAllText($source, $wrapped, $utf8)
            $label = $file.Name + ' (run_script body, wrapped)'
        }

        Write-Host ("PROBE {0}" -f $label) -ForegroundColor Cyan
        $buildArgs = @('build', $project, '-nologo', '-v:m', "-p:SfxStageRoot=$StageRootPath",
            "-p:SfxBuildRoot=$BuildRootPath", "-p:SfxProbeAllSource=$source")
        $output = & dotnet @buildArgs 2>&1
        $buildExit = $LASTEXITCODE
        $output | Set-Content -Path (Join-Path $ProbeLogRoot ($file.BaseName + '.build.log')) -Encoding UTF8
        $errors = @($output | Where-Object { $_ -match ': error ' })
        $ok = ($buildExit -eq 0 -and $errors.Count -eq 0)
        if (-not $ok) {
            $allOk = $false
            foreach ($errorLine in $errors) { Write-Host ("  " + $errorLine) -ForegroundColor Red }
        }
        else {
            Write-Host ("  OK ({0} errors)" -f $errors.Count) -ForegroundColor Green
        }

        $rows.Add([pscustomobject]@{ File = $label; Exit = $buildExit; Errors = $errors.Count; Ok = $ok })
    }

    return [pscustomobject]@{ Ok = $allOk; Rows = $rows }
}

if ($Stage -eq 'live') {
    # Live folders as-is: the manifest test must fall back to the live 38-row artifacts\sfx\mapping.md.
    $env:ZOMBERA_SFX_MANIFEST = Join-Path $repoRoot 'Assets\Editor\Audio\sfx-manifest.json'
    Remove-Item Env:ZOMBERA_ROOT -ErrorAction SilentlyContinue
    Remove-Item Env:ZOMBERA_SFX_MAPPING -ErrorAction SilentlyContinue
}
elseif ($Stage -eq 'v3a' -or $Stage -eq 'v3c') {
    # These two pin the v1+A1 mapping (33 rows) and have no mapping.md of their own.
    $env:ZOMBERA_ROOT = Initialize-LegacyTestRoot $stageRoot $legacyRoot 33
    Remove-Item Env:ZOMBERA_SFX_MANIFEST -ErrorAction SilentlyContinue
    Remove-Item Env:ZOMBERA_SFX_MAPPING -ErrorAction SilentlyContinue
}
elseif ($Stage -eq 'v3d' -or $Stage -eq 'v3e' -or $Stage -eq 'v3f' -or $Stage -eq 'v3g' -or $Stage -eq 'v3h' -or $Stage -eq 'v3i') {
    $env:ZOMBERA_SFX_MANIFEST = Join-Path $stageRoot 'Assets\Editor\Audio\sfx-manifest.json'
    Remove-Item Env:ZOMBERA_ROOT -ErrorAction SilentlyContinue
    $env:ZOMBERA_SFX_MAPPING = Join-Path $stageRoot 'mapping.md'
}
else {
    $env:ZOMBERA_ROOT = Initialize-LegacyTestRoot $stageRoot $legacyRoot
    Remove-Item Env:ZOMBERA_SFX_MANIFEST -ErrorAction SilentlyContinue
    Remove-Item Env:ZOMBERA_SFX_MAPPING -ErrorAction SilentlyContinue
}

New-Item -ItemType Directory -Force -Path $runRoot, $logRoot | Out-Null
if (Test-Path $buildRoot) { Remove-Item -Recurse -Force $buildRoot }
New-Item -ItemType Directory -Force -Path $buildRoot | Out-Null

$projects = @(
    @{ Name = 'Zombera.Audio'; Project = Join-Path $compileRoot 'runtime\Zombera.Audio.csproj' },
    @{ Name = 'Zombera.Audio.Bridges'; Project = Join-Path $compileRoot 'bridges\Zombera.Audio.Bridges.csproj' },
    @{ Name = 'Zombera.Editor.Audio'; Project = Join-Path $compileRoot 'editor\Zombera.Editor.Audio.csproj' },
    @{ Name = 'Zombera.Audio.Tests'; Project = Join-Path $compileRoot 'tests\Zombera.Audio.Tests.csproj' },
    @{ Name = 'Zombera.Audio.Probe'; Project = Join-Path $compileRoot 'probe\Zombera.Audio.Probe.csproj' }
)

# The harness-only stubs are only needed while the live assembly lacks the type. Zombera.AI.dll now defines
# StealthActionEvent, so v3f/v3g must use it instead of the stub; Zombera.Gameplay.dll still lacks the weapon
# events, so v3g keeps its stub.
$liveAi = Join-Path $repoRoot 'Library\ScriptAssemblies\Zombera.AI.dll'
$liveGameplay = Join-Path $repoRoot 'Library\ScriptAssemblies\Zombera.Gameplay.dll'
$stealthContract = if (($Stage -eq 'v3f' -or $Stage -eq 'v3g') -and
    -not (Test-AssemblyTypeName $liveAi 'StealthActionEvent')) { 'true' } else { 'false' }
$weaponContract = if ($Stage -eq 'v3g' -and
    -not (Test-AssemblyTypeName $liveGameplay 'WeaponFiredEvent')) { 'true' } else { 'false' }
$buildsOk = $true
$summary = @()
foreach ($item in $projects) {
    $logPath = Join-Path $logRoot ($item.Name + '.build.log')
    Write-Host ("BUILD {0}" -f $item.Name) -ForegroundColor Cyan
    $buildArgs = @('build', $item.Project, '-nologo', '-v:m',
        "-p:SfxStageRoot=$stageRoot", "-p:SfxBuildRoot=$buildRoot",
        "-p:SfxStealthContract=$stealthContract", "-p:SfxWeaponContract=$weaponContract")
    $output = & dotnet @buildArgs 2>&1
    $buildExit = $LASTEXITCODE
    $output | Set-Content -Path $logPath -Encoding UTF8
    $errors = @($output | Where-Object { $_ -match ': error ' })
    $ok = ($buildExit -eq 0 -and $errors.Count -eq 0)
    if (-not $ok) {
        $buildsOk = $false
        foreach ($errorLine in $errors) { Write-Host ("  " + $errorLine) -ForegroundColor Red }
    }
    else {
        Write-Host ("  OK ({0} errors)" -f $errors.Count) -ForegroundColor Green
    }

    $summary += [pscustomobject]@{ Assembly = $item.Name; Exit = $buildExit; Errors = $errors.Count; Ok = $ok }
}

# v3i/live only: every AgentScripts\sfx\*.cs must still compile against these assemblies.
$probeAllOk = $true
$probeAllSummary = @()
if ($Stage -eq 'v3i' -or $Stage -eq 'live') {
    $probeAll = Invoke-AgentSfxProbeAllBuilds $stageRoot $buildRoot (Join-Path $logRoot 'probeall')
    $probeAllOk = $probeAll.Ok
    $probeAllSummary = $probeAll.Rows
    if (-not $probeAllOk) { $buildsOk = $false }
}

$testsDll = Join-Path $buildRoot 'tests\Zombera.Audio.Tests.dll'
$resultXml = Join-Path $runRoot 'test-results.xml'
$testLog = Join-Path $logRoot 'tests.run.log'
$passed = 0
$failed = 0
$testExit = 1
if (Test-Path $testsDll) {
    Write-Host 'RUN tests' -ForegroundColor Cyan
    $testOutput = & dotnet $testsDll "--result=$resultXml;format=nunit3" --labels=Off 2>&1
    $testExit = $LASTEXITCODE
    $testOutput | Set-Content -Path $testLog -Encoding UTF8
    if (Test-Path $resultXml) {
        $document = [xml](Get-Content -Path $resultXml -Raw)
        $cases = @($document.SelectNodes("//*[local-name()='test-case']"))
        $passed = @($cases | Where-Object { $_.result -eq 'Passed' }).Count
        $failed = @($cases | Where-Object { $_.result -eq 'Failed' }).Count
    }
}

$testsOk = ($testExit -eq 0 -and $failed -eq 0 -and $passed -gt 0)
Write-Host ''
foreach ($row in $summary) {
    Write-Host ("{0,-24} exit={1} errors={2}" -f $row.Assembly, $row.Exit, $row.Errors)
}
foreach ($row in $probeAllSummary) {
    Write-Host ("PROBE {0,-30} exit={1} errors={2}" -f $row.File, $row.Exit, $row.Errors)
}
Write-Host ("tests passed={0} failed={1} exit={2}" -f $passed, $failed, $testExit)

if ($buildsOk -and $testsOk) {
    Write-Host 'SFX OFFLINE: GREEN' -ForegroundColor Green
    exit 0
}

Write-Host 'SFX OFFLINE: RED' -ForegroundColor Red
exit 1
