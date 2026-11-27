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

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\..\orch\OrchProcessTree.ps1')
$agents = Split-Path $PSScriptRoot
$bridge = Join-Path $agents 'Invoke-DeepSeek.ps1'
$batch = Join-Path $agents 'Invoke-DeepSeekBatch.ps1'
$fakeDsh = Join-Path $PSScriptRoot 'fake-dsh.js'
$stubBridge = Join-Path $PSScriptRoot 'stub-bridge.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$labTestState = Join-Path $labRoot 'test-state'
$ledgerPath = Join-Path $labRoot 'artifacts\agent-bridge\prompt-budget.ndjson'
$ledgerLinesBefore = if (Test-Path -LiteralPath $ledgerPath) { @(Get-Content -LiteralPath $ledgerPath).Count } else { 0 }
$root = Join-Path $labTestState ('deepseek-bridge-test-' + $PID)
# Child bridges must resolve the default orch root to a fresh, empty folder under the lab's
# test-state, never the live store.
$script:testDefaultRoot = Join-Path $labTestState ('deepseek-bridge-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $script:testDefaultRoot -Force
$script:previousDefaultRoot = $env:ORCH_TEST_DEFAULT_ROOT
$env:ORCH_TEST_DEFAULT_ROOT = $script:testDefaultRoot
# A default SigMap now runs per brief; point the hook at a missing fixture so no test reaches the real one.
$script:previousTestSigmap = $env:ORCH_TEST_SIGMAP
$env:ORCH_TEST_SIGMAP = Join-Path $labTestState ('deepseek-bridge-no-sigmap-' + $PID + '.ps1')
# Fake runs must not append to the lab's shared prompt-budget ledger.
$script:previousPromptLedger = $env:ORCH_BRIDGE_PROMPT_LEDGER
$env:ORCH_BRIDGE_PROMPT_LEDGER = Join-Path $labTestState ('deepseek-bridge-prompt-budget-' + $PID + '.ndjson')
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
    $startedAfter = Get-Date
    $null = $p.Start()
    if (-not $OpenStdin) { $p.StandardInput.Close() }
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $t = Get-Date
    $exited = $p.WaitForExit($LimitSec * 1000)
    $sec = ((Get-Date) - $t).TotalSeconds
    if (-not $exited) { Stop-TestChain $p.Id -StartedAfter $startedAfter }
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

function Stop-TestChain([int] $Id, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $Id -StartedAfter $StartedAfter)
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

# A lab run: evidence lands in the lab, the protected root is scratch, and the fake dsh writes there.
function Invoke-LabBridge([string] $Name, [string] $Mode, [string[]] $Extra = @(), [hashtable] $Env = @{}, [switch] $ResultJson) {
    $dir = New-Case $Name
    $lab = Join-Path $dir 'lab'
    $protected = Join-Path $dir 'protected'
    foreach ($d in $lab, $protected) { $null = New-Item -ItemType Directory -Path $d -Force }
    # Two files already in the lab, so -LabDigestMaxFiles 1 is over the limit before the run.
    Set-Content (Join-Path $lab 'keep.txt') 'same'
    Set-Content (Join-Path $lab 'keep2.txt') 'same'
    $vars = @{ FAKE_DSH_MODE = $Mode; FAKE_DSH_COUNTER = (Join-Path $dir 'launches.txt')
               FAKE_PLANT = (Join-Path $lab 'changed.txt'); FAKE_DSH_QUIET_MS = '300' }
    foreach ($k in $Env.Keys) { $vars[$k] = $Env[$k] }
    $hostArgs = @($bridge, '-TaskFile', (Join-Path $dir 'brief.md'), '-LabRoot', $lab, '-ProtectedRoot', $protected,
                  '-DshEntry', $fakeDsh) + $Extra
    if ($ResultJson) { $hostArgs += '-ResultJson' }
    $r = Invoke-Host $hostArgs -Env $vars
    $r | Add-Member -NotePropertyName dir -NotePropertyValue $dir
    $r | Add-Member -NotePropertyName lab -NotePropertyValue $lab
    return $r
}

# Every run writes its summary, and so the run dir, to stderr.
function Get-RunDirFromStderr([string] $Stderr) {
    $m = [regex]::Match($Stderr, '(?m)^run: (.+)$')
    if ($m.Success) { return $m.Groups[1].Value.Trim() }
    return ''
}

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

function Test-DshPatchSwitch {
    Write-Host 'dsh overlay switch'
    $dir = New-Case 'no-dsh-patch'
    $record = Join-Path $dir 'args.json'
    $r = Invoke-Bridge 'no-dsh-patch' 'record' -Env @{ FAKE_DSH_RECORD = $record }
    $recordedArgs = @((Get-Content $record -Raw | ConvertFrom-Json).args)
    Check 'no -DshPatch keeps the old argument list' ($r.exit -eq 0 -and (($recordedArgs -join '|') -eq '--profile|headless|--json')) ($recordedArgs -join ' ')

    $dir = New-Case 'dsh-patch'
    $patch = Join-Path $dir 'compact-early.yml'
    Set-Content $patch "- id: compaction-basic`n  config:`n    thresholdRatio: 0.11`n    retainTokens: 24000"
    $record = Join-Path $dir 'args.json'
    $r = Invoke-Bridge 'dsh-patch' 'record' @('-DshPatch', $patch) -Env @{ FAKE_DSH_RECORD = $record }
    $recordedArgs = @((Get-Content $record -Raw | ConvertFrom-Json).args)
    $absPatch = (Resolve-Path $patch).Path
    Check 'one -DshPatch gives --patch with an absolute path' ($r.exit -eq 0 -and (($recordedArgs -join '|') -eq ("--profile|headless|--patch|" + $absPatch + "|--json"))) ($recordedArgs -join ' ')
    Check 'summary records the overlay path' ((Get-Content (Join-Path $r.record.runDir 'summary.txt') -Raw) -match [regex]::Escape($absPatch))

    $dir = New-Case 'missing-dsh-patch'
    $missing = Join-Path $dir 'missing.yml'
    $record = Join-Path $dir 'args.json'
    $r = Invoke-Bridge 'missing-dsh-patch' 'record' @('-DshPatch', $missing) -Env @{ FAKE_DSH_RECORD = $record }
    Check '3: a missing -DshPatch is refused' ($r.exit -eq 3) "exit=$($r.exit)"
    Check 'the message names the path' ($r.stderr -match [regex]::Escape($missing)) $r.stderr
    Check 'refused before any launch' (-not (Test-Path (Join-Path $r.dir 'launches.txt')))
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

function Test-LabDigest {
    Write-Host 'lab run: digest after the answer, by default'
    $r = Invoke-LabBridge 'lab-digest' 'write-file'
    $run = Get-RunDirFromStderr $r.stderr
    $answerAt = $r.stdout.IndexOf('fake answer')
    $digestAt = $r.stdout.IndexOf('--- bridge digest')
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'the answer comes first, then the digest' ($answerAt -ge 0 -and $digestAt -gt $answerAt) $r.stdout
    Check 'the digest counts the changed file' ($r.stdout -match '(?m)^lab changes: 1, diff .+\\lab\.diff \(\d+ bytes\)\r?$') $r.stdout
    Check 'the digest lists the change, two-space indent' ($r.stdout -match '(?m)^  added changed\.txt\r?$') $r.stdout
    Check 'lab.diff exists in the run dir and names the file' ($run -and (Test-Path (Join-Path $run 'lab.diff')) -and ((Get-Content (Join-Path $run 'lab.diff') -Raw) -match 'changed\.txt')) "run=$run"

    Write-Host 'lab run -NoLabDigest: no digest block, no baseline'
    $r = Invoke-LabBridge 'lab-no-digest' 'write-file' @('-NoLabDigest')
    $run = Get-RunDirFromStderr $r.stderr
    Check 'exit 0, answer only' ($r.exit -eq 0 -and $r.stdout -notmatch '--- bridge digest') "exit=$($r.exit)"
    Check 'the run dir has no lab-baseline.git' ($run -and -not (Test-Path (Join-Path $run 'lab-baseline.git'))) "run=$run"

    Write-Host 'lab run over the size limit: the baseline is skipped, and said so'
    $r = Invoke-LabBridge 'lab-digest-max' 'write-file' @('-LabDigestMaxFiles', '1')
    $run = Get-RunDirFromStderr $r.stderr
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'the skip is traced' ($r.stderr -match [regex]::Escape('[lab-baseline] skipped: lab has more than 1 files; pass -LabBaseline to force')) $r.stderr
    Check 'the digest says not recorded' ($r.stdout -match '(?m)^lab changes: not recorded \(skipped: lab over 1 files\)\r?$') $r.stdout
    Check 'the run dir has no lab-baseline.git' ($run -and -not (Test-Path (Join-Path $run 'lab-baseline.git'))) "run=$run"

    Write-Host '-LabDigestMaxFiles 1 with -LabBaseline: the baseline is taken anyway'
    $r = Invoke-LabBridge 'lab-digest-force' 'write-file' @('-LabDigestMaxFiles', '1', '-LabBaseline')
    $run = Get-RunDirFromStderr $r.stderr
    Check 'baseline taken, the changed file counted' ($r.exit -eq 0 -and (Test-Path (Join-Path $run 'lab-baseline.git')) -and ($r.stdout -match '(?m)^lab changes: 1,')) "exit=$($r.exit) run=$run $($r.stdout)"
}

function Test-LabDigestRecord {
    Write-Host 'lab run -ResultJson: labChanges in the record, stdout one JSON line'
    $r = Invoke-LabBridge 'lab-digest-json' 'write-file' -ResultJson
    $lc = $r.record.labChanges
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'record has labChanges with the changed file' ($r.record.ok -and $lc.count -ge 1 -and @($lc.changes)[0] -eq 'added changed.txt') "labChanges=$($lc | ConvertTo-Json -Depth 3)"
    Check 'stdout is exactly one JSON line' (@($r.stdout -split "`r?`n" | Where-Object { $_.Trim() }).Count -eq 1) $r.stdout
    Check 'no digest block' ($r.stdout -notmatch '--- bridge digest')
}

function Test-LabBaselineGitignore {
    Write-Host 'lab .gitignore ignores artifacts/: the baseline commits anyway, evidence stays out'
    . (Join-Path $agents 'TreeDelta.ps1')
    $dir = New-Case 'lab-baseline-gitignore'
    $lab = Join-Path $dir 'lab'
    $evidence = Join-Path $lab 'artifacts\agent-bridge'
    $run = Join-Path $evidence '20260101-000000-1'
    $null = New-Item -ItemType Directory -Path $run -Force
    Set-Content (Join-Path $lab '.gitignore') 'artifacts/'
    Set-Content (Join-Path $lab 'keep.txt') 'same'
    Set-Content (Join-Path $run 'evidence.txt') 'before'
    $b = New-LabBaseline $lab $run $evidence
    Check 'the baseline is ok' ($b.ok) "$($b.error)"
    Set-Content (Join-Path $lab 'changed.txt') 'by dsh'
    Set-Content (Join-Path $run 'evidence.txt') 'after'
    $lc = Get-LabChanges $b $run
    $diff = if ($lc.diff -and (Test-Path $lc.diff)) { Get-Content $lc.diff -Raw } else { '' }
    Check 'the changed lab file is listed' ($lc.ok -and @($lc.changes) -contains 'added changed.txt') "$($lc | ConvertTo-Json -Depth 3)"
    Check 'lab.diff names it' ($diff -match 'changed\.txt')
    Check 'nothing under artifacts is in the diff' ($diff -notmatch 'artifacts')
}

function Test-LabBaselineWithoutGitignore {
    Write-Host 'lab with no .gitignore: a file written into the evidence folder is not a change'
    . (Join-Path $agents 'TreeDelta.ps1')
    $dir = New-Case 'lab-baseline-no-gitignore'
    $lab = Join-Path $dir 'lab'
    $evidence = Join-Path $lab 'artifacts\agent-bridge'
    $run = Join-Path $evidence '20260101-000000-1'
    $null = New-Item -ItemType Directory -Path $run -Force
    Set-Content (Join-Path $lab 'keep.txt') 'same'
    Set-Content (Join-Path $run 'evidence.txt') 'before'
    $b = New-LabBaseline $lab $run $evidence
    Check 'the baseline is ok' ($b.ok) "$($b.error)"
    Set-Content (Join-Path $lab 'changed.txt') 'by dsh'
    Set-Content (Join-Path $run 'written-during-run.txt') 'by dsh'
    $lc = Get-LabChanges $b $run
    $diff = if ($lc.diff -and (Test-Path $lc.diff)) { Get-Content $lc.diff -Raw } else { '' }
    Check 'the changed lab file is listed' ($lc.ok -and @($lc.changes) -contains 'added changed.txt') "$($lc | ConvertTo-Json -Depth 3)"
    Check 'the evidence file is not listed' (@($lc.changes | Where-Object { $_ -match 'artifacts' }).Count -eq 0) "$($lc.changes -join ', ')"
    Check 'lab.diff holds no evidence path' ($diff -notmatch 'artifacts' -and $diff -notmatch 'written-during-run')
}

function Test-LabDigestReason {
    Write-Host 'digest not recorded: a three-line error is one bounded reason line'
    # Parse the bridge, never dot-source it: load only the two functions the digest needs.
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($bridge, [ref]$null, [ref]$null)
    foreach ($n in $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true)) {
        if ($n.Name -in @('Get-LabNotRecordedReason', 'Get-LabDigestLines')) { . ([scriptblock]::Create([string]$n.Extent.Text)) }
    }
    $lc = [ordered]@{ ok = $false; error = "git add failed: fatal: one`n`npaths ignored: artifacts`nhint: use -f" }
    $lines = @(Get-LabDigestLines $lc 0 0 1 0 0 0 'C:\run')
    $notRecorded = @($lines | Where-Object { $_ -like 'lab changes: not recorded*' })
    Check 'exactly one not recorded line' ($notRecorded.Count -eq 1) ($lines -join ' | ')
    Check 'the reason is the first non-empty line, trimmed' ($notRecorded[0] -eq 'lab changes: not recorded (git add failed: fatal: one)') $notRecorded[0]
    $long = [ordered]@{ ok = $false; error = (('x' * 200) + "`nsecond") }
    $line = @(Get-LabDigestLines $long 0 0 1 0 0 0 'C:\run' | Where-Object { $_ -like 'lab changes: not recorded*' })[0]
    Check 'a long reason is cut at 160 characters' ($line -eq ('lab changes: not recorded (' + ('x' * 160) + ')')) $line
}

function Test-BatchLabDigest {
    Write-Host 'batch lab task without -LabBaseline: the child gets -NoLabDigest'
    $dir = New-Case 'batch-lab-digest'
    $lab = Join-Path $dir 'lab'
    $null = New-Item -ItemType Directory -Path $lab -Force
    Set-Content (Join-Path $dir 'tasks.json') '[{"id":"one","brief":"fake brief"}]'
    $argsFile = Join-Path $dir 'child-args.txt'
    $hostArgs = @($batch, '-TasksFile', (Join-Path $dir 'tasks.json'), '-LabRoot', $lab, '-OutDir', (Join-Path $dir 'out'),
                  '-BridgeScript', $stubBridge, '-MaxParallel', '1') + $batchLive
    $r = Invoke-Host $hostArgs -Env @{ STUB_BRIDGE_MODE = 'healthy'; STUB_BRIDGE_ARGS = $argsFile }
    $childArgs = if (Test-Path $argsFile) { Get-Content $argsFile -Raw } else { '' }
    Check 'the batch record is ok' ($r.record.ok) "$($r.stdout) $($r.stderr)"
    Check 'the child was told -NoLabDigest' ($childArgs -match '-NoLabDigest') $childArgs
    Check 'the child was not told -LabBaseline' ($childArgs -notmatch '-LabBaseline') $childArgs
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
$decoyCreated = Get-Date
$decoy = Start-Process -FilePath node -ArgumentList '-e', '"setInterval(() => {}, 1000)"' -PassThru -WindowStyle Hidden
$cases = 'Test-NoInputVariable', 'Test-OpenStdinRegression', 'Test-Healthy', 'Test-QuietLongRun', 'Test-SlowStart', 'Test-DeadThenRetried',
         'Test-DeadForGood', 'Test-ExitCodes', 'Test-DshPatchSwitch', 'Test-PipeHolder', 'Test-LargeBriefNoRead',
         'Test-LabDigest', 'Test-LabDigestRecord', 'Test-LabBaselineGitignore', 'Test-LabBaselineWithoutGitignore',
         'Test-LabDigestReason', 'Test-BatchLabDigest', 'Test-BatchHostCheck', 'Test-BatchRealBridge'
try {
    foreach ($c in $cases) {
        if ($Only -and $c -notlike "*$Only*") { continue }
        & $c
    }
    Write-Host 'nothing outside the chain was stopped'
    Check 'decoy node is still alive' (Test-Alive $decoy.Id)
}
finally {
    $null = Stop-OrchProcessTree -RootId $decoy.Id -StartedAfter $decoyCreated
    if ($null -eq $script:previousDefaultRoot) { Remove-Item -Path Env:\ORCH_TEST_DEFAULT_ROOT -ErrorAction SilentlyContinue }
    else { $env:ORCH_TEST_DEFAULT_ROOT = $script:previousDefaultRoot }
    if ($null -eq $script:previousTestSigmap) { Remove-Item -Path Env:\ORCH_TEST_SIGMAP -ErrorAction SilentlyContinue }
    else { $env:ORCH_TEST_SIGMAP = $script:previousTestSigmap }
    if ($null -eq $script:previousPromptLedger) { Remove-Item -Path Env:\ORCH_BRIDGE_PROMPT_LEDGER -ErrorAction SilentlyContinue }
    else { $env:ORCH_BRIDGE_PROMPT_LEDGER = $script:previousPromptLedger }
}

for ($i = 0; $i -lt 20 -and (Test-Alive $decoy.Id); $i++) { Start-Sleep -Milliseconds 100 }
Check 'the decoy is stopped when the suite ends' (-not (Test-Alive $decoy.Id))
$ledgerLinesAfter = if (Test-Path -LiteralPath $ledgerPath) { @(Get-Content -LiteralPath $ledgerPath).Count } else { 0 }
Check 'the lab prompt-budget ledger gained no line' ($ledgerLinesAfter -eq $ledgerLinesBefore) "before=$ledgerLinesBefore after=$ledgerLinesAfter"

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
exit 0
