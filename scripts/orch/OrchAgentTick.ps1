# OrchAgentTick.ps1 - one agent tick: stop flag/hold, fleet tick, then mailbox resumption.
# Windows PowerShell 5.1 only. Stop runs by their own recorded PID tree, never by name.

function Get-OrchAgentTickAddresses {
    param([string] $Root)
    $roster = Read-OrchAgentRoster $Root
    return @($roster.agents | ForEach-Object { [string]$_.address })
}

# Ends every recorded agent run (mail active record and fleet job) within this one call.
function Stop-OrchAgentRuns {
    param([string] $Root, [string] $Reason = 'stop flag')
    $agents = @(Get-OrchAgentTickAddresses $Root)
    $stopped = @()
    $now = Get-OrchUtc
    foreach ($address in $agents) {
        $active = Get-OrchMailActive $Root $address
        if ($null -eq $active -or [int]$active.pid -le 0) { continue }
        $identity = ''
        if ($null -ne $active.PSObject.Properties['pidCreated']) { $identity = [string]$active.pidCreated }
        # The shared proof stops only an exact identity match while holding the process
        # handle. A reused PID, a missing identity and a live legacy record stop nothing.
        $result = Stop-OrchMailRecordedProcess -Root $Root -ProcessId ([int]$active.pid) -PidCreated $identity
        $pids = @($result.Stopped | ForEach-Object { [int]$_ })
        if ($pids.Count -gt 0) {
            $stopped += $pids
            $runDir = [string]$active.runDir
            if (-not [string]::IsNullOrWhiteSpace($runDir) -and [IO.Directory]::Exists($runDir)) {
                $text = "stopped-for-agents`r`nutc=$now`r`naddress=$address`r`nreason=$Reason`r`npid=$($active.pid)`r`npids=$($pids -join ',')`r`n"
                try { [IO.File]::WriteAllText((Join-Path $runDir 'stopped-for-agents.txt'), $text, (New-Object Text.UTF8Encoding($false))) } catch { }
            }
            Clear-OrchMailActive $Root $address -ExpectedRecord $active
        } elseif ($result.State -in @('dead', 'reused')) {
            # The recorded worker is gone or its PID now belongs to an unrelated process.
            Clear-OrchMailActive $Root $address -ExpectedRecord $active
        }
    }

    $jobPids = @()
    $jobStops = @()
    $lock = Enter-OrchLock $Root
    try {
        $state = Read-OrchFleetState $Root
        $changed = $false
        foreach ($job in @(Get-OrchFleetJobs $state)) {
            if ($agents -notcontains [string]$job.area) { continue }
            if ([string]$job.state -notin @('running', 'starting')) { continue }
            $procId = [int]$job.pid
            if ($procId -gt 0) { $jobPids += $procId }
            $jobStops += $job
            $job.cancelled = $true
            $job.state = 'cancelled'
            $job.runStatus = 'cancelled'
            $job.finishedUtc = $now
            $job.offeredForLanding = $false
            $changed = $true
            $null = Add-OrchFleetEventRaw $Root 'fleet.cancelled' ([ordered]@{ id = [string]$job.id; area = [string]$job.area; reason = $Reason })
            if (-not [string]::IsNullOrWhiteSpace([string]$job.labRoot) -and [IO.Directory]::Exists([string]$job.labRoot)) {
                try {
                    [IO.File]::WriteAllText((Join-Path ([string]$job.labRoot) 'stopped-for-agents.txt'),
                        "stopped-for-agents`r`nutc=$now`r`narea=$($job.area)`r`nreason=$Reason`r`npid=$procId`r`n",
                        (New-Object Text.UTF8Encoding($false)))
                } catch { }
            }
        }
        if ($changed) {
            Write-OrchFleetState $Root $state
            $store = Read-OrchStore $Root
            if ($store.Health -eq 'ok') {
                $events = @($store.Events)
                $seq = 1
                if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
                $event = [ordered]@{ seq = $seq; utc = $now; actor = 'agents'; cmd = 'agents.stopped'; reason = $Reason; pids = @($stopped + $jobPids) }
                Add-OrchEvent -Root $Root -Event $event
                $events += $event
                $derived = ConvertTo-OrchState -Events $events -Health 'ok'
                Write-OrchDerived -Root $Root -State $derived -Events $events -Health 'ok'
            }
        }
    } finally { Exit-OrchLock $lock }

    foreach ($job in @($jobStops)) {
        $procId = [int]$job.pid
        if ($procId -le 0 -or -not (Test-OrchPidAlive $procId)) { continue }
        # The fleet stop verifies the job's recorded pidCreated: an old record stops nothing.
        $stopped += @(Stop-OrchFleetProcessTree -Root $Root -Job $job)
    }
    return @($stopped | Sort-Object -Unique)
}

# One tick under a stop flag or bridge-launch hold: finish dead runs, book editor
# work, refuse every launch. The caller has already stopped the agent runs.
function Invoke-OrchAgentHeldTick {
    param([string] $Root, $StopInfo)
    $booking = 0; $finished = 0; $refused = 0
    $editorNotes = @(); $editorText = @()
    $lock = Enter-OrchLock $Root
    try {
        $state = Read-OrchFleetState $Root
        # A held tick still finishes runs that died, so their fallback work is not lost.
        foreach ($job in @(Get-OrchFleetJobs $state)) {
            if ([string]$job.state -ne 'running' -or (Test-OrchPidAlive ([int]$job.pid))) { continue }
            try {
                $null = Complete-OrchFleetJob $Root $job $state
                $finished++
            } catch {
                $null = Add-OrchFleetEventRaw $Root 'fleet.finish-error' ([ordered]@{
                    id = [string]$job.id; area = [string]$job.area; message = $_.Exception.Message
                })
            }
        }
        foreach ($job in @(Get-OrchFleetJobs $state)) {
            if ([string]$job.state -ne 'queued') { continue }
            # A booking request is not a launch: a hold or stop flag must not swallow it.
            if (@($job.needs) -contains 'editor') {
                $book = New-OrchFleetEditorBooking $Root $job
                if ([bool]$book.Refused) {
                    $refused++
                    $editorText += [string]$book.Text
                } else {
                    $booking++
                    $editorText += [string]$book.Text
                    $editorNotes += [pscustomobject]@{ Job = $job; Booking = $book }
                }
                continue
            }
            Set-OrchFleetRefusal $Root $job "agents stopped: $($StopInfo.Reason)"
            $refused++
        }
        Write-OrchFleetState $Root $state
        Sync-OrchFleetDerived $Root
    } finally { Exit-OrchLock $lock }
    foreach ($note in @($editorNotes)) { $null = Send-OrchFleetBookingNote $Root $note.Job $note.Booking }
    return [pscustomobject]@{ Refused = $refused; Finished = $finished; Booking = $booking; EditorText = @($editorText) }
}

function Invoke-OrchAgentTick {
    param([string] $Root)
    $stopInfo = Get-OrchAgentStopInfo $Root
    if ($null -ne $stopInfo -and [bool]$stopInfo.Stopped) {
        $pids = @(Stop-OrchAgentRuns $Root ([string]$stopInfo.Reason))
        $text = "agents stopped: $($stopInfo.Reason); resumes=0"
        if ($pids.Count -gt 0) { $text += "; pids=$($pids -join ',')" }
        return (New-OrchOutput $text ([ordered]@{ stopped = $true; reason = [string]$stopInfo.Reason; resumes = 0; pids = @($pids) }))
    }

    if (-not (Test-Path function:Invoke-OrchFleetTick)) { . (Join-Path $PSScriptRoot 'OrchFleet.ps1') }
    $fleet = Invoke-OrchFleetTick $Root
    $lines = @()
    if ($null -ne $fleet -and -not [string]::IsNullOrWhiteSpace([string]$fleet.Text)) { $lines += @($fleet.Text -split "`r?`n") }
    $resumes = 0
    $roster = Read-OrchAgentRoster $Root
    foreach ($entry in @($roster.agents)) {
        $address = [string]$entry.address
        $counts = Get-OrchMailCounts $Root $address
        if ([int]$counts.pending -le 0) { continue }
        $result = Invoke-OrchMailDeliver -Root $Root -To $address -DshEntry $env:ORCH_MAIL_DSH_ENTRY
        foreach ($line in @($result.Text -split "`r?`n")) {
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            $lines += $line
            if ($line -match ': delivered$') { $resumes++ }
        }
    }
    foreach ($entry in @($roster.claude)) {
        $address = [string]$entry.address
        $counts = Get-OrchMailCounts $Root $address
        if ([int]$counts.pending -gt 0) { $lines += "${address}: claude queued, not woken pending=$($counts.pending)" }
    }
    $lines += "resumes=$resumes"
    return (New-OrchOutput ($lines -join "`r`n") ([ordered]@{ stopped = $false; reason = ''; resumes = $resumes; fleet = $(if ($null -ne $fleet) { $fleet.Data } else { $null }) }))
}

# Providers, loaded after our functions so a provider that dot-sources this file is a no-op.
if (-not (Test-Path function:Read-OrchAgentRoster) -or
    -not (Test-Path function:Get-OrchAgentStopInfo)) {
    . (Join-Path $PSScriptRoot 'OrchAgents.ps1')
}
if (-not (Test-Path function:Read-OrchStore) -or
    -not (Test-Path function:Read-OrchFleetState)) {
    . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1')
}
if (-not (Test-Path function:Get-OrchMailActive) -or
    -not (Test-Path function:Invoke-OrchMailDeliver)) {
    . (Join-Path $PSScriptRoot 'OrchMailCommand.ps1')
}
if (-not (Test-Path function:Stop-OrchMailRecordedProcess)) {
    . (Join-Path $PSScriptRoot 'OrchMailIdentity.ps1')
}
if (-not (Test-Path function:Stop-OrchFleetProcessTree)) {
    . (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1')
}
