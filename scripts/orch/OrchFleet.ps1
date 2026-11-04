# OrchFleet.ps1 - enqueue, list, tick and cancel for the worker scheduler.
# Windows PowerShell 5.1 only. A tick holds the store lock across its whole decision.

if (-not (Get-Command Read-OrchFleetState -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
if (-not (Get-Command Start-OrchFleetRun -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchFleetStart.ps1') }
if (-not (Get-Command Complete-OrchFleetJob -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchFleetFinish.ps1') }
if (-not (Get-Command Test-OrchManagerWorkerBudget -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchManagerBudget.ps1') }

function Invoke-OrchFleetEnqueue {
    param($Parsed, [string] $Root)
    $area = Assert-OrchFleetArea (Require-OrchValue (Require-OrchOpt $Parsed 'area') '-Area')
    $task = Require-OrchValue (Require-OrchOpt $Parsed 'taskfile') '-TaskFile'
    $task = [IO.Path]::GetFullPath($task)
    if (-not [IO.File]::Exists($task)) { Throw-Orch 3 "fleet: task file does not exist: $task" }
    $priority = 0
    $rawPriority = Get-OrchOpt $Parsed 'priority'
    if (-not [string]::IsNullOrWhiteSpace($rawPriority) -and -not [int]::TryParse($rawPriority, [ref]$priority)) { Throw-Orch 3 'fleet: -Priority must be an integer' }
    $needs = @(Split-OrchFleetList (Get-OrchOpt $Parsed 'needs'))
    foreach ($extra in @($Parsed.Positionals)) { $needs += @(Split-OrchFleetList ([string]$extra)) }
    foreach ($n in $needs) { if ($n -notin @('editor', 'blender', 'tests-heavy')) { Throw-Orch 3 "fleet: -Needs must be editor|blender|tests-heavy: $n" } }
    $fleetRoot = Get-OrchFleetRoot (Get-OrchOpt $Parsed 'fleetroot')
    $lock = Enter-OrchLock $Root
    try {
        $state = Read-OrchFleetState $Root
        $number = [int]$state.nextId
        if ($number -lt 1) { $number = 1 }
        $state.nextId = $number + 1
        $id = 'job-{0:d4}' -f $number
        $job = [ordered]@{
            id = $id; area = $area; taskFile = $task; priority = $priority; needs = @($needs)
            fleetRoot = $fleetRoot; state = 'queued'; created = (Get-OrchUtc); pid = 0; labRoot = ''; runDir = ''
            headerPath = ''; stdoutPath = ''; stderrPath = ''; startedUtc = ''; finishedUtc = ''
            result = ''; runStatus = ''; exitCode = $null; ownershipFail = $false; offeredForLanding = $false
            filesChanged = @(); signatures = @(); areaFile = ''; digestIds = @(); digestError = ''; ownershipViolations = @()
            lastRefusedReason = ''; refusedUtc = ''; bookingId = ''; cancelled = $false
            startToken = ''; startRequestedUtc = ''
        }
        $state.jobs = @($state.jobs) + $job
        Write-OrchFleetState $Root $state
        $null = Add-OrchFleetEventRaw $Root 'fleet.enqueued' ([ordered]@{
            id = $id; area = $area; taskFile = $task; priority = $priority; needs = @($needs); fleetRoot = $fleetRoot
        })
        Sync-OrchFleetDerived $Root
    } finally { Exit-OrchLock $lock }
    return (New-OrchOutput "enqueued $id area=$area priority=$priority" ([ordered]@{ id = $id; area = $area; priority = $priority; needs = @($needs) }))
}

function Invoke-OrchFleetList {
    param([string] $Root)
    $state = Read-OrchFleetState $Root
    $jobs = @(Get-OrchFleetJobs $state)
    $lines = @('id state area priority pid result offered reason')
    foreach ($j in $jobs) {
        $needs = @($j.needs) -join ','
        $reason = [string]$j.lastRefusedReason
        if ($reason.Length -gt 80) { $reason = $reason.Substring(0, 80) }
        $lines += "$($j.id) $($j.state) $($j.area) $($j.priority) $($j.pid) $($j.result) $([bool]$j.offeredForLanding) $reason"
        if (-not [string]::IsNullOrWhiteSpace($needs)) { $lines += "  needs=$needs booking=$($j.bookingId)" }
    }
    $summary = Get-OrchFleetSummary $Root
    return (New-OrchOutput $lines ([ordered]@{ jobs = @($jobs); fleet = $summary }))
}

function Set-OrchFleetRefusal {
    param([string] $Root, $Job, [string] $Reason)
    $Job.lastRefusedReason = $Reason
    $Job.refusedUtc = (Get-OrchUtc)
    $null = Add-OrchFleetEventRaw $Root 'fleet.refused' ([ordered]@{ id = [string]$Job.id; area = [string]$Job.area; reason = $Reason })
}

function New-OrchFleetEditorBooking {
    param([string] $Root, $Job)
    $id = 'fleet-' + [string]$Job.id
    $null = Add-OrchFleetEventRaw $Root 'queue.book' ([ordered]@{
        id = $id; owner = [string]$Job.area; kind = 'editor'; booking = [string]$Job.taskFile
        note = 'fleet booking request'
    })
    $Job.state = 'booking'
    $Job.bookingId = $id
    return $id
}

function Get-OrchFleetAliveJobs {
    param($State)
    return @(Get-OrchFleetJobs $State | Where-Object { [string]$_.state -eq 'running' -and (Test-OrchPidAlive ([int]$_.pid)) })
}

# A job reserved by a tick but not yet started is counted too, so two concurrent
# ticks cannot both fill the last worker slot. A stale reservation is recovered.
function Get-OrchFleetReservedJobs {
    param($State)
    $now = [DateTime]::UtcNow
    $list = @()
    foreach ($j in @(Get-OrchFleetJobs $State)) {
        if ([string]$j.state -eq 'running' -and (Test-OrchPidAlive ([int]$j.pid))) { $list += $j; continue }
        if ([string]$j.state -ne 'starting') { continue }
        $age = 0.0
        try {
            $when = [DateTime]::Parse([string]$j.startRequestedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)
            $age = ($now - $when.ToUniversalTime()).TotalSeconds
        } catch { $age = 0 }
        if ($age -le 300) { $list += $j }
    }
    return @($list)
}

function Get-OrchFleetCandidateJobs {
    param($State)
    return @(Get-OrchFleetJobs $State | Where-Object { [string]$_.state -eq 'queued' } |
        Sort-Object @{ Expression = { [int]$_.priority }; Descending = $true }, @{ Expression = { [string]$_.created }; Descending = $false })
}

function Set-OrchFleetField {
    param($Job, [string] $Name, $Value)
    if ($null -eq $Job.PSObject.Properties[$Name]) { $Job | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force }
    $Job.$Name = $Value
}

function Invoke-OrchFleetTick {
    param([string] $Root)
    $started = 0
    $refused = 0
    $finished = 0
    $booking = 0
    $toStart = @()
    $lock = Enter-OrchLock $Root
    try {
        $state = Read-OrchFleetState $Root
        $config = Read-OrchFleetConfig $Root
        $now = [DateTime]::UtcNow
        foreach ($job in @(Get-OrchFleetJobs $state)) {
            if ([string]$job.state -eq 'starting') {
                $age = 0.0
                try {
                    $when = [DateTime]::Parse([string]$job.startRequestedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)
                    $age = ($now - $when.ToUniversalTime()).TotalSeconds
                } catch { }
                if ($age -gt 300) { $job.state = 'queued'; Set-OrchFleetRefusal $Root $job 'start reservation timed out'; $refused++ }
                continue
            }
            if ([string]$job.state -ne 'running') { continue }
            if (Test-OrchPidAlive ([int]$job.pid)) { continue }
            $null = Complete-OrchFleetJob $Root $job
            $finished++
        }
        $gate = Get-OrchGate -StateRoot $Root
        $sample = Get-OrchFleetResourceSample $Root $config
        $resourceReason = ''
        if ($null -ne $sample.freeRamGB -and [double]$sample.freeRamGB -lt [double]$config.minFreeGB) {
            $resourceReason = "low free RAM $($sample.freeRamGB) GB < $($config.minFreeGB) GB"
        } elseif ($null -ne $sample.cpuPct -and [double]$sample.cpuPct -gt [double]$config.maxCpuPct) {
            $resourceReason = "CPU $($sample.cpuPct)% > $($config.maxCpuPct)%"
        }
        $holdLaunch = $gate.holds.ContainsKey('bridge-launch')
        $holdBlender = $gate.holds.ContainsKey('blender')
        $holdPlay = ($gate.holds.ContainsKey('editor') -or $null -ne $gate.holder)
        $blenderAlive = Test-OrchBlenderAlive
        $workerBudget = Test-OrchManagerWorkerBudget $Root
        $workerRemaining = [int]$workerBudget.remaining
        if ($workerRemaining -le 0) {
            $question = "Manager budget refused: $($workerBudget.reason). Raise the limit, or accept the pause?"
            $null = Add-OrchManagerDecisionLocked $Root 'budget-workers' $question 'manager-budget'
        }
        $queue = @(Get-OrchFleetCandidateJobs $state)
        foreach ($job in $queue) {
            if ($holdLaunch) { Set-OrchFleetRefusal $Root $job 'hold bridge-launch is set'; $refused++; continue }
            if ($resourceReason) { Set-OrchFleetRefusal $Root $job $resourceReason; $refused++; continue }
            if ($workerRemaining -le 0) {
                $question = "Manager budget refused: $($workerBudget.reason). Raise the limit, or accept the pause?"
                $null = Add-OrchManagerDecisionLocked $Root 'budget-workers' $question 'manager-budget'
                Set-OrchFleetRefusal $Root $job $workerBudget.reason
                $refused++
                continue
            }
            $reserved = @(Get-OrchFleetReservedJobs $state)
            if ($reserved.Count -ge [int]$config.maxWorkers) { Set-OrchFleetRefusal $Root $job "max workers $($config.maxWorkers) reached"; $refused++; continue }
            if (@($job.needs) -contains 'editor') {
                $id = New-OrchFleetEditorBooking $Root $job
                Set-OrchFleetRefusal $Root $job "needs editor: booking request $id"
                $booking++; $refused++
                continue
            }
            $sameArea = @($reserved | Where-Object { [string]$_.area -eq [string]$job.area })
            if ($sameArea.Count -gt 0) { Set-OrchFleetRefusal $Root $job "one run per area: $($job.area)"; $refused++; continue }
            $heavyCount = @($reserved | Where-Object { @($_.needs) -contains 'tests-heavy' }).Count
            if ((@($job.needs) -contains 'tests-heavy') -and $heavyCount -ge [int]$config.maxHeavy) {
                Set-OrchFleetRefusal $Root $job "tests-heavy cap $($config.maxHeavy) reached"; $refused++; continue
            }
            if (@($job.needs) -contains 'blender') {
                if ($blenderAlive) { Set-OrchFleetRefusal $Root $job 'a Blender process is alive'; $refused++; continue }
                if ($holdBlender) { Set-OrchFleetRefusal $Root $job 'hold blender is set'; $refused++; continue }
                if ($holdPlay) { Set-OrchFleetRefusal $Root $job 'play-slot hold is set'; $refused++; continue }
            }
            $jobGlobs = @(Get-OrchAreaGlobs $Root ([string]$job.area))
            $overlap = ''
            foreach ($run in $reserved) {
                $runGlobs = @(Get-OrchAreaGlobs $Root ([string]$run.area))
                foreach ($g1 in $jobGlobs) {
                    foreach ($g2 in $runGlobs) {
                        if (Test-OrchGlobOverlap $g1 $g2) { $overlap = [string]$run.area; break }
                    }
                    if ($overlap) { break }
                }
                if ($overlap) { break }
            }
            if ($overlap) { Set-OrchFleetRefusal $Root $job "ownership overlap with area '$overlap'"; $refused++; continue }
            $lab = Resolve-OrchFleetLabPath $Root $job
            if ([string]::IsNullOrWhiteSpace($lab) -or -not [IO.Directory]::Exists($lab) -or $null -eq (Read-OrchLabInfo $lab)) {
                Set-OrchFleetRefusal $Root $job "no lab for area $($job.area)"; $refused++; continue
            }
            $token = [guid]::NewGuid().ToString('N')
            Set-OrchFleetField $job 'state' 'starting'
            Set-OrchFleetField $job 'startToken' $token
            Set-OrchFleetField $job 'startRequestedUtc' (Get-OrchUtc)
            Set-OrchFleetField $job 'labRoot' $lab
            $toStart += [pscustomobject]@{ Job = $job; Token = $token; Lab = $lab }
            $workerRemaining--
        }
        Write-OrchFleetState $Root $state
        Sync-OrchFleetDerived $Root
    } finally { Exit-OrchLock $lock }

    # The store lock is not held while a bridge starts: its mailbox registration needs it.
    # The starting state is the reservation, so a concurrent tick counts this slot.
    foreach ($item in @($toStart)) {
        $run = $null
        $startError = ''
        try { $run = Start-OrchFleetRun $Root $item.Job ([string]$item.Lab) }
        catch { $startError = $_.Exception.Message }
        $lock = Enter-OrchLock $Root
        try {
            $state = Read-OrchFleetState $Root
            $job = Find-OrchFleetJob $state ([string]$item.Job.id)
            if ($null -eq $job -or [string]$job.state -ne 'starting' -or [string]$job.startToken -ne [string]$item.Token) {
                if ($null -ne $run) { $null = Stop-OrchFleetProcessTree ([int]$run.pid) }
                continue
            }
            if ($null -ne $run) {
                Set-OrchFleetField $job 'state' 'running'
                Set-OrchFleetField $job 'pid' ([int]$run.pid)
                Set-OrchFleetField $job 'labRoot' ([string]$item.Lab)
                Set-OrchFleetField $job 'headerPath' ([string]$run.headerPath)
                Set-OrchFleetField $job 'stdoutPath' ([string]$run.stdoutPath)
                Set-OrchFleetField $job 'stderrPath' ([string]$run.stderrPath)
                Set-OrchFleetField $job 'startedUtc' ([string]$run.startedUtc)
                Set-OrchFleetField $job 'runDir' ''
                Set-OrchFleetField $job 'lastRefusedReason' ''
                Set-OrchFleetField $job 'refusedUtc' ''
                $null = Add-OrchFleetEventRaw $Root 'fleet.started' ([ordered]@{
                    id = [string]$job.id; area = [string]$job.area; pid = [int]$run.pid; labRoot = [string]$item.Lab; needs = @($job.needs)
                })
                $started++
            } else {
                Set-OrchFleetField $job 'state' 'queued'
                Set-OrchFleetRefusal $Root $job "start failed: $startError"
                $refused++
            }
            Write-OrchFleetState $Root $state
            Sync-OrchFleetDerived $Root
        } finally { Exit-OrchLock $lock }
    }
    $state = Read-OrchFleetState $Root
    $summary = Get-OrchFleetSummary $Root
    $lines = @("started=$started refused=$refused finished=$finished booking=$booking queued=$($summary.queued) running=$($summary.running)")
    foreach ($j in @(Get-OrchFleetJobs $state | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_.lastRefusedReason) })) {
        $lines += "refused $($j.id) $($j.area): $($j.lastRefusedReason)"
    }
    return (New-OrchOutput $lines ([ordered]@{ started = $started; refused = $refused; finished = $finished; booking = $booking; fleet = $summary }))
}

function Stop-OrchFleetProcessTree {
    param([int] $RootId)
    if ($RootId -le 0 -or $RootId -eq $PID) { return @() }
    $all = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)
    $chain = New-Object System.Collections.ArrayList
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($RootId)
    while ($queue.Count -gt 0) {
        $id = [int]$queue.Dequeue()
        [void]$chain.Add($id)
        foreach ($p in $all) { if ([int]$p.ParentProcessId -eq $id) { $queue.Enqueue([int]$p.ProcessId) } }
    }
    $chain.Reverse()
    foreach ($id in $chain) { try { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue } catch { } }
    return @($chain)
}

function Invoke-OrchFleetCancel {
    param($Parsed, [string] $Root)
    $area = Assert-OrchFleetArea (Require-OrchValue (Require-OrchOpt $Parsed 'area') '-Area')
    $lock = Enter-OrchLock $Root
    try {
        $state = Read-OrchFleetState $Root
        $stopped = @()
        $count = 0
        foreach ($job in @(Get-OrchFleetJobs $state)) {
            if ([string]$job.area -ne $area -or [string]$job.state -ne 'running') { continue }
            $job.cancelled = $true
            $stopped += @(Stop-OrchFleetProcessTree ([int]$job.pid))
            $count++
            $null = Complete-OrchFleetJob $Root $job
        }
        if ($count -eq 0) { Throw-Orch 2 "fleet: no running job in area $area" }
        Write-OrchFleetState $Root $state
        Sync-OrchFleetDerived $Root
        $lines = @("cancelled $area jobs=$count pids=$(@($stopped | Sort-Object -Unique) -join ',')")
        return (New-OrchOutput $lines ([ordered]@{ area = $area; jobs = $count; pids = @($stopped | Sort-Object -Unique) }))
    } finally { Exit-OrchLock $lock }
}

function Invoke-OrchFleetCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        'enqueue' { return (Invoke-OrchFleetEnqueue $parsed $Root) }
        'list' { return (Invoke-OrchFleetList $Root) }
        'tick' { return (Invoke-OrchFleetTick $Root) }
        'cancel' { return (Invoke-OrchFleetCancel $parsed $Root) }
        default { Throw-Orch 3 "usage: unknown fleet verb '$Verb'" }
    }
}
