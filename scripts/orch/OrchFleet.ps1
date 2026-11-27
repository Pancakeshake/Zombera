# OrchFleet.ps1 - enqueue, list, tick and cancel for the worker scheduler.
# Windows PowerShell 5.1 only. A tick holds the store lock across its whole decision.

if (-not (Test-Path function:Set-OrchFleetJobField)) { . (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1') }
if (-not (Test-Path function:Read-OrchFleetState)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
if (-not (Test-Path function:Start-OrchFleetRun)) { . (Join-Path $PSScriptRoot 'OrchFleetStart.ps1') }
if (-not (Test-Path function:Complete-OrchFleetJob)) { . (Join-Path $PSScriptRoot 'OrchFleetFinish.ps1') }
if (-not (Test-Path function:Test-OrchManagerWorkerBudget)) { . (Join-Path $PSScriptRoot 'OrchManagerBudget.ps1') }
if (-not (Test-Path function:Resolve-OrchFleetStartReservation)) { . (Join-Path $PSScriptRoot 'OrchFleetRecover.ps1') }
# T20a: an editor booking is validated and recorded here; the mail goes out after the tick lock.
if (-not (Test-Path function:New-OrchFleetEditorBooking)) { . (Join-Path $PSScriptRoot 'OrchFleetBooking.ps1') }
if (-not (Test-Path function:Get-OrchAgentStopInfo)) { $gateModule = Join-Path $PSScriptRoot 'OrchAgents.ps1'; if (Test-Path -LiteralPath $gateModule) { . $gateModule } }
if (-not (Test-Path function:Stop-OrchAgentRuns) -or -not (Test-Path function:Invoke-OrchAgentHeldTick)) { $tickModule = Join-Path $PSScriptRoot 'OrchAgentTick.ps1'; if (Test-Path -LiteralPath $tickModule) { . $tickModule } }

function Invoke-OrchFleetEnqueue {
    param($Parsed, [string] $Root)
    $area = Assert-OrchFleetArea (Require-OrchValue (Require-OrchOpt $Parsed 'area') '-Area')
    $kindOption = [string](Get-OrchOpt $Parsed 'kind')
    $explicitKind = -not [string]::IsNullOrWhiteSpace($kindOption)
    $kind = $kindOption
    $taskType = [string](Get-OrchOpt $Parsed 'tasktype')
    if (-not $explicitKind -and [string]::IsNullOrWhiteSpace($taskType)) { $taskType = 'default' }
    $model = [string](Get-OrchOpt $Parsed 'model')
    $prompt = [string](Get-OrchOpt $Parsed 'prompt')
    $task = [string](Get-OrchOpt $Parsed 'taskfile')
    $priority = 0
    $rawPriority = Get-OrchOpt $Parsed 'priority'
    if (-not [string]::IsNullOrWhiteSpace($rawPriority) -and -not [int]::TryParse($rawPriority, [ref]$priority)) { Throw-Orch 3 'fleet: -Priority must be an integer' }
    $needs = @(Split-OrchFleetList (Get-OrchOpt $Parsed 'needs'))
    foreach ($extra in @($Parsed.Positionals)) { $needs += @(Split-OrchFleetList ([string]$extra)) }
    foreach ($n in $needs) { if ($n -notin @('editor', 'blender', 'tests-heavy', 'text', 'agent')) { Throw-Orch 3 "fleet: -Needs must be editor|blender|tests-heavy|text|agent: $n" } }
    $table = Read-OrchInferenceRouteTable $Root
    $promptChars = -1
    if (-not [string]::IsNullOrWhiteSpace($prompt)) {
        try {
            $promptPath = [IO.Path]::GetFullPath($prompt)
            if ([IO.File]::Exists($promptPath)) { $promptChars = [IO.File]::ReadAllText($promptPath, [Text.Encoding]::UTF8).Length }
        } catch { }
    }
    if ($promptChars -lt 0 -and -not [string]::IsNullOrWhiteSpace($task)) {
        try {
            $taskPath = [IO.Path]::GetFullPath($task)
            if ([IO.File]::Exists($taskPath)) { $promptChars = [IO.File]::ReadAllText($taskPath, [Text.Encoding]::UTF8).Length }
        } catch { }
    }
    $routeProvider = ''
    $routeReason = ''
    if (-not $explicitKind) {
        $route = Resolve-OrchInferenceRoute -TaskType $taskType -Needs (@($needs) -join ',') -PromptChars $promptChars -Root $Root
        $kind = [string]$route.provider
        $routeProvider = [string]$route.provider
        $routeReason = [string]$route.reason
        if ([string]::IsNullOrWhiteSpace($model)) { $model = [string]$route.model }
    } else {
        $routeProvider = $kind
        $routeReason = 'explicit -Kind'
        if ($kind -eq 'ollama' -and (Test-OrchInferenceAgentNeeds $needs)) {
            Throw-Orch 3 "fleet: local ollama can never take an agent task ($area)"
        }
    }
    if (@('deepseek', 'ollama') -notcontains $kind) { Throw-Orch 3 "fleet: -Kind must be deepseek|ollama: $kind" }
    if ($kind -eq 'ollama') {
        if ([string]::IsNullOrWhiteSpace($model)) { $model = [string]$table.local.model }
        if ([string]::IsNullOrWhiteSpace($prompt) -and -not [string]::IsNullOrWhiteSpace($task)) { $prompt = $task }
        $prompt = [IO.Path]::GetFullPath((Require-OrchValue $prompt '-Prompt'))
        if (-not [IO.File]::Exists($prompt)) { Throw-Orch 3 "fleet: prompt file does not exist: $prompt" }
        if ([string]::IsNullOrWhiteSpace($task)) { $task = $prompt }
    } else {
        $task = Require-OrchValue $task '-TaskFile'
    }
    $task = [IO.Path]::GetFullPath($task)
    if (-not [IO.File]::Exists($task)) { Throw-Orch 3 "fleet: task file does not exist: $task" }
    $fleetRoot = Get-OrchFleetRoot (Get-OrchOpt $Parsed 'fleetroot')
    $lock = Enter-OrchLock $Root
    try {
        $state = Read-OrchFleetState $Root
        # D2: an identical reply (or a CLI retry) must not enqueue the same work twice.
        $needKey = (@($needs | Sort-Object) -join '|')
        foreach ($j in @($state.jobs)) {
            if ([string]$j.area -cne $area -or [string]$j.state -notin @('queued', 'starting', 'running')) { continue }
            if ([string]$j.kind -cne $kind) { continue }
            if ([int]$j.priority -ne $priority) { continue }
            if ([string]$j.taskType -cne $taskType) { continue }
            if ($kind -eq 'ollama' -and ([string]$j.model -cne $model -or [string]$j.promptFile -cne $prompt)) { continue }
            if (-not ([string]$j.taskFile).Equals($task, [StringComparison]::OrdinalIgnoreCase)) { continue }
            if ((@($j.needs | Sort-Object) -join '|') -cne $needKey) { continue }
            $id = [string]$j.id
            return (New-OrchOutput "enqueued $id area=$area priority=$priority provider=$routeProvider (duplicate of $id)" ([ordered]@{ id = $id; area = $area; priority = $priority; needs = @($needs); provider = $routeProvider; reason = $routeReason; duplicate = $true }))
        }
        $number = [int]$state.nextId
        if ($number -lt 1) { $number = 1 }
        $state.nextId = $number + 1
        $id = 'job-{0:d4}' -f $number
        $job = [ordered]@{
            id = $id; area = $area; taskFile = $task; priority = $priority; needs = @($needs)
            kind = $kind; model = $model; promptFile = $prompt; resultFile = ''; backend = ''
            taskType = $taskType; routeProvider = $routeProvider; routeReason = $routeReason
            fallbackFrom = ''; fallbackError = ''; fallbackTo = ''; firstError = ''; maxQueueMs = [int]$table.maxQueueMs
            fleetRoot = $fleetRoot; state = 'queued'; created = (Get-OrchUtc); pid = 0; labRoot = ''; runDir = ''
            headerPath = ''; stdoutPath = ''; stderrPath = ''; startedUtc = ''; finishedUtc = ''
            result = ''; runStatus = ''; exitCode = $null; ownershipFail = $false; offeredForLanding = $false
            timedOut = $false; startHung = $false; emptyRun = $false
            filesChanged = @(); signatures = @(); areaFile = ''; digestIds = @(); digestError = ''; ownershipViolations = @()
            lastRefusedReason = ''; refusedUtc = ''; bookingId = ''; cancelled = $false
            startToken = ''; startRequestedUtc = ''
            queueMs = $null; overheadMs = $null; evalTokensPerSec = $null; promptTokens = 0; evalTokens = 0
        }
        $state.jobs = @($state.jobs) + $job
        Write-OrchFleetState $Root $state
        $null = Add-OrchFleetEventRaw $Root 'fleet.enqueued' ([ordered]@{
            id = $id; area = $area; taskFile = $task; priority = $priority; needs = @($needs); fleetRoot = $fleetRoot
            taskType = $taskType; provider = $routeProvider; reason = $routeReason
        })
        Sync-OrchFleetDerived $Root
    } finally { Exit-OrchLock $lock }
    return (New-OrchOutput "enqueued $id area=$area priority=$priority provider=$routeProvider reason=$routeReason" ([ordered]@{ id = $id; area = $area; priority = $priority; needs = @($needs); provider = $routeProvider; reason = $routeReason }))
}

function Invoke-OrchFleetList {
    param([string] $Root)
    $state = Read-OrchFleetState $Root
    $jobs = @(Get-OrchFleetJobs $state)
    $lines = @('id state area priority pid result offered provider kind reason')
    foreach ($j in $jobs) {
        $needs = @($j.needs) -join ','
        $reason = [string]$j.lastRefusedReason
        if ($reason.Length -gt 80) { $reason = $reason.Substring(0, 80) }
        $provider = [string]$j.routeProvider
        if ([string]::IsNullOrWhiteSpace($provider)) { $provider = [string]$j.kind }
        $lines += "$($j.id) $($j.state) $($j.area) $($j.priority) $($j.pid) $($j.result) $([bool]$j.offeredForLanding) $provider $($j.kind) $reason"
        if (-not [string]::IsNullOrWhiteSpace($needs)) { $lines += "  needs=$needs booking=$($j.bookingId)" }
        if (-not [string]::IsNullOrWhiteSpace([string]$j.routeReason)) { $lines += "  route=$($j.routeReason)" }
        if (-not [string]::IsNullOrWhiteSpace([string]$j.fallbackFrom)) { $lines += "  fallbackFrom=$($j.fallbackFrom) error=$($j.fallbackError)" }
        if (-not [string]::IsNullOrWhiteSpace([string]$j.fallbackTo)) { $lines += "  fallbackTo=$($j.fallbackTo) firstError=$($j.firstError)" }
    }
    $summary = Get-OrchFleetSummary $Root
    return (New-OrchOutput $lines ([ordered]@{ jobs = @($jobs); fleet = $summary }))
}

function Set-OrchFleetRefusal {
    param([string] $Root, $Job, [string] $Reason)
    Set-OrchFleetJobField $Job 'lastRefusedReason' $Reason
    Set-OrchFleetJobField $Job 'refusedUtc' (Get-OrchUtc)
    $null = Add-OrchFleetEventRaw $Root 'fleet.refused' ([ordered]@{ id = [string]$Job.id; area = [string]$Job.area; reason = $Reason })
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

function Invoke-OrchFleetTick {
    param([string] $Root)
    # A stop flag or a bridge-launch hold ends every agent in this one tick and starts nothing.
    $stopInfo = $null
    if (Test-Path function:Get-OrchAgentStopInfo) { $stopInfo = Get-OrchAgentStopInfo $Root }
    if ($null -ne $stopInfo -and $stopInfo.Stopped) {
        $stopped = @()
        if (Test-Path function:Stop-OrchAgentRuns) { $stopped = @(Stop-OrchAgentRuns $Root) }
        $held = Invoke-OrchAgentHeldTick -Root $Root -StopInfo $stopInfo
        $summary = Get-OrchFleetSummary $Root
        $lines = @("started=0 refused=$($held.Refused) finished=$($held.Finished) booking=$($held.Booking) recovered=0 lost=0 queued=$($summary.queued) running=$($summary.running)")
        $lines += @($held.EditorText)
        $lines += "stopped: $($stopInfo.Reason) pids=$(@($stopped | Sort-Object -Unique) -join ',')"
        return (New-OrchOutput $lines ([ordered]@{ started=0; refused=$held.Refused; finished=$held.Finished; booking=$held.Booking; recovered=0; lost=0; fleet=$summary; stopped=$true; reason=[string]$stopInfo.Reason; pids=@($stopped) }))
    }
    $started = 0
    $refused = 0
    $finished = 0
    $booking = 0
    $recovered = 0
    $lost = 0
    $recoveredAreas = @{}
    $toStart = @()
    $editorNotes = @()
    $editorText = @()
    $lock = Enter-OrchLock $Root
    try {
        $state = Read-OrchFleetState $Root
        $config = Read-OrchFleetConfig $Root
        $now = [DateTime]::UtcNow
        foreach ($job in @(Get-OrchFleetJobs $state)) {
            if ([string]$job.state -eq 'starting') {
                if ((Get-OrchFleetStartAgeSeconds $job) -gt (Get-OrchFleetStartWindowSeconds)) {
                    $res = Resolve-OrchFleetStartReservation $Root $job
                    $recoveredAreas[[string]$job.area] = [string]$res.Action
                    if ([string]$res.Action -eq 'adopted') { $recovered++ } else { $lost++ }
                }
                continue
            }
            if ([string]$job.state -ne 'running') { continue }
            if (Test-OrchPidAlive ([int]$job.pid)) { continue }
            try {
                $null = Complete-OrchFleetJob $Root $job $state
                $finished++
            } catch {
                $null = Add-OrchFleetEventRaw $Root 'fleet.finish-error' ([ordered]@{
                    id = [string]$job.id; area = [string]$job.area; message = $_.Exception.Message
                })
            }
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
            # A booking request is not a launch: a hold, a full worker cap or a low-RAM
            # sample must not swallow it, or the editor queue never sees the work.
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
            if ($recoveredAreas.ContainsKey([string]$job.area)) {
                Set-OrchFleetRefusal $Root $job "start reservation for $($job.area) was $($recoveredAreas[[string]$job.area]) this tick; retry next tick"
                $refused++; continue
            }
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
            if ([string]$job.kind -eq 'ollama') {
                $loads = @(Get-OrchOllamaBackendLoad -Root $Root -State $state -EditorHeld ([bool]$holdPlay))
                $chosen = Select-OrchOllamaBackend -Backends $loads
                if ($null -eq $chosen) {
                    $maxQueue = 0
                    if ($null -ne $job.PSObject.Properties['maxQueueMs']) { $maxQueue = [int]$job.maxQueueMs }
                    $waitedMs = 0.0
                    try {
                        $created = [DateTime]::Parse([string]$job.created, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)
                        $waitedMs = ($now - $created.ToUniversalTime()).TotalMilliseconds
                    } catch { }
                    if ($maxQueue -gt 0 -and $waitedMs -gt $maxQueue) {
                        $reason = "no free local slot after $([int]$waitedMs) ms > maxQueueMs $maxQueue ms"
                        $fallback = $null
                        try { $fallback = New-OrchFleetFallbackJob -Root $Root -State $state -Job $job -ErrorText $reason } catch { $fallback = $null }
                        Set-OrchFleetJobField $job 'state' 'finished'
                        Set-OrchFleetJobField $job 'finishedUtc' (Get-OrchUtc)
                        Set-OrchFleetJobField $job 'result' 'fail'
                        Set-OrchFleetJobField $job 'runStatus' 'fail'
                        Set-OrchFleetJobField $job 'firstError' $reason
                        Set-OrchFleetJobField $job 'offeredForLanding' $false
                        $null = Add-OrchFleetEventRaw $Root 'fleet.finished' ([ordered]@{
                            id = [string]$job.id; area = [string]$job.area; result = 'fail'; status = 'fail'
                            error = $reason; fallbackTo = [string]$job.fallbackTo
                        })
                        $finished++
                        continue
                    }
                    $waitText = 'forever'
                    if ($maxQueue -gt 0) { $waitText = "$maxQueue ms" }
                    Set-OrchFleetRefusal $Root $job "no free local slot (waits up to $waitText)"; $refused++; continue
                }
                Set-OrchFleetJobField $job 'backend' ([string]$chosen.name)
            }
            $token = [guid]::NewGuid().ToString('N')
            Set-OrchFleetJobField $job 'state' 'starting'
            Set-OrchFleetJobField $job 'startToken' $token
            Set-OrchFleetJobField $job 'startRequestedUtc' (Get-OrchUtc)
            Set-OrchFleetJobField $job 'labRoot' $lab
            $toStart += [pscustomobject]@{ Job = $job; Token = $token; Lab = $lab }
            $workerRemaining--
        }
        Write-OrchFleetState $Root $state
        Sync-OrchFleetDerived $Root
    } finally { Exit-OrchLock $lock }

    # Mail and its own store lock happen after the tick's lock; one note per booking id.
    foreach ($note in @($editorNotes)) {
        $null = Send-OrchFleetBookingNote $Root $note.Job $note.Booking
    }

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
                if ($null -ne $run) {
                    $staleCreated = Get-OrchFleetProcessCreated $Root ([int]$run.pid)
                    $null = Stop-OrchFleetProcessTree -Root $Root -Job $item.Job -RootId ([int]$run.pid) -PidCreated $staleCreated
                }
                continue
            }
            if ($null -ne $run) {
                Set-OrchFleetJobField $job 'state' 'running'
                Set-OrchFleetJobField $job 'pid' ([int]$run.pid)
                Set-OrchFleetJobField $job 'pidCreated' (Get-OrchFleetProcessCreated $Root ([int]$run.pid))
                Set-OrchFleetJobField $job 'labRoot' ([string]$item.Lab)
                Set-OrchFleetJobField $job 'headerPath' ([string]$run.headerPath)
                Set-OrchFleetJobField $job 'stdoutPath' ([string]$run.stdoutPath)
                Set-OrchFleetJobField $job 'stderrPath' ([string]$run.stderrPath)
                Set-OrchFleetJobField $job 'startedUtc' ([string]$run.startedUtc)
                Set-OrchFleetJobField $job 'runDir' ''
                if ($null -ne $run.PSObject.Properties['resultFile']) { Set-OrchFleetJobField $job 'resultFile' ([string]$run.resultFile) }
                Set-OrchFleetJobField $job 'lastRefusedReason' ''
                Set-OrchFleetJobField $job 'refusedUtc' ''
                $null = Add-OrchFleetEventRaw $Root 'fleet.started' ([ordered]@{
                    id = [string]$job.id; area = [string]$job.area; pid = [int]$run.pid; labRoot = [string]$item.Lab; needs = @($job.needs)
                })
                $started++
            } else {
                $fallback = $null
                if ([string]$job.kind -eq 'ollama') {
                    try { $fallback = New-OrchFleetFallbackJob -Root $Root -State $state -Job $job -ErrorText "start failed: $startError" } catch { $fallback = $null }
                }
                if ($null -ne $fallback) {
                    Set-OrchFleetJobField $job 'state' 'finished'
                    Set-OrchFleetJobField $job 'finishedUtc' (Get-OrchUtc)
                    Set-OrchFleetJobField $job 'result' 'fail'
                    Set-OrchFleetJobField $job 'runStatus' 'fail'
                    Set-OrchFleetJobField $job 'firstError' "start failed: $startError"
                    Set-OrchFleetJobField $job 'offeredForLanding' $false
                    $null = Add-OrchFleetEventRaw $Root 'fleet.finished' ([ordered]@{
                        id = [string]$job.id; area = [string]$job.area; result = 'fail'; status = 'fail'
                        error = "start failed: $startError"; fallbackTo = [string]$job.fallbackTo
                    })
                } else {
                    Set-OrchFleetJobField $job 'state' 'queued'
                    Set-OrchFleetRefusal $Root $job "start failed: $startError"
                }
                $refused++
            }
            Write-OrchFleetState $Root $state
            Sync-OrchFleetDerived $Root
        } finally { Exit-OrchLock $lock }
    }
    $state = Read-OrchFleetState $Root
    $summary = Get-OrchFleetSummary $Root
    $lines = @("started=$started refused=$refused finished=$finished booking=$booking recovered=$recovered lost=$lost queued=$($summary.queued) running=$($summary.running)")
    $lines += @($editorText)
    foreach ($j in @(Get-OrchFleetJobs $state | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_.lastRefusedReason) })) {
        $lines += "refused $($j.id) $($j.area): $($j.lastRefusedReason)"
    }
    return (New-OrchOutput $lines ([ordered]@{ started = $started; refused = $refused; finished = $finished; booking = $booking; recovered = $recovered; lost = $lost; fleet = $summary }))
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
            if ([string]$job.area -ne $area) { continue }
            if ([string]$job.state -eq 'running') {
                Set-OrchFleetJobField $job 'cancelled' $true
                $stopped += @(Stop-OrchFleetProcessTree -Root $Root -Job $job)
                $count++
                $null = Complete-OrchFleetJob $Root $job $state
            } elseif ([string]$job.state -eq 'booking-refused') {
                Set-OrchFleetJobField $job 'cancelled' $true
                Set-OrchFleetJobField $job 'state' 'cancelled'
                Set-OrchFleetJobField $job 'finishedUtc' (Get-OrchUtc)
                $null = Add-OrchFleetEventRaw $Root 'fleet.cancelled' ([ordered]@{ id = [string]$job.id; area = [string]$job.area })
                $count++
            }
        }
        if ($count -eq 0) { Throw-Orch 2 "fleet: no running or refused job in area $area" }
        Write-OrchFleetState $Root $state
        Sync-OrchFleetDerived $Root
        $lines = @("cancelled $area jobs=$count pids=$(@($stopped | Sort-Object -Unique) -join ',')")
        return (New-OrchOutput $lines ([ordered]@{ area = $area; jobs = $count; pids = @($stopped | Sort-Object -Unique) }))
    } finally { Exit-OrchLock $lock }
}

function Invoke-OrchFleetCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root, [string] $Actor = '')
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        'enqueue' { return (Invoke-OrchFleetEnqueue $parsed $Root) }
        'list' { return (Invoke-OrchFleetList $Root) }
        'tick' { return (Invoke-OrchFleetTick $Root) }
        'cancel' { return (Invoke-OrchFleetCancel $parsed $Root) }
        'land' { return (Invoke-OrchFleetLand $parsed $Root $Actor) }
        default { Throw-Orch 3 "usage: unknown fleet verb '$Verb'" }
    }
}
