# OrchStore.ps1 - lock, durable append, validation/replay and derived files for orch.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Write-OrchTextAtomic)) { . (Join-Path $PSScriptRoot 'OrchStoreWrite.ps1') }
if (-not (Test-Path function:Get-OrchLiveRepoRoot)) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
if (-not (Test-Path function:Test-OrchChatHoldName)) { . (Join-Path $PSScriptRoot 'OrchChatStore.ps1') }

function Get-OrchUtc {
    return [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

# True only for a path under a lab test-state (A:\ZomberaTemp\orch-lab*\test-state).
# Test-only switches use this so a stray environment variable can never weaken production.
function Test-OrchUnderTestState {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        $full = [IO.Path]::GetFullPath($Path)
        return ($full -match '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]*\\test-state(\\|$)')
    } catch { return $false }
}

# The built-in default. A test may point it at a lab folder, but only under the lab's
# test-state: a stray environment variable can never redirect production.
function Get-OrchDefaultRoot {
    $fallback = 'A:\Zombera\artifacts\orch'
    $override = $env:ORCH_TEST_DEFAULT_ROOT
    if ([string]::IsNullOrWhiteSpace($override)) { return $fallback }
    try {
        $full = [IO.Path]::GetFullPath($override).TrimEnd('\')
        if (Test-OrchUnderTestState $full) { return $full }
    } catch { }
    return $fallback
}

# One place decides both the root and whether the caller named it. Only an explicit
# root (parameter or ORCH_ROOT) may report a missing store; the built-in default must
# stay byte-identical to the pre-phase-2 behaviour.
function Resolve-OrchRootInfo {
    param([string] $StateRoot, [string] $OrchRoot)
    $root = $StateRoot
    $explicit = -not [string]::IsNullOrWhiteSpace($root)
    if (-not $explicit) {
        $root = $OrchRoot
        $explicit = -not [string]::IsNullOrWhiteSpace($root)
    }
    if (-not $explicit) {
        $root = $env:ORCH_ROOT
        $explicit = -not [string]::IsNullOrWhiteSpace($root)
    }
    if (-not $explicit) {
        $root = $env:ORCH_STATE_ROOT
        $explicit = -not [string]::IsNullOrWhiteSpace($root)
    }
    if (-not $explicit) { $root = Get-OrchDefaultRoot }
    return [pscustomobject]@{ Root = [IO.Path]::GetFullPath($root); Explicit = $explicit }
}

function Resolve-OrchRoot {
    param([string] $StateRoot, [string] $OrchRoot)
    return (Resolve-OrchRootInfo -StateRoot $StateRoot -OrchRoot $OrchRoot).Root
}

# The single copy. A named root with no store is a configuration mistake worth seeing;
# the default root with no store is normal, and a stderr line there would break callers
# that run with $ErrorActionPreference = 'Stop' and capture stderr.
function Write-OrchNoStoreNotice {
    param([string] $Root, [bool] $Explicit)
    if (-not $Explicit) { return }
    [Console]::Error.WriteLine("orch: no store at $Root, not enforcing")
}

function Throw-Orch {
    param([int] $Code, [string] $Message)
    $ex = New-Object System.Exception($Message)
    $ex.Data['OrchExit'] = $Code
    throw $ex
}

function Test-OrchProp {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $false }
    # In-memory drafts are ordered dictionaries; replayed events are PSCustomObjects.
    if ($Object -is [System.Collections.IDictionary]) { return $Object.Contains($Name) }
    return ($null -ne $Object.PSObject.Properties[$Name])
}
# A line with the wrong command shape is corrupt just like a broken JSON line.
function Test-OrchEventShape {
    param($Evt)
    if (-not (Test-OrchProp $Evt 'seq') -or -not (Test-OrchProp $Evt 'utc') -or
        -not (Test-OrchProp $Evt 'actor') -or -not (Test-OrchProp $Evt 'cmd')) { return $false }
    if ([string]::IsNullOrWhiteSpace([string]$Evt.actor) -or [string]::IsNullOrWhiteSpace([string]$Evt.cmd)) { return $false }
    try {
        $null = [DateTime]::Parse([string]$Evt.utc, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind)
    } catch { return $false }
    $nonEmpty = @()
    switch ([string]$Evt.cmd) {
        'queue.book' { $nonEmpty = @('id', 'owner', 'kind', 'booking') }
        'queue.go' { $nonEmpty = @('id') }
        'queue.release' { $nonEmpty = @('id', 'result') }
        'queue.cancel' { $nonEmpty = @('id') }
        'queue.amend' { $nonEmpty = @('id') }
        'hold.set' { $nonEmpty = @('name', 'reason') }
        'hold.clear' { $nonEmpty = @('name') }
        'user.say' { $nonEmpty = @('chat'); if (-not (Test-OrchProp $Evt 'words')) { return $false } }
        'user.chat' { $nonEmpty = @('name', 'text'); if (-not (Test-OrchProp $Evt 'route')) { return $false } }
        'msg-send' { $nonEmpty = @('to', 'text') }
        'thread.send' { $nonEmpty = @('name', 'text') }
        'thread-send' { $nonEmpty = @('name', 'text') }
        'chat-carry' { $nonEmpty = @('to', 'text') }
        'fleet-enqueue' { $nonEmpty = @('area') }
        # The dashboard records the user's own button press. It is a consent event only
        # for holds this dashboard set; see Invoke-HoldClear.
        'user.click' { $nonEmpty = @('words') }
        'dispatch.request' { $nonEmpty = @('id', 'agent', 'text') }
        'dispatch.take' { $nonEmpty = @('id') }
        'mail.sent' { $nonEmpty = @('id', 'to', 'from') }
        'mail.delivered' { $nonEmpty = @('id', 'to') }
        'mail.failed' { $nonEmpty = @('id', 'to', 'reason') }
        'mail.urgent-stop' { $nonEmpty = @('address', 'pid') }
        # T23a: a per-conversation thread cap closed the thread and asked the user.
        'thread.closed' { $nonEmpty = @('thread', 'reason', 'decision') }
        # T23a: the stop flag or a hold ended every agent run in one tick.
        'agents.stopped' { $nonEmpty = @('reason') }
        'fleet.enqueued' { $nonEmpty = @('id', 'area') }
        'fleet.started' { $nonEmpty = @('id', 'area') }
        'fleet.refused' { $nonEmpty = @('area', 'reason') }
        'fleet.finished' { $nonEmpty = @('id', 'area', 'result') }
        # T22e: one job failed to finish; the tick logs it and keeps going.
        'fleet.finish-error' { $nonEmpty = @('id', 'area', 'message') }
        # T22e-r2: a fleet tree stop refused an unverified or reused pid.
        'fleet.stop-unverified' { $nonEmpty = @('id', 'area', 'pid', 'reason') }
        'fleet.fallback' { $nonEmpty = @('id', 'fallbackId', 'area') }
        'fleet.land' { $nonEmpty = @('job', 'backup'); if (-not (Test-OrchProp $Evt 'files')) { return $false } }
        # T19b: a stale starting reservation resolved from bridge records (gap 10) and a
        # fleet tick that threw after the manager tick (gap 12).
        'fleet.adopted' { $nonEmpty = @('id', 'area', 'pid', 'runDir') }
        'fleet.start-lost' { $nonEmpty = @('id', 'area', 'reason') }
        'fleet.tick-failed' { $nonEmpty = @('reason') }
        'fleet.queue-unaddressed' { $nonEmpty = @('id', 'area', 'bookingId') }
        'fleet.queue-notified' { $nonEmpty = @('id', 'area', 'bookingId', 'chat', 'mailId') }
        'fleet.queue-notify-failed' { $nonEmpty = @('id', 'area', 'bookingId', 'reason') }
        'fleet.cancelled' { $nonEmpty = @('id', 'area') }
        'ownership.default' { $nonEmpty = @('area', 'job') }
        'decide.add' { $nonEmpty = @('id', 'question') }
        'decide.answer' { $nonEmpty = @('id', 'userSeq') }
        'decide.withdraw' { $nonEmpty = @('id', 'reason') }
        'mode.switch' { $nonEmpty = @('mode', 'by') }
        'manager.tick' { $nonEmpty = @('mode') }
        'manager.action' { $nonEmpty = @('kind', 'status') }
        'manager.refused' { $nonEmpty = @('reason') }
        'manager.shadow' { $nonEmpty = @('file') }
        'review.done' { $nonEmpty = @('jobId', 'area', 'verdict') }
        'log' { if (-not (Test-OrchProp $Evt 'text')) { return $false } }
        'store.repair' { }
        'store.lock-takeover' { $nonEmpty = @('deadPid') }
        'unity.call' { }
        'unity.refused' { $nonEmpty = @('rule') }
        'commit' { $nonEmpty = @('sha', 'paths') }
        'preflight' {
            if (-not (Test-OrchProp $Evt 'ok')) { return $false }
            if (-not (Test-OrchProp $Evt 'failed')) { return $false }
        }
        'preflight.baseline' { if (-not (Test-OrchProp $Evt 'files')) { return $false } }
        default { return $false }
    }
    foreach ($name in $nonEmpty) {
        if (-not (Test-OrchProp $Evt $name)) { return $false }
        if ([string]::IsNullOrWhiteSpace([string]$Evt.$name)) { return $false }
    }
    if ([string]$Evt.cmd -eq 'unity.call' -and (-not (Test-OrchProp $Evt 'args') -or -not (Test-OrchProp $Evt 'exit'))) { return $false }
    if ([string]$Evt.cmd -eq 'queue.book' -and ([string]$Evt.kind -notin @('editor', 'commit', 'blender'))) { return $false }
    if ([string]$Evt.cmd -eq 'queue.release' -and ([string]$Evt.result -notin @('pass', 'fail'))) { return $false }
    if ([string]$Evt.cmd -eq 'mode.switch' -and ([string]$Evt.mode -notin @('claude', 'deepseek', 'shadow'))) { return $false }
    if ([string]$Evt.cmd -eq 'manager.action' -and ([string]$Evt.status -notin @('executed', 'shadow'))) { return $false }
    if ([string]$Evt.cmd -eq 'review.done' -and ([string]$Evt.verdict -notin @('pass', 'fail', 'needs-user', 'refused'))) { return $false }
    if ([string]$Evt.cmd -eq 'queue.amend') {
        # An amend must carry at least one replacement field.
        $hasBooking = (Test-OrchProp $Evt 'booking') -and -not [string]::IsNullOrWhiteSpace([string]$Evt.booking)
        $hasNote = (Test-OrchProp $Evt 'note') -and -not [string]::IsNullOrWhiteSpace([string]$Evt.note)
        if (-not $hasBooking -and -not $hasNote) { return $false }
    }
    if ([string]$Evt.cmd -eq 'hold.set' -and ([string]$Evt.name -notin @('bridge-launch', 'editor', 'commits', 'blender')) -and -not (Test-OrchChatHoldName ([string]$Evt.name))) { return $false }
    if ([string]$Evt.cmd -eq 'hold.clear' -and ([string]$Evt.name -notin @('bridge-launch', 'editor', 'commits', 'blender')) -and -not (Test-OrchChatHoldName ([string]$Evt.name))) { return $false }
    if ([string]$Evt.cmd -eq 'dispatch.request' -and ([string]$Evt.agent -notin @('deepseek', 'claude'))) { return $false }
    return $true
}

function Get-OrchStoreLines {
    param([byte[]] $Bytes, [int] $From = 0)
    $lines = @()
    $start = $From
    for ($i = $From; $i -lt $Bytes.Length; $i++) {
        if ($Bytes[$i] -eq 10) {
            $length = $i - $start
            if ($length -gt 0 -and $Bytes[$i - 1] -eq 13) { $length-- }
            $lines += [pscustomobject]@{ Start = $start; Length = $length }
            $start = $i + 1
        }
    }
    if ($start -lt $Bytes.Length) {
        $length = $Bytes.Length - $start
        if ($length -gt 0 -and $Bytes[$Bytes.Length - 1] -eq 13) { $length-- }
        $lines += [pscustomobject]@{ Start = $start; Length = $length }
    }
    return @($lines)
}

# The stamp is this file's own write time: a changed validator must drop every old mark.
function Get-OrchStoreMark {
    param([byte[]] $Bytes, [int] $Length, [int] $Count)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = [BitConverter]::ToString($sha.ComputeHash($Bytes, 0, $Length)) }
    finally { $sha.Dispose() }
    return "$Length $Count $hash $([IO.File]::GetLastWriteTimeUtc($PSCommandPath).Ticks)"
}

# A mark names a validated prefix: "<bytes> <count> <sha256> <validator ticks>".
# Returns the length and count it names, or $null. Any mismatch is a cold read.
function Read-OrchStoreMarkInfo {
    param([string] $Mark, [byte[]] $Bytes)
    try {
        $fields = $Mark.Split(' ')
        if ($fields.Count -lt 2) { return $null }
        $length = 0
        $count = 0
        if (-not [int]::TryParse($fields[0], [ref]$length)) { return $null }
        if (-not [int]::TryParse($fields[1], [ref]$count)) { return $null }
        if ($length -lt 1 -or $length -gt $Bytes.Length) { return $null }
        if ($Mark -cne (Get-OrchStoreMark $Bytes $length $count)) { return $null }
        return [pscustomobject]@{ Length = $length; Count = $count }
    } catch { return $null }
}

# Returns the byte length of the validated prefix, or 0. Any mismatch is a cold read.
function Read-OrchStorePrefix {
    param([string] $Root, [byte[]] $Bytes, $Events)
    try {
        $path = Join-Path $Root 'events.checked'
        if (-not [IO.File]::Exists($path)) { return 0 }
        $info = Read-OrchStoreMarkInfo -Mark ([IO.File]::ReadAllText($path)) -Bytes $Bytes
        if ($null -eq $info) { return 0 }
        $strict = New-Object System.Text.UTF8Encoding($false, $true)
        $prefix = $strict.GetString($Bytes, 0, $info.Length - 1)
        $parsed = [object[]](ConvertFrom-Json -InputObject ('[' + $prefix.Replace("`n", ',') + ']') -ErrorAction Stop)
        if ($null -ne $parsed) { $Events.AddRange($parsed) }
        if ($Events.Count -eq $info.Count) { return $info.Length }
    } catch { }
    $Events.Clear()
    return 0
}

function Read-OrchEventLine {
    param([byte[]] $Bytes, $Line, $Strict, [int] $ExpectedSeq)
    $result = [pscustomobject]@{ Ok = $false; Event = $null }
    $text = ''
    try { $text = $Strict.GetString($Bytes, $Line.Start, $Line.Length) }
    catch { return $result }
    if ($text.IndexOf([char]0) -ge 0) { return $result }
    if ($text.Length -gt 0 -and [int]$text[0] -eq 0xFEFF) { return $result }
    if ([string]::IsNullOrWhiteSpace($text)) { return $result }
    try { $evt = ConvertFrom-Json -InputObject $text -ErrorAction Stop }
    catch { return $result }
    if (-not (Test-OrchEventShape $evt)) { return $result }
    $seq = 0
    if (-not [int]::TryParse([string]$evt.seq, [ref]$seq)) { return $result }
    if ($seq -ne $ExpectedSeq) { return $result }
    $result.Ok = $true
    $result.Event = $evt
    return $result
}

# Returns Health ok|tail-corrupt|corrupt. A bad last line is repairable; a bad middle line is not.
function Read-OrchStore {
    param([string] $Root)
    $path = Join-Path $Root 'events.jsonl'
    if (-not [IO.File]::Exists($path)) { return (Read-OrchStoreBytes -Root $Root -Bytes $null) }
    return (Read-OrchStoreBytes -Root $Root -Bytes ([IO.File]::ReadAllBytes($path)))
}

# The same read over bytes the caller already holds, so a bootstrapped snapshot is never
# paired with a state read from a newer append.
function Read-OrchStoreBytes {
    param([string] $Root, [byte[]] $Bytes)
    $store = [pscustomobject]@{
        Health = 'ok'; Events = @(); BadLine = 0; BadStart = 0; Error = ''; Length = 0
    }
    if ($null -eq $Bytes) { return $store }
    $store.Length = $Bytes.Length
    $events = New-Object System.Collections.Generic.List[object]
    $from = Read-OrchStorePrefix -Root $Root -Bytes $Bytes -Events $events
    $base = $events.Count
    $lines = @(Get-OrchStoreLines $Bytes $from)
    $store.Events = $events.ToArray()
    if ($lines.Count -eq 0) { return $store }
    $strict = New-Object System.Text.UTF8Encoding($false, $true)
    for ($n = 0; $n -lt $lines.Count; $n++) {
        $line = $lines[$n]
        $index = $base + $n + 1
        $parsed = Read-OrchEventLine -Bytes $Bytes -Line $line -Strict $strict -ExpectedSeq $index
        if (-not $parsed.Ok) {
            $store.BadLine = $index
            $store.BadStart = $line.Start
            $store.Error = "line $index is invalid"
            if ($n -eq ($lines.Count - 1)) { $store.Health = 'tail-corrupt' }
            else { $store.Health = 'corrupt' }
            $store.Events = $events.ToArray()
            return $store
        }
        $events.Add($parsed.Event)
    }
    $store.Events = $events.ToArray()
    if ($lines.Count -gt 0 -and $Bytes[$Bytes.Length - 1] -eq 10) {
        try { [IO.File]::WriteAllText((Join-Path $Root 'events.checked'), (Get-OrchStoreMark $Bytes $Bytes.Length $events.Count)) } catch { }
    }
    return $store
}

# events.state.json caches the state folded through a validated prefix mark, so a state-only
# read (the gate) replays only the lines appended after it.
function Read-OrchStateSnapshot {
    param([string] $Root, [byte[]] $Bytes)
    try {
        $path = Join-Path $Root 'events.state.json'
        if (-not [IO.File]::Exists($path)) { return $null }
        $snap = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop
        if (-not (Test-OrchProp $snap 'mark') -or -not (Test-OrchProp $snap 'lastSeq') -or
            -not (Test-OrchProp $snap 'bookings') -or -not (Test-OrchProp $snap 'holds') -or
            -not (Test-OrchProp $snap 'decisions')) { return $null }
        $seq = 0
        if (-not [int]::TryParse([string]$snap.lastSeq, [ref]$seq)) { return $null }
        $info = Read-OrchStoreMarkInfo -Mark ([string]$snap.mark) -Bytes $Bytes
        if ($null -eq $info -or $info.Count -ne $seq) { return $null }
        return [pscustomobject]@{ Length = $info.Length; State = $snap }
    } catch { return $null }
}

function Write-OrchStateSnapshot {
    param([string] $Root, [byte[]] $Bytes, $State)
    $count = [int]$State.lastSeq
    $snap = [ordered]@{
        mark = (Get-OrchStoreMark $Bytes $Bytes.Length $count)
        lastSeq = $count; bookings = @($State.bookings); holds = @($State.holds); decisions = @($State.decisions)
    }
    Write-OrchTextAtomic -Path (Join-Path $Root 'events.state.json') `
        -Text (ConvertTo-Json -InputObject $snap -Depth 8 -Compress)
}

# State-only read: the folded snapshot through its mark, then only the lines appended after
# it. With no trusted snapshot the full validator runs and bootstraps one.
function Read-OrchState {
    param([string] $Root)
    $path = Join-Path $Root 'events.jsonl'
    $bytes = $null
    $snap = $null
    if ([IO.File]::Exists($path)) {
        $bytes = [IO.File]::ReadAllBytes($path)
        $snap = Read-OrchStateSnapshot -Root $Root -Bytes $bytes
    }
    if ($null -eq $snap) {
        $store = Read-OrchStoreBytes -Root $Root -Bytes $bytes
        $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
        if ($store.Health -eq 'ok' -and $null -ne $bytes -and $bytes.Length -gt 0 -and $bytes[$bytes.Length - 1] -eq 10) {
            try { Write-OrchStateSnapshot -Root $Root -Bytes $bytes -State $state } catch { }
        }
        return [pscustomobject]@{
            Health = $store.Health; State = $state; BadLine = $store.BadLine; BadStart = $store.BadStart; Error = $store.Error
        }
    }
    $builder = New-OrchStateBuilder -Snapshot $snap.State
    $base = [int]$builder.LastSeq
    $lines = @(Get-OrchStoreLines $bytes $snap.Length)
    $strict = New-Object System.Text.UTF8Encoding($false, $true)
    for ($n = 0; $n -lt $lines.Count; $n++) {
        $seq = $base + $n + 1
        $parsed = Read-OrchEventLine -Bytes $bytes -Line $lines[$n] -Strict $strict -ExpectedSeq $seq
        if (-not $parsed.Ok) {
            $health = 'corrupt'
            if ($n -eq ($lines.Count - 1)) { $health = 'tail-corrupt' }
            return [pscustomobject]@{
                Health = $health; State = (ConvertTo-OrchStateFinal -Builder $builder -Health $health)
                BadLine = $seq; BadStart = [int]$lines[$n].Start; Error = "line $seq is invalid"
            }
        }
        Update-OrchState $builder $parsed.Event
    }
    $state = ConvertTo-OrchStateFinal -Builder $builder -Health 'ok'
    if ($lines.Count -gt 0 -and $bytes.Length -gt 0 -and $bytes[$bytes.Length - 1] -eq 10) {
        try { Write-OrchStateSnapshot -Root $Root -Bytes $bytes -State $state } catch { }
    }
    return [pscustomobject]@{ Health = 'ok'; State = $state; BadLine = 0; BadStart = 0; Error = '' }
}

# The last events for the status text, read from the tail of the log: the state snapshot
# holds only folded state. Counts back over at most a 64 KB chunk, growing it if needed.
function Read-OrchEventTail {
    param([string] $Root, [int] $LastSeq = 0, [long] $End = -1, [int] $Count = 10)
    $path = Join-Path $Root 'events.jsonl'
    if ($LastSeq -le 0 -or $Count -le 0 -or -not [IO.File]::Exists($path)) { return @() }
    $take = [Math]::Min($Count, $LastSeq)
    if ($End -lt 0) { $End = ([IO.FileInfo]$path).Length }
    if ($End -le 0) { return @() }
    $chunk = 65536
    while ($true) {
        $start = [Math]::Max(0, $End - $chunk)
        $len = [int]($End - $start)
        $buf = New-Object byte[] $len
        $got = 0
        $fs = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        try {
            $null = $fs.Seek($start, [IO.SeekOrigin]::Begin)
            while ($got -lt $len) {
                $n = $fs.Read($buf, $got, $len - $got)
                if ($n -le 0) { break }
                $got += $n
            }
        } finally { $fs.Dispose() }
        if ($got -ne $len) { return @() }
        $i = $len - 1
        if ($i -ge 0 -and $buf[$i] -eq 10) { $i-- }
        $seen = 0; $first = 0; $found = $false
        for (; $i -ge 0; $i--) {
            if ($buf[$i] -eq 10) { $seen++; if ($seen -eq $take) { $first = $i + 1; $found = $true; break } }
        }
        if ($found -or $start -eq 0) { break }
        $chunk *= 4
    }
    $slice = New-Object byte[] ($len - $first)
    [Array]::Copy($buf, $first, $slice, 0, $slice.Length)
    $strict = New-Object System.Text.UTF8Encoding($false, $true)
    $seq = $LastSeq - $take + 1
    $out = @()
    foreach ($line in @(Get-OrchStoreLines $slice)) {
        $at = [pscustomobject]@{ Start = ($line.Start + $first); Length = $line.Length }
        $parsed = Read-OrchEventLine -Bytes $buf -Line $at -Strict $strict -ExpectedSeq $seq
        if (-not $parsed.Ok) { return @() }
        $out += $parsed.Event
        $seq++
    }
    return @($out)
}

function New-OrchBookingState {
    param($Evt)
    return [ordered]@{
        id = [string]$Evt.id; owner = [string]$Evt.owner; kind = [string]$Evt.kind
        booking = [string]$Evt.booking; note = $Evt.note; state = 'booked'
        holder = $null; bookSeq = [int]$Evt.seq; goSeq = $null; releaseSeq = $null
        result = $null; cancelSeq = $null
    }
}

function Update-OrchBookingState {
    param($Builder, $Evt)
    $id = [string]$Evt.id
    switch ([string]$Evt.cmd) {
        'queue.book' {
            $b = New-OrchBookingState $Evt
            $Builder.Bookings += $b
            $Builder.ById[$id] = $b
        }
        'queue.go' {
            if ($Builder.ById.ContainsKey($id)) {
                $b = $Builder.ById[$id]
                $b.state = 'holding'; $b.holder = $b.owner; $b.goSeq = [int]$Evt.seq
            }
        }
        'queue.release' {
            if ($Builder.ById.ContainsKey($id)) {
                $b = $Builder.ById[$id]
                $b.state = "released-$([string]$Evt.result)"; $b.holder = $null
                $b.releaseSeq = [int]$Evt.seq; $b.result = [string]$Evt.result
            }
        }
        'queue.cancel' {
            if ($Builder.ById.ContainsKey($id)) {
                $b = $Builder.ById[$id]
                $b.state = 'cancelled'; $b.holder = $null; $b.cancelSeq = [int]$Evt.seq
            }
        }
        'queue.amend' {
            if ($Builder.ById.ContainsKey($id)) {
                $b = $Builder.ById[$id]
                if (Test-OrchProp $Evt 'booking') { $b.booking = [string]$Evt.booking }
                if (Test-OrchProp $Evt 'note') { $b.note = [string]$Evt.note }
            }
        }
    }
}

function Update-OrchHoldState {
    param($Builder, $Evt)
    if ([string]$Evt.cmd -eq 'hold.set') {
        $Builder.Holds += [ordered]@{
            name = [string]$Evt.name; reason = [string]$Evt.reason; actor = [string]$Evt.actor
            since = [string]$Evt.utc; setSeq = [int]$Evt.seq
        }
    } elseif ([string]$Evt.cmd -eq 'hold.clear') {
        $Builder.Holds = @($Builder.Holds | Where-Object { [string]$_.name -ne [string]$Evt.name })
    }
}

function Update-OrchDecisionState {
    param($Builder, $Evt)
    if ([string]$Evt.cmd -eq 'decide.add') {
        $Builder.Decisions += [ordered]@{
            id = [string]$Evt.id; question = [string]$Evt.question; state = 'open'
            addSeq = [int]$Evt.seq; answerSeq = $null; answerUserSeq = $null
            answeredBy = $null; answeredAt = $null
        }
        return
    }
    $withdraw = [string]$Evt.cmd -eq 'decide.withdraw'
    foreach ($d in $Builder.Decisions) {
        if ([string]$d.id -eq [string]$Evt.id -and [string]$d.state -eq 'open') {
            $d.answerSeq = [int]$Evt.seq; $d.answeredBy = [string]$Evt.actor
            $d.answeredAt = [string]$Evt.utc
            if ($withdraw) {
                # A closed card is not an approval: no userSeq, and the reason is kept.
                $d.state = 'withdrawn'; $d.answerUserSeq = $null
                $d.withdrawReason = [string]$Evt.reason
            } else {
                $d.state = 'answered'; $d.answerUserSeq = [int]$Evt.userSeq
            }
        }
    }
}

function Update-OrchState {
    param($Builder, $Evt)
    $Builder.LastSeq = [int]$Evt.seq
    switch ([string]$Evt.cmd) {
        'queue.book' { Update-OrchBookingState $Builder $Evt }
        'queue.go' { Update-OrchBookingState $Builder $Evt }
        'queue.release' { Update-OrchBookingState $Builder $Evt }
        'queue.cancel' { Update-OrchBookingState $Builder $Evt }
        'queue.amend' { Update-OrchBookingState $Builder $Evt }
        'hold.set' { Update-OrchHoldState $Builder $Evt }
        'hold.clear' { Update-OrchHoldState $Builder $Evt }
        'decide.add' { Update-OrchDecisionState $Builder $Evt }
        'decide.answer' { Update-OrchDecisionState $Builder $Evt }
        'decide.withdraw' { Update-OrchDecisionState $Builder $Evt }
    }
}

function ConvertTo-OrchOrderedItem {
    param($Item)
    $out = [ordered]@{}
    foreach ($p in $Item.PSObject.Properties) { $out[$p.Name] = $p.Value }
    return $out
}

function New-OrchStateBuilder {
    param($Snapshot = $null)
    $builder = [pscustomobject]@{
        Bookings = @(); ById = @{}; Holds = @(); Decisions = @(); LastSeq = 0
    }
    if ($null -eq $Snapshot) { return $builder }
    # The fold adds keys later (withdrawReason, note, ...), so restore ordered dicts, not fixed-shape JSON objects.
    $builder.Bookings = @($Snapshot.bookings | ForEach-Object { ConvertTo-OrchOrderedItem $_ })
    foreach ($b in $builder.Bookings) { $builder.ById[[string]$b.id] = $b }
    $builder.Holds = @($Snapshot.holds | ForEach-Object { ConvertTo-OrchOrderedItem $_ })
    $builder.Decisions = @($Snapshot.decisions | ForEach-Object { ConvertTo-OrchOrderedItem $_ })
    $builder.LastSeq = [int]$Snapshot.lastSeq
    return $builder
}

function ConvertTo-OrchStateFinal {
    param($Builder, [string] $Health = 'ok')
    $holding = $null
    foreach ($b in $Builder.Bookings) { if ([string]$b.state -eq 'holding') { $holding = $b; break } }
    $holder = $null; $holderBooking = $null
    if ($null -ne $holding) { $holder = [string]$holding.holder; $holderBooking = [string]$holding.id }
    return [ordered]@{
        store = $Health; lastSeq = $Builder.LastSeq; holder = $holder; holderBooking = $holderBooking
        bookings = @($Builder.Bookings); holds = @($Builder.Holds); decisions = @($Builder.Decisions)
    }
}

function ConvertTo-OrchState {
    param([object[]] $Events, [string] $Health = 'ok')
    $builder = New-OrchStateBuilder
    if ($null -ne $Events) {
        foreach ($e in @($Events)) {
            if ($null -ne $e) { Update-OrchState $builder $e }
        }
    }
    return ConvertTo-OrchStateFinal -Builder $builder -Health $Health
}

# Read-only replay for gated actions: never takes the writer lock. A reader can catch a writer
# mid-append, so a corrupt tail is retried 3 times at 200 ms before it is believed.
function Get-OrchGate {
    param([string] $StateRoot, [string] $OrchRoot)
    $info = Resolve-OrchRootInfo -StateRoot $StateRoot -OrchRoot $OrchRoot
    $root = $info.Root
    if (-not [IO.File]::Exists((Join-Path $root 'events.jsonl'))) {
        return [pscustomobject]@{ present = $false; health = 'ok'; holds = @{}; holder = $null; root = $root }
    }
    # Test-only switch. It is honoured ONLY for a root under the lab's test-state, so a stray
    # environment variable can never turn enforcement off in production.
    if ($env:ORCH_TEST_GATE_ALLOW -eq '1' -and (Test-OrchUnderTestState $root)) {
        return [pscustomobject]@{ present = $false; health = 'ok'; holds = @{}; holder = $null; root = $root }
    }
    $read = Read-OrchState $root
    for ($i = 0; $i -lt 3 -and $read.Health -eq 'tail-corrupt'; $i++) {
        Start-Sleep -Milliseconds 200
        $read = Read-OrchState $root
    }
    $state = $read.State
    $holds = @{}
    foreach ($h in @($state.holds)) { $holds[[string]$h.name] = [string]$h.reason }
    $holder = $null
    foreach ($b in @($state.bookings)) {
        if ($null -ne $state.holderBooking -and [string]$b.id -ceq [string]$state.holderBooking) {
            $holder = [pscustomobject]@{ id = [string]$b.id; kind = [string]$b.kind; owner = [string]$b.owner }
        }
    }
    return [pscustomobject]@{
        present = $true; health = [string]$read.Health; holds = $holds; holder = $holder; root = $root
    }
}

# Append is a single FileStream, Flush(true) and close. Deriving files never rewrites events.
function Add-OrchEvent {
    param([string] $Root, $Event)
    $path = Join-Path $Root 'events.jsonl'
    $json = ConvertTo-Json -InputObject $Event -Compress -Depth 8
    $enc = New-Object System.Text.UTF8Encoding($false)
    $bytes = $enc.GetBytes($json + "`n")
    $needNewline = $false
    if ([IO.File]::Exists($path) -and ([IO.FileInfo]$path).Length -gt 0) {
        $fsr = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        try { $null = $fsr.Seek(-1, [IO.SeekOrigin]::End); if ($fsr.ReadByte() -ne 10) { $needNewline = $true } }
        finally { $fsr.Dispose() }
    }
    $fs = New-Object IO.FileStream($path, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try {
        if ($needNewline) { $nl = $enc.GetBytes("`n"); $fs.Write($nl, 0, $nl.Length) }
        $fs.Write($bytes, 0, $bytes.Length)
        $fs.Flush($true)
    }
    finally { $fs.Dispose() }
}

function Get-OrchStatusText {
    param($State, [object[]] $Events, [string] $Health, [string] $HealthDetail = '', [object[]] $Dispatch = @())
    $lines = @()
    $lines += '# orch status'
    $lines += "store=$Health"
    if (-not [string]::IsNullOrWhiteSpace($HealthDetail)) { $lines += "storeError=$HealthDetail" }
    if ($null -eq $State.holder) { $lines += 'holder=none' } else { $lines += "holder=$($State.holder) booking=$($State.holderBooking)" }
    $lines += 'queue:'
    $all = @($State.bookings)
    # Active work first; a dead booking must never push a live one out of a truncated packet.
    $deadStates = @('released-pass', 'released-fail', 'cancelled')
    $active = @($all | Where-Object { [string]$_.state -notin $deadStates } | Sort-Object @{ Expression = { if ([string]$_.state -eq 'holding') { 0 } else { 1 } } }, @{ Expression = { [int]$_.bookSeq } })
    $dead = @($all | Where-Object { [string]$_.state -in $deadStates })
    $dead = @($dead | Sort-Object @{ Expression = { $s = [int]$_.bookSeq; if ($null -ne $_.releaseSeq) { $s = [int]$_.releaseSeq }; if ($null -ne $_.cancelSeq -and [int]$_.cancelSeq -gt $s) { $s = [int]$_.cancelSeq }; $s } } -Descending)
    $deadCount = $dead.Count
    $ordered = @($active)
    if ($deadCount -gt 0) { $ordered += "  released/cancelled: $deadCount total; newest $([Math]::Min(3, $deadCount)):"; $ordered += @($dead | Select-Object -First 3) }
    if ($ordered.Count -eq 0) { $lines += '  (empty)' }
    $order = 0
    foreach ($b in $ordered) {
        if ($b -is [string]) { $lines += $b; continue }
        $order++
        $h = 'none'; if ($null -ne $b.holder) { $h = [string]$b.holder }
        $lines += "  $order id=$($b.id) state=$($b.state) owner=$($b.owner) holder=$h kind=$($b.kind) booking=$($b.booking)"
    }
    $lines += 'holds:'
    if (@($State.holds).Count -eq 0) { $lines += '  (none)' }
    foreach ($h in @($State.holds)) {
        $lines += "  name=$($h.name) reason=$($h.reason) actor=$($h.actor) since=$($h.since)"
    }
    $newDispatch = @($Dispatch | Where-Object { [string]$_.state -eq 'new' })
    $lines += "dispatch inbox: $($newDispatch.Count) new"
    foreach ($d in $newDispatch) {
        $text = [string]$d.text
        if ($text.Length -gt 60) { $text = $text.Substring(0, 60) }
        $lines += "  $($d.id) $($d.agent): $text"
    }
    $lines += 'open decisions:'
    $open = @($State.decisions | Where-Object { [string]$_.state -eq 'open' })
    if ($open.Count -eq 0) { $lines += '  (none)' }
    foreach ($d in $open) { $lines += "  id=$($d.id) question=$($d.question)" }
    $lines += 'last events:'
    $ev = @($Events)
    $from = 0; if ($ev.Count -gt 10) { $from = $ev.Count - 10 }
    if ($ev.Count -eq 0) { $lines += '  (none)' }
    for ($i = $from; $i -lt $ev.Count; $i++) {
        $e = $ev[$i]
        $extra = ''
        foreach ($k in @('id', 'name', 'result', 'deadPid')) {
            if (Test-OrchProp $e $k) { $extra += " $k=$($e.$k)" }
        }
        $lines += "  seq=$($e.seq) utc=$($e.utc) actor=$($e.actor) cmd=$($e.cmd)$extra"
    }
    return ($lines -join "`r`n")
}

function Write-OrchDerived {
    param([string] $Root, $State, [object[]] $Events, [string] $Health, [string] $HealthDetail = '')
    $stateJson = ConvertTo-Json -InputObject $State -Depth 8
    Write-OrchTextAtomic -Path (Join-Path $Root 'state.json') -Text ($stateJson + "`n")
    $dispatch = @()
    if (Test-Path function:Get-OrchDispatchInbox) {
        $dispatch = @(Get-OrchDispatchInbox $Root)
    }
    $status = Get-OrchStatusText -State $State -Events $Events -Health $Health -HealthDetail $HealthDetail -Dispatch $dispatch
    Write-OrchTextAtomic -Path (Join-Path $Root 'STATUS.md') -Text ($status + "`r`n")
}

# The writer lock lives in its own file, dot-sourced here so every caller still gets it.
. (Join-Path $PSScriptRoot 'OrchLock.ps1')
