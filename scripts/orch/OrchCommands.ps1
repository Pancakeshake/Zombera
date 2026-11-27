# OrchCommands.ps1 - command parsing, rules and handlers for orch phase 1.

. (Join-Path $PSScriptRoot 'OrchUserCommands.ps1')
if (-not (Test-Path function:Assert-OrchNotAgentActor)) { . (Join-Path $PSScriptRoot 'OrchAgents.ps1') }
if (-not (Test-Path function:Get-OrchQueueGoValidation)) { . (Join-Path $PSScriptRoot 'OrchQueueGo.ps1') }
if (-not (Test-Path function:Test-OrchChatHoldName)) { . (Join-Path $PSScriptRoot 'OrchChatStore.ps1') }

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
                if ($name -in @('offline', 'nodirtyassets', 'allowunproven', 'all', 'html', 'stop', 'urgent', 'refresh', 'disable', 'enable', 'json', 'once', 'rebuild', 'apply')) { $opt[$name] = 'true'; continue }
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

# A dashboard click is the user's own consent, but only for a hold the dashboard set.
function Test-OrchUserClick {
    param([object[]] $Events, [int] $Seq)
    foreach ($e in @($Events)) {
        if ([int]$e.seq -eq $Seq -and [string]$e.cmd -ceq 'user.click') { return $true }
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
        $check = Get-OrchQueueGoValidation $Root $state $id
        if (-not $check.ok) { Throw-Orch 2 "refused: $($check.reason)" }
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
    # The editor reset runs before the mutation takes the lock, and only for the holder.
    $mcpNote = $null; $holding = Get-OrchBooking (Get-OrchReadState $Root).State $id
    if ($null -ne $holding -and [string]$holding.state -eq 'holding' -and [string]$holding.holder -ceq $Actor -and (Test-Path function:Invoke-OrchMcpReleaseHook)) { $mcpNote = Invoke-OrchMcpReleaseHook -Slot $id -Root $Root -Actor $Actor -UnityExe (Get-OrchOpt $Parsed 'unityexe') }
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        $b = Get-OrchBooking $state $id
        if ($null -eq $b -or [string]$b.state -ne 'holding') { Throw-Orch 2 "refused: booking '$id' is not holding the slot" }
        if ([string]$b.holder -cne $Actor) { Throw-Orch 2 'refused: only the current holder may release' }
        return [ordered]@{ cmd = 'queue.release'; id = $id; result = $result; note = $note }
    }
    $text = "released $id result=$result"
    if ($mcpNote) { $text += "`n$mcpNote" }
    return (New-OrchOutput $text $r.Event)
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
    if ($name -notin @('bridge-launch', 'editor', 'commits', 'blender') -and -not (Test-OrchChatHoldName $name)) {
        Throw-Orch 3 'usage: hold name must be bridge-launch|editor|commits|blender|chat:<slug>'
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
    Assert-OrchNotAgentActor $Root $Actor 'clear a hold'
    $name = Require-OrchValue (Get-OrchPositional $Parsed 0 '<name>') '<name>'
    if ($name -notin @('bridge-launch', 'editor', 'commits', 'blender') -and -not (Test-OrchChatHoldName $name)) {
        Throw-Orch 3 'usage: hold name must be bridge-launch|editor|commits|blender|chat:<slug>'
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
        $hold = $null
        foreach ($h in @($state.holds)) { if ([string]$h.name -ceq $name) { $hold = $h } }
        $dashboardHold = ($null -ne $hold -and [string]$hold.actor -ceq 'user-dashboard')
        if ($dashboardHold) {
            # The click came from the user's own browser behind the control-server token.
            # For a hold this dashboard set, that user.click is the user.say equivalent;
            # a recorded user.say is still accepted. A hold set by anyone else still
            # needs a real recorded user.say.
            if ($null -eq $rawSeq) { Throw-Orch 2 'refused: clearing a dashboard hold requires -UserSeq of the user.click' }
            if (-not (Test-OrchUserClick $events $userSeq) -and -not (Test-OrchUserSay $events $userSeq)) {
                Throw-Orch 2 "refused: seq $userSeq is not a user.click or user.say event"
            }
        } elseif ($name -eq 'editor') {
            # The user set this hold; only a recorded user.say can lift it.
            if ($null -eq $rawSeq) { Throw-Orch 2 'refused: clearing hold editor requires -UserSeq of a user.say' }
            if (-not (Test-OrchUserSay $events $userSeq)) { Throw-Orch 2 "refused: seq $userSeq is not a user.say event" }
        }
        return [ordered]@{ cmd = 'hold.clear'; name = $name; userSeq = $userSeq }
    }
    return (New-OrchOutput "hold cleared $name" $r.Event)
}

function Invoke-DecideAdd {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    $id = Require-OrchValue (Get-OrchPositional $Parsed 0 '<id>') '<id>'
    $question = Require-OrchValue (Require-OrchOpt $Parsed 'question') '-Question'
    $options = @()
    if ($Parsed.Options.ContainsKey('options')) {
        $options = @(([string]$Parsed.Options['options']) -split '\s*[;|]\s*' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        foreach ($d in @($state.decisions)) {
            if ([string]$d.id -ceq $id -and [string]$d.state -eq 'open') { Throw-Orch 2 "refused: decision '$id' is already open" }
        }
        return [ordered]@{ cmd = 'decide.add'; id = $id; question = $question; options = @($options) }
    }
    return (New-OrchOutput "decision added $id" $r.Event)
}

function Invoke-DecideAnswer {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    Assert-OrchNotAgentActor $Root $Actor 'answer a decision'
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
        # D1: the words must be newer than this decision and name it (or one of its options),
        # and they must have been recorded by the user, not by a manager or another actor.
        $addedSeq = 0
        $options = @()
        foreach ($e in @($events)) {
            if ([string]$e.cmd -ceq 'decide.add' -and [string]$e.id -ceq $id) {
                $addedSeq = [int]$e.seq
                $options = @($e.options)
            }
        }
        if ($addedSeq -le 0) { Throw-Orch 2 "refused: decision '$id' has no decide.add event" }
        $say = $null
        foreach ($e in @($events)) {
            if ([int]$e.seq -eq $userSeq -and [string]$e.cmd -ceq 'user.say') { $say = $e }
        }
        if ([int]$userSeq -le $addedSeq) { Throw-Orch 2 "refused: seq $userSeq is older than decision '$id' (seq $addedSeq)" }
        $sayActor = [string]$say.actor
        if ($sayActor -notin @('user', 'user-dashboard')) {
            Throw-Orch 2 "refused: user.say seq $userSeq was recorded by '$sayActor', not the user"
        }
        $words = [string]$say.words
        $names = ($words -match [regex]::Escape($id)) -or ([string]$say.chat -ceq ('decision:' + $id))
        if (-not $names) {
            foreach ($option in @($options)) {
                if ([string]::IsNullOrWhiteSpace([string]$option)) { continue }
                if ($words -match ('(?i)(^|[^a-z0-9])' + [regex]::Escape([string]$option) + '([^a-z0-9]|$)')) { $names = $true; break }
            }
        }
        if (-not $names) { Throw-Orch 2 "refused: user.say seq $userSeq does not name decision '$id' or an option" }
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
    $read = Read-OrchState $Root
    $state = $read.State
    $lines = @("store=$($read.Health)", 'order id state holder owner kind booking')
    $order = 0
    foreach ($b in @($state.bookings)) {
        $order++
        $h = 'none'; if ($null -ne $b.holder) { $h = [string]$b.holder }
        $lines += "$order $($b.id) $($b.state) $h $($b.owner) $($b.kind) $($b.booking)"
    }
    $data = [ordered]@{ store = $read.Health; holder = $state.holder; queue = @($state.bookings) }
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
    # Sampled before the lock: the counters take about a second.
    . (Join-Path $PSScriptRoot 'OrchMachineLine.ps1')
    $machine = Get-OrchMachineLine
    $lock = Enter-OrchLock $Root
    try {
        $read = Read-OrchState $Root
        $health = [string]$read.Health
        $storeError = [string]$read.Error
        $state = $read.State
        $events = @(Read-OrchEventTail -Root $Root -LastSeq ([int]$state.lastSeq) -End $(if ($health -eq 'ok') { -1 } else { [int]$read.BadStart }))
        # The tail is only display; if it cannot be trusted, pay for the full read rather than print less.
        if ($events.Count -lt [Math]::Min(10, [int]$state.lastSeq)) { $events = @((Read-OrchStore $Root).Events) }
        if ($health -eq 'ok' -and $lock.TakeoverPid -gt 0) {
            # The takeover appends an event the snapshot does not fold, so replay the log.
            $store = Read-OrchStore $Root
            $events = @($store.Events)
            $health = [string]$store.Health; $storeError = [string]$store.Error
            $seq = 1
            if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
            $takeover = [ordered]@{
                seq = $seq; utc = (Get-OrchUtc); actor = 'status'; cmd = 'store.lock-takeover'
                deadPid = [int]$lock.TakeoverPid
            }
            Add-OrchEvent -Root $Root -Event $takeover
            $events += $takeover
            $state = ConvertTo-OrchState -Events $events -Health 'ok'
        }
        Write-OrchDerived -Root $Root -State $state -Events $events -Health $health -HealthDetail $storeError
        $open = @($state.decisions | Where-Object { [string]$_.state -eq 'open' })
        $dispatch = @()
        if (Test-Path function:Get-OrchDispatchInbox) {
            $dispatch = @(Get-OrchDispatchInbox $Root)
        }
        $newDispatch = @($dispatch | Where-Object { [string]$_.state -eq 'new' })
        $last = @($events)
        if ($last.Count -gt 10) { $last = @($last[($last.Count - 10)..($last.Count - 1)]) }
        $text = Get-OrchStatusText -State $state -Events $events -Health $health -HealthDetail $storeError -Dispatch $dispatch
        $text += "`r`n" + $machine
        $data = [ordered]@{
            store = $health; holder = $state.holder; queue = @($state.bookings)
            holds = @($state.holds); decisions = $open; lastEvents = $last
            dispatch = $newDispatch; machine = $machine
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
