# Test-FleetScheduler.ps1 - scheduler, concurrency, digest, header and hub cases.
# Dot-sourced by Test-Fleet.ps1, which owns the helper functions and the failure count.


# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
# T20a: the editor-booking cases compare the refusal reason with the shared validation.
if (-not (Test-Path function:Test-OrchBookingGates)) { . (Join-Path $PSScriptRoot '..\OrchQueueGo.ps1') }
$script:quietVars = @{ FAKE_DSH_MODE = 'quiet-long'; FAKE_DSH_QUIET_MS = '120000' }

# The shared Set-Config in Test-Fleet.ps1 writes only scheduler limits. This extension adds the
# optional queue chat without changing the four existing values or any existing caller.
function Set-Config([string] $State, [int] $MaxWorkers = 10, [int] $MaxHeavy = 3, [int] $MinFreeGB = 0, [int] $MaxCpuPct = 100, [string] $QueueChat = '') {
    $config = [ordered]@{
        maxWorkers = $MaxWorkers; maxHeavy = $MaxHeavy; minFreeGB = $MinFreeGB; maxCpuPct = $MaxCpuPct
    }
    if (-not [string]::IsNullOrWhiteSpace($QueueChat)) { $config.queueChat = $QueueChat }
    Write-Json (Join-Path $State 'fleet\config.json') $config
}

function Get-JobForArea([string] $State, [string] $Area) {
    $found = @(Get-Jobs $State | Where-Object { [string]$_.area -eq $Area })
    if ($found.Count -eq 0) { return $null }
    return $found[0]
}

function Add-AreaLab([string] $State, [string] $Fleet, [string] $Area, [string] $Source, [string] $Paths = 'src') {
    $r = New-Lab $State $Fleet $Area $Source $Paths
    if ($r.exit -ne 0) { throw "lab new failed for ${Area}: $($r.out) $($r.err)" }
    return $r
}

function Cancel-Running([string] $State) {
    foreach ($j in @(Get-RunningJobs $State)) {
        $null = Invoke-Orch $State @('fleet', 'cancel', '-Area', [string]$j.area)
    }
}

function New-Bookings([string] $State) {
    return @(Get-EventLines $State | Where-Object { [string]$_.cmd -eq 'queue.book' })
}

function New-GatedBrief([string] $CaseRoot, [string] $Name = 'gated-brief.md') {
    $text = "# gated editor brief`n`nrunner: run.ps1`n`ngates:`n- exit-code-0`n"
    return New-Brief $CaseRoot $Name $text
}

function Get-QueueMail([string] $State, [string] $Chat = 'unity-queue') {
    $dir = Join-Path (Join-Path (Join-Path $State 'mail') $Chat) 'inbox'
    if (-not [IO.Directory]::Exists($dir)) { return @() }
    return @(Get-ChildItem -LiteralPath $dir -File -Filter '*.json' -ErrorAction SilentlyContinue | Sort-Object Name)
}

function Read-QueueNote([string] $Path) {
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path)) -ErrorAction Stop) } catch { return $null }
}

function Test-Scheduler {
    $src = New-FakeSource 'source-scheduler'
    $brief = New-Brief $root 'sched-brief.md' '# scheduler brief'

    # maxWorkers: 12 jobs, exactly 10 starts.
    $c = New-Case 'sched-workers'
    Set-Config $c.State 10 3 0 100
    for ($i = 1; $i -le 12; $i++) {
        $area = 'w{0:d2}' -f $i
        Add-AreaLab $c.State $c.Fleet $area $src 'src' | Out-Null
        Set-Owners $c.State $area ("src/$area/**") | Out-Null
        $null = Enqueue $c.State $area $brief (20 - $i)
    }
    $tick = Invoke-Orch $c.State @('fleet', 'tick') $script:quietVars
    $running = @(Get-RunningJobs $c.State)
    $started = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'fleet.started' })
    Check 'maxWorkers 10 starts exactly 10 of 12' ($tick.exit -eq 0 -and $running.Count -eq 10 -and $started.Count -eq 10) "exit=$($tick.exit) running=$($running.Count) started=$($started.Count) $($tick.err)"
    $queued = @(Get-Jobs $c.State | Where-Object { [string]$_.state -eq 'queued' })
    Check 'the two over the cap carry a refusal reason' ($queued.Count -eq 2 -and (@($queued | Where-Object { [string]$_.lastRefusedReason -match '(?i)worker' }).Count -eq 2)) ($queued | ConvertTo-Json -Compress)
    Cancel-Running $c.State

    # Heavy cap.
    $h = New-Case 'sched-heavy'
    Set-Config $h.State 10 2 0 100
    for ($i = 1; $i -le 5; $i++) {
        $area = 'h{0:d2}' -f $i
        Add-AreaLab $h.State $h.Fleet $area $src 'src' | Out-Null
        Set-Owners $h.State $area ("src/$area/**") | Out-Null
        $null = Enqueue $h.State $area $brief (10 - $i) 'tests-heavy'
    }
    $null = Invoke-Orch $h.State @('fleet', 'tick') $script:quietVars
    $hr = @(Get-RunningJobs $h.State)
    $heavy = @($hr | Where-Object { @($_.needs) -contains 'tests-heavy' })
    Check 'the tests-heavy cap starts only 2' ($hr.Count -eq 2 -and $heavy.Count -eq 2) "running=$($hr.Count) heavy=$($heavy.Count)"
    $hq = @(Get-Jobs $h.State | Where-Object { [string]$_.state -eq 'queued' })
    Check 'a heavy refusal names the heavy cap' (@($hq | Where-Object { [string]$_.lastRefusedReason -match '(?i)heavy' }).Count -ge 1) ($hq | ConvertTo-Json -Compress)
    Cancel-Running $h.State

    # One run per area.
    $o = New-Case 'sched-one-area'
    Set-Config $o.State 10 3 0 100
    Add-AreaLab $o.State $o.Fleet 'solo' $src 'src' | Out-Null
    Set-Owners $o.State 'solo' 'src/solo/**' | Out-Null
    $brief2 = New-Brief $o.Root 'sched-second.md' '# second'
    $null = Enqueue $o.State 'solo' $brief 10
    $null = Enqueue $o.State 'solo' $brief2 5
    $null = Invoke-Orch $o.State @('fleet', 'tick') $script:quietVars
    $or = @(Get-RunningJobs $o.State)
    $oq = @(Get-Jobs $o.State | Where-Object { [string]$_.state -eq 'queued' })
    Check 'one run per area leaves the second queued' ($or.Count -eq 1 -and $oq.Count -eq 1 -and [string]$oq[0].lastRefusedReason -match '(?i)area') "running=$($or.Count) queued=$($oq.Count) $(($oq | ConvertTo-Json -Compress))"
    Cancel-Running $o.State

    # Overlapping ownership globs.
    $ov = New-Case 'sched-overlap'
    Set-Config $ov.State 10 3 0 100
    Add-AreaLab $ov.State $ov.Fleet 'a1' $src 'src' | Out-Null
    Add-AreaLab $ov.State $ov.Fleet 'a2' $src 'src' | Out-Null
    Set-Owners $ov.State 'a1' 'src/shared/**' | Out-Null
    Set-Owners $ov.State 'a2' 'src/shared/**' | Out-Null
    $null = Enqueue $ov.State 'a1' $brief 10
    $null = Enqueue $ov.State 'a2' $brief 5
    $null = Invoke-Orch $ov.State @('fleet', 'tick') $script:quietVars
    $ovr = @(Get-RunningJobs $ov.State)
    $ovq = @(Get-Jobs $ov.State | Where-Object { [string]$_.state -eq 'queued' })
    Check 'overlapping ownership globs are refused with a reason' ($ovr.Count -eq 1 -and $ovq.Count -eq 1 -and [string]$ovq[0].lastRefusedReason -match '(?i)overlap') "running=$($ovr.Count) queued=$($ovq.Count) $(($ovq | ConvertTo-Json -Compress))"
    Cancel-Running $ov.State

    # Hold bridge-launch refuses all.
    $hd = New-Case 'sched-hold'
    Set-Config $hd.State 10 3 0 100
    Add-AreaLab $hd.State $hd.Fleet 'held' $src 'src' | Out-Null
    Set-Owners $hd.State 'held' 'src/held/**' | Out-Null
    $null = Invoke-Orch $hd.State @('hold', 'set', 'bridge-launch', '-Reason', 'test hold', '-Actor', 'user')
    $null = Enqueue $hd.State 'held' $brief
    $null = Invoke-Orch $hd.State @('fleet', 'tick') $script:quietVars
    $hdr = @(Get-RunningJobs $hd.State)
    $hdj = @(Get-Jobs $hd.State)
    Check 'hold bridge-launch refuses every start' ($hdr.Count -eq 0 -and $hdj.Count -eq 1 -and [string]$hdj[0].lastRefusedReason -match '(?i)bridge-launch') "running=$($hdr.Count) $(($hdj | ConvertTo-Json -Compress))"
    $null = Invoke-Orch $hd.State @('hold', 'clear', 'bridge-launch', '-Actor', 'user')

    # Low RAM sample refuses.
    $lr = New-Case 'sched-low-ram'
    Set-Config $lr.State 10 3 8 100
    Add-AreaLab $lr.State $lr.Fleet 'lowram' $src 'src' | Out-Null
    Set-Owners $lr.State 'lowram' 'src/lowram/**' | Out-Null
    $null = Enqueue $lr.State 'lowram' $brief
    $vars = @{ FAKE_DSH_MODE = 'quiet-long'; FAKE_DSH_QUIET_MS = '120000'; ORCH_TEST_FLEET_FREE_GB = '1' }
    $null = Invoke-Orch $lr.State @('fleet', 'tick') $vars
    $lrr = @(Get-RunningJobs $lr.State)
    $lrj = @(Get-Jobs $lr.State)
    Check 'a low-RAM sample refuses starts with a RAM reason' ($lrr.Count -eq 0 -and $lrj.Count -eq 1 -and [string]$lrj[0].lastRefusedReason -match '(?i)RAM') "running=$($lrr.Count) $(($lrj | ConvertTo-Json -Compress))"

    # An editor job becomes a booking request and never starts.
    $ed = New-Case 'sched-editor'
    Set-Config $ed.State 10 3 0 100
    Add-AreaLab $ed.State $ed.Fleet 'editor-area' $src 'src' | Out-Null
    Set-Owners $ed.State 'editor-area' 'src/editor-area/**' | Out-Null
    $null = Enqueue $ed.State 'editor-area' (New-GatedBrief $ed.Root 'sched-editor-brief.md') 0 'editor'
    $null = Invoke-Orch $ed.State @('fleet', 'tick') $script:quietVars
    $edr = @(Get-RunningJobs $ed.State)
    $edj = @(Get-Jobs $ed.State)
    $books = @(New-Bookings $ed.State)
    $q = Invoke-Orch $ed.State @('queue', 'list')
    Check 'an editor job never starts' ($edr.Count -eq 0 -and $edj.Count -eq 1 -and [string]$edj[0].state -eq 'booking') "running=$($edr.Count) $(($edj | ConvertTo-Json -Compress))"
    Check 'an editor job becomes an editor-queue booking request' ($books.Count -eq 1 -and [string]$books[0].kind -eq 'editor' -and $q.out -match 'fleet-') ($books | ConvertTo-Json -Compress)
}

function Test-FleetRootConfig {
    $src = New-FakeSource 'source-fleet-config'
    $c = New-Case 'fleet-root-config'
    $brief = New-Brief $c.Root 'fleet-config-brief.md' '# fleet config brief'
    foreach ($area in @('cfg-a', 'cfg-b')) {
        Add-AreaLab $c.State $c.Fleet $area $src 'src' | Out-Null
    }
    Set-Owners $c.State 'cfg-a' 'src/a.txt' | Out-Null
    Set-Owners $c.State 'cfg-b' 'src/b.txt' | Out-Null
    # The natural place for the scheduler config, beside the labs.
    Write-Json (Join-Path $c.Fleet 'config.json') ([ordered]@{
        maxWorkers = 1; maxHeavy = 3; minFreeGB = 0; maxCpuPct = 100
    })
    $null = Enqueue $c.State 'cfg-a' $brief 10
    $null = Enqueue $c.State 'cfg-b' $brief 5
    $vars = @{ ORCH_FLEET_ROOT = $c.Fleet; FAKE_DSH_MODE = 'quiet-long'; FAKE_DSH_QUIET_MS = '120000' }
    $null = Invoke-Orch $c.State @('fleet', 'tick') $vars
    $running = @(Get-RunningJobs $c.State)
    Check 'a fleet-root config.json sets maxWorkers' ($running.Count -eq 1) "running=$($running.Count) $(($running | ConvertTo-Json -Compress))"
    MustDetect 'maxWorkers=1 in the fleet root stops the second start' ($running.Count -eq 1)
    Cancel-Running $c.State
}

function Test-EditorBookingUnderHold {
    $src = New-FakeSource 'source-editor-hold'
    $c = New-Case 'editor-under-hold'
    Set-Config $c.State 10 3 0 100
    Add-AreaLab $c.State $c.Fleet 'held-editor' $src 'src' | Out-Null
    Set-Owners $c.State 'held-editor' 'src/**' | Out-Null
    $brief = New-GatedBrief $c.Root 'editor-hold-brief.md'
    $null = Invoke-Orch $c.State @('hold', 'set', 'bridge-launch', '-Reason', 'test hold', '-Actor', 'user')
    $null = Enqueue $c.State 'held-editor' $brief 0 'editor'
    $null = Invoke-Orch $c.State @('fleet', 'tick') $script:quietVars
    $job = Get-JobForArea $c.State 'held-editor'
    $books = @(New-Bookings $c.State)
    Check 'an editor job is booked even while bridge-launch is held' ($null -ne $job -and [string]$job.state -eq 'booking' -and $books.Count -eq 1) "job=$(($job | ConvertTo-Json -Compress)) books=$($books.Count)"
    MustDetect 'the hold stops launches, not an editor booking request' ($null -ne $job -and [string]$job.state -eq 'booking' -and $books.Count -eq 1)
    $null = Invoke-Orch $c.State @('hold', 'clear', 'bridge-launch', '-Actor', 'user')
}

function Test-EditorBookingRefused {
    $src = New-FakeSource 'source-editor-refused'
    $c = New-Case 'editor-booking-refused'
    Set-Config $c.State 10 3 0 100 'unity-queue'
    Add-AreaLab $c.State $c.Fleet 'refused-editor' $src 'src' | Out-Null
    Set-Owners $c.State 'refused-editor' 'src/**' | Out-Null
    $brief = New-Brief $c.Root 'editor-refused-brief.md' "# bare editor brief`n`nNo runner or gates are defined here."
    $null = Enqueue $c.State 'refused-editor' $brief 0 'editor'
    $tick = Invoke-Orch $c.State @('fleet', 'tick') $script:quietVars
    $job = Get-JobForArea $c.State 'refused-editor'
    $books = @(New-Bookings $c.State)
    $refused = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'fleet.refused' -and [string]$_.id -eq [string]$job.id })
    $reason = [string](Test-OrchBookingGates $brief).reason
    MustDetect 'a bare editor task is booking-refused with the shared reason' ($null -ne $job -and [string]$job.state -eq 'booking-refused' -and $books.Count -eq 0 -and $refused.Count -eq 1 -and [string]$refused[0].reason -eq $reason) "job=$(($job | ConvertTo-Json -Compress)) books=$($books.Count) refused=$($refused.Count) reason=$reason"
    MustDetect 'the refusal is printed with the runner/gates hint' ($tick.out -match 'refused: fleet job' -and $tick.out -match "add 'runner:' and 'gates:' lines") "out=$($tick.out)"
    $mail = @(Get-QueueMail $c.State)
    $sent = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'mail.sent' })
    MustDetect 'a refused booking mails nothing' ($mail.Count -eq 0 -and $sent.Count -eq 0) "mail=$($mail.Count) sent=$($sent.Count)"
    $null = Invoke-Orch $c.State @('fleet', 'tick') $script:quietVars
    $job2 = Get-JobForArea $c.State 'refused-editor'
    $books2 = @(New-Bookings $c.State)
    $refused2 = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'fleet.refused' -and [string]$_.id -eq [string]$job.id })
    MustDetect 'a booking-refused job never retries on a later tick' ($null -ne $job2 -and [string]$job2.state -eq 'booking-refused' -and $books2.Count -eq 0 -and $refused2.Count -eq $refused.Count) "job=$(($job2 | ConvertTo-Json -Compress)) books=$($books2.Count) refused=$($refused2.Count) was=$($refused.Count)"
    $cancel = Invoke-Orch $c.State @('fleet', 'cancel', '-Area', 'refused-editor')
    $job3 = Get-JobForArea $c.State 'refused-editor'
    MustDetect 'fleet cancel still succeeds for a booking-refused job' ($cancel.exit -eq 0 -and $null -ne $job3 -and ([bool]$job3.cancelled -or [string]$job3.state -eq 'cancelled')) "exit=$($cancel.exit) job=$(($job3 | ConvertTo-Json -Compress)) err=$($cancel.err)"
}

function Test-EditorBookingNotified {
    $src = New-FakeSource 'source-editor-notified'
    $c = New-Case 'editor-booking-notified'
    Set-Config $c.State 10 3 0 100 'unity-queue'
    Add-AreaLab $c.State $c.Fleet 'notified-editor' $src 'src' | Out-Null
    Set-Owners $c.State 'notified-editor' 'src/**' | Out-Null
    $brief = New-GatedBrief $c.Root 'editor-notified-brief.md'
    $null = Enqueue $c.State 'notified-editor' $brief 0 'editor'
    $null = Invoke-Orch $c.State @('fleet', 'tick') $script:quietVars
    $job = Get-JobForArea $c.State 'notified-editor'
    $books = @(New-Bookings $c.State)
    $book = $null
    if ($books.Count -eq 1) { $book = $books[0] }
    MustDetect 'a gated editor task books with runner and gates' ($null -ne $job -and [string]$job.state -eq 'booking' -and $books.Count -eq 1 -and [string]$book.runner -eq 'run.ps1' -and @($book.gates) -contains 'exit-code-0') "job=$(($job | ConvertTo-Json -Compress)) books=$($books.Count) book=$($book | ConvertTo-Json -Compress)"
    $first = @(Get-QueueMail $c.State)
    $null = Invoke-Orch $c.State @('fleet', 'tick') $script:quietVars
    $second = @(Get-QueueMail $c.State)
    MustDetect 'a second tick sends no second Queue note' ($first.Count -eq 1 -and $second.Count -eq 1) "first=$($first.Count) second=$($second.Count)"
    $note = $null
    if ($second.Count -eq 1) { $note = Read-QueueNote $second[0].FullName }
    $text = ''
    if ($null -ne $note) { $text = [string]$note.text }
    $pathOk = ($text.IndexOf($brief, [StringComparison]::OrdinalIgnoreCase) -ge 0) -or ($text.IndexOf(($brief -replace '\\', '/'), [StringComparison]::OrdinalIgnoreCase) -ge 0)
    MustDetect 'the Queue note names booking, area, runner, gate and task file' ($null -ne $note -and $text -match [regex]::Escape([string]$book.id) -and $text -match [regex]::Escape('notified-editor') -and $text -match [regex]::Escape('run.ps1') -and $text -match [regex]::Escape('exit-code-0') -and $pathOk) "note=$text book=$($book.id) brief=$brief"
    $go = Invoke-Orch $c.State @('queue', 'go', [string]$book.id, '-Actor', 'queue')
    $goEvents = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'queue.go' -and [string]$_.id -eq [string]$book.id })
    MustDetect 'queue go accepts the fleet booking' ($go.exit -eq 0 -and $goEvents.Count -eq 1) "exit=$($go.exit) go=$($goEvents.Count) out=$($go.out) err=$($go.err)"
}

function Test-EditorBookingUnaddressed {
    $src = New-FakeSource 'source-editor-unaddressed'
    $c = New-Case 'editor-booking-unaddressed'
    Set-Config $c.State 10 3 0 100
    Add-AreaLab $c.State $c.Fleet 'unaddressed-editor' $src 'src' | Out-Null
    Set-Owners $c.State 'unaddressed-editor' 'src/**' | Out-Null
    $brief = New-GatedBrief $c.Root 'editor-unaddressed-brief.md'
    $null = Enqueue $c.State 'unaddressed-editor' $brief 0 'editor'
    $null = Invoke-Orch $c.State @('fleet', 'tick') $script:quietVars
    $job = Get-JobForArea $c.State 'unaddressed-editor'
    $books = @(New-Bookings $c.State)
    $book = $null
    if ($books.Count -eq 1) { $book = $books[0] }
    $unaddressed = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'fleet.queue-unaddressed' })
    $named = @($unaddressed | Where-Object { [string]$_.bookingId -eq [string]$book.id -or [string]$_.id -eq [string]$book.id -or [string]$_.booking -eq [string]$book.id })
    $sent = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'mail.sent' })
    $mail = @()
    $mailDir = Join-Path $c.State 'mail'
    if ([IO.Directory]::Exists($mailDir)) { $mail = @(Get-ChildItem -LiteralPath $mailDir -Recurse -File -Filter '*.json' -ErrorAction SilentlyContinue) }
    MustDetect 'no queue chat configured records queue-unaddressed and sends nothing' ($null -ne $job -and [string]$job.state -eq 'booking' -and $books.Count -eq 1 -and $unaddressed.Count -eq 1 -and $named.Count -eq 1 -and $sent.Count -eq 0 -and $mail.Count -eq 0) "job=$(($job | ConvertTo-Json -Compress)) books=$($books.Count) unaddressed=$($unaddressed.Count) named=$($named.Count) sent=$($sent.Count) mail=$($mail.Count)"
}

function Test-JobTimeout {
    $src = New-FakeSource 'source-job-timeout'
    $c = New-Case 'job-timeout'
    Add-AreaLab $c.State $c.Fleet 'slow-area' $src 'src' | Out-Null
    Set-Owners $c.State 'slow-area' 'src/**' | Out-Null
    Write-Json (Join-Path $c.State 'fleet\config.json') ([ordered]@{
        maxWorkers = 10; maxHeavy = 3; minFreeGB = 0; maxCpuPct = 100; jobTimeoutSec = 2
    })
    $brief = New-Brief $c.Root 'timeout-brief.md' '# timeout brief'
    $null = Enqueue $c.State 'slow-area' $brief
    $vars = @{ FAKE_DSH_MODE = 'overrun'; FAKE_DSH_QUIET_MS = '60000' }
    $null = Invoke-Orch $c.State @('fleet', 'tick') $vars
    # With jobTimeoutSec=2 the bridge is done well before this; without it the run is still alive.
    Start-Sleep -Seconds 6
    $null = Invoke-Orch $c.State @('fleet', 'tick') $vars
    $job = @(Get-Jobs $c.State | Where-Object { [string]$_.area -eq 'slow-area' })[0]
    if ($null -ne $job -and [string]$job.state -eq 'running') { $null = Invoke-Orch $c.State @('fleet', 'cancel', '-Area', 'slow-area') }
    Check 'jobTimeoutSec stops a run that overruns it' ($null -ne $job -and [string]$job.state -eq 'finished' -and [bool]$job.timedOut -and [int]$job.exitCode -eq 2) "job=$(($job | ConvertTo-Json -Compress))"
    MustDetect 'the timed-out job says timedOut, not just fail' ($null -ne $job -and [bool]$job.timedOut -and [int]$job.exitCode -eq 2)
}

function Test-BridgeRecordShare {
    $c = New-Case 'bridge-record-share'
    $path = Join-Path $c.Root 'job.out.txt'
    Write-Text $path ('{"exitCode":0,"final":"ok"}' + "`n")
    # Mimic Start-Process: a writer holds the file with FileShare.Read.
    $stream = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    $r = $null
    try {
        $probe = Join-Path $c.Root 'probe.ps1'
        $starter = Join-Path $labRoot 'scripts\orch\OrchFleetStart.ps1'
        Write-Text $probe ("`. '" + $starter + "'; if ((Get-OrchFleetBridgeRecord '" + $path + "').exitCode -eq 0) { exit 0 } else { exit 9 }")
        $r = Invoke-Host @($probe) @{} 60
    } finally { $stream.Dispose() }
    Check 'a bridge record is readable while the bridge still holds stdout' ($null -ne $r -and $r.exit -eq 0) "exit=$($r.exit) out=$($r.out) err=$($r.err)"
    MustDetect 'cancel/finish can read a live bridge stdout' ($null -ne $r -and $r.exit -eq 0)
}

function Test-ConcurrentTick {
    $src = New-FakeSource 'source-concurrent'
    $c = New-Case 'concurrent'
    Set-Config $c.State 1 3 0 100
    $brief = New-Brief $root 'concurrent-brief.md' '# concurrent'
    Add-AreaLab $c.State $c.Fleet 't1' $src 'src' | Out-Null
    Add-AreaLab $c.State $c.Fleet 't2' $src 'src' | Out-Null
    Set-Owners $c.State 't1' 'src/t1/**' | Out-Null
    Set-Owners $c.State 't2' 'src/t2/**' | Out-Null
    $null = Enqueue $c.State 't1' $brief 10
    $null = Enqueue $c.State 't2' $brief 5

    $h1 = Start-OrchHost $c.State @('fleet', 'tick') $script:quietVars
    $h2 = Start-OrchHost $c.State @('fleet', 'tick') $script:quietVars
    $null = Wait-OrchHost $h1 120
    $null = Wait-OrchHost $h2 120
    $running = @(Get-RunningJobs $c.State)
    $started = @(Get-EventLines $c.State | Where-Object { [string]$_.cmd -eq 'fleet.started' })
    Check 'two concurrent ticks start one job, not two' ($running.Count -eq 1 -and $started.Count -eq 1) "running=$($running.Count) started=$($started.Count)"
    Cancel-Running $c.State
}

function Start-OrchHost([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    $all = @($orch) + $CliArgs + @('-StateRoot', $State)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $all | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $script:baseVars.Keys) { $psi.EnvironmentVariables[$k] = [string]$script:baseVars[$k] }
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    return [pscustomobject]@{ Process = $p; Out = $p.StandardOutput.ReadToEndAsync(); Err = $p.StandardError.ReadToEndAsync() }
}

function Wait-OrchHost($Hosted, [int] $Seconds) {
    $exited = $Hosted.Process.WaitForExit($Seconds * 1000)
    $o = ''; $e = ''
    try { if ($Hosted.Out.Wait(5000)) { $o = $Hosted.Out.Result } } catch { }
    try { if ($Hosted.Err.Wait(5000)) { $e = $Hosted.Err.Result } } catch { }
    return [pscustomobject]@{ exit = $(if ($Hosted.Process.HasExited) { $Hosted.Process.ExitCode } else { -999 }); out = $o; err = $e; exited = $exited }
}

function Wait-Finish([string] $State, [hashtable] $Vars = @{}, [int] $Tries = 100) {
    for ($i = 0; $i -lt $Tries; $i++) {
        $jobs = @(Get-Jobs $State)
        if ($jobs.Count -gt 0 -and @($jobs | Where-Object { [string]$_.state -eq 'running' }).Count -eq 0) { return }
        Start-Sleep -Milliseconds 200
        $null = Invoke-Orch $State @('fleet', 'tick') $Vars
    }
}

function Test-Digest {
    $src = New-FakeSource 'source-digest'
    Add-Content -LiteralPath (Join-Path $src 'src\a.txt') -Value 'x'
    Write-Text (Join-Path $src 'src\code.cs') "public class Foo {`n    public void Bar() { }`n}"
    $null = Invoke-Git $src @('add', '-A')
    $null = Invoke-Git $src @('commit', '-q', '-m', 'code')
    $c = New-Case 'digest'
    Add-AreaLab $c.State $c.Fleet 'area-a' $src 'src' | Out-Null
    Add-AreaLab $c.State $c.Fleet 'area-b' $src 'src' | Out-Null
    Add-AreaLab $c.State $c.Fleet 'area-c' $src 'src' | Out-Null
    Set-Owners $c.State 'area-a' 'src/**' | Out-Null
    Set-Owners $c.State 'area-b' 'src/b/**' | Out-Null
    Set-Owners $c.State 'area-c' 'src/c/**' | Out-Null
    Write-Json (Join-Path $c.State 'deps.json') ([ordered]@{
        'area-b' = [ordered]@{ areas = @('area-a') }
        'area-c' = [ordered]@{ paths = @('src/other/**') }
        'area-d' = [ordered]@{ paths = @('src/code.cs') }
    })
    Set-Config $c.State 10 3 0 100
    $brief = New-Brief $c.Root 'digest-brief.md' '# digest brief'
    $null = Enqueue $c.State 'area-a' $brief
    $plant = Join-Path $c.Fleet 'area-a\src\code.cs'
    $vars = @{ FAKE_DSH_MODE = 'write-file'; FAKE_PLANT = $plant; FAKE_DSH_WRITE_TEXT = "public class Foo {`n    public void Bar() { }`n    public int Baz;`n}"; FAKE_DSH_QUIET_MS = '200' }
    $null = Invoke-Orch $c.State @('fleet', 'tick') $vars
    Wait-Finish $c.State $vars
    $job = Get-JobForArea $c.State 'area-a'
    Check 'the finish is a pass and offered for landing' ($null -ne $job -and [string]$job.result -eq 'pass' -and [bool]$job.offeredForLanding) ($job | ConvertTo-Json -Compress)
    $areaFile = Join-Path $c.State 'areas\area-a.md'
    $text = ''; if ([IO.File]::Exists($areaFile)) { $text = [IO.File]::ReadAllText($areaFile) }
    Check 'the area file is written with the required sections' ($text -match '(?m)^## Goal' -and $text -match '(?m)^## Last run' -and $text -match '(?m)^## Result' -and $text -match '(?m)^## Files changed' -and $text -match '(?m)^## Public signatures' -and $text -match '(?m)^## Open questions') $text
    Check 'the area file is under 150 lines' ((@($text -split "`r?`n")).Count -lt 150) "lines=$((@($text -split "`r?`n")).Count)"
    Check 'the area file lists the changed path and signature' ($text -match 'src[\\/]code\.cs' -and $text -match 'Baz') $text
    $bInbox = Join-Path $c.State 'mail\area-b\inbox'
    $bFiles = @(); if ([IO.Directory]::Exists($bInbox)) { $bFiles = @(Get-ChildItem -LiteralPath $bInbox -File -Filter '*.json') }
    $mailText = ''
    if ($bFiles.Count -gt 0) { $mailText = [IO.File]::ReadAllText($bFiles[0].FullName) }
    Check 'one digest message is sent to the area dependent' ($bFiles.Count -eq 1 -and $mailText -match 'src[\\/]code\.cs' -and $mailText -match 'Baz' -and $mailText -match '(?i)result') "count=$($bFiles.Count) $mailText"
    $dInbox = Join-Path $c.State 'mail\area-d\inbox'
    $dFiles = 0; if ([IO.Directory]::Exists($dInbox)) { $dFiles = @(Get-ChildItem -LiteralPath $dInbox -File -Filter '*.json').Count }
    Check 'one digest message is sent to a path dependent' ($dFiles -eq 1) "count=$dFiles"
    $cInbox = Join-Path $c.State 'mail\area-c\inbox'
    $cFiles = 0; if ([IO.Directory]::Exists($cInbox)) { $cFiles = @(Get-ChildItem -LiteralPath $cInbox -File -Filter '*.json').Count }
    Check 'no digest is sent to a non-dependent' ($cFiles -eq 0) "count=$cFiles"
}

function Test-Header {
    $src = New-FakeSource 'source-header'
    $c = New-Case 'header'
    Add-AreaLab $c.State $c.Fleet 'head-area' $src 'src' | Out-Null
    Set-Owners $c.State 'head-area' 'src/head/**,docs/head.md' | Out-Null
    for ($i = 1; $i -le 4; $i++) {
        $null = Invoke-Orch $c.State @('msg', 'send', '-To', 'head-area', '-From', 'sender', '-Words', ('digest {0}' -f $i))
        Start-Sleep -Milliseconds 20
    }
    Set-Config $c.State 10 3 0 100
    $brief = New-Brief $c.Root 'header-brief.md' '# header brief'
    $record = Join-Path $c.Root 'stdin.json'
    $null = Enqueue $c.State 'head-area' $brief
    $vars = @{ FAKE_DSH_MODE = 'record'; FAKE_DSH_RECORD = $record }
    $null = Invoke-Orch $c.State @('fleet', 'tick') $vars
    for ($i = 0; $i -lt 100 -and -not (Test-Path -LiteralPath $record); $i++) { Start-Sleep -Milliseconds 100 }
    $stdin = ''
    if (Test-Path -LiteralPath $record) { try { $stdin = [string](ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($record))).stdin } catch { } }
    Wait-Finish $c.State
    Check 'the new start''s stdin has the area header and area file' ($stdin -match 'area: head-area' -and $stdin -match 'areas[\\/]head-area\.md') $stdin
    Check 'the header has the ownership globs' ($stdin -match 'src/head/\*\*' -and $stdin -match 'docs/head\.md') $stdin
    Check 'the header has the last three digests, oldest first' ($stdin -match 'digest 2' -and $stdin -match 'digest 3' -and $stdin -match 'digest 4' -and $stdin -notmatch 'digest 1') $stdin
}

function Test-Hub {
    $src = New-FakeSource 'source-hub'
    $c = New-Case 'hub'
    Set-Config $c.State 1 3 0 100
    $brief = New-Brief $root 'hub-brief.md' '# hub brief'
    $areas = @('hub-a', 'hub-b', 'hub-c')
    foreach ($area in $areas) {
        Add-AreaLab $c.State $c.Fleet $area $src 'src' | Out-Null
        Set-Owners $c.State $area ("src/$area/**") | Out-Null
        $null = Enqueue $c.State $area $brief
    }
    $null = Invoke-Orch $c.State @('fleet', 'tick') $script:quietVars
    $running = @(Get-RunningJobs $c.State)
    Check 'hub setup has one running job' ($running.Count -eq 1) "running=$($running.Count)"
    $stateJobs = @(Get-Jobs $c.State)
    $queued = @($stateJobs | Where-Object { [string]$_.state -eq 'queued' })
    $refused = @($stateJobs | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_.lastRefusedReason) })
    $runLab = ''
    if ($running.Count -gt 0) { $runLab = [string]$running[0].labRoot }
    $bridgeRoots = @()
    foreach ($area in $areas) { $bridgeRoots += (Join-Path $c.Fleet "$area\artifacts\agent-bridge") }
    $vars = @{ ORCH_TEST_USAGE_BRIDGE_ROOTS = ($bridgeRoots -join ';'); ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $c.Root 'no-claude') }
    $page = Get-Page $c.State $vars
    Check 'hub page builds' ($page.exit -eq 0 -and $null -ne $page.data) "exit=$($page.exit) $($page.err)"
    $fleet = $page.data.fleet
    Check 'the Fleet card has the store''s queued count' ($null -ne $fleet -and [int]$fleet.queued -eq $queued.Count) "page=$($fleet | ConvertTo-Json -Compress) store=$($queued.Count)"
    Check 'the Fleet card has the store''s running count' ($null -ne $fleet -and [int]$fleet.running -eq $running.Count) "page=$($fleet | ConvertTo-Json -Compress) store=$($running.Count)"
    Check 'the Fleet card has the store''s refused count and reason' ($null -ne $fleet -and [int]$fleet.refused -eq $refused.Count -and -not [string]::IsNullOrWhiteSpace([string]$fleet.latestReason)) "page=$($fleet | ConvertTo-Json -Compress) store=$($refused.Count)"
    Check 'the Fleet card shows the limits' ($null -ne $fleet -and [int]$fleet.limits.maxWorkers -eq 1 -and $page.text -match 'id="fleet-card"' -and $page.text -match '(?i)queued') "page=$($page.text.Substring(0, [Math]::Min(400, $page.text.Length)))"
    $row = $null
    if ($null -ne $page.data -and $null -ne $page.data.processes) { $row = @($page.data.processes | Where-Object { [string]$_.area -eq [string]$running[0].area })[0] }
    Check 'the Running tab worker row has area, lab and owned glob count' ($null -ne $row -and -not [string]::IsNullOrWhiteSpace([string]$row.area) -and -not [string]::IsNullOrWhiteSpace([string]$row.lab) -and [int]$row.ownedGlobs -ge 1) ($row | ConvertTo-Json -Compress)
    Check 'the Running tab HTML shows the worker area and globs' ($page.text -match [regex]::Escape([string]$running[0].area) -and $page.text -match '(?i)glob') "area=$([string]$running[0].area)"
    Cancel-Running $c.State
}
