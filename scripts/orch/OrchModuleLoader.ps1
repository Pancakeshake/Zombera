# OrchModuleLoader.ps1 - Noun-scoped lazy module loader for orch.ps1 (Tier 1 Cut 2).
# Cuts CLI & background collector cold-start from ~3.7s (92 eager files) to ~150-300ms
# by dot-sourcing only the modules needed for the requested noun/mode.
# Windows PowerShell 5.1 only.

function Get-OrchAllModuleList {
    return @(
        'OrchProcessTree.ps1', 'OrchCommands.ps1', 'OrchAgents.ps1', 'OrchOllamaCommands.ps1',
        'OrchFleetCommon.ps1', 'OrchRouter.ps1', 'OrchSummaryStore.ps1', 'OrchSummaryFacts.ps1',
        'OrchSummaryCheck.ps1', 'OrchSummary.ps1', 'OrchSummaryWatch.ps1', 'OrchSummaryTrial.ps1',
        'OrchSummaryPage.ps1', 'OrchOwners.ps1', 'OrchAsset.ps1', 'OrchLab.ps1', 'OrchFleetStore.ps1',
        'OrchDigest.ps1', 'OrchFleetStart.ps1', 'OrchFleetFallback.ps1', 'OrchFleetFinish.ps1',
        'OrchFleetLand.ps1', 'OrchFleet.ps1', 'OrchDispatch.ps1', 'OrchMailThreads.ps1',
        'OrchMailCommand.ps1', 'OrchAgentTick.ps1', 'OrchGateCommands.ps1', 'OrchMcp.ps1',
        'OrchEvidence.ps1', 'OrchPreflight.ps1', 'OrchSigmap.ps1', 'OrchLintEditorCalls.ps1',
        'OrchClassify.ps1', 'OrchResults.ps1', 'OrchCheck.ps1', 'OrchUsageRead.ps1',
        'OrchUsageReadCursor.ps1', 'OrchUsageReadSources.ps1', 'OrchUsageTotals.ps1',
        'OrchUsagePrices.ps1', 'OrchComputeTile.ps1', 'OrchUsageCli.ps1', 'OrchUsageCliView.ps1',
        'OrchUsageCliPage.ps1', 'OrchUsageNow.ps1', 'OrchUsageResources.ps1',
        'OrchUsagePageDispatch.ps1', 'OrchUsagePageChatCss.ps1', 'OrchUsagePageChatHtml.ps1',
        'OrchUsagePageChatScript.ps1', 'OrchUsagePageChatTopicsScript.ps1', 'OrchUsagePageStyle.ps1',
        'OrchUsagePageScript.ps1', 'OrchUsagePageHtml.ps1', 'OrchUsagePage.ps1', 'OrchUsage.ps1',
        'OrchCost.ps1', 'OrchLand.ps1', 'OrchSlot.ps1', 'OrchChats.ps1', 'OrchChatDeepSeek.ps1',
        'OrchChatTopics.ps1', 'OrchChatTopicsCommand.ps1', 'OrchHandoff.ps1', 'OrchSummaryCommands.ps1',
        'OrchServeDispatch.ps1', 'OrchDispatchProfile.ps1', 'OrchDispatchMatch.ps1',
        'OrchDispatchSend.ps1', 'OrchDispatchCompareOutput.ps1', 'OrchDispatchCompareRebuild.ps1',
        'OrchDispatchCompare.ps1', 'OrchDispatchCommands.ps1', 'OrchServeDecisions.ps1',
        'OrchPromptRefinement.ps1', 'OrchServeActions.ps1', 'OrchServeHttp.ps1', 'OrchServe.ps1',
        'OrchMode.ps1', 'OrchManagerBudget.ps1', 'OrchManagerPacket.ps1', 'OrchManagerActions.ps1',
        'OrchThreads.ps1', 'OrchThreadActions.ps1', 'OrchThreadGrandPlan.ps1', 'OrchThreadState.ps1',
        'OrchThreadCommands.ps1', 'OrchManager.ps1', 'OrchReviewSuites.ps1', 'OrchReviewer.ps1'
    )
}

function Get-OrchNounModules {
    param([string] $Noun, [string[]] $Tokens = @())
    $base = @('OrchProcessTree.ps1', 'OrchCommands.ps1', 'OrchDispatch.ps1')
    $tokStr = (@($Tokens) -join ' ').ToLowerInvariant()
    switch ($Noun) {
        'status'   { return ($base + @('OrchAgents.ps1', 'OrchServeDispatch.ps1')) }
        'queue'    { return ($base + @('OrchAgents.ps1')) }
        'hold'     { return ($base + @('OrchAgents.ps1')) }
        'user'     { return ($base + @('OrchAgents.ps1')) }
        'decide'   { return ($base + @('OrchAgents.ps1')) }
        'store'    { return ($base + @('OrchAgents.ps1')) }
        'log'      { return ($base + @('OrchAgents.ps1')) }
        'slot'     { return ($base + @('OrchSlot.ps1')) }
        'mode'     { return ($base + @('OrchMode.ps1')) }
        'agents'   { return ($base + @('OrchAgents.ps1', 'OrchAgentTick.ps1')) }
        'ollama'   { return ($base + @('OrchOllamaCommands.ps1')) }
        'route'    { return ($base + @('OrchRouter.ps1')) }
        'owners'   { return ($base + @('OrchOwners.ps1')) }
        'lab'      { return ($base + @('OrchLab.ps1')) }
        'sigmap'   { return ($base + @('OrchSigmap.ps1')) }
        'msg'      { return ($base + @('OrchMailThreads.ps1', 'OrchMailCommand.ps1')) }
        'thread'   { return ($base + @('OrchMailThreads.ps1', 'OrchMailCommand.ps1')) }
        'lint'     { return ($base + @('OrchLintEditorCalls.ps1')) }
        'results'  { return ($base + @('OrchResults.ps1')) }
        'asset'    { return ($base + @('OrchOwners.ps1', 'OrchAsset.ps1', 'OrchLab.ps1')) }
        'land'     { return ($base + @('OrchOwners.ps1', 'OrchLab.ps1', 'OrchEvidence.ps1', 'OrchLand.ps1')) }
        'unity'    { return ($base + @('OrchGateCommands.ps1', 'OrchSlot.ps1', 'OrchEvidence.ps1')) }
        'commit'   { return ($base + @('OrchGateCommands.ps1', 'OrchEvidence.ps1')) }
        'mcp'      { return ($base + @('OrchGateCommands.ps1', 'OrchMcp.ps1')) }
        'evidence' { return ($base + @('OrchEvidence.ps1')) }
        'preflight'{ return ($base + @('OrchOwners.ps1', 'OrchLab.ps1', 'OrchEvidence.ps1', 'OrchPreflight.ps1')) }
        'check'    { return ($base + @('OrchClassify.ps1', 'OrchResults.ps1', 'OrchCheck.ps1', 'OrchGateCommands.ps1')) }
        'summary'  {
            return ($base + @(
                'OrchRouter.ps1', 'OrchSummaryStore.ps1', 'OrchSummaryFacts.ps1', 'OrchSummaryCheck.ps1',
                'OrchSummary.ps1', 'OrchSummaryWatch.ps1', 'OrchSummaryTrial.ps1', 'OrchSummaryPage.ps1',
                'OrchSummaryCommands.ps1'
            ))
        }
        'fleet' {
            return ($base + @(
                'OrchAgents.ps1', 'OrchFleetCommon.ps1', 'OrchRouter.ps1', 'OrchOwners.ps1', 'OrchLab.ps1',
                'OrchFleetStore.ps1', 'OrchDigest.ps1', 'OrchFleetStart.ps1', 'OrchFleetFallback.ps1',
                'OrchFleetFinish.ps1', 'OrchFleetLand.ps1', 'OrchFleet.ps1', 'OrchMailThreads.ps1',
                'OrchMailCommand.ps1', 'OrchAgentTick.ps1'
            ))
        }
        'dispatch' {
            return ($base + @(
                'OrchRouter.ps1', 'OrchServeDispatch.ps1', 'OrchDispatchProfile.ps1', 'OrchDispatchMatch.ps1',
                'OrchDispatchSend.ps1', 'OrchDispatchCompareOutput.ps1', 'OrchDispatchCompareRebuild.ps1',
                'OrchDispatchCompare.ps1', 'OrchDispatchCommands.ps1'
            ))
        }
        'chat' {
            return ($base + @(
                'OrchAgents.ps1', 'OrchMode.ps1', 'OrchChats.ps1', 'OrchChatDeepSeek.ps1',
                'OrchChatTopics.ps1', 'OrchChatTopicsCommand.ps1', 'OrchHandoff.ps1', 'OrchServeDispatch.ps1',
                'OrchPromptRefinement.ps1', 'OrchThreads.ps1', 'OrchThreadActions.ps1',
                'OrchThreadGrandPlan.ps1', 'OrchThreadState.ps1', 'OrchThreadCommands.ps1'
            ))
        }
        'chats' {
            return ($base + @('OrchChats.ps1', 'OrchChatDeepSeek.ps1', 'OrchChatTopics.ps1', 'OrchChatTopicsCommand.ps1', 'OrchHandoff.ps1'))
        }
        'handoff' {
            return ($base + @('OrchChats.ps1', 'OrchChatDeepSeek.ps1', 'OrchHandoff.ps1', 'OrchThreads.ps1'))
        }
        'manager' {
            return ($base + @(
                'OrchMode.ps1', 'OrchManagerBudget.ps1', 'OrchManagerPacket.ps1', 'OrchManagerActions.ps1',
                'OrchThreads.ps1', 'OrchThreadActions.ps1', 'OrchThreadGrandPlan.ps1', 'OrchThreadState.ps1',
                'OrchManager.ps1'
            ))
        }
        'review' {
            return ($base + @('OrchReviewSuites.ps1', 'OrchReviewer.ps1', 'OrchResults.ps1'))
        }
        'serve' {
            # Fast paths for background Hub collector child passes (-CodexRefreshOnly / -HighlightsRefreshOnly)
            if ($tokStr -match '-codexrefreshonly') {
                return ($base + @('OrchUsageRead.ps1', 'OrchUsageReadCursor.ps1', 'OrchCodexUsage.ps1', 'OrchServe.ps1'))
            }
            if ($tokStr -match '-highlightsrefreshonly') {
                return ($base + @('OrchHighlights.ps1', 'OrchServe.ps1'))
            }
            return (Get-OrchAllModuleList)
        }
        default { return (Get-OrchAllModuleList) }
    }
}
