# OrchUsagePageChatSidebarScript.ps1 - Chat sidebar collapse and draggable width.
# A separate page script so OrchUsagePageChatScript.ps1 stays under 500 lines.
function Get-OrchUsageChatSidebarScript {
@'
(function(){
"use strict";
var SIDEBAR_KEY="orch.chatSidebarW",SIDEBAR_MIN=180,SIDEBAR_HARD_MAX=640,SIDEBAR_DEFAULT=250;
/* T22b width helpers:start */
function clampSidebarWidth(raw,maxPx,defaultPx){
  var fallback=Number(defaultPx);
  if(!isFinite(fallback)||fallback<=0){fallback=SIDEBAR_DEFAULT;}
  var text=(raw===null||typeof raw==="undefined")?"":String(raw).replace(/^\s+|\s+$/g,"");
  if(!text){return fallback;}
  var n=Number(text);
  if(!isFinite(n)||n<=0){return fallback;}
  var hi=Number(maxPx);
  if(!isFinite(hi)||hi<SIDEBAR_MIN){hi=SIDEBAR_MIN;}
  return Math.round(Math.min(hi,Math.max(SIDEBAR_MIN,n)));
}
function readSidebarWidth(store,maxPx,defaultPx){
  var raw=null;
  try{raw=store&&store.getItem?store.getItem("orch.chatSidebarW"):null;}catch(e){raw=null;}
  return clampSidebarWidth(raw,maxPx,defaultPx);
}
/* T22b width helpers:end */
function isNarrow(){
  try{return !!(window.matchMedia&&window.matchMedia("(max-width:760px)").matches);}catch(e){return false;}
}
function defaultWidth(){
  try{return window.matchMedia&&window.matchMedia("(max-width:980px)").matches?218:SIDEBAR_DEFAULT;}catch(e){return SIDEBAR_DEFAULT;}
}
function maxWidth(){
  var view=document.getElementById("chat-view"),w=0;
  if(view&&view.getBoundingClientRect){w=Number(view.getBoundingClientRect().width);}
  if(!isFinite(w)||w<=0){w=Number(window.innerWidth)||0;}
  if(!isFinite(w)||w<=0){return SIDEBAR_HARD_MAX;}
  return Math.max(SIDEBAR_MIN,Math.min(SIDEBAR_HARD_MAX,Math.floor(w*0.6)));
}
function readStore(){
  try{return window.localStorage;}catch(e){return null;}
}
function readStored(){
  try{return readSidebarWidth(readStore(),maxWidth(),defaultWidth());}catch(e){return defaultWidth();}
}
function writeStored(value){
  try{
    var store=window.localStorage;
    if(value===null||typeof value==="undefined"){store.removeItem(SIDEBAR_KEY);}
    else{store.setItem(SIDEBAR_KEY,String(value));}
  }catch(e){}
}
function currentWidth(){
  var view=document.getElementById("chat-view"),handle=document.getElementById("chat-sidebar-resizer"),w=0;
  if(view&&window.getComputedStyle){w=parseFloat(window.getComputedStyle(view).getPropertyValue("--chat-sidebar-w"));}
  if(!isFinite(w)||w<=0){w=parseFloat(handle?handle.getAttribute("aria-valuenow"):"");}
  if(!isFinite(w)||w<=0){w=defaultWidth();}
  return w;
}
function setWidth(px,persist){
  var view=document.getElementById("chat-view"),handle=document.getElementById("chat-sidebar-resizer");
  if(!view||!handle){return;}
  var hi=maxWidth(),w=clampSidebarWidth(px,hi,defaultWidth());
  view.style.setProperty("--chat-sidebar-w",w+"px");
  handle.setAttribute("aria-valuemin",String(SIDEBAR_MIN));
  handle.setAttribute("aria-valuemax",String(hi));
  handle.setAttribute("aria-valuenow",String(w));
  if(persist){writeStored(w);}
}
function applyWidth(){
  var view=document.getElementById("chat-view"),handle=document.getElementById("chat-sidebar-resizer");
  if(!view||!handle){return;}
  if(isNarrow()){
    view.style.removeProperty("--chat-sidebar-w");
    handle.setAttribute("aria-valuenow",String(defaultWidth()));
    return;
  }
  setWidth(readStored(),false);
}
function resetWidth(){
  writeStored(null);
  var view=document.getElementById("chat-view");
  if(view){view.style.removeProperty("--chat-sidebar-w");}
  applyWidth();
}
function endDrag(view,handle,id,move,end){
  handle.removeEventListener("pointermove",move);
  handle.removeEventListener("pointerup",end);
  handle.removeEventListener("pointercancel",end);
  try{handle.releasePointerCapture(id);}catch(e){}
  handle.removeAttribute("data-dragging");
  view.classList.remove("chat-sidebar-resizing");
}
function startDrag(view,handle,ev){
  var startX=ev.clientX,startW=currentWidth();
  function move(e){
    if(e.pointerId!==ev.pointerId){return;}
    setWidth(startW+(e.clientX-startX),true);
    if(e.preventDefault){e.preventDefault();}
  }
  function end(e){
    if(typeof e.pointerId!=="undefined"&&e.pointerId!==ev.pointerId){return;}
    endDrag(view,handle,ev.pointerId,move,end);
  }
  handle.addEventListener("pointermove",move);
  handle.addEventListener("pointerup",end);
  handle.addEventListener("pointercancel",end);
}
function wrapLive(){
  var prior=window.__orchChatLive;
  if(typeof prior!=="function"||prior.__orchSidebarResize){return;}
  var wrapped=function(next){var result=prior.apply(this,arguments);applyWidth();return result;};
  wrapped.__orchSidebarResize=true;
  window.__orchChatLive=wrapped;
}
function wrapRerender(){
  var prior=window.__orchChatSidebarRerender;
  if(typeof prior!=="function"||prior.__orchSidebarResize){return;}
  var wrapped=function(){var result=prior.apply(this,arguments);applyWidth();return result;};
  wrapped.__orchSidebarResize=true;
  window.__orchChatSidebarRerender=wrapped;
}
function syncVisibilityControls(view,menu){
  if(!menu){return;}
  var narrow=isNarrow(),collapsed=view.classList.contains("chat-sidebar-collapsed"),open=narrow?view.classList.contains("chat-sidebar-open"):!collapsed;
  menu.setAttribute("aria-controls","chat-sidebar");menu.setAttribute("aria-expanded",open?"true":"false");
  menu.setAttribute("aria-label",narrow?(open?"Close chat list":"Open chat list"):(collapsed?"Show chats":"Hide chats"));
  menu.textContent=!narrow&&collapsed?"Chats":"☰";
}
function bindVisibilityControls(view){
  var menu=document.getElementById("chat-menu"),close=document.getElementById("chat-sidebar-close"),sidebar=document.getElementById("chat-sidebar");
  if(menu){
    menu.addEventListener("click",function(){
      if(!isNarrow()){
        view.classList.remove("chat-sidebar-open");
        var collapsed=view.classList.toggle("chat-sidebar-collapsed");syncVisibilityControls(view,menu);
        if(collapsed){menu.focus();}else{var filter=document.getElementById("chat-filter");if(filter&&filter.focus){filter.focus();}}
        return;
      }
      syncVisibilityControls(view,menu);
    });
  }
  if(close){close.addEventListener("click",function(){
    if(isNarrow()){syncVisibilityControls(view,menu);if(menu){menu.focus();}return;}
    view.classList.add("chat-sidebar-collapsed");syncVisibilityControls(view,menu);if(menu){menu.focus();}
  });}
  if(sidebar){sidebar.addEventListener("click",function(ev){var t=ev.target;if(t&&t.closest&&t.closest("[data-chat-name]")){syncVisibilityControls(view,menu);}});}
  syncVisibilityControls(view,menu);
}
function start(){
  var view=document.getElementById("chat-view");if(!view){return;}
  var handle=document.getElementById("chat-sidebar-resizer"),menu=document.getElementById("chat-menu");
  bindVisibilityControls(view);
  window.addEventListener("resize",function(){applyWidth();syncVisibilityControls(view,menu);});
  if(!handle){return;}
  applyWidth();
  handle.addEventListener("pointerdown",function(ev){
    if(isNarrow()||(typeof ev.button!=="undefined"&&ev.button!==0)){return;}
    try{handle.setPointerCapture(ev.pointerId);}catch(e){}
    handle.setAttribute("data-dragging","true");
    view.classList.add("chat-sidebar-resizing");
    startDrag(view,handle,ev);
    if(ev.preventDefault){ev.preventDefault();}
  });
  handle.addEventListener("keydown",function(ev){
    var step=0;
    if(ev.key==="ArrowLeft"){step=-16;}else if(ev.key==="ArrowRight"){step=16;}else{return;}
    setWidth(currentWidth()+step,true);
    if(ev.preventDefault){ev.preventDefault();}
  });
  handle.addEventListener("dblclick",function(ev){
    if(ev.preventDefault){ev.preventDefault();}
    resetWidth();
  });
  wrapLive();
  wrapRerender();
}
if(document.readyState==="loading"){document.addEventListener("DOMContentLoaded",start);}else{start();}
})();
'@
}
