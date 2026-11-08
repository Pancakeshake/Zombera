# Test-OrchRecipesLongJobs.ps1 - fake-only tests for dev-build, playtest-baseline and offline-lab.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$runRoot = Join-Path $testState ('longjobs-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runRoot -Force
$recipeExe = Join-Path $labRoot 'scripts\orch\Invoke-OrchRecipe.ps1'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchGateCommands.ps1')
. (Join-Path $labRoot 'scripts\orch\tools\OrchToolStreamCapture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipePaths.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeCatalog.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeGate.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeProcess.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeValidate.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeRun.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeBench.ps1')
$script:passes = 0; $script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function New-Case([string] $Name) {
    $dir = Join-Path $runRoot $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
function Add-TestEvent([string] $Root, [string] $Cmd, [hashtable] $Fields = @{}) {
    $path = Join-Path $Root 'events.jsonl'
    $seq = 1
    if (Test-Path -LiteralPath $path) { $seq = @(Get-Content -LiteralPath $path | Where-Object { $_.Trim() }).Count + 1 }
    $event = [ordered]@{ seq = $seq; utc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); actor = 'tester'; cmd = $Cmd }
    foreach ($key in $Fields.Keys) { $event[$key] = $Fields[$key] }
    [IO.File]::AppendAllText($path, (($event | ConvertTo-Json -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
function New-Store([string] $Name, [string] $Id = 'e1', [string] $Kind = 'editor') {
    $dir = New-Case $Name
    Add-TestEvent $dir 'queue.book' @{ id = $Id; owner = 'tester'; kind = $Kind; booking = 'fake.json' }
    Add-TestEvent $dir 'queue.go' @{ id = $Id }
    return $dir
}
function Write-Text([string] $Path, [string] $Text) {
    $parent = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $parent)) { $null = New-Item -ItemType Directory -Path $parent -Force }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function New-Project([string] $Name, [string] $RunId = '20261105-120000-test') {
    $root = Join-CasePath $Name 'project'
    $null = New-Item -ItemType Directory -Path (Join-Path $root 'artifacts\jobs') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $root 'artifacts\build') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $root 'artifacts\playtest') -Force
    return $root
}
function Join-CasePath([string] $Name, [string] $Child) {
    $dir = Join-Path $runRoot $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    return (Join-Path $dir $Child)
}
function Write-LastBuild([string] $Root, [int] $Errors = 20, [DateTime] $When = [DateTime]::MinValue) {
    $path = Join-Path $Root 'artifacts\build\last-build.txt'
    Write-Text $path ("buildId=prior-20261104`r`nresult=Succeeded`r`nbuildSeconds=10`r`ntotalSizeMB=100`r`ntotalErrors=$Errors`r`ntotalWarnings=1`r`nwallSeconds=12`r`n")
    if ($When -ne [DateTime]::MinValue) { (Get-Item -LiteralPath $path).LastWriteTimeUtc = $When }
}
function Write-LastJob([string] $Root, [string] $Job, [string] $Running, [string] $Ok, [string] $Extra = '') {
    $started = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
    $text = "job=$Job`r`nrunning=$Running`r`nok=$Ok`r`nstartedUtc=$started`r`nfinishedUtc=$started`r`n--- details ---`r`n$Extra`r`n"
    Write-Text (Join-Path $Root 'artifacts\jobs\last-job.txt') $text
}
function Write-PriorRun([string] $Root, [string] $Name, [DateTime] $ArmedUtc) {
    $path = Join-Path $Root "artifacts\playtest\$Name\run.json"
    $stamp = $ArmedUtc.ToString('o')
    Write-Text $path ("{`"runId`":`"$Name`",`"outcome`":`"joined+settled`",`"timestamps`":{`"armedUtc`":`"$stamp`"}}")
}
function Invoke-LongRun([string] $Id, [string] $State, [string] $Root, [string] $Mode, [int] $Timeout = 30, [string] $Slot = 'e1', [string] $Fixture = '', [int] $NewErrors = 20) {
    $env:ORCH_LONG_FAKE_MODE = $Mode
    $env:ORCH_LONG_FAKE_ROOT = $Root
    $env:ORCH_LONG_FAKE_RUN_ID = '20261105-120000-test'
    $env:ORCH_LONG_FIXTURE_RUN = $Fixture
    $env:ORCH_LONG_NEW_ERRORS = [string]$NewErrors
    $recipe = Get-OrchRecipeById $catalog $Id
    $params = Resolve-OrchRecipeParameters -Recipe $recipe -Params @{}
    if ([string]::IsNullOrWhiteSpace($Slot)) { $Slot = '' }
    return Invoke-OrchRecipeRun -Catalog $catalog -Recipe $recipe -Parameters $params -LabRoot $labRoot `
        -StateRoot $State -Slot $Slot -TestExecutorPath $fake -TestTimeoutSeconds $Timeout `
        -TestIdentity 'normal' -ProjectArtifactRoot $Root
}
function Get-Events([string] $Root) {
    $path = Join-Path $Root 'fake-events.jsonl'
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    return @(Get-Content -LiteralPath $path | Where-Object { $_.Trim() } | ForEach-Object { $_ | ConvertFrom-Json })
}
function Clear-Events([string] $Root) { Remove-Item -LiteralPath (Join-Path $Root 'fake-events.jsonl') -ErrorAction SilentlyContinue }
function Invoke-Cli([string[]] $Arguments, [hashtable] $Env = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $recipeExe) + $Arguments | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $psi.WorkingDirectory = $runRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($key in $Env.Keys) { $psi.EnvironmentVariables[$key] = [string]$Env[$key] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start(); $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    $null = $p.WaitForExit(120000)
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(10000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(10000)) { $stderr = $err.Result } } catch { }
    $code = if ($p.HasExited) { $p.ExitCode } else { -999 }
    $p.Dispose()
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr }
}
$fake = Join-Path $runRoot 'fake.ps1'
$fakeBody = @'
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$line = $args -join ' '
$root = [string]$env:ORCH_LONG_FAKE_ROOT
$mode = [string]$env:ORCH_LONG_FAKE_MODE
$event = [ordered]@{ mode = $mode; args = @($args) } | ConvertTo-Json -Compress -Depth 4
[IO.File]::AppendAllText((Join-Path $root 'fake-events.jsonl'), $event + "`n", (New-Object System.Text.UTF8Encoding($false)))
function Write-Keys([string] $Path, [string[]] $Lines) {
    $parent = Split-Path -Parent $Path
    if (-not (Test-Path -LiteralPath $parent)) { $null = New-Item -ItemType Directory -Path $parent -Force }
    [IO.File]::WriteAllText($Path, (($Lines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
}
function Write-Job([string] $Job, [string] $Running, [string] $Ok, [string] $Extra = '') {
    $now = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
    Write-Keys (Join-Path $root 'artifacts\jobs\last-job.txt') @("job=$Job", "running=$Running", "ok=$Ok", "startedUtc=$now", "finishedUtc=$now", '--- details ---', $Extra)
}
if ($line -match 'DevelopmentBuild\.Queue') {
    if ($mode -eq 'dev-refused') { [Console]::Out.WriteLine('REFUSED: another job is running'); exit 6 }
    [Console]::Out.WriteLine('QUEUED development build 20261105-120000')
    if ($mode -eq 'dev-never') { Write-Job 'build: development player' 'true' 'false'; exit 0 }
    Write-Job 'build: development player' 'false' 'true' 'buildId=20261105-120000'
    $errors = 20
    if ($env:ORCH_LONG_NEW_ERRORS) { $errors = [int]$env:ORCH_LONG_NEW_ERRORS }
    $result = 'Succeeded'
    Write-Keys (Join-Path $root 'artifacts\build\last-build.txt') @('buildId=20261105-120000', "result=$result", 'buildSeconds=12.5', 'totalSizeMB=777.5', "totalErrors=$errors", 'totalWarnings=4', 'wallSeconds=20.0')
    if ($mode -eq 'dev-stale') { (Get-Item -LiteralPath (Join-Path $root 'artifacts\build\last-build.txt')).LastWriteTimeUtc = (Get-Date).ToUniversalTime().AddHours(-1) }
    $pipeline = 'Pipeline: Runtime server ENABLED in build'
    if ($mode -eq 'dev-no-pipeline') { $pipeline = 'Pipeline: nothing to see' }
    [IO.File]::AppendAllText((Join-Path $root 'Editor.log'), $pipeline + "`r`n", (New-Object System.Text.UTF8Encoding($false)))
    exit 0
}
if ($line -match 'GetActiveScene') {
    $scene = 'Boot'; if ($mode -eq 'play-scene-mainmenu') { $scene = 'MainMenu' }
    [Console]::Out.WriteLine('{"data":{"result":{"success":true,"result":"' + $scene + '"}}}')
    exit 0
}
if ($line -match 'zombera_playtest_arm') {
    $runId = [string]$env:ORCH_LONG_FAKE_RUN_ID
    $ok = 'true'; if ($mode -eq 'play-job-not-ok') { $ok = 'false' }
    Write-Job 'playtest arm' 'false' $ok "runId=$runId"
    $runDir = Join-Path $root "artifacts\playtest\$runId"
    $null = New-Item -ItemType Directory -Path $runDir -Force
    if ($env:ORCH_LONG_FIXTURE_RUN -and (Test-Path -LiteralPath $env:ORCH_LONG_FIXTURE_RUN)) {
        Copy-Item -LiteralPath $env:ORCH_LONG_FIXTURE_RUN -Destination (Join-Path $runDir 'run.json') -Force
    }
    if ($mode -eq 'play-arm-nonzero') { [Console]::Error.WriteLine('connection closed when play mode started'); exit 7 }
    exit 0
}
if ($line -match 'Wait-PlayTestRun\.ps1') { [Console]::Out.WriteLine('run complete'); exit 0 }
if ($line -match 'Build-Offline\.ps1') {
    $tree = $null
    for ($i = 0; $i -lt $args.Count; $i++) { if ($args[$i] -eq '-SourceRoot') { $tree = [string]$args[$i + 1] } }
    $workspace = Split-Path -Parent $tree
    $out = Join-Path $workspace 'gen\src-test'
    foreach ($asm in @('Zombera.Core', 'Zombera.Gameplay', 'Zombera.World', 'Zombera.World.City')) {
        if ($mode -eq 'offline-missing-dll' -and $asm -eq 'Zombera.World.City') { continue }
        $dll = Join-Path $out (Join-Path $asm (Join-Path 'bin' ($asm + '.dll')))
        $null = New-Item -ItemType Directory -Path (Split-Path -Parent $dll) -Force
        [IO.File]::WriteAllText($dll, 'fake-dll-' + $asm, (New-Object System.Text.UTF8Encoding($false)))
        $errors = 0; if ($mode -eq 'offline-compile-errors' -and $asm -eq 'Zombera.Core') { $errors = 1 }
        [Console]::Out.WriteLine("ASM $asm errors=$errors warnings=0")
    }
    [Console]::Out.WriteLine("SOURCE=$tree")
    if ($mode -ne 'offline-no-out') { [Console]::Out.WriteLine("OUT=$out") }
    if ($mode -eq 'offline-compile-errors') { exit 1 }
    exit 0
}
if ($line -match 'Run-Tests\.ps1') {
    $lib = $null
    for ($i = 0; $i -lt $args.Count; $i++) { if ($args[$i] -eq '-LibOverride') { $lib = [string]$args[$i + 1] } }
    $workspace = Split-Path -Parent $lib
    $trxDir = Join-Path $workspace 'tests\TestResults'
    $null = New-Item -ItemType Directory -Path $trxDir -Force
    $total = 5; $passed = 5; $failed = 0; $skipped = 0
    if ($mode -eq 'offline-tests-failed') { $passed = 3; $failed = 2 }
    if ($mode -eq 'offline-tests-format') { [Console]::Out.WriteLine('no counts at all'); exit 0 }
    $trx = "<?xml version=`"1.0`" encoding=`"utf-8`"?><TestRun><ResultSummary><Counters total=`"$total`" passed=`"$passed`" failed=`"$failed`" skipped=`"$skipped`" /></ResultSummary></TestRun>"
    [IO.File]::WriteAllText((Join-Path $trxDir 'offline-world.trx'), $trx, (New-Object System.Text.UTF8Encoding($false)))
    if ($mode -eq 'offline-zero-trx') {
        $zeroTrx = "<?xml version=`"1.0`" encoding=`"utf-8`"?><TestRun><ResultSummary><Counters total=`"0`" executed=`"0`" passed=`"0`" failed=`"0`" skipped=`"0`" /></ResultSummary></TestRun>"
        [IO.File]::WriteAllText((Join-Path $trxDir 'offline-world.trx'), $zeroTrx, (New-Object System.Text.UTF8Encoding($false)))
        [Console]::Out.WriteLine('Test Run Summary')
        [Console]::Out.WriteLine('  Overall result: Warning')
        [Console]::Out.WriteLine('  Test Count: 70, Passed: 69, Failed: 0, Warnings: 0, Inconclusive: 0, Skipped: 1')
        exit 0
    }
    [Console]::Out.WriteLine("Passed: $passed")
    if ($mode -eq 'offline-trx-wins') {
        [Console]::Out.WriteLine('  Test Count: 70, Passed: 69, Failed: 0, Warnings: 0, Inconclusive: 0, Skipped: 1')
    }
    if ($mode -eq 'offline-fallback') { [Console]::Out.WriteLine('Zombera.Core: not in -LibOverride, using baseline gen\ours') }
    if ($failed -gt 0) { exit 1 }
    exit 0
}
[Console]::Error.WriteLine('unknown long-jobs fake mode'); exit 99
'@
[IO.File]::WriteAllText($fake, $fakeBody, (New-Object Text.UTF8Encoding($false)))
$catalog = Read-OrchRecipeCatalog
$fixture = Join-Path $runRoot 'fixture-run.json'
$fixtureDoc = [ordered]@{
    runId = 'fixture'; outcome = 'joined+settled'; joinedMs = 71500
    settlePhase = [ordered]@{ frames = 1; fpsMedian = 4.707905090572659 }
    counters = @([ordered]@{ key = 'mainThreadMs'; available = $true; p50 = 757.3045; mean = 757.3045 })
    options = [ordered]@{ settleSeconds = 5 }
}
Write-Text $fixture ($fixtureDoc | ConvertTo-Json -Depth 8)
$fixtureUnavailable = Join-Path $runRoot 'fixture-unavailable.json'
$fixtureDoc.counters[0].available = $false
Write-Text $fixtureUnavailable ($fixtureDoc | ConvertTo-Json -Depth 8)
$editorStore = New-Store 'editor-store'
$offlineState = New-Case 'offline-state'

Write-Host '1: dev-build gate, job-running, REFUSED and semantic outcomes'
$root = New-Project 'dev-noslot'; $r = Invoke-LongRun 'unity.dev-build' $editorStore $root 'dev-happy' 30 ''
Check 'dev-build no slot exits 6' ($r.ExitCode -eq 6 -and $r.Result.status -eq 'blocked') "exit=$($r.ExitCode)"
Check 'dev-build no slot starts no child' (-not (Test-Path (Join-Path $root 'fake-events.jsonl'))) ''
$root = New-Project 'dev-running'; Write-LastJob $root 'build: development player' 'true' 'true'; Clear-Events $root
$r = Invoke-LongRun 'unity.dev-build' $editorStore $root 'dev-happy' 30
Check 'dev-build job-running is blocked' ($r.ExitCode -eq 6 -and $r.Result.errorCode -eq 'job-running') "exit=$($r.ExitCode) $($r.Result.errorCode)"
Check 'dev-build job-running starts no child' (-not (Test-Path (Join-Path $root 'fake-events.jsonl'))) ''
$root = New-Project 'dev-refused'; $r = Invoke-LongRun 'unity.dev-build' $editorStore $root 'dev-refused' 30
Check 'dev-build REFUSED is blocked' ($r.ExitCode -eq 6 -and $r.Result.errorCode -eq 'queue-refused') "exit=$($r.ExitCode) $($r.Result.errorCode)"
$root = New-Project 'dev-happy'; Write-LastBuild $root 20; (Get-Item (Join-Path $root 'artifacts\build\last-build.txt')).LastWriteTimeUtc = (Get-Date).ToUniversalTime(); Write-Text (Join-Path $root 'Editor.log') "old line`r`n"
$r = Invoke-LongRun 'unity.dev-build' $editorStore $root 'dev-happy' 60
$dev = $r.Result.devBuild
Check 'dev-build happy passes' ($r.ExitCode -eq 0 -and $r.Result.status -eq 'passed') "exit=$($r.ExitCode) $($r.Result.errorCode)"
Check 'dev-build errorsDelta is 0' ([int]$dev.previousTotalErrors -eq 20 -and [int]$dev.totalErrors -eq 20 -and [int]$dev.errorsDelta -eq 0) ($dev | ConvertTo-Json -Compress)
Check 'dev-build pipeline server is enabled' ([bool]$dev.pipelineServerEnabled) ($dev | ConvertTo-Json -Compress)
Check 'dev-build writes its five declared outputs' (@('dev-build.json','last-build.txt','last-build-prior.txt','last-job.txt','editor-log-pipeline.txt' | Where-Object { -not (Test-Path (Join-Path $r.Result.artifacts.runDir $_)) }).Count -eq 0) $r.Result.artifacts.runDir
$root = New-Project 'dev-errors'; Write-LastBuild $root 20; Write-Text (Join-Path $root 'Editor.log') ''
$r = Invoke-LongRun 'unity.dev-build' $editorStore $root 'dev-happy' 60 'e1' '' 23
Check 'dev-build errors-increased fails' ($r.ExitCode -eq 1 -and $r.Result.errorCode -eq 'errors-increased') "exit=$($r.ExitCode) $($r.Result.errorCode)"
$root = New-Project 'dev-pipeline'; Write-LastBuild $root 20
$r = Invoke-LongRun 'unity.dev-build' $editorStore $root 'dev-no-pipeline' 60
Check 'dev-build missing pipeline line fails' ($r.ExitCode -eq 1 -and $r.Result.errorCode -eq 'pipeline-server-missing') "exit=$($r.ExitCode) $($r.Result.errorCode)"
$root = New-Project 'dev-stale'; Write-LastBuild $root 20
$r = Invoke-LongRun 'unity.dev-build' $editorStore $root 'dev-stale' 60
Check 'dev-build stale report fails' ($r.ExitCode -eq 1 -and $r.Result.errorCode -eq 'build-report-stale') "exit=$($r.ExitCode) $($r.Result.errorCode)"
$root = New-Project 'dev-warmup'; Write-LastBuild $root 20 ((Get-Date).ToUniversalTime().AddHours(-1)); Write-Text (Join-Path $root 'fake-editor-start.txt') (Get-Date).ToUniversalTime().ToString('o'); Write-Text (Join-Path $root 'Editor.log') ''
$r = Invoke-LongRun 'unity.dev-build' $editorStore $root 'dev-happy' 60
Check 'dev-build warmUp is true when prior build predates editor start' ($true -eq [bool]$r.Result.devBuild.warmUp) ($r.Result.devBuild | ConvertTo-Json -Compress)
$root = New-Project 'dev-nowarm'; Write-LastBuild $root 20 ((Get-Date).ToUniversalTime()); Write-Text (Join-Path $root 'fake-editor-start.txt') (Get-Date).ToUniversalTime().AddHours(-1).ToString('o'); Write-Text (Join-Path $root 'Editor.log') ''
$r = Invoke-LongRun 'unity.dev-build' $editorStore $root 'dev-happy' 60
Check 'dev-build warmUp is false when prior build is newer' ($false -eq [bool]$r.Result.devBuild.warmUp -and $null -ne $r.Result.devBuild.warmUp) ($r.Result.devBuild | ConvertTo-Json -Compress)
$root = New-Project 'dev-never'; $r = Invoke-LongRun 'unity.dev-build' $editorStore $root 'dev-never' 1
Check 'dev-build job that never finishes times out' ($r.ExitCode -eq 124 -and $r.Result.status -eq 'timed-out') "exit=$($r.ExitCode) $($r.Result.status)"

Write-Host '2: playtest scene, arm, wait and run.json fields'
$root = New-Project 'play-noslot'; $r = Invoke-LongRun 'unity.playtest-baseline' $editorStore $root 'play-happy' 30 ''
Check 'playtest no slot exits 6' ($r.ExitCode -eq 6 -and $r.Result.status -eq 'blocked') "exit=$($r.ExitCode)"
Check 'playtest no slot starts no child' (-not (Test-Path (Join-Path $root 'fake-events.jsonl'))) ''
$root = New-Project 'play-scene'; Write-Text (Join-Path $root 'fake-editor-start.txt') (Get-Date).ToUniversalTime().ToString('o')
$r = Invoke-LongRun 'unity.playtest-baseline' $editorStore $root 'play-scene-mainmenu' 60 'e1' $fixture
Check 'playtest MainMenu fails scene-not-boot' ($r.ExitCode -eq 1 -and $r.Result.errorCode -eq 'scene-not-boot') "exit=$($r.ExitCode) $($r.Result.errorCode)"
Check 'playtest MainMenu never arms' (-not (@(Get-Events $root) | Where-Object { ($_.args -join ' ') -match 'zombera_playtest_arm' }).Count) ''
$root = New-Project 'play-armdrop'; Write-Text (Join-Path $root 'fake-editor-start.txt') (Get-Date).ToUniversalTime().ToString('o')
$r = Invoke-LongRun 'unity.playtest-baseline' $editorStore $root 'play-arm-nonzero' 60 'e1' $fixture
Check 'playtest arm nonzero still continues' ($r.ExitCode -eq 0 -and $r.Result.status -eq 'passed') "exit=$($r.ExitCode) $($r.Result.errorCode)"
$root = New-Project 'play-happy'; Write-Text (Join-Path $root 'fake-editor-start.txt') (Get-Date).ToUniversalTime().ToString('o')
$r = Invoke-LongRun 'unity.playtest-baseline' $editorStore $root 'play-happy' 60 'e1' $fixture
$play = $r.Result.playtest
Check 'playtest happy passes' ($r.ExitCode -eq 0 -and $r.Result.status -eq 'passed') "exit=$($r.ExitCode) $($r.Result.errorCode)"
Check 'playtest reports all five numbers' ([double]$play.joinedMs -eq 71500 -and [double]$play.fpsMedian -eq 4.707905090572659 -and [double]$play.mainThreadMsP50 -eq 757.3045 -and [double]$play.mainThreadMsMean -eq 757.3045 -and [double]$play.settleSeconds -eq 5 -and [int]$play.settleFrames -eq 1) ($play | ConvertTo-Json -Compress)
Check 'playtest writes its declared outputs' (@('playtest.json','run.json','last-job.txt','wait-playtest.txt' | Where-Object { -not (Test-Path (Join-Path $r.Result.artifacts.runDir $_)) }).Count -eq 0) $r.Result.artifacts.runDir
$root = New-Project 'play-unavailable'; Write-Text (Join-Path $root 'fake-editor-start.txt') (Get-Date).ToUniversalTime().ToString('o')
$r = Invoke-LongRun 'unity.playtest-baseline' $editorStore $root 'play-happy' 60 'e1' $fixtureUnavailable
Check 'playtest unavailable mainThreadMs reports null' ($null -eq $r.Result.playtest.mainThreadMsP50 -and $null -eq $r.Result.playtest.mainThreadMsMean) ($r.Result.playtest | ConvertTo-Json -Compress)
$root = New-Project 'play-discard-true'; Write-Text (Join-Path $root 'fake-editor-start.txt') (Get-Date).ToUniversalTime().ToString('o')
$r = Invoke-LongRun 'unity.playtest-baseline' $editorStore $root 'play-happy' 60 'e1' $fixture
Check 'playtest discard is true without a prior run' ([bool]$r.Result.playtest.discard) ($r.Result.playtest | ConvertTo-Json -Compress)
$root = New-Project 'play-discard-false'; Write-Text (Join-Path $root 'fake-editor-start.txt') (Get-Date).ToUniversalTime().AddHours(-1).ToString('o')
Write-PriorRun $root 'prior' (Get-Date).ToUniversalTime()
$r = Invoke-LongRun 'unity.playtest-baseline' $editorStore $root 'play-happy' 60 'e1' $fixture
Check 'playtest discard is false when the prior run is newer' ($false -eq [bool]$r.Result.playtest.discard) ($r.Result.playtest | ConvertTo-Json -Compress)
$root = New-Project 'play-newest-prior'; Write-Text (Join-Path $root 'fake-editor-start.txt') (Get-Date).ToUniversalTime().AddMinutes(-90).ToString('o')
Write-PriorRun $root '20261105-100000-oldest' (Get-Date).ToUniversalTime().AddHours(-3)
Write-PriorRun $root '20261105-110000-middle' (Get-Date).ToUniversalTime().AddHours(-2)
Write-PriorRun $root '20261105-120000-newest' (Get-Date).ToUniversalTime().AddHours(-1)
$r = Invoke-LongRun 'unity.playtest-baseline' $editorStore $root 'play-happy' 60 'e1' $fixture
Check 'playtest discard uses the newest prior run' ($false -eq [bool]$r.Result.playtest.discard) ($r.Result.playtest | ConvertTo-Json -Compress)
$nullFields = '{"outcome":"joined+settled","joinedMs":null,"settlePhase":{"frames":1,"fpsMedian":null},"counters":[{"key":"mainThreadMs","available":true,"p50":null,"mean":null}],"options":{"settleSeconds":5}}' | ConvertFrom-Json
$f = Get-OrchRecipePlaytestFields $nullFields
Check 'playtest present-but-null numeric fields stay null' ($null -eq $f.JoinedMs -and $null -eq $f.FpsMedian -and $null -eq $f.MainThreadMsP50 -and $null -eq $f.MainThreadMsMean -and [bool]$f.Ok) ($f | ConvertTo-Json -Compress)

Write-Host '3: offline-lab mirror, compile, DLL staging and tests'
$root = Join-CasePath 'offline-happy' 'project'; Write-Text (Join-Path $root 'Assets\01_Game\Game.cs') 'class Game {}'; Write-Text (Join-Path $root 'Assets\Editor\Tool.cs') 'class Tool {}'; Write-Text (Join-Path $root 'Assets\Tests\GameTests.cs') 'class GameTests {}'
$r = Invoke-LongRun 'world.offline-lab' $offlineState $root 'offline-happy' 120 ''
$off = $r.Result.offlineLab
Check 'offline-lab needs no slot and passes' ($r.ExitCode -eq 0 -and $r.Result.status -eq 'passed') "exit=$($r.ExitCode) $($r.Result.errorCode)"
Check 'offline-lab mirrors the three source trees' (@(Get-ChildItem (Join-Path $root 'offline-world\tree\Assets') -Recurse -File | Where-Object { $_.Extension -in @('.cs','.asmdef','.asmref') }).Count -eq 3) ''
Check 'offline-lab stages four DLLs' (@(Get-ChildItem (Join-Path $root 'offline-world\lib') -File).Count -eq 4) ''
Check 'offline-lab reports four assemblies and counts' (@($off.assemblies).Count -eq 4 -and [int]$off.passed -eq 5 -and [int]$off.failed -eq 0 -and [int]$off.total -eq 5) ($off | ConvertTo-Json -Compress)
Check 'offline-lab writes its three declared outputs' (@('offline-lab.json','compile.txt','tests.txt' | Where-Object { -not (Test-Path (Join-Path $r.Result.artifacts.runDir $_)) }).Count -eq 0) $r.Result.artifacts.runDir
$root = Join-CasePath 'offline-compile' 'project'; Write-Text (Join-Path $root 'Assets\01_Game\Game.cs') 'class Game {}'
$r = Invoke-LongRun 'world.offline-lab' $offlineState $root 'offline-compile-errors' 120 ''
Check 'offline-lab compile errors fail' ($r.ExitCode -eq 1 -and [int]$r.Result.offlineLab.compileErrors -ge 1) "exit=$($r.ExitCode) $($r.Result.errorCode)"
$root = Join-CasePath 'offline-nodll' 'project'; Write-Text (Join-Path $root 'Assets\01_Game\Game.cs') 'class Game {}'
$r = Invoke-LongRun 'world.offline-lab' $offlineState $root 'offline-missing-dll' 120 ''
Check 'offline-lab missing DLL is dll-missing' ($r.ExitCode -eq 1 -and $r.Result.errorCode -eq 'dll-missing') "exit=$($r.ExitCode) $($r.Result.errorCode)"
$root = Join-CasePath 'offline-tests' 'project'; Write-Text (Join-Path $root 'Assets\01_Game\Game.cs') 'class Game {}'
$r = Invoke-LongRun 'world.offline-lab' $offlineState $root 'offline-tests-failed' 120 ''
Check 'offline-lab failed tests fail' ($r.ExitCode -eq 1 -and $r.Result.errorCode -eq 'tests-failed' -and [int]$r.Result.offlineLab.failed -eq 2) "exit=$($r.ExitCode) $($r.Result.errorCode)"
$root = Join-CasePath 'offline-zero-trx' 'project'; Write-Text (Join-Path $root 'Assets\01_Game\Game.cs') 'class Game {}'
$r = Invoke-LongRun 'world.offline-lab' $offlineState $root 'offline-zero-trx' 120 ''
$off = $r.Result.offlineLab
Check 'offline-lab zero-counter TRX falls back to NUnitLite' ($r.ExitCode -eq 0 -and $r.Result.status -eq 'passed' -and [int]$off.total -eq 70 -and [int]$off.passed -eq 69 -and [int]$off.failed -eq 0 -and [int]$off.skipped -eq 1) "exit=$($r.ExitCode) $($r.Result.errorCode) $($off | ConvertTo-Json -Compress)"
$root = Join-CasePath 'offline-trx-wins' 'project'; Write-Text (Join-Path $root 'Assets\01_Game\Game.cs') 'class Game {}'
$r = Invoke-LongRun 'world.offline-lab' $offlineState $root 'offline-trx-wins' 120 ''
$off = $r.Result.offlineLab
Check 'offline-lab non-zero TRX wins over NUnitLite stdout' ($r.ExitCode -eq 0 -and [int]$off.total -eq 5 -and [int]$off.passed -eq 5 -and [int]$off.failed -eq 0 -and [int]$off.skipped -eq 0) "exit=$($r.ExitCode) $($r.Result.errorCode) $($off | ConvertTo-Json -Compress)"
$root = Join-CasePath 'offline-no-out' 'project'; Write-Text (Join-Path $root 'Assets\01_Game\Game.cs') 'class Game {}'
$r = Invoke-LongRun 'world.offline-lab' $offlineState $root 'offline-no-out' 120 ''
$noOutCheck = @($r.Result.checks | Where-Object { $_.name -eq 'dll.staged' })[0]
Check 'offline-lab missing OUT line is dll-missing' ($r.ExitCode -eq 1 -and $r.Result.errorCode -eq 'dll-missing' -and $noOutCheck.detail -eq 'Build-Offline printed no OUT= line') "exit=$($r.ExitCode) $($r.Result.errorCode) $($noOutCheck.detail)"
$message = ''
try { $null = Resolve-OrchRecipeOfflineLabTreeRoot 'A:\Zombera\offline-tree' } catch { $message = $_.Exception.Message }
Check 'offline-lab refuses a tree under A:\Zombera' ($message -match 'must not be under') $message
$root = Join-CasePath 'offline-repeat' 'project'; Write-Text (Join-Path $root 'Assets\01_Game\Game.cs') 'class Game {}'
$state = New-Case 'offline-repeat-state'
$cliEnv = @{ ORCH_LONG_FAKE_MODE = 'offline-happy'; ORCH_LONG_FAKE_ROOT = $root; ORCH_LONG_FAKE_RUN_ID = '20261105-120000-test'; ORCH_LONG_FIXTURE_RUN = ''; ORCH_LONG_NEW_ERRORS = '20' }
$r = Invoke-Cli @('Run', '-Recipe', 'world.offline-lab', '-StateRoot', $state, '-TestExecutorPath', $fake, '-TestProjectArtifactRoot', $root, '-Repeat', '2', '-Json') $cliEnv
$bench = Read-OrchRecipeBenchSummary $state
$entry = if ($null -ne $bench) { $bench.entries.'world.offline-lab' } else { $null }
Check 'offline-lab -Repeat 2 writes a bench entry' ($r.exit -eq 0 -and $null -ne $entry -and [int]$entry.latest.samples -eq 2) "exit=$($r.exit) $($r.err)"
Check 'offline-lab bench has p50 and p95' ($null -ne $entry -and [double]$entry.latest.p50Ms -ge 0 -and [double]$entry.latest.p95Ms -ge 0) $(if ($null -ne $entry) { $entry.latest | ConvertTo-Json -Compress } else { 'no entry' })

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $runRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
