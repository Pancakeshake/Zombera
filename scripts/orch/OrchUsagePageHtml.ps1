# OrchUsagePageHtml.ps1 - server-rendered page shell, KPI tiles and resources card.
if (-not (Test-Path function:Get-OrchUsageTokenReloadScript)) { . (Join-Path $PSScriptRoot 'OrchUsagePageTokenReload.ps1') }
. (Join-Path $PSScriptRoot 'OrchUsageRunningTab.ps1')

function ConvertTo-OrchUsageHtmlText {
    param($Value)
    if ($null -eq $Value) { return '' }
    return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
}

function Get-OrchUsageKpiHtml {
    param($View)
    $spend = $View.spend
    $spendMain = $spend.costText
    if (@($spend.missing).Count -gt 0) { $spendMain = 'prices missing (' + (@($spend.missing) -join ', ') + ')' }
    $spendSub = $(if ($spend.budgetSet) { 'of ' + (Format-OrchUsageSpend ([double]$spend.budgetUsd)) + ' daily budget · ' + $spend.pct.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + '%' } else { 'no daily budget set' })
    $bar = ''
    if ($spend.budgetSet) { $bar = '<div class="bar" id="spend-bar"><span style="width:' + $spend.pct.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + '%"></span></div>' }
    $tok = $View.tokens
    $agents = $View.agents
    $health = $View.testHealth
    $healthMain = 'n/a'
    $healthSub = 'n/a: no results ledger'
    if ($health.available) { $healthMain = [string]$health.passed + ' / ' + [string]$health.total; $healthSub = [string]$health.failures + ' failures · ' + [string]$health.label + ' · last 24 h' }
    $html = '<section class="kpis">'
    $html += '<article class="card kpi" id="tile-spend"><div class="label">AI SPEND · TODAY</div><div class="big">' + (ConvertTo-OrchUsageHtmlText $spendMain) + '</div><div class="sub">' + (ConvertTo-OrchUsageHtmlText $spendSub) + '</div>' + $bar + '</article>'
    $html += '<article class="card kpi" id="tile-tokens"><div class="label">TOKENS · TODAY</div><div class="big">' + (Format-OrchUsageNumber $tok.total) + '</div><div class="sub">' + (Format-OrchUsageNumber $tok.messages) + ' messages / steps</div><div class="split">↓ ' + (Format-OrchUsageNumber $tok.input) + ' input · ↑ ' + (Format-OrchUsageNumber $tok.output) + ' output</div></article>'
    $html += '<article class="card kpi" id="tile-agents"><div class="label">ACTIVE AGENTS</div><div class="big">' + [string]$agents.working + ' / ' + [string]$agents.knownToday + '</div><div class="sub">' + [string]$agents.working + ' working · ' + [string]$agents.waiting + ' waiting</div><div class="editor-line"><span class="slot">editor: ' + $agents.editorSlots + '</span> · ' + (ConvertTo-OrchUsageHtmlText $agents.editorText) + '</div></article>'
    $html += '<article class="card kpi" id="tile-health"><div class="label">TEST HEALTH</div><div class="big">' + (ConvertTo-OrchUsageHtmlText $healthMain) + '</div><div class="sub">' + (ConvertTo-OrchUsageHtmlText $healthSub) + '</div></article>'
    $mailTotal = $(if ($null -ne $View.mail) { [int]$View.mail.totalWaiting } else { 0 })
    $mailOrch = $(if ($null -ne $View.mail) { [int]$View.mail.orchestratorWaiting } else { 0 })
    $html += '<article class="card kpi" id="tile-mail"><div class="label">MAIL WAITING</div><div class="big">' + [string]$mailTotal + '</div><div class="sub">' + [string]$mailOrch + ' for orchestrator</div></article>'
    $overCount = 0; $worst = 0.0
    if ($null -ne $View.cli -and $null -ne $View.cli.over) {
        $overCount = [int]$View.cli.over.count
        $worst = [double]$View.cli.over.worstRatio
    }
    $overSub = 'worst ' + $worst.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'x · suggestions only'
    $html += '<article class="card kpi" id="tile-over"><div class="label">OVER SUGGESTION · 24 H</div><div class="big">' + [string]$overCount + '</div><div class="sub">' + (ConvertTo-OrchUsageHtmlText $overSub) + '</div></article>'
    $html += '</section>'
    return $html
}

function Get-OrchUsageResourcesHtml {
    param($Resources)
    $rows = @(
        @('CPU', $Resources.cpuText), @('RAM used / total', $Resources.ramText),
        @('GPU', $Resources.gpuText), @('VRAM', $Resources.vramText),
        @('Editor slot', $Resources.editorSlots + ' · ' + $Resources.editorText),
        @('Blender processes', $Resources.blenderText), @('Free on A:', $Resources.freeAText)
    )
    $html = '<section class="card" id="resources-card"><div class="card-head"><span>System resources</span><span>' + [string]$Resources.sampleMs + ' ms</span></div>'
    foreach ($r in $rows) {
        $label = ConvertTo-OrchUsageHtmlText $r[0]
        if ([string]$r[0] -eq 'Blender processes') {
            $label = (Get-OrchUsageIconSpans @(Get-OrchRowIcons '' 'blender' $false)) + $label
        }
        $html += '<div class="res-row"><span class="k">' + $label + '</span><b>' + (ConvertTo-OrchUsageHtmlText $r[1]) + '</b></div>'
    }
    $html += '<p class="note">One read-only sample per page write. GPU: ' + (ConvertTo-OrchUsageHtmlText $Resources.nvidiaNote) + '.</p></section>'
    return $html
}

function Get-OrchUsagePageBody {
    param($View)
    $css = $script:OrchUsagePageCss
    $testPill = ''
    if ($View.testData) { $testPill = '<span class="pill test" id="test-pill">TEST DATA</span>' }
    $runningTab = Get-OrchUsageRunningTab $View.processes
    $html = '<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">'
    $html += '<title>ORCH / LAB</title><style>' + $css + '</style></head><body>'
    if (Test-Path function:Get-OrchUsageTokenReloadScript) { $html += '<script>' + (Get-OrchUsageTokenReloadScript) + '</script>' }
    $html += '<div class="wrap">'
    $holdNames = @($View.holds | ForEach-Object { [string]$_.name })
    $holdText = $(if ($holdNames.Count -gt 0) { 'paused · ' + ($holdNames -join ', ') } else { 'running · no holds' })
    $html += '<header class="top"><h1>ORCH / LAB</h1><span class="pill live" id="live-pill">LIVE</span>' + $testPill
    $html += '<span class="hold-state" id="hold-state">' + (ConvertTo-OrchUsageHtmlText $holdText) + '</span>'
    $html += '<div class="spacer"></div><span class="local" id="local-clock">LOCAL · ' + $View.localNow + '</span>'
    $html += '<button type="button" class="btn" id="pause-btn" title="stops new runs; running ones finish" disabled>Pause all</button>'
    $html += '<button type="button" class="btn" id="resume-btn" title="lifts only holds set from this dashboard" disabled>Resume</button>'
    $html += '<button type="button" class="btn" id="refresh-btn">Refresh</button>'
    $html += '<span class="serve-note" id="serve-note">start orch serve to enable actions</span></header>'
    $html += '<div class="action-bar"><span class="label">last action</span><pre id="action-reply" class="action-reply" aria-live="polite">(none)</pre></div>'
    $html += '<main>' + (Get-OrchUsageKpiHtml $View)
    $html += '<div class="tabs" role="tablist" aria-label="Sections">'
    $tabs = @(@('overview', 'Overview'), @('running', ('Running (' + $runningTab.Count + ')')), @('agents', 'Agents'), @('jobs', 'Jobs &amp; CLI'), @('usage', 'Usage &amp; Cost'), @('testing', 'Testing'))
    foreach ($t in $tabs) {
        $sel = $(if ($t[0] -eq 'overview') { 'true' } else { 'false' })
        $tab = $(if ($t[0] -eq 'overview') { '0' } else { '-1' })
        $html += '<button type="button" role="tab" id="tab-' + $t[0] + '" data-tab="' + $t[0] + '" aria-controls="panel-' + $t[0] + '" aria-selected="' + $sel + '" tabindex="' + $tab + '">' + $t[1] + '</button>'
    }
    $html += '</div>'
    $html += '<section class="panel" id="panel-overview" role="tabpanel" aria-labelledby="tab-overview"><div class="grid2"><div class="stack">'
    $html += '<section class="card"><div class="card-head"><span>Running processes</span><span>running first · ended last 12 h</span></div><div id="process-list" class="process-list"></div><div id="process-detail" class="detail" hidden></div><p class="note">Click a row for id, owner, path, last event and summary.</p></section>'
    $html += (Get-OrchUsageSlowestHtml $View.cli)
    $html += '<section class="card"><div class="card-head"><span>Agent activity · last 12 hours</span></div><div id="activity-chart"></div></section>'
    $html += '<section class="card"><div class="card-head"><span>Quick dispatch</span><span id="inbox-line">dispatch inbox: ' + [string][int]$View.dispatch.inboxNew + ' new</span></div><div class="dispatch"><textarea id="dispatch-text" placeholder="What should the agent do?"></textarea><div class="row"><select id="dispatch-agent"><option value="deepseek">DeepSeek</option><option value="claude">Claude</option></select><button type="button" class="btn" id="dispatch-send" title="queued for GrandPlan; nothing starts here" disabled>Dispatch task</button><button type="button" class="btn secondary" id="dispatch-copy">Copy for GrandPlan</button></div><div class="copied" id="dispatch-note"></div><p class="note">A dispatch is queued for GrandPlan as data; nothing starts from this page.</p></div></section>'
    $html += '</div><div class="stack">' + (Get-OrchUsageFleetHtml $View.fleet) + (Get-OrchUsageResourcesHtml $View.resources)
    $html += '<section class="card"><div class="card-head"><span>Token consumption · provider split</span></div><div id="token-split"></div></section>'
    $html += '</div></div></section>'
    $html += '<section class="panel" id="panel-running" role="tabpanel" aria-labelledby="tab-running" hidden><div class="stack">'
    $html += '<section class="card"><div class="card-head"><span>Running now</span><span>live timer</span></div>' + $runningTab.Html + '<p class="note">Ended work stays in Overview; this list only shows what is running now.</p></section>'
    $html += '</div></section>'
    $html += '<section class="panel" id="panel-agents" role="tabpanel" aria-labelledby="tab-agents" hidden><div class="stack">'
    $html += '<section class="card"><div class="card-head"><span>Top chats by tokens</span></div><div class="table-scroll"><table id="sessions-table"></table></div></section>'
    $html += '<section class="card"><div class="card-head"><span>DeepSeek runs</span></div><div id="run-metrics"></div><div class="table-scroll"><table id="runs-table"></table></div></section>'
    $html += '</div></section>'
    $html += '<section class="panel" id="panel-jobs" role="tabpanel" aria-labelledby="tab-jobs" hidden><div class="stack">'
    $html += '<section class="card"><div class="card-head"><span>Editor queue</span></div><div class="table-scroll"><table id="queue-table"></table></div></section>'
    $html += '<section class="card"><div class="card-head"><span>Last 50 unity.call events</span></div><div class="table-scroll"><table id="calls-table"></table></div></section>'
    $html += (Get-OrchUsageCliTablesHtml $View.cli)
    $html += '<section class="card"><div class="card-head"><span>Open decisions</span></div><div id="decisions-body"></div></section>'
    $html += '<section class="card"><div class="card-head"><span>Holds</span></div><div id="holds-body"></div></section>'
    $html += '</div></section>'
    $html += '<section class="panel" id="panel-usage" role="tabpanel" aria-labelledby="tab-usage" hidden><div class="stack">'
    $html += '<div class="quad" id="usage-tiles"></div><section class="card"><div id="chart-claude"></div></section><section class="card"><div id="chart-deepseek"></div></section>'
    $html += '</div></section>'
    $html += '<section class="panel" id="panel-testing" role="tabpanel" aria-labelledby="tab-testing" hidden><div class="stack">'
    $html += '<section class="card"><div class="card-head"><span>Results ledger · last 7 days</span></div><div class="table-scroll"><table id="results-table"></table></div></section>'
    $html += '<section class="card"><div class="card-head"><span>Checks</span></div><div id="checks-body"></div></section>'
    $html += '</div></section></main>'
    $html += '<footer><span>Local state only</span><span>·</span><span>generated ' + (ConvertTo-OrchUsageHtmlText ((Get-Date).ToString('yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture))) + '</span><span>·</span><span>__BUILD_MS__ ms to build</span><button type="button" class="theme" id="theme">theme</button></footer>'
    $html += '</div><script type="application/json" id="usage-data">__DATA__</script><script>' + $script:OrchUsagePageJs + '</script></body></html>'
    return $html
}

