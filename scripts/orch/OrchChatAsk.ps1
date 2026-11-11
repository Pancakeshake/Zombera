# OrchChatAsk.ps1 - ask a chat decision as a card, then read the user's answer by id.
# Windows PowerShell 5.1 only. The question and context are untrusted text rendered as text.
# shortcut: `orch chat ask` is this command, so a thread literally named "ask" is unreachable that way.

if (-not (Test-Path function:Add-OrchThreadMessage)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:ConvertTo-OrchThreadOptions)) { . (Join-Path $PSScriptRoot 'OrchThreadCommands.ps1') }
if (-not (Test-Path function:Get-OrchReadState)) { . (Join-Path $PSScriptRoot 'OrchCommands.ps1') }

function Get-OrchChatAskText {
    param([string] $Value, [string] $What, [int] $Max)
    $text = ([string]$Value).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { Throw-Orch 3 ('chat ask: ' + $What + ' is required') }
    if ($text.Length -gt $Max) { Throw-Orch 3 ('chat ask: ' + $What + ' is limited to ' + [string]$Max + ' characters') }
    if ($text -match '[\x00-\x1f\x7f]') { Throw-Orch 3 ('chat ask: ' + $What + ' must not contain control characters') }
    return $text
}

function Get-OrchChatAskOptionList {
    param([hashtable] $Opts)
    if (-not $Opts.ContainsKey('options')) { Throw-Orch 3 'chat ask: -Options is required' }
    $items = @()
    foreach ($raw in ([string]$Opts['options'] -split '\|')) {
        $item = ([string]$raw).Trim()
        if ([string]::IsNullOrWhiteSpace($item)) { continue }
        if ($item.Length -gt 40) { Throw-Orch 3 'chat ask: each option is limited to 40 characters' }
        foreach ($seen in @($items)) {
            if ([string]::Equals($seen, $item, [StringComparison]::OrdinalIgnoreCase)) {
                Throw-Orch 3 ('chat ask: duplicate option: ' + $item)
            }
        }
        $items += $item
    }
    if ($items.Count -lt 1 -or $items.Count -gt 3) { Throw-Orch 3 'chat ask: -Options needs 1..3 items' }
    return @($items)
}

function Get-OrchChatAskFrom {
    param([hashtable] $Opts)
    if (-not $Opts.ContainsKey('from')) { return '' }
    $from = ([string]$Opts['from']).Trim()
    if ([string]::IsNullOrWhiteSpace($from)) { return '' }
    if ($from.Length -gt 80 -or $from -notmatch '^[A-Za-z0-9 ._-]+$') {
        Throw-Orch 3 'chat ask: -From must be 1..80 characters of [A-Za-z0-9 ._-]'
    }
    return $from
}

function Get-OrchChatAskThread {
    param([hashtable] $Opts)
    if ($Opts.ContainsKey('thread') -and -not [string]::IsNullOrWhiteSpace([string]$Opts['thread'])) {
        return ([string]$Opts['thread']).Trim()
    }
    return 'grandplan'
}

function Get-OrchChatAskContext {
    param([hashtable] $Opts)
    if (-not $Opts.ContainsKey('context')) { return '' }
    $context = ([string]$Opts['context']).Trim()
    if ($context.Length -gt 200) { Throw-Orch 3 'chat ask: -Context is limited to 200 characters' }
    if ($context -match '[\x00-\x1f\x7f]') { Throw-Orch 3 'chat ask: -Context must not contain control characters' }
    return $context
}

function Get-OrchChatAskSourceId {
    param([string] $Thread, [string] $From, [string] $Question, [string[]] $OptionList)
    $material = $Thread + "`n" + $From + "`n" + $Question + "`n" + ($OptionList -join '|')
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($material)) }
    finally { $sha.Dispose() }
    return ('ask-' + ([BitConverter]::ToString($bytes)).Replace('-', '').Substring(0, 12).ToLowerInvariant())
}

function Get-OrchChatAskId {
    param([hashtable] $Opts, [string] $Thread, [string] $From, [string] $Question, [string[]] $OptionList)
    if (-not $Opts.ContainsKey('id')) { return (Get-OrchChatAskSourceId $Thread $From $Question $OptionList) }
    $id = ([string]$Opts['id']).Trim()
    if ($id -notmatch '^[A-Za-z0-9._-]{1,64}$') {
        Throw-Orch 3 'chat ask: -Id must be 1..64 characters of [A-Za-z0-9._-]'
    }
    return $id
}

function Get-OrchChatAskDecision {
    param($State, [string] $Id)
    foreach ($d in @($State.decisions)) { if ([string]$d.id -ceq $Id) { return $d } }
    return $null
}

function Get-OrchChatAskEvent {
    param([object[]] $Events, [string] $Id)
    $found = $null
    foreach ($e in @($Events)) {
        if ([string]$e.cmd -ceq 'decide.add' -and [string]$e.id -ceq $Id) { $found = $e }
    }
    return $found
}

function Get-OrchChatAskChoice {
    param($OptionList, [string] $Words)
    $trimmed = ([string]$Words).Trim()
    foreach ($option in @($OptionList)) {
        if ([string]::Equals($trimmed, [string]$option, [StringComparison]::OrdinalIgnoreCase)) { return [string]$option }
    }
    return 'other'
}

function New-OrchChatAskExtra {
    param([string] $Id, [string] $Question, [string] $Context, [string[]] $OptionList, [bool] $Gated, [string] $From)
    return @{
        ask = [ordered]@{
            id = $Id; question = $Question; context = $Context
            options = @($OptionList); gated = $Gated; from = $From
        }
        role = 'subchat'; poster = $From
    }
}

function Read-OrchChatAsk {
    param([hashtable] $Opts, [string] $Root)
    $id = ([string]$Opts['read']).Trim()
    if ([string]::IsNullOrWhiteSpace($id)) { Throw-Orch 3 'chat ask: -Read needs a decision id' }
    $wait = 0
    if ($Opts.ContainsKey('wait')) {
        if (-not [int]::TryParse([string]$Opts['wait'], [ref]$wait) -or $wait -lt 0 -or $wait -gt 600) {
            Throw-Orch 3 'chat ask: -Wait must be 0..600 seconds'
        }
    }
    $deadline = (Get-Date).AddSeconds($wait)
    while ($true) {
        $read = Get-OrchReadState $Root
        $decision = Get-OrchChatAskDecision $read.State $id
        if ($null -eq $decision) { Throw-Orch 3 ("chat ask: unknown decision '" + $id + "'") }
        if ([string]$decision.state -ne 'open') { break }
        $remaining = ($deadline - (Get-Date)).TotalSeconds
        if ($remaining -le 0) { break }
        $sleepMs = [int][Math]::Ceiling([Math]::Min(2, $remaining) * 1000)
        Start-Sleep -Milliseconds $sleepMs
    }
    $asked = Get-OrchChatAskEvent $read.Store.Events $id
    $optionList = @()
    $gated = $false
    if ($null -ne $asked) {
        $optionList = @($asked.options)
        $gated = (Test-OrchProp $asked 'gated') -and ([bool]$asked.gated)
    }
    $words = ''
    $userSeq = $null
    $choice = ''
    if ([string]$decision.state -eq 'withdrawn') {
        $choice = 'closed'
        $words = [string]$decision.withdrawReason
    } elseif ([string]$decision.state -ne 'open') {
        if ($null -ne $decision.answerUserSeq) {
            $userSeq = [int]$decision.answerUserSeq
            foreach ($e in @($read.Store.Events)) {
                if ([int]$e.seq -eq $userSeq -and [string]$e.cmd -ceq 'user.say') { $words = [string]$e.words }
            }
        }
        $choice = Get-OrchChatAskChoice $optionList $words
    }
    $data = [ordered]@{
        id = $id; state = [string]$decision.state; question = [string]$decision.question
        choice = $choice; words = $words; userSeq = $userSeq
        answeredAt = [string]$decision.answeredAt; gated = $gated
    }
    if ([string]$decision.state -eq 'open') { return (New-OrchOutput ($id + ' open') $data) }
    if ([string]$decision.state -eq 'withdrawn') {
        $data['reason'] = $words
        return (New-OrchOutput ($id + ' closed reason=' + $words) $data)
    }
    return (New-OrchOutput ($id + ' answered choice=' + $choice + ' words=' + $words) $data)
}

# Close an open chat-ask card. A closed card is never an approval: no user.say is written.
function Invoke-OrchChatAskClose {
    param([string] $Root, [string] $Id, [string] $Reason, [string] $Actor = 'cli')
    $id = ([string]$Id).Trim()
    if ([string]::IsNullOrWhiteSpace($id)) { Throw-Orch 3 'chat ask: -Close needs a decision id' }
    $reasonText = ([string]$Reason).Trim()
    if ($reasonText.Length -lt 1 -or $reasonText.Length -gt 160) {
        Throw-Orch 3 'chat ask: -Reason must be 1..160 characters'
    }
    if ($reasonText -match '[\x00-\x1f\x7f]') { Throw-Orch 3 'chat ask: -Reason must not contain control characters' }
    if ([string]::IsNullOrWhiteSpace($Actor)) { $Actor = 'cli' }
    $read = Get-OrchReadState $Root
    $decision = Get-OrchChatAskDecision $read.State $id
    if ($null -eq $decision) { Throw-Orch 2 ("chat ask: unknown decision '" + $id + "'") }
    $asked = Get-OrchChatAskEvent $read.Store.Events $id
    if ($null -eq $asked -or -not (Test-OrchProp $asked 'kind') -or [string]$asked.kind -cne 'chat-ask') {
        Throw-Orch 2 ("chat ask: decision '" + $id + "' was not asked by chat ask")
    }
    if ([string]$decision.state -ne 'open') { Throw-Orch 2 ("chat ask: decision '" + $id + "' is not open") }
    $thread = [string]$asked.thread
    $null = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        $d = Get-OrchChatAskDecision $state $id
        if ($null -eq $d) { Throw-Orch 2 ("chat ask: unknown decision '" + $id + "'") }
        $e = Get-OrchChatAskEvent $events $id
        if ($null -eq $e -or -not (Test-OrchProp $e 'kind') -or [string]$e.kind -cne 'chat-ask') {
            Throw-Orch 2 ("chat ask: decision '" + $id + "' was not asked by chat ask")
        }
        if ([string]$d.state -ne 'open') { Throw-Orch 2 ("chat ask: decision '" + $id + "' is not open") }
        return [ordered]@{ cmd = 'decide.withdraw'; id = $id; reason = $reasonText }
    }
    $extra = @{ askAnswer = [ordered]@{ id = $id; choice = 'closed'; words = $reasonText; via = 'withdrawn'; userSeq = $null } }
    # Same sourceId as an answer, so a chat waiting on ask-answer:<id> wakes.
    $null = Add-OrchThreadMessage -Root $Root -Name $thread -From 'system' -Route 'ask-answer' `
        -Status 'done' -SourceId ('ask-answer:' + $id) -Text ('Closed: ' + $reasonText) -Extra $extra -DedupeLast 400
    return [pscustomobject]@{ Id = $id; Thread = $thread; State = 'withdrawn'; Reason = $reasonText }
}

function Invoke-OrchChatAskCommand {
    param([string[]] $Tokens, [string] $Root, [string] $Actor)
    $parsed = ConvertTo-OrchThreadOptions $Tokens
    $opts = $parsed.Options
    if ($opts.ContainsKey('help')) {
        return (New-OrchOutput @(
            'usage: orch chat ask -Question <text> -Options "Yes|No" [-Context <text>] [-Thread <name>] [-From <chat>] [-Id <id>] [-Gated]',
            '       orch chat ask -Read <id> [-Wait <seconds>]',
            '       orch chat ask -Close <id> [-Reason <text>]') ([ordered]@{ help = $true }))
    }
    if ($opts.ContainsKey('read')) { return (Read-OrchChatAsk -Opts $opts -Root $Root) }
    if ($opts.ContainsKey('close')) {
        $closeId = ([string]$opts['close']).Trim()
        $closeReason = 'answered in chat'
        if ($opts.ContainsKey('reason')) { $closeReason = Get-OrchChatAskText ([string]$opts['reason']) '-Reason' 160 }
        $closed = Invoke-OrchChatAskClose -Root $Root -Id $closeId -Reason $closeReason -Actor $Actor
        return (New-OrchOutput ($closed.Id + ' closed reason=' + $closed.Reason) ([ordered]@{
            id = $closed.Id; thread = $closed.Thread; state = 'withdrawn'; reason = $closed.Reason
        }))
    }

    $thread = Get-OrchChatAskThread $opts
    Assert-OrchThreadName $thread | Out-Null
    if (-not $opts.ContainsKey('question')) { Throw-Orch 3 'chat ask: -Question is required' }
    $question = Get-OrchChatAskText ([string]$opts['question']) '-Question' 300
    $context = Get-OrchChatAskContext $opts
    $optionList = @(Get-OrchChatAskOptionList $opts)
    $from = Get-OrchChatAskFrom $opts
    $id = Get-OrchChatAskId $opts $thread $from $question $optionList
    $gated = $opts.ContainsKey('gated')
    $askActor = 'chat-ask'
    if (-not [string]::IsNullOrWhiteSpace($Actor)) { $askActor = $Actor }
    $extra = New-OrchChatAskExtra $id $question $context $optionList $gated $from

    $existing = Get-OrchChatAskDecision (Get-OrchReadState $Root).State $id
    $added = $false
    if ($null -eq $existing) {
        $null = Invoke-OrchMutation -Root $Root -Actor $askActor -Build {
            param($state, $events)
            if ($null -ne (Get-OrchChatAskDecision $state $id)) { Throw-Orch 2 ("chat ask: id '" + $id + "' already exists") }
            return [ordered]@{
                cmd = 'decide.add'; id = $id; question = $question; options = @($optionList)
                kind = 'chat-ask'; thread = $thread; from = $from; context = $context; gated = $gated
            }
        }
        $added = $true
        $stateWord = 'open'
    } else {
        $stateWord = [string]$existing.state
    }
    $null = Add-OrchThreadMessage -Root $Root -Name $thread -From 'claude' -Route 'ask' `
        -Status 'done' -SourceId ('ask:' + $id) -Text $question -Extra $extra
    $data = [ordered]@{ id = $id; thread = $thread; state = $stateWord; added = $added }
    if ($added) { return (New-OrchOutput ($id + ' asked thread=' + $thread) $data) }
    return (New-OrchOutput ($id + ' already-asked state=' + $stateWord) $data)
}
