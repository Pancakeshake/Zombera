# OrchPlaygroundCss.ps1 - Styling for the Chat Workflow Playground Controller:
# full-height workspace (Transcript hidden), Systems & Jobs rail, subtle current-step
# and stalled arrow/node animations, Live Capture filmstrip, Codex reticle, Right
# Workflow Controller drawer with inline feed, docked Command Bar, and Activity bar.
# Dark-first with light theme support; zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundCss {
@'
/* Chat Workflow Playground Controller (replaces Transcript UI) */
.pg-workspace{--pg-bg:#0c0e14;--pg-panel:#131620;--pg-card:#171b26;--pg-card-hi:#1d2230;--pg-border:#2a3040;
  --pg-ink:#eef1f8;--pg-muted:#949db2;--pg-dot:rgba(148,163,184,.16);--pg-purple:#a78bfa;--pg-green:#34d399;
  --pg-amber:#f59e0b;--pg-red:#f87171;--pg-blue:#60a5fa;
  display:flex;flex-direction:column;border:1px solid var(--pg-border);border-radius:12px;overflow:hidden;
  background:var(--pg-bg);color:var(--pg-ink);margin-bottom:0;width:100%}
:root[data-theme="light"] .pg-workspace{--pg-bg:#f2f4f8;--pg-panel:#ffffff;--pg-card:#ffffff;--pg-card-hi:#f7f8fc;
  --pg-border:#d5dbe6;--pg-ink:#141824;--pg-muted:#5c6478;--pg-dot:rgba(71,85,105,.18);
  --pg-purple:#6d28d9;--pg-green:#059669;--pg-amber:#b45309;--pg-red:#dc2626;--pg-blue:#2563eb}
body.tab-chat #panel-chat{flex-direction:column}
body.tab-chat #panel-chat .pg-workspace{flex:1;min-height:0;width:100%}
body.tab-chat #panel-chat .pg-shell{flex:1;min-height:0;height:auto}
#panel-chat #chat-view{display:none!important}
.pg-node.pg-dim{opacity:.26}
.pg-mark{flex:none;display:inline-block;vertical-align:middle}
.pg-mark-claude{color:#f59e0b}.pg-mark-unity{color:#e2e8f0}.pg-mark-blender{color:#fb923c}
.pg-mark-codex{color:#a78bfa}.pg-mark-deepseek{color:#60a5fa}.pg-mark-antigravity{color:#7cc4ff}
:root[data-theme="light"] .pg-mark-unity{color:#334155}

/* Top Workflow Controller Bar */
.pg-topbar{display:flex;align-items:center;gap:10px;flex-wrap:wrap;padding:7px 14px;
  background:var(--pg-panel);border-bottom:1px solid var(--pg-border);min-height:46px}
.pg-brand{display:inline-flex;align-items:center;gap:8px;font-weight:700;font-size:14px;letter-spacing:.01em;white-space:nowrap}
.pg-brand-mark{display:inline-flex;align-items:center;justify-content:center;width:26px;height:26px;border-radius:8px;
  background:rgba(167,139,250,.16);color:var(--pg-purple)}
.pg-wf-pill{display:inline-flex;align-items:center;gap:6px;padding:4px 10px;border-radius:8px;
  border-bottom:2px solid var(--pg-purple);background:rgba(167,139,250,.1);color:var(--pg-ink);
  font-size:12px;font-weight:650;white-space:nowrap}
.pg-wf-pill .pg-ico{color:var(--pg-purple);font-size:11px}
.pg-filters{display:inline-flex;align-items:center;gap:5px;flex-wrap:wrap;margin-left:auto}
.pg-chip{display:inline-flex;align-items:center;gap:5px;border:1px solid var(--pg-border);border-radius:999px;
  background:var(--pg-card);color:var(--pg-muted);font:inherit;font-size:11px;font-weight:600;
  padding:3px 9px;cursor:pointer;transition:border-color .12s,color .12s,background .12s}
.pg-chip b{font-variant-numeric:tabular-nums;color:var(--pg-ink)}
.pg-chip:hover{border-color:var(--pg-purple);color:var(--pg-ink)}
.pg-chip[aria-pressed="true"]{border-color:var(--pg-purple);background:rgba(167,139,250,.16);color:var(--pg-ink)}
.pg-chip.running[aria-pressed="true"],.pg-chip.running b{color:var(--pg-green)}
.pg-chip.stalled[aria-pressed="true"],.pg-chip.stalled b{color:var(--pg-red)}
.pg-chip.decision[aria-pressed="true"],.pg-chip.decision b{color:var(--pg-amber)}
.pg-top-ctrl{display:inline-flex;align-items:center;gap:6px}
.pg-ctrl-btn{border:1px solid var(--pg-border);border-radius:8px;background:var(--pg-card);color:var(--pg-ink);
  padding:4px 9px;font:inherit;font-size:11.5px;font-weight:600;cursor:pointer;white-space:nowrap}
.pg-ctrl-btn:hover:not(:disabled){border-color:var(--pg-purple)}
.pg-ctrl-btn.paused{border-color:var(--pg-amber);color:var(--pg-amber);background:rgba(245,158,11,.12)}
.pg-ctrl-btn:disabled{opacity:.45;cursor:not-allowed}
.pg-live-pill{display:inline-flex;align-items:center;gap:6px;border:1px solid rgba(52,211,153,.4);border-radius:999px;
  background:rgba(52,211,153,.1);color:var(--pg-green);font-size:11.5px;font-weight:700;padding:3px 10px;white-space:nowrap}
.pg-live-pill:not(.on){border-color:var(--pg-border);background:var(--pg-card);color:var(--pg-muted)}
.pg-live-dot{width:7px;height:7px;border-radius:50%;background:currentColor}
.pg-live-pill.on .pg-live-dot{box-shadow:0 0 8px var(--pg-green)}

/* Main Body Grid */
.pg-shell{display:flex;flex-direction:column;height:clamp(600px,calc(100vh - 190px),920px);min-height:0}
.pg-body{flex:1;display:flex;min-height:0;overflow:hidden;position:relative}

/* Left Systems & Jobs Rail */
.pg-rail{width:292px;flex:none;display:flex;flex-direction:column;min-height:0;background:var(--pg-panel);
  border-right:1px solid var(--pg-border)}
.pg-rail-head,.pg-rail-subhead{flex:none;display:flex;align-items:center;justify-content:space-between;gap:8px;
  padding:10px 12px 6px;font-size:10px;letter-spacing:.08em;text-transform:uppercase;color:var(--pg-muted);font-weight:700;line-height:1.25}
.pg-rail-count{font-variant-numeric:tabular-nums;color:var(--pg-ink)}
.pg-rail-search{margin:0 10px 8px;border:1px solid var(--pg-border);border-radius:8px;background:var(--pg-card);
  color:var(--pg-ink);padding:6px 9px;font:inherit;font-size:12px}
.pg-systems{flex:0 0 auto;max-height:42%;overflow:auto;padding:0 8px 6px;border-bottom:1px solid var(--pg-border);
  display:flex;flex-direction:column;gap:3px}
.pg-sys-btn{display:flex;flex-direction:column;gap:4px;width:100%;text-align:left;border:1px solid transparent;
  border-radius:9px;background:transparent;color:var(--pg-ink);padding:7px 9px;cursor:pointer;font:inherit}
.pg-sys-btn:hover{background:var(--pg-card)}
.pg-sys-btn[aria-current="true"]{background:var(--pg-card-hi);border-color:var(--pg-purple);
  box-shadow:inset 3px 0 0 var(--pg-purple)}
.pg-sys-row{display:flex;align-items:center;gap:7px;min-width:0}
.pg-sys-name{font-size:12.5px;font-weight:650;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;flex:1}
.pg-sys-badges{display:flex;gap:5px;flex-wrap:wrap;font-size:10px;color:var(--pg-muted);font-variant-numeric:tabular-nums}
.pg-badge{display:inline-flex;align-items:center;gap:3px;padding:1px 6px;border-radius:999px;border:1px solid var(--pg-border);background:var(--pg-bg)}
.pg-badge.run{color:var(--pg-green);border-color:rgba(52,211,153,.4)}
.pg-badge.stall{color:var(--pg-red);border-color:rgba(248,113,113,.45)}
.pg-badge.dec{color:var(--pg-amber);border-color:rgba(245,158,11,.45)}
.pg-badge.cap{color:var(--pg-purple);border-color:rgba(167,139,250,.4)}

/* Selected System Highlights + Job Picker */
.pg-sys-detail{flex:1;min-height:0;display:flex;flex-direction:column;overflow:hidden}
.pg-hl-strip{display:flex;gap:6px;overflow-x:auto;padding:2px 10px 8px;flex:none;scrollbar-width:thin}
.pg-hl-strip:empty{display:none}
.pg-hl-thumb{flex:none;width:72px;height:46px;border-radius:6px;overflow:hidden;border:1.5px solid var(--pg-border);
  background:var(--pg-bg);padding:0;cursor:pointer;position:relative}
.pg-hl-thumb img{width:72px;height:46px;object-fit:cover;display:block}
.pg-hl-thumb[aria-pressed="true"],.pg-hl-thumb:hover{border-color:var(--pg-green)}
.pg-jobs-list{flex:1;overflow:auto;padding:0 8px 10px;display:flex;flex-direction:column;gap:4px}
.pg-job-btn{display:flex;flex-direction:column;gap:3px;width:100%;text-align:left;border:1px solid var(--pg-border);
  border-radius:8px;background:var(--pg-card);color:var(--pg-ink);padding:7px 9px;cursor:pointer;font:inherit}
.pg-job-btn:hover{border-color:var(--pg-purple)}
.pg-job-btn[aria-current="true"]{border-color:var(--pg-green);background:var(--pg-card-hi)}
.pg-job-btn.is-stalled{border-left:3px solid var(--pg-red)}
.pg-job-btn.is-decision{border-left:3px solid var(--pg-amber)}
.pg-job-btn.is-running{border-left:3px solid var(--pg-green)}
.pg-job-top{display:flex;align-items:center;justify-content:space-between;gap:6px}
.pg-job-title{font-size:12px;font-weight:650;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;flex:1}
.pg-job-pill{font-size:9.5px;font-weight:700;padding:1px 6px;border-radius:999px;border:1px solid currentColor;white-space:nowrap;text-transform:uppercase;letter-spacing:.03em}
.pg-job-pill.running{color:var(--pg-green)}
.pg-job-pill.stalled,.pg-job-pill.failed{color:var(--pg-red)}
.pg-job-pill.queued,.pg-job-pill.decision,.pg-job-pill.waiting{color:var(--pg-amber)}
.pg-job-pill.capture,.pg-job-pill.review{color:var(--pg-purple)}
.pg-job-sub{font-size:11px;color:var(--pg-muted);overflow:hidden;text-overflow:ellipsis;white-space:nowrap}

/* Dot-Grid Interactive Canvas */
.pg-canvas-wrap{flex:1;min-width:0;min-height:0;position:relative;overflow:hidden;cursor:grab;
  background-color:var(--pg-bg);
  background-image:radial-gradient(var(--pg-dot) 1.15px,transparent 1.15px);
  background-size:22px 22px}
.pg-canvas-wrap.panning{cursor:grabbing}
.pg-canvas-header{position:absolute;top:10px;left:58px;right:16px;z-index:5;pointer-events:none;
  display:flex;align-items:center;gap:12px;flex-wrap:nowrap}
.pg-canvas-title-wrap{flex:0 0 auto;min-width:0}
.pg-canvas-header h2{margin:0;font-size:17px;font-weight:750;letter-spacing:-.01em;color:var(--pg-ink);line-height:1.15;white-space:nowrap}
.pg-canvas-header p{margin:2px 0 0;font-size:11px;color:var(--pg-muted);line-height:1.2;white-space:nowrap}
.pg-tree-bar{display:flex;align-items:center;gap:4px;flex-wrap:nowrap;margin-top:0;pointer-events:auto;
  flex:1 1 0%;min-width:0;overflow-x:auto;overflow-y:hidden;padding:2px 0}
.pg-tree-bar::-webkit-scrollbar{height:4px}
.pg-tree-bar::-webkit-scrollbar-track{background:transparent}
.pg-tree-bar::-webkit-scrollbar-thumb{background:var(--pg-border);border-radius:999px}
.pg-tree-seg{flex:none;display:inline-flex;background:var(--pg-panel);border:1px solid var(--pg-border);border-radius:8px;padding:2px;gap:2px}
.pg-tree-pill{flex:none;border:1px solid var(--pg-border);border-radius:7px;background:var(--pg-panel);color:var(--pg-muted);
  font:inherit;font-size:10.5px;font-weight:650;padding:3px 7px;cursor:pointer;white-space:nowrap;transition:border-color .12s,color .12s,background .12s}
.pg-tree-seg .pg-tree-pill{border:0;background:transparent}
.pg-tree-pill:hover{color:var(--pg-ink);border-color:var(--pg-purple)}
.pg-tree-pill[aria-pressed="true"]{background:rgba(167,139,250,.18);border-color:var(--pg-purple);color:var(--pg-ink)}
.pg-tree-pill.expand-btn{border-color:rgba(56,189,248,.45);color:#7dd3fc}
.pg-ai-menu[hidden]{display:none!important}
.pg-ai-menu{position:fixed;z-index:80;min-width:168px;padding:4px;border-radius:9px;
  border:1px solid var(--pg-border,#2a3040);background:var(--pg-panel,#131620);color:var(--pg-ink,#eef1f8);
  box-shadow:0 12px 30px rgba(0,0,0,.48);display:flex;flex-direction:column;gap:2px}
:root[data-theme="light"] .pg-ai-menu{border-color:#d5dbe6;background:#ffffff;color:#141824;box-shadow:0 10px 26px rgba(15,23,42,.16)}
.pg-ai-opt{display:flex;flex-direction:column;align-items:flex-start;gap:1px;width:100%;text-align:left;
  border:1px solid transparent;border-radius:7px;background:transparent;color:inherit;padding:6px 9px;cursor:pointer;font:inherit}
.pg-ai-opt:hover{background:rgba(167,139,250,.14);border-color:rgba(167,139,250,.35)}
.pg-ai-opt[aria-checked="true"]{background:rgba(167,139,250,.2);border-color:rgba(167,139,250,.55)}
.pg-ai-opt-lbl{font-size:11.5px;font-weight:700;display:flex;align-items:center;gap:6px;white-space:nowrap}
.pg-ai-opt-sub{font-size:10px;color:#949db2;white-space:nowrap}
:root[data-theme="light"] .pg-ai-opt-sub{color:#5c6478}
.pg-peer-sep{flex:none;width:1px;height:16px;background:var(--pg-border);margin:0 2px}
.pg-peer-pill{flex:none;display:inline-flex;align-items:center;gap:4px;border:1px solid var(--pg-border);border-radius:999px;
  background:var(--pg-panel);color:var(--pg-ink);font:inherit;font-size:10.5px;font-weight:650;padding:2px 7px;cursor:pointer;white-space:nowrap}
.pg-peer-pill:hover{border-color:var(--pg-purple)}
.pg-peer-pill[aria-pressed="true"]{background:rgba(56,189,248,.16);border-color:#38bdf8;color:#e0f2fe}
.pg-peer-dot{width:7px;height:7px;border-radius:50%;background:#64748b;flex:none}
.pg-peer-dot.on{background:#34d399;box-shadow:0 0 6px rgba(52,211,153,.7)}
.pg-link-pc-btn{flex:none;border:1px dashed rgba(167,139,250,.55);border-radius:999px;background:transparent;color:#c4b5fd;
  font:inherit;font-size:10px;font-weight:650;padding:2px 7px;cursor:pointer;white-space:nowrap}
.pg-link-pc-btn:hover{background:rgba(167,139,250,.14);color:#fff}
.pg-link-tip{position:absolute;top:calc(100% + 6px);left:0;z-index:6;margin-top:0;padding:6px 10px;border-radius:8px;border:1px solid rgba(167,139,250,.45);
  background:var(--pg-panel);color:var(--pg-ink);font:11px ui-monospace,Consolas,monospace;pointer-events:auto;max-width:min(760px,100%);overflow-x:auto;white-space:nowrap;box-shadow:0 8px 24px rgba(0,0,0,.35)}
.pg-owner-tag{position:absolute;top:-11px;left:12px;display:inline-flex;align-items:center;gap:5px;
  padding:1px 8px 1px 6px;border-radius:999px;font-size:10px;font-weight:700;letter-spacing:.03em;line-height:1.4;
  background:var(--pg-panel);border:1px solid var(--owner-col,rgba(56,189,248,.55));
  color:var(--owner-col,#38bdf8);box-shadow:0 2px 8px rgba(0,0,0,.38);white-space:nowrap;
  max-width:148px;overflow:hidden;text-overflow:ellipsis;pointer-events:none;z-index:2}
.pg-owner-dot{width:6px;height:6px;border-radius:50%;background:var(--owner-col,#38bdf8);flex:none}
.pg-owner-rem{font-size:8.5px;padding:0 4px;border-radius:4px;background:rgba(255,255,255,.1);color:var(--pg-ink);letter-spacing:.05em}
.pg-node.tone-subagent{border-color:rgba(56,189,248,.45);background:#141a26}
.pg-tool-chip{font:10.5px ui-monospace,Consolas,monospace;color:#7dd3fc;background:rgba(56,189,248,.1);
  border:1px solid rgba(56,189,248,.3);border-radius:6px;padding:3px 7px;margin-bottom:6px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.pg-needs-chip{font-size:11px;font-weight:650;color:#fcd34d;background:rgba(245,158,11,.13);
  border:1px solid rgba(245,158,11,.38);border-radius:6px;padding:3px 7px;margin-bottom:6px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.pg-doing-box{-webkit-line-clamp:6;color:var(--pg-ink);font-size:12px;line-height:1.45}
.pg-tool-rail{position:absolute;top:14px;left:12px;z-index:5;display:flex;flex-direction:column;gap:4px;
  padding:4px;border:1px solid var(--pg-border);border-radius:10px;background:var(--pg-panel);
  box-shadow:0 6px 20px rgba(0,0,0,.32)}
.pg-tool-btn{width:32px;height:32px;display:inline-flex;align-items:center;justify-content:center;
  border:1px solid transparent;border-radius:7px;background:transparent;color:var(--pg-muted);
  font-size:14px;font-weight:700;cursor:pointer}
.pg-tool-btn:hover{color:var(--pg-ink);background:var(--pg-card)}
.pg-tool-btn[aria-pressed="true"]{color:var(--pg-purple);border-color:rgba(167,139,250,.55);background:rgba(167,139,250,.14)}
.pg-tool-btn.warn[aria-pressed="true"]{color:var(--pg-red);border-color:rgba(248,113,113,.6);background:rgba(248,113,113,.15)}
.pg-viewport{position:absolute;inset:0;overflow:hidden}
.pg-stage{position:absolute;top:0;left:0;transform-origin:0 0;will-change:transform}
.pg-edges{position:absolute;top:0;left:0;overflow:visible;pointer-events:none}
.pg-nodes{position:absolute;top:0;left:0}

/* Subtle (Weak) Arrow & Node Step / Stalled Animations */
@keyframes pg-flow-dash{from{stroke-dashoffset:40}to{stroke-dashoffset:0}}
@keyframes pg-stall-edge{0%,100%{stroke-opacity:.32}50%{stroke-opacity:.82}}
@keyframes pg-dot-live{0%,100%{opacity:.6;transform:scale(.92)}50%{opacity:1;transform:scale(1.12)}}
@keyframes pg-stall-node{0%,100%{box-shadow:0 0 14px rgba(248,113,113,.12),0 10px 26px rgba(0,0,0,.35)}50%{box-shadow:0 0 26px rgba(248,113,113,.28),0 10px 26px rgba(0,0,0,.35)}}
@keyframes pg-dec-node{0%,100%{box-shadow:0 0 14px rgba(245,158,11,.12),0 10px 26px rgba(0,0,0,.35)}50%{box-shadow:0 0 24px rgba(245,158,11,.25),0 10px 26px rgba(0,0,0,.35)}}
@keyframes pg-wave-bar{0%,100%{transform:scaleY(.72);opacity:.72}50%{transform:scaleY(1.06);opacity:.95}}
.pg-edge-flow{stroke-dasharray:7 13;animation:pg-flow-dash 2.6s linear infinite}
.pg-edge-stalled{stroke-dasharray:5 7;animation:pg-stall-edge 2.9s ease-in-out infinite}

/* Playground Graph Nodes */
.pg-node{position:absolute;border:1.5px solid var(--pg-border);border-radius:13px;background:var(--pg-card);
  color:var(--pg-ink);padding:11px 13px;box-shadow:0 10px 28px rgba(0,0,0,.35);cursor:grab;
  transition:border-color .14s,box-shadow .14s;user-select:none}
.pg-node:hover{border-color:var(--pg-purple)}
.pg-node.dragging{cursor:grabbing;z-index:12;border-color:var(--pg-purple);box-shadow:0 18px 42px rgba(0,0,0,.55)}
.pg-node.selected{border-color:var(--pg-purple);box-shadow:0 0 0 2px rgba(167,139,250,.38),0 14px 34px rgba(0,0,0,.45)}
.pg-node.tone-claude{border-color:rgba(245,158,11,.6);box-shadow:0 0 20px rgba(245,158,11,.13),0 10px 26px rgba(0,0,0,.35)}
.pg-node.tone-running{border-color:rgba(52,211,153,.58);box-shadow:0 0 20px rgba(52,211,153,.14),0 10px 26px rgba(0,0,0,.35)}
.pg-node.tone-stalled{border-color:rgba(248,113,113,.75);animation:pg-stall-node 3.2s ease-in-out infinite}
.pg-node.tone-decision{border-color:rgba(245,158,11,.75);animation:pg-dec-node 3.4s ease-in-out infinite}
.pg-node.tone-review{border-color:rgba(167,139,250,.72);box-shadow:0 0 24px rgba(167,139,250,.18),0 10px 26px rgba(0,0,0,.35)}
.pg-node.tone-capture{border-color:rgba(148,163,184,.42);padding:10px 12px}
.pg-node-head{display:flex;align-items:center;justify-content:space-between;gap:8px;margin-bottom:6px}
.pg-node-brand{display:inline-flex;align-items:center;gap:7px;font-weight:700;font-size:13px;min-width:0}
.pg-node-brand span:last-child{overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.pg-node-dots{color:var(--pg-muted);font-size:14px;line-height:1;padding:0 2px}
.pg-node-title{font-size:14.5px;font-weight:750;margin:2px 0 5px;line-height:1.25;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.pg-node-status{display:inline-flex;align-items:center;gap:6px;font-size:11.5px;font-weight:650;margin-bottom:8px}
.pg-node-status .dot{width:7px;height:7px;border-radius:50%;background:currentColor}
.pg-node-status.running{color:var(--pg-green)}
.pg-node-status.running .dot{animation:pg-dot-live 2.4s ease-in-out infinite}
.pg-node-status.stalled,.pg-node-status.failed{color:var(--pg-red)}
.pg-node-status.stalled .dot,.pg-node-status.failed .dot{animation:pg-dot-live 3s ease-in-out infinite}
.pg-node-status.queued,.pg-node-status.decision,.pg-node-status.waiting{color:var(--pg-amber)}
.pg-node-status.queued .dot,.pg-node-status.decision .dot,.pg-node-status.waiting .dot{animation:pg-dot-live 3.2s ease-in-out infinite}
.pg-node-status.review,.pg-node-status.capture{color:var(--pg-purple)}
.pg-node-box{border:1px solid var(--pg-border);border-radius:8px;background:rgba(0,0,0,.22);padding:7px 9px;
  font-size:11.5px;color:var(--pg-muted);line-height:1.38;overflow:hidden;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical}
:root[data-theme="light"] .pg-node-box{background:var(--pg-bg)}
.pg-wave{display:flex;align-items:center;gap:2px;height:18px;margin-top:8px;justify-content:center}
.pg-wave span{width:2.5px;border-radius:2px;background:var(--pg-green);opacity:.82;transform-origin:center;
  animation:pg-wave-bar 2.2s ease-in-out infinite}
.pg-wave span:nth-child(odd){animation-delay:.55s}
.pg-wave span:nth-child(3n){animation-delay:1.1s}

/* Live Capture Hero Node + Filmstrip */
.pg-cap-hero{position:relative;border-radius:8px;overflow:hidden;border:1px solid var(--pg-border);background:#090b10}
.pg-cap-hero img{width:100%;height:196px;object-fit:cover;display:block}
.pg-cap-meta{display:flex;align-items:center;justify-content:space-between;gap:8px;font-size:11px;color:var(--pg-muted);margin:7px 0}
.pg-cap-name{overflow:hidden;text-overflow:ellipsis;white-space:nowrap;color:var(--pg-ink);font-weight:600}
.pg-filmstrip{display:flex;align-items:center;gap:6px;overflow-x:auto;padding-top:2px}
.pg-frame-btn{flex:none;width:82px;height:50px;border-radius:7px;overflow:hidden;border:1.5px solid var(--pg-border);
  background:#090b10;padding:0;cursor:pointer}
.pg-frame-btn img{width:82px;height:50px;object-fit:cover;display:block}
.pg-frame-btn[aria-pressed="true"]{border-color:var(--pg-green);box-shadow:0 0 10px rgba(52,211,153,.35)}
.pg-frame-sep{color:var(--pg-muted);font-size:11px;flex:none}
.pg-out-list{display:flex;flex-direction:column;gap:6px;margin-top:4px}
.pg-out-row{display:flex;align-items:baseline;gap:7px;padding:6px 8px;border:1px solid var(--pg-border);
  border-radius:8px;background:rgba(0,0,0,.22);font-size:11.5px;line-height:1.35}
:root[data-theme="light"] .pg-out-row{background:var(--pg-bg)}
.pg-out-row.muted{color:var(--pg-muted);background:transparent;border-style:dashed}
.pg-out-tag{font-weight:700;flex:none;width:12px;text-align:center}
.pg-out-tag.running{color:var(--pg-green)}.pg-out-tag.stalled,.pg-out-tag.failed{color:var(--pg-red)}.pg-out-tag.decision,.pg-out-tag.queued{color:var(--pg-amber)}
.pg-out-txt{overflow:hidden;text-overflow:ellipsis;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;color:var(--pg-ink)}
.pg-out-row.muted .pg-out-txt{color:var(--pg-muted)}
.pg-plan-list{display:flex;flex-direction:column;gap:5px;margin:4px 0 8px}
.pg-plan-step{display:flex;align-items:flex-start;gap:7px;font-size:11.5px;line-height:1.35;padding:4px 7px;
  border-radius:7px;border:1px solid transparent;background:rgba(0,0,0,.18)}
:root[data-theme="light"] .pg-plan-step{background:var(--pg-bg)}
.pg-plan-step.done{color:var(--pg-muted)}
.pg-plan-step.active{border-color:rgba(52,211,153,.42);background:rgba(52,211,153,.09);color:var(--pg-ink);font-weight:600}
.pg-plan-ico{flex:none;width:14px;text-align:center;font-weight:700}
.pg-plan-step.done .pg-plan-ico{color:var(--pg-green)}
.pg-plan-step.active .pg-plan-ico{color:var(--pg-green);animation:pg-dot-live 2.2s ease-in-out infinite}
.pg-plan-step.pending .pg-plan-ico{color:var(--pg-muted)}
.pg-sub-pill{display:inline-flex;align-items:center;gap:5px;font-size:10.5px;color:var(--pg-green);
  border:1px solid rgba(52,211,153,.35);border-radius:999px;padding:1px 7px;margin-top:5px}

/* Reviewer Crop Card with Purple Reticle */
.pg-rev-crop{position:relative;border-radius:8px;overflow:hidden;border:1px solid var(--pg-border);background:#090b10;margin-bottom:8px}
.pg-rev-crop img{width:100%;height:112px;object-fit:cover;display:block;filter:brightness(.92)}
.pg-reticle{position:absolute;top:50%;left:50%;width:44px;height:44px;transform:translate(-50%,-50%);pointer-events:none}
.pg-reticle::before,.pg-reticle::after{content:"";position:absolute;inset:0;border:2px solid var(--pg-purple);border-radius:6px;
  box-shadow:0 0 12px rgba(167,139,250,.55)}
.pg-reticle::after{inset:10px;border-style:dashed;opacity:.75}

/* Zoom Controls */
.pg-zoom-bar{position:absolute;right:14px;bottom:14px;z-index:5;display:inline-flex;align-items:center;gap:2px;
  border:1px solid var(--pg-border);border-radius:9px;background:var(--pg-panel);padding:3px;
  box-shadow:0 6px 20px rgba(0,0,0,.32)}
.pg-zoom-btn{width:28px;height:26px;border:0;border-radius:6px;background:transparent;color:var(--pg-ink);
  font:inherit;font-size:14px;cursor:pointer;display:inline-flex;align-items:center;justify-content:center}
.pg-zoom-btn:hover{background:var(--pg-card)}
.pg-zoom-pct{min-width:44px;text-align:center;font-size:11.5px;font-weight:650;color:var(--pg-muted);font-variant-numeric:tabular-nums}

/* Right Workflow Controller & Node Inspector Drawer */
.pg-inspector{width:348px;flex:none;display:flex;flex-direction:column;min-height:0;background:var(--pg-panel);
  border-left:1px solid var(--pg-border);z-index:6}
.pg-ins-head{display:flex;align-items:center;justify-content:space-between;gap:8px;padding:11px 13px;border-bottom:1px solid var(--pg-border)}
.pg-ins-title-wrap{display:flex;align-items:center;gap:8px;min-width:0}
.pg-ins-title-wrap h3{margin:0;font-size:13.5px;font-weight:700;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.pg-ins-close{width:26px;height:26px;border:1px solid var(--pg-border);border-radius:7px;background:var(--pg-card);
  color:var(--pg-ink);font-size:16px;line-height:1;cursor:pointer}
.pg-ins-body{flex:1;overflow:auto;padding:12px 13px;display:flex;flex-direction:column;gap:10px;font-size:12px}
.pg-ins-alert{border:1px solid rgba(248,113,113,.55);border-radius:9px;background:rgba(248,113,113,.1);
  padding:8px 10px;color:var(--pg-ink);line-height:1.4}
.pg-ins-alert.warn{border-color:rgba(245,158,11,.55);background:rgba(245,158,11,.1)}
.pg-ins-kv{display:grid;grid-template-columns:84px minmax(0,1fr);gap:5px 8px;margin:0}
.pg-ins-kv dt{color:var(--pg-muted);font-size:10.5px;text-transform:uppercase;letter-spacing:.06em}
.pg-ins-kv dd{margin:0;overflow-wrap:anywhere;color:var(--pg-ink)}
.pg-ins-img{width:100%;height:auto;max-height:190px;object-fit:contain;border-radius:8px;border:1px solid var(--pg-border);background:#090b10}
.pg-ins-actions{display:flex;flex-wrap:wrap;gap:6px;padding-top:6px;border-top:1px solid var(--pg-border)}
.pg-ins-form{display:flex;flex-direction:column;gap:6px;padding-top:6px;border-top:1px solid var(--pg-border)}
.pg-ins-form textarea{width:100%;min-height:60px;border:1px solid var(--pg-border);border-radius:8px;
  background:var(--pg-card);color:var(--pg-ink);padding:7px 9px;font:inherit;font-size:12px;resize:vertical}
.pg-ins-row-btns{display:flex;gap:6px;flex-wrap:wrap}
.pg-btn-danger{border-color:rgba(248,113,113,.55);color:var(--pg-red)}
.pg-btn-danger:hover:not(:disabled){background:rgba(248,113,113,.12);border-color:var(--pg-red)}
.pg-ins-status{font-size:11.5px;color:var(--pg-muted);min-height:16px}
.pg-ins-status.ok{color:var(--pg-green)}
.pg-ins-status.err{color:var(--pg-red)}
.pg-ins-feed{border:1px solid var(--pg-border);border-radius:9px;background:var(--pg-bg);padding:7px 9px;
  display:flex;flex-direction:column;gap:6px;max-height:200px;overflow:auto}
.pg-ins-msg{display:flex;flex-direction:column;gap:2px;padding-bottom:5px;border-bottom:1px solid var(--pg-border)}
.pg-ins-msg:last-child{border-bottom:0;padding-bottom:0}
.pg-ins-msg-meta{display:flex;justify-content:space-between;gap:6px;font-size:10px;color:var(--pg-muted);text-transform:uppercase;letter-spacing:.05em}
.pg-ins-msg-txt{font-size:11.5px;color:var(--pg-ink);line-height:1.38;overflow-wrap:anywhere;white-space:pre-wrap}

/* Shared Action Controls (used by Inspector, Notes, Annotator, Prototype, OrchDev) */
.pg-cmd-route{border:1px solid var(--pg-border);border-radius:8px;background:var(--pg-card);color:var(--pg-ink);
  padding:5px 8px;font:inherit;font-size:12px}
.pg-cmd-send{border:0;border-radius:8px;background:linear-gradient(135deg,#7c5ce6,#5a35b8);color:#fff;
  padding:6px 13px;font:inherit;font-size:12px;font-weight:700;cursor:pointer;white-space:nowrap}
.pg-cmd-send:disabled{opacity:.45;cursor:not-allowed}
@media (prefers-reduced-motion:reduce){.pg-edge-flow,.pg-edge-stalled,.pg-node,.pg-node-status .dot,.pg-wave span{animation:none!important}}
@media (max-width:980px){.pg-rail{width:236px}.pg-inspector{width:286px}}
@media (max-width:760px){.pg-body{flex-direction:column}.pg-rail{width:100%;max-height:210px;border-right:0;border-bottom:1px solid var(--pg-border)}.pg-inspector{width:100%;max-height:250px;border-left:0;border-top:1px solid var(--pg-border)}}
'@
}
