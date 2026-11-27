# OrchUsagePageStyle.ps1 - the page's only stylesheet. No external font, image or URL.
. (Join-Path $PSScriptRoot 'OrchUsageCliHistoryUi.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageUx.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageRunningLive.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageBenchmarkCss.ps1')
if (-not (Test-Path function:Get-OrchUsageLogoDataUri)) {
    . (Join-Path $PSScriptRoot 'OrchUsagePageLogo.ps1')
}
$script:OrchUsagePageCss = @'
:root{
  color-scheme:light;
  --bg:#f4f4f0;--card:#fdfdfb;--ink:#11110f;--muted:#6d6c66;--border:#d9d8d1;
  --grid:#e6e5de;--accent:#2a6df4;--green:#1a7f37;--red:#c0392b;
  --blue:#2563eb;--amber:#a86b12;--bar:#ebeae4;--soft:#f5f4ef;
}
@media (prefers-color-scheme:dark){
  :root:where(:not([data-theme="light"])){
    color-scheme:dark;--bg:#111110;--card:#1b1b19;--ink:#f0efea;--muted:#a3a29b;
    --border:#34342f;--grid:#2b2b27;--accent:#6f9bff;--green:#57c46f;--red:#ff7b72;
    --blue:#7aa2ff;--amber:#e0a94a;--bar:#2b2b27;--soft:#232320;
  }
}
:root[data-theme="dark"]{
  color-scheme:dark;--bg:#111110;--card:#1b1b19;--ink:#f0efea;--muted:#a3a29b;
  --border:#34342f;--grid:#2b2b27;--accent:#6f9bff;--green:#57c46f;--red:#ff7b72;
  --blue:#7aa2ff;--amber:#e0a94a;--bar:#2b2b27;--soft:#232320;
}
*{box-sizing:border-box}
/* T21a: page-wide so [hidden] beats every author display rule, e.g. .chat-action-menu{display:flex}. */
[hidden]{display:none !important}
html,body{margin:0;background:var(--bg);color:var(--ink);
  font:14px/1.45 system-ui,-apple-system,"Segoe UI",Roboto,Helvetica,Arial,sans-serif}
.wrap{width:100%;margin:0 auto;padding:0 20px 48px}
header.top{display:flex;align-items:center;gap:10px;flex-wrap:wrap;padding:22px 0 14px}
h1{font-size:24px;letter-spacing:.06em;margin:0;font-weight:750}
.spacer{flex:1}
.local{color:var(--muted);font-size:12px;letter-spacing:.04em}
.btn{border:1px solid var(--border);background:var(--card);color:var(--ink);
  border-radius:8px;padding:7px 12px;font:inherit;font-size:12px;cursor:pointer}
.btn:hover{border-color:var(--accent)}
.pill{display:inline-flex;align-items:center;gap:5px;border:1px solid var(--border);
  border-radius:999px;padding:2px 10px;font-size:11px;font-weight:700;letter-spacing:.05em}
.pill.live{color:var(--green);border-color:var(--green)}
.pill.stale{color:var(--red);border-color:var(--red)}
.pill.test{color:var(--amber);border-color:var(--amber)}
.kpis{display:grid;grid-template-columns:repeat(auto-fit,minmax(220px,1fr));gap:12px;margin:6px 0 16px}
.card{background:var(--card);border:1px solid var(--border);border-radius:10px;padding:14px 16px}
.label{font-size:10px;letter-spacing:.11em;text-transform:uppercase;color:var(--muted);font-weight:700}
.big{font-size:34px;line-height:1.1;font-weight:750;margin:8px 0 2px;letter-spacing:-.02em}
.kpi .big{font-size:28px;overflow-wrap:anywhere}
.sub{color:var(--muted);font-size:12px}
.kpi .sub{margin-top:4px}
.kpi .split{color:var(--muted);font-size:12px;margin-top:6px}
.kpi .bar{height:6px;background:var(--bar);border-radius:99px;margin:10px 0 4px;overflow:hidden}
.kpi .bar span{display:block;height:100%;background:var(--accent);border-radius:99px}
.editor-line{font-size:12px;margin-top:6px;color:var(--ink)}
.editor-line .slot{color:var(--muted)}
.tabs{display:flex;gap:4px;flex-wrap:wrap;border-bottom:1px solid var(--border);margin:8px 0 18px}
.tabs [role=tab]{border:0;background:transparent;color:var(--muted);font:inherit;font-size:13px;
  padding:9px 12px;border-bottom:2px solid transparent;cursor:pointer}
.tabs [role=tab][aria-selected=true]{color:var(--ink);border-bottom-color:var(--accent);font-weight:650}
.tabs [role=tab]:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
.panel[hidden]{display:none}
.grid2{display:grid;grid-template-columns:minmax(0,1.55fr) minmax(0,1fr);gap:14px;align-items:start}
.stack{display:grid;gap:14px}
.card-head{display:flex;align-items:baseline;justify-content:space-between;gap:8px;
  font-size:11px;letter-spacing:.1em;text-transform:uppercase;color:var(--muted);font-weight:700;
  margin-bottom:10px}
.process-list{display:flex;flex-direction:column}
.prow{display:grid;grid-template-columns:minmax(0,1fr) auto auto;gap:10px;align-items:center;
  padding:9px 4px;border-top:1px solid var(--grid);cursor:pointer;text-align:left;
  background:transparent;border-left:0;border-right:0;border-bottom:0;color:inherit;font:inherit;width:100%}
.prow:first-child{border-top:0}
.prow:hover{background:var(--soft)}
.prow .t{min-width:0}
.prow .title{font-weight:600;overflow-wrap:anywhere}
.prow .meta{color:var(--muted);font-size:11.5px;overflow-wrap:anywhere}
.prow .epoch{font-variant-numeric:tabular-nums;color:var(--muted);font-size:12px;white-space:nowrap}
.status{display:inline-flex;align-items:center;gap:5px;border:1px solid var(--border);
  border-radius:999px;padding:1px 8px;font-size:11px;white-space:nowrap;font-weight:650}
.status .ico{font-size:10px}
.status.running{color:var(--green);border-color:var(--green)}
.status.waiting{color:var(--amber);border-color:var(--amber)}
.status.stopped{color:var(--red);border-color:var(--red)}
.status.completed{color:var(--blue);border-color:var(--blue)}
.status.failed{color:var(--red);border-color:var(--red)}
.detail{margin-top:10px;border:1px solid var(--border);border-radius:9px;padding:12px;background:var(--soft)}
.detail dl{display:grid;grid-template-columns:110px minmax(0,1fr);gap:5px 10px;margin:0 0 10px}
.detail dt{color:var(--muted);font-size:11px;text-transform:uppercase;letter-spacing:.06em}
.detail dd{margin:0;overflow-wrap:anywhere}
.detail .actions{display:flex;gap:8px}
.res-row{display:flex;justify-content:space-between;gap:12px;padding:7px 0;border-top:1px solid var(--grid);font-size:13px}
.res-row:first-of-type{border-top:0}
.res-row .k{color:var(--muted);font-size:12px}
.res-row b{font-variant-numeric:tabular-nums;text-align:right;overflow-wrap:anywhere}
.note{color:var(--muted);font-size:12px;margin:9px 0 0}
.chart{width:100%;height:auto;display:block}
.chart .gridline{stroke:var(--grid);stroke-width:1}
.chart .axis{stroke:var(--border);stroke-width:1}
.chart .tick{fill:var(--muted);font-size:11px;font-family:inherit}
.chart .hit{fill:transparent}
.chart .line{fill:none;stroke:var(--accent);stroke-width:2}
.chart .dot{fill:var(--accent)}
.chart-title{font-weight:650;margin:2px 0 6px}
.legend{display:flex;gap:14px;flex-wrap:wrap;color:var(--muted);font-size:12px;margin-top:6px}
.legend .key{display:inline-block;width:9px;height:9px;border-radius:2px;margin-right:5px}
.split-bar{display:grid;gap:8px;margin-top:4px}
.split-row .name{display:flex;justify-content:space-between;font-size:12px;color:var(--muted);margin-bottom:3px}
.split-row .track{height:10px;background:var(--bar);border-radius:99px;overflow:hidden}
.split-row .fill{height:100%;border-radius:99px;background:var(--accent)}
.split-row.ds .fill{background:var(--green)}
.split-row.ag .fill{background:#7cc4ff}
table{width:100%;border-collapse:collapse;font-size:12.5px}
th,td{text-align:left;padding:7px 8px;border-top:1px solid var(--grid);vertical-align:top}
th{color:var(--muted);font-size:10px;letter-spacing:.08em;text-transform:uppercase;font-weight:700}
th button.sort{background:transparent;border:0;color:inherit;font:inherit;letter-spacing:inherit;text-transform:inherit;padding:0;cursor:pointer;display:inline-flex;align-items:center;gap:4px}
th button.sort:hover{color:var(--ink)}
th[aria-sort="ascending"] button.sort::after{content:"\25B2";font-size:8px;color:var(--accent)}
th[aria-sort="descending"] button.sort::after{content:"\25BC";font-size:8px;color:var(--accent)}
th.num,td.num{text-align:right;font-variant-numeric:tabular-nums}
.table-pager{display:flex;align-items:center;gap:8px;flex-wrap:wrap;padding:8px 2px 2px}
.fleet-counts{display:flex;flex-wrap:wrap;gap:8px;margin-bottom:10px}
.fleet-count{display:inline-flex;align-items:baseline;gap:6px;padding:5px 10px;border:1px solid var(--grid);border-radius:8px;background:var(--soft);font-size:12px;color:var(--muted)}
.fleet-count b{color:var(--ink);font-size:13.5px;font-variant-numeric:tabular-nums}
.empty-ledger-group>summary{cursor:pointer;color:var(--muted);font-size:12px;font-weight:600}
tbody tr:hover{background:var(--soft)}
.table-scroll{overflow:auto;max-width:100%}
.table-view{margin-top:10px}
.table-view>summary{cursor:pointer;color:var(--muted);font-size:12px}
.metric{display:inline-flex;flex-direction:column;margin:0 20px 8px 0}
.metric b{font-size:20px}.metric span{color:var(--muted);font-size:11px;text-transform:uppercase;letter-spacing:.06em}
.quad{display:grid;grid-template-columns:repeat(auto-fit,minmax(200px,1fr));gap:12px}
.dispatch{display:grid;gap:8px}
.dispatch textarea{width:100%;min-height:64px;resize:vertical;border:1px solid var(--border);
  border-radius:8px;background:var(--card);color:var(--ink);padding:8px;font:inherit}
.dispatch select{border:1px solid var(--border);border-radius:8px;background:var(--card);color:var(--ink);padding:7px;font:inherit}
.appearance{display:grid;grid-template-columns:minmax(0,1fr) minmax(130px,220px);gap:12px;align-items:center}
.appearance select{border:1px solid var(--border);border-radius:8px;background:var(--card);color:var(--ink);padding:7px;font:inherit}
.dispatch .row{display:flex;gap:8px;align-items:center;flex-wrap:wrap}
.copied{color:var(--green);font-size:12px;min-height:17px}
footer{color:var(--muted);font-size:11.5px;display:flex;gap:10px;align-items:center;flex-wrap:wrap;
  border-top:1px solid var(--border);margin-top:22px;padding-top:12px}
footer .theme{margin-left:auto;border:1px solid var(--border);background:transparent;color:var(--muted);
  border-radius:7px;padding:4px 8px;font:inherit;font-size:11px;cursor:pointer}
.empty{color:var(--muted);padding:8px 0}
.bad{color:var(--red)}
@media (max-width:900px){.kpis{grid-template-columns:repeat(2,1fr)}}
@media (max-width:800px){.grid2{grid-template-columns:1fr}.quad{grid-template-columns:repeat(2,1fr)}}
@media (max-width:560px){.kpis,.quad{grid-template-columns:1fr}h1{font-size:21px}}
'@

# Icons are embedded once here, never per row. A missing asset simply drops its class.
# Provider logos come from Get-OrchUsageLogoDataUri; each existing rule is replaced, not duplicated.
$iconCss = Get-OrchUsageIconCss
foreach ($provider in @('claude', 'deepseek')) {
    $uri = Get-OrchUsageLogoDataUri ($provider + '-logo-64')
    if ([string]::IsNullOrWhiteSpace($uri)) { continue }
    $iconCss = [regex]::Replace($iconCss, '(?m)^\.ico-' + $provider + '\{background-image:url\(data:image/png;base64,[^\r\n]*\)\}\r?\n?', '')
    $iconCss += '.ico-' + $provider + '{background-image:url(' + $uri + ')}' + "`n"
}
$script:OrchUsagePageCss += $iconCss
$script:OrchUsagePageCss += @'
.cli-list{display:flex;flex-direction:column}
.cli-row{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:10px;align-items:center;padding:8px 4px;border-top:1px solid var(--grid)}
.cli-row:first-child{border-top:0}
.cli-main{min-width:0}
.cli-cmd{font-weight:600;overflow-wrap:anywhere}
.cli-meta{color:var(--muted);font-size:11.5px;overflow-wrap:anywhere}
.cli-time{display:flex;gap:6px;align-items:center;flex-wrap:wrap;justify-content:flex-end;font-variant-numeric:tabular-nums}
.cli-finished,.cli-elapsed{font-weight:700;font-variant-numeric:tabular-nums}
.pill.over{color:var(--amber);border-color:var(--amber)}
.pill.over.red{color:var(--red);border-color:var(--red);background:transparent}
.pill.running{color:var(--green);border-color:var(--green)}
.suggest{color:var(--muted);font-size:11px;white-space:nowrap}
.prow .pills{display:flex;gap:6px;flex-wrap:wrap;justify-content:flex-end;align-items:center}
.cli-filters{display:flex;gap:6px;flex-wrap:wrap;margin:0 0 8px}
.cli-filters .btn[aria-pressed=true]{border-color:var(--accent);color:var(--accent)}
.cli-filter{font-size:11px;padding:4px 9px}
#slowest-card .note,#cli-tool-card .note{margin-top:8px}
.hold-state{font-size:11px;letter-spacing:.04em;color:var(--muted);border:1px solid var(--border);
  border-radius:999px;padding:3px 9px}
.serve-note{color:var(--amber);font-size:11.5px;flex-basis:100%}
.btn[disabled]{opacity:.45;cursor:not-allowed}
.btn.secondary{color:var(--muted)}
.action-bar{display:grid;grid-template-columns:auto minmax(0,1fr);gap:10px;align-items:start;
  border:1px solid var(--border);border-radius:9px;background:var(--card);padding:8px 12px;margin:0 0 14px}
.action-reply{margin:0;font:11.5px/1.45 Consolas,"Cascadia Mono",monospace;white-space:pre-wrap;
  overflow-wrap:anywhere;max-height:180px;overflow:auto;color:var(--ink)}
.brand-icon{width:32px;height:32px;display:block;flex:none}
@media (max-width:560px){.brand-icon{width:26px;height:26px}}
'@

# T13c Chat view styles (loaded after the page base so its tokens and layout win).
if (Test-Path function:Get-OrchUsageChatCss) {
    $script:OrchUsagePageCss += "`r`n" + (Get-OrchUsageChatCss)
}
if (Test-Path function:Get-OrchUsageDispatchCss) {
    $script:OrchUsagePageCss += "`r`n" + (Get-OrchUsageDispatchCss)
}

# Unfinished (run ended): read-only history under the running list, collapsed by default.
$script:OrchUsagePageCss += @'
.unfinished{margin-top:10px;border-top:1px solid var(--grid);padding-top:8px}
.unfinished>summary{cursor:pointer;color:var(--muted);font-size:12px;font-weight:650;letter-spacing:.02em}
.unfinished-row{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:10px;align-items:center;padding:7px 4px;border-top:1px solid var(--grid)}
.unfinished-row:first-child{border-top:0}
.unfinished .u-cmd{font-weight:600;overflow-wrap:anywhere}
.unfinished .unfinished-meta{color:var(--muted);font-size:11.5px;overflow-wrap:anywhere}
.unfinished .rule{color:var(--amber);font-size:11px;font-weight:650;white-space:nowrap}
'@
if (Test-Path function:Get-OrchUsageCliHistoryCss) {
    $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchUsageCliHistoryCss)
}
$script:OrchUsagePageCss += @'
.tools-panel{padding:16px;border:1px solid var(--border);border-radius:12px;background:var(--card)}
.tools-panel h2{margin:0 0 8px;font-size:17px}
.tools-panel h3{margin:14px 0 6px;font-size:12px;color:var(--muted);text-transform:uppercase;letter-spacing:.06em}
.tools-guidance,.tools-notice,.tools-gateway{color:var(--muted);font-size:12px}
.tools-list{display:grid;gap:6px;list-style:none;padding:0;margin:0}
.tools-list li{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:4px 12px;padding:8px;border-top:1px solid var(--grid)}
.tools-list small{grid-column:1/-1;color:var(--muted)}
'@
$script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchUsageUxCss)
$script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchUsageRunningCss)
$script:OrchUsagePageCss += @'
.usage-plan .card-head{margin-bottom:12px}
.plan-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(300px,1fr));gap:12px}
.plan-card{display:grid;gap:10px;min-width:0}
.plan-head{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap}
.plan-title{display:flex;align-items:center;gap:8px;min-width:0}
.plan-title h2{margin:0;font-size:17px;letter-spacing:.02em;font-weight:700}
.plan-title .provider-mark{width:22px;height:22px}
.plan-stats{display:grid;grid-template-columns:minmax(0,1fr) minmax(0,1fr);gap:10px}
.plan-stat{border:1px solid var(--grid);border-radius:9px;padding:10px 12px;background:var(--soft);min-width:0}
.plan-number{display:block;font-size:34px;line-height:1.05;font-weight:750;letter-spacing:-.02em;font-variant-numeric:tabular-nums;overflow-wrap:anywhere}
.plan-word{display:block;color:var(--muted);font-size:12px;letter-spacing:.04em}
.plan-card[data-known="false"] .plan-number{color:var(--muted)}
.plan-meter{height:10px;background:var(--bar);border-radius:99px;overflow:hidden}
.plan-meter span{display:block;height:100%;background:var(--accent);border-radius:99px}
.plan-meter.agy-cache span{background:#7cc4ff}
.agy-meters{display:flex;flex-direction:column;gap:6px}
.agy-meter-row{display:flex;flex-direction:column;gap:3px;font-size:11.5px;color:var(--muted)}
.agy-sync-row{display:flex;gap:6px;align-items:center;flex-wrap:wrap;padding-top:6px;border-top:1px solid var(--grid)}
.agy-sync-row input{width:92px;border:1px solid var(--border);border-radius:7px;background:var(--soft);color:var(--ink);padding:4px 7px;font:inherit;font-size:12px}
.plan-card[data-quota-level="warn"] .plan-meter span{background:var(--amber)}
.plan-card[data-quota-level="warn"] .plan-stat:last-child .plan-number{color:var(--amber)}
.plan-card[data-quota-level="crit"] .plan-meter span{background:var(--red)}
.plan-card[data-quota-level="crit"] .plan-stat:last-child .plan-number{color:var(--red)}
.plan-card[data-quota-level="crit"]{border-color:color-mix(in srgb,var(--border) 45%,var(--red) 55%)}
.plan-state.fresh{color:var(--green);border-color:var(--green)}
.plan-state.last-known{color:var(--amber);border-color:var(--amber)}
.plan-state.unknown{color:var(--muted)}
.plan-meta{display:grid;grid-template-columns:repeat(auto-fit,minmax(150px,1fr));gap:6px 14px;margin:0}
.plan-meta div{min-width:0}
.plan-meta dt{color:var(--muted);font-size:10px;letter-spacing:.08em;text-transform:uppercase;font-weight:700}
.plan-meta dd{margin:1px 0 0;font-size:12.5px;overflow-wrap:anywhere}
.plan-note{margin:0;color:var(--muted);font-size:12px}
.plan-card .note{margin-top:0}
.usage-lower{display:grid;grid-template-columns:minmax(0,1.8fr) minmax(260px,1fr);gap:14px;align-items:start}
.usage-tokens .card-head{margin-bottom:6px}
.token-table th,.token-table td{padding:8px 10px}
.token-table tbody th{font-weight:600;white-space:nowrap}
.token-provider{display:inline-flex;align-items:center;gap:7px}
.token-provider .provider-mark{width:16px;height:16px}
.usage-charts{display:grid;grid-template-columns:repeat(auto-fit,minmax(300px,1fr));gap:12px}
.usage-chart-card{min-width:0}
.usage-chart-card .chart{width:100%;height:200px}
.usage-chart-card .legend{margin-top:4px}
.usage-chart-card .table-view{margin-top:6px}
@media (max-width:1000px){.usage-lower{grid-template-columns:1fr}}
@media (max-width:560px){.plan-number{font-size:30px}.plan-meta{grid-template-columns:1fr}}
'@
$script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchUsageBenchmarkCss)
if (-not (Test-Path function:Get-OrchControlSeedsCss)) { . (Join-Path $PSScriptRoot 'OrchControlSeedsHtml.ps1') }
if (-not (Test-Path function:Get-OrchControlSimsCss)) { . (Join-Path $PSScriptRoot 'OrchControlSimsHtml.ps1') }
if (-not (Test-Path function:Get-OrchControlDiagCss)) { . (Join-Path $PSScriptRoot 'OrchControlDiagHtml.ps1') }
if (Test-Path function:Get-OrchControlSeedsCss) { $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchControlSeedsCss) }
if (Test-Path function:Get-OrchControlSimsCss) { $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchControlSimsCss) }
if (Test-Path function:Get-OrchControlDiagCss) { $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchControlDiagCss) }
if (-not (Test-Path function:Get-OrchPlaygroundCss)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundCss.ps1') }
if (Test-Path function:Get-OrchPlaygroundCss) { $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchPlaygroundCss) }
if (-not (Test-Path function:Get-OrchPlaygroundCyclesCss)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundCyclesCss.ps1') }
if (Test-Path function:Get-OrchPlaygroundCyclesCss) { $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchPlaygroundCyclesCss) }
if (-not (Test-Path function:Get-OrchTopBarNavCss)) { . (Join-Path $PSScriptRoot 'OrchTopBarNav.ps1') }
if (Test-Path function:Get-OrchTopBarNavCss) { $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchTopBarNavCss) }
if (-not (Test-Path function:Get-OrchTopBarPromptCss)) { . (Join-Path $PSScriptRoot 'OrchTopBarPromptHtml.ps1') }
if (Test-Path function:Get-OrchTopBarPromptCss) { $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchTopBarPromptCss) }
if (-not (Test-Path function:Get-OrchPlaygroundAnnotatorCss)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundAnnotatorHtml.ps1') }
if (Test-Path function:Get-OrchPlaygroundAnnotatorCss) { $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchPlaygroundAnnotatorCss) }
if (-not (Test-Path function:Get-OrchPlaygroundNotesCss)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundNotesHtml.ps1') }
if (Test-Path function:Get-OrchPlaygroundNotesCss) { $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchPlaygroundNotesCss) }
if (-not (Test-Path function:Get-OrchPlaygroundPrototypeCss)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundPrototypeHtml.ps1') }
if (Test-Path function:Get-OrchPlaygroundPrototypeCss) { $script:OrchUsagePageCss += [Environment]::NewLine + (Get-OrchPlaygroundPrototypeCss) }
