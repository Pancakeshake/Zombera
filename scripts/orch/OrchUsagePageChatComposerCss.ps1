# Chat composer profile, worker-pool and image attachment styles.
function Get-OrchUsageChatComposerCss {
@'
.chat-composer-profiles{display:flex;align-items:center;gap:8px;flex-wrap:wrap;margin-top:7px}
.chat-composer-profiles>label:first-child,.chat-worker-pool legend{font-size:10px;letter-spacing:.07em;text-transform:uppercase;color:var(--muted);font-weight:700}
.chat-composer-profiles select{min-width:190px;max-width:100%;border:1px solid var(--border);border-radius:7px;background:var(--card);color:var(--ink);padding:5px 8px;font:inherit;font-size:12px}
.chat-composer-profiles select:focus-visible,.chat-worker-pool input:focus-visible,.chat-attach:focus-visible,.chat-attachment-remove:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
.chat-worker-auto,.chat-worker-pool label{display:inline-flex;align-items:center;gap:5px;font-size:11px;color:var(--ink);cursor:pointer}
.chat-worker-auto input,.chat-worker-pool input{accent-color:var(--accent)}
.chat-worker-pool{display:flex;align-items:center;gap:12px;flex-wrap:wrap;margin:6px 0 0;padding:3px 8px 5px;border:1px solid var(--border);border-radius:8px}
.chat-worker-pool legend{padding:0 4px}
.chat-routing-notice{margin-top:4px;color:var(--muted);font-size:10.5px;overflow-wrap:anywhere}
.chat-routing-notice[hidden]{display:none}
.chat-composer-controls{display:flex;align-items:center;gap:8px;flex-wrap:wrap;margin-top:6px;min-height:25px}
.chat-attach,.chat-attachment-remove{border:1px solid var(--border);border-radius:7px;background:var(--card);color:var(--ink);font:inherit;font-size:11px;padding:4px 8px;cursor:pointer}
.chat-attach:hover,.chat-attachment-remove:hover{border-color:var(--accent)}
.chat-attachment-count{font-size:10px;color:var(--muted);white-space:nowrap}
.chat-composer-status{flex:1 1 180px;min-height:14px;font-size:10.5px;color:var(--muted);overflow-wrap:anywhere}
.chat-composer-status[data-state="error"]{color:var(--amber)}
.chat-composer-status[data-state="success"]{color:var(--green)}
.chat-clean-row{display:flex;align-items:center;gap:8px;margin-top:4px;color:var(--muted);font-size:10px}
.chat-clean,.chat-clean-use,.chat-clean-original,.chat-clean-cancel{border:1px solid var(--border);border-radius:7px;background:var(--card);color:var(--ink);font:inherit;font-size:10px;padding:4px 8px;cursor:pointer}
.chat-clean:disabled,.chat-clean-use:disabled,.chat-clean-original:disabled,.chat-clean-cancel:disabled{opacity:.55;cursor:default}
.chat-clean:focus-visible,.chat-clean-use:focus-visible,.chat-clean-original:focus-visible,.chat-clean-cancel:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
.chat-clean-preview{margin-top:6px;padding:8px;border:1px solid var(--border);border-radius:8px;background:var(--soft)}
.chat-clean-preview[hidden]{display:none}
.chat-clean-heading{font-size:10px;font-weight:700;color:var(--muted);text-transform:uppercase;letter-spacing:.06em}
.chat-clean-preview pre{max-height:100px;overflow:auto;white-space:pre-wrap;overflow-wrap:anywhere;margin:5px 0;font:inherit;font-size:11px;color:var(--ink)}
.chat-clean-actions{display:flex;gap:6px;flex-wrap:wrap}
.chat-attachments{display:flex;gap:7px;flex-wrap:wrap;margin-top:5px}
.chat-attachment{display:grid;grid-template-columns:54px minmax(50px,1fr) auto;align-items:center;gap:6px;max-width:230px;min-width:130px;border:1px solid var(--border);border-radius:8px;background:var(--soft);padding:5px}
.chat-attachment img{display:block;width:54px;height:44px;object-fit:contain;border-radius:4px;background:rgba(0,0,0,.12)}
.chat-attachment-name{min-width:0;font-size:10px;color:var(--muted);overflow-wrap:anywhere}
.chat-attachment-state{display:block;margin-top:2px;font-size:9px;color:var(--muted)}
.chat-attachment-remove,.chat-attachment-retry{padding:3px 6px;line-height:1}
.chat-attachment-remove:disabled,.chat-attachment-retry:disabled,.chat-attach:disabled{opacity:.55;cursor:default}
.chat-send:disabled{opacity:.55;cursor:not-allowed}
.chat-compose{display:flex;flex-direction:column;min-width:0}
.chat-compose[data-collapsed="true"] .chat-compose-body{display:none}
.chat-compose-toggle{align-self:flex-end;margin:4px 14px 0;border:1px solid var(--border);border-radius:7px;background:var(--card);color:var(--muted);font:inherit;font-size:10px;padding:3px 8px;cursor:pointer}
.chat-compose-toggle:hover,.chat-compose-toggle:focus-visible{color:var(--ink);outline:2px solid var(--accent);outline-offset:1px}
.chat-compose[data-collapsed="true"]{border-top:1px solid var(--border);background:var(--card)}
.chat-compose[data-collapsed="true"] .chat-compose-toggle{align-self:stretch;margin:0;border:0;border-radius:0;text-align:left;padding:5px 14px}
.chat-compose .chat-highlights{margin:8px 14px 0}
.chat-compose .chat-composer{margin-bottom:14px}
.chat-highlights{margin:8px 14px 0;padding:5px 9px;border:1px solid var(--border);border-radius:9px;background:var(--soft);font-size:10.5px;min-width:0}
.chat-highlights[hidden]{display:none}
.chat-highlights-toggle{border:0;background:none;color:var(--muted);font:inherit;font-weight:700;letter-spacing:.05em;text-transform:uppercase;font-size:10px;padding:2px 0;cursor:pointer}
.chat-highlights-toggle:hover,.chat-highlights-toggle:focus-visible{color:var(--ink);outline:2px solid var(--accent);outline-offset:1px}
.chat-highlights-list{list-style:none;margin:3px 0 0;padding:0;display:flex;flex-direction:column;gap:3px;min-width:0}
.chat-highlights[data-collapsed="true"] .chat-highlights-list{display:none}
.chat-highlight{display:flex;align-items:center;gap:6px;min-width:0;flex-wrap:wrap}
.chat-highlight-meta{color:var(--muted);white-space:nowrap}
.chat-highlight-text{flex:1 1 220px;min-width:0;color:var(--ink);overflow-wrap:anywhere}
.chat-highlight-image{display:inline-flex;flex:none;width:22px;height:22px;border-radius:4px;overflow:hidden;border:1px solid var(--border)}
.chat-highlight-image img{display:block;width:100%;height:100%;object-fit:cover}
.chat-highlight-image:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
@media(max-width:760px){.chat-highlights{margin:8px 8px 0}.chat-highlight-text{flex-basis:130px}}
@media(max-width:760px){.chat-composer-profiles select{min-width:160px;flex:1}.chat-worker-pool{gap:8px}.chat-attachment{max-width:calc(50% - 4px)}}
'@
}
