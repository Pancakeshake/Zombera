# OrchStore.ps1 - lock, durable append, validation/replay and derived files for orch.
# Windows PowerShell 5.1 only.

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
    if (-not (Test-OrchProp $Evt 'seq')) { return $false }
    if (-not (Test-OrchProp $Evt 'utc')) { return $false }
    if (-not (Test-OrchProp $Evt 'actor')) { return $false }
    if (-not (Test-OrchProp $Evt 'cmd')) { return $false }
    if ([string]::IsNullOrWhiteSpace([string]$Evt.actor)) { return $false }
    if ([string]::IsNullOrWhiteSpace([string]$Evt.cmd)) { return $false }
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
        # The dashboard records the user's own button press. It is a consent event only
        # for holds this dashboard set; see Invoke-HoldClear.
        'user.click' { $nonEmpty = @('words') }
        'dispatch.request' { $nonEmpty = @('id', 'agent', 'text') }
        'dispatch.take' { $nonEmpty = @('id') }
        'mail.sent' { $nonEmpty = @('id', 'to', 'from') }
        'mail.delivered' { $nonEmpty = @('id', 'to') }
        'mail.failed' { $nonEmpty = @('id', 'to', 'reason') }
        'mail.urgent-stop' { $nonEmpty = @('address', 'pid') }
        'fleet.enqueued' { $nonEmpty = @('id', 'area') }
        'fleet.started' { $nonEmpty = @('id', 'area') }
        'fleet.refused' { $nonEmpty = @('area', 'reason') }
        'fleet.finished' { $nonEmpty = @('id', 'area', 'result') }
        'decide.add' { $nonEmpty = @('id', 'question') }
        'decide.answer' { $nonEmpty = @('id', 'userSeq') }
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
    if ([string]$Evt.cmd -eq 'hold.set' -and ([string]$Evt.name -notin @('bridge-launch', 'editor', 'commits', 'blender'))) { return $false }
    if ([string]$Evt.cmd -eq 'hold.clear' -and ([string]$Evt.name -notin @('bridge-launch', 'editor', 'commits', 'blender'))) { return $false }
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

# Returns the byte length of the validated prefix, or 0. Any mismatch is a cold read.
function Read-OrchStorePrefix {
    param([string] $Root, [byte[]] $Bytes, $Events)
    try {
        $path = Join-Path $Root 'events.checked'
        if (-not [IO.File]::Exists($path)) { return 0 }
        $text = [IO.File]::ReadAllText($path)
        $fields = $text.Split(' ')
        if ($fields.Count -lt 2) { return 0 }
        $length = 0
        $count = 0
        if (-not [int]::TryParse($fields[0], [ref]$length)) { return 0 }
        if (-not [int]::TryParse($fields[1], [ref]$count)) { return 0 }
        if ($length -lt 1 -or $length -gt $Bytes.Length) { return 0 }
        if ($text -cne (Get-OrchStoreMark $Bytes $length $count)) { return 0 }
        $strict = New-Object System.Text.UTF8Encoding($false, $true)
        $prefix = $strict.GetString($Bytes, 0, $length - 1)
        $parsed = [object[]](ConvertFrom-Json -InputObject ('[' + $prefix.Replace("`n", ',') + ']') -ErrorAction Stop)
        if ($null -ne $parsed) { $Events.AddRange($parsed) }
        if ($Events.Count -eq $count) { return $length }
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
    $store = [pscustomobject]@{
        Health = 'ok'; Events = @(); BadLine = 0; BadStart = 0; Error = ''; Length = 0
    }
    if (-not [IO.File]::Exists($path)) { return $store }
    $bytes = [IO.File]::ReadAllBytes($path)
    $store.Length = $bytes.Length
    $events = New-Object System.Collections.Generic.List[object]
    $from = Read-OrchStorePrefix -Root $Root -Bytes $bytes -Events $events
    $base = $events.Count
    $lines = @(Get-OrchStoreLines $bytes $from)
    $store.Events = $events.ToArray()
    if ($lines.Count -eq 0) { return $store }
    $strict = New-Object System.Text.UTF8Encoding($false, $true)
    for ($n = 0; $n -lt $lines.Count; $n++) {
        $line = $lines[$n]
        $index = $base + $n + 1
        $parsed = Read-OrchEventLine -Bytes $bytes -Line $line -Strict $strict -ExpectedSeq $index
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
    if ($lines.Count -gt 0 -and $bytes[$bytes.Length - 1] -eq 10) {
        try { [IO.File]::WriteAllText((Join-Path $Root 'events.checked'), (Get-OrchStoreMark $bytes $bytes.Length $events.Count)) } catch { }
    }
    return $store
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
    foreach ($d in $Builder.Decisions) {
        if ([string]$d.id -eq [string]$Evt.id -and [string]$d.state -eq 'open') {
            $d.state = 'answered'; $d.answerSeq = [int]$Evt.seq
            $d.answerUserSeq = [int]$Evt.userSeq; $d.answeredBy = [string]$Evt.actor
            $d.answeredAt = [string]$Evt.utc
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
    }
}

function ConvertTo-OrchState {
    param([object[]] $Events, [string] $Health = 'ok')
    $builder = [pscustomobject]@{
        Bookings = @(); ById = @{}; Holds = @(); Decisions = @(); LastSeq = 0
    }
    if ($null -ne $Events) {
        foreach ($e in @($Events)) {
            if ($null -ne $e) { Update-OrchState $builder $e }
        }
    }
    $holding = $null
    foreach ($b in $builder.Bookings) { if ([string]$b.state -eq 'holding') { $holding = $b; break } }
    $holder = $null; $holderBooking = $null
    if ($null -ne $holding) { $holder = [string]$holding.holder; $holderBooking = [string]$holding.id }
    return [ordered]@{
        store = $Health; lastSeq = $builder.LastSeq; holder = $holder; holderBooking = $holderBooking
        bookings = @($builder.Bookings); holds = @($builder.Holds); decisions = @($builder.Decisions)
    }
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
    $store = Read-OrchStore $root
    for ($i = 0; $i -lt 3 -and $store.Health -eq 'tail-corrupt'; $i++) {
        Start-Sleep -Milliseconds 200
        $store = Read-OrchStore $root
    }
    $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
    $holds = @{}
    foreach ($h in @($state.holds)) { $holds[[string]$h.name] = [string]$h.reason }
    $holder = $null
    foreach ($b in @($state.bookings)) {
        if ($null -ne $state.holderBooking -and [string]$b.id -ceq [string]$state.holderBooking) {
            $holder = [pscustomobject]@{ id = [string]$b.id; kind = [string]$b.kind; owner = [string]$b.owner }
        }
    }
    return [pscustomobject]@{
        present = $true; health = [string]$store.Health; holds = $holds; holder = $holder; root = $root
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

# tmp + Flush(true) + Replace (or Move when the target does not exist yet).
function Write-OrchBytesAtomic {
    param([string] $Path, [byte[]] $Bytes)
    $tmp = "$Path.tmp"
    $fs = New-Object IO.FileStream($tmp, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        if ($null -ne $Bytes -and $Bytes.Length -gt 0) { $fs.Write($Bytes, 0, $Bytes.Length) }
        $fs.Flush($true)
    }
    finally { $fs.Dispose() }
    if ([IO.File]::Exists($Path)) {
        # .NET Framework here rejects a null backup path; Replace needs a real one.
        $bak = "$Path.bak"
        try { if ([IO.File]::Exists($bak)) { [IO.File]::Delete($bak) } } catch { }
        [IO.File]::Replace($tmp, $Path, $bak)
        try { if ([IO.File]::Exists($bak)) { [IO.File]::Delete($bak) } } catch { }
    }
    else { [IO.File]::Move($tmp, $Path) }
}

function Write-OrchTextAtomic {
    param([string] $Path, [string] $Text)
    $enc = New-Object System.Text.UTF8Encoding($false)
    Write-OrchBytesAtomic -Path $Path -Bytes $enc.GetBytes($Text)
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
