# OrchUsagePageHtml.ps1 - server-rendered page shell, KPI tiles and resources card.
if (-not (Test-Path function:Get-OrchUsageTokenReloadScript)) { . (Join-Path $PSScriptRoot 'OrchUsagePageTokenReload.ps1') }
. (Join-Path $PSScriptRoot 'OrchUsageRunningTab.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageBalance.ps1')
. (Join-Path $PSScriptRoot 'OrchFx.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageLogo.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatLogo.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageBenchmarks.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageCliHistoryUi.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageTools.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageTypography.ps1')
if (-not (Test-Path function:Get-OrchUsagePlanSectionHtml)) { . (Join-Path $PSScriptRoot 'OrchUsagePagePlan.ps1') }
if (-not (Test-Path function:Get-OrchUsageCodexChatsHtml)) { . (Join-Path $PSScriptRoot 'OrchUsagePageAgents.ps1') }
if (-not (Test-Path function:Get-OrchUsageTopChipsHtml)) { . (Join-Path $PSScriptRoot 'OrchUsagePageChatOps.ps1') }
if (-not (Test-Path function:Get-OrchControlSeedsHtml)) { . (Join-Path $PSScriptRoot 'OrchControlSeedsHtml.ps1') }
if (-not (Test-Path function:Get-OrchControlSimsHtml)) { . (Join-Path $PSScriptRoot 'OrchControlSimsHtml.ps1') }
if (-not (Test-Path function:Get-OrchControlDiagHtml)) { . (Join-Path $PSScriptRoot 'OrchControlDiagHtml.ps1') }
if (-not (Test-Path function:Get-OrchTopBarNavHtml)) { . (Join-Path $PSScriptRoot 'OrchTopBarNav.ps1') }
if (-not (Test-Path function:Get-OrchTopBarPromptHtml)) { . (Join-Path $PSScriptRoot 'OrchTopBarPromptHtml.ps1') }

function ConvertTo-OrchUsageHtmlText {
    param($Value)
    if ($null -eq $Value) { return '' }
    return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
}

function Get-OrchUsageThemeBootstrap {
    return '<script>(function(){var key="orchUsageTheme",value=null;try{value=window.localStorage.getItem(key);}catch(e){}if(value!=="dark"&&value!=="light"){try{value=window.sessionStorage.getItem(key);}catch(e){value=null;}if(value==="dark"||value==="light"){try{window.localStorage.setItem(key,value);}catch(e){}}else{value="dark";}}document.documentElement.setAttribute("data-theme",value);})();</script>'
}

function Get-OrchUsagePageBody {
    param($View)
    $css = $script:OrchUsagePageCss
    $runningTab = Get-OrchUsageRunningTab $View.processes $View.cliUnfinished
    $logoFlags = ''
    if (Test-Path function:Get-OrchUsageProviderLogoFlagsJson) {
        $logoFlags = '<script type="application/json" id="orch-provider-logos">' + (Get-OrchUsageProviderLogoFlagsJson) + '</script>'
    }
    $icon64 = Get-OrchUsageLogoDataUri 'orch-icon-64'
    $icon96 = Get-OrchUsageLogoDataUri 'orch-icon-96'
    $iconLink = ''
    if ($icon64) { $iconLink = '<link rel="icon" type="image/png" href="' + $icon64 + '">' }
    $brand = ''
    if ($icon96) { $brand = '<img class="brand-icon" alt="" width="32" height="32" src="' + $icon96 + '">' }
    $html = '<!doctype html><html lang="en" data-theme="dark"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">'
    $slotsCss = $(if ($null -ne $script:OrchUsageSlotsCss) { [string]$script:OrchUsageSlotsCss } else { '' })
    $slotsLabel = 'Slots'
    if (Test-Path function:Get-OrchUsageSlotsTabLabel) { $slotsLabel = [string](Get-OrchUsageSlotsTabLabel $View.slots) }
    $css += $script:OrchUsageChatsCss + $slotsCss
    $css = ConvertTo-OrchUsageTypographyCss $css
    $html += '<title>ORCH / LAB</title>' + $iconLink + (Get-OrchUsageThemeBootstrap) + '<style>' + $css + '</style></head><body class="tab-chat">'
    if (Test-Path function:Get-OrchUsageTokenReloadScript) { $html += '<script>' + (Get-OrchUsageTokenReloadScript) + '</script>' }
    $html += '<div class="wrap"><main>'
    $chatOrch = $null
    $chatOps = $null
    try {
        $chatNode = $View.chat
        if ($chatNode -is [System.Collections.IDictionary]) { $chatOrch = $chatNode['orch'] }
        elseif ($null -ne $chatNode) { $chatOrch = $chatNode.orch }
        if ($null -ne $chatOrch) {
            if ($chatOrch -is [System.Collections.IDictionary]) { $chatOps = $chatOrch['ops'] }
            else { $chatOps = $chatOrch.ops }
        }
    } catch { }
    $topChips = Get-OrchUsageTopChipsHtml $chatOps
    $clockSvg = '<svg class="nav-clock-ico" viewBox="0 0 24 24" width="14" height="14" aria-hidden="true" focusable="false"><circle cx="12" cy="12" r="8.5" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M12 7.5V12l3 1.8" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/></svg>'
    $bugSvg = '<svg class="nav-bug-ico" viewBox="0 0 24 24" width="15" height="15" aria-hidden="true" focusable="false"><path d="M9 9h6v7a3 3 0 0 1-6 0V9zM9 9a3 3 0 0 1 6 0M4 11h4M16 11h4M4.5 15.5l3.5-1M19.5 15.5l-3.5-1M5.5 7l3 2M18.5 7l-3 2M10 5 8.5 3.5M14 5l1.5-1.5" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"/></svg>'
    $freshHtml = '<div class="snapshot-age nav-util" id="page-snapshot-age" role="group" aria-label="Data freshness and refresh">' +
        '<span class="nav-fresh">' + $clockSvg + '<span class="pill stale" id="live-pill" title="Time since the last completed data snapshot; some sections update independently.">Age unknown</span></span>' +
        '<button type="button" class="btn nav-prompt-btn" id="orch-prompt-btn" title="Build AI prompt with Game Systems files, dependencies &amp; conflicts (Alt+P)">&#10022; Prompt</button>' +
        '<button type="button" class="btn nav-icon-btn" id="refresh-btn" title="Refresh data snapshot" aria-label="Refresh">&#8635;</button>' +
        '<button type="button" class="btn nav-icon-btn nav-bug-btn" id="orch-bug-btn" aria-label="Mark bug in Orchestrator UI" title="Mark bug in Orchestrator UI (Alt+B)">' + $bugSvg + '</button>' +
        '<button type="button" class="btn theme-hdr nav-icon-btn" id="theme-header-btn" aria-label="Toggle color theme" title="Toggle color theme">&#9728;</button>' +
        '<span id="refresh-status" class="refresh-status" role="status" aria-live="polite"></span></div>'
    $html += Get-OrchTopBarNavHtml -BrandHtml $brand -TopChipsHtml $topChips -FreshnessHtml $freshHtml -RunningCount ([int]$runningTab.Count) -SlotsLabel $slotsLabel
    # Chat data lives once in __DATA__: emit SlimPlayground (no 400KB hidden #chat-view SSR bloat).
    $html += (Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = $View.chat }) -SlimPlayground)
    $html += '<section class="panel" id="panel-running" role="tabpanel" aria-labelledby="tab-running" hidden><div class="stack">'
    $html += '<section class="card"><div class="card-head"><span>Running now</span><span>live timer</span></div>' + $runningTab.Html + '<p class="note">Live list of currently running agents and active CLI commands.</p></section>'
    $html += '</div></section>'
    if (Test-Path function:Get-OrchUsageSlotsHtml) {
        $html += (Get-OrchUsageSlotsHtml $View)
    } else {
        $html += '<section class="panel" id="panel-slots" role="tabpanel" aria-labelledby="tab-slots" hidden></section>'
    }
    $ccWorld = if ($null -ne $View.controlCentre) { $View.controlCentre.world } else { $View.controlWorld }
    $ccSims = if ($null -ne $View.controlCentre) { $View.controlCentre.sims } else { $null }
    if (Test-Path function:Get-OrchControlSeedsHtml) {
        $html += (Get-OrchControlSeedsHtml $ccWorld)
    } else {
        $html += '<section class="panel" id="panel-world" role="tabpanel" aria-labelledby="tab-world" hidden></section>'
    }
    $bldgViewerFile = [Uri]::new((Join-Path $PSScriptRoot 'building-viewer\index.html')).AbsoluteUri
    $gameSimFile = [Uri]::new((Join-Path $PSScriptRoot 'game-sim\index.html')).AbsoluteUri
    $html += '<section class="panel" id="panel-game" role="tabpanel" aria-labelledby="tab-game" hidden><iframe id="orch-game-sim" title="Game Simulation: Shared SimCore, Multi-LOD World and Unity Parity" data-file-url="' + (ConvertTo-OrchUsageHtmlText $gameSimFile) + '" style="display:block;width:100%;height:calc(100vh - 134px);min-height:600px;border:0;border-radius:10px"></iframe></section>'
    $html += '<section class="panel" id="panel-buildings" role="tabpanel" aria-labelledby="tab-buildings" hidden><iframe id="orch-building-viewer" title="Buildings: 2D layouts, assembled 3D models and realtime assembler" data-file-url="' + (ConvertTo-OrchUsageHtmlText $bldgViewerFile) + '" style="display:block;width:100%;height:calc(100vh - 134px);min-height:560px;border:0;border-radius:10px"></iframe></section>'
    $propCatalogFile = [Uri]::new((Join-Path $PSScriptRoot 'prop-catalog\index.html')).AbsoluteUri
    $html += '<section class="panel" id="panel-props" role="tabpanel" aria-labelledby="tab-props" hidden><iframe id="orch-prop-catalog" title="Prop Catalogue, 1000/m Budget, LOD Check and Shared Material Library" data-file-url="' + (ConvertTo-OrchUsageHtmlText $propCatalogFile) + '" style="display:block;width:100%;height:calc(100vh - 134px);min-height:600px;border:0;border-radius:10px"></iframe></section>'
    if (Test-Path function:Get-OrchControlSimsHtml) {
        $html += (Get-OrchControlSimsHtml $ccSims)
    } else {
        $html += '<section class="panel" id="panel-sims" role="tabpanel" aria-labelledby="tab-sims" hidden></section>'
    }
    $html += '<section class="panel" id="panel-agents" role="tabpanel" aria-labelledby="tab-agents" hidden><div class="stack">'
    $html += '<section class="card"><div class="card-head"><span>Claude chats by tokens</span><span>local transcripts · top 100</span></div><div class="table-scroll"><table id="sessions-table"></table></div></section>'
    $html += (Get-OrchUsageCodexChatsHtml $View)
    $runLabel = [string]$View.runLabel
    if ([string]::IsNullOrWhiteSpace($runLabel)) { $runLabel = 'DeepSeek runs' }
    $html += '<section class="card"><div class="card-head"><span id="runs-label">' + (ConvertTo-OrchUsageHtmlText $runLabel) + '</span><span>bridge runs · provider-labelled</span></div><div id="run-metrics"></div><div class="table-scroll"><table id="runs-table"></table></div></section>'
    $html += '</div></section>'
    $html += '<section class="panel" id="panel-jobs" role="tabpanel" aria-labelledby="tab-jobs" hidden><div class="stack">'
    if (Test-Path function:Get-OrchControlDiagHtml) { $html += (Get-OrchControlDiagHtml $View.controlCentre) }
    $html += '<section class="card"><div class="card-head"><span>Last 50 unity.call events</span></div><div class="table-scroll"><table id="calls-table"></table></div></section>'
    $html += (Get-OrchUsageCliTablesHtml $View.cli)
    $html += (Get-OrchUsageCliHistoryHtml)
    $html += '</div></section>'
    $html += '<section class="panel" id="panel-usage" role="tabpanel" aria-labelledby="tab-usage" hidden><div class="stack">'
    $html += (Get-OrchUsagePlanSectionHtml $View)
    $html += '<div class="usage-lower"><div class="stack">' + (Get-OrchUsagePlanTokenTotalsHtml $View) + '<div class="usage-charts">'
    $html += '<section class="card usage-chart-card"><div id="chart-claude"></div></section>'
    $html += '<section class="card usage-chart-card"><div id="chart-codex"></div></section>'
    $html += '<section class="card usage-chart-card"><div id="chart-deepseek"></div></section>'
    $html += '<section class="card usage-chart-card"><div id="chart-antigravity"></div></section>'
    $html += '</div></div><div class="stack usage-side">' + (Get-OrchUsageBalanceTileHtml $View) + '</div></div>'
    $html += '</div></section>'
    $hasLedger = (@($View.results).Count -gt 0) -or ($null -ne $View.checks -and [bool]$View.checks.available)
    $html += '<section class="panel" id="panel-testing" role="tabpanel" aria-labelledby="tab-testing" hidden><div class="stack">'
    if ($hasLedger) {
        $html += '<section class="card"><div class="card-head"><span>Results ledger · last 7 days</span></div><div class="table-scroll"><table id="results-table"></table></div></section>'
        $html += '<section class="card"><div class="card-head"><span>Checks</span></div><div id="checks-body"></div></section>'
    }
    $html += (Get-OrchUsageBenchmarksHtml)
    $html += (Get-OrchUsageUnityChecksHtml $View.unityChecks)
    if (-not $hasLedger) {
        $html += '<details class="card empty-ledger-group"><summary>Results ledger &amp; Checks (no ledger records at this state root)</summary><div class="stack" style="margin-top:10px">'
        $html += '<div class="table-scroll"><table id="results-table"></table></div><div id="checks-body"></div></div></details>'
    }
    $html += '</div></section>'
    $toolsRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
    $html += '<section class="panel" id="panel-tools" role="tabpanel" aria-labelledby="tab-tools" hidden><div class="stack">' + (Get-OrchUsageToolsHtml -RepositoryRoot $toolsRoot) + '</div></section>'
    $html += '</main>'
    $html += '<footer><span>Local state only</span><span>·</span><span>generated ' + (ConvertTo-OrchUsageHtmlText ((Get-Date).ToString('yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture))) + '</span><span>·</span><span>__BUILD_MS__ ms to build</span><button type="button" class="theme" id="theme" aria-label="Toggle color theme">theme</button></footer>'
    $promptModal = if (Test-Path function:Get-OrchTopBarPromptHtml) { Get-OrchTopBarPromptHtml } else { '' }
    $html += '</div>' + $promptModal + $logoFlags + '<script type="application/json" id="usage-data">__DATA__</script><script>' + $script:OrchUsagePageJs + '</script></body></html>'
    return $html
}

