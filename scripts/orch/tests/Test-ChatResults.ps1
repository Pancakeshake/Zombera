# Test-ChatResults.ps1 - focused backend tests for result cards and bounded chat search.
# Read-only fixtures only: every path is under this lab's test-state. No model call.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$case = Join-Path $testBase ('chat-results-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$state = Join-Path $case 'state'
$lab = Join-Path $case 'lab'
$script:passes = 0; $script:failures = 0; $script:skips = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Skip([string] $What, [string] $Why) {
    $script:skips++; Write-Host "  skip  $What  $Why"
}
function W([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function WJ([string] $Path, $Object) { W $Path ((ConvertTo-Json -InputObject $Object -Depth 16 -Compress) + "`n") }
function Add-Msg([string] $Name, $Object) {
    $path = Join-Path $state ('threads\' + $Name + '\thread.jsonl')
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
    Add-Content -LiteralPath $path -Value (ConvertTo-Json -InputObject $Object -Compress -Depth 12) -Encoding UTF8
}
function New-Run([string] $Name) {
    $dir = Join-Path $lab ('artifacts\agent-bridge\' + $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
function Set-Out([string] $Thread, [string] $MessageId, $Record) {
    WJ (Join-Path $state ('threads\' + $Thread + '\.run-' + $MessageId + '.out.txt')) $Record
}
function Add-User([string] $Thread, [string] $Id, [string] $Text, [string] $Utc) {
    Add-Msg $Thread ([ordered]@{ id = $Id; utc = $Utc; from = 'user'; route = 'deepseek'; text = $Text; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' })
}
function Add-Reply([string] $Thread, [string] $Id, [string] $Provider, [string] $RunDir, [string] $Text, [string] $Utc, $Extra = $null) {
    $line = [ordered]@{ id = $Id; utc = $Utc; from = $Provider; route = $Provider; text = $Text; runDir = $RunDir; sessionId = ''; status = 'done'; ref = ''; sourceId = ('run:' + $RunDir); provider = $Provider }
    if ($null -ne $Extra) { foreach ($k in $Extra.Keys) { $line[$k] = $Extra[$k] } }
    Add-Msg $Thread $line
}
function Add-Failure([string] $Thread, [string] $Id, [string] $OriginalId, [string] $Text, [string] $Utc) {
    Add-Msg $Thread ([ordered]@{ id = $Id; utc = $Utc; from = 'system'; route = 'none'; text = $Text; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = ('run-failed:' + $OriginalId) })
}
function Get-TreeSnapshot {
    $items = @(Get-ChildItem -LiteralPath $case -Recurse -File -Force -ErrorAction SilentlyContinue | ForEach-Object {
        [string]$_.FullName + '|' + [string]$_.Length + '|' + [string]$_.LastWriteTimeUtc.Ticks
    } | Sort-Object)
    return ($items -join "`n")
}

$null = New-Item -ItemType Directory -Path $state -Force
$null = New-Item -ItemType Directory -Path $lab -Force
W (Join-Path $state 'handoff\grandplan.md') ("## Labs and paths`r`n- lab: $lab`r`n")

# --- verified success: recorded files/tests/cost, no leaked record fields -----------------
$run1 = New-Run '20261107-120000-1111'
WJ (Join-Path $run1 'run.json') ([ordered]@{ provider = 'codex'; model = 'gpt-test'; ok = $true; exitCode = 0; runDir = $run1; usage = [ordered]@{ total = 30 } })
W (Join-Path $run1 'final.txt') 'FINAL_SECRET must never be indexed'
Set-Out 'grandplan' 'orig-1' ([ordered]@{
    provider = 'codex'; model = 'gpt-test'; ok = $true; exitCode = 0; runDir = $run1
    labChanges = [ordered]@{ ok = $true; count = 2; changes = @('modified scripts/foo.ps1', 'added docs/note.md') }
    tests = [ordered]@{ summary = '8 passed, 0 failed' }; costUsd = 0.0042
    secret = 'LEAK_RECORD'; final = 'LEAK_FINAL'; diff = 'LEAK_DIFF'; stderr = 'LEAK_STDERR'
})
Add-User 'grandplan' 'orig-1' 'Please do ALPHA work' '2026-11-07T12:00:00.000Z'
Add-Reply 'grandplan' 'reply-1' 'codex' $run1 'Done ALPHA. <script>alert(1)</script> literal .* marker' '2026-11-07T12:00:10.000Z' @{ model = 'gpt-test' }

# --- failed job: agent-reported files/tests, retry hint ----------------------------------
$run2 = New-Run '20261107-120100-2222'
WJ (Join-Path $run2 'run.json') ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $false; exitCode = 1; runDir = $run2; filesWritten = @('scripts/reported.ps1') })
Set-Out 'grandplan' 'orig-2' ([ordered]@{
    provider = 'deepseek'; model = 'deepseek-flash'; ok = $false; exitCode = 1; runDir = $run2
    filesWritten = @('scripts/reported.ps1'); errors = @('tests failed')
})
Add-User 'grandplan' 'orig-2' 'Please do failed beta' '2026-11-07T12:00:20.000Z'
Add-Failure 'grandplan' 'fail-2' 'orig-2' "failed: bridge exit=1`r`nTests: 2 passed, 1 failed" '2026-11-07T12:01:00.000Z'

# --- named worker chat: the only shape track C can retry --------------------------------
W (Join-Path $state 'handoff\worker-chat.md') ("## Labs and paths`r`n- lab: $lab`r`n")
$runW = New-Run '20261107-121000-3333'
WJ (Join-Path $runW 'run.json') ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $false; exitCode = 1; runDir = $runW })
Set-Out 'worker-chat' 'w-orig-1' ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $false; exitCode = 1; runDir = $runW })
Add-Msg 'worker-chat' ([ordered]@{ id = 'w-orig-1'; utc = '2026-11-07T12:10:00.000Z'; from = 'grandplan'; route = 'worker'; role = 'worker'; workerId = 'deepseek'; text = 'worker task'; runDir = ''; sessionId = ''; status = 'sent'; ref = ''; sourceId = ''; parentMessageId = 'gp-1'; parentClientSendId = '11111111-1111-4111-8111-111111111111' })
Add-Msg 'worker-chat' ([ordered]@{ id = 'w-fail-1'; utc = '2026-11-07T12:10:10.000Z'; from = 'system'; route = 'none'; text = 'failed: bridge exit=1'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = 'run-failed:w-orig-1'; retryEvidence = [ordered]@{ messageId = 'w-orig-1'; name = 'worker-chat'; provider = 'deepseek'; workerId = 'deepseek'; lab = $lab; runDir = $runW; taskFile = (Join-Path $lab 'task.md') } })
$runW2 = New-Run '20261107-121100-3334'
WJ (Join-Path $runW2 'run.json') ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $false; exitCode = 1; runDir = $runW2 })
Set-Out 'worker-chat' 'w-orig-2' ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $false; exitCode = 1; runDir = $runW2 })
Add-Msg 'worker-chat' ([ordered]@{ id = 'w-orig-2'; utc = '2026-11-07T12:11:00.000Z'; from = 'grandplan'; route = 'worker'; role = 'worker'; workerId = 'deepseek'; text = 'worker pending task'; runDir = ''; sessionId = ''; status = 'sent'; ref = ''; sourceId = ''; parentMessageId = 'gp-2'; parentClientSendId = '22222222-2222-4222-8222-222222222222' })
Add-Msg 'worker-chat' ([ordered]@{ id = 'w-fail-2'; utc = '2026-11-07T12:11:10.000Z'; from = 'system'; route = 'none'; text = 'failed: bridge exit=1'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = 'run-failed:w-orig-2'; retryEvidence = [ordered]@{ messageId = 'w-orig-2'; name = 'worker-chat'; provider = 'deepseek'; workerId = 'deepseek'; lab = $lab; runDir = $runW2; taskFile = (Join-Path $lab 'task.md') } })
W (Join-Path $state 'threads\worker-chat\.pending-w-orig-2.json') '{}'

# --- a Codex record without exitCode is not silently called success ---------------------
$run10 = New-Run '20261107-200000-1010'
WJ (Join-Path $run10 'run.json') ([ordered]@{ provider = 'codex'; model = 'gpt-test'; ok = $true; runDir = $run10 })
Set-Out 'grandplan' 'orig-10' ([ordered]@{ provider = 'codex'; model = 'gpt-test'; ok = $true; runDir = $run10 })
Add-User 'grandplan' 'orig-10' 'codex missing exit' '2026-11-07T20:00:00.000Z'
Add-Reply 'grandplan' 'reply-10' 'codex' $run10 'codex without exit' '2026-11-07T20:00:10.000Z'

# --- malformed Codex exit code is not success -------------------------------------------
$run11 = New-Run '20261107-201000-1011'
WJ (Join-Path $run11 'run.json') ([ordered]@{ provider = 'codex'; model = 'gpt-test'; ok = $true; exitCode = 'garbage'; runDir = $run11 })
Set-Out 'grandplan' 'orig-11' ([ordered]@{ provider = 'codex'; model = 'gpt-test'; ok = $true; exitCode = 'garbage'; runDir = $run11 })
Add-User 'grandplan' 'orig-11' 'malformed exit code' '2026-11-07T20:10:00.000Z'
Add-Reply 'grandplan' 'reply-11' 'codex' $run11 'Malformed exit code' '2026-11-07T20:10:10.000Z'

# --- unowned run: not registered, no record adoption ------------------------------------
$run3 = Join-Path $case 'outside\artifacts\agent-bridge\20261107-130000-3333'
$null = New-Item -ItemType Directory -Path $run3 -Force
Add-Reply 'grandplan' 'reply-3' 'codex' $run3 'unknown ALPHA result' '2026-11-07T13:00:10.000Z'

# --- agent-reported files, agent-reported tests, recorded zero cost ---------------------
$run4 = New-Run '20261107-140000-4444'
WJ (Join-Path $run4 'run.json') ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $true; exitCode = 0; runDir = $run4 })
Set-Out 'grandplan' 'orig-4' ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $true; exitCode = 0; runDir = $run4; filesWritten = @('scripts/reported-zero.ps1'); costUsd = 0; costEstimated = $true })
Add-User 'grandplan' 'orig-4' 'zero cost job' '2026-11-07T14:00:00.000Z'
Add-Reply 'grandplan' 'reply-4' 'deepseek' $run4 "Done.`r`nTests: 3 passed, 0 failed" '2026-11-07T14:00:10.000Z' @{ model = 'deepseek-flash' }

# --- recorded zero changes ---------------------------------------------------------------
$run5 = New-Run '20261107-150000-5555'
WJ (Join-Path $run5 'run.json') ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $true; exitCode = 0; runDir = $run5 })
Set-Out 'grandplan' 'orig-5' ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $true; exitCode = 0; runDir = $run5; labChanges = [ordered]@{ ok = $true; count = 0; changes = @() } })
Add-User 'grandplan' 'orig-5' 'no change job' '2026-11-07T15:00:00.000Z'
Add-Reply 'grandplan' 'reply-5' 'deepseek' $run5 'Done with no changed files.' '2026-11-07T15:00:10.000Z'

# --- malformed record: no throw, state unknown -------------------------------------------
$run6 = New-Run '20261107-160000-6666'
W (Join-Path $state 'threads\grandplan\.run-orig-6.out.txt') '{not valid json'
Add-User 'grandplan' 'orig-6' 'malformed job' '2026-11-07T16:00:00.000Z'
Add-Reply 'grandplan' 'reply-6' 'deepseek' $run6 'malformed result' '2026-11-07T16:00:10.000Z'

# --- oversize out file ignored; summary count without paths ------------------------------
$run7 = New-Run '20261107-170000-7777'
W (Join-Path $run7 'summary.txt') ("provider: deepseek`r`nmodel: deepseek-flash`r`nexit: 0`r`nlab changes: 3, diff $run7\lab.diff`r`n")
$big = '{"provider":"deepseek","ok":true,"exitCode":0,"runDir":"' + $run7 + '"}' + "`n"
$big = $big + (('x' * 1024) + "`n") * 200
W (Join-Path $state 'threads\grandplan\.run-orig-7.out.txt') $big
Add-User 'grandplan' 'orig-7' 'oversize job' '2026-11-07T17:00:00.000Z'
Add-Reply 'grandplan' 'reply-7' 'deepseek' $run7 'summary only result' '2026-11-07T17:00:10.000Z'

# --- reparse run: a junction inside the lab must be refused ------------------------------
$junctionCreated = $false
$junctionName = '20261107-180000-8888'
$junctionTarget = Join-Path $case ('outside\junction-target\' + $junctionName)
$null = New-Item -ItemType Directory -Path $junctionTarget -Force
WJ (Join-Path $junctionTarget 'run.json') ([ordered]@{ provider = 'codex'; ok = $true; exitCode = 0 })
$junction = Join-Path $lab ('artifacts\agent-bridge\' + $junctionName)
try { $null = New-Item -ItemType Junction -Path $junction -Target $junctionTarget -ErrorAction Stop; $junctionCreated = $true } catch { $junctionCreated = $false }
Add-User 'grandplan' 'orig-8' 'junction job' '2026-11-07T18:00:00.000Z'
Add-Reply 'grandplan' 'reply-8' 'codex' $junction 'junction result' '2026-11-07T18:00:10.000Z'

# --- a pending original message is not retry-eligible -----------------------------------
$run9 = New-Run '20261107-195000-9999'
WJ (Join-Path $run9 'run.json') ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $false; exitCode = 1; runDir = $run9 })
Set-Out 'grandplan' 'orig-9' ([ordered]@{ provider = 'deepseek'; model = 'deepseek-flash'; ok = $false; exitCode = 1; runDir = $run9 })
Add-User 'grandplan' 'orig-9' 'pending retry job' '2026-11-07T19:50:00.000Z'
Add-Failure 'grandplan' 'fail-9' 'orig-9' 'failed: bridge exit=1' '2026-11-07T19:50:10.000Z'
W (Join-Path $state 'threads\grandplan\.pending-orig-9.json') '{}'

# --- private/raw messages and a second chat ---------------------------------------------
Add-Msg 'grandplan' ([ordered]@{ id = 'priv-1'; utc = '2026-11-07T19:00:00.000Z'; from = 'system'; route = 'none'; text = 'PRIVATE_MARKER alpha'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = ''; private = $true })
Add-Msg 'grandplan' ([ordered]@{ id = 'raw-1'; utc = '2026-11-07T19:01:00.000Z'; from = 'tool'; route = 'none'; text = 'RAW_MARKER alpha'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = ''; raw = $true })
foreach ($kind in @('thinking', 'reasoning', 'analysis')) {
    Add-Msg 'grandplan' ([ordered]@{ id = ($kind + '-1'); utc = '2026-11-07T19:01:10.000Z'; from = 'system'; kind = $kind; text = 'PRIVATE_KIND_MARKER alpha'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' })
}
Add-Msg 'grandplan' ([ordered]@{ id = 'recipient-1'; utc = '2026-11-07T19:01:20.000Z'; from = 'assistant'; recipient = 'tool'; text = 'PRIVATE_RECIPIENT_MARKER alpha'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' })
Add-Msg 'grandplan' ([ordered]@{ id = 'channel-1'; utc = '2026-11-07T19:01:25.000Z'; from = 'assistant'; channel = 'analysis'; text = 'PRIVATE_CHANNEL_MARKER alpha'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' })
Add-Reply 'grandplan' 'private-job-reply' 'codex' $run1 'PRIVATE_JOB_MARKER' '2026-11-07T19:01:30.000Z' @{ kind = 'analysis' }
Add-Msg 'grandplan' ([ordered]@{ id = 'evil-1'; utc = '2026-11-07T19:01:30.000Z'; from = 'system'; route = 'none'; text = 'failed: traversal source'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = 'run-failed:..\..\secret' })
Add-Msg 'grandplan' ([ordered]@{ id = 'dot-1'; utc = '2026-11-07T19:02:00.000Z'; from = 'system'; route = 'none'; text = 'literal .* marker'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' })
for ($i = 0; $i -lt 8; $i++) {
    Add-Msg 'grandplan' ([ordered]@{ id = ('needle-' + $i); utc = ('2026-11-07T19:1' + $i + ':00.000Z'); from = 'system'; route = 'none'; text = ('needle message ' + $i); runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' })
}
Add-Msg 'other' ([ordered]@{ id = 'other-1'; utc = '2026-11-07T12:05:00.000Z'; from = 'user'; route = 'none'; text = 'other ALPHA <script>alert(2)</script>'; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' })

# --- load and run -----------------------------------------------------------------------
. (Join-Path $labRoot 'scripts\orch\OrchChatResultPaths.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatJobs.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatSearch.ps1')

$before = Get-TreeSnapshot
$jobs = Get-OrchChatJobsData -Root $state -Name 'grandplan' -Last 20 -NoCache
$jobJson = ConvertTo-Json -InputObject $jobs -Depth 20 -Compress
$byRun = @{}
foreach ($j in @($jobs.jobs)) { if ([string]$j.runId) { $byRun[[string]$j.runId] = $j } }
Write-Host '[jobs]'
Check 'jobs payload is ok, named, generated and has the recorded jobs' ([bool]$jobs.ok -and [string]$jobs.name -eq 'grandplan' -and -not [string]::IsNullOrWhiteSpace([string]$jobs.generatedUtc) -and @($jobs.jobs).Count -ge 6) ("count=$(@($jobs.jobs).Count)")
$j1 = $byRun['20261107-120000-1111']
Check 'verified job state is finished, not a claim that the fix landed' ($null -ne $j1 -and [string]$j1.state -eq 'finished') ''
Check 'verified job carries provider/model and the original plus reply ids' ($null -ne $j1 -and [string]$j1.provider -eq 'codex' -and [string]$j1.model -eq 'gpt-test' -and [string]$j1.messageId -eq 'orig-1' -and [string]$j1.replyMessageId -eq 'reply-1') ("msg=$($j1.messageId) reply=$($j1.replyMessageId)")
Check 'recorded lab changes become two validated file links' ($null -ne $j1 -and [bool]$j1.files.available -and @($j1.files.items).Count -eq 2 -and [string]$j1.files.basis -eq 'recorded lab changes' -and [string]$j1.files.items[0].path -eq 'scripts/foo.ps1' -and [string]$j1.files.items[1].path -eq 'docs/note.md') ("files=$($j1.files | ConvertTo-Json -Compress)")
Check 'structured tests are recorded evidence' ($null -ne $j1 -and [bool]$j1.tests.available -and [string]$j1.tests.basis -eq 'recorded' -and [string]$j1.tests.summary -match '8 passed') ''
Check 'recorded cost is exact, USD and not estimated' ($null -ne $j1 -and [bool]$j1.cost.available -and [double]$j1.cost.value -eq 0.0042 -and [string]$j1.cost.currency -eq 'USD' -and -not [bool]$j1.cost.estimated) ("cost=$($j1.cost | ConvertTo-Json -Compress)")
Check 'a finished job is not retry-eligible' ($null -ne $j1 -and -not [bool]$j1.retryEligible) ''
Check 'record secret/final/diff/stderr fields never reach the payload' (-not ($jobJson -match 'LEAK_RECORD|LEAK_FINAL|LEAK_DIFF|LEAK_STDERR|FINAL_SECRET')) ''
Check 'private analysis messages cannot become job result cards' (@($jobs.jobs | Where-Object { [string]$_.replyMessageId -eq 'private-job-reply' }).Count -eq 0)

$j2 = $byRun['20261107-120100-2222']
Check 'failed job is failed and carries the exact original message id' ($null -ne $j2 -and [string]$j2.state -eq 'failed' -and [string]$j2.messageId -eq 'orig-2' -and [string]$j2.replyMessageId -eq 'fail-2') ("state=$($j2.state) msg=$($j2.messageId)")
Check 'agent-reported files are labelled, not called recorded' ($null -ne $j2 -and [bool]$j2.files.available -and [string]$j2.files.basis -eq 'agent-reported' -and @($j2.files.items).Count -eq 1 -and [string]$j2.files.items[0].path -eq 'scripts/reported.ps1') ''
Check 'agent-reported test text is labelled, not recorded evidence' ($null -ne $j2 -and [bool]$j2.tests.available -and [string]$j2.tests.basis -eq 'agent-reported' -and [string]$j2.tests.summary -match '2 passed, 1 failed') ("tests=$($j2.tests | ConvertTo-Json -Compress)")
Check 'a grandplan failure is not retry-eligible (C retries named worker leaves only)' ($null -ne $j2 -and -not [bool]$j2.retryEligible) ''
Check 'unknown cost is unavailable, never 0' ($null -ne $j2 -and -not [bool]$j2.cost.available -and $null -eq $j2.cost.value) ''

$jw1 = $byRun['20261107-121000-3333']
Check 'a verified failed worker leaf is a retry-eligible hint' ($null -ne $jw1 -and [string]$jw1.state -eq 'failed' -and [bool]$jw1.retryEligible -and [string]$jw1.messageId -eq 'w-orig-1') ("state=$($jw1.state) retry=$($jw1.retryEligible)")
$jw2 = $byRun['20261107-121100-3334']
Check 'a worker failure with a pending record is not retry-eligible' ($null -ne $jw2 -and [string]$jw2.state -eq 'failed' -and -not [bool]$jw2.retryEligible) ("state=$($jw2.state) retry=$($jw2.retryEligible)")

$j3 = $byRun['20261107-130000-3333']
Check 'an unregistered run stays unknown with no adopted record' ($null -ne $j3 -and [string]$j3.state -eq 'unknown' -and -not [bool]$j3.files.available -and -not [bool]$j3.tests.available -and -not [bool]$j3.cost.available -and -not [bool]$j3.retryEligible) ("state=$($j3.state)")

$j4 = $byRun['20261107-140000-4444']
Check 'agent-reported files also carry an agent-reported basis' ($null -ne $j4 -and [bool]$j4.files.available -and [string]$j4.files.basis -eq 'agent-reported' -and [string]$j4.files.items[0].path -eq 'scripts/reported-zero.ps1') ''
Check 'agent-reported tests are labelled on a finished job too' ($null -ne $j4 -and [bool]$j4.tests.available -and [string]$j4.tests.basis -eq 'agent-reported') ''
Check 'a recorded zero cost is available as zero, not unavailable' ($null -ne $j4 -and [bool]$j4.cost.available -and [double]$j4.cost.value -eq 0) ("cost=$($j4.cost | ConvertTo-Json -Compress)")

$j5 = $byRun['20261107-150000-5555']
Check 'recorded zero lab changes are available with no invented items' ($null -ne $j5 -and [bool]$j5.files.available -and [int]$j5.files.count -eq 0 -and @($j5.files.items).Count -eq 0) ''

$j6 = $byRun['20261107-160000-6666']
Check 'a malformed record does not throw and does not become a success' ($null -ne $j6 -and [string]$j6.state -eq 'unknown') ("state=$($j6.state)")

$j7 = $byRun['20261107-170000-7777']
Check 'an oversize out record is ignored; summary exit 0 remains honest' ($null -ne $j7 -and [string]$j7.state -eq 'finished') ("state=$($j7.state)")
Check 'summary lab-change count without paths is unavailable, not an empty list' ($null -ne $j7 -and -not [bool]$j7.files.available -and [int]$j7.files.count -eq 3 -and @($j7.files.items).Count -eq 0) ("files=$($j7.files | ConvertTo-Json -Compress)")

if ($junctionCreated) {
    $j8 = $byRun[$junctionName]
    Check 'a reparse-point run directory is refused' ($null -ne $j8 -and [string]$j8.state -eq 'unknown') ("state=$($j8.state)")
} else {
    Skip 'a reparse-point run directory is refused' 'this host could not create a test junction'
}
$j9 = $byRun['20261107-195000-9999']
Check 'a failed job with a pending original is not retry-eligible' ($null -ne $j9 -and [string]$j9.state -eq 'failed' -and -not [bool]$j9.retryEligible) ("state=$($j9.state) retry=$($j9.retryEligible)")
$j10 = $byRun['20261107-200000-1010']
Check 'a Codex record without exitCode is unknown, not finished' ($null -ne $j10 -and [string]$j10.state -eq 'unknown') ("state=$($j10.state)")
$j11 = $byRun['20261107-201000-1011']
Check 'a Codex record with an unparseable exitCode is unknown, not finished' ($null -ne $j11 -and [string]$j11.state -eq 'unknown') ("state=$($j11.state)")
$evil = @($jobs.jobs | Where-Object { [string]$_.replyMessageId -eq 'evil-1' })
Check 'a traversal-shaped source id is ignored without adopting a record' (@($evil).Count -eq 1 -and [string]$evil[0].state -eq 'failed' -and -not [bool]$evil[0].files.available -and -not [bool]$evil[0].cost.available -and -not [bool]$evil[0].retryEligible) ''
Check 'an explicitly estimated cost is labelled estimated' ($null -ne $j4 -and [bool]$j4.cost.estimated) ''

# --- direct file-link validation ---------------------------------------------------------
$link = ConvertTo-OrchChatResultFileLink -Root $state -Lab $lab -Path 'docs/note.md' -Change 'added'
Check 'a safe lab-relative path is accepted' ($null -ne $link -and [string]$link.path -eq 'docs/note.md' -and [string]$link.change -eq 'added') ''
$badLinks = @(
    (ConvertTo-OrchChatResultFileLink -Root $state -Lab $lab -Path '..\secret.txt' -Change 'added'),
    (ConvertTo-OrchChatResultFileLink -Root $state -Lab $lab -Path 'C:\Windows\win.ini' -Change 'modified'),
    (ConvertTo-OrchChatResultFileLink -Root $state -Lab $lab -Path '.git/config' -Change 'modified'),
    (ConvertTo-OrchChatResultFileLink -Root $state -Lab $lab -Path 'a/../../b.txt' -Change 'modified'),
    (ConvertTo-OrchChatResultFileLink -Root $state -Lab $lab -Path 'foo:bar.txt' -Change 'modified')
)
Check 'absolute, escaping, dot-git and traversal paths are refused' (@($badLinks | Where-Object { $null -ne $_ }).Count -eq 0) ''

# --- search ------------------------------------------------------------------------------
Write-Host '[search]'
$s1 = Search-OrchChatData -Root $state -Name 'grandplan' -Query 'alpha' -Last 40 -NoCache
Check 'grandplan search includes messages from all registered chats' ([bool]$s1.ok -and @($s1.results | Where-Object { [string]$_.threadName -eq 'other' }).Count -ge 1 -and @($s1.results | Where-Object { [string]$_.threadName -eq 'grandplan' }).Count -ge 1) ("count=$(@($s1.results).Count)")
$s2 = Search-OrchChatData -Root $state -Name 'other' -Query 'alpha' -Last 40 -NoCache
Check 'a named search is scoped to that thread only' ([bool]$s2.ok -and @($s2.results).Count -ge 1 -and @($s2.results | Where-Object { [string]$_.threadName -ne 'other' }).Count -eq 0) ("count=$(@($s2.results).Count)")
$s3 = Search-OrchChatData -Root $state -Name 'grandplan' -Query '.*' -Last 40 -NoCache
$dotIds = @($s3.results | ForEach-Object { [string]$_.messageId })
Check 'a regex-looking query is literal, not a wildcard' ([bool]$s3.ok -and @($s3.results).Count -ge 1 -and @($dotIds | Where-Object { $_ -notin @('dot-1', 'reply-1', 'orig-1') }).Count -eq 0) ("count=$(@($s3.results).Count) ids=$($dotIds -join ',')")
$s4 = Search-OrchChatData -Root $state -Name 'grandplan' -Query '<script>' -Last 40 -NoCache
Check 'HTML/script query text is returned literally' ([bool]$s4.ok -and @($s4.results).Count -ge 1 -and [string]$s4.results[0].snippet -match '<script>') ''
$s5 = Search-OrchChatData -Root $state -Name 'grandplan' -Query 'foo.ps1' -Last 40 -NoCache
Check 'recorded file links are searchable with their validated path' ([bool]$s5.ok -and @($s5.results | Where-Object { [string]$_.type -eq 'file' -and [string]$_.path -eq 'scripts/foo.ps1' }).Count -eq 1) ("count=$(@($s5.results).Count)")
$s6 = Search-OrchChatData -Root $state -Name 'grandplan' -Query 'deepseek' -Last 40 -NoCache
Check 'known jobs are searchable and carry the original ids' ([bool]$s6.ok -and @($s6.results | Where-Object { [string]$_.type -eq 'job' -and [string]$_.messageId -eq 'orig-2' -and [string]$_.jobId -ne '' }).Count -ge 1) ''
$s7 = Search-OrchChatData -Root $state -Name 'grandplan' -Query 'needle' -Last 3 -NoCache
Check 'search honours the result cap and reports limited' ([bool]$s7.ok -and @($s7.results).Count -eq 3 -and [bool]$s7.limited) ("count=$(@($s7.results).Count) limited=$($s7.limited)")
Check 'search scope labels the bounded recent history' ([string]$s1.scope -match 'grandplan' -and [string]$s1.scope -match 'bounded') ("scope=$($s1.scope)")
$privateHits = (Search-OrchChatData -Root $state -Name 'grandplan' -Query 'PRIVATE_MARKER' -Last 40 -NoCache).results
$rawHits = (Search-OrchChatData -Root $state -Name 'grandplan' -Query 'RAW_MARKER' -Last 40 -NoCache).results
Check 'private and raw messages are not searchable' (@($privateHits).Count -eq 0 -and @($rawHits).Count -eq 0) ''
$privateKindHits = (Search-OrchChatData -Root $state -Name 'grandplan' -Query 'PRIVATE_KIND_MARKER' -Last 40 -NoCache).results
$recipientHits = (Search-OrchChatData -Root $state -Name 'grandplan' -Query 'PRIVATE_RECIPIENT_MARKER' -Last 40 -NoCache).results
$channelHits = (Search-OrchChatData -Root $state -Name 'grandplan' -Query 'PRIVATE_CHANNEL_MARKER' -Last 40 -NoCache).results
Check 'thinking, reasoning, analysis, recipient and private-channel messages are not searchable' (@($privateKindHits).Count -eq 0 -and @($recipientHits).Count -eq 0 -and @($channelHits).Count -eq 0) ''
$finalHits = (Search-OrchChatData -Root $state -Name 'grandplan' -Query 'FINAL_SECRET' -Last 40 -NoCache).results
Check 'final.txt content is never indexed' (@($finalHits).Count -eq 0) ''
$throws = 0
foreach ($bad in @(@('a', 40), @(('x' * 121), 40), @('alpha', 0), @('alpha', 51))) {
    try { $null = Search-OrchChatData -Root $state -Name 'grandplan' -Query ([string]$bad[0]) -Last ([int]$bad[1]) -NoCache; $throws += 0 }
    catch { $throws++ }
}
try { $null = Get-OrchChatJobsData -Root $state -Name 'Bad Name' -Last 20 -NoCache } catch { $throws++ }
Check 'invalid query, last and name are rejected' ($throws -eq 5) ("throws=$throws")
$again = Get-OrchChatJobsData -Root $state -Name 'grandplan' -Last 20 -NoCache
Check 'a second bounded read returns the same jobs' ((ConvertTo-Json $again.jobs -Depth 20 -Compress) -eq (ConvertTo-Json $jobs.jobs -Depth 20 -Compress)) ''
$locked = $null
$threadPath = Join-Path $state 'threads\grandplan\thread.jsonl'
$fs = [IO.File]::Open($threadPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
try { $locked = Get-OrchChatJobsData -Root $state -Name 'grandplan' -Last 20 -NoCache } finally { $fs.Dispose() }
Check 'a shared-locked source is ignored honestly and never throws' ($null -ne $locked -and [bool]$locked.ok -and [bool]$locked.limited -and @($locked.jobs | Where-Object { [string]$_.threadName -eq 'grandplan' }).Count -eq 0) ("ok=$($locked.ok) limited=$($locked.limited) count=$(@($locked.jobs).Count)")
Check 'result and search helpers wrote no fixture changes' ($before -eq (Get-TreeSnapshot)) ''

# --- oversized directory enumerations stop at fixed scan budgets -------------------------
$largeState = Join-Path $case 'large-state'
$largeThreads = Join-Path $largeState 'threads'
$largeHandoff = Join-Path $largeState 'handoff'
$null = New-Item -ItemType Directory -Path $largeThreads,$largeHandoff -Force
for ($i = 0; $i -lt 500; $i++) { $null = New-Item -ItemType Directory -Path (Join-Path $largeThreads ('thread-' + $i.ToString('D4'))) -Force }
$script:OrchChatResultThreadDirsLimited = $false
$boundedThreads = @(Get-OrchChatResultThreadDirs -Root $largeState -Name 'grandplan' -MaxThreads 80)
Check 'thread directory scan stops at a bounded enumeration budget and reports limited' ($boundedThreads.Count -eq 80 -and $script:OrchChatResultThreadDirsLimited)
for ($i = 0; $i -lt 200; $i++) { W (Join-Path $largeHandoff ('handoff-' + $i.ToString('D4') + '.md')) 'no registered path' }
$null = Get-OrchChatResultLabs -Root $largeState
Check 'handoff lab scan is incremental and reports its cap' ($script:OrchChatResultLabsLimited)
$largeThread = Join-Path $largeThreads 'one-thread'
$null = New-Item -ItemType Directory -Path $largeThread -Force
for ($i = 0; $i -lt 40; $i++) { W (Join-Path $largeThread ('.run-file-' + $i.ToString('D3') + '.out.txt')) '{}' }
$before = Get-TreeSnapshot
$script:OrchChatResultOutFilesLimited = $false
$null = Find-OrchChatResultOutRecord -Root $largeState -ThreadDir $largeThread -RunDir $run1 -OriginalId ''
Check 'out-record enumeration stops at its cap before sorting and reports limited' ($script:OrchChatResultOutFilesLimited)
$largeJobs = Get-OrchChatJobsData -Root $largeState -Name 'grandplan' -Last 20 -NoCache
Check 'job payload marks directory and handoff scan truncation as limited' ([bool]$largeJobs.limited)
$after = Get-TreeSnapshot
Check 'helpers wrote no file and changed no mtime' ($before -eq $after) ''

Write-Host ''
Write-Host ("result-card backend: {0} passed, {1} failed, {2} skipped" -f $script:passes, $script:failures, $script:skips)
Write-Host ("fixture: {0}" -f $case)
if ($script:failures -gt 0) { exit 1 }
exit 0
