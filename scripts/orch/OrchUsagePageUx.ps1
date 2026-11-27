function Get-OrchUsageUxScript {
 return @'
(function(){
"use strict";
if(!document.body||document.body.getAttribute("data-orch-ux")==="ready"){return;}
document.body.setAttribute("data-orch-ux","ready");
function labelFor(scroll){var node=scroll.parentNode;while(node&&node!==document.body){if(node.classList&&node.classList.contains("card")){var head=node.querySelector(".card-head");if(head&&head.textContent.trim()){return head.textContent.trim();}}if(node.tagName&&node.tagName.toLowerCase()==="details"){var summary=node.querySelector("summary");if(summary&&summary.textContent.trim()){return summary.textContent.trim()+" table";}}node=node.parentNode;}return "Scrollable table";}
function prepare(scroll){if(!scroll.classList||!scroll.classList.contains("table-scroll")){return;}if(!scroll.hasAttribute("role")){scroll.setAttribute("role","region");}if(!scroll.hasAttribute("tabindex")){scroll.setAttribute("tabindex","0");}if(!scroll.hasAttribute("aria-label")&&!scroll.hasAttribute("aria-labelledby")){scroll.setAttribute("aria-label",labelFor(scroll));}}
function prepareTree(root){if(root.nodeType===1){prepare(root);}if(root.querySelectorAll){var list=root.querySelectorAll(".table-scroll");for(var i=0;i<list.length;i++){prepare(list[i]);}}}
prepareTree(document.body);
if(window.MutationObserver){var observer=new MutationObserver(function(records){for(var i=0;i<records.length;i++){for(var j=0;j<records[i].addedNodes.length;j++){prepareTree(records[i].addedNodes[j]);}}});observer.observe(document.body,{childList:true,subtree:true});}
})();
'@
}
function Get-OrchUsageUxCss {
 return @'
.tabs-bar{display:flex;flex:none;align-items:center;flex-wrap:wrap;gap:4px 10px;border-bottom:1px solid var(--border);margin:6px 0 14px;padding-bottom:6px}
.tabs-bar .tabs{flex:0 1 auto;min-width:0;margin:0;border:0;flex-wrap:wrap;overflow:visible}
.tabs-bar .tabs [role=tab]{padding:7px 9px;font-size:12.5px}
.top-chips{display:flex;flex:1 1 320px;flex-wrap:wrap;gap:4px 5px;min-width:0;max-width:100%;align-content:center}
.top-chip{display:inline-flex;align-items:center;gap:4px;min-width:0;max-width:100%;border:1px solid var(--border);border-radius:999px;background:var(--soft);padding:2px 8px;font-size:10.5px;line-height:1.25}
.top-chip[data-quota-level="warn"]{border-color:var(--amber)}
.top-chip[data-quota-level="warn"] .top-chip-value{color:var(--amber)}
.top-chip[data-quota-level="crit"]{border-color:var(--red)}
.top-chip[data-quota-level="crit"] .top-chip-value{color:var(--red)}
.top-chip-key{display:inline-flex;align-items:center;gap:4px;min-width:0;color:var(--muted);white-space:nowrap}
.top-chip-label{min-width:0;overflow-wrap:anywhere}
.top-chip-value{min-width:0;color:var(--ink);font-weight:650;overflow-wrap:anywhere;font-variant-numeric:tabular-nums}
.top-chip .provider-mark,.top-chip .chat-ops-icon{width:13px;height:13px;flex:none}
.snapshot-age{display:grid;grid-template-columns:auto auto auto;align-items:center;gap:0 6px;flex:none;min-height:32px;min-width:0;margin-left:auto}
.snapshot-age .pill{font-variant-numeric:tabular-nums;white-space:nowrap;letter-spacing:0}
.theme-hdr{padding:5px 8px;font-size:13px;line-height:1;min-width:30px}
.refresh-status{grid-column:1/-1;max-width:260px;padding-bottom:4px;font-size:11px;overflow-wrap:anywhere;color:var(--muted)}
.refresh-status:empty{display:none}.refresh-status[data-refresh-state="error"]{color:var(--red)}
.provider-mark.provider-codex{background-color:#fff;border-radius:4px}
.ico-unity{background-color:#fff;border-radius:3px}
.table-scroll[role="region"]:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
button:focus-visible,a:focus-visible,input:focus-visible,select:focus-visible,textarea:focus-visible,summary:focus-visible{outline:2px solid var(--accent);outline-offset:2px}
.chat-progress-group{background:var(--soft)}.chat-progress-latest,.chat-progress-retry{color:var(--ink)}.chat-jump-latest{background:var(--card);color:var(--ink)}
.card,.card-head{min-width:0}.card-head{flex-wrap:wrap;overflow-wrap:anywhere}
@media(max-width:760px){.top-chips{flex-basis:100%}}
@media(max-width:640px){.wrap{padding-right:12px;padding-left:12px}.card{padding:12px}.card-head{gap:8px}}
@media(prefers-reduced-motion:reduce){*,*::before,*::after{animation-duration:.01ms!important;animation-iteration-count:1!important;scroll-behavior:auto!important;transition-duration:.01ms!important}}
'@
}
