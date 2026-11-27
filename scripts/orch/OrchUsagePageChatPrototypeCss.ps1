# Chat prototype styling; use the existing controls, provider assets and theme setting.
function Get-OrchUsagePageChatPrototypeCss {
 return @'
/* Chat prototype: keep the existing DOM and controls; style stays inside Chat. */
.chat-view{
  --chat-bg:#15171e;--chat-panel:#1b1e27;--chat-surface:#222631;--chat-border:#343a49;--chat-control-border:#646b7c;
  --chat-ink:#eef0f7;--chat-muted:#a9afbf;--chat-accent:#ac98ff;--chat-accent-soft:rgba(128,100,220,.22);
  --bg:var(--chat-bg);--card:var(--chat-panel);--panel:var(--chat-panel);--panel-2:var(--chat-surface);
  --soft:var(--chat-surface);--ink:var(--chat-ink);--text:var(--chat-ink);--muted:var(--chat-muted);--border:var(--chat-border);--accent:var(--chat-accent);
  background:var(--chat-bg);border-color:var(--chat-border);color:var(--chat-ink)
}
:root[data-theme="light"] .chat-view{
  --chat-bg:#f6f5fa;--chat-panel:#fff;--chat-surface:#f0eef7;--chat-border:#dcd8e8;--chat-control-border:#888196;
  --chat-ink:#211d2b;--chat-muted:#625e6e;--chat-accent:#684cc4;--chat-accent-soft:rgba(112,76,196,.12);
  background:var(--chat-bg);border-color:var(--chat-border);color:var(--chat-ink)
}
.chat-view .chat-sidebar{background:var(--chat-panel);border-color:var(--chat-border);color:var(--chat-ink)}
.chat-view .chat-main{min-width:0;background:var(--chat-bg);color:var(--chat-ink)}
.chat-view .chat-head{display:flex;align-items:center;gap:10px;flex-wrap:wrap;padding:10px 14px;border-bottom:1px solid var(--chat-border);background:var(--chat-panel)}
.chat-view .chat-head-mark{width:32px;height:32px;object-fit:contain;flex:none}
.chat-view .chat-head h2{margin:0;font-size:24.5px;line-height:1.15;letter-spacing:-.02em;color:var(--chat-ink)}
.chat-view .chat-head-meta{display:flex;align-items:center;gap:8px;flex-wrap:wrap;color:var(--chat-muted);min-width:0}
.chat-view .chat-head-actions{display:flex;align-items:center;gap:8px;margin-left:auto}
.chat-view .chat-head-actions button{min-height:36px;border:1px solid var(--chat-control-border);border-radius:9px;background:var(--chat-surface);color:var(--chat-ink);padding:6px 11px}
.chat-view .chat-head-actions .chat-icon-btn{width:36px;min-width:36px;padding:0}
.chat-view button:not(#chat-send),.chat-view input:not([type="checkbox"]),.chat-view textarea,.chat-view select{border-color:var(--chat-control-border)}
.chat-view .orch-search{display:flex;align-items:center;gap:6px;margin:8px 14px 0;padding:4px;border:1px solid var(--chat-control-border);border-radius:10px;background:var(--chat-panel);min-width:0}
.chat-view .orch-search-input{flex:1;min-width:0;border:0;background:transparent;color:var(--chat-ink);font:inherit;padding:7px 9px}
.chat-view .orch-search-clear{border:1px solid var(--chat-control-border);border-radius:8px;background:var(--chat-surface);color:var(--chat-ink);padding:6px 9px}
.chat-view .orch-search-status:empty{margin:0;padding:0;min-height:0}
.chat-view .orch-search-status:not(:empty){margin:4px 16px;color:var(--chat-muted);font-size:13.5px}
.chat-view .orch-search-status.is-error:not(:empty){color:var(--red)}.chat-view .orch-search-status.is-limited:not(:empty){color:var(--amber)}
.chat-view .chat-messages{min-width:0;margin:10px 14px;padding:12px;border:1px solid var(--chat-border);border-radius:11px;background:var(--chat-panel);color:var(--chat-ink)}
.chat-view .chat-msg{min-width:0;border-color:var(--chat-border);overflow-wrap:anywhere}
.chat-view .chat-msg.from-system{display:grid;grid-template-columns:minmax(88px,110px) minmax(0,1fr);align-items:start;gap:0;width:100%;max-width:none;align-self:stretch;padding:4px 0;border-bottom:1px solid var(--chat-border)}
.chat-view .chat-msg.from-system .chat-msg-head{display:flex;flex-direction:row;align-items:center;gap:6px;flex-wrap:wrap;min-width:0;padding:2px 10px 0 0;color:var(--chat-muted);font-size:11.5px;overflow-wrap:anywhere}
.chat-view .chat-msg.from-system .chat-from{position:absolute;width:1px;height:1px;padding:0;margin:-1px;overflow:hidden;clip:rect(0,0,0,0);white-space:nowrap;border:0}
.chat-view .chat-msg.from-system .chat-text{min-width:0;border-left:1px solid var(--chat-border);padding:2px 0 2px 12px;color:var(--chat-ink);overflow-wrap:anywhere}
@media(min-width:641px){.chat-view .chat-msg.from-system>.chat-media,.chat-view .chat-msg.from-system>.chat-media-list,.chat-view .chat-msg.from-system>.chat-media~.chat-rundir,.chat-view .chat-msg.from-system>.chat-media~.chat-ref,.chat-view .chat-msg.from-system>.chat-media-list~.chat-rundir,.chat-view .chat-msg.from-system>.chat-media-list~.chat-ref{grid-column:2;margin-left:12px}}
.chat-view .chat-msg.from-system .chat-media{max-width:100%}.chat-view .chat-msg.from-system .chat-media img{width:320px;max-width:100%;height:auto;max-height:80vh;aspect-ratio:16/10;object-fit:contain}
.chat-view .chat-from,.chat-view .chat-time{overflow-wrap:anywhere}
.chat-view .chat-date-divider{display:flex;align-items:center;gap:10px;margin:13px 0 8px;color:var(--chat-muted);font-size:13.5px;font-weight:650;letter-spacing:.02em}
.chat-view .chat-date-label{border:1px solid var(--chat-border);border-radius:999px;background:var(--chat-surface);padding:2px 8px;white-space:nowrap}
.chat-view .chat-date-divider::after{content:"";height:1px;flex:1;background:var(--chat-border)}
.chat-view .chat-composer{display:block;min-width:0;margin:10px 14px 14px;padding:10px 12px;background:var(--card);border:1px solid var(--chat-border);border-radius:12px}
.chat-view .chat-composer-target.sr-only{position:absolute;width:1px;height:1px;padding:0;margin:-1px;overflow:hidden;clip:rect(0,0,0,0);white-space:nowrap;border:0}
.chat-view .chat-composer-toolbar{display:flex;align-items:center;gap:10px 14px;flex-wrap:wrap;min-width:0;margin-bottom:8px}
.chat-view .chat-composer-profiles{display:flex;align-items:center;gap:8px;min-width:0}
.chat-view .chat-composer-profiles>label:first-child,.chat-view .chat-worker-pool legend{font-size:13.5px;font-weight:600;letter-spacing:normal;text-transform:none;color:var(--ink)}
.chat-view .chat-composer-profiles select{width:clamp(170px,19vw,220px);max-width:42vw;min-width:0;min-height:36px;padding:6px 9px;color:var(--ink);background:var(--card);border:1px solid var(--chat-control-border);border-radius:8px}
.chat-view .chat-worker-auto{display:inline-flex;align-items:center;gap:5px;width:auto;margin:0;color:var(--ink);font-size:13px;white-space:nowrap}
.chat-view .chat-worker-auto input,.chat-view .chat-worker-pool input{accent-color:#8064dc}
.chat-view .chat-worker-pool{display:flex;align-items:center;gap:6px 10px;min-width:0;min-inline-size:0;flex-wrap:wrap;margin:0;padding:0;border:0}
.chat-view .chat-worker-pool legend{float:left;margin-right:8px;padding:0}
.chat-view .chat-worker-pool label{display:inline-flex;align-items:center;gap:5px;margin:0;padding:5px 8px;color:var(--ink);background:var(--chat-panel);border:1px solid var(--chat-border);border-radius:999px;font-size:12.5px;white-space:nowrap}
.chat-view .chat-worker-pool label:has(input:checked){color:var(--ink);background:var(--chat-accent-soft);border-color:var(--accent)}
.chat-view .chat-clean{flex:0 0 auto;margin-left:auto;min-height:36px;padding:6px 10px;color:var(--accent);background:transparent;border:1px solid var(--chat-control-border);border-radius:8px}
.chat-view .chat-composer-controls.chat-composer-input{display:flex;align-items:center;flex-wrap:nowrap;gap:8px;min-width:0;min-height:56px;margin-top:0;padding:6px;background:var(--chat-panel);border:1px solid var(--chat-control-border);border-radius:12px}
.chat-view .chat-composer-input .chat-attach{display:inline-flex;align-items:center;justify-content:center;flex:0 0 38px;width:38px;height:38px;min-width:38px;padding:0;overflow:hidden;color:var(--ink);background:transparent;border:1px solid var(--chat-control-border);border-radius:9px;font-size:0}
.chat-view .chat-composer-input .chat-attach::before{content:"";width:9px;height:15px;border:2px solid currentColor;border-radius:6px;transform:rotate(35deg)}
.chat-view .chat-attachment-count{flex:0 0 auto;white-space:nowrap;font-size:12px;color:var(--muted)}
.chat-view .chat-composer-input textarea#chat-input{flex:1 1 auto;min-width:0;min-height:40px;max-height:160px;margin:0;padding:7px 5px;resize:vertical;color:var(--ink);background:transparent;border:0;box-shadow:none;font-size:14px;line-height:1.4}
.chat-view .chat-composer-input .chat-send{flex:0 0 auto;min-width:76px;min-height:40px;margin:0;padding:8px 15px;color:#fff;background:linear-gradient(135deg,#7042c4,#5730a8);border:0;border-radius:9px;font-weight:700}
.chat-view .chat-composer-status,.chat-view .chat-attachments,.chat-view .chat-routing-notice,.chat-view .chat-clean-preview{width:100%;min-width:0}
.chat-view .chat-composer-status:empty{min-height:0;margin:0;padding:0}
.chat-view .chat-attachments:empty{display:none}
.chat-view .chat-composer-footer{display:flex;align-items:center;justify-content:space-between;gap:5px 12px;flex-wrap:wrap;margin-top:6px;color:var(--muted);font-size:12px}
.chat-view .chat-composer-footer .chat-clean-row{flex:1 1 auto;margin:0}
.chat-view .chat-composer-footer .chat-send-note{flex:0 1 auto;width:auto;margin:0;text-align:right}
@media(max-width:720px){.chat-view .chat-composer-toolbar{align-items:flex-start;gap:8px}.chat-view .chat-composer-profiles{flex-wrap:wrap}.chat-view .chat-worker-pool{flex-wrap:wrap}.chat-view .chat-clean{margin-left:auto}.chat-view .chat-composer-controls.chat-composer-input{display:grid;grid-template-columns:38px minmax(0,1fr) auto;gap:6px}.chat-view .chat-composer-input .chat-attach{grid-column:1;grid-row:1}.chat-view .chat-composer-input .chat-attachment-count{grid-column:2;grid-row:1}.chat-view .chat-composer-input textarea#chat-input{grid-column:1 / 3;grid-row:2;width:100%}.chat-view .chat-composer-input .chat-send{grid-column:3;grid-row:2}.chat-view .chat-composer-footer .chat-send-note{text-align:left}}
.chat-view button:focus-visible,.chat-view input:focus-visible,.chat-view textarea:focus-visible,.chat-view select:focus-visible,.chat-view [tabindex]:focus-visible{outline:2px solid var(--chat-accent);outline-offset:2px}
@media(max-width:640px){
 .chat-view .chat-head{padding:8px 10px;gap:8px}.chat-view .chat-head h2{font-size:22px}.chat-view .chat-head-actions{margin-left:0}
 .chat-view .orch-search{margin:8px 8px 0}.chat-view .chat-messages{margin:8px;padding:9px}.chat-view .chat-composer{margin:8px;padding:10px;gap:8px}
 .chat-view .chat-msg.from-system{grid-template-columns:minmax(0,1fr);gap:5px}.chat-view .chat-msg.from-system .chat-msg-head{padding:0}.chat-view .chat-msg.from-system .chat-text{border-left:0;border-top:1px solid var(--chat-border);padding:6px 0 0}
 .chat-view #chat-send{margin-left:auto}
}
@media(max-height:620px) and (min-width:641px){.chat-view .chat-head{padding-top:7px;padding-bottom:7px}.chat-view .chat-messages{margin-top:7px;padding:8px}.chat-view .chat-composer{margin-top:7px;margin-bottom:8px;padding:10px;gap:7px}}
'@
}
