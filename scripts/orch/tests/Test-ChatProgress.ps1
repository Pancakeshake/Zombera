# Test-ChatProgress.ps1 - focused read-only tests for GET /api/progress.
# Sanitized fixtures only; no provider/model/GPU, no live A:\Zombera mutation.
# Windows PowerShell 5.1 only.
[CmdletBinding()]
param([string] $Only = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('progress-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
function Assert-PTestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$root = Assert-PTestPath $root
$script:passes = 0; $script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatOps.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeHttp.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatProgress.ps1')
. (Join-Path $PSScriptRoot 'ChatProgressFixture.ps1')
$script:OrchServeToken = ('a' * 64)
$env:ORCH_TEST_SERVE_SKIP_HOST = ''
$ctx = New-ProgressFixture $root
$nativeSummaryState = Get-OrchProgressTerminalState -RunDir $ctx.SummaryNativeRun.Dir -Provider 'deepseek'
$spoofSummaryState = Get-OrchProgressTerminalState -RunDir $ctx.SummarySpoofRun.Dir -Provider 'deepseek'
$invalidSummaryState = Get-OrchProgressTerminalState -RunDir $ctx.SummaryInvalidRun.Dir -Provider 'deepseek'
$invalidExitState = Get-OrchProgressTerminalState -RunDir $ctx.InvalidExitRun.Dir -Provider 'deepseek'
Check 'native DeepSeek summary footer proves success' ($nativeSummaryState.Status -eq 'completed') $nativeSummaryState.Status
Check 'summary task exit decoy cannot override actual failed footer' ($spoofSummaryState.Status -eq 'failed') $spoofSummaryState.Status
Check 'malformed summary footer with task exit decoy stays unknown' ($invalidSummaryState.Status -eq 'unknown') $invalidSummaryState.Status
Check 'malformed run.json exit code stays unknown' ($invalidExitState.Status -eq 'unknown') $invalidExitState.Status
function Get-FreePort {
    $l = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
    $l.Start(); $port = ([Net.IPEndPoint]$l.LocalEndpoint).Port; $l.Stop(); return $port
}
function Invoke-PRoute {
    param([string] $Path, [string] $Token = '', [string] $Origin = '', [string] $HostHeader = '', [switch] $SameOrigin)
    $port = Get-FreePort
    $listener = New-Object Net.HttpListener
    $listener.Prefixes.Add("http://127.0.0.1:$port/")
    $listener.Start()
    $client = $null
    try {
        $client = New-Object Net.Sockets.TcpClient
        $client.Connect('127.0.0.1', $port)
        $client.ReceiveTimeout = 10000
        $stream = $client.GetStream()
        $hostValue = $HostHeader
        if ([string]::IsNullOrWhiteSpace($hostValue)) { $hostValue = "127.0.0.1:$port" }
        $head = "GET $Path HTTP/1.1`r`nHost: $hostValue`r`nConnection: close`r`n"
        if (-not [string]::IsNullOrWhiteSpace($Token)) { $head += "X-Orch-Token: $Token`r`n" }
        if ($SameOrigin) { $head += "Origin: http://127.0.0.1:$port`r`n" }
        elseif (-not [string]::IsNullOrWhiteSpace($Origin)) { $head += "Origin: $Origin`r`n" }
        $head += "`r`n"
        $payload = (New-Object Text.UTF8Encoding($false)).GetBytes($head)
        $stream.Write($payload, 0, $payload.Length)
        $stream.Flush()
        $http = $listener.GetContext()
        try { Invoke-OrchServeRequest -Context $http -Root $ctx.State -Port $port }
        finally { try { $http.Response.Close() } catch { } }
        $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8)
        try { $raw = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $sep = $raw.IndexOf("`r`n`r`n")
        if ($sep -lt 0) { return [pscustomobject]@{ Status = 0; Body = $raw } }
        $headerText = $raw.Substring(0, $sep)
        $body = $raw.Substring($sep + 4)
        $m = [regex]::Match($headerText, '^HTTP/\d\.\d\s+(\d+)')
        $status = 0
        if ($m.Success) { $status = [int]$m.Groups[1].Value }
        return [pscustomobject]@{ Status = $status; Body = $body }
    } finally {
        if ($null -ne $client) { $client.Close() }
        try { $listener.Stop(); $listener.Close() } catch { }
    }
}
function ConvertFrom-PJson([string] $Text) {
    try { return (ConvertFrom-Json -InputObject $Text -ErrorAction Stop) } catch { return $null }
}
function Get-PTreeState([string] $Path) {
    $out = @()
    foreach ($f in @(Get-ChildItem -LiteralPath $Path -Recurse -File | Sort-Object FullName)) {
        $hash = ''
        try { $hash = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash } catch { $hash = 'ERROR' }
        $out += [pscustomobject]@{ Path = $f.FullName; Length = $f.Length; Ticks = $f.LastWriteTimeUtc.Ticks; Hash = $hash }
    }
    return @($out)
}
function Join-PUpdatesJson($Updates) {
    return (ConvertTo-Json -InputObject @($Updates) -Depth 10 -Compress)
}

if (-not $Only -or $Only -eq 'schema') {
    Write-Host '[provider schemas and public surface]'
    $codex = Read-OrchProgressEventFile -RunDir $ctx.GrandRun.Dir -Provider 'codex' -RunId $ctx.GrandRun.Name `
        -Thread 'grandplan' -Title 'grandplan' -StartedUtc $ctx.GrandRun.WhenUtc.ToString('o')
    $codexJson = Join-PUpdatesJson $codex.Updates
    Check 'Codex public commentary is shown' ($codexJson -match 'PUBLIC-CODEX-COMMENTARY') ''
    Check 'Codex raw command and stdout are never shown' (-not $codexJson.Contains('RAW_COMMAND_MARKER') -and -not $codexJson.Contains('RAW_STDOUT_MARKER') -and -not $codexJson.Contains('FAIL_STDOUT_MARKER')) ''
    Check 'Codex reasoning, unknown and private items are ignored' (-not $codexJson.Contains('REASONING_MARKER') -and -not $codexJson.Contains('UNKNOWN_MARKER') -and -not $codexJson.Contains('PRIVATE_RECIPIENT_MARKER') -and -not $codexJson.Contains('PRIVATE_CHANNEL_MARKER')) ''
    Check 'Codex tool lifecycle is shown without inputs' ($codexJson -match 'Tool started: command execution \(shell\)' -and $codexJson -match 'Tool finished: command execution \(shell\)') ''
    Check 'Codex non-zero tool exit is reported honestly' ($codexJson -match 'exit 7' -and $codexJson -match '"status":"failed"') ''
    Check 'Codex public secret is redacted' (-not $codexJson.Contains('CODEXSECRET1234567890') -and $codexJson -notmatch 'CODEXBEARER1234567890') ''
    Check 'Codex turn end does not claim success' ($codexJson -notmatch '(?i)success|task complete' -and $codexJson -match 'collector validates') ''
    $deep = Read-OrchProgressEventFile -RunDir $ctx.DeepRun.Dir -Provider 'deepseek' -RunId $ctx.DeepRun.Name `
        -Thread 'orch-lab' -Title 'orch-lab' -StartedUtc $ctx.DeepRun.WhenUtc.ToString('o')
    $deepJson = Join-PUpdatesJson $deep.Updates
    Check 'DeepSeek public commentary/final are shown' ($deepJson -match 'PUBLIC-DEEPSEEK-COMMENTARY' -and $deepJson -match 'PUBLIC-DEEPSEEK-FINAL') ''
    Check 'DeepSeek thinking/status/input/result/unknown are never shown' (-not $deepJson.Contains('REASONING_MARKER') -and -not $deepJson.Contains('PRIVATE_STATUS_MARKER') -and -not $deepJson.Contains('RAW_INPUT_MARKER') -and -not $deepJson.Contains('RAW_RESULT_MARKER') -and -not $deepJson.Contains('RAW_PATH_MARKER') -and -not $deepJson.Contains('UNKNOWN_DEEPSEEK_MARKER') -and -not $deepJson.Contains('PRIVATE_FINAL_MARKER')) ''
    Check 'DeepSeek tool lifecycle is shown without inputs' ($deepJson -match 'Tool started: pwsh \(shell\)' -and $deepJson -match 'Tool returned: pwsh \(shell\)' -and $deepJson -match 'Tool started: read \(read\)') ''
    Check 'DeepSeek public secret is redacted' (-not $deepJson.Contains('DEEPSEEKSECRET1234567890') -and $deepJson -match 'sk-\[redacted\]') ''
    Check 'a final event is not turned into terminal success' ($deepJson -notmatch '(?i)success|task complete') ''
}

if (-not $Only -or $Only -eq 'payload') {
    Write-Host '[payload shape, identity and dedupe]'
    $p1 = Get-OrchServeProgressPayload -Root $ctx.State -Name 'grandplan' -Last 80 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $p2 = Get-OrchServeProgressPayload -Root $ctx.State -Name 'grandplan' -Last 80 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $j1 = ConvertTo-Json -InputObject $p1 -Depth 10 -Compress
    $j2 = ConvertTo-Json -InputObject $p2 -Depth 10 -Compress
    Check 'payload has the fixed top-level shape' ([bool]$p1.ok -and [string]$p1.name -eq 'grandplan' -and -not [string]::IsNullOrWhiteSpace([string]$p1.generatedUtc) -and $null -ne $p1.updates -and $null -ne $p1.activeRuns) ''
    $shapeOk = $true
    $expectedKeys = @('canAuthorize','derived','from','id','kind','provider','runId','sourceChat','sourceId','sourceTitle','status','text','utc')
    foreach ($u in @($p1.updates)) {
        $keys = @($u.PSObject.Properties.Name | Sort-Object)
        if (($keys -join ',') -ne ($expectedKeys -join ',')) { $shapeOk = $false; break }
        if ([string]$u.from -ne 'system' -or [string]$u.kind -ne 'progress' -or -not [bool]$u.derived -or [bool]$u.canAuthorize) { $shapeOk = $false; break }
        if ([string]$u.provider -notin @('codex', 'deepseek') -or [string]$u.sourceChat -notmatch '^[a-z0-9][a-z0-9-]{0,39}$') { $shapeOk = $false; break }
    }
    Check 'every update is a standard derived non-authorizing progress message' $shapeOk ''
    Check 'repeated poll returns identical updates (stable IDs/timestamps/text)' ((Join-PUpdatesJson $p1.updates) -eq (Join-PUpdatesJson $p2.updates)) ''
    $ids = @($p1.updates | ForEach-Object { [string]$_.sourceId })
    Check 'source IDs are unique and stable' ($ids.Count -eq @($ids | Select-Object -Unique).Count -and @($ids | Where-Object { $_ -notmatch '^progress:' }).Count -eq 0) ''
    $chats = @($p1.updates | ForEach-Object { [string]$_.sourceChat } | Select-Object -Unique)
    Check 'GrandPlan aggregates the root, thread and mail runs' ($chats -contains 'grandplan' -and $chats -contains 'orch-lab' -and $chats -contains 'codex-progress-worker') ("chats=" + ($chats -join ','))
    $ind = Get-OrchServeProgressPayload -Root $ctx.State -Name 'orch-lab' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $indChats = @($ind.updates | ForEach-Object { [string]$_.sourceChat } | Select-Object -Unique)
    Check 'an individual name only returns that thread' ($indChats.Count -gt 0 -and @($indChats | Where-Object { $_ -ne 'orch-lab' }).Count -eq 0) ("chats=" + ($indChats -join ','))
    $last = Get-OrchServeProgressPayload -Root $ctx.State -Name 'last-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    Check 'a thread with only a last-run record is read from that record' ($last.updates.Count -gt 0 -and (ConvertTo-Json @($last.updates) -Depth 8 -Compress) -match 'PUBLIC-CODEX-FINAL') ''
    $empty = Get-OrchServeProgressPayload -Root $ctx.State -Name 'empty-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    Check 'no progress is an honest empty, not fabricated activity' ($empty.ok -and $empty.updates.Count -eq 0 -and $empty.activeRuns.Count -eq 0) ''
    $quiet = Get-OrchServeProgressPayload -Root $ctx.State -Name 'quiet-parent' -Last 80 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $quietStatus = @($quiet.activeRuns | ForEach-Object { [string]$_.status })
    Check 'a quiet verified parent is quiet, not stalled, while its child is running' ($quietStatus -contains 'quiet' -and $quietStatus -contains 'running') ("status=" + ($quietStatus -join ','))
    $wait = Get-OrchServeProgressPayload -Root $ctx.State -Name 'waiting-parent' -Last 80 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $waitStatus = @($wait.activeRuns | ForEach-Object { [string]$_.status })
    $waitJson = Join-PUpdatesJson $wait.updates
    Check 'an unproven parent gets no guessed child attribution or waiting status' ($waitStatus -notcontains 'running' -and $waitStatus -notcontains 'waiting' -and -not $waitJson.Contains('PUBLIC-WAIT-CHILD') -and $waitStatus -notcontains 'stalled') ("status=" + ($waitStatus -join ','))
    $sharedA = Get-OrchServeProgressPayload -Root $ctx.State -Name 'shared-a' -Last 80 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $sharedB = Get-OrchServeProgressPayload -Root $ctx.State -Name 'shared-b' -Last 80 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $sharedAJson = Join-PUpdatesJson $sharedA.updates
    $sharedBJson = Join-PUpdatesJson $sharedB.updates
    Check 'two chats sharing one lab get only their own ancestry-proven child' ($sharedAJson.Contains('PUBLIC-SHARED-A') -and -not $sharedAJson.Contains('PUBLIC-SHARED-B') -and $sharedBJson.Contains('PUBLIC-SHARED-B') -and -not $sharedBJson.Contains('PUBLIC-SHARED-A')) ''
    $mail = Get-OrchServeProgressPayload -Root $ctx.State -Name 'codex-progress-worker' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $mailStatus = @($mail.activeRuns | ForEach-Object { [string]$_.status })
    Check 'a mail active run is verified from active.json task/lab/creation without runDir in argv' ($mailStatus -contains 'running' -and (Join-PUpdatesJson $mail.updates).Contains('PUBLIC-DEEPSEEK-FINAL')) ("status=" + ($mailStatus -join ','))
    $fair1 = Get-OrchServeProgressPayload -Root $ctx.State -Name 'fairness' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $fair2 = Get-OrchServeProgressPayload -Root $ctx.State -Name 'fairness' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $fairCodex = @($fair1.updates | Where-Object { [string]$_.provider -eq 'codex' })
    $fairDeep = @($fair1.updates | Where-Object { [string]$_.provider -eq 'deepseek' })
    Check 'an older active Codex run is not starved by a newer DeepSeek flood' ($fairCodex.Count -ge 3 -and $fairDeep.Count -gt 0 -and @($fair1.updates).Count -le 40) ("codex=$($fairCodex.Count) deep=$($fairDeep.Count)")
    $fairCodexAgain = @($fair2.updates | Where-Object { [string]$_.provider -eq 'codex' })
    $fairTimes = @($fairCodex | ForEach-Object { [string]$_.utc } | Select-Object -Unique)
    Check 'fairness keeps stable Codex IDs and run-start timestamps across polls' (
        (Join-PUpdatesJson $fairCodex) -eq (Join-PUpdatesJson $fairCodexAgain) -and $fairTimes.Count -eq 1) ''
    $reuseParent = Get-OrchServeProgressPayload -Root $ctx.State -Name 'reuse-parent' -Last 80 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $reuseParentJson = Join-PUpdatesJson $reuseParent.updates
    Check 'a reused parent PID created after the child is suppressed, not adopted' (
        -not $reuseParentJson.Contains('PUBLIC-REUSE-CHILD-BAD') -and
        @($reuseParent.updates | Where-Object { [string]$_.runId -eq $ctx.ReuseParentChildRun.Name }).Count -eq 0) ''
    $completed = Get-OrchServeProgressPayload -Root $ctx.State -Name 'completed-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $failed = Get-OrchServeProgressPayload -Root $ctx.State -Name 'failed-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $unknown = Get-OrchServeProgressPayload -Root $ctx.State -Name 'final-only-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $completedStatus = @($completed.activeRuns | ForEach-Object { [string]$_.status })
    $failedStatus = @($failed.activeRuns | ForEach-Object { [string]$_.status })
    $unknownStatus = @($unknown.activeRuns | ForEach-Object { [string]$_.status })
    Check 'clean completion, failure and an unproven final are reported honestly' ($completedStatus -contains 'completed' -and $failedStatus -contains 'failed' -and $unknownStatus -contains 'unknown' -and $unknownStatus -notcontains 'completed') ''
    $noExit = Get-OrchServeProgressPayload -Root $ctx.State -Name 'no-exit-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $noExitStatus = @($noExit.activeRuns | ForEach-Object { [string]$_.status })
    Check 'Codex ok without exitCode=0 is not called completed' ($noExitStatus -contains 'failed' -and $noExitStatus -notcontains 'completed') ("status=" + ($noExitStatus -join ','))
    $overJson = Get-OrchServeProgressPayload -Root $ctx.State -Name 'oversized-json-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $overSummary = Get-OrchServeProgressPayload -Root $ctx.State -Name 'oversized-summary-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $overJsonStatus = @($overJson.activeRuns | ForEach-Object { [string]$_.status })
    $overSummaryStatus = @($overSummary.activeRuns | ForEach-Object { [string]$_.status })
    Check 'oversized run.json/summary never become terminal success' ($overJsonStatus -notcontains 'completed' -and $overSummaryStatus -notcontains 'completed') ("json=" + ($overJsonStatus -join ',') + ' summary=' + ($overSummaryStatus -join ','))
    Check 'public text is capped' (@($p1.updates | Where-Object { ([string]$_.text).Length -gt 500 }).Count -eq 0) ''
    $reused = Get-OrchServeProgressPayload -Root $ctx.State -Name 'reused-pid-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $reusedStatus = @($reused.activeRuns | ForEach-Object { [string]$_.status })
    Check 'a reused PID is never called running' ($reusedStatus -notcontains 'running') ''
    $wrong = Get-OrchServeProgressPayload -Root $ctx.State -Name 'wrong-task-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    $wrongStatus = @($wrong.activeRuns | ForEach-Object { [string]$_.status })
    Check 'a wrong task command is never called running' ($wrongStatus -notcontains 'running') ''
    $stale = Get-OrchServeProgressPayload -Root $ctx.State -Name 'stale-chat' -Last 80 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    Check 'a stale prior run is not adopted as this pending run' (@($stale.updates | Where-Object { [string]$_.runId -eq $ctx.StaleRun.Name }).Count -eq 0) ''
    $reparse = Get-OrchServeProgressPayload -Root $ctx.State -Name 'reparse-chat' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    Check 'a reparse lab is refused' (-not (Join-PUpdatesJson $reparse.updates).Contains('REPARSE_MARKER') -and -not (Test-OrchProgressLabPath -Root $ctx.State -Lab $ctx.ReparseLink)) ''
    $stateLinkPayload = Get-OrchServeProgressPayload -Root $ctx.StateLink -Name 'grandplan' -Last 40 -ProcessTable $ctx.Table -TableBound $true -NowUtc $ctx.Now
    Check 'a reparse state root is refused with honest empty' ($stateLinkPayload.ok -and $stateLinkPayload.updates.Count -eq 0 -and $stateLinkPayload.activeRuns.Count -eq 0) ''
}

if (-not $Only -or $Only -eq 'edges') {
    Write-Host '[bounded reads, partial lines, locking and rotation]'
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $large = Read-OrchProgressEventFile -RunDir $ctx.LargeRun.Dir -Provider 'codex' -RunId $ctx.LargeRun.Name `
        -Thread 'large-chat' -Title 'large-chat' -StartedUtc $ctx.LargeRun.WhenUtc.ToString('o') -MaxBytes 262144 -MaxLines 120
    $sw.Stop()
    $largeJson = Join-PUpdatesJson $large.Updates
    Check 'a large log is bounded by bytes, lines and elapsed work' ([long]$large.Stats.BytesRead -le 262144 -and [int]$large.Stats.LinesAttempted -le 480 -and @($large.Updates).Count -le 120 -and $sw.ElapsedMilliseconds -lt 3000) ("bytes=$($large.Stats.BytesRead) attempts=$($large.Stats.LinesAttempted) updates=$(@($large.Updates).Count) ms=$($sw.ElapsedMilliseconds)")
    Check 'the tail of a large log is still represented' ($largeJson -match 'LARGE_TAIL_MARKER') ''
    $partialPath = Join-Path $ctx.PartialRun.Dir 'events.ndjson'
    $script:OrchProgressEventCache = @{}
    $partial1 = Read-OrchProgressEventFile -RunDir $ctx.PartialRun.Dir -Provider 'codex' -RunId $ctx.PartialRun.Name `
        -Thread 'partial-chat' -Title 'partial-chat' -StartedUtc $ctx.PartialRun.WhenUtc.ToString('o')
    Check 'an incomplete final line is not parsed or lost from the completed prefix' (@($partial1.Updates).Count -eq 1 -and (Join-PUpdatesJson $partial1.Updates) -match 'PUBLIC-PARTIAL-FIRST' -and -not (Join-PUpdatesJson $partial1.Updates).Contains('PARTIAL_SECOND_MARKER')) ''
    [IO.File]::AppendAllText($partialPath, "`n", (New-Object Text.UTF8Encoding($false)))
    $partial2 = Read-OrchProgressEventFile -RunDir $ctx.PartialRun.Dir -Provider 'codex' -RunId $ctx.PartialRun.Name `
        -Thread 'partial-chat' -Title 'partial-chat' -StartedUtc $ctx.PartialRun.WhenUtc.ToString('o')
    Check 'the completed final line appears on the next poll' (@($partial2.Updates).Count -eq 2 -and (Join-PUpdatesJson $partial2.Updates).Contains('PARTIAL_SECOND_MARKER')) ''
    $truncPath = Join-Path $ctx.TruncateRun.Dir 'events.ndjson'
    [IO.File]::WriteAllText($truncPath, '{"type":"item.completed","item":{"id":"item_t1","type":"agent_message","text":"TRUNCATED_MARKER"}}' + "`n", (New-Object Text.UTF8Encoding($false)))
    $script:OrchProgressEventCache = @{}
    $trunc = Read-OrchProgressEventFile -RunDir $ctx.TruncateRun.Dir -Provider 'codex' -RunId $ctx.TruncateRun.Name `
        -Thread 'truncate-chat' -Title 'truncate-chat' -StartedUtc $ctx.TruncateRun.WhenUtc.ToString('o')
    Check 'truncation resets to the new content, not old history' ((Join-PUpdatesJson $trunc.Updates).Contains('TRUNCATED_MARKER') -and -not (Join-PUpdatesJson $trunc.Updates).Contains('PUBLIC-CODEX-FINAL')) ''
    $temp = Join-Path $ctx.TruncateRun.Dir 'events.next'
    [IO.File]::WriteAllText($temp, '{"type":"item.completed","item":{"id":"item_r1","type":"agent_message","text":"ROTATED_MARKER"}}' + "`n", (New-Object Text.UTF8Encoding($false)))
    Move-Item -LiteralPath $temp -Destination $truncPath -Force
    $script:OrchProgressEventCache = @{}
    $rot = Read-OrchProgressEventFile -RunDir $ctx.TruncateRun.Dir -Provider 'codex' -RunId $ctx.TruncateRun.Name `
        -Thread 'truncate-chat' -Title 'truncate-chat' -StartedUtc $ctx.TruncateRun.WhenUtc.ToString('o')
    Check 'rotation reads the replaced file once' ((Join-PUpdatesJson $rot.Updates).Contains('ROTATED_MARKER') -and -not (Join-PUpdatesJson $rot.Updates).Contains('TRUNCATED_MARKER')) ''
    $script:OrchProgressEventCache = @{}
    $fsShared = [IO.File]::Open($truncPath, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::ReadWrite)
    try {
        $sharedRead = Read-OrchProgressEventFile -RunDir $ctx.TruncateRun.Dir -Provider 'codex' -RunId $ctx.TruncateRun.Name `
            -Thread 'truncate-chat' -Title 'truncate-chat' -StartedUtc $ctx.TruncateRun.WhenUtc.ToString('o')
        Check 'a bridge-style shared writer file is read without blocking it' (@($sharedRead.Updates).Count -gt 0) ''
    } finally { $fsShared.Dispose() }
    $script:OrchProgressEventCache = @{}
    $fsLock = [IO.File]::Open($truncPath, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try {
        $blocked = Read-OrchProgressEventFile -RunDir $ctx.TruncateRun.Dir -Provider 'codex' -RunId $ctx.TruncateRun.Name `
            -Thread 'truncate-chat' -Title 'truncate-chat' -StartedUtc $ctx.TruncateRun.WhenUtc.ToString('o')
        Check 'an exclusively locked writer file returns empty, not an exception' (@($blocked.Updates).Count -eq 0 -and -not [string]::IsNullOrWhiteSpace([string]$blocked.Error)) ''
    } finally { $fsLock.Dispose() }
    $script:OrchProgressEventCache = @{}
    $afterLock = Read-OrchProgressEventFile -RunDir $ctx.TruncateRun.Dir -Provider 'codex' -RunId $ctx.TruncateRun.Name `
        -Thread 'truncate-chat' -Title 'truncate-chat' -StartedUtc $ctx.TruncateRun.WhenUtc.ToString('o')
    Check 'the same file is readable when the exclusive lock is released' (@($afterLock.Updates).Count -gt 0) ''
    $script:OrchProgressEventCache = @{}
    $gone = $truncPath + '.gone'
    Move-Item -LiteralPath $truncPath -Destination $gone
    try {
        $missing = Read-OrchProgressEventFile -RunDir $ctx.TruncateRun.Dir -Provider 'codex' -RunId $ctx.TruncateRun.Name `
            -Thread 'truncate-chat' -Title 'truncate-chat' -StartedUtc $ctx.TruncateRun.WhenUtc.ToString('o')
        Check 'a disappearing file returns empty without failure' (@($missing.Updates).Count -eq 0) ''
    } finally { Move-Item -LiteralPath $gone -Destination $truncPath -Force }
    $script:OrchProgressEventCache = @{}
    $utf8Path = Join-Path $ctx.TruncateRun.Dir 'events.ndjson'
    [IO.File]::WriteAllText($utf8Path, ('{"type":"item.completed","item":{"id":"item_u1","type":"agent_message","text":"' + ('é' * 80) + ' UTF8_MARKER"}}' + "`n"), (New-Object Text.UTF8Encoding($false)))
    $utf8Read = Read-OrchProgressEventFile -RunDir $ctx.TruncateRun.Dir -Provider 'codex' -RunId $ctx.TruncateRun.Name `
        -Thread 'truncate-chat' -Title 'truncate-chat' -StartedUtc $ctx.TruncateRun.WhenUtc.ToString('o') -MaxBytes 64
    Check 'a UTF8 byte boundary in the tail does not throw or parse partial JSON' ($null -ne $utf8Read -and [long]$utf8Read.Stats.BytesRead -le 64) ''
}

if (-not $Only -or $Only -eq 'route') {
    Write-Host '[HTTP route, security, read-only and append]'
    $script:forbiddenCalls = 0
    function Collect-OrchThreadRuns { $script:forbiddenCalls++; throw 'collector must not run in GET progress' }
    function Invoke-OrchThreadActions { $script:forbiddenCalls++; throw 'actions must not run in GET progress' }
    function Add-OrchGrandPlanFeed { $script:forbiddenCalls++; throw 'feed writes must not run in GET progress' }
    function Get-OrchReadState { $script:forbiddenCalls++; throw 'state snapshot must not run in GET progress' }
    $before = ConvertTo-Json -InputObject @(Get-PTreeState $root) -Depth 5 -Compress
    $noToken = Invoke-PRoute -Path '/api/progress?name=grandplan&last=40'
    Check 'progress without a token is 403' ($noToken.Status -eq 403) "status=$($noToken.Status)"
    $wrong = Invoke-PRoute -Path '/api/progress?name=grandplan&last=40' -Token 'deadbeef'
    Check 'progress with a wrong token is 403' ($wrong.Status -eq 403) "status=$($wrong.Status)"
    $evilHost = Invoke-PRoute -Path '/api/progress?name=grandplan&last=40' -Token $script:OrchServeToken -HostHeader 'evil.example'
    Check 'progress with a foreign Host is 403' ($evilHost.Status -eq 403) "status=$($evilHost.Status)"
    $evilOrigin = Invoke-PRoute -Path '/api/progress?name=grandplan&last=40' -Token $script:OrchServeToken -Origin 'http://evil.example'
    Check 'progress with a foreign Origin is 403' ($evilOrigin.Status -eq 403) "status=$($evilOrigin.Status)"
    $good = Invoke-PRoute -Path '/api/progress?name=grandplan&last=40' -Token $script:OrchServeToken -SameOrigin
    $goodBody = ConvertFrom-PJson $good.Body
    Check 'same-origin authenticated progress is 200 JSON' ($good.Status -eq 200 -and $null -ne $goodBody -and [bool]$goodBody.ok) "status=$($good.Status)"
    $badName = Invoke-PRoute -Path '/api/progress?name=UPPER_CASE&last=40' -Token $script:OrchServeToken -SameOrigin
    $missingName = Invoke-PRoute -Path '/api/progress?last=40' -Token $script:OrchServeToken -SameOrigin
    Check 'missing/invalid name is a bounded 400' ($badName.Status -eq 400 -and $missingName.Status -eq 400) "bad=$($badName.Status) missing=$($missingName.Status)"
    $last0 = Invoke-PRoute -Path '/api/progress?name=grandplan&last=0' -Token $script:OrchServeToken -SameOrigin
    $last81 = Invoke-PRoute -Path '/api/progress?name=grandplan&last=81' -Token $script:OrchServeToken -SameOrigin
    $last1 = Invoke-PRoute -Path '/api/progress?name=grandplan&last=1' -Token $script:OrchServeToken -SameOrigin
    $last80 = Invoke-PRoute -Path '/api/progress?name=grandplan&last=80' -Token $script:OrchServeToken -SameOrigin
    Check 'last is enforced to 1..80 and the boundary values work' ($last0.Status -eq 400 -and $last81.Status -eq 400 -and $last1.Status -eq 200 -and $last80.Status -eq 200) "0=$($last0.Status) 81=$($last81.Status) 1=$($last1.Status) 80=$($last80.Status)"
    $one = ConvertFrom-PJson $last1.Body
    Check 'last=1 returns at most one update' (@($one.updates).Count -le 1) ''
    $after = ConvertTo-Json -InputObject @(Get-PTreeState $root) -Depth 5 -Compress
    Check 'GET leaves every byte, mtime and event file unchanged' ($before -eq $after) ''
    Check 'GET creates no state events file' (-not [IO.File]::Exists((Join-Path $ctx.State 'events.jsonl'))) ''
    $append = '{"type":"item.completed","item":{"id":"item_appended","type":"agent_message","text":"PUBLIC-APPENDED-MARKER"}}' + "`n"
    [IO.File]::AppendAllText((Join-Path $ctx.GrandRun.Dir 'events.ndjson'), $append, (New-Object Text.UTF8Encoding($false)))
    $appended = Invoke-PRoute -Path '/api/progress?name=grandplan&last=80' -Token $script:OrchServeToken -SameOrigin
    $appendedBody = ConvertFrom-PJson $appended.Body
    Check 'a new event appears without any snapshot refresh' ($null -ne $appendedBody -and (ConvertTo-Json @($appendedBody.updates) -Depth 8 -Compress).Contains('PUBLIC-APPENDED-MARKER')) ''
    $individual = Invoke-PRoute -Path '/api/progress?name=orch-lab&last=80' -Token $script:OrchServeToken -SameOrigin
    $individualBody = ConvertFrom-PJson $individual.Body
    $individualChats = @($individualBody.updates | ForEach-Object { [string]$_.sourceChat } | Select-Object -Unique)
    Check 'route individual name filters out other threads' ($individualChats.Count -gt 0 -and @($individualChats | Where-Object { $_ -ne 'orch-lab' }).Count -eq 0) ("chats=" + ($individualChats -join ','))
    Check 'GET progress invokes no collector, action, feed write or state snapshot' ([int]$script:forbiddenCalls -eq 0) ("calls=" + [string]$script:forbiddenCalls)
}
Write-Host ''
Write-Host ("passes=$script:passes failures=$script:failures root=$root")
if ($script:failures -gt 0) { exit 1 }
exit 0
