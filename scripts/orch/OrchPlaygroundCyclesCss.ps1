# OrchPlaygroundCyclesCss.ps1 - Styles for Collapsible Game Systems -> Development Cycles
# cards, step speed pills, script lists, live AI chat chips, and loop-back arrow labels.
# Zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundCyclesCss {
@'
/* Collapsible Game Systems -> Development Cycles Workflow Nodes */
.pg-cyc-node{padding:10px 12px}
.pg-kind-cycle-system{border-width:1.5px;border-left:4px solid var(--pg-purple);background:linear-gradient(135deg,var(--pg-card-hi),var(--pg-card))}
.pg-kind-cycle-header{border-left:3px solid var(--pg-blue);background:var(--pg-card)}
.pg-kind-cycle-step{background:var(--pg-card)}
.pg-cyc-head{display:flex;align-items:center;justify-content:space-between;gap:8px;margin-bottom:5px}
.pg-cyc-sys-title{font-size:13.5px;font-weight:750;color:var(--pg-ink)}
.pg-cyc-toggle{flex:none;width:24px;height:24px;border-radius:6px;border:1px solid var(--pg-border);
  background:var(--pg-panel);color:var(--pg-ink);font-size:13px;line-height:1;cursor:pointer;
  display:inline-flex;align-items:center;justify-content:center;padding:0}
.pg-cyc-toggle:hover{border-color:var(--pg-purple);background:rgba(167,139,250,.18)}
.pg-cyc-desc{font-size:11px;color:var(--pg-muted);margin-bottom:7px;line-height:1.35}
.pg-cyc-pills{display:flex;flex-wrap:wrap;gap:4px;margin-top:4px}
.pg-cyc-pill{font-size:10px;font-weight:650;padding:2px 7px;border-radius:999px;
  border:1px solid var(--pg-border);background:var(--pg-panel);color:var(--pg-muted);white-space:nowrap}
.pg-cyc-pill.run{color:var(--pg-green);border-color:rgba(52,211,153,.45);background:rgba(52,211,153,.1)}
.pg-cyc-pill.warn{color:var(--pg-amber);border-color:rgba(245,158,11,.45)}
.pg-cyc-pill.spd{color:#7dd3fc;border-color:rgba(56,189,248,.4);background:rgba(56,189,248,.1);font-variant-numeric:tabular-nums}
.pg-cyc-pill.meas{color:var(--pg-green);border-color:rgba(52,211,153,.35)}
.pg-cyc-pill.gate{color:#c4b5fd;border-color:rgba(167,139,250,.35)}
.pg-cyc-step-spd{font-size:10.5px;font-weight:700;padding:1px 7px;border-radius:999px;
  border:1px solid rgba(56,189,248,.45);background:rgba(56,189,248,.12);color:#7dd3fc;
  font-variant-numeric:tabular-nums;white-space:nowrap}
.pg-cyc-step-spd.meas{border-color:rgba(52,211,153,.45);background:rgba(52,211,153,.14);color:var(--pg-green)}
.pg-cyc-scripts{display:flex;flex-direction:column;gap:3px;margin:6px 0}
.pg-cyc-script{display:block;font:10.5px ui-monospace,Consolas,monospace;color:#cbd5e1;
  background:var(--pg-panel);border:1px solid var(--pg-border);border-radius:5px;padding:3px 6px;
  overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
:root[data-theme="light"] .pg-cyc-script{color:#1e293b}
.pg-cyc-detail{font-size:10.5px;color:var(--pg-muted);line-height:1.35;margin-top:4px}
.pg-cyc-chat-list{display:flex;flex-direction:column;gap:4px;margin:6px 0}
.pg-cyc-chat-chip{display:flex;align-items:center;gap:6px;width:100%;text-align:left;
  border:1px solid var(--pg-border);border-radius:6px;background:var(--pg-panel);color:var(--pg-ink);
  padding:4px 7px;font:inherit;font-size:11px;font-weight:600;cursor:pointer}
.pg-cyc-chat-chip.live{border-color:rgba(52,211,153,.45);background:rgba(52,211,153,.08)}
.pg-cyc-chat-chip:hover{border-color:var(--pg-purple)}
.pg-cyc-dot{width:6px;height:6px;border-radius:50%;background:#64748b;flex:none}
.pg-cyc-dot.on{background:var(--pg-green);box-shadow:0 0 6px rgba(52,211,153,.75)}
.pg-cyc-chat-txt{overflow:hidden;text-overflow:ellipsis;white-space:nowrap;flex:1}
.pg-cyc-muted{font-size:10.5px;color:var(--pg-muted);font-style:italic}
.pg-rail-cyc-sub{font-size:10px;color:var(--pg-muted);overflow:hidden;text-overflow:ellipsis;white-space:nowrap;margin-top:-1px}
.pg-badge.cyc-spd{color:#7dd3fc;border-color:rgba(56,189,248,.38)}
.pg-ins-cyc-row{display:flex;flex-direction:column;gap:2px;padding:6px 8px;border-radius:7px;
  border:1px solid var(--pg-border);background:var(--pg-card);cursor:pointer;font-size:11.5px}
.pg-ins-cyc-row:hover{border-color:var(--pg-purple)}
.pg-ins-step-row{display:flex;justify-content:space-between;align-items:center;gap:8px;
  padding:4px 7px;border-radius:6px;border:1px solid var(--pg-border);background:var(--pg-card);font-size:11px}
.pg-ins-step-row.active{border-color:var(--pg-purple);background:rgba(167,139,250,.14)}
.pg-ins-step-row strong{color:#7dd3fc;font-variant-numeric:tabular-nums}
.pg-cyc-cmd{display:block;font:10.5px ui-monospace,Consolas,monospace;padding:6px 8px;border-radius:6px;
  background:var(--pg-bg);border:1px solid var(--pg-border);color:#7dd3fc;word-break:break-all;white-space:pre-wrap}
.pg-cyc-never{display:flex;flex-direction:column;gap:3px;padding:6px 8px;border-radius:7px;
  border:1px solid rgba(248,113,113,.3);background:rgba(248,113,113,.07)}
.pg-cyc-subsys-wrap{display:flex;flex-wrap:wrap;gap:4px;margin-top:6px;padding-top:5px;border-top:1px dashed var(--pg-border)}
.pg-cyc-subsys-chip{font-size:9.5px;font-weight:650;padding:1px 6px;border-radius:5px;
  border:1px solid rgba(56,189,248,.35);background:rgba(56,189,248,.09);color:#bae6fd;white-space:nowrap}
:root[data-theme="light"] .pg-cyc-subsys-chip{color:#0369a1;background:rgba(2,132,199,.08)}
.pg-rail-grp{display:flex;flex-direction:column;gap:2px}
.pg-rail-grp-hd{display:flex;flex-direction:column;gap:3px;width:100%;text-align:left;border:1px solid transparent;
  border-radius:8px;background:transparent;color:var(--pg-ink);padding:6px 8px;cursor:pointer;font:inherit}
.pg-rail-grp-hd:hover{background:var(--pg-card)}
.pg-rail-grp-hd[aria-current="true"]{background:var(--pg-card-hi);border-color:var(--pg-purple);box-shadow:inset 3px 0 0 var(--pg-purple)}
.pg-rail-grp-chev{flex:none;font-size:11px;color:var(--pg-muted);width:12px;text-align:center}
.pg-rail-grp-kids{display:flex;flex-direction:column;gap:2px;margin:0 0 4px 10px;padding-left:8px;border-left:1px solid var(--pg-border)}
.pg-rail-grp-kids[hidden]{display:none!important}
.pg-rail-cyc{padding:5px 8px;border-radius:7px}
'@
}
