# OrchDispatch.ps1 - the one noun/verb switch, split from OrchCommands to stay under 500 lines.

function Invoke-OrchDispatch {
    param([string] $Noun, [string] $Verb, [string[]] $Tokens, [string] $Actor, [string] $Root, [bool] $Explicit = $true)
    if ($Noun -eq 'mode') { return (Invoke-OrchModeCommand -Verb $Verb -Tokens $Tokens -Root $Root -Actor $Actor) }
    if ($Noun -eq 'chat' -and $Verb -eq 'post') {
        if (-not (Test-Path function:Invoke-OrchChatPostCommand)) { . (Join-Path $PSScriptRoot 'OrchChatPost.ps1') }
        return (Invoke-OrchChatPostCommand -Tokens $Tokens -Root $Root)
    }
    # shortcut: `orch chat ask` is this command, so a thread literally named "ask" is unreachable that way.
    if ($Noun -eq 'chat' -and $Verb -eq 'ask') {
        if (-not (Test-Path function:Invoke-OrchChatAskCommand)) { . (Join-Path $PSScriptRoot 'OrchChatAsk.ps1') }
        return (Invoke-OrchChatAskCommand -Tokens $Tokens -Root $Root -Actor $Actor)
    }
    if ($Noun -eq 'chat') { return (Invoke-OrchThreadCommand -Name $Verb -Tokens $Tokens -Root $Root -Actor $Actor) }
    if ($Noun -eq 'manager') { return (Invoke-OrchManagerCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'review') { return (Invoke-OrchReviewCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'lab') { return (Invoke-OrchLabCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'owners') { return (Invoke-OrchOwnersCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'asset') { return (Invoke-OrchAssetCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'fleet') { return (Invoke-OrchFleetCommand -Verb $Verb -Tokens $Tokens -Root $Root -Actor $Actor) }
    if ($Noun -eq 'agents') { return (Invoke-OrchAgentsCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'thread') { return (Invoke-OrchMailThreadCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'route') { return (Invoke-OrchRouteCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'ollama') { return (Invoke-OrchOllamaCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'summary') { return (Invoke-OrchSummaryCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    # These take a raw argument tail (unity) or options only (commit), not the noun/verb shape.
    if ($Noun -eq 'unity') { return (Invoke-UnityCommand $Tokens $Root $Actor $Explicit) }
    if ($Noun -eq 'mcp') { return (Invoke-OrchMcpCommand -Verb $Verb -Tokens $Tokens -Root $Root -Actor $Actor -Explicit $Explicit) }
    if ($Noun -eq 'evidence') { return (Invoke-OrchEvidenceCommand -Verb $Verb -Tokens $Tokens -Root $Root -Actor $Actor -Explicit $Explicit) }
    if ($Noun -eq 'commit') { return (Invoke-CommitCommand (ConvertTo-OrchArgs $Tokens) $Root $Actor $Explicit) }
    if ($Noun -eq 'preflight') { return (Invoke-PreflightCommand -Verb $Verb -Tokens $Tokens -Root $Root -Actor $Actor) }
    if ($Noun -eq 'lint') { return (Invoke-LintCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'check') { return (Invoke-CheckCommand -Tokens $Tokens -Root $Root -Actor $Actor) }
    if ($Noun -eq 'results') { return (Invoke-ResultsCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'usage') { return (Invoke-OrchUsageCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'cost') { return (Invoke-OrchCostCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'land') { return (Invoke-OrchLandCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'slot') { return (Invoke-OrchSlotCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'chats') { return (Invoke-OrchChatsCommand -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'handoff') { return (Invoke-OrchHandoffCommand -Verb $Verb -Tokens $Tokens -Root $Root) }
    if ($Noun -eq 'msg') { return (Invoke-OrchMailCommand -Verb $Verb -Tokens $Tokens -Root $Root -Actor $Actor) }
    if ($Noun -eq 'sigmap') { return (Invoke-OrchSigmapCommand (ConvertTo-OrchArgs $Tokens)) }
    if ($Noun -eq 'dispatch') { return (Invoke-OrchDispatchCommand -Verb $Verb -Tokens $Tokens -Root $Root -Actor $Actor) }
    if ($Noun -eq 'serve') { return (Invoke-OrchServeCommand -Tokens $Tokens -Root $Root) }
    $parsed = ConvertTo-OrchArgs $Tokens
    if ($Noun -eq 'log') { return (Invoke-Log $parsed $Root $Actor) }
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
        'user record' { return (Invoke-UserRecord $parsed $Root $Actor) }
        'user click' { return (Invoke-UserClick $parsed $Root $Actor) }
        'decide add' { return (Invoke-DecideAdd $parsed $Root $Actor) }
        'decide list' { return (Invoke-DecideList $Root) }
        'decide answer' { return (Invoke-DecideAnswer $parsed $Root $Actor) }
        'status' { return (Invoke-OrchStatus $Root) }
        'store repair' { return (Invoke-StoreRepair $Root $Actor) }
        default { Throw-Orch 3 "usage: unknown command '$Noun $Verb'" }
    }
}
