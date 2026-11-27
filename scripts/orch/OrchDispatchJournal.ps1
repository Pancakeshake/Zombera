# OrchDispatchJournal.ps1 - durable prelaunch intent, serialized dispatch claim and an
# append-only per-job journal. A provider is started only after a flushed "dispatching"
# event. A crash after that boundary is outcome-unknown; this module never relaunches it.
# Windows PowerShell 5.1 only. No process is stopped here.

$script:OrchDispatchJobPattern = '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$'
$script:OrchDispatchStates = @('prepared', 'dispatching', 'running', 'completed', 'failed', 'interrupted', 'unknown', 'not-started')
$script:OrchDispatchMaxRecordBytes = 65536
$script:OrchDispatchMaxFileBytes = 1048576

function Get-OrchDispatchUtc {
    return [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function Test-OrchDispatchJobId {
    param([string] $JobId)
    return (-not [string]::IsNullOrWhiteSpace($JobId) -and $JobId -match $script:OrchDispatchJobPattern)
}

# Same shape as the chat-send nonce guard: the path and every existing component must
# stay under the root and must not be a reparse point.
function Test-OrchDispatchSafePath {
    param([string] $Root, [string] $Path)
    if ([string]::IsNullOrWhiteSpace($Root) -or [string]::IsNullOrWhiteSpace($Path)) { return $false }
    try { $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\'); $full = [IO.Path]::GetFullPath($Path) } catch { return $false }
    if (-not ($full.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase) -or
        $full.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase))) { return $false }
    $cursor = $rootFull
    while (-not [string]::IsNullOrWhiteSpace($cursor)) {
        if ([IO.Directory]::Exists($cursor)) {
            try { if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false } }
            catch { return $false }
        }
        $parent = [IO.Directory]::GetParent($cursor)
        if ($null -eq $parent -or [string]::Equals($parent.FullName, $cursor, [StringComparison]::OrdinalIgnoreCase)) { break }
        $cursor = $parent.FullName
    }
    if ($full.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    $cursor = $rootFull
    foreach ($part in @($full.Substring($rootFull.Length).TrimStart('\').Split('\'))) {
        if ([string]::IsNullOrWhiteSpace($part)) { continue }
        $cursor = Join-Path $cursor $part
        if ([IO.File]::Exists($cursor) -or [IO.Directory]::Exists($cursor)) {
            try { if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false } }
            catch { return $false }
        }
    }
    return $true
}

function Get-OrchDispatchJobsRoot {
    param([string] $Root)
    return (Join-Path $Root 'usage\dispatch-jobs')
}

function Get-OrchDispatchJobPath {
    param([string] $Root, [string] $JobId, [switch] $Create)
    if (-not (Test-OrchDispatchJobId $JobId)) { Throw-Orch 3 'dispatch: invalid job id' }
    $base = Get-OrchDispatchJobsRoot $Root
    if (-not (Test-OrchDispatchSafePath $Root $base)) { Throw-Orch 3 'dispatch: journal path is unsafe' }
    if ($Create -and -not [IO.Directory]::Exists($base)) { $null = [IO.Directory]::CreateDirectory($base) }
    $path = Join-Path $base ($JobId + '.jsonl')
    if (-not (Test-OrchDispatchSafePath $Root $path)) { Throw-Orch 3 'dispatch: journal record path is unsafe' }
    return $path
}

function Get-OrchDispatchTextHash {
    param([string] $Text)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes([string]$Text)) }
    finally { $sha.Dispose() }
    return ([BitConverter]::ToString($hash)).Replace('-', '').ToLowerInvariant()
}

# Deterministic intent binding. Same stable job id with a different hash is a conflict.
function Get-OrchDispatchIntentHash {
    param($Intent)
    if ($null -eq $Intent) { Throw-Orch 3 'dispatch: an intent is required' }
    $json = ConvertTo-Json -InputObject $Intent -Depth 8 -Compress
    return (Get-OrchDispatchTextHash $json)
}

function Enter-OrchDispatchJobMutex {
    param([string] $JobId)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $key = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($JobId.ToLowerInvariant())))).Replace('-', '') }
    finally { $sha.Dispose() }
    $mutex = New-Object System.Threading.Mutex($false, ('Global\OrchDispatchJob_' + $key))
    try { $got = $mutex.WaitOne(15000) } catch [System.Threading.AbandonedMutexException] { $got = $true }
    if (-not $got) { $mutex.Dispose(); Throw-Orch 4 'dispatch: another caller holds this job claim' }
    return $mutex
}

function Exit-OrchDispatchJobMutex {
    param($Mutex)
    if ($null -eq $Mutex) { return }
    try { $null = $Mutex.ReleaseMutex() } catch { }
    try { $Mutex.Dispose() } catch { }
}

function New-OrchDispatchConflict {
    param([string] $JobId)
    $ex = New-Object System.Exception('dispatch_job_conflict')
    $ex.Data['OrchExit'] = 4
    $ex.Data['OrchHttpStatus'] = 409
    $ex.Data['OrchErrorCode'] = 'dispatch_job_conflict'
    $ex.Data['JobId'] = $JobId
    throw $ex
}

function New-OrchDispatchNeverStartedError {
    param([string] $Message)
    $ex = New-Object System.Exception($Message)
    $ex.Data['OrchDispatchNeverStarted'] = $true
    throw $ex
}

function Test-OrchDispatchNeverStartedError {
    param($ErrorRecord)
    try { return [bool]$ErrorRecord.Exception.Data['OrchDispatchNeverStarted'] } catch { return $false }
}

# A journal is usable only when every non-empty line is a complete, bounded record with a
# valid job id and state. A truncated or malformed line fails closed: callers must not
# infer "nothing was launched" from unreadable evidence.
function Read-OrchDispatchJournal {
    param([string] $Root, [string] $JobId)
    $result = [pscustomobject]@{ Exists=$false; Corrupt=$false; State=''; Record=$null; Events=@(); Reason='' }
    $path = Get-OrchDispatchJobPath $Root $JobId
    if (-not [IO.File]::Exists($path)) { return $result }
    $result.Exists = $true
    try {
        if (-not (Test-OrchDispatchSafePath $Root $path)) { $result.Corrupt = $true; $result.Reason = 'unsafe journal path'; return $result }
        $length = [long](Get-Item -LiteralPath $path -Force).Length
        if ($length -gt $script:OrchDispatchMaxFileBytes) { $result.Corrupt = $true; $result.Reason = 'journal is oversized'; return $result }
        $events = @()
        foreach ($line in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            if ([Text.Encoding]::UTF8.GetByteCount($line) -gt $script:OrchDispatchMaxRecordBytes) {
                $result.Corrupt = $true; $result.Reason = 'journal record is oversized'; return $result
            }
            $record = $null
            try { $record = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { $record = $null }
            if ($null -eq $record -or [string]$record.jobId -cne $JobId -or
                [string]$record.state -notin $script:OrchDispatchStates -or
                [string]::IsNullOrWhiteSpace([string]$record.intentHash) -or
                [string]::IsNullOrWhiteSpace([string]$record.eventId)) {
                $result.Corrupt = $true; $result.Reason = 'journal record is malformed'; return $result
            }
            $events += $record
        }
        if ($events.Count -eq 0) { $result.Corrupt = $true; $result.Reason = 'journal has no readable record'; return $result }
        $result.Events = @($events)
        $result.Record = $events[$events.Count - 1]
        $result.State = [string]$result.Record.state
        return $result
    } catch { $result.Corrupt = $true; $result.Reason = 'journal could not be read'; return $result }
}

function Write-OrchDispatchJournalEvent {
    param([string] $Root, [string] $JobId, $Record)
    $path = Get-OrchDispatchJobPath $Root $JobId -Create
    if (-not (Test-OrchDispatchSafePath $Root $path)) { Throw-Orch 3 'dispatch: journal record path is unsafe' }
    if ($null -eq $Record.PSObject.Properties['eventId'] -or [string]::IsNullOrWhiteSpace([string]$Record.eventId)) {
        $Record['eventId'] = [guid]::NewGuid().ToString('N')
    }
    $json = ConvertTo-Json -InputObject $Record -Depth 8 -Compress
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($json + "`n")
    if ($bytes.Length -gt $script:OrchDispatchMaxRecordBytes) { Throw-Orch 3 'dispatch: journal record is oversized' }
    $fs = New-Object IO.FileStream($path, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $fs.Write($bytes, 0, $bytes.Length); $fs.Flush($true) } finally { $fs.Dispose() }
    return $Record
}

function New-OrchDispatchEvent {
    param([string] $JobId, [string] $State, [string] $Kind, [string] $Name,
        [string] $IntentHash, [string] $RequestId = '', [string] $MessageId = '', [string] $Provider = '', [int] $Seq = 0)
    return [ordered]@{
        version = 1; jobId = $JobId; seq = $Seq; state = $State; kind = $Kind; name = $Name
        intentHash = $IntentHash; requestId = $RequestId; messageId = $MessageId; provider = $Provider
        createdUtc = (Get-OrchDispatchUtc); eventId = [guid]::NewGuid().ToString('N')
    }
}

function Add-OrchDispatchEvent {
    param([string] $Root, $Journal, [string] $State, [string] $Kind, [string] $Name,
        [string] $IntentHash, [string] $RequestId = '', [string] $MessageId = '', [string] $Provider = '', $Extra = $null)
    $seq = 0
    if ($null -ne $Journal -and $Journal.Exists -and $null -ne $Journal.Record) { $seq = [int]$Journal.Record.seq }
    $record = New-OrchDispatchEvent $Journal.Record.jobId $State $Kind $Name $IntentHash $RequestId $MessageId $Provider ($seq + 1)
    if ($Extra -is [System.Collections.IDictionary]) { foreach ($key in @($Extra.Keys)) { $record[[string]$key] = $Extra[$key] } }
    return (Write-OrchDispatchJournalEvent -Root $Root -JobId $Journal.Record.jobId -Record $record)
}

function Get-OrchDispatchJobStatus {
    param([string] $Root, [string] $JobId)
    $journal = Read-OrchDispatchJournal $Root $JobId
    return [pscustomobject]@{
        exists = [bool]$journal.Exists; corrupt = [bool]$journal.Corrupt; state = [string]$journal.State
        record = $journal.Record; reason = [string]$journal.Reason
    }
}

function Get-OrchDispatchPendingRecord {
    param([string] $Root, [string] $Name, [string] $MessageId)
    if ([string]::IsNullOrWhiteSpace($Name) -or [string]::IsNullOrWhiteSpace($MessageId)) { return $null }
    if (-not (Test-Path function:Read-OrchThreadPending)) { . (Join-Path $PSScriptRoot 'OrchThreadsTurns.ps1') }
    try {
        $path = Join-Path (Get-OrchThreadDir $Root $Name) ('.pending-' + $MessageId + '.json')
        if (-not [IO.File]::Exists($path) -or -not (Test-OrchDispatchSafePath $Root $path)) { return $null }
        return (Read-OrchThreadPending $path)
    } catch { return $null }
}

# Read-only replay precheck used BEFORE current policy, availability or hold decisions.
# 'none'/'prepared'/'not-started' may continue; every other state is returned frozen.
# A same-id request with a different original intent throws the tagged 409 conflict.
function Get-OrchDispatchReplayStatus {
    param([string] $Root, [string] $JobId, [string] $IntentHash, [string] $Name = '', [string] $MessageId = '')
    $journal = Read-OrchDispatchJournal $Root $JobId
    if ($journal.Corrupt) { return 'invalid' }
    if (-not $journal.Exists) {
        if ($null -ne (Get-OrchDispatchPendingRecord -Root $Root -Name $Name -MessageId $MessageId)) { return 'legacy-pending' }
        return 'none'
    }
    if ([string]$journal.Record.intentHash -cne $IntentHash) { New-OrchDispatchConflict $JobId }
    return [string]$journal.State
}

# Collector-owned terminal/outcome annotation. It never launches and never rewrites an
# earlier event. A late completion may move unknown/interrupted forward to completed/failed.
function Set-OrchDispatchOutcome {
    param([string] $Root, [string] $JobId, [string] $State, [string] $Reason = '')
    if (-not (Test-OrchDispatchJobId $JobId)) { return $false }
    $mutex = $null
    try {
        $mutex = Enter-OrchDispatchJobMutex $JobId
        $journal = Read-OrchDispatchJournal $Root $JobId
        if (-not $journal.Exists -or $journal.Corrupt -or $null -eq $journal.Record) { return $false }
        $current = [string]$journal.Record.state
        if ($current -ceq $State) { return $false }
        $allowed = @{
            'prepared' = @('dispatching','not-started','interrupted','unknown')
            'not-started' = @('dispatching','interrupted','unknown')
            'dispatching' = @('running','not-started','unknown','interrupted','completed','failed')
            'running' = @('completed','failed','interrupted','unknown')
            'unknown' = @('completed','failed','interrupted')
            'interrupted' = @('completed','failed')
        }
        if (-not $allowed.ContainsKey($current) -or @($allowed[$current]) -notcontains $State) { return $false }
        $extra = [ordered]@{ reason = [string]$Reason }
        $null = Add-OrchDispatchEvent -Root $Root -Journal $journal -State $State -Kind ([string]$journal.Record.kind) `
            -Name ([string]$journal.Record.name) -IntentHash ([string]$journal.Record.intentHash) `
            -RequestId ([string]$journal.Record.requestId) -MessageId ([string]$journal.Record.messageId) `
            -Provider ([string]$journal.Record.provider) -Extra $extra
        return $true
    } catch { return $false } finally { Exit-OrchDispatchJobMutex $mutex }
}

# Lab-only deterministic fault point. The switch is read from the environment and is
# honoured only under a lab test-state root, never from request JSON or live state.
function Invoke-OrchReliabilityFaultPoint {
    param([string] $Root, [string] $Point, [string] $JobId = '')
    $wanted = [string]$env:ORCH_TEST_RELIABILITY_FAULT
    if ([string]::IsNullOrWhiteSpace($wanted) -or $wanted -cne $Point) { return }
    if (-not (Test-Path function:Test-OrchUnderTestState)) { return }
    if (-not (Test-OrchUnderTestState $Root)) { return }
    $mode = [string]$env:ORCH_TEST_RELIABILITY_FAULT_MODE
    if ($mode -eq 'throw') { throw ('reliability fault: ' + $Point) }
    [Environment]::Exit(97)
}

function Write-OrchDispatchPendingState {
    param([string] $Root, [string] $Name, $Pending, [string] $State, [string] $JobId, [string] $IntentHash)
    if ($null -eq $Pending) { return }
    $Pending['state'] = $State
    $Pending['stateUtc'] = (Get-OrchDispatchUtc)
    $Pending['jobId'] = $JobId
    $Pending['intentHash'] = $IntentHash
    if (-not (Test-Path function:Write-OrchThreadPending)) {
        . (Join-Path $PSScriptRoot 'OrchThreadsTurns.ps1')
    }
    $null = Write-OrchThreadPending -Root $Root -Name $Name -Record $Pending
}

function Merge-OrchDispatchLaunchIntoPending {
    param($Pending, $Launch, [string] $State)
    if ($null -eq $Pending) { return $Pending }
    if ($null -ne $Launch) {
        foreach ($key in @('pid','stdoutPath','stderrPath','startedUtc','runDir','final','startedLowerBoundUtc',
            'processCreationUtc','processStartTicks','processExpectedPath','processMarker')) {
            if ($null -ne $Launch.PSObject.Properties[$key]) { $Pending[$key] = $Launch.$key }
        }
    }
    $Pending['state'] = $State
    $Pending['stateUtc'] = (Get-OrchDispatchUtc)
    return $Pending
}

# The single dispatch gate used by every async worker/orchestrator route.
# Returns Allowed=true only when the caller actually started the provider. Replay states
# are returned without invoking Launch. A corrupt journal fails closed.
function Invoke-OrchThreadClaimedDispatch {
    param([string] $Root, [string] $JobId, [string] $Kind, [string] $Name,
        [string] $RequestId = '', [string] $MessageId = '', [string] $Provider = '',
        $Intent = $null, [scriptblock] $Launch = $null, $Pending = $null,
        [ValidateSet('async','sync')][string] $Completion = 'async', [switch] $RemovePendingOnTerminal)
    if (-not (Test-OrchDispatchJobId $JobId)) { Throw-Orch 3 'dispatch: invalid job id' }
    if ($null -eq $Launch) { Throw-Orch 3 'dispatch: a launch action is required' }
    $intentHash = Get-OrchDispatchIntentHash $Intent
    $messageId = if ([string]::IsNullOrWhiteSpace($MessageId)) { $JobId } else { $MessageId }
    $mutex = $null
    $outcome = [pscustomobject]@{ Allowed=$false; State=''; Replay=$false; Result=$null; Record=$null; Reason=''; JobId=$JobId }
    try {
        Invoke-OrchReliabilityFaultPoint $Root 'before-intent' $JobId
        $mutex = Enter-OrchDispatchJobMutex $JobId
        $journal = Read-OrchDispatchJournal $Root $JobId
        if ($journal.Corrupt) {
            $outcome.State = 'invalid'; $outcome.Reason = 'dispatch journal is unreadable; not launching'
            return $outcome
        }
        # Pre-change pending records were written only after a provider launch, so a
        # legacy pending without a journal is proof that a launch may already exist.
        if (-not $journal.Exists -and $null -ne $Pending -and -not [string]::IsNullOrWhiteSpace($messageId) -and
            (Test-Path function:Get-OrchThreadDir)) {
            try {
                $legacyPath = Join-Path (Get-OrchThreadDir $Root $Name) ('.pending-' + $messageId + '.json')
                if ([IO.File]::Exists($legacyPath) -and (Test-OrchDispatchSafePath $Root $legacyPath)) {
                    $outcome.State = 'unknown'; $outcome.Replay = $true
                    $outcome.Reason = 'legacy pending evidence exists without a durable dispatch claim; refusing to relaunch'
                    return $outcome
                }
            } catch { }
        }
        if ($journal.Exists) {
            if ([string]$journal.Record.intentHash -cne $intentHash) { New-OrchDispatchConflict $JobId }
            $state = [string]$journal.Record.state
            if ($state -notin @('prepared', 'not-started')) {
                $outcome.State = $state; $outcome.Replay = $true; $outcome.Record = $journal.Record
                if ($state -eq 'dispatching') {
                    $null = Add-OrchDispatchEvent -Root $Root -Journal $journal -State 'unknown' -Kind $Kind -Name $Name `
                        -IntentHash $intentHash -RequestId $RequestId -MessageId $messageId -Provider $Provider `
                        -Extra ([ordered]@{ reason = 'dispatch claim had no verified provider identity after interruption' })
                    $outcome.State = 'unknown'
                }
                $outcome.Reason = 'the job id is already recorded in state ' + $outcome.State
                return $outcome
            }
        } else {
            $journal = [pscustomobject]@{ Exists=$true; Corrupt=$false; State='prepared'; Record=[pscustomobject]@{ jobId=$JobId; seq=0 }; Events=@() }
            $prepared = New-OrchDispatchEvent $JobId 'prepared' $Kind $Name $intentHash $RequestId $messageId $Provider 1
            $null = Write-OrchDispatchJournalEvent -Root $Root -JobId $JobId -Record $prepared
            $journal.Record = $prepared
            $journal.State = 'prepared'
        }
        # prepared or not-started is provably never dispatched: all provider starts happen
        # strictly after the flushed dispatching event below.
        Write-OrchDispatchPendingState -Root $Root -Name $Name -Pending $Pending -State 'prepared' -JobId $JobId -IntentHash $intentHash
        Invoke-OrchReliabilityFaultPoint $Root 'after-intent' $JobId
        $claim = Add-OrchDispatchEvent -Root $Root -Journal $journal -State 'dispatching' -Kind $Kind -Name $Name `
            -IntentHash $intentHash -RequestId $RequestId -MessageId $messageId -Provider $Provider
        Write-OrchDispatchPendingState -Root $Root -Name $Name -Pending $Pending -State 'dispatching' -JobId $JobId -IntentHash $intentHash
        Invoke-OrchReliabilityFaultPoint $Root 'after-claim' $JobId
        if ($Completion -eq 'sync') { Exit-OrchDispatchJobMutex $mutex; $mutex = $null }
        $launchResult = $null
        $launchError = $null
        try { $launchResult = & $Launch } catch { $launchError = $_ }
        Invoke-OrchReliabilityFaultPoint $Root 'after-provider' $JobId
        if ($null -eq $mutex) { $mutex = Enter-OrchDispatchJobMutex $JobId }
        if ($null -ne $launchError) {
            $neverStarted = Test-OrchDispatchNeverStartedError $launchError
            $state = if ($neverStarted) { 'not-started' } else { 'unknown' }
            $reason = if ($neverStarted) { 'the launcher refused before starting a provider' } else { 'provider start outcome is unknown' }
            $journal = Read-OrchDispatchJournal $Root $JobId
            if ($journal.Exists -and -not $journal.Corrupt) {
                $null = Add-OrchDispatchEvent -Root $Root -Journal $journal -State $state -Kind $Kind -Name $Name `
                    -IntentHash $intentHash -RequestId $RequestId -MessageId $messageId -Provider $Provider `
                    -Extra ([ordered]@{ reason = $reason })
            }
            Write-OrchDispatchPendingState -Root $Root -Name $Name -Pending $Pending -State $state -JobId $JobId -IntentHash $intentHash
            $outcome.State = $state; $outcome.Reason = $reason
            Invoke-OrchReliabilityFaultPoint $Root 'after-pending' $JobId
            return $outcome
        }
        $state = 'running'
        if ($Completion -eq 'sync') {
            $ok = ($null -ne $launchResult -and $null -ne $launchResult.PSObject.Properties['ok'] -and [bool]$launchResult.ok)
            $state = if ($ok) { 'completed' } else { 'failed' }
        }
        $journal = Read-OrchDispatchJournal $Root $JobId
        if ($journal.Exists -and -not $journal.Corrupt) {
            $extra = [ordered]@{}
            if ($null -ne $launchResult) {
                foreach ($key in @('pid','processCreationUtc','processStartTicks','processExpectedPath','processMarker','startedLowerBoundUtc','runDir','stdoutPath')) {
                    if ($null -ne $launchResult.PSObject.Properties[$key]) { $extra[$key] = $launchResult.$key }
                }
            }
            $null = Add-OrchDispatchEvent -Root $Root -Journal $journal -State $state -Kind $Kind -Name $Name `
                -IntentHash $intentHash -RequestId $RequestId -MessageId $messageId -Provider $Provider -Extra $extra
        }
        $null = Merge-OrchDispatchLaunchIntoPending $Pending $launchResult $state
        Write-OrchDispatchPendingState -Root $Root -Name $Name -Pending $Pending -State $state -JobId $JobId -IntentHash $intentHash
        if ($Completion -eq 'sync' -and $RemovePendingOnTerminal -and $null -ne $Pending -and
            -not [string]::IsNullOrWhiteSpace([string]$Pending.messageId)) {
            $pendingPath = Join-Path (Get-OrchThreadDir $Root $Name) ('.pending-' + [string]$Pending.messageId + '.json')
            if (Test-Path function:Remove-OrchThreadPending) { Remove-OrchThreadPending $pendingPath }
        }
        $outcome.Allowed = $true; $outcome.State = $state; $outcome.Result = $launchResult
        Invoke-OrchReliabilityFaultPoint $Root 'after-pending' $JobId
        return $outcome
    } finally { Exit-OrchDispatchJobMutex $mutex }
}
