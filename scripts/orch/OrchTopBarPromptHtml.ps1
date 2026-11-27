# OrchTopBarPromptHtml.ps1 - Fullscreen simplified AI Prompt Builder modal HTML & CSS.
# Zero checkboxes or multi-box clutter: just your task, live auto-detected system/connection
# pills, a full-height generated prompt readout, Copy Prompt, and direct Send to AI.
# Zero inline event handlers, zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchTopBarPromptHtml {
    $h = '<div class="opb-overlay" id="orch-prompt-modal" role="dialog" aria-modal="true" aria-labelledby="opb-title" hidden>'
    $h += '<div class="opb-dialog">'
    $h += '<div class="opb-head"><div class="opb-head-l"><span class="opb-spark" aria-hidden="true">&#10022;</span><h2 id="opb-title">AI Prompt Builder</h2>'
    $h += '<span class="opb-pill sys" id="opb-sys-pill">Auto-detecting...</span>'
    $h += '<span class="opb-pill rec" id="opb-rec-pill">Target: ...</span>'
    $h += '<span class="opb-pill meta" id="opb-conn-pill">Waiting for task...</span>'
    $h += '</div>'
    $h += '<div class="opb-head-r">'
    $h += '<select id="opb-sys" class="opb-sel opb-mini-sel" aria-label="Override game system" title="Optional: override auto-detected game system"></select>'
    $h += '<select id="opb-cyc" class="opb-sel opb-mini-sel" aria-label="Override development cycle" title="Optional: override auto-detected development cycle"></select>'
    $h += '<button type="button" class="opb-close" id="opb-close" aria-label="Close prompt builder">&times;</button>'
    $h += '</div></div>'

    $h += '<div class="opb-body">'
    $h += '<div class="opb-task-row"><label class="opb-lbl" for="opb-task">What do you want the AI to do?</label><span class="opb-tok" id="opb-tok-info">Auto-detects system, files, dependencies &amp; live conflicts</span></div>'
    $h += '<textarea id="opb-task" class="opb-task" rows="2" placeholder="Describe your task (e.g. I want to debug the orch lab, fix floating roads in City_1, bake new sofa prop...)"></textarea>'
    $h += '<div class="opb-media-bar">'
    $h += '<button type="button" class="opb-mini-btn" id="opb-recent-toggle" aria-expanded="false">+ Recent Pictures</button>'
    $h += '<button type="button" class="opb-mini-btn" id="opb-upload-btn">+ Upload / Paste (Ctrl+V)</button>'
    $h += '<input type="file" id="opb-file-in" accept="image/png,image/jpeg,image/webp" hidden>'
    $h += '<div class="opb-staged-strip" id="opb-staged-strip"></div>'
    $h += '</div>'
    $h += '<div class="opb-recent-drawer" id="opb-recent-drawer" hidden></div>'
    $h += '<div class="opb-out-head"><span>Generated AI Prompt (live connections synced automatically before Copy / Send)</span><span class="opb-sync" id="opb-sync-pill">Idle</span></div>'
    $h += '<textarea id="opb-output" class="opb-output" spellcheck="false" placeholder="Start typing your task above — exact system files, dependencies, live chat conflicts, and guardrails will appear here automatically."></textarea>'
    $h += '</div>'

    $h += '<div class="opb-foot">'
    $h += '<div class="opb-send-group"><label class="opb-target-lbl" for="opb-target">Send To</label><select id="opb-target" class="opb-sel opb-target-sel"></select><span class="opb-status" id="opb-status" role="status" aria-live="polite"></span></div>'
    $h += '<div class="opb-actions"><button type="button" class="opb-btn" id="opb-copy" disabled>Copy Prompt</button><button type="button" class="opb-btn primary" id="opb-send" disabled>Send to AI</button></div>'
    $h += '</div></div></div>'
    return $h
}

function Get-OrchTopBarPromptCss {
@'
/* Global Top-Bar Prompt Button & Fullscreen Simplified AI Prompt Builder */
.nav-prompt-btn{display:inline-flex;align-items:center;gap:5px;padding:4px 10px;border-radius:8px;
  border:1px solid rgba(139,92,246,.55);background:rgba(139,92,246,.16);color:#e9d5ff;
  font:inherit;font-size:11.5px;font-weight:700;cursor:pointer;white-space:nowrap;line-height:1.2}
.nav-prompt-btn:hover{background:rgba(139,92,246,.28);border-color:#a78bfa;color:#fff}
:root[data-theme="light"] .nav-prompt-btn{background:rgba(109,40,217,.1);border-color:rgba(109,40,217,.45);color:#5b21b6}
:root[data-theme="light"] .nav-prompt-btn:hover{background:rgba(109,40,217,.18);color:#3b0764}

.opb-overlay[hidden]{display:none!important}
.opb-overlay{position:fixed;inset:0;z-index:120;background:rgba(7,10,16,.84);backdrop-filter:blur(5px);
  display:flex;align-items:stretch;justify-content:stretch;padding:12px;
  --opb-bg:#10141f;--opb-card:#161b28;--opb-soft:#0b0e16;--opb-border:#273044;
  --opb-ink:#eef2fb;--opb-muted:#94a0b8;--opb-accent:#8b5cf6;--opb-green:#34d399;--opb-amber:#f59e0b;--opb-red:#f87171;--opb-blue:#60a5fa}
:root[data-theme="light"] .opb-overlay{background:rgba(15,23,42,.52);
  --opb-bg:#ffffff;--opb-card:#f6f8fc;--opb-soft:#eef2f8;--opb-border:#d2dae8;--opb-ink:#141824;--opb-muted:#5a6478;--opb-accent:#6d28d9}
.opb-dialog{width:100%;height:100%;display:flex;flex-direction:column;border-radius:14px;
  background:var(--opb-bg);color:var(--opb-ink);border:1px solid var(--opb-border);box-shadow:0 24px 64px rgba(0,0,0,.6);overflow:hidden}
.opb-head{display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap;padding:11px 16px;
  background:var(--opb-card);border-bottom:1px solid var(--opb-border);flex:none}
.opb-head-l,.opb-head-r{display:flex;align-items:center;gap:8px;flex-wrap:wrap;min-width:0}
.opb-head h2{margin:0;font-size:15px;font-weight:750;letter-spacing:-.01em;white-space:nowrap}
.opb-spark{color:#a78bfa;font-size:16px}
.opb-pill{font-size:11px;font-weight:650;padding:3px 9px;border-radius:999px;border:1px solid var(--opb-border);background:var(--opb-soft);color:var(--opb-muted);white-space:nowrap}
.opb-pill.sys{border-color:rgba(96,165,250,.45);background:rgba(96,165,250,.12);color:#93c5fd}
.opb-pill.rec{border-color:rgba(139,92,246,.5);background:rgba(139,92,246,.16);color:#d8b4fe}
.opb-pill.warn{border-color:rgba(248,113,113,.55);background:rgba(248,113,113,.15);color:#fca5a5}
.opb-pill.low{border-color:rgba(245,158,11,.65);background:rgba(245,158,11,.18);color:#fcd34d}
.opb-pill.ok{border-color:rgba(52,211,153,.45);background:rgba(52,211,153,.12);color:#6ee7b7}
:root[data-theme="light"] .opb-pill.sys{color:#1d4ed8}
:root[data-theme="light"] .opb-pill.rec{color:#5b21b6}
:root[data-theme="light"] .opb-pill.warn{color:#b91c1c}
:root[data-theme="light"] .opb-pill.low{color:#b45309}
:root[data-theme="light"] .opb-pill.ok{color:#047857}
.opb-mini-sel{width:auto;min-width:155px;max-width:215px;padding:4px 8px;font-size:11.5px}
.opb-sel.opb-need-pick{border-color:#f59e0b;box-shadow:0 0 0 2px rgba(245,158,11,.28)}
.opb-close{border:1px solid var(--opb-border);background:var(--opb-soft);color:var(--opb-ink);
  width:30px;height:30px;border-radius:8px;font-size:18px;line-height:1;cursor:pointer}
.opb-close:hover{border-color:var(--opb-accent)}
.opb-body{flex:1;min-height:0;padding:14px 18px;display:flex;flex-direction:column;gap:10px;overflow:hidden}
.opb-task-row,.opb-out-head{display:flex;justify-content:space-between;align-items:center;gap:10px;flex:none}
.opb-lbl{font-size:12px;font-weight:700;color:var(--opb-ink)}
.opb-out-head span:first-child{font-size:11.5px;font-weight:700;color:var(--opb-muted)}
.opb-tok{font-family:ui-monospace,Consolas,monospace;font-size:11.5px;color:var(--opb-blue)}
.opb-sync{font-size:11px;font-weight:650;padding:2px 8px;border-radius:999px;background:var(--opb-soft);border:1px solid var(--opb-border);color:var(--opb-muted)}
.opb-sync.busy{border-color:rgba(245,158,11,.5);color:var(--opb-amber)}
.opb-sync.ok{border-color:rgba(52,211,153,.45);color:var(--opb-green)}
.opb-sel,.opb-task,.opb-output{border:1px solid var(--opb-border);border-radius:9px;background:var(--opb-soft);
  color:var(--opb-ink);padding:8px 11px;font:inherit;font-size:13px;width:100%}
.opb-task{flex:none;resize:none;min-height:54px;line-height:1.45}
.opb-task:focus,.opb-output:focus{outline:none;border-color:var(--opb-accent)}
.opb-media-bar{flex:none;display:flex;align-items:center;gap:8px;flex-wrap:wrap}
.opb-mini-btn{border:1px solid var(--opb-border);background:var(--opb-card);color:var(--opb-ink);border-radius:7px;
  padding:4px 10px;font:inherit;font-size:11.5px;font-weight:650;cursor:pointer;white-space:nowrap}
.opb-mini-btn:hover{border-color:var(--opb-accent)}
.opb-mini-btn[aria-expanded="true"]{border-color:var(--opb-accent);background:rgba(139,92,246,.18);color:#e9d5ff}
.opb-staged-strip{display:flex;align-items:center;gap:6px;flex-wrap:wrap;min-width:0;flex:1}
.opb-staged-chip{display:inline-flex;align-items:center;gap:6px;padding:3px 6px 3px 4px;border-radius:8px;
  border:1px solid rgba(139,92,246,.45);background:rgba(139,92,246,.1);font-size:11px;max-width:290px}
.opb-staged-chip img{width:34px;height:24px;object-fit:cover;border-radius:4px;flex:none;background:#000}
.opb-staged-name{overflow:hidden;text-overflow:ellipsis;white-space:nowrap;max-width:120px;font-weight:650}
.opb-staged-marks{font-size:10px;padding:1px 5px;border-radius:999px;background:rgba(52,211,153,.18);color:var(--opb-green);font-weight:700;white-space:nowrap}
.opb-dbg-btn{border:1px solid rgba(245,158,11,.5);background:rgba(245,158,11,.15);color:#fcd34d;border-radius:5px;
  padding:2px 7px;font:inherit;font-size:10.5px;font-weight:700;cursor:pointer;white-space:nowrap}
.opb-dbg-btn:hover{background:rgba(245,158,11,.28);color:#fff}
.opb-rm-btn{border:0;background:transparent;color:var(--opb-muted);cursor:pointer;font-size:14px;line-height:1;padding:0 3px}
.opb-rm-btn:hover{color:var(--opb-red)}
.opb-recent-drawer{flex:none;display:flex;gap:8px;overflow-x:auto;padding:8px 10px;border-radius:9px;
  border:1px solid var(--opb-border);background:var(--opb-card);scrollbar-width:thin}
.opb-recent-drawer[hidden]{display:none!important}
.opb-rec-card{flex:none;width:136px;display:flex;flex-direction:column;gap:4px;padding:5px;border-radius:8px;
  border:1px solid var(--opb-border);background:var(--opb-soft);color:var(--opb-ink);cursor:pointer;text-align:left;font:inherit}
.opb-rec-card:hover,.opb-rec-card.staged{border-color:var(--opb-accent)}
.opb-rec-card.staged{background:rgba(139,92,246,.15)}
.opb-rec-card img{width:100%;height:74px;object-fit:cover;border-radius:5px;background:#000}
.opb-rec-name{font-size:10.5px;font-weight:650;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.opb-rec-src{font-size:9.5px;color:var(--opb-muted);overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.opb-output{flex:1;min-height:0;font:13px/1.55 ui-monospace,Consolas,monospace;resize:none;padding:14px 16px}
.opb-foot{flex:none;display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap;
  padding:11px 18px;background:var(--opb-card);border-top:1px solid var(--opb-border)}
.opb-send-group{display:flex;align-items:center;gap:10px;flex-wrap:wrap;min-width:0;flex:1}
.opb-target-lbl{font-size:11.5px;font-weight:700;color:var(--opb-muted);white-space:nowrap}
.opb-target-sel{width:auto;min-width:240px;max-width:340px;padding:6px 10px;font-size:12.5px}
.opb-status{font-size:12px;font-weight:650;color:var(--opb-muted)}
.opb-status.ok{color:var(--opb-green)}
.opb-status.err{color:var(--opb-red)}
.opb-actions{display:flex;align-items:center;gap:10px}
.opb-btn{border:1px solid var(--opb-border);background:var(--opb-soft);color:var(--opb-ink);border-radius:9px;
  padding:8px 15px;font:inherit;font-size:12.5px;font-weight:700;cursor:pointer;white-space:nowrap}
.opb-btn:hover:not(:disabled){border-color:var(--opb-accent)}
.opb-btn.primary{background:var(--opb-accent);border-color:var(--opb-accent);color:#fff}
.opb-btn:disabled{opacity:.42;cursor:not-allowed}
'@
}
