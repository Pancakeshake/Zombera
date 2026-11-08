# OrchUsagePageTokenReload.ps1 - reload once when a restarted orch serve rejects the page token.
# Included early in the served page; it installs nothing on a file:// page or without a token.
function Get-OrchUsageTokenReloadScript {
@'
(function(){
"use strict";
var ctrl=null;
try{ctrl=window.__ORCH_CTRL__||null;}catch(e){ctrl=null;}
var token=(ctrl&&ctrl.token)?String(ctrl.token):"";
var proto="";
try{proto=String(location.protocol||"");}catch(e){proto="";}
if(!token||proto==="file:"){return;}
var AT_KEY="orchTokenReloadAt",DRAFT_KEY="orchTokenReloadDraft",WINDOW_MS=60000;
var HINT="server restarted - reload failed, press F5";
var reloadFired=false,hintShown=false;
function hintNode(id,anchorId,cls,after,fallbackSel){
  var node=null;
  try{node=document.getElementById(id);}catch(e){node=null;}
  if(node){return node;}
  node=document.createElement("span");node.id=id;node.className=cls||"";node.textContent="";
  var anchor=null;
  try{anchor=document.getElementById(anchorId);}catch(e){anchor=null;}
  if(anchor&&anchor.parentNode){
    if(after&&anchor.nextSibling){anchor.parentNode.insertBefore(node,anchor.nextSibling);}
    else{anchor.parentNode.appendChild(node);}
    return node;
  }
  var host=null;
  try{host=document.querySelector(fallbackSel||"");}catch(e){host=null;}
  if(!host&&document.body){host=document.body;node.style.cssText="position:fixed;top:4px;left:4px;z-index:9999";}
  if(host){host.appendChild(node);}
  return node;
}
function showHint(){
  if(hintShown){return;}
  hintShown=true;
  var node=hintNode("orch-token-reload-hint","live-pill","orch-token-reload-hint",true,"");
  if(node){node.textContent=HINT;}
}
function showReattach(names){
  var list=[],i;
  for(i=0;i<(names||[]).length;i++){var name=String(names[i]||"");if(name){list.push(name);}}
  if(!list.length){return;}
  var node=hintNode("orch-token-reload-reattach","chat-composer-status","chat-composer-status",true,".chat-composer");
  if(node){node.textContent="server restarted - re-attach: "+list.join(", ");}
}
function sameOriginApi(url){
  var u=String(url||"");
  if(!u||u.indexOf("//")===0){return false;}
  var origin="";
  try{origin=String(location.origin||"");}catch(e){origin="";}
  if(origin&&u.indexOf(origin+"/")===0){return u.indexOf(origin+"/api/")===0;}
  return u.indexOf("/api/")===0;
}
function requestUrl(args){
  var first=(args&&args.length)?args[0]:null;
  if(first&&typeof first==="object"&&first.url){return String(first.url);}
  return String(first||"");
}
function saveDraft(){
  var draft={};
  try{
    if(window.__ORCH_CHAT_DRAFT__&&window.__ORCH_CHAT_DRAFT__.get){draft=window.__ORCH_CHAT_DRAFT__.get()||{};}
    else{
      var input=document.getElementById("chat-input"),target=document.getElementById("chat-composer-target");
      draft={thread:target?String(target.getAttribute("data-chat-target")||""):"",text:input?String(input.value||""):"",attachments:[]};
    }
  }catch(e){draft={};}
  try{window.sessionStorage.setItem(DRAFT_KEY,JSON.stringify(draft));}catch(e){}
}
function restoreDraft(){
  var raw=null;
  try{raw=window.sessionStorage.getItem(DRAFT_KEY);}catch(e){return;}
  if(!raw){return;}
  var draft={};
  try{draft=JSON.parse(raw)||{};}catch(e){draft={};}
  try{
    if(window.__ORCH_CHAT_DRAFT__&&window.__ORCH_CHAT_DRAFT__.set){window.__ORCH_CHAT_DRAFT__.set(draft);}
    else{
      var input=document.getElementById("chat-input");
      if(input&&!String(input.value||"")&&typeof draft.text==="string"){input.value=draft.text;}
    }
  }catch(e){}
  try{window.sessionStorage.removeItem(DRAFT_KEY);}catch(e){}
  try{showReattach(draft.attachments);}catch(e){}
}
function tokenReload(){
  if(reloadFired){return;}
  reloadFired=true;
  var now=Date.now(),at=0;
  try{at=Number(window.sessionStorage.getItem(AT_KEY)||0);}catch(e){showHint();return;}
  if(at&&now-at<WINDOW_MS){showHint();return;}
  try{window.sessionStorage.setItem(AT_KEY,String(now));}catch(e){showHint();return;}
  saveDraft();
  try{location.reload();}catch(e){showHint();}
}
function check403(response,args){
  try{
    if(!response||Number(response.status)!==403){return;}
    if(!sameOriginApi(requestUrl(args))){return;}
    var copy=response.clone();
    if(!copy||typeof copy.json!=="function"){return;}
    copy.json().then(function(body){
      var error=String((body&&body.error)||"");
      if(error.indexOf("forbidden token")===0){tokenReload();}
    },function(){});
  }catch(e){}
}
var original=window.fetch;
if(typeof original==="function"&&!original.__orchTokenReloadWrapped){
  var wrapped=function(){
    var args=arguments,promise=original.apply(this,args);
    try{promise.then(function(response){check403(response,args);},function(){});}catch(e){}
    return promise;
  };
  wrapped.__orchTokenReloadWrapped=true;
  window.fetch=wrapped;
}
try{window.__ORCH_TOKEN_RELOAD__={reload:tokenReload,restore:restoreDraft};}catch(e){}
if(document.readyState==="complete"){window.setTimeout(restoreDraft,0);}
else{window.addEventListener("load",restoreDraft);}
})();
'@
}
