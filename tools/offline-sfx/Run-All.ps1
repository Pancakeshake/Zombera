#requires -Version 5.1
<#
    One-command offline build + test for the staged SFX service (v1/v1b, v2a, v2b, v2c, v3a, v3c, v3d, v3e, v3f, v3g, v3h). No Unity, no dotnet test.

      -Stage v1 (default) reads artifacts\sfx\stage; -Stage v2a reads stage-v2a; -Stage v2b reads stage-v2b;
      -Stage v2c reads stage-v2c; -Stage v3a reads stage-v3a; -Stage v3c reads stage-v3c; -Stage v3d reads stage-v3d.
      -Stage v3e reads stage-v3e and points ZOMBERA_SFX_MAPPING at stage-v3e\mapping.md (40 rows).
      -Stage v3f reads stage-v3f, points ZOMBERA_SFX_MAPPING at stage-v3f\mapping.md (40 rows) and adds the
      harness-only Zombera.AI.StealthContract stub from tools\offline-sfx\contract (the live Zombera.AI.dll lacks
      StealthActionEvent). v3d also points ZOMBERA_SFX_MAPPING at stage-v3d\mapping.md (38 rows).
      -Stage v3g reads stage-v3g, points ZOMBERA_SFX_MAPPING at stage-v3g\mapping.md (50 rows) and loads BOTH
      harness-only stubs: Zombera.AI.StealthContract (still needed by the stealth partial) and
      Zombera.Gameplay.WeaponContract (WeaponEvents.cs; the live Zombera.Gameplay.dll lacks those types).
      -Stage v3h reads stage-v3h (stage-v3d + graze routing) and points ZOMBERA_SFX_MAPPING at
      stage-v3h\mapping.md (38 rows); no harness-only stub is needed (v3h has no stealth/weapon partial).

      -RunRootOverride <path> redirects every build/log/test output (and the legacy test root) under that path,
      so an earlier frozen stage can be re-verified without writing its own runs\<stage> folder.

      1. Compiles the staged runtime, bridges, editor and probe sources against the real
         Library\ScriptAssemblies + Unity managed/editor DLLs (probe = AgentScripts\sfx\SfxProbe.cs).
      2. Builds and runs the SAME EditMode test sources through NUnitLite.
      3. Exit 0 only when every build has 0 errors and every test passes.
#>
[CmdletBinding()]
param(
    [ValidateSet('v1', 'v2a', 'v2b', 'v2c', 'v3a', 'v3c', 'v3d', 'v3e', 'v3f', 'v3g', 'v3h')] [string]$Stage = 'v1',
    [string]$RunRootOverride = ''
)

$ErrorActionPreference = 'Stop'
$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labRoot '..\..')).Path
$compileRoot = Join-Path $labRoot 'compile'
if ($Stage -eq 'v3h') {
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

# Stages before v3a were authored against the 27-row mapping. Keep their frozen tests green
# after mapping.md gained A1 by giving them a legacy root with a pre-A1 mapping snapshot.
function Initialize-LegacyTestRoot([string]$SourceRoot, [string]$LegacyRoot) {
    $assets = Join-Path $LegacyRoot 'Assets'
    $mappingDir = Join-Path $LegacyRoot 'artifacts\sfx'
    New-Item -ItemType Directory -Force -Path $LegacyRoot, $mappingDir, $assets | Out-Null
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText((Join-Path $LegacyRoot 'AGENTS.md'), "# Legacy SFX mapping root`n", $utf8)
    $mapping = Get-Content (Join-Path $repoRoot 'artifacts\sfx\mapping.md')
    $legacyMapping = $mapping | Where-Object { $_ -notmatch '^\|\s*(2[8-9]|3[0-9])\s*\|' }
    [System.IO.File]::WriteAllLines((Join-Path $mappingDir 'mapping.md'), $legacyMapping, $utf8)

    $thirdParty = Join-Path $assets '03_ThirdParty'
    New-Item -ItemType Directory -Force -Path $thirdParty | Out-Null
    $packLink = Join-Path $thirdParty 'Universal Sound FX'
    if (-not (Test-Path -LiteralPath $packLink)) {
        New-Item -ItemType Junction -Path $packLink `
            -Target (Join-Path $repoRoot 'Assets\03_ThirdParty\Universal Sound FX') | Out-Null
    }

    # Copy the stage's own 27-cue manifest; never read the (possibly applied) Assets copy.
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

if ($Stage -eq 'v3a' -or $Stage -eq 'v3c' -or $Stage -eq 'v3d' -or $Stage -eq 'v3e' -or $Stage -eq 'v3f' -or $Stage -eq 'v3g' -or $Stage -eq 'v3h') {
    $env:ZOMBERA_SFX_MANIFEST = Join-Path $stageRoot 'Assets\Editor\Audio\sfx-manifest.json'
    Remove-Item Env:ZOMBERA_ROOT -ErrorAction SilentlyContinue
    if ($Stage -eq 'v3d' -or $Stage -eq 'v3e' -or $Stage -eq 'v3f' -or $Stage -eq 'v3g' -or $Stage -eq 'v3h') {
        $env:ZOMBERA_SFX_MAPPING = Join-Path $stageRoot 'mapping.md'
    }
    else {
        Remove-Item Env:ZOMBERA_SFX_MAPPING -ErrorAction SilentlyContinue
    }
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

$stealthContract = if ($Stage -eq 'v3f' -or $Stage -eq 'v3g') { 'true' } else { 'false' }
$weaponContract = if ($Stage -eq 'v3g') { 'true' } else { 'false' }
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
Write-Host ("tests passed={0} failed={1} exit={2}" -f $passed, $failed, $testExit)

if ($buildsOk -and $testsOk) {
    Write-Host 'SFX OFFLINE: GREEN' -ForegroundColor Green
    exit 0
}

Write-Host 'SFX OFFLINE: RED' -ForegroundColor Red
exit 1
