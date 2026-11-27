# OrchPlaygroundPrototypeHtml.ps1 - Codex Prototype Generation chat skill composer & CSS.
# Send a screenshot (paste/drop/browse) + description to Codex and receive the live prototype result.
# Zero external URLs, zero inline handlers. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundPrototypeHtml {
    $html = '<div class="pg-proto-composer" id="pg-proto-composer" role="dialog" aria-label="Generate prototype with Codex" hidden>'
    $html += '<div class="pg-nc-head"><strong>&#10022; Prototype Skill &middot; Send to Codex</strong><button type="button" class="pg-ins-close" id="pg-pt-close" aria-label="Close prototype skill">&times;</button></div>'
    $html += '<div class="pg-pt-drop" id="pg-pt-drop" tabindex="0">'
    $html += '<input type="file" id="pg-pt-file" accept="image/png,image/jpeg,image/webp" hidden>'
    $html += '<img id="pg-pt-thumb" class="pg-pt-thumb" alt="Screenshot preview" hidden>'
    $html += '<div id="pg-pt-drop-hint" class="pg-pt-drop-hint">Paste screenshot (Ctrl+V), drop PNG/JPG here, or <button type="button" class="pg-mini-link" id="pg-pt-browse">browse</button></div>'
    $html += '<button type="button" class="pg-ins-close pg-pt-rm" id="pg-pt-clear-img" title="Remove screenshot" hidden>&times;</button></div>'
    $html += '<div class="pg-nc-grid">'
    $html += '<label class="pg-nc-field"><span>Prototype Output</span><select id="pg-pt-kind">'
    $html += '<option value="html-ui">Interactive HTML / UI</option>'
    $html += '<option value="three-3d">3D Three.js Prototype</option>'
    $html += '<option value="unity-csharp">Unity UXML / C# + Preview</option>'
    $html += '</select></label>'
    $html += '<label class="pg-nc-field"><span>Area</span><select id="pg-pt-area">'
    $html += '<option value="all">All / General</option><option value="orch-dev">Orchestrator Dev</option>'
    $html += '<option value="world">World &amp; Terrain</option><option value="props">Props &amp; Materials</option>'
    $html += '<option value="buildings">Buildings</option><option value="characters">Characters &amp; UMA</option>'
    $html += '<option value="gameplay">Gameplay &amp; UI</option><option value="testing">Testing &amp; Perf</option><option value="orch">Orchestration</option>'
    $html += '</select></label></div>'
    $html += '<div class="pg-nc-grid">'
    $html += '<label class="pg-nc-field"><span>Short Title (optional)</span><input type="text" id="pg-pt-title" maxlength="72" placeholder="e.g. Inventory radial wheel"></label>'
    $html += '<label class="pg-nc-field"><span>Codex Effort</span><select id="pg-pt-effort"><option value="high" selected>High (design)</option><option value="medium">Medium (faster)</option></select></label>'
    $html += '</div>'
    $html += '<textarea id="pg-pt-desc" class="pg-nc-text" rows="3" maxlength="6000" placeholder="Describe what Codex should prototype from this screenshot... (Ctrl+Enter to send)"></textarea>'
    $html += '<div class="pg-nc-foot">'
    $html += '<span class="pg-ins-status" id="pg-pt-status" aria-live="polite"></span>'
    $html += '<div class="pg-ins-row-btns"><button type="button" class="pg-ctrl-btn" id="pg-pt-cancel">Cancel</button>'
    $html += '<button type="button" class="pg-cmd-send" id="pg-pt-submit">Send to Codex &#9654;</button></div>'
    $html += '</div></div>'
    return $html
}

function Get-OrchPlaygroundPrototypeCss {
@'
/* Codex Prototype Generator Skill */
.pg-ctrl-btn.proto-add{border-color:rgba(245,158,11,.55);color:#fbbf24;background:rgba(245,158,11,.12)}
.pg-ctrl-btn.proto-add:hover:not(:disabled){background:rgba(245,158,11,.24);border-color:#fbbf24;color:#fff}
.pg-proto-composer{position:absolute;top:56px;right:18px;width:416px;max-width:calc(100% - 36px);z-index:26;
  background:var(--pg-panel);border:1px solid rgba(245,158,11,.6);border-radius:12px;padding:12px;
  box-shadow:0 20px 50px rgba(0,0,0,.6);display:flex;flex-direction:column;gap:9px}
.pg-proto-composer[hidden]{display:none!important}
.pg-pt-drop{position:relative;border:1.5px dashed var(--pg-border);border-radius:9px;background:var(--pg-bg);
  min-height:84px;display:flex;align-items:center;justify-content:center;padding:8px;overflow:hidden;cursor:pointer}
.pg-pt-drop.over{border-color:#fbbf24;background:rgba(245,158,11,.08)}
.pg-pt-drop-hint{font-size:11.5px;color:var(--pg-muted);text-align:center}
.pg-mini-link{border:0;background:transparent;color:#fbbf24;font:inherit;font-weight:700;cursor:pointer;text-decoration:underline;padding:0}
.pg-pt-thumb{max-width:100%;max-height:132px;border-radius:7px;object-fit:contain;display:block}
.pg-pt-rm{position:absolute;top:6px;right:6px}
.pg-node.tone-proto{background:linear-gradient(180deg,rgba(36,28,48,.96),rgba(20,18,32,.96));border-color:rgba(245,158,11,.55);border-left:4px solid #fbbf24}
.pg-node.tone-proto.ready{border-left-color:#34d399;border-color:rgba(52,211,153,.55)}
.pg-node.tone-proto.failed{border-left-color:#f87171;border-color:rgba(248,113,113,.55)}
.pg-proto-thumb{width:100%;height:78px;object-fit:cover;border-radius:7px;border:1px solid var(--pg-border);background:#090b10}
.pg-proto-frame{width:100%;height:280px;border:1px solid var(--pg-border);border-radius:8px;background:#0b1018}
.pg-proto-result{border:1px solid var(--pg-border);border-radius:8px;background:var(--pg-bg);padding:8px 9px;
  font-size:11.5px;line-height:1.42;white-space:pre-wrap;overflow-wrap:anywhere;max-height:200px;overflow:auto}
.pg-proto-files{display:flex;flex-wrap:wrap;gap:5px}
.pg-proto-file{font-family:Consolas,monospace;font-size:10.5px;padding:2px 7px;border-radius:6px;
  border:1px solid var(--pg-border);background:var(--pg-card);color:#93c5fd;text-decoration:none}
.pg-proto-file:hover{border-color:#60a5fa}
'@
}
