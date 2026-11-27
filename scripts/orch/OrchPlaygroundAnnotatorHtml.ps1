# OrchPlaygroundAnnotatorHtml.ps1 - Full-workspace Image Annotator overlay (HTML + CSS).
# Opens when clicking any capture image in the Workflow Playground: lets the user mark
# areas with Circle / Bug Pin / Arrow / Box / Pin tools (auto-numbered 1, 2, 3...),
# type AI notes per mark, flatten to PNG, upload via /api/chat-media, and send straight
# to the relevant chat thread. Pure DOM, zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundAnnotatorHtml {
    $html = '<div class="pg-ann-overlay" id="pg-annotator" role="dialog" aria-label="Annotate capture for AI" hidden>'
    # Top Quick-Edit Toolbar
    $html += '<div class="pg-ann-bar">'
    $html += '<div class="pg-ann-meta">'
    $html += '<button type="button" class="pg-ctrl-btn" id="pg-ann-back" title="Return to workflow tree (Esc)">&#8592; Workflow</button>'
    $html += '<span class="pg-ann-badge">Annotate</span><strong id="pg-ann-filename">capture.png</strong><span class="pg-ann-sys" id="pg-ann-sys"></span></div>'
    $html += '<div class="pg-ann-tools" id="pg-ann-tools" role="toolbar" aria-label="Annotation tools">'
    $html += '<button type="button" class="pg-ann-tool" data-ann-tool="circle" aria-pressed="true" title="Circle area (1)">&#9711; Circle</button>'
    $html += '<button type="button" class="pg-ann-tool" data-ann-tool="bug" aria-pressed="false" title="Stamp Bug pin (2)">'
    $html += '<svg viewBox="0 0 24 24" width="14" height="14" aria-hidden="true"><path d="M9 9h6v7a3 3 0 0 1-6 0V9zM9 9a3 3 0 0 1 6 0M4 11h4M16 11h4M4.5 15.5l3.5-1M19.5 15.5l-3.5-1M5.5 7l3 2M18.5 7l-3 2M10 5 8.5 3.5M14 5l1.5-1.5" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"/></svg>'
    $html += ' Bug</button>'
    $html += '<button type="button" class="pg-ann-tool" data-ann-tool="arrow" aria-pressed="false" title="Draw Arrow (3)">&#8599; Arrow</button>'
    $html += '<button type="button" class="pg-ann-tool" data-ann-tool="box" aria-pressed="false" title="Draw Box (4)">&#9645; Box</button>'
    $html += '<button type="button" class="pg-ann-tool" data-ann-tool="pin" aria-pressed="false" title="Numbered Pin (5)">&#9673; Pin</button>'
    $html += '</div>'
    $html += '<div class="pg-ann-colors" id="pg-ann-colors" role="group" aria-label="Mark color">'
    $html += '<button type="button" class="pg-ann-swatch" data-ann-color="#f87171" aria-pressed="true" title="Red (Bug / Fix)" style="background:#f87171"></button>'
    $html += '<button type="button" class="pg-ann-swatch" data-ann-color="#f59e0b" aria-pressed="false" title="Amber (Warning)" style="background:#f59e0b"></button>'
    $html += '<button type="button" class="pg-ann-swatch" data-ann-color="#a78bfa" aria-pressed="false" title="Purple (Visual)" style="background:#a78bfa"></button>'
    $html += '<button type="button" class="pg-ann-swatch" data-ann-color="#34d399" aria-pressed="false" title="Green (Reference)" style="background:#34d399"></button>'
    $html += '</div>'
    $html += '<div class="pg-ann-bar-right">'
    $html += '<button type="button" class="pg-ctrl-btn" id="pg-ann-undo" title="Undo last mark (Ctrl+Z)">&#8630; Undo</button>'
    $html += '<button type="button" class="pg-ctrl-btn" id="pg-ann-clear" title="Clear all marks">Clear</button>'
    $html += '<button type="button" class="pg-ctrl-btn" id="pg-ann-expand" title="Toggle full-page or docked view">&#8601; Dock to Tree</button>'
    $html += '<button type="button" class="pg-ins-close" id="pg-ann-close" aria-label="Close annotator">&times;</button>'
    $html += '</div></div>'

    # Main Split: Full Interactive Image Stage + Right Numbered AI Notes & Send Panel
    $html += '<div class="pg-ann-body">'
    $html += '<div class="pg-ann-stage" id="pg-ann-stage">'
    $html += '<div class="pg-ann-canvas-box" id="pg-ann-canvas-box">'
    $html += '<img class="pg-ann-img" id="pg-ann-img" alt="Capture to annotate">'
    $html += '<canvas class="pg-ann-canvas" id="pg-ann-canvas"></canvas>'
    $html += '</div>'
    $html += '<div class="pg-ann-hint">Drag to circle/box/arrow or click to stamp a Bug pin — each mark gets a number (1, 2, 3...) for the AI.</div>'
    $html += '</div>'

    $html += '<aside class="pg-ann-side" aria-label="Annotation notes and send">'
    $html += '<div class="pg-ann-send-target">'
    $html += '<label class="pg-rail-label" for="pg-ann-thread">Send to chat</label>'
    $html += '<div class="pg-ann-target-row"><select class="pg-cmd-route" id="pg-ann-thread" aria-label="Target chat thread"></select>'
    $html += '<select class="pg-cmd-route" id="pg-ann-route" aria-label="Agent route"><option value="auto">Auto</option><option value="claude">Claude</option><option value="codex">Codex</option><option value="deepseek">DeepSeek</option><option value="antigravity">Antigravity</option></select></div></div>'
    $html += '<div class="pg-rail-subhead"><span>Numbered marks</span><span class="pg-ann-subhead-right"><span class="pg-rail-count" id="pg-ann-count">0 marks</span><button type="button" class="pg-ctrl-btn pg-ann-copy-list" id="pg-ann-copy-list" title="Copy numbered list text only">Copy List</button></span></div>'
    $html += '<div class="pg-ann-list" id="pg-ann-list"></div>'
    $html += '<div class="pg-ann-footer">'
    $html += '<textarea class="pg-ann-overall" id="pg-ann-overall" placeholder="Overall instructions for the AI (optional)..."></textarea>'
    $html += '<div class="pg-ann-footer-btns">'
    $html += '<button type="button" class="pg-cmd-send" id="pg-ann-send">Send Marked Image &#9654;</button>'
    $html += '<button type="button" class="pg-ctrl-btn" id="pg-ann-copy" title="Copy annotated image and numbered list to clipboard (Ctrl+V)">Copy Annotated Image</button>'
    $html += '</div>'
    $html += '<div class="pg-ins-status" id="pg-ann-status" aria-live="polite"></div>'
    $html += '</div></aside></div></div>'
    return $html
}

function Get-OrchPlaygroundAnnotatorCss {
@'
/* Full-Workspace Image Annotator Overlay */
.pg-cap-hero,.pg-rev-crop{cursor:zoom-in}
.pg-cap-annot-pill{position:absolute;right:8px;bottom:8px;z-index:2;padding:3px 8px;border-radius:999px;
  font-size:10.5px;font-weight:650;color:#fff;background:rgba(15,18,28,.82);border:1px solid rgba(167,139,250,.55);
  pointer-events:none;opacity:.88;transition:opacity .12s,background .12s}
.pg-cap-hero:hover .pg-cap-annot-pill,.pg-rev-crop:hover .pg-cap-annot-pill{opacity:1;background:rgba(109,40,217,.92)}
.pg-ins-img{cursor:zoom-in}
.pg-ann-overlay[hidden]{display:none!important}
.pg-ann-overlay{--pg-bg:#0c0e14;--pg-panel:#131620;--pg-card:#171b26;--pg-card-hi:#1d2230;--pg-border:#2a3040;
  --pg-ink:#eef1f8;--pg-muted:#949db2;--pg-purple:#a78bfa;--pg-green:#34d399;--pg-amber:#f59e0b;--pg-red:#f87171;--pg-blue:#60a5fa;
  position:fixed;inset:0;width:100vw;height:100vh;z-index:1200;display:flex;flex-direction:column;
  background:rgba(10,12,18,.99);color:#eef1f8;cursor:default}
.pg-ann-overlay.is-docked{position:absolute;inset:0;width:auto;height:auto;z-index:45}
body.pg-ann-open{overflow:hidden}
.pg-ann-bar{flex:none;display:flex;align-items:center;gap:10px;flex-wrap:wrap;padding:8px 14px;
  background:#131620;border-bottom:1px solid #2a3040}
.pg-ann-meta{display:inline-flex;align-items:center;gap:8px;min-width:0}
.pg-ann-badge{font-size:10.5px;font-weight:700;text-transform:uppercase;letter-spacing:.07em;
  padding:2px 8px;border-radius:999px;background:rgba(167,139,250,.18);color:#c4b5fd;border:1px solid rgba(167,139,250,.45)}
.pg-ann-meta strong{font-size:13px;max-width:220px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.pg-ann-sys{font-size:11.5px;color:#949db2}
.pg-ann-tools{display:inline-flex;align-items:center;gap:4px;padding:3px;border-radius:10px;
  background:#0c0e14;border:1px solid #2a3040}
.pg-ann-tool{display:inline-flex;align-items:center;gap:5px;border:1px solid transparent;border-radius:7px;
  background:transparent;color:#949db2;padding:5px 10px;font:inherit;font-size:12px;font-weight:600;cursor:pointer}
.pg-ann-tool:hover{color:#eef1f8;background:#1a1f2e}
.pg-ann-tool[aria-pressed="true"]{color:#fff;background:rgba(139,92,246,.28);border-color:#a78bfa}
.pg-ann-colors{display:inline-flex;align-items:center;gap:6px;padding:0 4px}
.pg-ann-swatch{width:20px;height:20px;border-radius:50%;border:2px solid transparent;cursor:pointer;padding:0}
.pg-ann-swatch[aria-pressed="true"]{border-color:#fff;box-shadow:0 0 0 2px rgba(167,139,250,.55)}
.pg-ann-bar-right{display:inline-flex;align-items:center;gap:8px;margin-left:auto}
.pg-ann-body{flex:1;display:flex;min-height:0;overflow:hidden}
.pg-ann-stage{flex:1;min-width:0;min-height:0;display:flex;flex-direction:column;align-items:center;justify-content:center;
  padding:14px;gap:8px;overflow:hidden;background-color:#0b0d13;
  background-image:radial-gradient(rgba(148,163,184,.14) 1.1px,transparent 1.1px);background-size:20px 20px}
.pg-ann-canvas-box{position:relative;display:inline-flex;align-items:center;justify-content:center;max-width:100%;max-height:calc(100% - 24px);min-height:0;
  border:1px solid #2d3448;border-radius:10px;overflow:hidden;box-shadow:0 18px 46px rgba(0,0,0,.62);background:#07090e}
.pg-ann-img{display:block;max-width:100%;max-height:100%;width:auto;height:auto;object-fit:contain;user-select:none;pointer-events:none}
.pg-ann-canvas{position:absolute;inset:0;width:100%;height:100%;cursor:crosshair;touch-action:none}
.pg-ann-hint{font-size:11.5px;color:#949db2;text-align:center}
.pg-ann-side{width:clamp(276px,29%,350px);flex:none;display:flex;flex-direction:column;min-height:0;background:#131620;border-left:1px solid #2a3040}
.pg-ann-send-target{padding:10px 12px 8px;border-bottom:1px solid #2a3040;display:flex;flex-direction:column;gap:6px}
.pg-ann-target-row{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:6px}
.pg-ann-subhead-right{display:inline-flex;align-items:center;gap:6px}
.pg-ann-copy-list{padding:2px 7px;font-size:10.5px}
.pg-ann-list{flex:1;overflow:auto;padding:8px 10px;display:flex;flex-direction:column;gap:8px}
.pg-ann-item{border:1px solid #2a3040;border-radius:9px;background:#171b26;padding:8px 9px;display:flex;flex-direction:column;gap:6px}
.pg-ann-item.is-hi{border-color:#a78bfa;box-shadow:0 0 0 1px rgba(167,139,250,.4)}
.pg-ann-item-head{display:flex;align-items:center;gap:7px}
.pg-ann-num{width:22px;height:22px;border-radius:50%;display:inline-flex;align-items:center;justify-content:center;
  font-size:11.5px;font-weight:800;color:#0c0e14;flex:none}
.pg-ann-kind{font-size:11.5px;font-weight:650;color:#eef1f8;flex:1}
.pg-ann-pos{font-size:10.5px;color:#949db2;font-variant-numeric:tabular-nums}
.pg-ann-del{width:22px;height:22px;border:0;border-radius:6px;background:transparent;color:#949db2;cursor:pointer;font-size:14px}
.pg-ann-del:hover{background:rgba(248,113,113,.18);color:#f87171}
.pg-ann-note{width:100%;min-height:46px;border:1px solid #2a3040;border-radius:7px;background:#0e1118;
  color:#eef1f8;padding:6px 8px;font:inherit;font-size:12px;resize:vertical}
.pg-ann-note:focus{outline:2px solid #a78bfa;outline-offset:1px}
.pg-ann-footer{flex:none;padding:10px 12px 12px;border-top:1px solid #2a3040;display:flex;flex-direction:column;gap:8px}
.pg-ann-overall{width:100%;min-height:54px;border:1px solid #2a3040;border-radius:8px;background:#0e1118;
  color:#eef1f8;padding:7px 9px;font:inherit;font-size:12px;resize:vertical}
.pg-ann-footer-btns{display:flex;gap:8px;align-items:center;flex-wrap:wrap}
.pg-ann-footer-btns .pg-cmd-send{flex:1 1 150px}
@media (max-width:860px){.pg-ann-body{flex-direction:column}.pg-ann-side{width:100%;max-height:44vh;border-left:0;border-top:1px solid #2a3040}}
'@
}
