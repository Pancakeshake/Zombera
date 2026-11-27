# OrchChatStatus.ps1 - one truthful live-status resolver for left rows, group badges and
# the right Running Agents list. A row is running only with a verified recorded process
# creation identity and the expected task/run command. Unproven recent work is activity.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchChatOpsProcessTable)) { . (Join-Path $PSScriptRoot 'OrchChatOps.ps1') }
if (-not (Test-Path function:Get-OrchChatValue)) { . (Join-Path $PSScriptRoot 'OrchChatTree.ps1') }
if (-not (Test-Path function:ConvertTo-OrchWeeklyUtc)) { . (Join-Path $PSScriptRoot 'OrchWeeklyLeft.ps1') }
if (-not (Test-Path function:Read-OrchThreadPending)) { . (Join-Path $PSScriptRoot 'OrchThreadsTurns.ps1') }
if (-not (Test-Path function:Test-OrchThreadPendingFileSafe)) { . (Join-Path $PSScriptRoot 'OrchThreadRecovery.ps1') }

$script:OrchChatActivitySeconds = 600

function Set-OrchChatStatusField {
    param($Row, [string] $Name, $Value)
    if ($null -eq $Row) { return }
    if ($Row -is [System.Collections.IDictionary]) { $Row[$Name] = $Value; return }
    if ($null -ne $Row.PSObject.Properties[$Name]) { $Row.$Name = $Value }
    else { $Row | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force }
}

function Get-OrchChatStatusField {
    param($Row, [string] $Name, $Default = $null)
    return (Get-OrchChatValue $Row $Name $Default)
}

function Get-OrchChatStatusContext {
    param([string] $Root, [DateTime] $NowUtc = ([DateTime]::UtcNow))
    $table = @(Get-OrchChatOpsProcessTable $Root)
    $tableBound = $true
    if (-not (Test-OrchUnderTestState $Root)) { $tableBound = ($table.Count -gt 0) }
    $pendings = @()
    $byName = @{}
    foreach ($file in @(Get-OrchThreadPendingFiles -Root $Root)) {
        if (-not (Test-OrchThreadPendingFileSafe -Root $Root -Path $file)) { continue }
        $pending = Read-OrchThreadPending $file
        if ($null -eq $pending) { continue }
        $procId = 0
        if ($null -ne $pending.PSObject.Properties['pid']) { [int]::TryParse([string]$pending.pid, [ref]$procId) | Out-Null }
        $lower = [string](Get-OrchChatValue $pending 'startedLowerBoundUtc' '')
        $creation = [string](Get-OrchChatValue $pending 'processCreationUtc' '')
        $startTicks = [string](Get-OrchChatValue $pending 'processStartTicks' '')
        $expected = [string](Get-OrchChatValue $pending 'processExpectedPath' '')
        $marker = [string](Get-OrchChatValue $pending 'processMarker' '')
        $identity = Test-OrchChatRecordedProcess -ProcId $procId -StartedLowerUtc $lower -ProcessCreationUtc $creation `
            -ProcessStartTicks $startTicks -ExpectedPath $expected -Marker $marker -ProcessTable $table -TableBound $tableBound
        $item = [pscustomobject]@{
            Name = [string]$pending.name; Provider = $(if ($pending.provider) { [string]$pending.provider } else { [string]$pending.route })
            Verified = [bool]$identity.verified; Alive = [bool]$identity.alive
            ProcessId = $procId; Creation = [string]$identity.creationUtc
            StartedUtc = [string](Get-OrchChatValue $pending 'startedUtc' '')
            ExpectedPath = $expected; File = $file; Text = [string]$pending.text
            PendingState = [string](Get-OrchChatValue $pending 'state' '')
            JobId = [string](Get-OrchChatValue $pending 'messageId' '')
        }
        $pendings += $item
        if (-not [string]::IsNullOrWhiteSpace($item.Name)) {
            $key = $item.Name.ToLowerInvariant()
            $replace = $false
            if (-not $byName.ContainsKey($key)) {
                $replace = $true
            } else {
                $existing = $byName[$key]
                if ($item.Verified -and -not [bool]$existing.Verified) { $replace = $true }
                elseif ([bool]$item.Verified -eq [bool]$existing.Verified) {
                    $newStart = ConvertTo-OrchWeeklyUtc $item.StartedUtc
                    $oldStart = ConvertTo-OrchWeeklyUtc ([string]$existing.StartedUtc)
                    if ($newStart -ne [DateTime]::MinValue -and ($oldStart -eq [DateTime]::MinValue -or $newStart -gt $oldStart)) { $replace = $true }
                }
            }
            if ($replace) { $byName[$key] = $item }
        }
    }
    return [pscustomobject]@{ Root = $Root; NowUtc = $NowUtc; Table = $table; TableBound = $tableBound; Pendings = @($pendings); ByName = $byName }
}

function Test-OrchChatRunCompletion {
    param([string] $RunPath)
    $result = [pscustomobject]@{ ended = $false; status = ''; reason = '' }
    if ([string]::IsNullOrWhiteSpace($RunPath) -or -not [IO.Directory]::Exists($RunPath)) { return $result }
    $runJson = Join-Path $RunPath 'run.json'
    if ([IO.File]::Exists($runJson)) {
        try {
            $record = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($runJson, [Text.Encoding]::UTF8)) -ErrorAction Stop
            $result.ended = $true
            if ($null -ne $record.PSObject.Properties['ok'] -and [bool]$record.ok) { $result.status = 'completed'; return $result }
            $exit = 0
            if ($null -ne $record.PSObject.Properties['exitCode'] -and [int]::TryParse([string]$record.exitCode, [ref]$exit) -and $exit -eq 0) {
                $result.status = 'completed'
            } else {
                $result.status = 'failed'
                $result.reason = 'run.json reports failure'
            }
            return $result
        } catch { }
    }
    $summary = Join-Path $RunPath 'summary.txt'
    if ([IO.File]::Exists($summary)) {
        $result.ended = $true
        $text = ''
        try { $text = [IO.File]::ReadAllText($summary, [Text.Encoding]::UTF8) } catch { }
        $m = [regex]::Match($text, '(?im)^\s*exit:\s*(-?\d+)')
        if ($m.Success -and [int]$m.Groups[1].Value -eq 0) { $result.status = 'completed' }
        else { $result.status = 'failed'; $result.reason = 'summary reports a non-zero exit' }
        return $result
    }
    $final = Join-Path $RunPath 'final.txt'
    if ([IO.File]::Exists($final)) {
        $result.ended = $true
        try { if (([IO.FileInfo]$final).Length -gt 0) { $result.status = 'completed' } else { $result.status = 'failed' } }
        catch { $result.status = 'failed' }
        return $result
    }
    return $result
}

function Get-OrchChatStatusAge {
    param([string] $Stamp, [DateTime] $NowUtc)
    $when = ConvertTo-OrchWeeklyUtc $Stamp
    if ($when -eq [DateTime]::MinValue) { return $null }
    $age = [math]::Round(($NowUtc - $when).TotalSeconds, 0)
    if ($age -lt 0) { $age = 0 }
    return $age
}

function Get-OrchChatStatusLatestStamp {
    param([string[]] $Values)
    $best = [DateTime]::MinValue
    $text = ''
    foreach ($v in @($Values)) {
        $when = ConvertTo-OrchWeeklyUtc $v
        if ($when -ne [DateTime]::MinValue -and $when -gt $best) { $best = $when; $text = [string]$v }
    }
    return $text
}

function Resolve-OrchChatRows {
    param([string] $Root, $Rows, $Context = $null)
    if ($null -eq $Context) { $Context = Get-OrchChatStatusContext -Root $Root }
    $list = @()
    foreach ($row in @($Rows)) { if ($null -ne $row) { $list += ,$row } }
    $byName = @{}
    foreach ($row in $list) {
        $name = [string](Get-OrchChatStatusField $row 'name' '')
        if (-not [string]::IsNullOrWhiteSpace($name)) { $byName[$name.ToLowerInvariant()] = $row }
    }
    $children = @{}
    foreach ($row in $list) {
        $parent = [string](Get-OrchChatStatusField $row 'parent' '')
        if ([string]::IsNullOrWhiteSpace($parent)) { continue }
        if (-not $children.ContainsKey($parent)) { $children[$parent] = @() }
        $children[$parent] += ,$row
    }
    foreach ($row in $list) {
        $name = [string](Get-OrchChatStatusField $row 'name' '')
        $raw = ([string](Get-OrchChatStatusField $row 'state' 'idle')).ToLowerInvariant()
        $kind = ([string](Get-OrchChatStatusField $row 'kind' '')).ToLowerInvariant()
        $last = Get-OrchChatStatusLatestStamp @(
            [string](Get-OrchChatStatusField $row 'statusActivityUtc' ''),
            [string](Get-OrchChatStatusField $row 'lastActivityUtc' ''),
            [string](Get-OrchChatStatusField $row 'lastUtc' '')
        )
        $age = Get-OrchChatStatusAge $last $Context.NowUtc
        $pending = $null
        if (-not [string]::IsNullOrWhiteSpace($name) -and $Context.ByName.ContainsKey($name.ToLowerInvariant())) {
            $pending = $Context.ByName[$name.ToLowerInvariant()]
        }
        $state = 'idle'; $label = 'idle'; $source = 'no-proof'; $verified = $false
        if ($null -ne $pending -and [bool]$pending.Verified) {
            $state = 'running'; $label = 'running'; $source = 'bridge-identity'; $verified = $true
        } elseif ($kind -eq 'lab-run') {
            $done = Test-OrchChatRunCompletion ([string](Get-OrchChatStatusField $row 'run' ''))
            if ($done.ended) {
                $state = 'idle'; $label = [string]$done.status; $source = 'run-record'
            } elseif ($null -ne $age -and $age -le $script:OrchChatActivitySeconds) {
                $state = 'activity'; $label = 'activity (unverified)'; $source = 'log-activity'
            } else {
                $state = 'idle'; $label = 'unverified'; $source = 'no-identity'
            }
        } elseif ($kind -eq 'lab') {
            $state = 'idle'; $label = 'idle'; $source = 'children'
        } elseif ($raw -eq 'waiting') {
            $state = 'waiting'; $label = 'waiting'; $source = 'row'
        } elseif ($raw -in @('activity', 'active')) {
            if ($null -ne $age -and $age -le $script:OrchChatActivitySeconds) {
                $state = 'activity'; $label = 'activity'; $source = 'activity-preserved'
            } else {
                $state = 'idle'; $label = 'unverified'; $source = 'no-identity'
            }
        } elseif ($raw -in @('working', 'running')) {
            if ($null -ne $age -and $age -le $script:OrchChatActivitySeconds) {
                $state = 'activity'; $label = 'activity'; $source = 'transcript-activity'
            } else {
                $state = 'idle'; $label = 'unverified'; $source = 'no-identity'
            }
        } elseif ($raw -eq 'archived') {
            $state = 'archived'; $label = 'archived'; $source = 'row'
        } elseif ($null -ne $age -and $age -le $script:OrchChatActivitySeconds -and
            -not [string]::IsNullOrWhiteSpace([string](Get-OrchChatStatusField $row 'statusActivityUtc' ''))) {
            # A provider activity timestamp is retained evidence across normalization
            # passes; it expires by the same age window and never becomes OS running.
            $state = 'activity'; $label = 'activity'; $source = 'activity-evidence'
        }
        Set-OrchChatStatusField $row 'state' $state
        Set-OrchChatStatusField $row 'verifiedRunning' $verified
        Set-OrchChatStatusField $row 'statusLabel' $label
        Set-OrchChatStatusField $row 'statusSource' $source
        Set-OrchChatStatusField $row 'activityAgeSeconds' $age
        if ($state -eq 'activity' -and -not [string]::IsNullOrWhiteSpace($last)) {
            Set-OrchChatStatusField $row 'statusActivityUtc' $last
        }
        if ($null -ne $pending) {
            Set-OrchChatStatusField $row 'pendingProvider' ([string]$pending.Provider)
            Set-OrchChatStatusField $row 'pendingVerified' ([bool]$pending.Verified)
            Set-OrchChatStatusField $row 'pendingState' ([string]$pending.PendingState)
            Set-OrchChatStatusField $row 'pendingJobId' ([string]$pending.JobId)
            $pendingState = ([string]$pending.PendingState).ToLowerInvariant()
            if (-not [bool]$pending.Verified -and $pendingState -in @('interrupted', 'unknown', 'not-started', 'dispatching')) {
                # Never claim running from mere PID presence. Surface the honest pending
                # state through the existing label/source fields and keep state idle.
                if ($state -eq 'idle') {
                    Set-OrchChatStatusField $row 'statusLabel' $pendingState
                    Set-OrchChatStatusField $row 'statusSource' 'pending-state'
                }
            }
        }
    }
    # Lab parents follow their current children, never the cached AnyRunning flag.
    foreach ($row in $list) {
        if (([string](Get-OrchChatStatusField $row 'kind' '')).ToLowerInvariant() -ne 'lab') { continue }
        $name = [string](Get-OrchChatStatusField $row 'name' '')
        $kids = @()
        if ($children.ContainsKey($name)) { $kids = @($children[$name]) }
        $running = @($kids | Where-Object { [string](Get-OrchChatStatusField $_ 'state' '') -eq 'running' }).Count
        $activity = @($kids | Where-Object { [string](Get-OrchChatStatusField $_ 'state' '') -eq 'activity' }).Count
        $childStamp = Get-OrchChatStatusLatestStamp @($kids | ForEach-Object {
            if ([string](Get-OrchChatStatusField $_ 'state' '') -eq 'activity') { [string](Get-OrchChatStatusField $_ 'statusActivityUtc' '') }
        })
        if (-not [string]::IsNullOrWhiteSpace($childStamp)) { Set-OrchChatStatusField $row 'statusActivityUtc' $childStamp }
        if ($running -gt 0) {
            Set-OrchChatStatusField $row 'state' 'running'; Set-OrchChatStatusField $row 'verifiedRunning' $true
            Set-OrchChatStatusField $row 'statusLabel' 'running'; Set-OrchChatStatusField $row 'statusSource' 'child-identity'
        } elseif ($activity -gt 0) {
            Set-OrchChatStatusField $row 'state' 'activity'; Set-OrchChatStatusField $row 'verifiedRunning' $false
            Set-OrchChatStatusField $row 'statusLabel' 'activity'; Set-OrchChatStatusField $row 'statusSource' 'child-activity'
        } else {
            Set-OrchChatStatusField $row 'state' 'idle'; Set-OrchChatStatusField $row 'verifiedRunning' $false
            Set-OrchChatStatusField $row 'statusLabel' 'idle'; Set-OrchChatStatusField $row 'statusSource' 'children'
        }
    }
    return @($list)
}
