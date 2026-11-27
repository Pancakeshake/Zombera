[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) { $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('codex-usage-' + [Guid]::NewGuid().ToString('N')) }
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
$StateRoot = [IO.Path]::GetFullPath($StateRoot)
if (-not $StateRoot.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw 'StateRoot must be inside test-state' }
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$sessions = Join-Path $StateRoot 'sessions'
$rollouts = Join-Path $sessions '2026\11\08'
$null = New-Item -ItemType Directory -Path $rollouts -Force
$env:ORCH_TEST_CODEX_SESSIONS_ROOT = $sessions
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageReadSources.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageRead.ps1')
function Write-Line([string] $Path, $Value) { [IO.File]::AppendAllText($Path, (ConvertTo-Json -InputObject $Value -Compress -Depth 6) + "`n", (New-Object Text.UTF8Encoding($false))) }
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') { if (-not $Ok) { throw "FAIL $Name $Detail" }; Write-Host "ok $Name" }
Check 'test sessions override never adds the real archived root' (@(Get-OrchCodexUsageSessionRoots $StateRoot).Count -eq 1)

$path = Join-Path $rollouts 'rollout-thread.jsonl'
$day1 = [DateTime]::Now.Date.AddHours(23).AddMinutes(55)
$day2 = $day1.AddMinutes(10)
$base = $day1.AddMinutes(-1)
$thread = 'fixture-thread'
Write-Line $path ([ordered]@{ timestamp=$base.ToUniversalTime().ToString('o'); type='session_meta'; payload=[ordered]@{ id=$thread } })
function Add-Token([string] $Path, [DateTime] $At, [int] $InCount, [int] $Cached, [int] $OutCount, [int] $Thinking) {
    Write-Line $Path ([ordered]@{ timestamp=$At.ToUniversalTime().ToString('o'); type='event_msg'; payload=[ordered]@{ type='token_count'; info=[ordered]@{ total_token_usage=[ordered]@{ input_tokens=$InCount; cached_input_tokens=$Cached; output_tokens=$OutCount; reasoning_output_tokens=$Thinking; total_tokens=($InCount + $OutCount) } } } })
}
Add-Token $path $base 0 0 0 0
Add-Token $path $day1 100 20 50 10
Add-Token $path $day2 150 30 80 20
Add-Token $path $day2 150 30 80 20 # exact duplicate snapshot is ignored
$forkPath = Join-Path $rollouts 'rollout-fork-copy.jsonl'
Write-Line $forkPath ([ordered]@{ timestamp=$day2.ToUniversalTime().ToString('o'); type='session_meta'; payload=[ordered]@{ id='fork-thread'; forked_from_id='parent-thread' } })
Add-Token $forkPath $base 100 20 50 10 # copied parent prefix predates this fork
Add-Token $forkPath $day2 150 30 80 20
$forkNext = $day2.AddMinutes(5)
Add-Token $forkPath $forkNext 160 32 85 22
$first = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
$rows = @($first.days)
$localDay1 = $day1.ToString('yyyy-MM-dd'); $localDay2 = $day2.ToString('yyyy-MM-dd')
Check 'cumulative snapshots split by local event day' ($rows.Count -eq 2 -and $rows[0].date -eq $localDay1 -and $rows[1].date -eq $localDay2) "rows=$($rows.Count) dates=$($rows.date -join ',') expected=$localDay1,$localDay2"
Check 'cached input is subset and reasoning is not double counted' ($rows[0].input -eq 80 -and $rows[0].cacheRead -eq 20 -and $rows[0].output -eq 50 -and $rows[0].thinking -eq 10 -and $rows[0].total -eq 150) "row=$($rows[0] | ConvertTo-Json -Compress)"
$forkDay = @($rows | Where-Object { $_.date -eq $localDay2 })[0]
Check 'fork copied prehistory is excluded and marked partial' ($forkDay.total -eq 80 -and $first.notice -match 'resets') "day2Total=$($forkDay.total) notice=$($first.notice)"
function Add-Response([string] $Path, [DateTime] $At, [string] $ResponseId, [int] $InCount, [int] $Cached, [int] $OutCount, [int] $Thinking, [string] $ThreadId='modern-thread') {
    $usage=[ordered]@{ input_tokens=$InCount; cached_input_tokens=$Cached; cache_write_input_tokens=0; output_tokens=$OutCount; reasoning_output_tokens=$Thinking; total_tokens=($InCount+$OutCount) }
    Write-Line $Path ([ordered]@{ timestamp=$At.ToUniversalTime().ToString('o'); type='token_usage_record'; payload=[ordered]@{ thread_id=$ThreadId; response_id=$ResponseId; usage=$usage; turn_token_usage=[ordered]@{ input_tokens=999999; output_tokens=999999 }; thread_token_usage=[ordered]@{ input_tokens=408566384; cached_input_tokens=406592768; output_tokens=1207780; reasoning_output_tokens=0 } } })
}
$modernPath = Join-Path $rollouts 'rollout-modern.jsonl'
Write-Line $modernPath ([ordered]@{ timestamp=$base.ToUniversalTime().ToString('o'); type='session_meta'; payload=[ordered]@{ id='modern-thread' } })
Add-Response $modernPath $day2 'resp-1' 173424 13440 740 516
Add-Response $modernPath $day2.AddMinutes(1) 'resp-2' 182548 10000 1000 700
Add-Token $modernPath $day2 406317554 406000000 1176272 0
$copyPath = Join-Path $rollouts 'rollout-modern-fork.jsonl'
Write-Line $copyPath ([ordered]@{ timestamp=$day2.ToUniversalTime().ToString('o'); type='session_meta'; payload=[ordered]@{ id='modern-fork' } })
Add-Response $copyPath $day2.AddMinutes(2) 'resp-1' 173424 13440 740 516 'modern-fork'
$null = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
$modernCached = Get-OrchCodexUsage -Root $StateRoot
$modernDay = @($modernCached.days | Where-Object { $_.date -eq $localDay2 })[0]
Check 'per-response usage wins over paired cumulative data and dedupes copied response IDs' ($modernDay.total -eq 357792 -and $modernDay.output -eq 1770 -and $modernDay.thinking -eq 1226) "row=$($modernDay | ConvertTo-Json -Compress)"
$savedState = [IO.File]::ReadAllText((Join-Path $StateRoot 'usage\codex-usage-state.json')) | ConvertFrom-Json
$shadowed = @($savedState.samples.PSObject.Properties.Value | Where-Object { $_.thread -eq 'modern-thread' -and $_.kind -ne 'response' })
$stateJson = [IO.File]::ReadAllText((Join-Path $StateRoot 'usage\codex-usage-state.json'))
$dailyBeforeCompaction = ConvertTo-Json -InputObject $modernCached.days -Compress -Depth 8
$null = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
$afterCompaction = Get-OrchCodexUsage -Root $StateRoot
$dailyAfterCompaction = ConvertTo-Json -InputObject $afterCompaction.days -Compress -Depth 8
Check 'pruning paired samples preserves direct daily totals and global dedupe' ($shadowed.Count -eq 0 -and $dailyAfterCompaction -eq $dailyBeforeCompaction -and $script:OrchCodexUsageBytesRead -eq 0 -and -not $script:OrchCodexUsageSawReset)
Check 'internal state serialization is compact' ($stateJson -notmatch '\r?\n\s+"')
$threadPath = Join-Path $rollouts 'rollout-thread-total.jsonl'
Write-Line $threadPath ([ordered]@{ timestamp=$base.ToUniversalTime().ToString('o'); type='session_meta'; payload=[ordered]@{ id='thread-total' } })
function Add-ThreadTotal([string] $Path, [DateTime] $At, [int] $InCount, [int] $Cached, [int] $OutCount) {
    Write-Line $Path ([ordered]@{ timestamp=$At.ToUniversalTime().ToString('o'); type='token_usage_record'; payload=[ordered]@{ thread_token_usage=[ordered]@{ input_tokens=$InCount; cached_input_tokens=$Cached; output_tokens=$OutCount; reasoning_output_tokens=0 } } })
}
Add-ThreadTotal $threadPath $day1 10 2 5
Add-ThreadTotal $threadPath $day2 20 4 8
Add-Token $threadPath $day2 999999 0 999999 0
$beforeThread = $modernDay.total
$threadView = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
$afterThread = @($threadView.days | Where-Object { $_.date -eq $localDay2 })[0].total
Check 'thread cumulative format outranks paired token_count snapshots' ($afterThread - $beforeThread -eq 13) "delta=$($afterThread-$beforeThread)"
$null = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
Check 'warm refresh reads zero unchanged rollout bytes' ($script:OrchCodexUsageBytesRead -eq 0) "bytes=$script:OrchCodexUsageBytesRead"
$cached = Get-OrchCodexUsage -Root $StateRoot
Check 'cached getter does not require a scan' ($cached.available -and $cached.days.Count -eq 2)
Check 'cached view distinguishes collection time and source time' ($cached.asOfLabel -eq 'collection as of' -and -not [string]::IsNullOrWhiteSpace($cached.latestUsageUtc))
$futureNow = ([DateTime]::Parse($cached.latestUsageUtc).ToUniversalTime()).AddMinutes(-2)
Check 'future usage timestamp is stale' ((Get-OrchCodexUsage -Root $StateRoot -NowUtc $futureNow).stale)
$oldNow = ([DateTime]::Parse($cached.latestUsageUtc).ToUniversalTime()).AddHours(7)
Check 'latest usage older than six hours is stale' ((Get-OrchCodexUsage -Root $StateRoot -NowUtc $oldNow).stale)
$frozenNow = ([DateTime]::Parse($cached.latestUsageUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)).ToUniversalTime().AddSeconds(1)
$futureFivePath = Join-Path $rollouts 'rollout-future-five.jsonl'
Write-Line $futureFivePath ([ordered]@{ timestamp=$frozenNow.ToString('o'); type='session_meta'; payload=[ordered]@{ id='future-five' } })
Add-Token $futureFivePath $frozenNow.AddSeconds(5) 10 0 5 0
$fiveView = Update-OrchCodexUsage -Root $StateRoot -NowUtc $frozenNow
Check 'five seconds of source clock skew stays fresh and explicit collection time is preserved' (-not $fiveView.stale -and $fiveView.collectionAsOfUtc -eq $frozenNow.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')) "stale=$($fiveView.stale) latest=$($fiveView.latestUsageUtc) collection=$($fiveView.collectionAsOfUtc) expected=$($frozenNow.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ'))"
$futureSixtyPath = Join-Path $rollouts 'rollout-future-sixty.jsonl'
Write-Line $futureSixtyPath ([ordered]@{ timestamp=$frozenNow.ToString('o'); type='session_meta'; payload=[ordered]@{ id='future-sixty' } })
Add-Token $futureSixtyPath $frozenNow.AddSeconds(61) 10 0 5 0
$sixtyView = Update-OrchCodexUsage -Root $StateRoot -NowUtc $frozenNow
Check 'source more than sixty seconds in the future stays stale' ($sixtyView.stale -and (Get-OrchCodexUsage -Root $StateRoot -NowUtc $frozenNow).stale)
$refreshStart = [DateTime]::UtcNow
$defaultTimeView = Update-OrchCodexUsage -Root $StateRoot
$refreshEnd = [DateTime]::UtcNow
$defaultCollection = [DateTime]::Parse($defaultTimeView.collectionAsOfUtc).ToUniversalTime()
Check 'default collection timestamp is captured after the scan' ($defaultCollection -ge $refreshStart.AddSeconds(-1) -and $defaultCollection -le $refreshEnd.AddSeconds(1)) "start=$refreshStart collection=$defaultCollection end=$refreshEnd"

$singlePath = Join-Path $rollouts 'rollout-single.jsonl'
Write-Line $singlePath ([ordered]@{ timestamp=$base.ToUniversalTime().ToString('o'); type='session_meta'; payload=[ordered]@{ id='single-turn' } })
Add-Token $singlePath $day2 900 300 150 40
$null = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
$singleRows = @((Get-OrchCodexUsage -Root $StateRoot).days | Where-Object { $_.date -eq $localDay2 })
Check 'single-turn first cumulative snapshot is visible' ($singleRows.Count -eq 1 -and $singleRows[0].total -ge 358842) "total=$($singleRows[0].total)"

$partialPath = Join-Path $rollouts 'rollout-partial.jsonl'
[IO.File]::WriteAllText($partialPath, 'PRIVATE_PROMPT_SENTINEL', (New-Object Text.UTF8Encoding($false)))
$null = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
Check 'incomplete final line waits for newline' ($script:OrchCodexUsageBytesRead -gt 0 -and (Get-OrchCodexUsage -Root $StateRoot).available)
[string]$stateText = [IO.File]::ReadAllText((Join-Path $StateRoot 'usage\codex-usage-state.json'))
Check 'private incomplete bytes are absent from persisted cursor' (-not $stateText.Contains('PRIVATE_PROMPT_SENTINEL'))
[IO.File]::AppendAllText($partialPath, "`n", (New-Object Text.UTF8Encoding($false)))
$null = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
Check 'completed line is consumed without retaining a tail' ($script:OrchCodexUsageBytesRead -gt 1 -and (Get-OrchCodexUsage -Root $StateRoot).available)
$null = [IO.File]::AppendAllText($partialPath, ('x' * 100))

$oldBudget = $script:OrchCodexUsageBudgetBytes
try {
    $script:OrchCodexUsageBudgetBytes = 1
    $limited = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
    Check 'budget reports catch-up without losing cached rows' ($limited.catchingUp -and $limited.days.Count -eq 2)
} finally { $script:OrchCodexUsageBudgetBytes = $oldBudget }

$badPath = Join-Path $rollouts 'rollout-invalid.jsonl'
Write-Line $badPath ([ordered]@{ timestamp=$base.ToUniversalTime().ToString('o'); type='session_meta'; payload=[ordered]@{ id='invalid-counter' } })
Write-Line $badPath ([ordered]@{ timestamp=$day2.ToUniversalTime().ToString('o'); type='event_msg'; payload=[ordered]@{ type='token_count'; info=[ordered]@{ total_token_usage=[ordered]@{ input_tokens='secret-invalid'; cached_input_tokens=0; output_tokens=2; reasoning_output_tokens=0 } } } })
$invalid = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
$invalidState = [IO.File]::ReadAllText((Join-Path $StateRoot 'usage\codex-usage-state.json')) | ConvertFrom-Json
Check 'invalid counters are skipped and expose partial coverage' ($invalid.notice -match 'partial' -and -not ($invalidState.samples.PSObject.Properties.Name -match 'invalid-counter'))

$beforeReset = @((Get-OrchCodexUsage -Root $StateRoot).days | Where-Object { $_.date -eq $localDay2 })[0].total
$resetPath = Join-Path $rollouts 'rollout-reset.jsonl'
Write-Line $resetPath ([ordered]@{ timestamp=$base.ToUniversalTime().ToString('o'); type='session_meta'; payload=[ordered]@{ id='reset-counter' } })
Add-Token $resetPath $day1 90 0 10 2
Add-Token $resetPath $day2 40 0 4 1
Add-Token $resetPath $day2.AddMinutes(1) 45 0 6 2
$reset = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
$afterReset = @($reset.days | Where-Object { $_.date -eq $localDay2 })[0].total
Check 'counter reset skips the unprovable drop and reports partial coverage' ($afterReset - $beforeReset -eq 7 -and $reset.notice -match 'partial') "delta=$($afterReset-$beforeReset)"

$oldStateLength = ([IO.FileInfo]$singlePath).Length
[IO.File]::WriteAllText($singlePath, "`n", (New-Object Text.UTF8Encoding($false)))
$truncated = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
Check 'truncated rollout retains last good data with a coverage notice' ($truncated.available -and $truncated.notice -match 'partial') "length=$oldStateLength notice=$($truncated.notice)"

Check 'fractional counters are rejected' ($null -eq (Get-OrchCodexUsageCounter ([pscustomobject]@{ input_tokens=1.5 }) 'input_tokens'))
$cachePath = Join-Path $StateRoot 'usage\codex-usage.json'
$beforeFailure = [IO.File]::ReadAllBytes($cachePath)
$savedStateCap = $script:OrchCodexUsageStateMaxBytes
try {
    $script:OrchCodexUsageStateMaxBytes = 1
    $limitedState = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
    Check 'oversize state is rejected before reading and keeps last cache' ($limitedState.stale -and $limitedState.partial -and [Convert]::ToBase64String([IO.File]::ReadAllBytes($cachePath)) -eq [Convert]::ToBase64String($beforeFailure))
} finally { $script:OrchCodexUsageStateMaxBytes = $savedStateCap }
$savedCacheCap=$script:OrchCodexUsageCacheMaxBytes
try {
    $script:OrchCodexUsageCacheMaxBytes = 1
    $limitedCache = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow)
    Check 'oversize cache write keeps last cache and marks stale' ($limitedCache.stale -and [Convert]::ToBase64String([IO.File]::ReadAllBytes($cachePath)) -eq [Convert]::ToBase64String($beforeFailure))
} finally { $script:OrchCodexUsageCacheMaxBytes=$savedCacheCap }

$locked = [IO.File]::Open($cachePath, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
try { $writeFailure = Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow) }
finally { $locked.Dispose() }
$afterFailure = [IO.File]::ReadAllBytes($cachePath)
Check 'cache replacement failure leaves last good bytes and flags stale' ([Convert]::ToBase64String($afterFailure) -eq [Convert]::ToBase64String($beforeFailure) -and (Get-OrchCodexUsage -Root $StateRoot).stale)

$savedBudget = $script:OrchCodexUsageBudgetBytes; $script:OrchCodexUsageBudgetBytes=256
try {
    $longPath = Join-Path $rollouts 'rollout-long-line.jsonl'
    $beforeLong = @((Get-OrchCodexUsage -Root $StateRoot).days | Where-Object { $_.date -eq $localDay2 })[0].total
    Write-Line $longPath ([ordered]@{ timestamp=$base.ToUniversalTime().ToString('o'); type='session_meta'; payload=[ordered]@{ id='long-line-thread' } })
    [IO.File]::AppendAllText($longPath, ('PRIVATE_LONG_PROMPT_SENTINEL' + ('p' * 2000) + "`n"), (New-Object Text.UTF8Encoding($false)))
    Add-Token $longPath $day2 100 20 50 10
    $longResult=$null
    for ($i=0; $i -lt 20; $i++) { $longResult=Update-OrchCodexUsage -Root $StateRoot -NowUtc ([DateTime]::UtcNow) }
    $longState=[IO.File]::ReadAllText((Join-Path $StateRoot 'usage\codex-usage-state.json'))
    $afterLong=@($longResult.days | Where-Object { $_.date -eq $localDay2 })[0].total
    Check 'oversized private line is skipped and later valid usage is processed' ($longState -notmatch 'PRIVATE_LONG_PROMPT_SENTINEL' -and -not $longResult.catchingUp -and $afterLong-$beforeLong -eq 150 -and $longResult.partial)
} finally { $script:OrchCodexUsageBudgetBytes=$savedBudget }

Write-Host 'Codex usage checks passed.'
