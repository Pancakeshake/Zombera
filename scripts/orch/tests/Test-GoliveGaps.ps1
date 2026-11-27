# Test-GoliveGaps.ps1 - T19b must-detects for GO-LIVE gaps 8, 10, 12 and 13.
# Dot-sourced by Test-Managers.ps1, which owns New-Case, Invoke-Orch, Invoke-Router
# and the failure counters. Every state root stays under the lab test-state.
# Windows PowerShell 5.1 only; every launcher, mailbox and editor is fake.

function Get-GapEvent([string] $State, [string] $Command) {
    return @(Get-Events $State | Where-Object { [string]$_.cmd -eq $Command })
}
function Get-GapJob([string] $State, [string] $Id) {
    foreach ($j in @(Get-Jobs $State)) { if ([string]$j.id -eq $Id) { return $j } }
    return $null
}
function Set-GapFleetConfig([string] $State) {
    Write-Json (Join-Path $State 'fleet\config.json') ([ordered]@{
        maxWorkers = 10; maxHeavy = 3; minFreeGB = 0; maxCpuPct = 100
    })
}
function New-GapFleetJob {
    param(
        [string] $Id, [string] $Area, [string] $TaskFile, [int] $Priority,
        [string] $Lab, [string] $StartUtc, [string] $JobState = 'queued',
        [int] $PidValue = 0, [string] $RunDir = '', [string] $StartToken = '', [string] $FleetRoot = ''
    )
    $utc = [DateTime]::UtcNow
    return [ordered]@{
        id = $Id; area = $Area; taskFile = $TaskFile; priority = $Priority; needs = @()
        kind = 'deepseek'; model = ''; promptFile = ''; resultFile = ''; backend = ''
        taskType = ''; routeProvider = ''; routeReason = ''; fallbackFrom = ''
        fallbackError = ''; fallbackTo = ''; firstError = ''; maxQueueMs = 60000
        fleetRoot = $FleetRoot; state = $JobState; created = $utc.AddMinutes(-30).ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
        pid = $PidValue; labRoot = $Lab; runDir = $RunDir; headerPath = ''; stdoutPath = ''
        stderrPath = ''; startedUtc = ''; finishedUtc = ''; result = ''; runStatus = ''
        exitCode = $null; ownershipFail = $false; offeredForLanding = $false
        timedOut = $false; startHung = $false; emptyRun = $false
        filesChanged = @(); signatures = @(); areaFile = ''; digestIds = @()
        digestError = ''; ownershipViolations = @(); lastRefusedReason = ''
        refusedUtc = ''; bookingId = ''; cancelled = $false
        startToken = $StartToken; startRequestedUtc = $StartUtc
        queueMs = $null; overheadMs = $null; evalTokensPerSec = $null
        promptTokens = 0; evalTokens = 0
    }
}
function Set-GapFleetState([string] $State, $Jobs, [int] $NextId = 3) {
    Write-Json (Join-Path $State 'fleet\state.json') ([ordered]@{
        version = 1; nextId = $NextId; jobs = @($Jobs)
    })
}
function Wait-GapJobFinished([string] $State, [string] $JobId, [hashtable] $Vars = @{}, [int] $Tries = 80) {
    $job = $null
    for ($i = 0; $i -lt $Tries; $i++) {
        $job = Get-GapJob $State $JobId
        if ($null -ne $job -and [string]$job.state -eq 'finished') { return $job }
        Start-Sleep -Milliseconds 200
        $null = Invoke-Orch $State @('fleet', 'tick') $Vars
    }
    return (Get-GapJob $State $JobId)
}

function Test-Gap8QueueGo {
    $case = New-Case 'gap8-queue-go'
    $null = Enable-DeepSeek $case.State

    # The manager action refuses a booking with no runner and no gates.
    $bad = Join-Path $case.Lab 'bookings\g8-bad.md'
    Write-Text $bad "# no gate`n"
    $bookBad = Invoke-Orch $case.State @('queue', 'book', 'g8-bad', '-Owner', 'area-one', '-Kind', 'editor', '-Booking', $bad, '-Actor', 'user')
    Set-Final '{"actions":[{"action":"queue-go","bookingId":"g8-bad"}]}'
    $mgrTick = Invoke-Router $case.State @{ ORCH_TEST_MANAGER_PREFLIGHT = 'pass' }
    $mgr = @(Get-GapEvent $case.State 'manager.refused' | Where-Object { [string]$_.reason -match '(?i)runner|gate' })
    $mgrReason = ''
    if ($mgr.Count -ge 1) { $mgrReason = [string]$mgr[0].reason }
    Check 'the bad booking reaches the manager with a runner/gate refusal' ($bookBad.exit -eq 0 -and $mgrTick.exit -eq 0 -and $mgr.Count -ge 1) "book=$($bookBad.exit) tick=$($mgrTick.exit) reason=$mgrReason $($mgrTick.err)"

    # Gate 8: the CLI must refuse with exactly the manager's message.
    $cli = Invoke-Orch $case.State @('queue', 'go', 'g8-bad', '-Actor', 'user')
    MustDetect 'the CLI queue-go exits non-zero for the booking the manager refused' ($cli.exit -ne 0) "exit=$($cli.exit) out=$($cli.out) err=$($cli.err)"
    MustDetect 'the CLI queue-go refusal is the manager event reason, byte for byte' (
        $mgr.Count -ge 1 -and $cli.err.Trim() -eq $mgrReason) "cli='$($cli.err.Trim())' manager='$mgrReason'"
    # Old code wrongly lets the bad booking hold the slot; release it so the allowed
    # booking below still exercises the independent pass path.
    if ($cli.exit -eq 0) { $null = Invoke-Orch $case.State @('queue', 'release', 'g8-bad', '-Result', 'fail', '-Actor', 'area-one') }

    # An allowed booking passes the CLI and the manager.
    $good = Join-Path $case.Lab 'bookings\g8-good.json'
    Write-Json $good ([ordered]@{ runner = 'run.ps1'; gates = @('exit-code-0'); kind = 'editor' })
    $bookGood = Invoke-Orch $case.State @('queue', 'book', 'g8-good', '-Owner', 'area-one', '-Kind', 'editor', '-Booking', $good, '-Actor', 'user')
    $goGood = Invoke-Orch $case.State @('queue', 'go', 'g8-good', '-Actor', 'user')
    Check 'an allowed booking passes the CLI gate' ($bookGood.exit -eq 0 -and $goGood.exit -eq 0) "book=$($bookGood.exit) go=$($goGood.exit) out=$($goGood.out) err=$($goGood.err)"
    $release = Invoke-Orch $case.State @('queue', 'release', 'g8-good', '-Result', 'pass', '-Actor', 'area-one')
    Check 'the allowed booking releases cleanly' ($release.exit -eq 0) "exit=$($release.exit) $($release.err)"

    # A second allowed booking passes the manager action too.
    $good2 = Join-Path $case.Lab 'bookings\g8-good2.json'
    Write-Json $good2 ([ordered]@{ runner = 'run.ps1'; gates = @('exit-code-0'); kind = 'editor' })
    $book2 = Invoke-Orch $case.State @('queue', 'book', 'g8-good2', '-Owner', 'area-one', '-Kind', 'editor', '-Booking', $good2, '-Actor', 'user')
    Set-Final '{"actions":[{"action":"queue-go","bookingId":"g8-good2"}]}'
    $go2 = Invoke-Router $case.State @{ ORCH_TEST_MANAGER_PREFLIGHT = 'pass' }
    $goEvents = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'queue.go' -and [string]$_.id -eq 'g8-good2' })
    MustDetect 'an allowed booking passes both the manager and the router once' (
        $book2.exit -eq 0 -and $go2.exit -eq 0 -and $goEvents.Count -eq 1) "book=$($book2.exit) tick=$($go2.exit) go=$($goEvents.Count) $($go2.err)"
}

function Test-Gap10StartRecovery {
    $sentinel = $null
    try {
        $case = New-Case 'gap10-recovery'
        Set-GapFleetConfig $case.State

        # A harmless process stands in for the bridge the crash left behind.
        $sentinel = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') `
            -ArgumentList '-NoProfile', '-Command', 'Start-Sleep -Seconds 120' -PassThru -WindowStyle Hidden
        Start-Sleep -Milliseconds 300
        $sentinelId = [int]$sentinel.Id
        $header = "# recovered header`r`n"
        $task = Join-Path $case.Lab 'briefs\job-0001.md'
        Write-Text $task "# adopted task`r`n"
        Write-Text (Join-Path $case.State 'fleet\runs\job-0001-task.md') $header
        $stamp = (Get-Date).AddMinutes(-5).ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture)
        $bridgeRun = Join-Path $case.Lab ('artifacts\agent-bridge\' + $stamp + '-' + $sentinelId)
        $null = New-Item -ItemType Directory -Path $bridgeRun -Force
        Write-Text (Join-Path $bridgeRun 'task.txt') $header

        $oldUtc = [DateTime]::UtcNow.AddMinutes(-10).ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
        $newerUtc = [DateTime]::UtcNow.AddMinutes(-5).ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
        $j1 = New-GapFleetJob -Id 'job-0001' -Area 'area-one' -TaskFile $task -Priority 10 -Lab $case.Lab `
            -StartUtc $oldUtc -JobState 'starting' -PidValue 0 -RunDir '' -StartToken 'tok' -FleetRoot $case.Fleet
        $j2 = New-GapFleetJob -Id 'job-0002' -Area 'area-one' -TaskFile $task -Priority 0 -Lab $case.Lab `
            -StartUtc $newerUtc -JobState 'queued' -PidValue 0 -RunDir '' -StartToken '' -FleetRoot $case.Fleet
        Set-GapFleetState $case.State @($j1, $j2)

        $tick = Invoke-Orch $case.State @('fleet', 'tick')
        $adopted = Get-GapJob $case.State 'job-0001'
        $second = Get-GapJob $case.State 'job-0002'
        $runMatches = $false
        if ($null -ne $adopted -and -not [string]::IsNullOrWhiteSpace([string]$adopted.runDir)) {
            $runMatches = ([IO.Path]::GetFullPath([string]$adopted.runDir).TrimEnd('\') -ieq $bridgeRun.TrimEnd('\'))
        }
        MustDetect 'a stale starting reservation with a matching bridge record is adopted' (
            $null -ne $adopted -and [string]$adopted.state -eq 'running' -and
            [int]$adopted.pid -eq $sentinelId -and $runMatches) `
            "state=$([string]$adopted.state) pid=$([string]$adopted.pid) run=$([string]$adopted.runDir) expected=$bridgeRun tick=$($tick.exit) $($tick.err)"
        MustDetect 'a second start in the adopted area is refused' (
            $null -ne $second -and [string]$second.state -eq 'queued' -and
            [string]$second.lastRefusedReason -match '(?i)start|reservation|area') `
            "state=$([string]$second.state) reason=$([string]$second.lastRefusedReason)"

        $sentinel.Refresh()
        $alive = -not $sentinel.HasExited
        Check 'the adopted bridge process was not killed by the tick' $alive "pid=$sentinelId exited=$($sentinel.HasExited)"
    } finally {
        if ($null -ne $sentinel) { Stop-Process -Id $sentinel.Id -Force -ErrorAction SilentlyContinue }
    }

    # No bridge record at all: the reservation is marked start-lost, never reused silently.
    $lost = New-Case 'gap10-lost'
    Set-GapFleetConfig $lost.State
    $lostTask = Join-Path $lost.Lab 'briefs\job-0001.md'
    Write-Text $lostTask "# lost task`r`n"
    $j1 = New-GapFleetJob -Id 'job-0001' -Area 'area-one' -TaskFile $lostTask -Priority 10 -Lab $lost.Lab `
        -StartUtc $oldUtc -JobState 'starting' -PidValue 0 -RunDir '' -StartToken 'tok' -FleetRoot $lost.Fleet
    $j2 = New-GapFleetJob -Id 'job-0002' -Area 'area-one' -TaskFile $lostTask -Priority 0 -Lab $lost.Lab `
        -StartUtc $newerUtc -JobState 'queued' -PidValue 0 -RunDir '' -StartToken '' -FleetRoot $lost.Fleet
    Set-GapFleetState $lost.State @($j1, $j2)
    $lostTick = Invoke-Orch $lost.State @('fleet', 'tick')
    $lostJob = Get-GapJob $lost.State 'job-0001'
    $lostSecond = Get-GapJob $lost.State 'job-0002'
    $lostEvent = @(Get-Events $lost.State | Where-Object { [string]$_.cmd -eq 'fleet.start-lost' })
    $evidence = ''
    if ($null -ne $lostJob -and $null -ne $lostJob.PSObject.Properties['startLostEvidence']) { $evidence = [string]$lostJob.startLostEvidence }
    $hasEvidence = ($lostEvent.Count -ge 1 -or -not [string]::IsNullOrWhiteSpace($evidence) -or
        [string]$lostJob.lastRefusedReason -match '(?i)start.?lost|lost|bridge|run.?dir|evidence')
    MustDetect 'a stale starting reservation with no bridge record becomes start-lost with evidence' (
        $null -ne $lostJob -and [string]$lostJob.state -eq 'start-lost' -and $hasEvidence) `
        "state=$([string]$lostJob.state) reason=$([string]$lostJob.lastRefusedReason) evidence=$evidence events=$($lostEvent.Count) tick=$($lostTick.exit) $($lostTick.err)"

    $started = @(Get-GapEvent $lost.State 'fleet.started')
    $running = @(Get-Jobs $lost.State | Where-Object { [string]$_.state -eq 'running' })
    $lostRefused = @(Get-Events $lost.State | Where-Object { [string]$_.cmd -eq 'fleet.refused' -and [string]$_.id -eq 'job-0002' })
    $secondRefused = ([string]$lostSecond.lastRefusedReason -ne '') -or ($lostRefused.Count -ge 1)
    MustDetect 'start-lost starts nothing and leaves the queued second job refused' (
        $started.Count -eq 0 -and $running.Count -eq 0 -and
        $null -ne $lostSecond -and [string]$lostSecond.state -eq 'queued' -and $secondRefused) `
        "started=$($started.Count) running=$($running.Count) second=$([string]$lostSecond.state) reason=$([string]$lostSecond.lastRefusedReason)"

    # The recovery helper is a record reader, never a process killer.
    $recover = Join-Path $PSScriptRoot '..\OrchFleetRecover.ps1'
    $recover = [IO.Path]::GetFullPath($recover)
    $recoverText = Read-Text $recover
    MustDetect 'OrchFleetRecover.ps1 exists and never kills a process' (
        [IO.File]::Exists($recover) -and $recoverText -notmatch 'Stop-Process') "path=$recover exists=$([IO.File]::Exists($recover))"
}

function Test-Gap12RouterFleet {
    # A router-only run starts a queued fleet job through the fake launcher.
    $case = New-Case 'gap12-router'
    $null = Enable-DeepSeek $case.State
    Set-GapFleetConfig $case.State
    $task = Join-Path $case.Lab 'briefs\router-task.md'
    Write-Text $task "# router fleet task`r`n"
    $enq = Invoke-Orch $case.State @('fleet', 'enqueue', '-Area', 'area-one', '-TaskFile', $task)
    Set-Final '{"actions":[]}'
    try {
        $router = Invoke-Router $case.State @{ FAKE_DSH_MODE = 'quiet-long'; FAKE_DSH_QUIET_MS = '120000' }
        $job = @(Get-Jobs $case.State)[0]
        $started = @(Get-GapEvent $case.State 'fleet.started')
        MustDetect 'a router run starts the queued fleet job through the fake launcher' (
            $enq.exit -eq 0 -and $router.exit -eq 0 -and $null -ne $job -and
            [string]$job.state -eq 'running' -and $started.Count -eq 1) `
            "enqueue=$($enq.exit) router=$($router.exit) state=$([string]$job.state) started=$($started.Count) $($router.err)"
    } finally {
        $null = Invoke-Orch $case.State @('fleet', 'cancel', '-Area', 'area-one')
    }

    # The same tick under bridge-launch must refuse, proving the tick ran.
    $held = New-Case 'gap12-hold'
    $null = Enable-DeepSeek $held.State
    Set-GapFleetConfig $held.State
    $heldTask = Join-Path $held.Lab 'briefs\router-task.md'
    Write-Text $heldTask "# held router task`r`n"
    $heldEnq = Invoke-Orch $held.State @('fleet', 'enqueue', '-Area', 'area-one', '-TaskFile', $heldTask)
    $null = Invoke-Orch $held.State @('hold', 'set', 'bridge-launch', '-Reason', 'gap12 hold', '-Actor', 'user')
    Set-Final '{"actions":[]}'
    $heldRouter = Invoke-Router $held.State @{ FAKE_DSH_MODE = 'quiet-long'; FAKE_DSH_QUIET_MS = '120000' }
    $heldJob = @(Get-Jobs $held.State)[0]
    $heldStarted = @(Get-GapEvent $held.State 'fleet.started')
    MustDetect 'a bridge-launch hold stops the router fleet tick and records its reason' (
        $heldEnq.exit -eq 0 -and $heldRouter.exit -eq 0 -and $heldStarted.Count -eq 0 -and
        $null -ne $heldJob -and [string]$heldJob.state -eq 'queued' -and
        [string]$heldJob.lastRefusedReason -match '(?i)bridge-launch') `
        "enqueue=$($heldEnq.exit) router=$($heldRouter.exit) started=$($heldStarted.Count) state=$([string]$heldJob.state) reason=$([string]$heldJob.lastRefusedReason) $($heldRouter.err)"

    # A throwing fleet tick is recorded without failing the manager result.
    $throw = New-Case 'gap12-throw'
    $null = Enable-DeepSeek $throw.State
    Set-Final '{"actions":[{"action":"log","text":"manager survived"}]}'
    Write-Text (Join-Path $throw.State 'fleet\config.json') '{not json'
    $throwRouter = Invoke-Router $throw.State
    $logs = @(Get-Events $throw.State | Where-Object { [string]$_.cmd -eq 'log' -and [string]$_.text -eq 'manager survived' })
    $refused = @(Get-Events $throw.State | Where-Object { [string]$_.cmd -eq 'manager.refused' -and [string]$_.kind -eq 'fleet-tick' })
    MustDetect 'a throwing fleet tick is recorded and leaves the manager tick intact' (
        $throwRouter.exit -eq 0 -and $logs.Count -eq 1 -and $refused.Count -ge 1) `
        "router=$($throwRouter.exit) logs=$($logs.Count) fleet-tick-refused=$($refused.Count) $($throwRouter.err)"
}

function Test-Gap13OwnershipDefault {
    $case = New-Case 'gap13-default'
    $free = Invoke-Orch $case.State @('lab', 'new', '-Area', 'free-area', '-Source', $case.Source, '-FleetRoot', $case.Fleet, '-Paths', 'other')
    Check 'the unconfigured free-area lab is created from -Paths other' ($free.exit -eq 0) "exit=$($free.exit) $($free.err)"
    Set-GapFleetConfig $case.State
    $freeLab = Join-Path $case.Fleet 'free-area'
    # Keep the task file out of the lab: an unowned briefs\ file would itself be a change.
    $task = Join-Path $case.Root 'free-task.md'
    Write-Text $task "# free area task`r`n"
    $enq = Invoke-Orch $case.State @('fleet', 'enqueue', '-Area', 'free-area', '-TaskFile', $task)
    $vars = @{
        FAKE_DSH_MODE = 'write-file'
        FAKE_PLANT = (Join-Path $freeLab 'other\x.txt')
        FAKE_DSH_WRITE_TEXT = "changed`n"
        FAKE_DSH_QUIET_MS = '200'
    }
    $job = Wait-GapJobFinished $case.State 'job-0001' $vars
    $def = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'ownership.default' -and [string]$_.area -eq 'free-area' })
    $defPaths = ''
    if ($def.Count -ge 1) { $defPaths = (@($def[0].paths) | ForEach-Object { [string]$_ }) -join ',' }
    MustDetect 'an unconfigured area takes the job paths and records ownership.default' (
        $enq.exit -eq 0 -and $null -ne $job -and [string]$job.state -eq 'finished' -and
        [string]$job.result -eq 'pass' -and $def.Count -eq 1 -and
        [string]$def[0].job -eq 'job-0001' -and $defPaths -match '(?i)other') `
        "enqueue=$($enq.exit) state=$([string]$job.state) result=$([string]$job.result) defaults=$($def.Count) job=$([string]$def[0].job) paths=$defPaths"

    $owners = Read-Json (Join-Path $case.State 'owners.json')
    $declared = @()
    if ($null -ne $owners) { $declared = @($owners.'area-one') }
    Check 'the declared area-one owner list is still exactly src/*' (
        $declared.Count -eq 1 -and [string]$declared[0] -eq 'src/*') "area-one=$($declared -join ',')"

    # A path already owned by another area is refused even when this area declares nothing.
    $owner = Invoke-Orch $case.State @('lab', 'new', '-Area', 'owner-area', '-Source', $case.Source, '-FleetRoot', $case.Fleet, '-Paths', 'other')
    $set = Invoke-Orch $case.State @('owners', 'set', '-Area', 'owner-area', '-Globs', 'other/**')
    $two = Invoke-Orch $case.State @('lab', 'new', '-Area', 'free-two', '-Source', $case.Source, '-FleetRoot', $case.Fleet, '-Paths', 'other')
    Check 'the overlapping owner-area and free-two labs are ready' ($owner.exit -eq 0 -and $set.exit -eq 0 -and $two.exit -eq 0) "owner=$($owner.exit) set=$($set.exit) two=$($two.exit)"
    $twoLab = Join-Path $case.Fleet 'free-two'
    $task2 = Join-Path $case.Root 'free-two-task.md'
    Write-Text $task2 "# free two task`r`n"
    $enq2 = Invoke-Orch $case.State @('fleet', 'enqueue', '-Area', 'free-two', '-TaskFile', $task2)
    $vars2 = @{
        FAKE_DSH_MODE = 'write-file'
        FAKE_PLANT = (Join-Path $twoLab 'other\x.txt')
        FAKE_DSH_WRITE_TEXT = "changed`n"
        FAKE_DSH_QUIET_MS = '200'
    }
    $job2 = Wait-GapJobFinished $case.State 'job-0002' $vars2
    $finished = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'fleet.finished' -and [string]$_.id -eq 'job-0002' })
    $evidence = @()
    if ($null -ne $job2) { $evidence += @($job2.ownershipViolations); $evidence += @($job2.lastRefusedReason) }
    if ($finished.Count -ge 1) { $evidence += @($finished[0].violations); $evidence += @($finished[0].reason) }
    $evidenceText = (@($evidence) | ForEach-Object { [string]$_ }) -join ' '
    MustDetect 'a path owned by another area is refused even in an unconfigured area' (
        $enq2.exit -eq 0 -and $null -ne $job2 -and [string]$job2.state -eq 'finished' -and
        [string]$job2.result -eq 'ownership-fail' -and $evidenceText -match '(?i)owner-area') `
        "enqueue=$($enq2.exit) state=$([string]$job2.state) result=$([string]$job2.result) evidence=$evidenceText"
}
