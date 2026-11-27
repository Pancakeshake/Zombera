# OrchChatProgressSources.ps1 - trusted run discovery: thread pendings, mail session/active
# records, a thread's last recorded run, and verified active nested runs in known labs.
# Read-only and bounded. Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchProgressTerminalState)) {
    . (Join-Path $PSScriptRoot 'OrchChatProgressPaths.ps1')
}

$script:OrchProgressMaxRunAgeHours = 24
$script:OrchProgressMaxRecords = 16
$script:OrchProgressMaxPendingPerThread = 8

function Initialize-OrchProgressDependencies {
    if (-not (Test-Path function:Test-OrchUnderTestState)) {
        . (Join-Path $PSScriptRoot 'OrchStore.ps1')
    }
    if (-not (Test-Path function:Test-OrchChatRecordedProcess)) {
        . (Join-Path $PSScriptRoot 'OrchChatOps.ps1')
    }
}

function Get-OrchProgressProcessContext {
    param([string] $Root)
    $table = @()
    if (Test-Path function:Get-OrchChatOpsProcessTable) {
        try { $table = @(Get-OrchChatOpsProcessTable $Root) } catch { $table = @() }
    }
    # Passing a bound table is deliberate: identity checks never fall back to a second
    # unbounded process query during a GET.
    return [pscustomobject]@{ Root = $Root; Table = @($table); TableBound = $true }
}

function Get-OrchProgressProcessEntry {
    param($Context, [int] $ProcessId)
    if ($null -eq $Context -or $ProcessId -le 0) { return $null }
    foreach ($entry in @($Context.Table)) {
        if ($entry -is [System.Array]) {
            foreach ($q in @($entry)) {
                if ([int](Get-OrchProgressProp $q 'ProcessId' 0) -eq $ProcessId) { return $q }
            }
        } elseif ([int](Get-OrchProgressProp $entry 'ProcessId' 0) -eq $ProcessId) { return $entry }
    }
    return $null
}

function ConvertTo-OrchProgressProcessTime {
    param($Value)
    if ($null -eq $Value) { return $null }
    if ($Value -is [DateTime]) { return $Value.ToUniversalTime() }
    try {
        return [DateTime]::Parse([string]$Value, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return $null }
}

function Test-OrchProgressNear {
    param([DateTime] $A, [DateTime] $B, [int] $Seconds = 180)
    if ($null -eq $A -or $null -eq $B) { return $false }
    return ([Math]::Abs(($A - $B).TotalSeconds) -le $Seconds)
}

# Mail active records carry no creation stamp. The proof is the exact stamped run
# directory in the command line, the run leaf PID, the recorded task file and a process
# creation time close to the run stamp. A reused PID with a different command fails.
function Test-OrchProgressActiveIdentity {
    param($Context, [int] $ProcessId, [string] $RunDir, [string] $TaskFile, [string] $Lab, [string] $StartedUtc)
    $result = [pscustomobject]@{ Alive = $false; Verified = $false; CreationUtc = '' }
    if ($null -eq $Context -or $ProcessId -le 0 -or [string]::IsNullOrWhiteSpace($RunDir)) { return $result }
    $identity = Get-OrchProgressRunIdentity ([IO.Path]::GetFileName($RunDir.TrimEnd('\')))
    if ($null -eq $identity -or [int]$identity.Pid -ne $ProcessId) { return $result }
    $entry = Get-OrchProgressProcessEntry $Context $ProcessId
    if ($null -eq $entry) { return $result }
    $result.Alive = $true
    $command = [string](Get-OrchProgressProp $entry 'CommandLine' '')
    # active.json is the trusted runDir->pid record; the launcher command line normally
    # names the task/lab, not the run directory the bridge creates inside itself.
    if (-not [string]::IsNullOrWhiteSpace($TaskFile) -and
        $command.IndexOf($TaskFile, [StringComparison]::OrdinalIgnoreCase) -lt 0) { return $result }
    if (-not [string]::IsNullOrWhiteSpace($Lab) -and
        $command.IndexOf($Lab, [StringComparison]::OrdinalIgnoreCase) -lt 0) { return $result }
    $creation = ConvertTo-OrchProgressProcessTime (Get-OrchProgressProp $entry 'CreationDate' $null)
    if ($null -eq $creation) { return $result }
    $result.CreationUtc = Format-OrchProgressUtc $creation
    if (-not (Test-OrchProgressNear $creation $identity.StartedUtc 180)) { return $result }
    $started = ConvertTo-OrchProgressUtc $StartedUtc
    if ($null -ne $started -and -not (Test-OrchProgressNear $creation $started 180)) { return $result }
    $result.Verified = $true
    return $result
}

function Get-OrchProgressProviderFromRun {
    param([string] $Root, [string] $RunDir)
    if ([string]::IsNullOrWhiteSpace($RunDir) -or -not [IO.Directory]::Exists($RunDir)) { return 'unknown' }
    $providerPath = Join-Path $RunDir 'provider.txt'
    $raw = (Read-OrchProgressSmallText -Root $RunDir -Path $providerPath -MaxBytes 32).Trim().ToLowerInvariant()
    if ($raw -in @('codex', 'deepseek', 'antigravity')) { return $raw }
    $runJson = Join-Path $RunDir 'run.json'
    $record = Read-OrchProgressSmallJson -Root $RunDir -Path $runJson
    $fromJson = ([string](Get-OrchProgressProp $record 'provider' '')).Trim().ToLowerInvariant()
    if ($fromJson -in @('codex', 'deepseek', 'antigravity')) { return $fromJson }
    $eventsPath = Join-Path $RunDir 'events.ndjson'
    $head = Read-OrchProgressSmallText -Root $RunDir -Path $eventsPath -MaxBytes 16384
    foreach ($line in @($head -split "`n")) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        if ($line -match '"type"\s*:\s*"thread\.started"') { return 'codex' }
        if ($line -match '"event"\s*:\s*"(init|step_update|result)"') { return 'antigravity' }
        if ($line -match '"type"\s*:\s*"session"') { return 'deepseek' }
        if ($line -match '"type"\s*:\s*"(tool_call|tool_result|thinking|final)"') { return 'deepseek' }
        break
    }
    return 'unknown'
}

function Get-OrchProgressLabFromRunDir {
    param([string] $RunDir)
    if ([string]::IsNullOrWhiteSpace($RunDir)) { return '' }
    $m = [regex]::Match($RunDir.TrimEnd('\'), '(?i)^(.+)\\artifacts\\agent-bridge\\[^\\]+$')
    if (-not $m.Success) { return '' }
    return $m.Groups[1].Value
}

function Find-OrchProgressRunDir {
    param([string] $Lab, [int] $ProcessId, [string] $StartedUtc, [string] $LowerBoundUtc)
    if ($ProcessId -le 0 -or [string]::IsNullOrWhiteSpace($Lab) -or -not [IO.Directory]::Exists($Lab)) { return '' }
    $bridge = Join-Path $Lab 'artifacts\agent-bridge'
    if (-not (Test-OrchProgressSafePath -Root $Lab -Path $bridge)) { return '' }
    $started = ConvertTo-OrchProgressUtc $StartedUtc
    $lower = ConvertTo-OrchProgressUtc $LowerBoundUtc
    if ($null -eq $lower) { $lower = $started }
    if ($null -eq $started) { $started = $lower }
    if ($null -eq $started) { return '' }
    $best = ''; $bestDelta = [double]::MaxValue
    foreach ($dir in @([IO.Directory]::GetDirectories($bridge) | Sort-Object -Descending | Select-Object -First 200)) {
        $leaf = [IO.Path]::GetFileName($dir)
        $identity = Get-OrchProgressRunIdentity $leaf
        if ($null -eq $identity -or [int]$identity.Pid -ne $ProcessId) { continue }
        if ($identity.StartedUtc -lt $lower.AddSeconds(-5)) { continue }
        if ($identity.StartedUtc -gt $started.AddSeconds(180)) { continue }
        $delta = [Math]::Abs(($identity.StartedUtc - $started).TotalSeconds)
        if ($delta -lt $bestDelta) { $bestDelta = $delta; $best = $dir }
    }
    if ([string]::IsNullOrWhiteSpace($best)) { return '' }
    if (-not (Test-OrchProgressSafePath -Root $Lab -Path $best)) { return '' }
    return $best
}

function New-OrchProgressRecord {
    param([string] $Root, [string] $RunDir, [string] $Lab, [string] $Thread, [string] $Title,
        [string] $Provider, [int] $ProcessId, [string] $StartedUtc, [bool] $VerifiedAlive,
        [bool] $ProcessAlive, [string] $Kind, [string] $MessageId = '', [string] $TaskFile = '')
    if ([string]::IsNullOrWhiteSpace($Provider) -or $Provider -notin @('codex', 'deepseek', 'antigravity')) {
        $Provider = Get-OrchProgressProviderFromRun $Root $RunDir
    }
    if ($Provider -notin @('codex', 'deepseek', 'antigravity')) { $Provider = 'unknown' }
    $runId = ''
    if (-not [string]::IsNullOrWhiteSpace($RunDir)) { $runId = [IO.Path]::GetFileName($RunDir.TrimEnd('\')) }
    if ($runId -notmatch $script:OrchProgressRunPattern) { $runId = '' }
    $terminal = Get-OrchProgressTerminalState $RunDir $Provider
    if ([string]::IsNullOrWhiteSpace($StartedUtc) -and $runId) {
        $identity = Get-OrchProgressRunIdentity $runId
        if ($null -ne $identity) { $StartedUtc = $identity.StartedUtcText }
    }
    $safeTitle = ConvertTo-OrchProgressPublicText $Title $script:OrchProgressTitleMax
    if ([string]::IsNullOrWhiteSpace($safeTitle)) { $safeTitle = $Thread }
    return [pscustomobject]@{
        RunDir = $(if ($RunDir) { [IO.Path]::GetFullPath($RunDir) } else { '' })
        RunId = $runId; Lab = $Lab; Thread = $Thread; Title = $safeTitle
        Provider = $Provider; Pid = $ProcessId; StartedUtc = $StartedUtc
        VerifiedAlive = $VerifiedAlive; ProcessAlive = $ProcessAlive
        Terminal = $terminal.Status; TerminalSource = $terminal.Source
        Kind = $Kind; MessageId = $MessageId; TaskFile = $TaskFile
        LastEventUtc = ''
    }
}

function Get-OrchProgressPendingRecords {
    param([string] $Root, [string] $Name, $Context)
    $threadsRoot = Join-Path $Root 'threads'
    if (-not (Test-OrchProgressSafePath -Root $Root -Path $threadsRoot)) { return @() }
    $names = @()
    if ([string]::IsNullOrWhiteSpace($Name) -or $Name -eq 'grandplan') {
        $names = @([IO.Directory]::GetDirectories($threadsRoot) | ForEach-Object { [IO.Path]::GetFileName($_) } |
            Where-Object { $_ -match $script:OrchThreadNamePattern })
    } else {
        $one = Join-Path $threadsRoot $Name
        if (Test-OrchProgressSafePath -Root $Root -Path $one) { $names = @($Name) }
    }
    $records = @()
    foreach ($threadName in @($names)) {
        $dir = Join-Path $threadsRoot $threadName
        if (-not (Test-OrchProgressSafePath -Root $Root -Path $dir)) { continue }
        $files = @([IO.Directory]::GetFiles($dir, '.pending-*.json') |
            Sort-Object -Property LastWriteTimeUtc -Descending | Select-Object -First $script:OrchProgressMaxPendingPerThread)
        foreach ($file in $files) {
            if (-not (Test-OrchProgressSafePath -Root $Root -Path $file)) { continue }
            $pending = Read-OrchProgressSmallJson -Root $Root -Path $file -MaxBytes 65536
            if ($null -eq $pending) { continue }
            $recordName = [string](Get-OrchProgressProp $pending 'name' $threadName)
            if ([string]::IsNullOrWhiteSpace($recordName) -or $recordName -notmatch $script:OrchThreadNamePattern) { $recordName = $threadName }
            if ($Name -ne 'grandplan' -and $recordName -ne $Name) { continue }
            $lab = [string](Get-OrchProgressProp $pending 'lab' '')
            if (-not (Test-OrchProgressLabPath -Root $Root -Lab $lab)) { continue }
            $pidValue = 0
            $null = [int]::TryParse([string](Get-OrchProgressProp $pending 'pid' 0), [ref]$pidValue)
            $started = [string](Get-OrchProgressProp $pending 'startedUtc' '')
            $lower = [string](Get-OrchProgressProp $pending 'startedLowerBoundUtc' '')
            $runDir = [string](Get-OrchProgressProp $pending 'runDir' '')
            if (-not [string]::IsNullOrWhiteSpace($runDir)) {
                if (-not (Test-OrchProgressSafePath -Root $lab -Path $runDir)) { $runDir = '' }
                else {
                    $rid = Get-OrchProgressRunIdentity ([IO.Path]::GetFileName($runDir.TrimEnd('\')))
                    if ($null -eq $rid -or ($pidValue -gt 0 -and [int]$rid.Pid -ne $pidValue)) { $runDir = '' }
                    else {
                        # The recorded run must be the stamped run for this pending's own
                        # start window. A previous same-PID run is never adopted by mtime.
                        $pendStart = ConvertTo-OrchProgressUtc $started
                        $pendLower = ConvertTo-OrchProgressUtc $lower
                        if ($null -ne $pendLower -and $rid.StartedUtc -lt $pendLower.AddSeconds(-5)) { $runDir = '' }
                        elseif ($null -ne $pendStart -and $rid.StartedUtc -gt $pendStart.AddSeconds(180)) { $runDir = '' }
                        elseif ($null -ne $pendStart -and $rid.StartedUtc -lt $pendStart.AddSeconds(-300)) { $runDir = '' }
                    }
                }
            }
            if ([string]::IsNullOrWhiteSpace($runDir)) {
                $runDir = Find-OrchProgressRunDir -Lab $lab -ProcessId $pidValue -StartedUtc $started -LowerBoundUtc $lower
            }
            $taskFile = [string](Get-OrchProgressProp $pending 'processExpectedPath' '')
            $creation = [string](Get-OrchProgressProp $pending 'processCreationUtc' '')
            $ticks = [string](Get-OrchProgressProp $pending 'processStartTicks' '')
            $marker = [string](Get-OrchProgressProp $pending 'processMarker' '')
            $verified = $false; $alive = $false
            if ($pidValue -gt 0) {
                $identity = Test-OrchChatRecordedProcess -ProcId $pidValue -StartedLowerUtc $lower `
                    -ProcessCreationUtc $creation -ProcessStartTicks $ticks -ExpectedPath $taskFile -Marker $marker `
                    -ProcessTable @($Context.Table) -TableBound $true
                $verified = [bool]$identity.verified
                $alive = [bool]$identity.alive
            }
            $provider = ([string](Get-OrchProgressProp $pending 'provider' '')).ToLowerInvariant()
            if ($provider -notin @('codex', 'deepseek', 'antigravity')) {
                $provider = ([string](Get-OrchProgressProp $pending 'route' '')).ToLowerInvariant()
            }
            if ($provider -notin @('codex', 'deepseek', 'antigravity') -and $runDir) { $provider = Get-OrchProgressProviderFromRun $Root $runDir }
            if ($provider -notin @('codex', 'deepseek', 'antigravity')) { continue }
            $recordTitle = $recordName
            if ($recordName -eq 'grandplan') { $recordTitle = 'Grand Orchestrator' }
            $records += New-OrchProgressRecord -Root $Root -RunDir $runDir -Lab $lab -Thread $recordName `
                -Title $recordTitle -Provider $provider -ProcessId $pidValue -StartedUtc $started `
                -VerifiedAlive $verified -ProcessAlive $alive -Kind 'thread-pending' `
                -MessageId ([string](Get-OrchProgressProp $pending 'messageId' '')) -TaskFile $taskFile
        }
    }
    return @($records)
}

function Get-OrchProgressMailRecords {
    param([string] $Root, [string] $Name, $Context)
    $mailRoot = Join-Path $Root 'mail'
    if (-not (Test-OrchProgressSafePath -Root $Root -Path $mailRoot)) { return @() }
    $addresses = @()
    if ([string]::IsNullOrWhiteSpace($Name) -or $Name -eq 'grandplan') {
        $addresses = @([IO.Directory]::GetDirectories($mailRoot) | ForEach-Object { [IO.Path]::GetFileName($_) } |
            Where-Object { $_ -match $script:OrchThreadNamePattern })
    } else {
        $one = Join-Path $mailRoot $Name
        if (Test-OrchProgressSafePath -Root $Root -Path $one) { $addresses = @($Name) }
    }
    $records = @()
    foreach ($address in @($addresses)) {
        $dir = Join-Path $mailRoot $address
        $session = Read-OrchProgressSmallJson -Root $Root -Path (Join-Path $dir 'session.json') -MaxBytes 65536
        $active = Read-OrchProgressSmallJson -Root $Root -Path (Join-Path $dir 'active.json') -MaxBytes 65536
        $lab = [string](Get-OrchProgressProp $session 'labRoot' '')
        if ([string]::IsNullOrWhiteSpace($lab)) { $lab = [string](Get-OrchProgressProp $session 'workDir' '') }
        if (-not (Test-OrchProgressLabPath -Root $Root -Lab $lab)) { continue }
        $runDir = [string](Get-OrchProgressProp $active 'runDir' '')
        $pidValue = 0
        $null = [int]::TryParse([string](Get-OrchProgressProp $active 'pid' 0), [ref]$pidValue)
        $started = [string](Get-OrchProgressProp $active 'utc' '')
        if ([string]::IsNullOrWhiteSpace($runDir)) {
            $runDir = [string](Get-OrchProgressProp $session 'lastRunDir' '')
            $pidValue = 0
            if ([string]::IsNullOrWhiteSpace($started)) { $started = [string](Get-OrchProgressProp $session 'utc' '') }
        }
        if ([string]::IsNullOrWhiteSpace($runDir) -or -not (Test-OrchProgressSafePath -Root $lab -Path $runDir)) { continue }
        $taskFile = [string](Get-OrchProgressProp $session 'taskFile' '')
        $verified = $false; $alive = $false
        if ($pidValue -gt 0) {
            $identity = Test-OrchProgressActiveIdentity -Context $Context -ProcessId $pidValue -RunDir $runDir `
                -TaskFile $taskFile -Lab $lab -StartedUtc $started
            $verified = [bool]$identity.Verified; $alive = [bool]$identity.Alive
        }
        $provider = Get-OrchProgressProviderFromRun $Root $runDir
        if ($provider -notin @('codex', 'deepseek', 'antigravity')) { continue }
        $records += New-OrchProgressRecord -Root $Root -RunDir $runDir -Lab $lab -Thread $address `
            -Title $(if ($address -eq 'grandplan') { 'Grand Orchestrator' } else { $address }) `
            -Provider $provider -ProcessId $pidValue -StartedUtc $started -VerifiedAlive $verified `
            -ProcessAlive $alive -Kind $(if ($pidValue -gt 0) { 'mail-active' } else { 'mail-last' }) -TaskFile $taskFile
    }
    return @($records)
}

function Get-OrchProgressThreadLastRun {
    param([string] $Root, [string] $Name)
    $path = Join-Path (Join-Path (Join-Path $Root 'threads') $Name) 'thread.jsonl'
    if (-not (Test-OrchProgressSafePath -Root $Root -Path $path)) { return @() }
    $fs = $null
    try {
        $fs = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $take = [Math]::Min([long]65536, [long]$fs.Length)
        if ($take -le 0) { return @() }
        $start = [long]$fs.Length - $take
        $null = $fs.Seek($start, [IO.SeekOrigin]::Begin)
        $bytes = New-Object byte[] ([int]$take)
        $read = 0
        while ($read -lt $take) {
            $n = $fs.Read($bytes, $read, [int]($take - $read))
            if ($n -le 0) { break }
            $read += $n
        }
        $text = (New-Object Text.UTF8Encoding($false, $false)).GetString($bytes, 0, $read)
        if ($start -eq 0) { $text = $text.TrimStart([char]0xFEFF) }
        if ($start -gt 0) {
            $nl = $text.IndexOf([char]10)
            if ($nl -lt 0) { return @() }
            $text = $text.Substring($nl + 1)
        }
        $lines = @($text -split "`n")
        if (-not $text.EndsWith("`n") -and $lines.Count -gt 0) {
            if ($lines.Count -le 1) { $lines = @() } else { $lines = @($lines[0..($lines.Count - 2)]) }
        }
        for ($i = $lines.Count - 1; $i -ge 0; $i--) {
            $line = ([string]$lines[$i]).Trim()
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            try { $m = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { continue }
            $runDir = [string](Get-OrchProgressProp $m 'runDir' '')
            if ([string]::IsNullOrWhiteSpace($runDir)) { continue }
            $lab = Get-OrchProgressLabFromRunDir $runDir
            if (-not (Test-OrchProgressLabPath -Root $Root -Lab $lab)) { return @() }
            if (-not (Test-OrchProgressSafePath -Root $lab -Path $runDir)) { return @() }
            $provider = Get-OrchProgressProviderFromRun $Root $runDir
            if ($provider -notin @('codex', 'deepseek', 'antigravity')) { return @() }
            $started = [string](Get-OrchProgressProp $m 'utc' '')
            return @(New-OrchProgressRecord -Root $Root -RunDir $runDir -Lab $lab -Thread $Name `
                -Title $(if ($Name -eq 'grandplan') { 'Grand Orchestrator' } else { $Name }) `
                -Provider $provider -ProcessId 0 -StartedUtc $started -VerifiedAlive $false -ProcessAlive $false -Kind 'thread-last')
        }
        return @()
    } catch { return @() } finally {
        if ($null -ne $fs) { $fs.Dispose() }
    }
}

# A nested run belongs to a chat only when the process ancestry reaches that chat's
# exact verified bridge process. Lab/time/command proximity alone is never enough: two
# chats can share one lab. A reused PID above the child also fails the monotonic check.
function Get-OrchProgressAncestorOwner {
    param($Context, [int] $ChildPid, [DateTime] $ChildCreation, $ParentOwners)
    if ($null -eq $ParentOwners -or $ParentOwners.Count -eq 0) { return $null }
    $entry = Get-OrchProgressProcessEntry $Context $ChildPid
    if ($null -eq $entry) { return $null }
    $childWhen = ConvertTo-OrchProgressProcessTime (Get-OrchProgressProp $entry 'CreationDate' $null)
    if ($null -eq $childWhen) { $childWhen = $ChildCreation }
    if ($null -eq $childWhen) { return $null }
    $cursor = [int](Get-OrchProgressProp $entry 'ParentProcessId' 0)
    $previous = $childWhen
    for ($depth = 0; $depth -lt 12; $depth++) {
        if ($cursor -le 0) { return $null }
        if ($ParentOwners.ContainsKey($cursor)) {
            $owner = $ParentOwners[$cursor]
            $ownerEntry = Get-OrchProgressProcessEntry $Context $cursor
            if ($null -eq $ownerEntry) { return $null }
            $ownerWhen = ConvertTo-OrchProgressProcessTime (Get-OrchProgressProp $ownerEntry 'CreationDate' $null)
            # Unknown creation precision or a parent created after its child can be a
            # reused PID. Suppress rather than misattribute.
            if ($null -eq $ownerWhen) { return $null }
            if ($ownerWhen -gt $previous) { return $null }
            return $owner
        }
        $parent = Get-OrchProgressProcessEntry $Context $cursor
        if ($null -eq $parent) { return $null }
        $parentWhen = ConvertTo-OrchProgressProcessTime (Get-OrchProgressProp $parent 'CreationDate' $null)
        if ($null -eq $parentWhen) { return $null }
        if ($parentWhen -gt $previous) { return $null }
        $previous = $parentWhen
        $cursor = [int](Get-OrchProgressProp $parent 'ParentProcessId' 0)
    }
    return $null
}

function Get-OrchProgressNestedActiveRuns {
    param([string] $Root, $Context, $Labs, $Seen, $ParentOwners, $LabSince)
    $records = @()
    foreach ($lab in @($Labs | Select-Object -Unique)) {
        if (-not (Test-OrchProgressLabPath -Root $Root -Lab $lab)) { continue }
        $bridge = Join-Path $lab 'artifacts\agent-bridge'
        if (-not (Test-OrchProgressSafePath -Root $lab -Path $bridge)) { continue }
        $since = $null
        if ($null -ne $LabSince -and $LabSince.ContainsKey($lab.ToLowerInvariant())) { $since = $LabSince[$lab.ToLowerInvariant()] }
        $dirs = @([IO.Directory]::GetDirectories($bridge) | Sort-Object -Descending | Select-Object -First 200)
        foreach ($dir in $dirs) {
            if (-not (Test-OrchProgressSafePath -Root $lab -Path $dir)) { continue }
            $full = [IO.Path]::GetFullPath($dir)
            if ($Seen.ContainsKey($full.ToLowerInvariant())) { continue }
            $leaf = [IO.Path]::GetFileName($dir)
            $identity = Get-OrchProgressRunIdentity $leaf
            if ($null -eq $identity) { continue }
            # A nested run is current only when it began within the owner's own window.
            # This stops a previous run with a live/hung process from being adopted.
            if ($null -ne $since -and $identity.StartedUtc -lt $since.AddSeconds(-5)) { continue }
            if ([IO.File]::Exists((Join-Path $dir 'run.json')) -or [IO.File]::Exists((Join-Path $dir 'summary.txt'))) { continue }
            $entry = Get-OrchProgressProcessEntry $Context ([int]$identity.Pid)
            if ($null -eq $entry) { continue }
            $command = [string](Get-OrchProgressProp $entry 'CommandLine' '')
            # The bridge creates the run dir inside itself, so its command line normally
            # names the lab, not the run dir. Leaf PID + creation + ancestry are the proof.
            if ($command.IndexOf($lab, [StringComparison]::OrdinalIgnoreCase) -lt 0) { continue }
            $creation = ConvertTo-OrchProgressProcessTime (Get-OrchProgressProp $entry 'CreationDate' $null)
            if ($null -eq $creation -or -not (Test-OrchProgressNear $creation $identity.StartedUtc 180)) { continue }
            $ownerRecord = Get-OrchProgressAncestorOwner -Context $Context -ChildPid ([int]$identity.Pid) `
                -ChildCreation $creation -ParentOwners $ParentOwners
            if ($null -eq $ownerRecord) { continue }
            $owner = [string]$ownerRecord.Thread
            $ownerTitle = [string]$ownerRecord.Title
            $provider = Get-OrchProgressProviderFromRun $Root $dir
            if ($provider -notin @('codex', 'deepseek', 'antigravity')) { continue }
            $records += New-OrchProgressRecord -Root $Root -RunDir $dir -Lab $lab -Thread $owner -Title $ownerTitle `
                -Provider $provider -ProcessId ([int]$identity.Pid) -StartedUtc $identity.StartedUtcText `
                -VerifiedAlive $true -ProcessAlive $true -Kind 'nested-active'
            $Seen[$full.ToLowerInvariant()] = $true
        }
    }
    return @($records)
}
