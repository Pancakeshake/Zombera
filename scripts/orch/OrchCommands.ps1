# OrchCommands.ps1 - command parsing, rules and handlers for orch phase 1.

function ConvertTo-OrchArgs {
    param([string[]] $Tokens)
    $pos = New-Object 'System.Collections.Generic.List[string]'
    $opt = @{}
    if ($null -ne $Tokens) {
        for ($i = 0; $i -lt $Tokens.Count; $i++) {
            $t = [string]$Tokens[$i]
            if ($t -match '^-([A-Za-z][A-Za-z0-9]*)$') {
                $name = $matches[1].ToLowerInvariant()
                # Value-less flags. preflight -Offline must not swallow the next option.
                if ($name -in @('offline', 'nodirtyassets', 'allowunproven', 'all', 'html', 'stop')) { $opt[$name] = 'true'; continue }
                if ($i + 1 -ge $Tokens.Count) { Throw-Orch 3 "usage: -$name needs a value" }
                $i++
                $opt[$name] = [string]$Tokens[$i]
            } else {
                $pos.Add($t)
            }
        }
    }
    return [pscustomobject]@{ Positionals = @($pos.ToArray()); Options = $opt }
}

function Get-OrchOpt {
    param($Parsed, [string] $Name)
    if ($Parsed.Options.ContainsKey($Name)) { return [string]$Parsed.Options[$Name] }
    return $null
}

function Require-OrchOpt {
    param($Parsed, [string] $Name)
    if (-not $Parsed.Options.ContainsKey($Name)) { Throw-Orch 3 "usage: -$Name is required" }
    return [string]$Parsed.Options[$Name]
}

function Require-OrchValue {
    param([string] $Value, [string] $What)
    if ([string]::IsNullOrWhiteSpace($Value)) { Throw-Orch 3 "usage: $What is required" }
    return $Value
}

function Require-OrchActor {
    param([string] $Actor)
    if ([string]::IsNullOrWhiteSpace($Actor)) { Throw-Orch 3 'usage: -Actor is required for a write' }
}

function Get-OrchPositional {
    param($Parsed, [int] $Index, [string] $What)
    if ($Parsed.Positionals.Count -le $Index) { Throw-Orch 3 "usage: $What is required" }
    return [string]$Parsed.Positionals[$Index]
}

function Get-OrchBooking {
    param($State, [string] $Id)
    $found = $null
    foreach ($b in @($State.bookings)) { if ([string]$b.id -ceq $Id) { $found = $b } }
    return $found
}

function Test-OrchHoldSet {
    param($State, [string] $Name)
    foreach ($h in @($State.holds)) { if ([string]$h.name -ceq $Name) { return $true } }
    return $false
}

function Test-OrchUserSay {
    param([object[]] $Events, [int] $Seq)
    foreach ($e in @($Events)) {
        if ([int]$e.seq -eq $Seq -and [string]$e.cmd -ceq 'user.say') { return $true }
    }
    return $false
}

function New-OrchOutput {
    param($Text, $Data)
    return [pscustomobject]@{ Text = $Text; Data = $Data }
}

function Invoke-OrchMutation {
    param([string] $Root, [string] $Actor, [scriptblock] $Build)
    $lock = Enter-OrchLock $Root
    try {
        $store = Read-OrchStore $Root
        if ($store.Health -ne 'ok') {
            Throw-Orch 5 "store=$($store.Health): writes refused"
        }
        $events = @($store.Events)
        if ($lock.TakeoverPid -gt 0) {
            # The takeover is an append too, so it is named in the truth file, not just stdout.
            $seq = 1
            if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
            $takeover = [ordered]@{
                seq = $seq; utc = (Get-OrchUtc); actor = $Actor; cmd = 'store.lock-takeover'
                deadPid = [int]$lock.TakeoverPid
            }
            Add-OrchEvent -Root $Root -Event $takeover
            $events += $takeover
            $takeoverState = ConvertTo-OrchState -Events $events -Health 'ok'
            Write-OrchDerived -Root $Root -State $takeoverState -Events $events -Health 'ok'
        }
        $state = ConvertTo-OrchState -Events $events -Health 'ok'
        $draft = & $Build $state $events
        $seq = 1
        if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
        $event = [ordered]@{ seq = $seq; utc = (Get-OrchUtc); actor = $Actor; cmd = [string]$draft.cmd }
        foreach ($key in $draft.Keys) {
            if ([string]$key -ne 'cmd') { $event[$key] = $draft[$key] }
        }
        Add-OrchEvent -Root $Root -Event $event
        $events += $event
        $state = ConvertTo-OrchState -Events $events -Health 'ok'
        Write-OrchDerived -Root $Root -State $state -Events $events -Health 'ok'
        return [pscustomobject]@{ Event = $event; State = $state }
    }
    finally { Exit-OrchLock $lock }
}

function Invoke-QueueBook {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $id = Require-OrchValue (Get-OrchPositional $Parsed 0 '<id>') '<id>'
    $owner = Require-OrchValue (Require-OrchOpt $Parsed 'owner') '-Owner'
    $kind = Require-OrchValue (Require-OrchOpt $Parsed 'kind') '-Kind'
    $booking = Require-OrchValue (Require-OrchOpt $Parsed 'booking') '-Booking'
    $note = Get-OrchOpt $Parsed 'note'
    if ($kind -notin @('editor', 'commit', 'blender')) { Throw-Orch 3 'usage: -Kind must be editor|commit|blender' }
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        foreach ($b in @($state.bookings)) {
            if ([string]$b.id -ceq $id -and [string]$b.state -notin @('released-pass', 'released-fail', 'cancelled')) {
                Throw-Orch 2 "refused: booking '$id' is already open"
            }
        }
        return [ordered]@{ cmd = 'queue.book'; id = $id; owner = $owner; kind = $kind; booking = $booking; note = $note }
    }
    return (New-OrchOutput "booked $id owner=$owner kind=$kind" $r.Event)
}

function Invoke-QueueGo {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $id = Require-OrchValue (Get-OrchPositional $Parsed 0 '<id>') '<id>'
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        $b = Get-OrchBooking $state $id
        if ($null -eq $b -or [string]$b.state -ne 'booked') { Throw-Orch 2 "refused: booking '$id' is not in state booked" }
        if (Test-OrchHoldSet $state 'editor') { Throw-Orch 2 'refused: hold editor is set' }
        foreach ($x in @($state.bookings)) {
            if ([string]$x.state -eq 'holding') { Throw-Orch 2 "refused: slot is held by booking '$($x.id)'" }
        }
        return [ordered]@{ cmd = 'queue.go'; id = $id }
    }
    return (New-OrchOutput "go $id holder=$($r.State.holder)" $r.Event)
}

function Invoke-QueueRelease {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $id = Require-OrchValue (Get-OrchPositional $Parsed 0 '<id>') '<id>'
    $result = Require-OrchValue (Require-OrchOpt $Parsed 'result') '-Result'
    $note = Get-OrchOpt $Parsed 'note'
    if ($result -notin @('pass', 'fail')) { Throw-Orch 3 'usage: -Result must be pass|fail' }
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        $b = Get-OrchBooking $state $id
        if ($null -eq $b -or [string]$b.state -ne 'holding') { Throw-Orch 2 "refused: booking '$id' is not holding the slot" }
        if ([string]$b.holder -cne $Actor) { Throw-Orch 2 'refused: only the current holder may release' }
        return [ordered]@{ cmd = 'queue.release'; id = $id; result = $result; note = $note }
    }
    return (New-OrchOutput "released $id result=$result" $r.Event)
}

function Invoke-QueueCancel {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $id = Require-OrchValue (Get-OrchPositional $Parsed 0 '<id>') '<id>'
    $note = Get-OrchOpt $Parsed 'note'
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        $b = Get-OrchBooking $state $id
        if ($null -eq $b) { Throw-Orch 2 "refused: unknown booking '$id'" }
        if ([string]$b.state -eq 'holding') { Throw-Orch 2 "refused: holding booking '$id' must be released" }
        if ([string]$b.state -ne 'booked') { Throw-Orch 2 "refused: booking '$id' is not in state booked" }
        return [ordered]@{ cmd = 'queue.cancel'; id = $id; note = $note }
    }
    return (New-OrchOutput "cancelled $id" $r.Event)
}

function Invoke-QueueAmend {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $id = Require-OrchValue (Get-OrchPositional $Parsed 0 '<id>') '<id>'
    $booking = Get-OrchOpt $Parsed 'booking'
    $note = Get-OrchOpt $Parsed 'note'
    $hasBooking = -not [string]::IsNullOrWhiteSpace($booking)
    $hasNote = -not [string]::IsNullOrWhiteSpace($note)
    if (-not $hasBooking -and -not $hasNote) { Throw-Orch 3 'usage: queue amend needs -Booking or -Note' }
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        $b = Get-OrchBooking $state $id
        if ($null -eq $b) { Throw-Orch 2 "refused: unknown booking '$id'" }
        if ([string]$b.state -ne 'booked') { Throw-Orch 2 "refused: booking '$id' is not in state booked" }
        $draft = [ordered]@{ cmd = 'queue.amend'; id = $id }
        if ($hasBooking) { $draft.booking = $booking }
        if ($hasNote) { $draft.note = $note }
        return $draft
    }
    $parts = @("amended $id")
    if ($hasBooking) { $parts += "booking=$booking" }
    if ($hasNote) { $parts += "note=$note" }
    return (New-OrchOutput ($parts -join ' ') $r.Event)
}

function Invoke-HoldSet {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $name = Require-OrchValue (Get-OrchPositional $Parsed 0 '<name>') '<name>'
    $reason = Require-OrchValue (Require-OrchOpt $Parsed 'reason') '-Reason'
    if ($name -notin @('bridge-launch', 'editor', 'commits', 'blender')) {
        Throw-Orch 3 'usage: hold name must be bridge-launch|editor|commits|blender'
    }
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        if (Test-OrchHoldSet $state $name) { Throw-Orch 2 "refused: hold '$name' is already set" }
        return [ordered]@{ cmd = 'hold.set'; name = $name; reason = $reason }
    }
    return (New-OrchOutput "hold set $name" $r.Event)
}

function Invoke-HoldClear {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $name = Require-OrchValue (Get-OrchPositional $Parsed 0 '<name>') '<name>'
    if ($name -notin @('bridge-launch', 'editor', 'commits', 'blender')) {
        Throw-Orch 3 'usage: hold name must be bridge-launch|editor|commits|blender'
    }
    $rawSeq = Get-OrchOpt $Parsed 'userseq'
    $userSeq = 0
    if ($null -ne $rawSeq) {
        if (-not [int]::TryParse($rawSeq, [ref]$userSeq) -or $userSeq -lt 1) {
            Throw-Orch 3 'usage: -UserSeq must be a positive integer'
        }
    }
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        if (-not (Test-OrchHoldSet $state $name)) { Throw-Orch 2 "refused: hold '$name' is not set" }
        if ($name -eq 'editor') {
            # The user set this hold; only a recorded user.say can lift it.
            if ($null -eq $rawSeq) { Throw-Orch 2 'refused: clearing hold editor requires -UserSeq of a user.say' }
            if (-not (Test-OrchUserSay $events $userSeq)) { Throw-Orch 2 "refused: seq $userSeq is not a user.say event" }
        }
        return [ordered]@{ cmd = 'hold.clear'; name = $name; userSeq = $userSeq }
    }
    return (New-OrchOutput "hold cleared $name" $r.Event)
}

function Invoke-UserSay {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    if (-not $Parsed.Options.ContainsKey('words')) { Throw-Orch 3 'usage: -Words is required' }
    $words = [string]$Parsed.Options['words']
    $chat = Require-OrchValue (Require-OrchOpt $Parsed 'chat') '-Chat'
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        return [ordered]@{ cmd = 'user.say'; words = $words; chat = $chat }
    }
    return (New-OrchOutput "recorded user.say seq=$($r.Event.seq)" $r.Event)
}

function Invoke-DecideAdd {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $id = Require-OrchValue (Get-OrchPositional $Parsed 0 '<id>') '<id>'
    $question = Require-OrchValue (Require-OrchOpt $Parsed 'question') '-Question'
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        foreach ($d in @($state.decisions)) {
            if ([string]$d.id -ceq $id -and [string]$d.state -eq 'open') { Throw-Orch 2 "refused: decision '$id' is already open" }
        }
        return [ordered]@{ cmd = 'decide.add'; id = $id; question = $question }
    }
    return (New-OrchOutput "decision added $id" $r.Event)
}

function Invoke-DecideAnswer {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $id = Require-OrchValue (Get-OrchPositional $Parsed 0 '<id>') '<id>'
    $rawSeq = Require-OrchOpt $Parsed 'userseq'
    $userSeq = 0
    if (-not [int]::TryParse($rawSeq, [ref]$userSeq) -or $userSeq -lt 1) {
        Throw-Orch 3 'usage: -UserSeq must be a positive integer'
    }
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        $found = $false
        foreach ($d in @($state.decisions)) {
            if ([string]$d.id -ceq $id -and [string]$d.state -eq 'open') { $found = $true }
        }
        if (-not $found) { Throw-Orch 2 "refused: decision '$id' is not open" }
        if (-not (Test-OrchUserSay $events $userSeq)) { Throw-Orch 2 "refused: seq $userSeq is not a user.say event" }
        return [ordered]@{ cmd = 'decide.answer'; id = $id; userSeq = $userSeq }
    }
    return (New-OrchOutput "decision answered $id with user.say seq=$userSeq" $r.Event)
}

function Invoke-Log {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    if ($Parsed.Positionals.Count -lt 1) { Throw-Orch 3 'usage: log "<text>"' }
    $text = $Parsed.Positionals -join ' '
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        return [ordered]@{ cmd = 'log'; text = $text }
    }
    return (New-OrchOutput "logged seq=$($r.Event.seq)" $r.Event)
}

function Get-OrchReadState {
    param([string] $Root)
    $store = Read-OrchStore $Root
    $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
    return [pscustomobject]@{ Store = $store; State = $state }
}

function Invoke-QueueList {
    param([string] $Root)
    $r = Get-OrchReadState $Root
    $lines = @("store=$($r.Store.Health)", 'order id state holder owner kind booking')
    $order = 0
    foreach ($b in @($r.State.bookings)) {
        $order++
        $h = 'none'; if ($null -ne $b.holder) { $h = [string]$b.holder }
        $lines += "$order $($b.id) $($b.state) $h $($b.owner) $($b.kind) $($b.booking)"
    }
    $data = [ordered]@{ store = $r.Store.Health; holder = $r.State.holder; queue = @($r.State.bookings) }
    return (New-OrchOutput $lines $data)
}

function Invoke-HoldList {
    param([string] $Root)
    $r = Get-OrchReadState $Root
    $lines = @("store=$($r.Store.Health)")
    if (@($r.State.holds).Count -eq 0) { $lines += '(no holds)' }
    foreach ($h in @($r.State.holds)) { $lines += "$($h.name) reason=$($h.reason) actor=$($h.actor) since=$($h.since)" }
    return (New-OrchOutput $lines ([ordered]@{ store = $r.Store.Health; holds = @($r.State.holds) }))
}

function Invoke-DecideList {
    param([string] $Root)
    $r = Get-OrchReadState $Root
    $open = @($r.State.decisions | Where-Object { [string]$_.state -eq 'open' })
    $lines = @("store=$($r.Store.Health)")
    if ($open.Count -eq 0) { $lines += '(no open decisions)' }
    foreach ($d in $open) { $lines += "$($d.id): $($d.question)" }
    return (New-OrchOutput $lines ([ordered]@{ store = $r.Store.Health; decisions = $open }))
}

function Invoke-OrchStatus {
    param([string] $Root)
    $lock = Enter-OrchLock $Root
    try {
        $store = Read-OrchStore $Root
        $events = @($store.Events)
        if ($store.Health -eq 'ok' -and $lock.TakeoverPid -gt 0) {
            $seq = 1
            if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
            $takeover = [ordered]@{
                seq = $seq; utc = (Get-OrchUtc); actor = 'status'; cmd = 'store.lock-takeover'
                deadPid = [int]$lock.TakeoverPid
            }
            Add-OrchEvent -Root $Root -Event $takeover
            $events += $takeover
        }
        $state = ConvertTo-OrchState -Events $events -Health $store.Health
        Write-OrchDerived -Root $Root -State $state -Events $events -Health $store.Health -HealthDetail $store.Error
        $open = @($state.decisions | Where-Object { [string]$_.state -eq 'open' })
        $last = @($events)
        if ($last.Count -gt 10) { $last = @($last[($last.Count - 10)..($last.Count - 1)]) }
        $text = Get-OrchStatusText -State $state -Events $events -Health $store.Health -HealthDetail $store.Error
        $data = [ordered]@{
            store = $store.Health; holder = $state.holder; queue = @($state.bookings)
            holds = @($state.holds); decisions = $open; lastEvents = $last
        }
        return (New-OrchOutput $text $data)
    }
    finally { Exit-OrchLock $lock }
}

function Invoke-StoreRepair {
    param([string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $lock = Enter-OrchLock $Root
    try {
        $store = Read-OrchStore $Root
        if ($store.Health -eq 'corrupt') { Throw-Orch 5 'store=corrupt: repair is only for a corrupt tail' }
        if ($store.Health -eq 'ok') {
            if ($lock.TakeoverPid -gt 0) {
                $events = @($store.Events)
                $seq = 1; if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
                $te = [ordered]@{ seq = $seq; utc = (Get-OrchUtc); actor = $Actor; cmd = 'store.lock-takeover'; deadPid = [int]$lock.TakeoverPid }
                Add-OrchEvent -Root $Root -Event $te
                $events += $te
                $state = ConvertTo-OrchState -Events $events -Health 'ok'
                Write-OrchDerived -Root $Root -State $state -Events $events -Health 'ok'
            }
            return (New-OrchOutput 'store=ok; nothing to repair' ([ordered]@{ ok = $true; repaired = $false; store = 'ok' }))
        }
        $eventsPath = Join-Path $Root 'events.jsonl'
        $bytes = [IO.File]::ReadAllBytes($eventsPath)
        $tailLength = $bytes.Length - [int]$store.BadStart
        if ($tailLength -le 0) { Throw-Orch 5 'store=tail-corrupt: cannot locate the bad tail' }
        $tail = New-Object byte[] $tailLength
        [Array]::Copy($bytes, [int]$store.BadStart, $tail, 0, $tailLength)
        $prefix = New-Object byte[] ([int]$store.BadStart)
        if ($store.BadStart -gt 0) { [Array]::Copy($bytes, 0, $prefix, 0, [int]$store.BadStart) }
        $utc = (Get-OrchUtc).Replace(':', '-')
        $badPath = Join-Path $Root "events.jsonl.bad-$utc"
        Write-OrchBytesAtomic -Path $badPath -Bytes $tail
        # Rewriting the truth file is a replace, never an in-place truncation.
        Write-OrchBytesAtomic -Path $eventsPath -Bytes $prefix
        $events = @($store.Events)
        $seq = 1; if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
        if ($lock.TakeoverPid -gt 0) {
            $te = [ordered]@{ seq = $seq; utc = (Get-OrchUtc); actor = $Actor; cmd = 'store.lock-takeover'; deadPid = [int]$lock.TakeoverPid }
            Add-OrchEvent -Root $Root -Event $te
            $events += $te
            $seq++
        }
        $repair = [ordered]@{
            cmd = 'store.repair'; badFile = [IO.Path]::GetFileName($badPath); badLine = [int]$store.BadLine
            badBytes = $tailLength
        }
        $event = [ordered]@{ seq = $seq; utc = (Get-OrchUtc); actor = $Actor; cmd = 'store.repair' }
        foreach ($key in $repair.Keys) { if ([string]$key -ne 'cmd') { $event[$key] = $repair[$key] } }
        Add-OrchEvent -Root $Root -Event $event
        $events += $event
        $state = ConvertTo-OrchState -Events $events -Health 'ok'
        Write-OrchDerived -Root $Root -State $state -Events $events -Health 'ok'
        $text = "repaired tail: $([IO.Path]::GetFileName($badPath)); seq=$seq is store.repair"
        return (New-OrchOutput $text ([ordered]@{ ok = $true; repaired = $true; badFile = $badPath; event = $event }))
    }
    finally { Exit-OrchLock $lock }
}

function Invoke-OrchDispatch {
    param([string] $Noun, [string] $Verb, [string[]] $Tokens, [string] $Actor, [string] $Root, [bool] $Explicit = $true)
    # These take a raw argument tail (unity) or options only (commit), not the noun/verb shape.
    if ($Noun -eq 'unity') { return (Invoke-UnityCommand $Tokens $Root $Actor $Explicit) }
    if ($Noun -eq 'commit') { return (Invoke-CommitCommand (ConvertTo-OrchArgs $Tokens) $Root $Actor $Explicit) }
    if ($Noun -eq 'preflight') { return (Invoke-PreflightCommand -Verb $Verb -Tokens $Tokens -Root $Root -Actor $Actor) }
    if ($Noun -eq 'lint') { return (Invoke-LintCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'check') { return (Invoke-CheckCommand -Tokens $Tokens -Root $Root -Actor $Actor) }
    if ($Noun -eq 'results') { return (Invoke-ResultsCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'usage') { return (Invoke-OrchUsageCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'sigmap') { return (Invoke-OrchSigmapCommand (ConvertTo-OrchArgs $Tokens)) }
    $parsed = ConvertTo-OrchArgs $Tokens
    if ($Noun -eq 'log') {
        return (Invoke-Log $parsed $Root $Actor)
    }
    switch (("$Noun $Verb").Trim()) {
        'queue book' { return (Invoke-QueueBook $parsed $Root $Actor) }
        'queue list' { return (Invoke-QueueList $Root) }
        'queue go' { return (Invoke-QueueGo $parsed $Root $Actor) }
        'queue release' { return (Invoke-QueueRelease $parsed $Root $Actor) }
        'queue cancel' { return (Invoke-QueueCancel $parsed $Root $Actor) }
        'queue amend' { return (Invoke-QueueAmend $parsed $Root $Actor) }
        'hold set' { return (Invoke-HoldSet $parsed $Root $Actor) }
        'hold clear' { return (Invoke-HoldClear $parsed $Root $Actor) }
        'hold list' { return (Invoke-HoldList $Root) }
        'user say' { return (Invoke-UserSay $parsed $Root $Actor) }
        'decide add' { return (Invoke-DecideAdd $parsed $Root $Actor) }
        'decide list' { return (Invoke-DecideList $Root) }
        'decide answer' { return (Invoke-DecideAnswer $parsed $Root $Actor) }
        'status' { return (Invoke-OrchStatus $Root) }
        'store repair' { return (Invoke-StoreRepair $Root $Actor) }
        default { Throw-Orch 3 "usage: unknown command '$Noun $Verb'" }
    }
}
