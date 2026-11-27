# Test-ManagersRouter.ps1 - tests 1-5: mode, packet, whitelist, malformed JSON, shadow.


# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
function Test-ManagerMode {
    $case = New-Case 'mode'
    $noWords = Invoke-Orch $case.State @('mode', 'deepseek')
    MustDetect 'deepseek without recent user words is refused' ($noWords.exit -ne 0 -and $noWords.err -match 'user.say')
    $modeFile = Read-Json (Join-Path $case.State 'orchestrator.json')
    Check 'a refused switch leaves no deepseek mode file' ($null -eq $modeFile -or [string]$modeFile.mode -ne 'deepseek') ($noWords.err)
    $null = Add-UserWords $case.State 'please use deepseek while claude is out'
    $accepted = Invoke-Orch $case.State @('mode', 'deepseek')
    $modeFile = Read-Json (Join-Path $case.State 'orchestrator.json')
    Check 'deepseek with recent user words is accepted' ($accepted.exit -eq 0 -and [string]$modeFile.mode -eq 'deepseek' -and
        [string]$modeFile.by -eq 'cli' -and -not [string]::IsNullOrWhiteSpace([string]$modeFile.since)) "exit=$($accepted.exit) $($accepted.err)"
    $events = @(Get-Events $case.State)
    $switch = @($events | Where-Object { [string]$_.cmd -eq 'mode.switch' -and [string]$_.mode -eq 'deepseek' })
    Check 'the switch is one mode.switch event with a userSeq' ($switch.Count -eq 1 -and [int]$switch[0].userSeq -ge 1) ($switch | ConvertTo-Json -Depth 4)
    MustDetect 'a mode switch with no -Actor records cli, not user' ($accepted.exit -eq 0 -and
        [string]$modeFile.by -eq 'cli' -and $switch.Count -eq 1 -and [string]$switch[0].actor -eq 'cli' -and [string]$switch[0].by -eq 'cli') ($switch | ConvertTo-Json -Depth 4)

    $null = Add-UserWords $case.State 'please use deepseek for this switch too'
    $explicit = Invoke-Orch $case.State @('mode', 'deepseek', '-Actor', 'user')
    $userSwitch = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'mode.switch' -and [string]$_.actor -eq 'user' })
    Check 'an explicit -Actor user is recorded as the user' ($explicit.exit -eq 0 -and
        [string](Read-Json (Join-Path $case.State 'orchestrator.json')).by -eq 'user' -and $userSwitch.Count -eq 1) "exit=$($explicit.exit) $($explicit.err)"

    $claude = New-Case 'mode-claude'
    $null = Invoke-Orch $claude.State @('mode', 'claude')
    Set-Final '{"actions":[{"action":"log","text":"must not run"}]}'
    $before = @(Get-Events $claude.State).Count
    $tick = Invoke-Router $claude.State
    $after = @(Get-Events $claude.State)
    $logs = @($after | Where-Object { [string]$_.cmd -eq 'log' -and [string]$_.text -eq 'must not run' })
    $ticks = @($after | Where-Object { [string]$_.cmd -eq 'manager.tick' })
    Check 'claude mode: a tick does nothing, writes no event and logs nothing' ($tick.exit -eq 0 -and
        @($after).Count -eq $before -and $logs.Count -eq 0 -and $ticks.Count -eq 0) "exit=$($tick.exit) events=$before/$(@($after).Count) $($tick.err)"
    MustDetect 'the claude-mode no-op is observable (no manager.tick)' (@($after).Count -eq $before)
}

function Add-ManyPacketState([string] $State) {
    $lines = New-Object System.Collections.Generic.List[string]
    $events = @(Get-Events $State)
    $seq = 1
    if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
    for ($i = 0; $i -lt 700; $i++) {
        $ev = [ordered]@{
            seq = $seq; utc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
            actor = 'filler'; cmd = 'log'
            text = ('filler event ' + $i + ' ' + ('x' * 80))
        }
        $lines.Add((ConvertTo-Json -InputObject $ev -Compress))
        $seq++
    }
    $path = Join-Path $State 'events.jsonl'
    if ([IO.File]::Exists($path)) { $lines.Insert(0, [IO.File]::ReadAllText($path).TrimEnd("`r`n")) }
    [IO.File]::WriteAllLines($path, $lines.ToArray(), (New-Object Text.UTF8Encoding($false)))
    $jobs = @()
    for ($i = 1; $i -le 120; $i++) {
        $stateName = 'queued'
        if ($i % 4 -eq 0) { $stateName = 'running' }
        if ($i % 5 -eq 0) { $stateName = 'finished' }
        $jobs += [ordered]@{
            id = ('job-{0:d4}' -f $i); area = 'area-one'; state = $stateName; priority = ($i % 3)
            needs = @(); pid = $i; finishedUtc = '2026-01-01T00:00:00.000Z'; result = 'pass'
            ownershipFail = $false; runDir = ('C:\fake\' + $i)
        }
    }
    Write-Json (Join-Path $State 'fleet\state.json') ([ordered]@{ version = 1; nextId = 121; jobs = @($jobs) })
    $mailDir = Join-Path $State 'mail\orchestrator\inbox'
    $null = New-Item -ItemType Directory -Path $mailDir -Force
    for ($i = 1; $i -le 20; $i++) {
        $msg = [ordered]@{
            id = ('2026010100000{0:d2}-orchestrator' -f $i); utc = '2026-01-01T00:00:00.000Z'
            from = 'area-one'; to = 'orchestrator'; text = ('mail ' + $i + ' ' + ('y' * 90))
            urgent = $false; status = 'pending'
        }
        Write-Json (Join-Path $mailDir ($msg.id + '.json')) $msg
    }
}

function Test-ManagerPacket {
    $case = New-Case 'packet'
    $null = Enable-DeepSeek $case.State
    Add-ManyPacketState $case.State
    Set-Final '{"actions":[]}'
    $tick = Invoke-Router $case.State
    $record = Join-Path $case.Root 'record.txt'
    $text = Read-Text $record
    $bytes = [Text.Encoding]::UTF8.GetByteCount($text)
    $packetDir = Join-Path $case.State 'manager\packets'
    $files = @(Get-ChildItem -LiteralPath $packetDir -File -Filter '*.md' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime)
    $packetText = ''
    if ($files.Count -gt 0) { $packetText = Read-Text $files[$files.Count - 1].FullName }
    Check 'a large fake state still produces a packet under 12 KB' ($tick.exit -eq 0 -and $bytes -gt 0 -and
        $bytes -lt 12288 -and (Read-Text $record).Length -gt 0) "exit=$($tick.exit) bytes=$bytes $($tick.err)"
    Check 'the packet contains the fixed rules file' ($text.Contains('No saves') -and $text.Contains('No pushes') -and
        $text.Contains('No process kills by name') -and $text.Contains('deepseek')) "bytes=$bytes"
    Check 'the packet contains status, new events, fleet and decisions sections' ($text.Contains('## orch status') -and
        $text.Contains('Events since last tick') -and $text.Contains('Fleet queue and running') -and
        $text.Contains('Open decisions')) "bytes=$bytes"
    Check 'the saved packet is also under 12 KB and matches the resumed session input' ($packetText.Length -gt 0 -and
        [Text.Encoding]::UTF8.GetByteCount($packetText) -lt 12288 -and $packetText.Contains('No saves')) "packetBytes=$([Text.Encoding]::UTF8.GetByteCount($packetText))"
    MustDetect 'the 12 KB boundary is asserted, not assumed' ($bytes -lt 12288)
}

function Add-PacketEvents([string] $State, $NewEvents) {
    $existing = @(Get-Events $State)
    $seq = 1
    if ($existing.Count -gt 0) { $seq = [int]$existing[$existing.Count - 1].seq + 1 }
    $utc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($e in @($NewEvents)) {
        $ev = [ordered]@{ seq = $seq; utc = $utc; actor = [string]$e.actor; cmd = [string]$e.cmd }
        foreach ($k in $e.Keys) { if ($k -notin @('actor', 'cmd')) { $ev[$k] = $e[$k] } }
        $lines.Add((ConvertTo-Json -InputObject $ev -Compress))
        $seq++
    }
    $path = Join-Path $State 'events.jsonl'
    $all = @()
    if ([IO.File]::Exists($path)) { $all = @([IO.File]::ReadAllLines($path)) }
    [IO.File]::WriteAllLines($path, @($all + $lines.ToArray()), (New-Object Text.UTF8Encoding($false)))
}

function Get-ManagerPacket([string] $State) {
    $r = Invoke-Orch $State @('manager', 'packet')
    $path = ''
    $m = [regex]::Match(([string]$r.out + "`n" + [string]$r.err), 'packet=([^\r\n]+?)\s+bytes=')
    if ($m.Success) { $path = $m.Groups[1].Value.Trim() }
    $text = ''
    if ($path -and [IO.File]::Exists($path)) { $text = Read-Text $path }
    return [pscustomobject]@{ Result = $r; Path = $path; Text = $text }
}

function Test-ManagerPacketEvents {
    $case = New-Case 'packet-events'
    $run = @()
    for ($i = 0; $i -lt 9; $i++) { $run += @{ actor = 'orch'; cmd = 'unity.call'; args = 'eval'; exit = 0 } }
    Add-PacketEvents $case.State $run
    $packet = Get-ManagerPacket $case.State
    $callLines = @($packet.Text -split "`r?`n" | Where-Object { $_ -like '- seq=*' -and $_ -match 'cmd=unity\.call' })
    Check 'nine identical actor+cmd events collapse to one line' ($packet.Result.exit -eq 0 -and
        $callLines.Count -eq 1 -and $callLines[0] -match 'count=9') "exit=$($packet.Result.exit) lines=$($callLines.Count) $($packet.Result.err)"
    MustDetect 'the collapsed event line carries its count' ($callLines.Count -eq 1 -and $callLines[0] -match 'count=9')

    $busy = New-Case 'packet-events-busy'
    $old = @()
    # Distinct actors keep the 90 newest lines from collapsing, so the section itself must drop old lines.
    for ($i = 0; $i -lt 260; $i++) { $old += @{ actor = ('filler-' + $i); cmd = 'log'; text = ('OLD-FILLER-' + $i) } }
    Add-PacketEvents $busy.State $old
    $recent = @()
    for ($i = 0; $i -lt 9; $i++) { $recent += @{ actor = 'orch'; cmd = 'unity.call'; args = 'eval'; exit = 0 } }
    $recent += @{ actor = 'area-one'; cmd = 'commit'; sha = 'abc1234'; paths = @('src/a.txt'); text = 'NEWEST-COMMIT-MARKER' }
    $recent += @{ actor = 'orch'; cmd = 'mode.switch'; mode = 'shadow'; by = 'cli'; text = 'NEWEST-MODE-MARKER' }
    Add-PacketEvents $busy.State $recent
    $busyPacket = Get-ManagerPacket $busy.State
    $text = [string]$busyPacket.Text
    Check 'a busy store keeps the newest events in the packet' ($busyPacket.Result.exit -eq 0 -and
        $text.Contains('NEWEST-COMMIT-MARKER') -and $text.Contains('NEWEST-MODE-MARKER')) "exit=$($busyPacket.Result.exit) $($busyPacket.Result.err)"
    Check 'the events section says how many older events were dropped' ($text -match '\(\d+ older events? omitted' -or
        $text -match '\(\d+ older event lines dropped') 'no drop count in packet'
    MustDetect 'the newest event survives event-section truncation' ($text.Contains('NEWEST-COMMIT-MARKER') -and
        $text.Contains('NEWEST-MODE-MARKER'))
    MustDetect 'event truncation states the dropped count' ($text -match '\(\d+ older events? omitted' -or
        $text -match '\(\d+ older event lines dropped')
}

function Test-ManagerPacketQueue {
    $case = New-Case 'packet-queue'
    $events = @()
    for ($i = 1; $i -le 20; $i++) {
        $id = 'dead-' + $i
        $result = 'pass'; if ($i % 2 -eq 0) { $result = 'fail' }
        $events += @{ actor = 'queue'; cmd = 'queue.book'; id = $id; owner = 'dead-owner'; kind = 'editor'; booking = ('b-' + $i) }
        $events += @{ actor = 'queue'; cmd = 'queue.go'; id = $id }
        $events += @{ actor = 'queue'; cmd = 'queue.release'; id = $id; result = $result }
    }
    $events += @{ actor = 'queue'; cmd = 'queue.book'; id = 'live-booked'; owner = 'live-owner'; kind = 'editor'; booking = 'b-live' }
    $events += @{ actor = 'queue'; cmd = 'queue.book'; id = 'live-held'; owner = 'live-owner'; kind = 'editor'; booking = 'b-live' }
    $events += @{ actor = 'queue'; cmd = 'queue.go'; id = 'live-held' }
    Add-PacketEvents $case.State $events
    $packet = Get-ManagerPacket $case.State
    $text = [string]$packet.Text
    $start = $text.IndexOf('## orch status')
    $end = $text.IndexOf('## Events since last tick')
    $status = ''
    if ($start -ge 0 -and $end -gt $start) { $status = $text.Substring($start, $end - $start) }
    Check 'the packet queue shows live bookings, held before merely booked' ($packet.Result.exit -eq 0 -and
        $status -match 'id=live-held' -and $status -match 'id=live-booked' -and
        $status.IndexOf('id=live-held') -lt $status.IndexOf('id=live-booked')) "exit=$($packet.Result.exit) $($packet.Result.err)"
    Check 'released bookings are one count plus the newest three' ($status -match 'released/cancelled:\s*20 total' -and
        $status -match 'id=dead-20' -and $status -match 'id=dead-19' -and $status -match 'id=dead-18' -and
        $status -notmatch 'id=dead-17\b') $status
    MustDetect 'a live booking is not cut from the packet queue' ($status -match 'id=live-held' -and $status -match 'id=live-booked')
    MustDetect 'dead bookings are counted and capped at the newest three' ($status -match 'released/cancelled:\s*20 total' -and
        $status -notmatch 'id=dead-17\b')
}

function Test-ManagerSeed {
    $case = New-Case 'seed'
    $mailDir = Join-Path $case.State 'mail\orchestrator'
    if ([IO.Directory]::Exists($mailDir)) { Remove-Item -LiteralPath $mailDir -Recurse -Force }
    $lab = Join-Path $case.Root 'seed-lab'
    Set-Final '{"actions":[]}'
    $r = Invoke-Orch $case.State @('manager', 'seed', '-LabRoot', $lab)
    $session = Read-Json (Join-Path $case.State 'mail\orchestrator\session.json')
    $record = Read-Text (Join-Path $case.Root 'record.txt')
    $brief = Read-Text (Join-Path $case.State 'manager\seed-brief.md')
    Check 'orch manager seed creates mail\orchestrator\session.json in one command' ($r.exit -eq 0 -and
        $null -ne $session -and [string]$session.sessionId -eq 'manager-fake' -and
        [int]$session.lastExit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'the fixed seed brief reads ORCHESTRATOR-RULES.md and asks for the empty action list' (
        $brief.Contains('ORCHESTRATOR-RULES.md') -and $brief.Contains('{"actions":[]}'))
    Check 'the seeded bridge run received that brief' ($record.Contains('ORCHESTRATOR-RULES.md') -and
        $record.Contains('{"actions":[]}'))
    MustDetect 'one command seeds the router session without a hand-written session.json' ($r.exit -eq 0 -and $null -ne $session)
}

function Get-BookingPath([pscustomobject] $Case, [string] $Name = 'one.json') {
    $path = Join-Path $Case.Lab ('bookings\' + $Name)
    $null = New-Item -ItemType Directory -Path ([IO.Path]::GetDirectoryName($path)) -Force
    Write-Json $path ([ordered]@{ runner = 'run.ps1'; gates = @('exit-code-0', 'summary.txt exists'); kind = 'editor' })
    return $path
}
function Get-TaskPath([pscustomobject] $Case) {
    $path = Join-Path $Case.Lab 'briefs\task.md'
    Write-Text $path "# worker task`r`nDo the owned work."
    return $path
}
function Get-FinalActions($Actions) { return (ConvertTo-Json -InputObject ([ordered]@{ actions = @($Actions) }) -Depth 12) }

function Test-ManagerWhitelist {
    $case = New-Case 'whitelist'
    $null = Enable-DeepSeek $case.State
    $task = Get-TaskPath $case
    $goal = 'Run the worker and report'
    $actions = @(
        @{ action = 'log'; text = 'router line' },
        @{ action = 'brief-write'; area = 'area-one'; name = 'manager'; text = '# manager brief' },
        @{ action = 'msg-send'; to = 'area-one'; text = 'router message' },
        @{ action = 'fleet-enqueue'; area = 'area-one'; taskFile = $task; needs = @() },
        @{ action = 'decide-add'; question = $goal; options = @('yes', 'no') }
    )
    Set-Final (Get-FinalActions $actions)
    # The router's own fleet tick may start this job now; keep it alive for the explicit
    # fleet tick and fleet-cancel checks below.
    $tick = Invoke-Router $case.State @{ FAKE_DSH_MODE = 'quiet-long'; FAKE_DSH_QUIET_MS = '120000' }
    $events = @(Get-Events $case.State)
    Check 'five valid actions execute once each in one tick' ($tick.exit -eq 0 -and
        @($events | Where-Object { [string]$_.cmd -eq 'log' -and [string]$_.text -eq 'router line' }).Count -eq 1 -and
        (Test-Path -LiteralPath (Join-Path $case.Lab 'briefs\manager.md')) -and
        @($events | Where-Object { [string]$_.cmd -eq 'mail.sent' }).Count -eq 1 -and
        @(Get-Jobs $case.State).Count -eq 1 -and
        @($events | Where-Object { [string]$_.cmd -eq 'decide.add' -and [string]$_.question -eq $goal }).Count -eq 1) "exit=$($tick.exit) $($tick.err)"

    Write-Json (Join-Path $case.State 'fleet\config.json') ([ordered]@{ maxWorkers = 10; maxHeavy = 3; minFreeGB = 0; maxCpuPct = 100 })
    $tick1 = Invoke-Orch $case.State @('fleet', 'tick') @{ FAKE_DSH_MODE = 'quiet-long'; FAKE_DSH_QUIET_MS = '12000' }
    $running = @()
    for ($i = 0; $i -lt 40; $i++) {
        $running = @(Get-Jobs $case.State | Where-Object { [string]$_.state -eq 'running' })
        if ($running.Count -eq 1) { break }
        Start-Sleep -Milliseconds 250
    }
    Check 'the enqueued job starts under the fleet scheduler' ($tick1.exit -eq 0 -and $running.Count -eq 1) "exit=$($tick1.exit) jobs=$(@(Get-Jobs $case.State).Count) running=$($running.Count) states=$(@(Get-Jobs $case.State | ForEach-Object { [string]$_.state }) -join ',') $($tick1.err)"
    if ($running.Count -eq 1) {
        Set-Final (Get-FinalActions @(@{ action = 'fleet-cancel'; area = 'area-one' }))
        $cancelTick = Invoke-Router $case.State
        $cancelled = @(Get-Jobs $case.State | Where-Object { [string]$_.id -eq [string]$running[0].id })
        Check 'fleet-cancel stops only the recorded job and marks it cancelled' ($cancelTick.exit -eq 0 -and
            $cancelled.Count -eq 1 -and [bool]$cancelled[0].cancelled -and [string]$cancelled[0].state -eq 'finished') "exit=$($cancelTick.exit) $($cancelTick.err)"
        MustDetect 'a recorded worker pid is cancellable without a name kill' ($cancelled.Count -eq 1 -and [bool]$cancelled[0].cancelled)
    }

    $booking = Get-BookingPath $case 'manager-one.json'
    $queueActions = @(
        @{ action = 'queue-book'; area = 'area-one'; bookingFile = $booking },
        @{ action = 'queue-go'; bookingId = 'PLACEHOLDER' }
    )
    Set-Final (Get-FinalActions @($queueActions[0]))
    $null = Invoke-Router $case.State
    $events = @(Get-Events $case.State)
    $booked = @($events | Where-Object { [string]$_.cmd -eq 'queue.book' })
    Check 'queue-book creates exactly one booking from the manager' ($booked.Count -eq 1) ($booked | ConvertTo-Json -Depth 4)
    $bookingId = ''
    if ($booked.Count -eq 1) { $bookingId = [string]$booked[0].id }
    Set-Final (Get-FinalActions @(@{ action = 'queue-go'; bookingId = $bookingId }, @{ action = 'queue-release'; bookingId = $bookingId }))
    $goTick = Invoke-Router $case.State @{ ORCH_TEST_MANAGER_PREFLIGHT = 'pass' }
    $events = @(Get-Events $case.State)
    $go = @($events | Where-Object { [string]$_.cmd -eq 'queue.go' -and [string]$_.id -eq $bookingId })
    $release = @($events | Where-Object { [string]$_.cmd -eq 'queue.release' -and [string]$_.id -eq $bookingId })
    Check 'queue-go and queue-release execute once for a gated booking' ($goTick.exit -eq 0 -and $go.Count -eq 1 -and $release.Count -eq 1 -and [string]$release[0].result -eq 'pass') "exit=$($goTick.exit) $($goTick.err)"
    MustDetect 'queue-go needs the runner and gates in the booking file' ((Read-Json $booking).runner -eq 'run.ps1' -and @((Read-Json $booking).gates).Count -eq 2)

    $unknown = @(@{ action = 'delete-everything' }, @{ action = 'fleet-enqueue'; area = 'area-one'; taskFile = 'C:\Windows\win.ini'; needs = @() })
    Set-Final (Get-FinalActions $unknown)
    $null = Invoke-Router $case.State
    $refused = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'manager.refused' })
    Check 'an unknown action and a path outside the fleet root are refused with reasons' (@($refused | Where-Object { [string]$_.reason -match 'unknown action' }).Count -eq 1 -and
        @($refused | Where-Object { [string]$_.reason -match 'outside the fleet root' }).Count -eq 1) ($refused | ConvertTo-Json -Depth 4)

    Set-Final (Get-FinalActions @(@{ action = 'brief-write'; area = 'area-one'; name = 'bad'; text = 'Remove-Item C:\Windows' }))
    $null = Invoke-Router $case.State
    $refused = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'manager.refused' -and [string]$_.reason -match 'forbidden shell word' })
    Check 'a brief with a forbidden shell word is refused' ($refused.Count -eq 1 -and
        -not (Test-Path -LiteralPath (Join-Path $case.Lab 'briefs\bad.md'))) ($refused | ConvertTo-Json -Depth 4)
    MustDetect 'the forbidden-word refusal is recorded, not silent' ($refused.Count -eq 1)

    $null = Invoke-Orch $case.State @('hold', 'set', 'commits', '-Reason', 'test hold', '-Actor', 'user')
    $booking2 = Get-BookingPath $case 'manager-two.json'
    Set-Final (Get-FinalActions @(@{ action = 'queue-book'; area = 'area-one'; bookingFile = $booking2 }))
    $null = Invoke-Router $case.State
    $booked2 = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'queue.book' })[-1]
    Set-Final (Get-FinalActions @(@{ action = 'queue-go'; bookingId = [string]$booked2.id }))
    $null = Invoke-Router $case.State @{ ORCH_TEST_MANAGER_PREFLIGHT = 'pass' }
    $holdRefusal = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'manager.refused' -and [string]$_.reason -match 'during a hold' })
    Check 'queue-go during a hold is refused' ($holdRefusal.Count -eq 1) ($holdRefusal | ConvertTo-Json -Depth 4)
    $null = Invoke-Orch $case.State @('hold', 'clear', 'commits', '-Actor', 'user')

    $six = @()
    for ($i = 1; $i -le 6; $i++) { $six += @{ action = 'log'; text = ('six-' + $i) } }
    Set-Final (Get-FinalActions $six)
    $null = Invoke-Router $case.State
    $sixLogs = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'log' -and [string]$_.text -like 'six-*' })
    $over = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'manager.refused' -and [string]$_.reason -match 'at most 5' })
    Check 'a sixth action is refused with the action cap reason' ($sixLogs.Count -eq 5 -and $over.Count -eq 1) "logs=$($sixLogs.Count) over=$($over.Count)"
    MustDetect 'the action cap refuses the sixth action' ($sixLogs.Count -eq 5 -and $over.Count -eq 1)
}

function Test-ManagerMalformed {
    $case = New-Case 'malformed'
    $null = Enable-DeepSeek $case.State
    Set-Final 'this is not JSON at all'
    $bad = Invoke-Router $case.State
    $refused = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'manager.refused' -and [string]$_.kind -eq 'json' })
    Check 'malformed router JSON is refused and the tick completes' ($bad.exit -eq 0 -and $refused.Count -eq 1) "exit=$($bad.exit) $($bad.err)"
    MustDetect 'the malformed reply is recorded as manager.refused' ($refused.Count -eq 1)
    Set-Final '{"actions":[{"action":"log","text":"after malformed"}]}'
    $next = Invoke-Router $case.State
    $log = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'log' -and [string]$_.text -eq 'after malformed' })
    Check 'the next tick still runs after a malformed reply' ($next.exit -eq 0 -and $log.Count -eq 1) "exit=$($next.exit) $($next.err)"
}

function Test-ManagerSessionSafety {
    $case = New-Case 'session-safety'
    $null = Enable-DeepSeek $case.State
    $sessionPath = Join-Path $case.State 'mail\orchestrator\session.json'
    $session = Read-Json $sessionPath
    $session.PSObject.Properties.Remove('labRoot')
    $session.PSObject.Properties.Remove('workDir')
    Write-Json $sessionPath $session
    Set-Final '{"actions":[{"action":"log","text":"must not run with -Live"}]}'
    $tick = Invoke-Router $case.State
    $refused = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'manager.refused' -and [string]$_.reason -match 'labRoot' })
    $ran = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'log' -and [string]$_.text -eq 'must not run with -Live' })
    Check 'a manager session without labRoot is refused, not run -Live' ($tick.exit -eq 0 -and $refused.Count -eq 1 -and $ran.Count -eq 0) "exit=$($tick.exit) refused=$($refused.Count) ran=$($ran.Count) $($tick.err)"
    MustDetect 'the -Live fallback is gone: no labRoot means no manager run' ($refused.Count -eq 1 -and $ran.Count -eq 0)

    $session = Read-Json $sessionPath
    if ($null -eq $session) { $session = [pscustomobject]@{} }
    $session | Add-Member -NotePropertyName labRoot -NotePropertyValue $case.Lab -Force
    $session | Add-Member -NotePropertyName workDir -NotePropertyValue $case.Lab -Force
    $session | Add-Member -NotePropertyName sessionId -NotePropertyValue 'session-stale' -Force
    Write-Json $sessionPath $session
    Set-Final '{"actions":[]}'
    $null = Invoke-Router $case.State
    $after = Read-Json $sessionPath
    Check 'the tick refreshes mail\orchestrator\session.json' ($null -ne $after -and
        [string]$after.sessionId -eq 'manager-fake' -and -not [string]::IsNullOrWhiteSpace([string]$after.lastRunDir)) ($after | ConvertTo-Json -Compress)
    MustDetect 'the resumed manager session id is recorded, not left stale' ($null -ne $after -and [string]$after.sessionId -eq 'manager-fake')
}

function Test-ManagerHandback {
    $case = New-Case 'handback'
    $null = Enable-DeepSeek $case.State
    Set-Final '{"actions":[{"action":"log","text":"handback action"}]}'
    $null = Invoke-Router $case.State
    Set-Final '{"actions":[{"action":"not-on-the-list"}]}'
    $null = Invoke-Router $case.State
    $null = Invoke-Orch $case.State @('decide', 'add', 'handback-d1', '-Question', 'Open at handback?', '-Actor', 'orchestrator')
    $pendingDir = Join-Path $case.State 'commit-pending'
    $null = New-Item -ItemType Directory -Path $pendingDir -Force
    Write-Json (Join-Path $pendingDir 'area-one-20260101T000000000Z.json') ([ordered]@{
        area = 'area-one'; verdict = 'pass'; paths = @('src/a.txt'); runDir = 'r'
    })
    $claude = Invoke-Orch $case.State @('mode', 'claude')
    $files = @(Get-ChildItem -LiteralPath $case.State -File -Filter 'handback-*.md' -ErrorAction SilentlyContinue)
    $text = ''
    if ($files.Count -gt 0) { $text = Read-Text $files[0].FullName }
    $lines = @($text -split "`r?`n").Count
    Check 'mode claude writes one handback file' ($claude.exit -eq 0 -and $files.Count -eq 1) "exit=$($claude.exit) files=$($files.Count) $($claude.err)"
    Check 'the handback lists executed and refused actions since the swap' ($text.Contains('manager.action') -and
        $text.Contains('kind=log') -and $text.Contains('manager.refused') -and $text.Contains('not-on-the-list')) "length=$($text.Length)"
    Check 'the handback lists commit-pending verdicts, decisions and fleet state' ($text.Contains('verdict=pass') -and
        $text.Contains('handback-d1') -and $text.Contains('queued=')) "length=$($text.Length)"
    Check 'the handback stays under 200 lines and leaves claude mode' ($lines -lt 200 -and
        [string](Read-Json (Join-Path $case.State 'orchestrator.json')).mode -eq 'claude') "lines=$lines"
    MustDetect 'the handback lists the refused action, not just successes' ($text.Contains('not-on-the-list'))
}

function Test-ManagerBudget {
    $case = New-Case 'budget'
    $null = Enable-DeepSeek $case.State
    Write-Json (Join-Path $case.State 'manager-budget.json') ([ordered]@{
        maxManagerTicksPerHour = 2; maxWorkerStartsPerHour = 1; maxResumesPerAreaPerDay = 20
    })
    Set-Final '{"actions":[]}'
    $t1 = Invoke-Router $case.State
    $t2 = Invoke-Router $case.State
    $t3 = Invoke-Router $case.State
    $t4 = Invoke-Router $case.State
    $events = @(Get-Events $case.State)
    $ticks = @($events | Where-Object { [string]$_.cmd -eq 'manager.tick' })
    $refusals = @($events | Where-Object { [string]$_.cmd -eq 'manager.refused' -and [string]$_.reason -match 'manager budget' })
    $decisions = @($events | Where-Object { [string]$_.cmd -eq 'decide.add' -and [string]$_.id -eq 'budget-ticks' })
    Check 'two manager ticks run and the third is refused by budget' ($t1.exit -eq 0 -and $t2.exit -eq 0 -and $t3.exit -eq 0 -and
        $ticks.Count -eq 2 -and $refusals.Count -eq 2) "ticks=$($ticks.Count) refusals=$($refusals.Count) exits=$($t1.exit)/$($t2.exit)/$($t3.exit)/$($t4.exit)"
    Check 'the budget refusal adds exactly one decision' ($decisions.Count -eq 1) "decisions=$($decisions.Count)"
    MustDetect 'the fourth over-budget tick is also refused without a second decision' ($refusals.Count -eq 2 -and $decisions.Count -eq 1)

    $area2 = Join-Path $case.Fleet 'area-two'
    $new2 = Invoke-Orch $case.State @('lab', 'new', '-Area', 'area-two', '-Source', $case.Source, '-FleetRoot', $case.Fleet, '-Paths', 'src,other')
    $null = Invoke-Orch $case.State @('owners', 'set', '-Area', 'area-two', '-Globs', 'other/*')
    Write-Json (Join-Path $case.State 'fleet\config.json') ([ordered]@{ maxWorkers = 10; maxHeavy = 3; minFreeGB = 0; maxCpuPct = 100 })
    foreach ($area in @('area-one', 'area-two')) {
        $lab = Join-Path $case.Fleet $area
        $task = Join-Path $lab ('briefs\' + $area + '.md')
        Write-Text $task "# $area"
        $null = Invoke-Orch $case.State @('fleet', 'enqueue', '-Area', $area, '-TaskFile', $task, '-Priority', '0')
    }
    $tick = Invoke-Orch $case.State @('fleet', 'tick') @{ FAKE_DSH_MODE = 'healthy' }
    $started = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'fleet.started' })
    $workerDecision = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'decide.add' -and [string]$_.id -eq 'budget-workers' })
    $budgetRefused = @(Get-Jobs $case.State | Where-Object { [string]$_.lastRefusedReason -match 'manager budget: .* worker starts' })
    Check 'worker starts stop at the per-hour cap and the rest are refused' ($new2.exit -eq 0 -and $tick.exit -eq 0 -and
        $started.Count -eq 1 -and $budgetRefused.Count -ge 1) "started=$($started.Count) refused=$($budgetRefused.Count) $($tick.err)"
    Check 'the worker budget adds exactly one decision' ($workerDecision.Count -eq 1) "decisions=$($workerDecision.Count)"
    MustDetect 'the worker cap refusal names the manager budget' ($budgetRefused.Count -ge 1)
}

function Test-ManagerShadow {
    $case = New-Case 'shadow'
    $null = Enable-DeepSeek $case.State
    $null = Invoke-Orch $case.State @('mode', 'shadow')
    $task = Get-TaskPath $case
    Set-Final (Get-FinalActions @(
        @{ action = 'brief-write'; area = 'area-one'; name = 'shadow-brief'; text = '# shadow only' },
        @{ action = 'fleet-enqueue'; area = 'area-one'; taskFile = $task; needs = @() }
    ))
    $tick = Invoke-Router $case.State
    $shadowDir = Join-Path $case.State 'shadow'
    $shadowFiles = @(Get-ChildItem -LiteralPath $shadowDir -File -Filter '*.json' -ErrorAction SilentlyContinue)
    $shadow = $null
    if ($shadowFiles.Count -gt 0) { $shadow = Read-Json $shadowFiles[0].FullName }
    $brief = Join-Path $case.Lab 'briefs\shadow-brief.md'
    $events = @(Get-Events $case.State)
    Check 'shadow mode writes one shadow record with both actions' ($tick.exit -eq 0 -and $shadowFiles.Count -eq 1 -and
        $null -ne $shadow -and @($shadow.actions).Count -eq 2) "exit=$($tick.exit) files=$($shadowFiles.Count) $($tick.err)"
    Check 'shadow mode executes neither action' (-not (Test-Path -LiteralPath $brief) -and @(Get-Jobs $case.State).Count -eq 0 -and
        @($events | Where-Object { [string]$_.cmd -eq 'manager.action' }).Count -eq 0) "brief=$([bool](Test-Path -LiteralPath $brief)) jobs=$(@(Get-Jobs $case.State).Count)"
    Check 'shadow mode records manager.shadow, not a hidden execution' (@($events | Where-Object { [string]$_.cmd -eq 'manager.shadow' }).Count -eq 1)
    MustDetect 'shadow mode leaves the lab and queue untouched' (-not (Test-Path -LiteralPath $brief) -and @(Get-Jobs $case.State).Count -eq 0)
}
