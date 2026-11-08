<#
.SYNOPSIS
    Tests the DeepSeek bridge's start check and exit codes, with no dsh, no network and no Unity.

.DESCRIPTION
    Runs the real Invoke-DeepSeek.ps1 and Invoke-DeepSeekBatch.ps1 against fake-dsh.js and
    stub-bridge.ps1 in a temp folder. Every process it stops is one it started. A decoy `node`
    runs throughout: it is outside every chain, so it must survive. Exit 0 means all passed.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/agents/tests/Test-DeepSeekBridge.ps1
#>
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'
$agents = Split-Path $PSScriptRoot
$bridge = Join-Path $agents 'Invoke-DeepSeek.ps1'
$batch = Join-Path $agents 'Invoke-DeepSeekBatch.ps1'
$fakeDsh = Join-Path $PSScriptRoot 'fake-dsh.js'
$stubBridge = Join-Path $PSScriptRoot 'stub-bridge.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'

$root = Join-Path ([System.IO.Path]::GetTempPath()) ('deepseek-bridge-test-' + $PID)
# Child bridges must resolve the default orch root to a fresh, empty folder under the lab's
# test-state, never the live store.
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$labTestState = Join-Path $labRoot 'test-state'
$script:testDefaultRoot = Join-Path $labTestState ('deepseek-bridge-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $script:testDefaultRoot -Force
$script:previousDefaultRoot = $env:ORCH_TEST_DEFAULT_ROOT
$env:ORCH_TEST_DEFAULT_ROOT = $script:testDefaultRoot
# A default SigMap now runs per brief; point the hook at a missing fixture so no test reaches the real one.
$script:previousTestSigmap = $env:ORCH_TEST_SIGMAP
$env:ORCH_TEST_SIGMAP = Join-Path $labTestState ('deepseek-bridge-no-sigmap-' + $PID + '.ps1')
# Every run must declare itself now; an older bridge without -Live gets nothing extra.
$live = @(if ((Get-Command $bridge).Parameters.ContainsKey('Live')) { '-Live' })
$batchLive = @(if ((Get-Command $batch).Parameters.ContainsKey('Live')) { '-Live' })
$null = New-Item -ItemType Directory -Path $root -Force
$script:failures = 0
$script:passes = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Test-Alive([int] $Id) { return [bool](Get-Process -Id $Id -ErrorAction SilentlyContinue) }

# Runs a host to completion. -OpenStdin holds its stdin open, as the Bash tool does for a command with a heredoc.
function Invoke-Host([string[]] $HostArgs, [hashtable] $Env = @{}, [switch] $OpenStdin, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.EnvironmentVariables['ORCH_TEST_DEFAULT_ROOT'] = $script:testDefaultRoot
    foreach ($k in $Env.Keys) { $psi.EnvironmentVariables[$k] = $Env[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    if (-not $OpenStdin) { $p.StandardInput.Close() }
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $t = Get-Date
    $exited = $p.WaitForExit($LimitSec * 1000)
    $sec = ((Get-Date) - $t).TotalSeconds
    if (-not $exited) { Stop-TestChain $p.Id }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $exit = if ($p.HasExited) { $p.ExitCode } else { -999 }
    return [pscustomobject]@{ exited = $exited; exit = $exit; sec = $sec; stdout = $stdout; stderr = $stderr
                              record = (Get-Record $stdout) }
}

function Get-Record([string] $Text) {
    $line = $Text -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1
    if (-not $line) { return $null }
    return $line | ConvertFrom-Json
}

function Stop-TestChain([int] $Id) {
    foreach ($c in @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$Id")) { Stop-TestChain $c.ProcessId }
    Stop-Process -Id $Id -Force -ErrorAction SilentlyContinue
}

function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    Set-Content (Join-Path $dir 'brief.md') 'fake brief'
    return $dir
}

function Invoke-Bridge([string] $Name, [string] $Mode, [string[]] $Extra = @(), [hashtable] $Env = @{}, [switch] $OpenStdin) {
    $dir = New-Case $Name
    $vars = @{ FAKE_DSH_MODE = $Mode; FAKE_DSH_COUNTER = (Join-Path $dir 'launches.txt'); FAKE_DSH_CHILD_PID = (Join-Path $dir 'child.pid') }
    foreach ($k in $Env.Keys) { $vars[$k] = $Env[$k] }
    $hostArgs = @($bridge, '-TaskFile', (Join-Path $dir 'brief.md'), '-WorkDir', $dir, '-DshEntry', $fakeDsh, '-ResultJson') + $live + $Extra
    $r = Invoke-Host $hostArgs -Env $vars -OpenStdin:$OpenStdin
    $r | Add-Member -NotePropertyName dir -NotePropertyValue $dir
    return $r
}

function Get-Launches([string] $Dir) { return [int](Get-Content (Join-Path $Dir 'launches.txt') -Raw) }

function Test-ChildGone([string] $PidFile) {
    if (-not (Test-Path $PidFile)) { return $false }
    Start-Sleep -Milliseconds 500
    return -not (Test-Alive ([int](Get-Content $PidFile -Raw)))
}

# --- the cases ------------------------------------------------------------------

function Test-NoInputVariable {
    Write-Host 'no script here names the automatic input variable'
    $hits = @()
    foreach ($f in Get-ChildItem $agents -Filter '*.ps1') {
        $tokens = $null; $errors = $null
        $null = [System.Management.Automation.Language.Parser]::ParseFile($f.FullName, [ref]$tokens, [ref]$errors)
        $hits += @($tokens | Where-Object { $_.Kind -eq 'Variable' -and $_.Name -ieq 'input' } | ForEach-Object { "$($f.Name):$($_.Extent.StartLineNumber)" })
    }
    Check 'parser finds no such variable in scripts/agents/*.ps1' ($hits.Count -eq 0) ($hits -join ', ')
}

function Test-OpenStdinRegression {
    Write-Host 'caller holds stdin open (the root cause)'
    $r = Invoke-Bridge 'open-stdin' 'healthy' -OpenStdin
    Check 'real bridge starts and exits 0' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit)"
    Check 'done in well under the 60 s the old script could not beat' ($r.sec -lt 30) "sec=$($r.sec)"

    $dir = New-Case 'open-stdin-control'
    $control = Join-Path $dir 'names-input.ps1'
    Set-Content $control ("[CmdletBinding()] param()`nSet-Content '$dir\ran.txt' ran`nif (`$false) { `$input = '' }`nexit 0")
    $c = Invoke-Host @($control) -OpenStdin -LimitSec 12
    Check 'control: a script naming the variable still blocks, so this test can see the bug' (-not (Test-Path "$dir\ran.txt")) "exit=$($c.exit)"
}

function Test-Healthy {
    Write-Host 'healthy run'
    $r = Invoke-Bridge 'healthy' 'healthy'
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'answer and session in the record' ($r.record.final -eq 'fake answer' -and $r.record.sessionId -eq 'session-fake')
    Check 'tool call counted, file attributed' ($r.record.toolCalls -eq 1 -and @($r.record.filesWritten)[0] -eq 'fake/out.txt')
    Check 'one launch, not flagged' ((Get-Launches $r.dir) -eq 1 -and -not $r.record.startHung)
    $run = $r.record.runDir
    foreach ($f in 'task.txt', 'events.ndjson', 'stderr.txt', 'final.txt', 'summary.txt') {
        Check "evidence file $f" (Test-Path (Join-Path $run $f))
    }
    $events = @(Get-Content (Join-Path $run 'events.ndjson'))
    Check 'events.ndjson holds the three events' ($events.Count -eq 3) "lines=$($events.Count)"
    $allUtc = $true
    foreach ($line in $events) {
        try { $evt = ConvertFrom-Json -InputObject $line -ErrorAction Stop; if ([string]::IsNullOrWhiteSpace([string]$evt.utc)) { $allUtc = $false } }
        catch { $allUtc = $false }
    }
    Check 'every events.ndjson line carries utc' $allUtc ($events -join ' | ')
}

function Test-QuietLongRun {
    Write-Host 'healthy long run: quiet well past the start cap'
    $r = Invoke-Bridge 'quiet-long' 'quiet-long' @('-StartCapSec', '3', '-TimeoutSec', '60')
    Check 'exit 0, not killed' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit)"
    Check 'one launch' ((Get-Launches $r.dir) -eq 1)
    Check 'ran its full 12 s' ($r.record.elapsedSec -ge 11.5) "elapsed=$($r.record.elapsedSec)"
}

function Test-SlowStart {
    Write-Host 'slow start inside the cap'
    $r = Invoke-Bridge 'slow-start' 'slow-start' @('-StartCapSec', '20')
    Check 'exit 0 with one launch' ($r.exit -eq 0 -and (Get-Launches $r.dir) -eq 1) "exit=$($r.exit)"
}

function Test-DeadThenRetried {
    Write-Host 'dead dispatch, retry works'
    $r = Invoke-Bridge 'silent-once' 'silent-once' @('-StartCapSec', '4', '-TimeoutSec', '600')
    Check 'exit 0 on the retry' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    Check 'two launches' ((Get-Launches $r.dir) -eq 2 -and $r.record.startAttempts -eq 2)
    Check 'cost the cap, not the 600 s timeout' ($r.sec -lt 30) "sec=$($r.sec)"
    Check 'the dead attempt''s child was stopped' (Test-ChildGone (Join-Path $r.dir 'child.pid'))
}

function Test-DeadForGood {
    Write-Host 'dead dispatch, every attempt dead'
    $r = Invoke-Bridge 'silent' 'silent' @('-StartCapSec', '3', '-StartRetries', '1', '-TimeoutSec', '600')
    Check 'exit 2' ($r.exit -eq 2) "exit=$($r.exit)"
    Check 'flagged as a dead start' ($r.record.startHung -and $r.record.timedOut -and $r.record.startAttempts -eq 2)
    Check 'bounded by the caps' ($r.sec -lt 30) "sec=$($r.sec)"
    Check 'child stopped' (Test-ChildGone (Join-Path $r.dir 'child.pid'))
    Check 'run dir still holds the task' (Test-Path (Join-Path $r.record.runDir 'task.txt'))
}

function Test-ExitCodes {
    Write-Host 'exit codes keep their meanings'
    $r = Invoke-Bridge 'fail' 'fail'
    Check '1: dsh failed' ($r.exit -eq 1 -and $r.record.exitCode -eq 1) "exit=$($r.exit)"
    Check '1: its stderr is reported' ($r.stderr -match 'fake failure')

    $r = Invoke-Bridge 'crash' 'crash-before-event' @('-StartCapSec', '30')
    Check '1: a crash before any event is a failure, with no retry' ($r.exit -eq 1 -and (Get-Launches $r.dir) -eq 1) "exit=$($r.exit)"

    $r = Invoke-Bridge 'overrun' 'overrun' @('-StartCapSec', '30', '-TimeoutSec', '4')
    Check '2: timed out after a real start' ($r.exit -eq 2 -and $r.record.timedOut -and -not $r.record.startHung) "exit=$($r.exit)"
    Check '2: session id survives the timeout' ($r.record.sessionId -eq 'session-fake')
    Check '2: its tool child was stopped' (Test-ChildGone (Join-Path $r.dir 'child.pid'))

    $dir = New-Case 'config'
    $c = Invoke-Host (@($bridge, '-TaskFile', (Join-Path $dir 'no-such.md'), '-WorkDir', $dir, '-DshEntry', $fakeDsh) + $live)
    Check '3: bridge/config error' ($c.exit -eq 3) "exit=$($c.exit)"
}

function Test-PipeHolder {
    Write-Host 'dsh exits, a child keeps its pipes open'
    $r = Invoke-Bridge 'pipe-holder' 'pipe-holder'
    Check 'exit 0 with the answer' ($r.exit -eq 0 -and $r.record.final -eq 'fake answer') "exit=$($r.exit)"
    Check 'does not wait for the child' ($r.sec -lt 30) "sec=$($r.sec)"
}

function Test-LargeBriefNoRead {
    Write-Host 'dsh never reads a brief larger than the pipe buffer'
    $dir = New-Case 'no-stdin-read'
    $brief = Join-Path $dir 'big.md'
    Set-Content $brief ('x' * 2000000)
    $vars = @{ FAKE_DSH_MODE = 'no-stdin-read'; FAKE_DSH_COUNTER = (Join-Path $dir 'launches.txt') }
    $r = Invoke-Host (@($bridge, '-TaskFile', $brief, '-WorkDir', $dir, '-DshEntry', $fakeDsh, '-ResultJson') + $live) -Env $vars -LimitSec 40
    Check 'the stdin write does not stall the bridge' ($r.exited -and $r.exit -eq 0) "exit=$($r.exit)"
}

function Invoke-BatchCase([string] $Name, [string] $Mode, [string[]] $Extra, [switch] $OpenStdin) {
    $dir = New-Case $Name
    Set-Content (Join-Path $dir 'tasks.json') '[{"id":"one","brief":"fake brief"}]'
    $null = & git -C $dir init -q 2>&1
    $hostArgs = @($batch, '-TasksFile', (Join-Path $dir 'tasks.json'), '-WorkDir', $dir, '-OutDir', (Join-Path $dir 'out'),
                  '-BridgeScript', $stubBridge, '-MaxParallel', '1') + $batchLive + $Extra
    $r = Invoke-Host $hostArgs -Env @{ STUB_BRIDGE_MODE = $Mode } -OpenStdin:$OpenStdin
    $r | Add-Member -NotePropertyName dir -NotePropertyValue $dir
    return $r
}

function Test-BatchHostCheck {
    Write-Host 'batch: task host stuck before dsh, retry works'
    $r = Invoke-BatchCase 'batch-stuck-once' 'stuck-once' @('-HostCapSec', '6', '-TimeoutSec', '600')
    Check 'record ok, from the second attempt' ($r.record.ok -and (Test-Path (Join-Path $r.dir 'out\tasks\one\start-2.log'))) $r.stderr
    Check 'cost the cap, not the 600 s timeout' ($r.sec -lt 40) "sec=$($r.sec)"
    Check 'stuck host''s child was stopped' (Test-ChildGone (Join-Path $r.dir 'stub-child-1.pid'))

    Write-Host 'batch: task host stuck on every attempt'
    $r = Invoke-BatchCase 'batch-stuck' 'stuck' @('-HostCapSec', '4', '-StartRetries', '1', '-TimeoutSec', '600')
    Check 'batch itself exits 0, record says exit 2 dead start' ($r.exit -eq 0 -and $r.record.exitCode -eq 2 -and $r.record.startHung) "$($r.stdout)"
    Check 'both children stopped' ((Test-ChildGone (Join-Path $r.dir 'stub-child-1.pid')) -and (Test-ChildGone (Join-Path $r.dir 'stub-child-2.pid')))

    Write-Host 'batch: its own stdin open, as under a heredoc'
    $r = Invoke-BatchCase 'batch-open-stdin' 'open-input' @('-HostCapSec', '20') -OpenStdin
    Check 'a host that names the variable still starts, because the batch closes its stdin' ($r.record.ok -and $r.sec -lt 30) "sec=$($r.sec) $($r.stdout)"

    Write-Host 'batch: healthy host'
    $r = Invoke-BatchCase 'batch-healthy' 'healthy' @('-HostCapSec', '20')
    Check 'ok on the first attempt' ($r.record.ok -and -not (Test-Path (Join-Path $r.dir 'out\tasks\one\start-2.log')))
}

function Test-BatchRealBridge {
    Write-Host 'batch over the real bridge, real start markers'
    $dir = New-Case 'batch-real'
    Set-Content (Join-Path $dir 'tasks.json') '[{"id":"one","brief":"fake brief"}]'
    $null = & git -C $dir init -q 2>&1
    $dshDir = Join-Path $dir 'npm'
    $null = New-Item -ItemType Directory -Path (Join-Path $dshDir 'node_modules\@deepseek-ai\dsh\lib') -Force
    Copy-Item $fakeDsh (Join-Path $dshDir 'node_modules\@deepseek-ai\dsh\lib\bin.js')
    Set-Content (Join-Path $dshDir 'dsh.ps1') '# fake shim'
    $vars = @{ FAKE_DSH_MODE = 'healthy'; FAKE_DSH_COUNTER = (Join-Path $dir 'launches.txt'); PATH = "$dshDir;$env:PATH" }
    $hostArgs = @($batch, '-TasksFile', (Join-Path $dir 'tasks.json'), '-WorkDir', $dir, '-OutDir', (Join-Path $dir 'out'), '-MaxParallel', '1') + $batchLive
    $r = Invoke-Host $hostArgs -Env $vars -OpenStdin
    Check 'record ok' ($r.record.ok) "$($r.stdout) $($r.stderr)"
    $stages = Get-Content (Join-Path $dir 'out\tasks\one\start-1.log') -Raw
    Check 'marker has each stage' ($stages -match 'script-body' -and $stages -match 'dsh-launched' -and $stages -match 'first-event') $stages
}

# --- run ------------------------------------------------------------------------
$decoy = Start-Process -FilePath node -ArgumentList '-e', '"setInterval(() => {}, 1000)"' -PassThru -WindowStyle Hidden
$cases = 'Test-NoInputVariable', 'Test-OpenStdinRegression', 'Test-Healthy', 'Test-QuietLongRun', 'Test-SlowStart', 'Test-DeadThenRetried',
         'Test-DeadForGood', 'Test-ExitCodes', 'Test-PipeHolder', 'Test-LargeBriefNoRead', 'Test-BatchHostCheck', 'Test-BatchRealBridge'
try {
    foreach ($c in $cases) {
        if ($Only -and $c -notlike "*$Only*") { continue }
        & $c
    }
    Write-Host 'nothing outside the chain was stopped'
    Check 'decoy node is still alive' (Test-Alive $decoy.Id)
}
finally {
    Stop-Process -Id $decoy.Id -Force -ErrorAction SilentlyContinue
    if ($null -eq $script:previousDefaultRoot) { Remove-Item -Path Env:\ORCH_TEST_DEFAULT_ROOT -ErrorAction SilentlyContinue }
    else { $env:ORCH_TEST_DEFAULT_ROOT = $script:previousDefaultRoot }
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
exit 0
