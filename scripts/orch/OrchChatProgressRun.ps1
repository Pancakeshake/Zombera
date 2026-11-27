# OrchChatProgressRun.ps1 - assemble the bounded read-only /api/progress payload.
# No collector, action, feed write, cursor, launch, network or model call.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Read-OrchProgressEventFile)) {
    . (Join-Path $PSScriptRoot 'OrchChatProgressEvents.ps1')
}
if (-not (Test-Path function:Get-OrchProgressPendingRecords)) {
    . (Join-Path $PSScriptRoot 'OrchChatProgressSources.ps1')
}

$script:OrchProgressQuietSeconds = 120

function Get-OrchProgressRecordStartedUtc {
    param($Record)
    $started = ConvertTo-OrchProgressUtc ([string]$Record.StartedUtc)
    if ($null -ne $started) { return $started }
    if (-not [string]::IsNullOrWhiteSpace([string]$Record.RunId)) {
        $identity = Get-OrchProgressRunIdentity ([string]$Record.RunId)
        if ($null -ne $identity) { return $identity.StartedUtc }
    }
    return $null
}

function Get-OrchProgressRecordAgeSeconds {
    param($Record, [DateTime] $NowUtc)
    $started = Get-OrchProgressRecordStartedUtc $Record
    if ($null -eq $started) { return $null }
    return [Math]::Round(($NowUtc - $started).TotalSeconds, 0)
}

function Get-OrchProgressRunStatus {
    param($Record, [DateTime] $NowUtc)
    if ([string]$Record.Terminal -eq 'completed' -or [string]$Record.Terminal -eq 'failed') {
        return [string]$Record.Terminal
    }
    if ([bool]$Record.VerifiedAlive) {
        $last = ConvertTo-OrchProgressUtc ([string]$Record.LastEventUtc)
        if ($null -eq $last) { $last = Get-OrchProgressRecordStartedUtc $Record }
        if ($null -ne $last -and ($NowUtc - $last).TotalSeconds -gt $script:OrchProgressQuietSeconds) { return 'quiet' }
        return 'running'
    }
    if ([bool]$Record.ProcessAlive) { return 'unverified' }
    if (([string]$Record.Kind) -in @('thread-pending', 'mail-active', 'nested-active')) { return 'unknown' }
    return 'unknown'
}

function Get-OrchProgressActiveRunId {
    param($Record)
    if (-not [string]::IsNullOrWhiteSpace([string]$Record.RunId)) {
        return ('active:' + [string]$Record.Provider + ':' + [string]$Record.RunId)
    }
    return ('active:unverified:' + [string]$Record.Thread + ':' + [string]$Record.MessageId)
}

function Merge-OrchProgressRecords {
    param($Records)
    $byPath = @{}
    $ordered = @()
    foreach ($record in @($Records)) {
        if ($null -eq $record) { continue }
        if (([string]$record.Provider) -notin @('codex', 'deepseek', 'antigravity')) { continue }
        $key = ''
        if (-not [string]::IsNullOrWhiteSpace([string]$record.RunDir)) { $key = ([string]$record.RunDir).ToLowerInvariant() }
        if ([string]::IsNullOrWhiteSpace($key)) {
            $ordered += $record
            continue
        }
        if (-not $byPath.ContainsKey($key)) {
            $byPath[$key] = $record
            $ordered += $record
            continue
        }
        $existing = $byPath[$key]
        $replace = $false
        if ([bool]$record.VerifiedAlive -and -not [bool]$existing.VerifiedAlive) { $replace = $true }
        elseif ([bool]$record.VerifiedAlive -eq [bool]$existing.VerifiedAlive) {
            if ([string]$existing.Terminal -eq 'none' -and [string]$record.Terminal -ne 'none') { $replace = $true }
            elseif ([string]$existing.Kind -eq 'thread-last' -and [string]$record.Kind -ne 'thread-last') { $replace = $true }
        }
        if ($replace) {
            for ($i = 0; $i -lt $ordered.Count; $i++) {
                if ([object]::ReferenceEquals($ordered[$i], $existing)) { $ordered[$i] = $record; break }
            }
            $byPath[$key] = $record
        }
    }
    return @($ordered)
}

function Get-OrchProgressRecordRecency {
    param($Record)
    if (-not [string]::IsNullOrWhiteSpace([string]$Record.RunDir)) {
        $events = Join-Path ([string]$Record.RunDir) 'events.ndjson'
        if ([IO.File]::Exists($events)) {
            try { return ([IO.FileInfo]$events).LastWriteTimeUtc } catch { }
        }
    }
    $started = Get-OrchProgressRecordStartedUtc $Record
    if ($null -ne $started) { return $started }
    return [DateTime]::MinValue
}

function Get-OrchProgressQuietText {
    param($Record, [DateTime] $NowUtc)
    $last = ConvertTo-OrchProgressUtc ([string]$Record.LastEventUtc)
    if ($null -eq $last) { $last = Get-OrchProgressRecordStartedUtc $Record }
    if ($null -eq $last) { return 'No new bridge activity is recorded; process identity is still verified.' }
    $minutes = [Math]::Floor(($NowUtc - $last).TotalMinutes)
    if ($minutes -lt 1) { $minutes = 0 }
    return ('No new bridge activity for ' + [string]$minutes + 'm; the process identity is still verified.')
}

function Get-OrchProgressSnapshot {
    param([string] $Root, [string] $Name, [int] $Last = 40,
        $ProcessTable = $null, [bool] $TableBound = $true, [DateTime] $NowUtc = ([DateTime]::UtcNow))
    Initialize-OrchProgressDependencies
    $context = [pscustomobject]@{ Root = $Root; Table = @($ProcessTable); TableBound = [bool]$TableBound }
    if ($null -eq $ProcessTable) { $context = Get-OrchProgressProcessContext $Root }
    $records = @()
    if ($Name -eq 'grandplan') {
        $records += @(Get-OrchProgressPendingRecords -Root $Root -Name 'grandplan' -Context $context)
        $records += @(Get-OrchProgressMailRecords -Root $Root -Name 'grandplan' -Context $context)
        $records += @(Get-OrchProgressThreadLastRun -Root $Root -Name 'grandplan')
    } else {
        $records += @(Get-OrchProgressPendingRecords -Root $Root -Name $Name -Context $context)
        $records += @(Get-OrchProgressMailRecords -Root $Root -Name $Name -Context $context)
        $records += @(Get-OrchProgressThreadLastRun -Root $Root -Name $Name)
    }
    $records = @(Merge-OrchProgressRecords $records)
    # The lab's owning thread is the source chat for a nested run; never a URL value.
    $parentOwners = @{}
    $labSince = @{}
    $seen = @{}
    $labs = @()
    foreach ($record in @($records)) {
        if ([string]::IsNullOrWhiteSpace([string]$record.Lab)) { continue }
        $labKey = ([string]$record.Lab).ToLowerInvariant()
        $started = Get-OrchProgressRecordStartedUtc $record
        if ($null -ne $started -and
            (-not $labSince.ContainsKey($labKey) -or $started -lt $labSince[$labKey])) { $labSince[$labKey] = $started }
        if ([int]$record.Pid -gt 0 -and [bool]$record.VerifiedAlive) { $parentOwners[[int]$record.Pid] = $record }
        if ($labs -notcontains [string]$record.Lab) { $labs += [string]$record.Lab }
        if (-not [string]::IsNullOrWhiteSpace([string]$record.RunDir)) { $seen[([string]$record.RunDir).ToLowerInvariant()] = $true }
    }
    $records += @(Get-OrchProgressNestedActiveRuns -Root $Root -Context $context -Labs $labs -Seen $seen -ParentOwners $parentOwners -LabSince $labSince)
    $records = @(Merge-OrchProgressRecords $records)

    # Bounded age filter: active runs are always eligible; a finished/last run must be recent.
    $eligible = @()
    foreach ($record in @($records)) {
        $age = Get-OrchProgressRecordAgeSeconds $record $NowUtc
        $isActive = [bool]$record.VerifiedAlive -or [bool]$record.ProcessAlive -or [string]$record.Kind -eq 'nested-active'
        if (-not $isActive -and ($null -eq $age -or $age -gt ($script:OrchProgressMaxRunAgeHours * 3600))) { continue }
        if ($null -ne $age -and $age -gt (7 * 24 * 3600)) { continue }
        if ([string]::IsNullOrWhiteSpace([string]$record.RunDir) -and (([string]$record.Kind) -notin @('thread-pending', 'mail-active'))) { continue }
        $eligible += $record
    }
    $eligible = @(Sort-OrchProgressRecordSelection $eligible)
    if ($eligible.Count -gt $script:OrchProgressMaxRecords) { $eligible = @($eligible[0..($script:OrchProgressMaxRecords - 1)]) }

    $allUpdates = @()
    $activeRuns = @()
    $activeRunIds = @{}
    $sequence = 0
    foreach ($record in @($eligible)) {
        $eventRead = $null
        if (-not [string]::IsNullOrWhiteSpace([string]$record.RunDir)) {
            $started = [string]$record.StartedUtc
            if ([string]::IsNullOrWhiteSpace($started)) { $started = (Get-OrchProgressRecordStartedUtc $record) }
            $eventRead = Read-OrchProgressEventFile -RunDir ([string]$record.RunDir) -Provider ([string]$record.Provider) `
                -RunId ([string]$record.RunId) -Thread ([string]$record.Thread) -Title ([string]$record.Title) -StartedUtc $started
            if (-not [string]::IsNullOrWhiteSpace([string]$eventRead.FileLastWriteUtc)) {
                $record.LastEventUtc = [string]$eventRead.FileLastWriteUtc
            }
        }
        if ([string]::IsNullOrWhiteSpace([string]$record.LastEventUtc)) {
            $record.LastEventUtc = [string]$record.StartedUtc
        }
        foreach ($update in @($eventRead.Updates)) {
            $allUpdates += [pscustomobject]@{ Update = $update; Seq = $sequence }
            $sequence++
        }
        $status = Get-OrchProgressRunStatus $record $NowUtc
        if ([bool]$record.VerifiedAlive -and -not [string]::IsNullOrWhiteSpace([string]$record.RunId)) {
            $activeRunIds[[string]$record.RunId] = $true
        }
        $activeRuns += [pscustomobject][ordered]@{
            id = (Get-OrchProgressActiveRunId $record); provider = [string]$record.Provider
            thread = [string]$record.Thread; status = $status; lastEventUtc = [string]$record.LastEventUtc
        }
        if ($status -eq 'quiet' -and -not [string]::IsNullOrWhiteSpace([string]$record.RunDir)) {
            $quietText = Get-OrchProgressQuietText $record $NowUtc
            $quietKey = 'quiet'
            $quiet = New-OrchProgressUpdate ([string]$record.Provider) ([string]$record.RunId) ([string]$record.Thread) ([string]$record.Title) `
                $quietKey ([string]$record.LastEventUtc) 'quiet' $quietText
            if ($null -ne $quiet) {
                $allUpdates += [pscustomobject]@{ Update = $quiet; Seq = $sequence }
                $sequence++
            }
        }
    }
    $activeRuns = @(Merge-OrchProgressActiveRuns $activeRuns)
    $updates = @(Select-OrchProgressUpdates -Rows $allUpdates -Last $Last -ActiveRunIds @($activeRunIds.Keys))
    return [ordered]@{
        ok = $true; name = $Name; generatedUtc = (Format-OrchProgressUtc $NowUtc)
        updates = @($updates); activeRuns = @($activeRuns)
    }
}

function Sort-OrchProgressRecordSelection {
    param($Records)
    $rows = @()
    foreach ($record in @($Records)) {
        $rank = 3
        if ([bool]$record.VerifiedAlive) { $rank = 0 }
        elseif ([string]$record.Terminal -eq 'completed' -or [string]$record.Terminal -eq 'failed') { $rank = 1 }
        elseif ([string]$record.Kind -eq 'nested-active') { $rank = 0 }
        $rows += [pscustomobject]@{ Record = $record; Rank = $rank; Recency = (Get-OrchProgressRecordRecency $record) }
    }
    $sorted = @($rows | Sort-Object -Property @{ Expression = { [int]$_.Rank } }, @{ Expression = { [DateTime]$_.Recency }; Descending = $true })
    return @($sorted | ForEach-Object { $_.Record })
}

# Codex events have no native per-event time, so all Codex updates carry the run-start
# UTC. A strict newest-by-utc cut would let a DeepSeek flood hide fresh Codex tool
# activity forever. Reserve the latest few updates of every verified active run first,
# then fill the remaining bounded quota with the newest updates. Per-run order is kept.
function Select-OrchProgressUpdates {
    param($Rows, [int] $Last, $ActiveRunIds = @())
    if ($Last -le 0) { return @() }
    $seen = @{}
    $ordered = @()
    foreach ($row in @($Rows)) {
        $u = $row.Update
        $sid = [string]$u.sourceId
        if ([string]::IsNullOrWhiteSpace($sid)) { continue }
        if ($seen.ContainsKey($sid)) { continue }
        $seen[$sid] = $true
        $ordered += [pscustomobject]@{ Update = $u; Seq = [int]$row.Seq }
    }
    $active = @{}
    foreach ($id in @($ActiveRunIds)) {
        if (-not [string]::IsNullOrWhiteSpace([string]$id)) { $active[[string]$id] = $true }
    }
    $byRun = @{}
    foreach ($row in @($ordered)) {
        $rid = [string]$row.Update.runId
        if ([string]::IsNullOrWhiteSpace($rid)) { $rid = '__none__' }
        if (-not $byRun.ContainsKey($rid)) { $byRun[$rid] = @() }
        $byRun[$rid] += $row
    }
    $activeWithRows = @($active.Keys | Where-Object { $byRun.ContainsKey($_) })
    $selected = @{}
    if ($activeWithRows.Count -gt 0) {
        $reserveEach = [Math]::Floor(($Last - 4) / $activeWithRows.Count)
        if ($reserveEach -lt 1) { $reserveEach = 1 }
        if ($reserveEach -gt 3) { $reserveEach = 3 }
        foreach ($rid in $activeWithRows) {
            $runRows = @($byRun[$rid] | Sort-Object -Property @{ Expression = { [string]$_.Update.utc } }, @{ Expression = { [int]$_.Seq } })
            $take = [Math]::Min([int]$reserveEach, $runRows.Count)
            if (($selected.Count + $take) -gt $Last) { $take = [Math]::Max(0, $Last - $selected.Count) }
            for ($i = $runRows.Count - $take; $i -lt $runRows.Count; $i++) {
                if ($i -lt 0) { continue }
                $selected[[string]$runRows[$i].Update.sourceId] = $runRows[$i]
            }
        }
    }
    $newest = @($ordered | Sort-Object -Property @{ Expression = { [string]$_.Update.utc }; Descending = $true },
        @{ Expression = { [int]$_.Seq }; Descending = $true })
    foreach ($row in $newest) {
        if ($selected.Count -ge $Last) { break }
        $sid = [string]$row.Update.sourceId
        if (-not $selected.ContainsKey($sid)) { $selected[$sid] = $row }
    }
    $final = @($selected.Values | Sort-Object -Property @{ Expression = { [string]$_.Update.utc } }, @{ Expression = { [int]$_.Seq } })
    return @($final | ForEach-Object { $_.Update })
}

function Merge-OrchProgressActiveRuns {
    param($Runs)
    $byId = @{}
    $ordered = @()
    foreach ($run in @($Runs)) {
        $id = [string]$run.id
        if ([string]::IsNullOrWhiteSpace($id)) { continue }
        if ($byId.ContainsKey($id)) { continue }
        $byId[$id] = $run
        $ordered += $run
    }
    $rank = @{ 'running' = 0; 'quiet' = 1; 'waiting' = 2; 'unverified' = 3; 'completed' = 4; 'failed' = 5; 'unknown' = 6 }
    $rows = @()
    foreach ($run in @($ordered)) {
        $r = 9
        if ($rank.ContainsKey([string]$run.status)) { $r = [int]$rank[[string]$run.status] }
        $rows += [pscustomobject]@{ Run = $run; Rank = $r }
    }
    $sorted = @($rows | Sort-Object -Property @{ Expression = { [int]$_.Rank } })
    $list = @($sorted | ForEach-Object { $_.Run })
    if ($list.Count -gt $script:OrchProgressMaxRecords) { $list = @($list[0..($script:OrchProgressMaxRecords - 1)]) }
    return @($list)
}
