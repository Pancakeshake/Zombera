# OrchServeChatAsk.ps1 - answer or close a chat ask card: record the user's words, answer, append the reply.
# Windows PowerShell 5.1 only. Body fields are data, never a command or path.

if (-not (Test-Path function:Get-OrchReadState)) { . (Join-Path $PSScriptRoot 'OrchCommands.ps1') }
if (-not (Test-Path function:Add-OrchThreadMessage)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:Invoke-OrchChatAskClose)) { . (Join-Path $PSScriptRoot 'OrchChatAsk.ps1') }
if (-not (Test-Path function:New-OrchServeParsed)) { . (Join-Path $PSScriptRoot 'OrchServeActions.ps1') }

function Get-OrchChatAskServeEvent {
    param([object[]] $Events, [string] $Id)
    $found = $null
    foreach ($e in @($Events)) {
        if ([string]$e.cmd -ceq 'decide.add' -and [string]$e.id -ceq $Id -and [string]$e.kind -ceq 'chat-ask') {
            $found = $e
        }
    }
    return $found
}

function Get-OrchChatAskServeChoice {
    param($OptionList, [string] $Words)
    $trimmed = ([string]$Words).Trim()
    foreach ($option in @($OptionList)) {
        if ([string]::Equals($trimmed, [string]$option, [StringComparison]::OrdinalIgnoreCase)) { return [string]$option }
    }
    return 'other'
}

function Resolve-OrchChatAskServeAnswer {
    param($Body, $OptionList, [bool] $Gated)
    if (-not (Test-OrchProp $Body 'option')) {
        $words = ([string]$Body.words).Trim()
        if ([string]::IsNullOrWhiteSpace($words)) { Throw-Orch 3 'chat ask: words are required' }
        if ($words.Length -gt 4000) { Throw-Orch 3 'chat ask: words are limited to 4000 characters' }
        return [ordered]@{ words = $words; choice = (Get-OrchChatAskServeChoice $OptionList $words); via = 'typed' }
    }
    if ($Gated) { Throw-Orch 2 'chat ask: this decision needs your typed words; a button cannot answer it' }
    $option = [string]$Body.option
    $matched = $null
    foreach ($candidate in @($OptionList)) { if ([string]$candidate -ceq $option) { $matched = [string]$candidate } }
    if ($null -eq $matched) { Throw-Orch 3 'chat ask: option is not one of the offered options' }
    return [ordered]@{ words = $matched; choice = $matched; via = 'button' }
}

function Invoke-OrchServeChatAskAnswer {
    param($Body, [string] $Root)
    $id = [string]$Body.id
    if ([string]::IsNullOrWhiteSpace($id)) { Throw-Orch 3 'chat ask: id is required' }
    $hasOption = Test-OrchProp $Body 'option'
    $hasWords = Test-OrchProp $Body 'words'
    if ($hasOption -eq $hasWords) { Throw-Orch 3 'chat ask: exactly one of option or words is required' }
    $read = Get-OrchReadState $Root
    $decision = $null
    foreach ($d in @($read.State.decisions)) { if ([string]$d.id -ceq $id) { $decision = $d } }
    if ($null -eq $decision) { Throw-Orch 3 ("chat ask: unknown decision '" + $id + "'") }
    $asked = Get-OrchChatAskServeEvent $read.Store.Events $id
    if ($null -eq $asked) { Throw-Orch 3 ("chat ask: decision '" + $id + "' was not asked by chat ask") }
    if ([string]$decision.state -ne 'open') {
        if ([string]$decision.state -eq 'withdrawn') {
            Throw-Orch 2 ("chat ask: decision '" + $id + "' is already closed")
        }
        Throw-Orch 2 ("chat ask: decision '" + $id + "' is already answered")
    }
    $options = @($asked.options)
    $gated = (Test-OrchProp $asked 'gated') -and ([bool]$asked.gated)
    $thread = [string]$asked.thread
    $answer = Resolve-OrchChatAskServeAnswer $Body $options $gated
    $words = [string]$answer.words
    $choice = [string]$answer.choice
    $via = [string]$answer.via
    $say = Invoke-UserSay (New-OrchServeParsed @() @{ words = $words; chat = ('decision:' + $id) }) $Root 'user-dashboard'
    $userSeq = [int]$say.Data.seq
    $null = Invoke-DecideAnswer (New-OrchServeParsed @($id) @{ userseq = [string]$userSeq }) $Root 'user-dashboard'
    $extra = @{
        askAnswer = [ordered]@{ id = $id; choice = $choice; words = $words; via = $via; userSeq = $userSeq }
    }
    $null = Add-OrchThreadMessage -Root $Root -Name $thread -From 'system' -Route 'ask-answer' `
        -Status 'done' -SourceId ('ask-answer:' + $id) -Text ('Answered: ' + $words) -Extra $extra -DedupeLast 400
    return [ordered]@{
        ok = $true; action = 'chat-ask-answer'; id = $id; userSeq = $userSeq
        choice = $choice; words = $words; via = $via
    }
}

# Same close as `orch chat ask -Close`, with the dashboard's fixed actor and reason.
function Invoke-OrchServeChatAskClose {
    param($Body, [string] $Root)
    $id = [string]$Body.id
    if ([string]::IsNullOrWhiteSpace($id)) { Throw-Orch 3 'chat ask: id is required' }
    $closed = Invoke-OrchChatAskClose -Root $Root -Id $id -Reason 'dismissed on the page' -Actor 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'chat-ask-close'; id = $closed.Id; state = 'withdrawn'
        choice = 'closed'; words = $closed.Reason; via = 'withdrawn'; userSeq = $null
    }
}
