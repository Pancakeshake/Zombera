# OrchUsagePageChatCss.ps1 - Chat view styles. Reuses the page tokens; no external asset.
. (Join-Path $PSScriptRoot 'OrchUsagePageChatSidebarCss.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatComposerCss.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatLogo.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatPrototypeCss.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatAskScript.ps1')
if ([IO.File]::Exists((Join-Path $PSScriptRoot 'OrchUsagePageChatResultsCss.ps1'))) {
    . (Join-Path $PSScriptRoot 'OrchUsagePageChatResultsCss.ps1')
}
function Get-OrchUsageChatCss {
    $css = @'
.chat-view{position:relative;display:grid;grid-template-columns:var(--chat-sidebar-w,292px) minmax(0,1fr);
  border:1px solid var(--border);border-radius:12px;overflow:hidden;background:var(--card);
  height:clamp(560px,calc(100vh - 250px),880px);min-height:0}
.chat-sidebar{display:flex;flex-direction:column;min-height:0;background:var(--soft);border-right:1px solid var(--border)}
.chat-side-head{display:flex;align-items:center;justify-content:space-between;gap:8px;padding:12px 12px 6px}
.chat-side-head .label{font-size:10px;letter-spacing:.11em;text-transform:uppercase;color:var(--muted);font-weight:700}
.chat-pinned{flex:none;margin:0 8px 6px;border:1px solid var(--border);border-radius:10px;background:var(--card);
  box-shadow:inset 3px 0 0 var(--accent);padding:6px 6px 7px}
.chat-pinned-head{font-size:9.5px;letter-spacing:.1em;text-transform:uppercase;color:var(--muted);font-weight:700;padding:1px 6px 4px}
.chat-pinned-row .chat-tree-row{padding-left:0!important}
.chat-pinned-row .chat-collapse{margin-right:4px}
.chat-pinned-row .chat-row-title{white-space:normal;overflow:visible;text-overflow:clip;line-height:1.35}
.chat-pinned-row .chat-row{background:transparent}
.chat-pinned-row .chat-row[aria-current="true"]{background:var(--soft)}
.chat-filter{width:calc(100% - 20px);margin:0 10px 8px;border:1px solid var(--border);border-radius:8px;
  background:var(--card);color:var(--ink);padding:6px 9px;font:inherit;font-size:12px}
.chat-filter:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
.chat-groups{flex:1;min-height:0;overflow:auto;padding:0 8px 14px}
.chat-group{margin:4px 0 8px}
.chat-group-title{font-size:9.5px;letter-spacing:.1em;text-transform:uppercase;color:var(--muted);
  font-weight:700;padding:6px 6px 3px}
.chat-row{display:grid;grid-template-columns:auto minmax(0,1fr) auto;gap:5px;align-items:center;width:100%;min-width:0;overflow:hidden;
  border:0;border-radius:8px;background:transparent;color:inherit;font:inherit;text-align:left;
  padding:5px 6px;cursor:pointer}
.chat-row:hover{background:var(--card)}
.chat-row[aria-current="true"]{background:var(--card);box-shadow:inset 2px 0 0 var(--accent)}
.chat-row:focus-visible{outline:2px solid var(--accent);outline-offset:-1px}
.chat-dot{display:inline-block;width:8px;height:8px;border-radius:50%;background:var(--muted);flex:none}
.chat-dot.working{background:var(--green)}
.chat-dot.waiting{background:var(--amber)}
.chat-dot.idle{background:var(--muted)}
.chat-row-title{font-size:12px;font-weight:600;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;min-width:60px}
.chat-row-side{display:flex;align-items:center;gap:4px;font-size:9.5px;color:var(--muted);white-space:nowrap;flex:0 1 auto;overflow:hidden;max-width:74px;justify-content:flex-end}
.chat-row-side .chat-state-word{overflow:hidden;text-overflow:ellipsis}
.chat-carrier{border:1px solid var(--border);border-radius:999px;padding:0 5px;font-size:9.5px;
  font-weight:700;letter-spacing:.03em;text-transform:lowercase}
.chat-carrier.claude{color:var(--amber);border-color:var(--amber)}
.chat-carrier.deepseek{color:var(--green);border-color:var(--green)}
.chat-carrier.codex{color:var(--accent);border-color:var(--accent)}
.chat-carrier.antigravity{color:#7cc4ff;border-color:#7cc4ff}
.chat-when{font-variant-numeric:tabular-nums}
.chat-unread{min-width:15px;height:15px;padding:0 4px;border-radius:999px;background:var(--accent);
  color:var(--bg);font-size:9.5px;font-weight:700;line-height:15px;text-align:center}
.chat-side-note{margin:auto 12px 10px;color:var(--muted);font-size:11px;border-top:1px solid var(--grid);padding-top:8px}
.chat-main{display:flex;flex-direction:column;min-width:0;min-height:0}
.chat-head{display:flex;align-items:center;flex-wrap:wrap;gap:10px;padding:10px 14px;border-bottom:1px solid var(--border);
  background:var(--card)}
.chat-head-toggle{display:inline-flex;align-items:center;gap:5px;flex:none;margin-right:4px;border:1px solid var(--border);border-radius:7px;background:var(--card);color:var(--muted);font:inherit;font-size:10px;padding:3px 7px;cursor:pointer}
.chat-head-toggle:hover,.chat-head-toggle:focus-visible{color:var(--ink);outline:2px solid var(--accent);outline-offset:1px}
.chat-head-toggle-text{display:none;font-size:12px;font-weight:650;color:var(--ink);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;max-width:52vw}
.chat-head[data-collapsed="true"]{padding:3px 10px;gap:0;min-height:0}
.chat-head[data-collapsed="true"]>:not(.chat-head-toggle){display:none}
.chat-head[data-collapsed="true"] .chat-head-toggle-text{display:inline}
.chat-head-status{flex:1 0 100%;display:flex;align-items:center;gap:8px;color:var(--muted);font-size:10.5px}
.chat-head-status[hidden]{display:none}
.chat-head-offline{color:var(--amber)}
.chat-head-age{font-variant-numeric:tabular-nums}
.chat-head-offline[hidden],.chat-head-age[hidden]{display:none}
.chat-head-text{min-width:0;flex:1}
.chat-head h2{margin:0;font-size:15px;font-weight:700;letter-spacing:.01em;overflow:hidden;
  text-overflow:ellipsis;white-space:nowrap}
.chat-head-meta{display:flex;align-items:center;gap:8px;margin-top:2px;flex-wrap:wrap}
.chat-branch{color:var(--muted);font-size:11px;overflow-wrap:anywhere}
.chat-progress-status{color:var(--muted);font-size:10px;line-height:1.3}
.chat-jump-latest{align-self:center;border:1px solid var(--border);border-radius:999px;background:var(--panel);
  color:var(--text);font-size:11px;padding:4px 10px;margin:3px 0;cursor:pointer}
.chat-jump-latest[hidden]{display:none}
.chat-progress-group{border:1px solid var(--border);border-radius:10px;background:var(--panel-2,#171b25);padding:8px 10px}
.chat-progress-summary{display:flex;align-items:center;gap:6px;flex-wrap:wrap;cursor:pointer;list-style:none;color:var(--muted);font-size:10px}
.chat-progress-summary::-webkit-details-marker{display:none}
.chat-progress-summary::before{content:"›";font-size:15px;line-height:1;color:var(--muted)}
.chat-progress-group[open]>.chat-progress-summary::before{content:"⌄"}
.chat-progress-latest{flex:1 1 100%;color:var(--text);font-size:12px;line-height:1.45;white-space:pre-wrap;overflow-wrap:anywhere}
.chat-progress-history{display:flex;flex-direction:column;gap:7px;margin-top:8px}
.chat-progress-retry{margin-top:6px;border:1px solid var(--border);border-radius:6px;background:transparent;color:var(--text);font-size:10px;padding:3px 7px;cursor:pointer}
.chat-state-pill{display:inline-flex;align-items:center;gap:4px;border:1px solid var(--border);border-radius:999px;
  padding:0 7px;font-size:10px;font-weight:700;letter-spacing:.04em;color:var(--muted)}
.chat-state-pill.working{color:var(--green);border-color:var(--green)}
.chat-state-pill.waiting{color:var(--amber);border-color:var(--amber)}
.chat-head-actions{display:flex;align-items:center;gap:6px}
.chat-icon-btn{border:1px solid var(--border);background:var(--card);color:var(--ink);border-radius:7px;
  width:28px;height:28px;line-height:1;font:inherit;font-size:14px;cursor:pointer;padding:0}
.chat-icon-btn:hover{border-color:var(--accent)}
.chat-menu{display:none}
.chat-handoff-panel{border-bottom:1px solid var(--border);background:var(--soft);padding:8px 14px;max-height:190px;overflow:auto}
.chat-handoff-head{display:flex;align-items:center;justify-content:space-between;gap:8px;margin-bottom:5px}
.chat-handoff-head .label{font-size:10px;letter-spacing:.11em;text-transform:uppercase;color:var(--muted);font-weight:700}
.chat-handoff-panel pre{margin:0;white-space:pre-wrap;overflow-wrap:anywhere;
  font:11.5px/1.5 Consolas,"Cascadia Mono",monospace;color:var(--ink)}
.chat-board-wrap{border-bottom:1px solid var(--grid);padding:10px 14px;max-height:210px;overflow:auto}
.chat-board{display:grid;grid-template-columns:repeat(auto-fill,minmax(158px,1fr));gap:8px}
.chat-card{display:block;width:100%;text-align:left;border:1px solid var(--border);border-radius:9px;
  background:var(--soft);color:inherit;font:inherit;padding:7px 9px;cursor:pointer}
.chat-card:hover{border-color:var(--accent)}
.chat-card:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
.chat-card.state-working{border-left:3px solid var(--green)}
.chat-card.state-waiting{border-left:3px solid var(--amber)}
.chat-card.state-idle{border-left:3px solid var(--muted)}
.chat-card-top{display:flex;align-items:center;gap:6px;min-width:0}
.chat-card-title{font-size:12px;font-weight:650;overflow:hidden;text-overflow:ellipsis;white-space:nowrap;flex:1}
.chat-card-status{color:var(--muted);font-size:10.5px;margin-top:3px;overflow:hidden;text-overflow:ellipsis;
  white-space:nowrap}
.chat-card-wait{color:var(--amber);font-size:10.5px;margin-top:2px;overflow-wrap:anywhere}
.chat-messages{flex:1;min-height:0;overflow:auto;padding:14px 16px;display:flex;flex-direction:column;gap:9px}
.chat-msg{max-width:86%;border:1px solid var(--border);border-radius:11px;padding:7px 10px;background:var(--soft)}
.chat-msg.from-user{align-self:flex-end;background:var(--accent);border-color:var(--accent);color:var(--bg)}
.chat-msg.from-deepseek,.chat-msg.from-claude,.chat-msg.from-antigravity,.chat-msg.from-grandplan{align-self:flex-start}
.chat-msg.from-system{align-self:center;max-width:96%;background:transparent;border:0;border-left:2px solid var(--border);
  border-radius:0;color:var(--muted);padding:2px 8px}
.chat-msg.from-grandplan{border-left:3px solid var(--accent)}
.chat-msg-head{display:flex;align-items:center;gap:6px;flex-wrap:wrap;font-size:9.5px;letter-spacing:.03em;
  color:var(--muted);margin-bottom:3px}
.chat-msg.from-user .chat-msg-head{color:var(--bg);opacity:.82}
.chat-route-tag{border:1px solid currentColor;border-radius:999px;padding:0 5px;font-weight:700;text-transform:lowercase}
.chat-msg .chat-text{white-space:pre-wrap;overflow-wrap:anywhere;font-size:12.8px;line-height:1.5}
.chat-msg.from-system .chat-text{font-size:11.5px}
.chat-rundir,.chat-ref{border:0;background:transparent;color:inherit;font:inherit;font-size:10px;
  text-decoration:underline;cursor:pointer;padding:0;opacity:.85}
.chat-rundir{font-family:Consolas,"Cascadia Mono",monospace}
.chat-ref{color:var(--accent)}
.chat-pending{padding:4px 16px 10px;color:var(--amber);font-size:11.5px;font-weight:650}
.chat-composer{border-top:1px solid var(--border);padding:9px 12px 10px;background:var(--card)}
.chat-composer textarea{width:100%;min-height:52px;max-height:170px;resize:vertical;border:1px solid var(--border);
  border-radius:9px;background:var(--card);color:var(--ink);padding:8px 10px;font:inherit;font-size:13px}
.chat-composer textarea:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
.chat-composer-row{display:flex;align-items:center;gap:8px;flex-wrap:wrap;margin-top:7px}
.chat-route-label{font-size:10px;letter-spacing:.09em;text-transform:uppercase;color:var(--muted);font-weight:700}
.chat-composer select{border:1px solid var(--border);border-radius:7px;background:var(--card);color:var(--ink);
  padding:4px 7px;font:inherit;font-size:12px}
.chat-send-note{margin-left:auto;color:var(--muted);font-size:11px;min-height:15px;text-align:right;flex:1 1 140px}
.chat-empty{color:var(--muted);font-size:12px;padding:6px 0}
.sr-only{position:absolute;width:1px;height:1px;padding:0;margin:-1px;overflow:hidden;clip:rect(0,0,0,0);white-space:nowrap;border:0}
.provider-mark{display:inline-flex;align-items:center;justify-content:center;width:16px;height:16px;flex:none;
  color:var(--muted);vertical-align:middle}
.provider-mark svg{width:14px;height:14px;display:block}
.provider-mark.driver-claude{color:var(--amber)}
.provider-mark.driver-deepseek{color:var(--green)}
.provider-mark.driver-qwen{color:var(--blue)}
.provider-mark.driver-codex{color:var(--accent)}
.provider-mark.driver-antigravity{color:#7cc4ff}
.chat-head-mark{width:18px;height:18px}
.chat-tree-node{position:relative;overflow:hidden}
.chat-tree-row{display:flex;align-items:center;gap:2px;min-width:0;max-width:100%}
.chat-tree-row .chat-row{flex:1 1 0;min-width:0;grid-template-columns:auto auto minmax(0,1fr) auto;padding-left:0}
.chat-collapse,.chat-collapse-spacer{width:16px;height:22px;flex:none;border:0;background:transparent;color:var(--muted);
  font:inherit;font-size:10px;line-height:1;cursor:pointer;padding:0}
.chat-collapse:hover{color:var(--ink)}
.chat-collapse-spacer{display:inline-block}
.chat-archived-toggle{display:flex;align-items:center;gap:5px;margin:0 12px 8px;color:var(--muted);font-size:11px}
.chat-archived-toggle input{accent-color:var(--accent)}
.chat-error{margin:0 10px 8px;border:1px solid var(--red);border-radius:8px;padding:6px 8px;color:var(--red);
  background:transparent;font-size:11px;overflow-wrap:anywhere}
.chat-actions-off{margin:0 10px 8px;color:var(--amber);font-size:10.5px}
.chat-action-wrap{position:relative;flex:none}
.chat-action-toggle{width:22px;height:22px;font-size:14px;border-color:transparent;background:transparent}
.chat-action-menu{position:absolute;right:0;top:24px;z-index:9;min-width:150px;border:1px solid var(--border);
  border-radius:8px;background:var(--card);box-shadow:0 8px 24px rgba(0,0,0,.28);padding:4px;display:flex;flex-direction:column;gap:2px}
.chat-action{display:block;width:100%;text-align:left;border:0;border-radius:6px;background:transparent;color:inherit;
  font:inherit;font-size:11.5px;padding:5px 7px;cursor:pointer}
.chat-action:hover{background:var(--soft)}
.chat-action:disabled{color:var(--muted);cursor:not-allowed}
.chat-action-note{color:var(--amber);font-size:10px;padding:4px 7px;max-width:180px}
.chat-run-kids{display:block;color:var(--green);font-size:10px;padding:1px 0 3px 22px}
.chat-archived-tag{color:var(--muted);font-size:9px;border:1px solid var(--border);border-radius:999px;padding:0 4px;flex:none}
.chat-dot.running{background:var(--green)}
.chat-dot.archived{background:var(--muted);opacity:.55}
.chat-state-word{text-transform:lowercase}
.chat-composer-target{font-size:10px;letter-spacing:.08em;text-transform:uppercase;color:var(--muted);
  font-weight:700;margin-bottom:4px}
.chat-msg{margin:0;max-width:86%}
.chat-msg.from-user{align-self:flex-end;margin-left:auto;margin-right:0}
.chat-msg.from-deepseek,.chat-msg.from-claude,.chat-msg.from-qwen,.chat-msg.from-codex,.chat-msg.from-antigravity,.chat-msg.from-grandplan{
  align-self:flex-start;margin-left:0;margin-right:auto}
.chat-msg.from-system{align-self:flex-start;margin-left:0;margin-right:auto;max-width:86%;background:transparent;
  border:0;border-left:2px solid var(--border);border-radius:0;color:var(--muted);padding:2px 8px}
.chat-msg-head .provider-mark{width:14px;height:14px;margin-right:1px}
.chat-delivery{text-transform:lowercase}
/* T22: sidebar switch, topic groups, provider badges, older note and read-only rows. */
.chat-side-switch{display:flex;align-items:center;gap:3px;margin:0 10px 8px;padding:2px;
  border:1px solid var(--border);border-radius:8px;background:var(--card)}
.chat-view-btn{flex:1;min-width:0;border:0;border-radius:6px;background:transparent;color:var(--muted);
  font:inherit;font-size:11px;font-weight:650;line-height:1.35;padding:4px 6px;cursor:pointer;
  white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
.chat-view-btn:hover{color:var(--ink);background:var(--soft)}
.chat-view-btn[aria-pressed="true"]{background:var(--accent);color:var(--bg)}
.chat-view-btn:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
.chat-topic{margin:2px 0 4px}
.chat-topic-head{display:flex;align-items:center;gap:5px;width:100%;border:0;border-radius:7px;
  background:transparent;color:var(--muted);font:inherit;font-size:9.5px;font-weight:700;
  letter-spacing:.09em;text-transform:uppercase;text-align:left;padding:5px 6px;cursor:pointer}
.chat-topic-head:hover{background:var(--card);color:var(--ink)}
.chat-topic-head:focus-visible{outline:2px solid var(--accent);outline-offset:-1px}
.chat-topic-caret{flex:none;width:10px;color:var(--muted);font-size:9px;line-height:1;text-align:center}
.chat-topic-label{flex:1;min-width:0;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.chat-topic-count{flex:none;min-width:16px;height:15px;padding:0 5px;border:1px solid var(--border);
  border-radius:999px;color:var(--muted);font-size:9.5px;font-weight:700;line-height:13px;
  text-align:center;letter-spacing:0;text-transform:none;font-variant-numeric:tabular-nums}
.chat-topic-running{flex:none;border:1px solid var(--green);border-radius:999px;padding:0 5px;
  color:var(--green);font-size:9px;font-weight:700;line-height:13px;letter-spacing:.02em;text-transform:none}
.chat-topic-rows{padding:1px 0 3px}
/* Topic rows also carry the text provider badge, so flex them instead of the
   inherited grid tracks (a fifth grid child would wrap onto its own row). */
.chat-topic-rows .chat-row{display:flex;align-items:center;gap:5px;min-width:0;overflow:hidden}
.chat-topic-rows .chat-row-title{flex:1 1 72px;min-width:56px}
.chat-topic-rows[hidden]{display:none}
.chat-topic-running[hidden]{display:none}
.chat-provider{flex:none;border:1px solid currentColor;border-radius:999px;padding:0 4px;
  color:var(--muted);font-size:8.5px;font-weight:700;line-height:13px;letter-spacing:.02em;text-transform:lowercase}
.chat-media img,.chat-highlight-image img{height:auto;max-width:100%;aspect-ratio:16/10;object-fit:contain}
.chat-provider.claude{color:var(--amber)}
.chat-provider.deepseek{color:var(--green)}
.chat-provider.qwen{color:var(--blue)}
.chat-provider.codex{color:var(--accent)}
.chat-provider.antigravity{color:#7cc4ff}
.chat-older-toggle{display:flex;align-items:center;gap:5px;margin:0 12px 8px;color:var(--muted);font-size:11px}
.chat-older-toggle input{accent-color:var(--accent)}
.chat-cap-note{margin:0 10px 6px;color:var(--muted);font-size:10.5px;line-height:1.4}
.chat-head-meta .chat-related{flex:1 0 100%;min-width:0;margin-top:1px;color:var(--muted);font-size:10.5px;
  line-height:1.4;overflow-wrap:anywhere}
.chat-related[hidden]{display:none}
.chat-row[data-readonly="true"]{opacity:.72;outline:1px dashed var(--border);outline-offset:-1px}
.chat-row[data-readonly="true"]:hover{opacity:.88}
.chat-row[data-readonly="true"]:focus-visible{outline:2px solid var(--accent);outline-offset:-1px}
@media (max-width:760px){
  .chat-side-switch{margin:8px 10px;padding:3px}
  .chat-view-btn{font-size:11.5px;padding:6px 4px}
  .chat-topic-head{font-size:10px;letter-spacing:.07em;padding:8px 6px}
  .chat-topic-caret{width:12px;font-size:11px}
}
@media (max-width:980px){.chat-view{grid-template-columns:var(--chat-sidebar-w,218px) minmax(0,1fr)}}
@media (max-width:760px){
  .chat-view{grid-template-columns:minmax(0,1fr);height:calc(100vh - 190px)}
  .chat-sidebar{display:none;position:absolute;top:0;bottom:0;z-index:6;width:min(84vw,310px);
    box-shadow:0 12px 32px rgba(0,0,0,.32)}
  .chat-sidebar{left:0;border-right:1px solid var(--border)}
  .chat-view.chat-sidebar-open .chat-sidebar{display:flex}
  .chat-menu{display:inline-flex}
  .chat-msg{max-width:94%}
  .chat-head{padding:8px 10px}
}
body.tab-chat{overflow:hidden}
body.tab-chat .wrap{padding:0 20px}
body.tab-chat main{height:100vh;display:flex;flex-direction:column;min-height:0}
body.tab-chat .tabs{flex:none;margin:8px 0 10px}
body.tab-chat #panel-chat{flex:1;min-height:0;display:flex}
body.tab-chat #panel-chat[hidden]{display:none}
body.tab-chat #panel-chat .chat-view{height:100%;width:100%}
body.tab-chat footer{display:none}
@media (max-width:760px){body.tab-chat .wrap{padding:0 10px}body.tab-chat .tabs{margin:6px 0 8px}}
@media (max-width:480px){body.tab-chat .wrap{padding:0 8px}}
/* Chat console v2: media and provider marks. */
.chat-media{margin:8px 0 2px;max-width:min(100%,420px)}
.chat-media a{display:block;line-height:0;border:1px solid var(--border);border-radius:8px;overflow:hidden;background:rgba(0,0,0,.18)}
.chat-media img{display:block;width:100%;height:auto;max-height:320px;object-fit:contain}
.chat-media figcaption,.chat-media-static,.chat-media-placeholder{margin-top:3px;color:var(--muted);font-size:10.5px;overflow-wrap:anywhere}
.chat-media-gen{color:var(--green);font-size:11px;margin-top:3px;overflow-wrap:anywhere}
.chat-media-static{border:1px dashed var(--border);border-radius:6px;padding:5px 7px}
.chat-media-placeholder{color:#c9a66b}
.chat-feed-provider{margin-left:6px;font-size:10px;letter-spacing:.04em;text-transform:lowercase;color:var(--muted)}
.chat-feed-provider.codex{color:#9ad0c2}.chat-feed-provider.claude{color:#d6b48a}.chat-feed-provider.deepseek{color:#8fb6e8}.chat-feed-provider.antigravity{color:#7cc4ff}
.chat-feed-provider.codex,.chat-feed-provider.antigravity{text-transform:none}
.chat-ops-icon.ico{display:inline-block;background-size:15px 15px;background-position:center;background-repeat:no-repeat;vertical-align:middle;margin:0}
.chat-agent-mark-neutral{display:inline-flex;align-items:center;justify-content:center;width:15px;height:15px;flex:none;border:1px solid var(--border);border-radius:50%;background:var(--panel);color:var(--muted)}
/* Unverified desktop/log activity is distinct from a verified running bridge. */
.chat-dot.activity{background:#c9a66b;box-shadow:0 0 0 2px rgba(201,166,107,.18)}
.chat-state-pill.activity{border-color:rgba(201,166,107,.45);color:#d8bb86}
.chat-row.state-activity .chat-state-word{color:#c9a66b}
'@
    if (Test-Path function:Get-OrchUsageChatSidebarCss) {
        $css += "`r`n" + (Get-OrchUsageChatSidebarCss)
    }
    if (Test-Path function:Get-OrchUsageChatProviderCss) {
        $css += "`r`n" + (Get-OrchUsageChatProviderCss)
    }
    if (Test-Path function:Get-OrchUsageChatComposerCss) {
        $css += "`r`n" + (Get-OrchUsageChatComposerCss)
    }
    if (Test-Path function:Get-OrchUsageChatResultCardsCss) {
        $css += "`r`n" + (Get-OrchUsageChatResultCardsCss)
    }
    if (Test-Path function:Get-OrchUsageChatSearchCss) {
        $css += "`r`n" + (Get-OrchUsageChatSearchCss)
    }
    if (Test-Path function:Get-OrchUsageChatAskCss) { $css += "`r`n" + (Get-OrchUsageChatAskCss) }
    $css += "`r`n" + (Get-OrchUsagePageChatPrototypeCss)
    return $css
}
