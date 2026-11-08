<#
.SYNOPSIS
    Tests the DeepSeek bridge's prompt-size budget, with no dsh, no network and no Unity.

.DESCRIPTION
    Runs the real Invoke-DeepSeek.ps1 against a fake dsh that emits step_end usage. The first
    case is the must-detect before the fix: on 76cb8dd a run whose prompt reaches 400K runs to
    the end. After the fix it must stop at the first step at or over the budget, write
    budget-stop.md and the record must say so. Also covers -MaxPromptTokens 0, the incremental
    reader (one appended line reads only that line), an under-budget run, and the batch
    runner's per-task "maxPromptTokens".

    Exit 0 means all passed. Evidence stays under <lab>\test-state\bridge-budget-test-<pid>.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/agents/tests/Test-BridgeBudget.ps1
#>
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\..\orch\OrchProcessTree.ps1')
$agents = Split-Path $PSScriptRoot
$bridge = Join-Path $agents 'Invoke-DeepSeek.ps1'
$batch = Join-Path $agents 'Invoke-DeepSeekBatch.ps1'
$budgetModule = Join-Path $agents 'BridgeBudget.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path $labRoot ('test-state\bridge-budget-test-' + $PID)
$script:defaultRoot = Join-Path $labRoot ('test-state\bridge-budget-store-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$null = New-Item -ItemType Directory -Path $script:defaultRoot -Force
$script:failures = 0
$script:passes = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Get-Record([string] $Text) {
    $line = $Text -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1
    if (-not $line) { return $null }
    try { return $line | ConvertFrom-Json } catch { return $null }
}

function Invoke-Host([string[]] $HostArgs, [hashtable] $Env = @{}, [int] $LimitSec = 120) {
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
    $psi.EnvironmentVariables['ORCH_TEST_DEFAULT_ROOT'] = $script:defaultRoot
    if ($Env.ContainsKey('ORCH_BRIDGE_MAX_PROMPT')) { $psi.EnvironmentVariables['ORCH_BRIDGE_MAX_PROMPT'] = $Env['ORCH_BRIDGE_MAX_PROMPT'] }
    else { $psi.EnvironmentVariables['ORCH_BRIDGE_MAX_PROMPT'] = '' }
    foreach ($k in $Env.Keys) { $psi.EnvironmentVariables[$k] = $Env[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { $null = Stop-OrchProcessTree -RootId $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($outTask.Wait(5000)) { $stdout = $outTask.Result } } catch { }
    try { if ($errTask.Wait(5000)) { $stderr = $errTask.Result } } catch { }
    $exit = if ($p.HasExited) { $p.ExitCode } else { -999 }
    return [pscustomobject]@{ exited = $exited; exit = $exit; stdout = $stdout; stderr = $stderr; record = (Get-Record $stdout) }
}

function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    Set-Content (Join-Path $dir 'brief.md') 'fake brief'
    return $dir
}

# A fake dsh that grows its prompt size. FAKE_BUDGET_MODE: grow400, grow-small or healthy.
$fakeDir = Join-Path $root 'fake'
$null = New-Item -ItemType Directory -Path $fakeDir -Force
$fake = Join-Path $fakeDir 'fake-dsh-budget.js'
@'
const mode = process.env.FAKE_BUDGET_MODE || "healthy";
const emit = (event) => process.stdout.write(JSON.stringify(event) + "\n");
const pause = (ms) => new Promise((done) => setTimeout(done, ms));
const session = () => emit({ type: "session", sessionId: "session-fake" });
const answer = () => { emit({ type: "final", text: "fake answer" }); };
async function grow(values) {
  session();
  for (let i = 0; i < values.length; i++) {
    emit({ type: "status", phase: "step_start", turn: 1, step: i + 1 });
    emit({ type: "text", text: "working step " + (i + 1) });
    emit({ type: "tool_call", callId: "c" + i, tool: "write", input: { file_path: "f" + i } });
    emit({ type: "tool_result", callId: "c" + i, status: "completed", result: "" });
    emit({ type: "status", phase: "step_end", turn: 1, step: i + 1,
           usage: { inputTokens: values[i], outputTokens: 10, cacheReadTokens: 0, cacheWriteTokens: 0, totalTokens: values[i] + 10 } });
    await pause(800);
  }
  emit({ type: "final", text: "grew to " + values[values.length - 1] });
}
if (mode === "grow400") grow([20000, 40000, 80000, 120000, 160000, 200000, 240000, 280000, 320000, 360000, 400000]);
else if (mode === "grow-small") grow([30000, 60000, 90000]);
else { session(); answer(); }
'@ | Set-Content -Path $fake -Encoding ASCII

function Invoke-Bridge([string] $Name, [string] $Mode, [string[]] $Extra = @()) {
    $dir = New-Case $Name
    $hostArgs = @($bridge, '-TaskFile', (Join-Path $dir 'brief.md'), '-WorkDir', $dir, '-DshEntry', $fake,
                  '-ResultJson', '-StartCapSec', '20', '-TimeoutSec', '120', '-Live') + $Extra
    $r = Invoke-Host $hostArgs -Env @{ FAKE_BUDGET_MODE = $Mode }
    $r | Add-Member -NotePropertyName dir -NotePropertyValue $dir
    return $r
}

$hasBudget = (Get-Command $bridge).Parameters.ContainsKey('MaxPromptTokens')

function Test-NoBudgetStopFile($Record) {
    if (-not $Record -or -not $Record.runDir) { return $false }
    return -not (Test-Path (Join-Path $Record.runDir 'budget-stop.md'))
}

function Test-GrowingRunToEnd {
    Write-Host 'a 400K run with the budget off runs to the end (before the fix: no budget at all)'
    $extra = @(if ($hasBudget) { '-MaxPromptTokens', '0' })
    $r = Invoke-Bridge 'grow-off' 'grow400' $extra
    Check 'exit 0, not stopped' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    Check 'the answer is the one after 400K' ($r.record.final -eq 'grew to 400000') "final=$($r.record.final)"
    Check 'no budget-stop.md' (Test-NoBudgetStopFile $r.record)
    Check 'peakPromptTokens is 400000' ($r.record.peakPromptTokens -eq 400000) "peak=$($r.record.peakPromptTokens)"
}

function Test-DefaultStopsAt150K {
    Write-Host 'the default budget stops a growing run at the first step at or over 150K'
    $r = Invoke-Bridge 'grow-default' 'grow400'
    Check 'new exit code 7' ($r.exit -eq 7 -and $r.record.exitCode -eq 7) "exit=$($r.exit) $($r.stderr)"
    Check 'budgetStopped=true' ($r.record.budgetStopped -eq $true)
    Check 'promptTokensAtStop is the tripping call (160000)' ($r.record.promptTokensAtStop -eq 160000) "at=$($r.record.promptTokensAtStop)"
    Check 'stepAtStop is 5' ($r.record.stepAtStop -eq 5) "step=$($r.record.stepAtStop)"
    Check 'peakPromptTokens recorded' ($r.record.peakPromptTokens -eq 160000) "peak=$($r.record.peakPromptTokens)"
    if (-not $r.record -or -not $r.record.runDir) { Check 'budget-stop.md written' $false 'no run dir'; return }
    $md = Join-Path $r.record.runDir 'budget-stop.md'
    Check 'budget-stop.md written' (Test-Path $md)
    if (Test-Path $md) {
        $text = Get-Content $md -Raw
        Check 'it names the session' ($text -match 'session-fake')
        Check 'it holds the last assistant text at the stop' ($text -match 'working step 5') "text=$text"
        Check 'it holds the split line' ($text -match 'split the rest into a new run; resuming this session keeps the large context')
        Check 'it holds the files a write tool named' (@($text -split "`r?`n") -contains '- f0')
        Check 'it holds the token count and step' ($text -match '160000' -and $text -match '(?m)^- step: 5')
    }
    Check 'the run tree is stopped, no final answer' ($r.record.final -ne 'grew to 400000')
}

function Test-ExplicitBudget {
    Write-Host 'an explicit -MaxPromptTokens 150000 stops the same run; 200000 lets it go past'
    $r = Invoke-Bridge 'grow-explicit' 'grow400' @('-MaxPromptTokens', '150000')
    Check 'exit 7 at 150000' ($r.exit -eq 7 -and $r.record.budgetStopped) "exit=$($r.exit)"
    $r2 = Invoke-Bridge 'grow-200k' 'grow400' @('-MaxPromptTokens', '200000')
    Check 'at 200000 it stops on the 200000 call (step 6)' ($r2.exit -eq 7 -and $r2.record.promptTokensAtStop -eq 200000 -and $r2.record.stepAtStop -eq 6) "exit=$($r2.exit) at=$($r2.record.promptTokensAtStop)"
}

function Test-ResumeBudgetOffByDefault {
    Write-Host 'a resumed session is unbudgeted unless -MaxPromptTokens is given'
    $r = Invoke-Bridge 'resume-off' 'grow400' @('-SessionId', 'session-resume')
    Check 'exit 0, a resume with no explicit budget runs to the end' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    Check 'the final answer after 400K is present' ($r.record.final -eq 'grew to 400000') "final=$($r.record.final)"
    Check 'no budget-stop.md on a resumed run' (Test-NoBudgetStopFile $r.record)
    Check 'peakPromptTokens is 400000 on a resume' ($r.record.peakPromptTokens -eq 400000) "peak=$($r.record.peakPromptTokens)"
    $r2 = Invoke-Bridge 'resume-explicit' 'grow400' @('-SessionId', 'session-resume', '-MaxPromptTokens', '150000')
    Check 'an explicit -MaxPromptTokens 150000 still stops a resume with exit 7' ($r2.exit -eq 7 -and $r2.record.budgetStopped) "exit=$($r2.exit) stopped=$($r2.record.budgetStopped)"
}

function Test-IncrementalReader {
    Write-Host 'the reader keeps an offset and parses only appended bytes'
    if (-not (Test-Path $budgetModule)) {
        Check 'BridgeBudget.ps1 exists' $false $budgetModule
        return
    }
    . $budgetModule
    $file = Join-Path $root 'events-incremental.ndjson'
    $line1 = '{"type":"status","phase":"step_end","step":1,"usage":{"inputTokens":40000,"cacheReadTokens":0,"cacheWriteTokens":0}}'
    $line2 = '{"type":"status","phase":"step_end","step":2,"usage":{"inputTokens":90000,"cacheReadTokens":0,"cacheWriteTokens":0}}'
    [IO.File]::WriteAllText($file, $line1 + "`n")
    $b = New-PromptBudget 150000
    Read-PromptBudgetEvents $b $file
    Check 'first read parses the only line' ($b.calls -eq 1 -and $b.peak -eq 40000) "calls=$($b.calls) peak=$($b.peak)"
    Check 'offset is the file length' ($b.offset -eq (Get-Item $file).Length) "offset=$($b.offset) len=$((Get-Item $file).Length)"
    $fs = [IO.File]::Open($file, 'Append', 'Write', 'Read')
    try { $bytes = [Text.Encoding]::UTF8.GetBytes($line2 + "`n"); $fs.Write($bytes, 0, $bytes.Length) } finally { $fs.Dispose() }
    Read-PromptBudgetEvents $b $file
    Check 'one appended line reads only that line' ($b.calls -eq 2 -and $b.lastReadBytes -eq ([Text.Encoding]::UTF8.GetByteCount($line2) + 1)) "read=$($b.lastReadBytes)"
    Read-PromptBudgetEvents $b $file
    Check 'no new bytes means no read' ($b.lastReadBytes -eq 0 -and $b.calls -eq 2)
    # A partial line is not consumed: the offset stays before it until its newline arrives.
    $fs = [IO.File]::Open($file, 'Append', 'Write', 'Read')
    try { $part = [Text.Encoding]::UTF8.GetBytes('{"type":"status","phase":"step_end","step":3'); $fs.Write($part, 0, $part.Length) } finally { $fs.Dispose() }
    Read-PromptBudgetEvents $b $file
    Check 'a partial line is left for the next poll' ($b.calls -eq 2 -and $b.lastReadBytes -eq 0) "calls=$($b.calls) read=$($b.lastReadBytes)"
    $fs = [IO.File]::Open($file, 'Append', 'Write', 'Read')
    try { $rest = [Text.Encoding]::UTF8.GetBytes(',"usage":{"inputTokens":170000,"cacheReadTokens":0,"cacheWriteTokens":0}}' + "`n"); $fs.Write($rest, 0, $rest.Length) } finally { $fs.Dispose() }
    Read-PromptBudgetEvents $b $file
    Check 'the completed line parses and trips the budget' ($b.calls -eq 3 -and $b.stopped -and $b.promptTokensAtStop -eq 170000) "calls=$($b.calls) stop=$($b.stopped)"
}

function Test-UnderBudgetUnchanged {
    Write-Host 'a run under budget behaves as before, apart from peakPromptTokens'
    $extra = @(if ($hasBudget) { '-MaxPromptTokens', '0' })
    $a = Invoke-Bridge 'under-off' 'grow-small' $extra
    $b = Invoke-Bridge 'under-budget' 'grow-small' @('-MaxPromptTokens', '150000')
    Check 'both exit 0 and answer' ($a.exit -eq 0 -and $b.exit -eq 0 -and $a.record.final -eq $b.record.final) "a=$($a.exit) b=$($b.exit)"
    Check 'peakPromptTokens 90000 on both' ($a.record.peakPromptTokens -eq 90000 -and $b.record.peakPromptTokens -eq 90000) "a=$($a.record.peakPromptTokens) b=$($b.record.peakPromptTokens)"
    Check 'no budget-stop.md' (Test-NoBudgetStopFile $b.record)
    $ka = @($a.record.PSObject.Properties.Name | Sort-Object) -join ','
    $kb = @($b.record.PSObject.Properties.Name | Sort-Object) -join ','
    $extraKey = $kb -eq (($ka + ',peakPromptTokens' -split ',') | Sort-Object) -join ','
    Check 'the record differs only by peakPromptTokens' ($extraKey -or ($ka -eq $kb -and $kb -match 'peakPromptTokens')) "a=$ka b=$kb"
    foreach ($field in 'ok', 'exitCode', 'toolCalls', 'final', 'errors', 'emptyRun', 'sessionId') {
        Check "same $field" (($a.record.$field | ConvertTo-Json -Compress) -eq ($b.record.$field | ConvertTo-Json -Compress))
    }
}

function Test-IncrementalInRealRun {
    Write-Host 'a real run reads its events incrementally, not from the top each poll'
    $r = Invoke-Bridge 'grow-incremental' 'grow400' @('-MaxPromptTokens', '0')
    $source = Get-Content (Join-Path $agents 'Invoke-DeepSeek.ps1') -Raw
    Check 'the wait loop calls the offset reader' ($source -match 'Read-PromptBudgetEvents') 
    Check 'the reader is not a whole-file re-read each poll' (-not ($source -match 'Get-Content[\s\S]{0,80}events\.ndjson'))
}

function Test-BatchTaskBudget {
    Write-Host 'batch passes a per-task maxPromptTokens to its bridge child'
    if (-not (Get-Command $batch).Parameters.ContainsKey('MaxPromptTokens')) {
        Check 'batch has -MaxPromptTokens' $false
        return
    }
    $dir = New-Case 'batch-budget'
    $stub = Join-Path $dir 'stub-args.ps1'
    @'
param([string]$TaskFile, [string]$WorkDir, [switch]$ResultJson, [int]$TimeoutSec)
$caseDir = Split-Path $TaskFile -Parent
[IO.File]::WriteAllText((Join-Path $caseDir 'args.txt'), ($args -join ' '))
[Console]::Out.WriteLine('{"ok":true,"exitCode":0,"elapsedSec":0,"sessionId":"stub","toolCalls":0,"filesWritten":[],"final":"stub","errors":[],"runDir":null}')
exit 0
'@ | Set-Content -Path $stub -Encoding ASCII
    $tasks = Join-Path $dir 'tasks.json'
    @'
[{"id":"a","brief":"a","maxPromptTokens":100000},
 {"id":"b","brief":"b","maxPromptTokens":0},
 {"id":"c","brief":"c"}]
'@ | Set-Content -Path $tasks -Encoding ASCII
    $hostArgs = @($batch, '-TasksFile', $tasks, '-WorkDir', $dir, '-OutDir', (Join-Path $dir 'out'),
                  '-BridgeScript', $stub, '-MaxParallel', '2', '-MaxPromptTokens', '120000', '-Live')
    $r = Invoke-Host $hostArgs -LimitSec 60
    foreach ($id in 'a', 'b', 'c') {
        $argsFile = Join-Path $dir ("out\tasks\$id\args.txt")
        Check "task $id launched" (Test-Path $argsFile)
    }
    $ta = if (Test-Path (Join-Path $dir 'out\tasks\a\args.txt')) { Get-Content (Join-Path $dir 'out\tasks\a\args.txt') -Raw } else { '' }
    $tb = if (Test-Path (Join-Path $dir 'out\tasks\b\args.txt')) { Get-Content (Join-Path $dir 'out\tasks\b\args.txt') -Raw } else { '' }
    $tc = if (Test-Path (Join-Path $dir 'out\tasks\c\args.txt')) { Get-Content (Join-Path $dir 'out\tasks\c\args.txt') -Raw } else { '' }
    Check 'task a got its own 100000' ($ta -match '-MaxPromptTokens 100000') $ta
    Check 'task b got 0 (off)' ($tb -match '-MaxPromptTokens 0') $tb
    Check 'task c inherited the batch 120000' ($tc -match '-MaxPromptTokens 120000') $tc
}

function Test-SoftStepSkipped {
    Write-Host 'the 80% soft step is skipped because there is no live channel; that is documented'
    $source = if (Test-Path $budgetModule) { Get-Content $budgetModule -Raw } else { '' }
    $mailbox = Get-Content (Join-Path $agents 'BridgeMailbox.ps1') -Raw
    Check 'the mailbox delivers only at run end (a new dsh), not into a live session' ($mailbox -match 'Invoke-OrchMailDeliver' -and $mailbox -notmatch 'Send-.*Live')
    Check 'BridgeBudget.ps1 says why the soft step is skipped' ($source -match '(?i)soft step at 80%: skipped')
    $r = Invoke-Bridge 'soft-80' 'grow400' @('-MaxPromptTokens', '500000')
    Check 'a run over 80% but under budget is not stopped by a soft send' ($r.exit -eq 0 -and $r.record.final -eq 'grew to 400000') "exit=$($r.exit)"
}

# --- run ------------------------------------------------------------------------
$cases = 'Test-GrowingRunToEnd', 'Test-DefaultStopsAt150K', 'Test-ExplicitBudget', 'Test-ResumeBudgetOffByDefault',
         'Test-IncrementalReader', 'Test-UnderBudgetUnchanged', 'Test-IncrementalInRealRun', 'Test-BatchTaskBudget',
         'Test-SoftStepSkipped'
foreach ($c in $cases) {
    if ($Only -and $c -notlike "*$Only*") { continue }
    & $c
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $script:defaultRoot -Recurse -Force -ErrorAction SilentlyContinue
exit 0
