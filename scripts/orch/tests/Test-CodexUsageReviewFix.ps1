[CmdletBinding()]
param(
    [string] $CollectorPath = '',
    [ValidateSet('all','reader','collector','state','residual','keepup')]
    [string] $Case = 'all'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
$runRoot = [IO.Path]::GetFullPath((Join-Path (Join-Path $labRoot 'test-state') ('codex-usage-review-' + [Guid]::NewGuid().ToString('N'))))
if (-not $runRoot.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw 'run root must be inside test-state' }
$null = New-Item -ItemType Directory -Path $runRoot -Force
if ([string]::IsNullOrWhiteSpace($CollectorPath)) { $CollectorPath = Join-Path $labRoot 'scripts\orch\OrchCodexUsage.ps1' }
$CollectorPath = [IO.Path]::GetFullPath($CollectorPath)
if ($CollectorPath -notmatch '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]+\\') { throw "collector must live under a lab: $CollectorPath" }
if (-not [IO.File]::Exists($CollectorPath)) { throw "collector not found: $CollectorPath" }

$script:Checks = 0
$script:Failures = New-Object 'System.Collections.Generic.List[string]'
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    $script:Checks++
    if ($Ok) { Write-Host "ok $Name"; return }
    $text = "FAIL $Name $Detail"
    $script:Failures.Add($text)
    Write-Host $text
}
function Invoke-Case([string] $Name, [scriptblock] $Body) {
    try { & $Body }
    catch {
        $detail = $_.Exception.GetType().Name
        if ($_.ScriptStackTrace) { $detail += ' at ' + (($_.ScriptStackTrace -replace "`r?`n", ' | ')) }
        Check "$Name completed without an unexpected exception" $false $detail
    }
}
function New-UsageLine([DateTime] $At, [string] $ResponseId, [string] $ThreadId, [long] $InTokens, [long] $CachedTokens, [long] $OutTokens, [long] $ThinkingTokens) {
    $usage = [ordered]@{ input_tokens=$InTokens; cached_input_tokens=$CachedTokens; cache_write_input_tokens=0; output_tokens=$OutTokens; reasoning_output_tokens=$ThinkingTokens; total_tokens=($InTokens+$OutTokens) }
    $event = [ordered]@{ timestamp=$At.ToUniversalTime().ToString('o', [Globalization.CultureInfo]::InvariantCulture); type='token_usage_record'; payload=[ordered]@{ thread_id=$ThreadId; response_id=$ResponseId; usage=$usage } }
    return (ConvertTo-Json -InputObject $event -Compress -Depth 8)
}
function New-MetaLine([DateTime] $At, [string] $ThreadId) {
    $event = [ordered]@{ timestamp=$At.ToUniversalTime().ToString('o', [Globalization.CultureInfo]::InvariantCulture); type='session_meta'; payload=[ordered]@{ id=$ThreadId } }
    return (ConvertTo-Json -InputObject $event -Compress -Depth 8)
}
function Set-FakeSessions([string] $Sessions) {
    $null = New-Item -ItemType Directory -Path $Sessions -Force
    $env:ORCH_TEST_CODEX_SESSIONS_ROOT = $Sessions
}
function Get-UsageTotal($View) {
    $total = [long]0; $messages = [long]0
    foreach ($row in @($View.days)) { $total += [long]$row.total; $messages += [long]$row.messages }
    return [pscustomobject]@{ total=$total; messages=$messages }
}
function Write-Utf8([string] $Path, [string] $Text) { [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false))) }
function Append-Utf8([string] $Path, [string] $Text) { [IO.File]::AppendAllText($Path, $Text, (New-Object Text.UTF8Encoding($false))) }

# The provider override is forced before the collector is loaded, so a negative
# control can point at the frozen source without ever reaching a real root.
function Test-OrchUsageUnderTest { param($Root) return $true }
$null = New-Item -ItemType Directory -Path (Join-Path $runRoot 'bootstrap-sessions') -Force
$env:ORCH_TEST_CODEX_SESSIONS_ROOT = (Join-Path $runRoot 'bootstrap-sessions')
. $CollectorPath
if (-not (Get-Command Update-OrchCodexUsage -ErrorAction SilentlyContinue)) { throw 'collector functions were not loaded' }

$genericFailure = 'Codex usage refresh failed; last good data is shown as stale.'

if ($Case -eq 'all' -or $Case -eq 'reader') {
    Invoke-Case 'direct reader' {
        $readerRoot = Join-Path $runRoot 'reader'; $null = New-Item -ItemType Directory -Path $readerRoot -Force
        $at = [DateTime]::UtcNow.AddMinutes(-20)
        $marker = 'PRIVATE_REVIEW_READER_SENTINEL_' + [Guid]::NewGuid().ToString('N')
        $record1 = New-UsageLine $at 'reader-resp-1' 'reader-thread' 100 20 30 2
        $record2 = New-UsageLine $at.AddMinutes(1) 'reader-resp-2' 'reader-thread' 200 50 40 3
        $record3 = New-UsageLine $at.AddMinutes(2) 'reader-resp-3' 'reader-thread' 300 70 50 4
        $multiPath = Join-Path $readerRoot 'oversized-multi.jsonl'
        Write-Utf8 $multiPath (($marker + ('x' * 1100)) + "`n" + $record1 + "`n" + $record2 + "`n")
        $multiLength = ([IO.FileInfo]$multiPath).Length
        $rec = @{ size=[long]0; offset=[long]0; discardingLine=$false }
        $budget = @{ Remaining=[long]1000 }
        $first = Read-OrchCodexUsageAppend $multiPath $rec $budget
        Check 'reader first pass discards exactly the bounded private chunk' ($first.DroppedLine -and -not $first.Reset -and $first.Bytes -eq 1000 -and $rec.offset -eq 1000 -and @($first.Lines).Count -eq 0)
        $budget.Remaining = 1000
        $second = Read-OrchCodexUsageAppend $multiPath $rec $budget
        $secondLines = @($second.Lines)
        Check 'reader resumes after the first terminating LF and parses every complete record in the same chunk' ($second.DroppedLine -and $secondLines.Count -eq 2 -and $rec.offset -eq $multiLength)
        Check 'reader returns the complete records in order' ($secondLines.Count -eq 2 -and $secondLines[0] -eq $record1 -and $secondLines[1] -eq $record2)
        Check 'reader never exposes discarded private bytes' (-not (($secondLines -join "`n").Contains($marker)))
        $third = Read-OrchCodexUsageAppend $multiPath $rec $budget
        Check 'reader is warm after EOF with an honest cursor' (@($third.Lines).Count -eq 0 -and -not $third.More -and -not $third.DroppedLine -and $rec.offset -eq $multiLength)

        # A third complete record proves the parser did not use the last LF as the
        # pivot: only the first LF ends the discarded line.
        $threePath = Join-Path $readerRoot 'oversized-three.jsonl'
        Write-Utf8 $threePath (($marker + ('y' * 1100)) + "`n" + $record1 + "`n" + $record2 + "`n" + $record3 + "`n")
        $threeLength = ([IO.FileInfo]$threePath).Length
        $rec3 = @{ size=[long]0; offset=[long]0; discardingLine=$false }
        $budget3 = @{ Remaining=[long]1000 }
        $null = Read-OrchCodexUsageAppend $threePath $rec3 $budget3
        $budget3.Remaining = 2000
        $threeSecond = Read-OrchCodexUsageAppend $threePath $rec3 $budget3
        Check 'reader parses more than one valid record after the discard pivot' (@($threeSecond.Lines).Count -eq 3 -and $rec3.offset -eq $threeLength)

        $incompletePath = Join-Path $readerRoot 'oversized-incomplete.jsonl'
        $prefix = ($marker + ('z' * 1100)) + "`n" + $record1 + "`n"
        Write-Utf8 $incompletePath ($prefix + $record2)
        $incompleteLength = ([IO.FileInfo]$incompletePath).Length
        $rec4 = @{ size=[long]0; offset=[long]0; discardingLine=$false }
        $budget4 = @{ Remaining=[long]1000 }
        $null = Read-OrchCodexUsageAppend $incompletePath $rec4 $budget4
        $budget4.Remaining = 1000
        $incomplete = Read-OrchCodexUsageAppend $incompletePath $rec4 $budget4
        $record2Start = [Text.Encoding]::UTF8.GetByteCount($prefix)
        Check 'incomplete valid trailing line is left unadvanced until its newline' (@($incomplete.Lines).Count -eq 1 -and @($incomplete.Lines)[0] -eq $record1 -and $rec4.offset -eq $record2Start -and $incomplete.More -and $rec4.offset -lt $incompleteLength)
        Append-Utf8 $incompletePath "`n"
        $budget4.Remaining = 1000
        $completed = Read-OrchCodexUsageAppend $incompletePath $rec4 $budget4
        Check 'the incomplete line is parsed once its newline arrives' (@($completed.Lines).Count -eq 1 -and @($completed.Lines)[0] -eq $record2 -and $rec4.offset -eq ([IO.FileInfo]$incompletePath).Length -and -not $completed.More)

        $eofPath = Join-Path $readerRoot 'oversized-eof.jsonl'
        Write-Utf8 $eofPath ($marker + ('q' * 1200))
        $rec5 = @{ size=[long]0; offset=[long]0; discardingLine=$false }
        $budget5 = @{ Remaining=[long]1000 }
        $eofFirst = Read-OrchCodexUsageAppend $eofPath $rec5 $budget5
        $budget5.Remaining = 1000
        $eofSecond = Read-OrchCodexUsageAppend $eofPath $rec5 $budget5
        $budget5.Remaining = 1000
        $eofThird = Read-OrchCodexUsageAppend $eofPath $rec5 $budget5
        $eofLength = ([IO.FileInfo]$eofPath).Length
        Check 'discard that ends at EOF reports an honest offset and More flag' ($eofFirst.More -and $eofSecond.DroppedLine -and -not $eofSecond.More -and $rec5.offset -eq $eofLength -and @($eofSecond.Lines).Count -eq 0 -and @($eofThird.Lines).Count -eq 0 -and -not $eofThird.More)

        $residualPath = Join-Path $readerRoot 'residual-normal.jsonl'
        $residualLine = New-UsageLine $at 'residual-normal' 'residual-thread' 100 20 30 2
        Write-Utf8 $residualPath ($residualLine + "`n")
        $residualLength = ([IO.FileInfo]$residualPath).Length
        $rec6 = @{ size=[long]0; offset=[long]0; discardingLine=$false }
        $budget6 = @{ Remaining=[long]8; MaxLineBytes=[long]1000 }
        $residualFirst = Read-OrchCodexUsageAppend $residualPath $rec6 $budget6
        Check 'a residual pass budget does not mark a normal line as oversized' ($residualFirst.Bytes -eq 8 -and -not $residualFirst.DroppedLine -and -not $rec6.discardingLine -and $rec6.offset -eq 0 -and @($residualFirst.Lines).Count -eq 0 -and $residualFirst.More)
        $budget6.Remaining = 1000
        $residualSecond = Read-OrchCodexUsageAppend $residualPath $rec6 $budget6
        Check 'a refreshed budget reads the normal line once' (@($residualSecond.Lines).Count -eq 1 -and @($residualSecond.Lines)[0] -eq $residualLine -and $rec6.offset -eq $residualLength -and -not $residualSecond.DroppedLine -and -not $residualSecond.More)
    }
}

if ($Case -eq 'all' -or $Case -eq 'collector') {
    Invoke-Case 'collector end-to-end' {
        $root = Join-Path $runRoot 'collector'; $sessions = Join-Path $root 'sessions'
        Set-FakeSessions $sessions
        $roots = @(Get-OrchCodexUsageSessionRoots $root)
        Check 'collector uses only the fake sessions root' ($roots.Count -eq 1 -and [IO.Path]::GetFullPath($roots[0]) -eq [IO.Path]::GetFullPath($sessions))
        $at = [DateTime]::UtcNow.AddMinutes(-15)
        $marker = 'PRIVATE_REVIEW_COLLECTOR_SENTINEL_' + [Guid]::NewGuid().ToString('N')
        $record1 = New-UsageLine $at 'collector-resp-1' 'collector-thread' 100 20 30 2
        $record2 = New-UsageLine $at.AddMinutes(1) 'collector-resp-2' 'collector-thread' 200 50 40 3
        $path = Join-Path $sessions 'rollout-pivot.jsonl'
        Write-Utf8 $path ((New-MetaLine $at 'collector-thread') + "`n" + ($marker + ('x' * 1100)) + "`n" + $record1 + "`n" + $record2 + "`n")
        $savedBudget = $script:OrchCodexUsageBudgetBytes
        try {
            $script:OrchCodexUsageBudgetBytes = 1000
            $view = $null
            for ($i = 0; $i -lt 20; $i++) {
                $view = Update-OrchCodexUsage -Root $root -NowUtc ([DateTime]::UtcNow)
                if (-not $view.catchingUp) { break }
            }
        } finally { $script:OrchCodexUsageBudgetBytes = $savedBudget }
        $final = Get-OrchCodexUsage -Root $root -NowUtc ([DateTime]::UtcNow)
        $totals = Get-UsageTotal $final
        Check 'oversized private line does not swallow following valid responses' ($totals.total -eq 370 -and $totals.messages -eq 2) "total=$($totals.total) messages=$($totals.messages)"
        $state = [IO.File]::ReadAllText((Join-Path $root 'usage\codex-usage-state.json')) | ConvertFrom-Json
        $sampleProps = @($state.samples.PSObject.Properties)
        Check 'each valid response is counted exactly once' ($sampleProps.Count -eq 2 -and @($sampleProps | Where-Object { $_.Name -like 'response|collector-resp-*' }).Count -eq 2)
        $leaked = @()
        foreach ($file in @(Get-ChildItem (Join-Path $root 'usage') -File)) { if ([IO.File]::ReadAllText($file.FullName).Contains($marker)) { $leaked += $file.Name } }
        Check 'private marker is never persisted to state, cache, or status' ($leaked.Count -eq 0) "leaked=$($leaked -join ',')"
        $fileRec = @($state.files.PSObject.Properties | Where-Object { $_.Name -eq $path })[0].Value
        Check 'collector cursor ends at EOF with no pending discard' ([long]$fileRec.offset -eq ([IO.FileInfo]$path).Length -and -not [bool]$fileRec.discardingLine -and -not $final.catchingUp)
        Check 'the discarded oversized line is reported as partial coverage' ([bool]$final.partial -and $final.notice -match 'partial')
    }
}

if ($Case -eq 'all' -or $Case -eq 'residual') {
    Invoke-Case 'shared budget residual' {
        $root = Join-Path $runRoot 'residual'; $sessions = Join-Path $root 'sessions'
        Set-FakeSessions $sessions
        $roots = @(Get-OrchCodexUsageSessionRoots $root)
        Check 'residual case uses only the fake sessions root' ($roots.Count -eq 1 -and [IO.Path]::GetFullPath($roots[0]) -eq [IO.Path]::GetFullPath($sessions))
        $firstPath = Join-Path $sessions 'rollout-a.jsonl'; $secondPath = Join-Path $sessions 'rollout-b.jsonl'
        Write-Utf8 $firstPath ''; Write-Utf8 $secondPath ''
        $ordered = @(Get-OrchCodexUsageFiles @($sessions))
        Check 'residual fixture has exactly two rollout files' ($ordered.Count -eq 2)
        if ($ordered.Count -eq 2) {
            # The drainer is written to whichever file the collector enumerates first,
            # so the following normal usage line always receives the residual budget.
            $drainPath = $ordered[0].FullName; $usagePath = $ordered[1].FullName
            $marker = 'PRIVATE_REVIEW_RESIDUAL_SENTINEL_' + [Guid]::NewGuid().ToString('N')
            $filler = $marker + ('p' * (991 - $marker.Length))
            Write-Utf8 $drainPath ($filler + "`n")
            $at = [DateTime]::UtcNow.AddMinutes(-10)
            $usageLine = New-UsageLine $at 'residual-resp-1' 'residual-thread' 100 20 30 2
            Write-Utf8 $usagePath ($usageLine + "`n")
            $savedBudget = $script:OrchCodexUsageBudgetBytes
            try {
                $script:OrchCodexUsageBudgetBytes = 1000
                $view = $null
                for ($i = 0; $i -lt 10; $i++) {
                    $view = Update-OrchCodexUsage -Root $root -NowUtc ([DateTime]::UtcNow)
                    if (-not $view.catchingUp) { break }
                }
            } finally { $script:OrchCodexUsageBudgetBytes = $savedBudget }
            $final = Get-OrchCodexUsage -Root $root -NowUtc ([DateTime]::UtcNow)
            $totals = Get-UsageTotal $final
            Check 'a residual shared budget does not lose a normal usage line across files' ($totals.total -eq 130 -and $totals.messages -eq 1 -and -not $final.catchingUp) "total=$($totals.total) messages=$($totals.messages)"
            $leaked = @()
            foreach ($file in @(Get-ChildItem (Join-Path $root 'usage') -File)) { if ([IO.File]::ReadAllText($file.FullName).Contains($marker)) { $leaked += $file.Name } }
            Check 'the residual fixture private filler is never persisted' ($leaked.Count -eq 0) "leaked=$($leaked -join ',')"
        }
    }
}

if ($Case -eq 'all' -or $Case -eq 'state') {
    Invoke-Case 'state publication failure' {
        $root = Join-Path $runRoot 'state'; $sessions = Join-Path $root 'sessions'
        Set-FakeSessions $sessions
        $roots = @(Get-OrchCodexUsageSessionRoots $root)
        Check 'state case uses only the fake sessions root' ($roots.Count -eq 1 -and [IO.Path]::GetFullPath($roots[0]) -eq [IO.Path]::GetFullPath($sessions))
        $now = [DateTime]::UtcNow
        $at = $now.AddMinutes(-20)
        $record1 = New-UsageLine $at 'state-resp-1' 'state-thread' 100 20 30 2
        $path = Join-Path $sessions 'rollout-state.jsonl'
        Write-Utf8 $path ((New-MetaLine $at 'state-thread') + "`n" + $record1 + "`n")
        $initial = Update-OrchCodexUsage -Root $root -NowUtc $now
        Check 'state case starts from a good cache' ($initial.available -and (Get-UsageTotal $initial).total -eq 130)
        $statePath = Join-Path $root 'usage\codex-usage-state.json'
        $cachePath = Join-Path $root 'usage\codex-usage.json'
        $beforeState = [IO.File]::ReadAllBytes($statePath)
        $beforeCache = [IO.File]::ReadAllBytes($cachePath)
        $beforeStateHash = (Get-FileHash $statePath -Algorithm SHA256).Hash
        $beforeCacheHash = (Get-FileHash $cachePath -Algorithm SHA256).Hash
        $beforeRec = @((ConvertFrom-Json ([IO.File]::ReadAllText($statePath))).files.PSObject.Properties | Where-Object { $_.Name -eq $path })[0].Value
        $record2 = New-UsageLine $at.AddMinutes(1) 'state-resp-2' 'state-thread' 40 0 10 1
        Append-Utf8 $path ($record2 + "`n")
        Check 'appended usage would advance the persisted cursor' ([long]$beforeRec.offset -lt ([IO.FileInfo]$path).Length)

        $lock = [IO.File]::Open($statePath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
        $threw = $false; $failedView = $null; $readable = $false
        try {
            $readable = ([IO.File]::ReadAllText($statePath).Length -gt 0)
            try { $failedView = Update-OrchCodexUsage -Root $root -NowUtc $now } catch { $threw = $true }
        } finally { $lock.Dispose() }
        Check 'readable locked state file still allows reads' $readable
        Check 'state replacement failure does not escape the collector' (-not $threw)
        Check 'failed state publication leaves the prior state bytes unchanged' ((Get-FileHash $statePath -Algorithm SHA256).Hash -eq $beforeStateHash -and [Convert]::ToBase64String([IO.File]::ReadAllBytes($statePath)) -eq [Convert]::ToBase64String($beforeState))
        Check 'failed state publication leaves the prior cache bytes unchanged' ((Get-FileHash $cachePath -Algorithm SHA256).Hash -eq $beforeCacheHash -and [Convert]::ToBase64String([IO.File]::ReadAllBytes($cachePath)) -eq [Convert]::ToBase64String($beforeCache))
        Check 'failed publication returns last-good data as stale and partial' ($null -ne $failedView -and [bool]$failedView.stale -and [bool]$failedView.partial)
        Check 'failure notice is generic and bounded' ($null -ne $failedView -and $failedView.notice -eq $genericFailure -and $failedView.notice.Length -lt 200 -and -not $failedView.notice.Contains($root))
        $statusPath = Join-Path $root 'usage\codex-usage-status.json'
        $statusError = ''
        if ([IO.File]::Exists($statusPath)) { $statusError = [string](([IO.File]::ReadAllText($statusPath)) | ConvertFrom-Json).error }
        Check 'failure status is generic and contains no private path' ($statusError -eq $genericFailure -and -not $statusError.Contains($root))
        $afterUnlock = Get-OrchCodexUsage -Root $root -NowUtc $now
        Check 'cached getter flags the persisted failure after unlock' ([bool]$afterUnlock.stale -and [bool]$afterUnlock.partial -and $afterUnlock.notice -eq $genericFailure)

        $recovered = Update-OrchCodexUsage -Root $root -NowUtc $now
        $recoveredTotals = Get-UsageTotal $recovered
        Check 'retry after release recovers the appended usage exactly once' ($recoveredTotals.total -eq 180 -and $recoveredTotals.messages -eq 2 -and $script:OrchCodexUsageBytesRead -gt 0) "total=$($recoveredTotals.total) messages=$($recoveredTotals.messages) bytes=$($script:OrchCodexUsageBytesRead)"
        $recoveredState = [IO.File]::ReadAllText($statePath) | ConvertFrom-Json
        Check 'recovered state has one sample per response' (@($recoveredState.samples.PSObject.Properties).Count -eq 2)
        $warm = Update-OrchCodexUsage -Root $root -NowUtc $now
        $warmTotals = Get-UsageTotal $warm
        Check 'warm refresh after recovery reads zero bytes and does not double count' ($script:OrchCodexUsageBytesRead -eq 0 -and $warmTotals.total -eq 180 -and $warmTotals.messages -eq 2) "bytes=$($script:OrchCodexUsageBytesRead) total=$($warmTotals.total)"
        $cleared = Get-OrchCodexUsage -Root $root -NowUtc $now
        Check 'successful retry clears stale and partial failure flags' (-not [bool]$cleared.stale -and -not [bool]$cleared.partial)
    }
}

if ($Case -eq 'all' -or $Case -eq 'keepup') {
    Invoke-Case 'fair streaming backlog' {
        $root=Join-Path $runRoot 'keepup'; $sessions=Join-Path $root 'sessions'; Set-FakeSessions $sessions
        $at=[DateTime]::UtcNow.AddMinutes(-5); $savedBudget=$script:OrchCodexUsageBudgetBytes; $savedSlice=$script:OrchCodexUsageFileSliceBytes
        $script:OrchCodexUsageBudgetBytes=131072; $script:OrchCodexUsageFileSliceBytes=65536
        $paths=@(); $noise=('n' * 500) + "`n"
        for ($i=0; $i -lt 6; $i++) {
            $path=Join-Path $sessions ('rollout-quiet-{0}.jsonl' -f $i); $paths+=,$path
            $thread=if ($i -eq 0) { 'keepup-thread-线程' } else { 'keepup-thread-' + $i }
            $response=New-UsageLine $at ('keepup-resp-' + $i) $thread 100 20 30 2
            $content=$response + "`n" + ($noise * 350)
            Write-Utf8 $path $content
            [IO.File]::SetLastWriteTimeUtc($path,$at.AddDays(-30))
        }
        try {
            $progress=@()
            for ($pass=0; $pass -lt 12; $pass++) {
                $view=Update-OrchCodexUsage -Root $root -NowUtc ([DateTime]::UtcNow)
                $state=Get-OrchCodexUsageState $root
                $progress+=,[pscustomobject]@{ pass=$pass; bytes=$script:OrchCodexUsageBytesRead; pending=$view.pendingFiles; backlog=$view.backlogBytes; offsets=@($state.files.Values | ForEach-Object { [long]$_.offset }) }
                Check "keepup pass $pass stays within byte budget" ($script:OrchCodexUsageBytesRead -le 131072 -and $view.bytesRead -eq $script:OrchCodexUsageBytesRead)
                if (-not $view.catchingUp) { break }
            }
            $allAdvanced=$true; foreach ($p in $paths) { if (-not $state.files.ContainsKey($p) -or [long]$state.files[$p].offset -le 0) { $allAdvanced=$false } }
            Check 'frozen-mtime quiet files all receive a bounded early slice' ($allAdvanced -and $progress.Count -ge 3 -and $progress[0].backlog -gt 0)
            $before=Get-UsageTotal $view
            Check 'sustained backlog reaches all six quiet rollout records' ($before.messages -eq 6 -and $before.total -eq 780) "messages=$($before.messages) total=$($before.total)"
            $duplicate=New-UsageLine $at 'keepup-resp-0' 'keepup-thread-线程' 100 20 30 2
            Append-Utf8 $paths[0] ($duplicate + "`n")
            for ($i=0; $i -lt 8; $i++) { $appended=Update-OrchCodexUsage -Root $root -NowUtc ([DateTime]::UtcNow); $appendedState=Get-OrchCodexUsageState $root; if ([long]$appendedState.files[$paths[0]].offset -ge ([IO.FileInfo]$paths[0]).Length) { break } }
            $after=Get-UsageTotal $appended
            Check 'append after EOF replays safely with response-ID dedupe' ($after.total -eq $before.total -and $after.messages -eq $before.messages)
        } finally { $script:OrchCodexUsageBudgetBytes=$savedBudget; $script:OrchCodexUsageFileSliceBytes=$savedSlice }
    }
    Invoke-Case 'bounded sample state sizing' {
        $samples=@{}; $threads=@{}
        for ($i=0; $i -lt 150000; $i++) { $thread=('thread-{0:D8}-abcdefghijklmno' -f $i); $response=('resp-{0:D12}-abcdefghijklmnopqrstuv' -f $i); $samples[('response|' + $response)]=[pscustomobject]@{thread=$thread;utc='2026-11-14T00:00:00.0000000Z';kind='response';responseId=$response;input=[long]1000;cached=[long]200;cacheWrite=[long]0;output=[long]50;thinking=[long]5}; $threads[$thread]=$true }
        $state=[ordered]@{version=1;files=@{};samples=$samples;responseThreads=$threads;nextPath='';updatedUtc='2026-11-14T00:00:00Z';catchUp=$false;partial=$false;limitReached=$false}
        $json=ConvertTo-Json -InputObject $state -Depth 12 -Compress
        $bytes=(New-Object Text.UTF8Encoding($false)).GetByteCount($json)
        Write-Host "150k varied sample state bytes=$bytes"
        Check '150k-entry state remains under tested 64 MiB cap' ($samples.Count -eq 150000 -and $bytes -lt (64MB)) "bytes=$bytes"
    }
    Invoke-Case 'large irrelevant line throughput' {
        $path=Join-Path $runRoot 'noise-40m.jsonl'; $fs=[IO.File]::Open($path,[IO.FileMode]::Create,[IO.FileAccess]::Write,[IO.FileShare]::Read); $block=[Text.Encoding]::ASCII.GetBytes('x' * (5MB))
        try { for ($i=0; $i -lt 8; $i++) { $fs.Write($block,0,$block.Length); $fs.WriteByte(10) } } finally { $fs.Dispose() }
        $watch=[Diagnostics.Stopwatch]::StartNew(); $scan=[OrchCodexUsage.Scanner]::Read($path,0,([IO.FileInfo]$path).Length,(32MB),$false); $watch.Stop(); $mbps=[Math]::Round(($scan.Bytes/1MB)/[Math]::Max($watch.Elapsed.TotalSeconds,0.001),1)
        Write-Host "scanner 40MiB irrelevant-line throughput=${mbps}MiB/s"
        Check '32 MiB-bounded scanner skips large irrelevant lines without decoding' ($scan.Bytes -eq ([IO.FileInfo]$path).Length -and @($scan.Lines).Count -eq 0 -and -not $scan.DroppedLine)
    }
    Invoke-Case 'large relevant line compatibility' {
        $root=Join-Path $runRoot 'large-line'; $sessions=Join-Path $root 'sessions'; Set-FakeSessions $sessions
        $at=[DateTime]::UtcNow.AddMinutes(-2); $base=New-UsageLine $at 'large-line-response' 'large-line-thread' 100 20 30 2
        $line=$base.Substring(0,$base.Length-1) + ',"padding":"' + ('p' * (9MB)) + '"}'
        $path=Join-Path $sessions 'rollout-large-line.jsonl'; Write-Utf8 $path ($line + "`n")
        $view=Update-OrchCodexUsage -Root $root -NowUtc ([DateTime]::UtcNow); $total=Get-UsageTotal $view
        Check 'multi-megabyte usage line remains parseable and is not marked partial' ($total.total -eq 130 -and $total.messages -eq 1 -and -not $view.partial) "total=$($total.total) partial=$($view.partial)"
    }
    Invoke-Case 'refresh mutex contention' {
        $root=Join-Path $runRoot 'mutex'; $sessions=Join-Path $root 'sessions'; Set-FakeSessions $sessions
        $at=[DateTime]::UtcNow.AddMinutes(-2); $path=Join-Path $sessions 'rollout-mutex.jsonl'; Write-Utf8 $path ((New-UsageLine $at 'mutex-response' 'mutex-thread' 100 20 30 2) + "`n")
        $null=Update-OrchCodexUsage -Root $root -NowUtc ([DateTime]::UtcNow)
        $cache=Join-Path $root 'usage\codex-usage.json'; $before=[Convert]::ToBase64String([IO.File]::ReadAllBytes($cache))
        $canonical=[IO.Path]::GetFullPath($root).TrimEnd('\').ToLowerInvariant(); $sha=[Security.Cryptography.SHA256]::Create(); try { $hash=[Convert]::ToBase64String($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($canonical))).TrimEnd('=').Replace('/','_').Replace('+','-') } finally { $sha.Dispose() }
        $name='Local\OrchCodexUsage_' + $hash; $ready=Join-Path $runRoot 'mutex-held.txt'
        $scriptText="`$m=New-Object Threading.Mutex(`$false,'$name'); `$null=`$m.WaitOne(); [IO.File]::WriteAllText('$ready','held'); Start-Sleep -Seconds 3; `$m.ReleaseMutex(); `$m.Dispose()"
        $encoded=[Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($scriptText)); $proc=Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -WindowStyle Hidden -PassThru -ArgumentList @('-NoProfile','-EncodedCommand',$encoded)
        $deadline=[DateTime]::UtcNow.AddSeconds(8); while (-not [IO.File]::Exists($ready) -and -not $proc.HasExited -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 50 }
        if (-not [IO.File]::Exists($ready)) { throw 'test mutex holder did not acquire the isolated mutex' }
        $contended=Update-OrchCodexUsage -Root $root -NowUtc ([DateTime]::UtcNow); $after=[Convert]::ToBase64String([IO.File]::ReadAllBytes($cache))
        $proc.WaitForExit(10000) | Out-Null
        Check 'contending refresh returns cache without advancing published asOf bytes' ($before -eq $after -and $contended.available -and $contended.asOfUtc -eq (Get-OrchCodexUsage -Root $root).asOfUtc) "unchanged=$($before -eq $after) available=$($contended.available) childExit=$($proc.ExitCode)"
    }
}

Write-Host ("review-fix checks={0} failures={1}" -f $script:Checks, $script:Failures.Count)
if ($script:Failures.Count -gt 0) {
    Write-Host 'review-fix failures:'
    foreach ($failure in $script:Failures) { Write-Host $failure }
    exit 1
}
Write-Host 'Codex usage review-fix checks passed.'
exit 0
