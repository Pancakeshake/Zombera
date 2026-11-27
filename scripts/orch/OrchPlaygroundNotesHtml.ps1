# OrchPlaygroundNotesHtml.ps1 - Shared Team Area Notes composer markup & styling for Chat Flow.
# Zero external URLs, zero inline handlers. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundNotesHtml {
    $html = '<div class="pg-note-composer" id="pg-note-composer" role="dialog" aria-label="Add team note to chat flow" hidden>'
    $html += '<div class="pg-nc-head"><strong>Add Team Note to Chat Flow</strong><button type="button" class="pg-ins-close" id="pg-nc-close" aria-label="Close note composer">&times;</button></div>'
    $html += '<div class="pg-nc-grid">'
    $html += '<label class="pg-nc-field"><span>Area</span><select id="pg-nc-area" aria-label="Note area">'
    $html += '<option value="all">All / General flow</option>'
    $html += '<option value="orch-dev">Orchestrator Dev (Antigravity)</option>'
    $html += '<option value="world">World gen, roads &amp; terrain</option>'
    $html += '<option value="props">Prop conversion &amp; assets</option>'
    $html += '<option value="buildings">Buildings &amp; base building</option>'
    $html += '<option value="characters">Characters, garments &amp; UMA</option>'
    $html += '<option value="gameplay">Combat, stealth &amp; AI</option>'
    $html += '<option value="testing">Testing, audits &amp; perf</option>'
    $html += '<option value="orch">Orchestration &amp; tooling</option>'
    $html += '</select></label>'
    $html += '<label class="pg-nc-field"><span>For teammate (optional)</span><input type="text" id="pg-nc-for" list="pg-nc-users" placeholder="Anyone or @name" maxlength="48"><datalist id="pg-nc-users"></datalist></label>'
    $html += '</div>'
    $html += '<div class="pg-nc-kinds" id="pg-nc-kinds" role="group" aria-label="Note kind">'
    $html += '<button type="button" class="pg-nc-kind note" data-kind="note" aria-pressed="true">Note</button>'
    $html += '<button type="button" class="pg-nc-kind handoff" data-kind="handoff" aria-pressed="false">Handoff</button>'
    $html += '<button type="button" class="pg-nc-kind blocker" data-kind="blocker" aria-pressed="false">Blocker</button>'
    $html += '<button type="button" class="pg-nc-kind idea" data-kind="idea" aria-pressed="false">Idea</button>'
    $html += '</div>'
    $html += '<textarea id="pg-nc-text" class="pg-nc-text" rows="3" maxlength="2000" placeholder="Leave a note for teammates working on this area... (Ctrl+Enter to post)"></textarea>'
    $html += '<div class="pg-nc-foot">'
    $html += '<span class="pg-ins-status" id="pg-nc-status" aria-live="polite"></span>'
    $html += '<div class="pg-ins-row-btns"><button type="button" class="pg-ctrl-btn" id="pg-nc-cancel">Cancel</button>'
    $html += '<button type="button" class="pg-cmd-send" id="pg-nc-submit">Add Note to Flow</button></div>'
    $html += '</div></div>'
    return $html
}

function Get-OrchPlaygroundNotesCss {
@'
/* Team Area Notes in Chat Flow */
.pg-chip.notes{color:#38bdf8}
.pg-chip.notes[aria-pressed="true"]{background:rgba(56,189,248,.2);border-color:rgba(56,189,248,.65);color:#e0f2fe}
.pg-ctrl-btn.note-add{border-color:rgba(56,189,248,.5);color:#38bdf8;background:rgba(56,189,248,.1)}
.pg-ctrl-btn.note-add:hover:not(:disabled){background:rgba(56,189,248,.22);border-color:#38bdf8;color:#fff}
.pg-badge.note{background:rgba(56,189,248,.16);color:#38bdf8;border-color:rgba(56,189,248,.4)}

/* Left rail Area Notes section */
.pg-notes-rail{border-top:1px solid var(--pg-border);padding:8px 10px 6px;display:flex;flex-direction:column;gap:6px;flex:none;max-height:190px}
.pg-notes-rail-head{display:flex;align-items:center;justify-content:space-between;gap:6px}
.pg-notes-rail-ctrl{display:inline-flex;align-items:center;gap:6px;font-size:10.5px;color:var(--pg-muted)}
.pg-notes-rail-ctrl label{display:inline-flex;align-items:center;gap:3px;cursor:pointer}
.pg-notes-list{display:flex;flex-direction:column;gap:5px;overflow:auto;min-height:0}
.pg-note-row{display:flex;flex-direction:column;gap:3px;width:100%;text-align:left;padding:6px 8px;border-radius:8px;
  border:1px solid var(--pg-border);border-left:3px solid #38bdf8;background:var(--pg-card);color:var(--pg-ink);
  font:inherit;cursor:pointer}
.pg-note-row:hover{border-color:#38bdf8}
.pg-note-row[aria-current="true"]{background:rgba(56,189,248,.14);border-color:#38bdf8}
.pg-note-row.kind-handoff{border-left-color:#a78bfa}
.pg-note-row.kind-blocker{border-left-color:#f87171}
.pg-note-row.kind-idea{border-left-color:#34d399}
.pg-note-row.resolved{opacity:.58}
.pg-note-row-top{display:flex;align-items:center;justify-content:space-between;gap:5px;font-size:10px;color:var(--pg-muted)}
.pg-note-row-txt{font-size:11.5px;line-height:1.32;overflow:hidden;display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical}

/* Sticky Note cards right on the Chat Flow canvas */
.pg-node.tone-note{background:linear-gradient(180deg,rgba(24,33,48,.96),rgba(18,24,36,.96));border-color:rgba(56,189,248,.5);border-left:4px solid #38bdf8}
.pg-node.tone-note-handoff{background:linear-gradient(180deg,rgba(31,26,48,.96),rgba(20,18,34,.96));border-color:rgba(167,139,250,.55);border-left:4px solid #a78bfa}
.pg-node.tone-note-blocker{background:linear-gradient(180deg,rgba(45,22,28,.96),rgba(28,16,20,.96));border-color:rgba(248,113,113,.6);border-left:4px solid #f87171}
.pg-node.tone-note-idea{background:linear-gradient(180deg,rgba(20,40,34,.96),rgba(15,28,24,.96));border-color:rgba(52,211,153,.52);border-left:4px solid #34d399}
.pg-node.is-resolved{opacity:.62;border-style:dashed}
:root[data-theme="light"] .pg-node.tone-note{background:#f0f9ff}
:root[data-theme="light"] .pg-node.tone-note-handoff{background:#f5f3ff}
:root[data-theme="light"] .pg-node.tone-note-blocker{background:#fef2f2}
:root[data-theme="light"] .pg-node.tone-note-idea{background:#ecfdf5}
.pg-note-tag{font-size:9.5px;font-weight:750;text-transform:uppercase;letter-spacing:.06em;padding:2px 6px;border-radius:999px;background:rgba(56,189,248,.18);color:#38bdf8}
.pg-note-tag.handoff{background:rgba(167,139,250,.2);color:#c4b5fd}
.pg-note-tag.blocker{background:rgba(248,113,113,.2);color:#fca5a5}
.pg-note-tag.idea{background:rgba(52,211,153,.2);color:#6ee7b7}
.pg-note-body{font-size:12px;line-height:1.42;color:var(--pg-ink);white-space:pre-wrap;overflow-wrap:anywhere;max-height:84px;overflow:hidden}
.pg-note-foot{display:flex;align-items:center;justify-content:space-between;gap:6px;font-size:10.5px;color:var(--pg-muted);padding-top:5px;border-top:1px solid var(--pg-border)}
.pg-note-for{color:#c4b5fd;font-weight:650}
.pg-note-area-pill{font-size:9.5px;padding:1px 6px;border-radius:999px;border:1px solid var(--pg-border);background:var(--pg-bg);color:var(--pg-muted)}

/* Add Note floating composer inside canvas */
.pg-note-composer{position:absolute;top:56px;right:18px;width:368px;max-width:calc(100% - 36px);z-index:25;
  background:var(--pg-panel);border:1px solid rgba(56,189,248,.55);border-radius:12px;padding:12px;
  box-shadow:0 18px 46px rgba(0,0,0,.55);display:flex;flex-direction:column;gap:9px}
.pg-note-composer[hidden]{display:none!important}
.pg-nc-head{display:flex;align-items:center;justify-content:space-between;font-size:13px}
.pg-nc-grid{display:grid;grid-template-columns:1fr 1fr;gap:8px}
.pg-nc-field{display:flex;flex-direction:column;gap:3px;font-size:10.5px;color:var(--pg-muted);text-transform:uppercase;letter-spacing:.05em}
.pg-nc-field select,.pg-nc-field input{border:1px solid var(--pg-border);border-radius:7px;background:var(--pg-card);color:var(--pg-ink);padding:5px 7px;font:inherit;font-size:12px;text-transform:none;letter-spacing:0}
.pg-nc-kinds{display:grid;grid-template-columns:repeat(4,1fr);gap:5px}
.pg-nc-kind{border:1px solid var(--pg-border);background:var(--pg-card);color:var(--pg-muted);border-radius:7px;padding:4px 6px;font:inherit;font-size:11px;font-weight:650;cursor:pointer}
.pg-nc-kind[aria-pressed="true"].note{background:rgba(56,189,248,.2);border-color:#38bdf8;color:#38bdf8}
.pg-nc-kind[aria-pressed="true"].handoff{background:rgba(167,139,250,.22);border-color:#a78bfa;color:#c4b5fd}
.pg-nc-kind[aria-pressed="true"].blocker{background:rgba(248,113,113,.22);border-color:#f87171;color:#fca5a5}
.pg-nc-kind[aria-pressed="true"].idea{background:rgba(52,211,153,.22);border-color:#34d399;color:#6ee7b7}
.pg-nc-text{width:100%;border:1px solid var(--pg-border);border-radius:8px;background:var(--pg-card);color:var(--pg-ink);
  padding:8px 9px;font:inherit;font-size:12.5px;line-height:1.4;resize:vertical;min-height:74px}
.pg-nc-foot{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap}

/* Note Inspector reply thread */
.pg-note-replies{display:flex;flex-direction:column;gap:6px;max-height:220px;overflow:auto;border:1px solid var(--pg-border);
  border-radius:9px;background:var(--pg-bg);padding:8px}
.pg-note-reply{display:flex;flex-direction:column;gap:2px;padding-bottom:6px;border-bottom:1px solid var(--pg-border)}
.pg-note-reply:last-child{border-bottom:0;padding-bottom:0}
.pg-note-reply-meta{display:flex;justify-content:space-between;font-size:10.5px;color:var(--pg-muted);font-weight:650}
.pg-note-reply-txt{font-size:12px;color:var(--pg-ink);white-space:pre-wrap;overflow-wrap:anywhere;line-height:1.38}
.pg-note-reply-bar{display:flex;gap:6px}
.pg-note-reply-bar input{flex:1;min-width:0;border:1px solid var(--pg-border);border-radius:7px;background:var(--pg-card);color:var(--pg-ink);padding:6px 8px;font:inherit;font-size:12px}
'@
}
