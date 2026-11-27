# OrchMailThreads.ps1 - per-conversation mailbox thread state and caps.
# Windows PowerShell 5.1 only. Register/Close run while the caller holds the store lock;
# nothing here may take that lock again.

if (-not (Test-Path function:Read-OrchStore) -or
    -not (Test-Path function:Add-OrchEvent) -or
    -not (Test-Path function:Write-OrchTextAtomic)) {
    . (Join-Path $PSScriptRoot 'OrchStore.ps1')
}
if (-not (Test-Path function:Add-OrchManagerDecisionLocked)) {
    . (Join-Path $PSScriptRoot 'OrchManagerBudget.ps1')
}

$script:OrchMailThreadMaxMessages = 100
$script:OrchMailThreadTurnMin = 1
$script:OrchMailThreadTurnMax = 1000
$script:OrchMailThreadTokenMin = 1
$script:OrchMailThreadTokenMax = 100000000

function Resolve-OrchMailThreadRoot {
    param([string] $Root)
    if ([string]::IsNullOrWhiteSpace($Root)) { Throw-Orch 3 'thread: a state root is required' }
    return [IO.Path]::GetFullPath($Root)
}

function Get-OrchMailThreadValue {
    param($Raw, [string] $Name)
    if ($null -eq $Raw) { return $null }
    if ($Raw -is [System.Collections.IDictionary]) {
        foreach ($key in @($Raw.Keys)) {
            if ([string]$key -ieq $Name) { return $Raw[$key] }
        }
        return $null
    }
    foreach ($prop in @($Raw.PSObject.Properties)) {
        if ([string]$prop.Name -ieq $Name) { return $prop.Value }
    }
    return $null
}

function ConvertTo-OrchMailThreadInt {
    param($Value, [int] $Default = 0)
    $parsed = 0
    if ($null -ne $Value -and [int]::TryParse([string]$Value, [ref]$parsed)) { return $parsed }
    return $Default
}

function ConvertTo-OrchMailThreadBool {
    param($Value)
    if ($Value -is [bool]) { return [bool]$Value }
    if ($null -eq $Value) { return $false }
    return ([string]$Value -match '^(?i:true|1|yes|on)$')
}

function Get-OrchMailThreadConfig {
    param([string] $Root)
    $rootPath = Resolve-OrchMailThreadRoot $Root
    $turnCap = 20
    $tokenCap = 200000
    $path = Join-Path $rootPath 'threads.json'
    if ([IO.File]::Exists($path)) {
        try {
            $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
            if ($null -ne $raw) {
                $value = Get-OrchMailThreadValue $raw 'turnCap'
                if ($null -eq $value) { $value = Get-OrchMailThreadValue $raw 'maxTurns' }
                $parsed = 0
                if ($null -ne $value -and [int]::TryParse([string]$value, [ref]$parsed)) { $turnCap = $parsed }
                $value = Get-OrchMailThreadValue $raw 'tokenCap'
                if ($null -eq $value) { $value = Get-OrchMailThreadValue $raw 'maxTokens' }
                if ($null -ne $value -and [int]::TryParse([string]$value, [ref]$parsed)) { $tokenCap = $parsed }
            }
        } catch { }
    }
    $parsed = 0
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_THREAD_TURN_CAP) -and
        [int]::TryParse([string]$env:ORCH_THREAD_TURN_CAP, [ref]$parsed)) { $turnCap = $parsed }
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_THREAD_TOKEN_CAP) -and
        [int]::TryParse([string]$env:ORCH_THREAD_TOKEN_CAP, [ref]$parsed)) { $tokenCap = $parsed }
    if ($turnCap -lt $script:OrchMailThreadTurnMin) { $turnCap = $script:OrchMailThreadTurnMin }
    if ($turnCap -gt $script:OrchMailThreadTurnMax) { $turnCap = $script:OrchMailThreadTurnMax }
    if ($tokenCap -lt $script:OrchMailThreadTokenMin) { $tokenCap = $script:OrchMailThreadTokenMin }
    if ($tokenCap -gt $script:OrchMailThreadTokenMax) { $tokenCap = $script:OrchMailThreadTokenMax }
    return [pscustomobject]@{ turnCap = [int]$turnCap; tokenCap = [int]$tokenCap }
}

function Test-OrchMailThreadId {
    param([string] $Thread)
    if ([string]::IsNullOrWhiteSpace($Thread)) { return $false }
    if ($Thread.Contains('..')) { return $false }
    if ($Thread.IndexOf('/') -ge 0 -or $Thread.IndexOf('\') -ge 0) { return $false }
    return ($Thread -cmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$')
}

function Get-OrchMailThreadDir {
    param([string] $Root)
    return (Join-Path (Resolve-OrchMailThreadRoot $Root) 'threads')
}

function Get-OrchMailThreadPath {
    param([string] $Root, [string] $Thread)
    return (Join-Path (Get-OrchMailThreadDir $Root) ($Thread + '.json'))
}

function ConvertTo-OrchMailThreadState {
    param($Raw, [string] $Thread)
    $state = [ordered]@{
        thread = $Thread; createdUtc = ''; updatedUtc = ''
        turns = 0; tokens = 0; participants = @(); messages = @()
        closed = $false; closedReason = ''; closedUtc = ''; decisionId = ''
    }
    if ($null -eq $Raw) { return [pscustomobject]$state }

    $state.createdUtc = [string](Get-OrchMailThreadValue $Raw 'createdUtc')
    $state.updatedUtc = [string](Get-OrchMailThreadValue $Raw 'updatedUtc')
    $state.turns = ConvertTo-OrchMailThreadInt (Get-OrchMailThreadValue $Raw 'turns') 0
    $state.tokens = ConvertTo-OrchMailThreadInt (Get-OrchMailThreadValue $Raw 'tokens') 0
    if ($state.turns -lt 0) { $state.turns = 0 }
    if ($state.tokens -lt 0) { $state.tokens = 0 }

    $seen = @{}
    foreach ($p in @(Get-OrchMailThreadValue $Raw 'participants')) {
        if ($null -eq $p -or [string]::IsNullOrWhiteSpace([string]$p)) { continue }
        $key = ([string]$p).ToLowerInvariant()
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        $state.participants += [string]$p
    }

    $messages = @()
    foreach ($m in @(Get-OrchMailThreadValue $Raw 'messages')) {
        if ($null -eq $m -or [string]::IsNullOrWhiteSpace([string]$m)) { continue }
        $messages += [string]$m
    }
    if ($messages.Count -gt $script:OrchMailThreadMaxMessages) {
        $messages = @($messages | Select-Object -Last $script:OrchMailThreadMaxMessages)
    }
    $state.messages = $messages

    $state.closed = ConvertTo-OrchMailThreadBool (Get-OrchMailThreadValue $Raw 'closed')
    $state.closedReason = [string](Get-OrchMailThreadValue $Raw 'closedReason')
    $state.closedUtc = [string](Get-OrchMailThreadValue $Raw 'closedUtc')
    $state.decisionId = [string](Get-OrchMailThreadValue $Raw 'decisionId')
    return [pscustomobject]$state
}

function Get-OrchMailThreadState {
    param([string] $Root, [string] $Thread)
    $path = Get-OrchMailThreadPath $Root $Thread
    if (-not [IO.File]::Exists($path)) {
        return (ConvertTo-OrchMailThreadState $null $Thread)
    }
    try {
        $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
    } catch {
        Throw-Orch 5 "thread: state file is invalid: $path"
    }
    return (ConvertTo-OrchMailThreadState $raw $Thread)
}

function Save-OrchMailThreadState {
    param([string] $Root, $State)
    $thread = [string]$State.thread
    if (-not (Test-OrchMailThreadId $thread)) { Throw-Orch 3 "thread: invalid thread id '$thread'" }
    $normalized = ConvertTo-OrchMailThreadState $State $thread
    $dir = Get-OrchMailThreadDir $Root
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $path = Join-Path $dir ($thread + '.json')
    $json = ConvertTo-Json -InputObject $normalized -Depth 8
    Write-OrchTextAtomic -Path $path -Text ($json + "`n")
}

function Get-OrchMailThreadTokens {
    param([string] $Text)
    if ([string]::IsNullOrEmpty($Text)) { return 0 }
    $bytes = [Text.Encoding]::UTF8.GetByteCount($Text)
    if ($bytes -le 0) { return 0 }
    $tokens = [int][math]::Ceiling($bytes / 4.0)
    if ($tokens -lt 1) { return 1 }
    return $tokens
}

function Close-OrchMailThreadLocked {
    param([string] $Root, [string] $Thread, [string] $Reason)
    $rootPath = Resolve-OrchMailThreadRoot $Root
    if (-not (Test-OrchMailThreadId $Thread)) { Throw-Orch 3 "thread: invalid thread id '$Thread'" }
    $state = Get-OrchMailThreadState $rootPath $Thread
    if ($state.closed) { return [string]$state.decisionId }

    $now = Get-OrchUtc
    $decisionId = 'thread-' + ($Thread -replace '[^A-Za-z0-9-]', '-')
    $state.closed = $true
    $state.closedReason = $Reason
    $state.closedUtc = $now
    $state.decisionId = $decisionId
    if ([string]::IsNullOrWhiteSpace($state.createdUtc)) { $state.createdUtc = $now }
    $state.updatedUtc = $now
    Save-OrchMailThreadState $rootPath $state | Out-Null

    if (-not (Test-Path function:Add-OrchEvent)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
    $store = Read-OrchStore $rootPath
    if ($store.Health -eq 'ok') {
        $events = @($store.Events)
        $seq = 1
        if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
        $event = [ordered]@{
            seq = $seq; utc = $now; actor = 'thread'; cmd = 'thread.closed'
            thread = $Thread; reason = $Reason; decision = $decisionId
            turns = [int]$state.turns; tokens = [int]$state.tokens
        }
        Add-OrchEvent -Root $rootPath -Event $event
    }

    if (-not (Test-Path function:Add-OrchManagerDecisionLocked)) {
        . (Join-Path $PSScriptRoot 'OrchManagerBudget.ps1')
    }
    $added = $false
    if (Test-Path function:Add-OrchManagerDecisionLocked) {
        $added = Add-OrchManagerDecisionLocked -Root $rootPath -Id $decisionId `
            -Question "Thread '$Thread' closed at the $Reason cap. Continue this conversation?" -Actor 'thread'
    }
    if (-not $added) {
        $store = Read-OrchStore $rootPath
        if ($store.Health -eq 'ok') {
            $events = @($store.Events)
            $derived = ConvertTo-OrchState -Events $events -Health 'ok'
            Write-OrchDerived -Root $rootPath -State $derived -Events $events -Health 'ok'
        }
    }
    return $decisionId
}

function Register-OrchMailThreadMessage {
    param(
        [string] $Root, [string] $Thread, [string] $From = '', [string] $To = '',
        [string] $Text = '', [int] $Tokens = -1, [string] $MessageId = ''
    )
    $rootPath = Resolve-OrchMailThreadRoot $Root
    if (-not (Test-OrchMailThreadId $Thread)) { Throw-Orch 3 "thread: invalid thread id '$Thread'" }

    $config = Get-OrchMailThreadConfig $rootPath
    $state = Get-OrchMailThreadState $rootPath $Thread
    if ($state.closed) {
        return [pscustomobject]@{
            Allowed = $false
            Reason = "refused: thread '$Thread' is closed ($($state.closedReason))"
            Turn = 0; Tokens = 0; Closed = $true; DecisionId = [string]$state.decisionId
        }
    }

    $messageTokens = 0
    if ($Tokens -ge 0) { $messageTokens = [int]$Tokens } else { $messageTokens = [int](Get-OrchMailThreadTokens $Text) }
    $wouldUse = [int]$state.tokens + $messageTokens
    if ($wouldUse -gt [int]$config.tokenCap) {
        $decisionId = Close-OrchMailThreadLocked $rootPath $Thread 'token-cap'
        return [pscustomobject]@{
            Allowed = $false
            Reason = "refused: thread '$Thread' token cap $($config.tokenCap) reached (would use $wouldUse)"
            Turn = 0; Tokens = 0; Closed = $true; DecisionId = [string]$decisionId
        }
    }

    $turn = [int]$state.turns + 1
    if ($turn -gt [int]$config.turnCap) {
        $decisionId = Close-OrchMailThreadLocked $rootPath $Thread 'turn-cap'
        return [pscustomobject]@{
            Allowed = $false
            Reason = "refused: thread '$Thread' turn cap $($config.turnCap) reached (would use $turn)"
            Turn = 0; Tokens = 0; Closed = $true; DecisionId = [string]$decisionId
        }
    }

    $now = Get-OrchUtc
    if ([string]::IsNullOrWhiteSpace($state.createdUtc)) { $state.createdUtc = $now }
    $state.updatedUtc = $now
    $state.turns = $turn
    $state.tokens = $wouldUse
    $participants = @($state.participants)
    foreach ($who in @($From, $To)) {
        if ([string]::IsNullOrWhiteSpace($who)) { continue }
        $already = @($participants | Where-Object { [string]$_ -ieq [string]$who }).Count
        if ($already -eq 0) { $participants += [string]$who }
    }
    $state.participants = $participants
    if (-not [string]::IsNullOrWhiteSpace($MessageId)) {
        $messages = @($state.messages)
        $messages += [string]$MessageId
        if ($messages.Count -gt $script:OrchMailThreadMaxMessages) {
            $messages = @($messages | Select-Object -Last $script:OrchMailThreadMaxMessages)
        }
        $state.messages = $messages
    }
    Save-OrchMailThreadState $rootPath $state | Out-Null

    $closed = $false
    $decisionId = ''
    if ($turn -ge [int]$config.turnCap) {
        $decisionId = Close-OrchMailThreadLocked $rootPath $Thread 'turn-cap'
        $closed = $true
    } elseif ($wouldUse -ge [int]$config.tokenCap) {
        $decisionId = Close-OrchMailThreadLocked $rootPath $Thread 'token-cap'
        $closed = $true
    }
    return [pscustomobject]@{
        Allowed = $true; Reason = ''; Turn = $turn; Tokens = $messageTokens
        Closed = $closed; DecisionId = [string]$decisionId
    }
}

function Invoke-OrchMailThreadCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $rootPath = Resolve-OrchMailThreadRoot $Root
    $verbName = ([string]$Verb).ToLowerInvariant()
    $argsList = @()
    if ($null -ne $Tokens) { $argsList = @($Tokens) }
    $dir = Get-OrchMailThreadDir $rootPath

    if ($verbName -eq 'list') {
        if (-not [IO.Directory]::Exists($dir)) { return (New-OrchOutput @('(no threads)') ([ordered]@{ threads = @() })) }
        $out = @()
        foreach ($path in @([IO.Directory]::GetFiles($dir, '*.json') | Sort-Object)) {
            $thread = [IO.Path]::GetFileNameWithoutExtension($path)
            if (-not (Test-OrchMailThreadId $thread)) { continue }
            $state = Get-OrchMailThreadState $rootPath $thread
            $closedText = 'false'
            if ($state.closed) { $closedText = 'true' }
            $out += "thread=$($state.thread) turns=$($state.turns) tokens=$($state.tokens) closed=$closedText reason=$($state.closedReason)"
        }
        if ($out.Count -eq 0) { $out += '(no threads)' }
        return (New-OrchOutput $out ([ordered]@{ threads = @($out) }))
    }

    if ($verbName -eq 'show') {
        if ($argsList.Count -lt 1 -or [string]::IsNullOrWhiteSpace([string]$argsList[0])) {
            Throw-Orch 3 'usage: orch thread show <id>'
        }
        $thread = [string]$argsList[0]
        if (-not (Test-OrchMailThreadId $thread)) { Throw-Orch 3 "thread: invalid thread id '$thread'" }
        $path = Get-OrchMailThreadPath $rootPath $thread
        if (-not [IO.File]::Exists($path)) { Throw-Orch 4 "thread: no thread '$thread'" }
        $state = Get-OrchMailThreadState $rootPath $thread
        $raw = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
        $closedText = 'false'
        if ($state.closed) { $closedText = 'true' }
        $out = @()
        $out += $raw.TrimEnd()
        $out += "thread=$($state.thread) turns=$($state.turns) tokens=$($state.tokens) closed=$closedText reason=$($state.closedReason)"
        $out += "createdUtc=$($state.createdUtc) updatedUtc=$($state.updatedUtc) closedUtc=$($state.closedUtc)"
        $out += "participants=$(@($state.participants) -join ',') messages=$(@($state.messages).Count) decisionId=$($state.decisionId)"
        return (New-OrchOutput $out $state)
    }

    Throw-Orch 3 'usage: orch thread list | orch thread show <id>'
}
