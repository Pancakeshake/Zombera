# OrchUsagePageStyle.ps1 - the page's only stylesheet. No external font, image or URL.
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
html,body{margin:0;background:var(--bg);color:var(--ink);
  font:14px/1.45 system-ui,-apple-system,"Segoe UI",Roboto,Helvetica,Arial,sans-serif}
.wrap{max-width:1240px;margin:0 auto;padding:0 20px 48px}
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
.kpis{display:grid;grid-template-columns:repeat(4,1fr);gap:12px;margin:6px 0 16px}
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
table{width:100%;border-collapse:collapse;font-size:12.5px}
th,td{text-align:left;padding:7px 8px;border-top:1px solid var(--grid);vertical-align:top}
th{color:var(--muted);font-size:10px;letter-spacing:.08em;text-transform:uppercase;font-weight:700}
th.num,td.num{text-align:right;font-variant-numeric:tabular-nums}
tbody tr:hover{background:var(--soft)}
.table-scroll{overflow:auto;max-width:100%}
.table-view{margin-top:10px}
.table-view>summary{cursor:pointer;color:var(--muted);font-size:12px}
.metric{display:inline-flex;flex-direction:column;margin:0 20px 8px 0}
.metric b{font-size:20px}.metric span{color:var(--muted);font-size:11px;text-transform:uppercase;letter-spacing:.06em}
.quad{display:grid;grid-template-columns:repeat(4,1fr);gap:12px}
.dispatch{display:grid;gap:8px}
.dispatch textarea{width:100%;min-height:64px;resize:vertical;border:1px solid var(--border);
  border-radius:8px;background:var(--card);color:var(--ink);padding:8px;font:inherit}
.dispatch select{border:1px solid var(--border);border-radius:8px;background:var(--card);color:var(--ink);padding:7px;font:inherit}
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
$script:OrchUsagePageCss += (Get-OrchUsageIconCss)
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
'@
