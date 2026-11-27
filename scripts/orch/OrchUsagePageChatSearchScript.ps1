# OrchUsagePageChatSearchScript.ps1 - self-contained search module for the Chat view.
# Exposes window.__ORCH_CHAT_SEARCH__; no common client file is edited.
# All external text reaches the DOM through textContent. No innerHTML.
function Get-OrchUsageChatSearchScript {
@'
(function(){
"use strict";
if(typeof window==="undefined"||typeof document==="undefined"){return;}
var state={ctxName:"",busy:false,seq:0,debounceTimer:null,debounceMs:300,pending:null,initialized:false,mount:null,input:null,statusEl:null,list:null,clearBtn:null,lastResults:[]};
var customNavigate=null;

function el(tag,cls,text){var n=document.createElement(tag);if(cls){n.className=cls;}if(text!==undefined&&text!==null){n.textContent=String(text);}return n;}
function clear(n){while(n.firstChild){n.removeChild(n.firstChild);}}
function q(id){return document.getElementById(id);}
function token(){try{if(window.__ORCH_CTRL__&&window.__ORCH_CTRL__.token){return String(window.__ORCH_CTRL__.token);}}catch(e){}return "";}
function allowed(){return token().length>0;}
function contextName(){
  if(state.ctxName){return state.ctxName;}
  var t=q("chat-composer-target");
  if(t){var v=t.getAttribute("data-chat-target");if(v){return String(v);}}
  try{if(typeof window.__ORCH_CHAT_CONTEXT__==="function"){var c=window.__ORCH_CHAT_CONTEXT__();if(c&&c.name){return String(c.name);}}}catch(e){}
  return "";
}
function setStatus(text,cls){
  if(!state.statusEl){return;}
  state.statusEl.textContent=String(text||"");
  state.statusEl.className="orch-search-status"+(cls?" "+cls:"");
}
function clearResults(){
  state.lastResults=[];
  if(state.list){clear(state.list);}
}
function copyPath(path,button){
  var done=function(ok){button.textContent=ok?"copied":"copy failed";};
  var fallback=function(){
    try{
      var a=document.createElement("textarea");a.value=path;a.setAttribute("readonly","");a.style.position="fixed";a.style.left="-9999px";
      document.body.appendChild(a);a.select();var ok=false;try{ok=document.execCommand("copy");}catch(e2){ok=false;}
      document.body.removeChild(a);done(ok);
    }catch(e3){done(false);}
  };
  try{
    if(navigator&&navigator.clipboard&&typeof navigator.clipboard.writeText==="function"){
      navigator.clipboard.writeText(path).then(function(){done(true);},fallback);return;
    }
  }catch(e){}
  fallback();
}
function findRow(name){
  var rows=document.querySelectorAll("[data-chat-name]");
  for(var i=0;i<rows.length;i++){if(String(rows[i].getAttribute("data-chat-name"))===String(name)){return rows[i];}}
  return null;
}
function findMessage(id){
  var nodes=document.querySelectorAll("[data-message-id]");
  for(var i=0;i<nodes.length;i++){if(String(nodes[i].getAttribute("data-message-id"))===String(id)){return nodes[i];}}
  return null;
}
function scrollToMessage(node){
  try{node.scrollIntoView({block:"center"});}catch(e){try{node.scrollIntoView();}catch(e2){}}
}
function navigateDom(target){
  var messageId=String(target.replyMessageId||target.messageId||"");
  if(!messageId){setStatus("No message is recorded for this result.","is-note");return;}
  var current=contextName();
  if(target.threadName&&String(target.threadName)!==current){
    var row=findRow(target.threadName);
    if(!row){setStatus("That thread is not in the current chat list.","is-note");return;}
    try{row.click();}catch(e){try{row.dispatchEvent({type:"click",target:row});}catch(e2){}}
  }
  var tries=0;
  function poll(){
    var node=findMessage(messageId);
    if(node){scrollToMessage(node);setStatus("Jumped to the recorded message.","is-note");return;}
    tries++;
    if(tries>25){setStatus("The message is outside the loaded window.","is-note");return;}
    if(typeof window.setTimeout==="function"){window.setTimeout(poll,100);}else{poll();}
  }
  poll();
}
function navigate(result){
  var target={
    type:String(result&&result.type||""),
    threadName:String(result&&result.threadName||""),
    messageId:String(result&&result.messageId||""),
    replyMessageId:String(result&&result.replyMessageId||""),
    jobId:String(result&&result.jobId||""),
    path:String(result&&result.path||"")
  };
  if(typeof customNavigate==="function"){try{customNavigate(target);return;}catch(e){}}
  navigateDom(target);
}
function resultLabel(result){
  var type=String(result&&result.type||"");
  if(type==="job"){return "job";}
  if(type==="file"){return "file";}
  return "message";
}
function renderResults(payload){
  if(!state.list){return;}
  clear(state.list);
  var results=Array.isArray(payload&&payload.results)?payload.results:[];
  state.lastResults=results;
  results.forEach(function(result){
    var type=String(result&&result.type||"");
    if(type!=="message"&&type!=="job"&&type!=="file"){return;}
    var li=el("li","orch-search-result-item");
    var button=el("button","orch-search-result");button.type="button";
    var title=String(result&&result.title||"");
    button.setAttribute("aria-label",resultLabel(result)+" result: "+(title||"untitled"));
    button.appendChild(el("span","orch-search-result-title",title||"(untitled)"));
    var meta=String(result&&result.threadName||"")+(type==="file"&&result.path?" - "+String(result.path):"");
    if(meta){button.appendChild(el("span","orch-search-result-meta",meta));}
    button.appendChild(el("span","orch-search-result-snippet",String(result&&result.snippet||"")));
    button.addEventListener("click",function(){navigate(result);});
    li.appendChild(button);
    if(type==="file"&&result.path){
      var copy=el("button","orch-search-copy","copy path");copy.type="button";
      copy.setAttribute("aria-label","Copy path "+String(result.path));
      copy.addEventListener("click",function(ev){if(ev&&ev.stopPropagation){ev.stopPropagation();}copyPath(String(result.path),copy);});
      li.appendChild(copy);
    }
    state.list.appendChild(li);
  });
  var scope=String(payload&&payload.scope||"");
  if(!results.length){
    var empty="No matches in "+(scope||"recent history")+".";
    if(payload&&payload.limited===true){empty+=" Limited to recent history.";}
    setStatus(empty,"is-empty");
    return;
  }
  var text=String(results.length)+" result"+(results.length===1?"":"s");
  if(scope){text+=" - "+scope;}
  if(payload&&payload.limited===true){text+=" - limited to recent history";}
  setStatus(text,payload&&payload.limited===true?"is-limited":"");
}
function finishSearch(name,query,seq){
  if(seq!==state.seq){return;}
  state.busy=false;
  var pending=state.pending;state.pending=null;
  if(pending&&(pending.query!==query||pending.name!==name)){
    if(typeof window.setTimeout==="function"){window.setTimeout(function(){runNow(pending.query);},0);}
    else{runNow(pending.query);}
  }
}
function runNow(query){
  if(!allowed()){setStatus("Search needs orch serve.","is-note");return;}
  var text=String(query===undefined||query===null?"":query).trim();
  if(text.length<2){clearResults();setStatus("Type at least 2 characters to search.","is-note");return;}
  if(text.length>120){setStatus("Search is limited to 120 characters.","is-error");return;}
  var name=contextName();
  if(!name){setStatus("No chat selected.","is-note");return;}
  if(state.busy){state.pending={query:text,name:name};setStatus("Searching...","is-busy");return;}
  state.busy=true;var seq=++state.seq;
  setStatus("Searching...","is-busy");
  if(typeof window.fetch!=="function"){state.busy=false;setStatus("Search unavailable.","is-error");return;}
  var url="/api/chat-search?name="+encodeURIComponent(name)+"&q="+encodeURIComponent(text)+"&last=40";
  var promise;
  try{
    promise=window.fetch(url,{headers:{"X-Orch-Token":token()},credentials:"same-origin"})
      .then(function(r){
        return r.json().then(function(j){
          if(!r.ok||!j||j.ok!==true){var m=j&&j.error?String(j.error):"search request failed";throw new Error(m);}
          return j;
        },function(){throw new Error("search request failed");});
      })
      .then(function(j){
        if(seq!==state.seq||name!==contextName()){return;}
        renderResults(j);
      })
      .catch(function(e){
        if(seq!==state.seq){return;}
        var message=e&&e.message?String(e.message):"Search unavailable.";
        if(message.length>120){message=message.substring(0,120);}
        setStatus(message||"Search unavailable.","is-error");
      })
      .then(function(){finishSearch(name,text,seq);});
  }catch(e){
    state.busy=false;setStatus("Search unavailable.","is-error");return;
  }
  return promise;
}
function schedule(){
  if(!allowed()||!state.input){return;}
  if(state.debounceTimer!==null&&typeof window.clearTimeout==="function"){window.clearTimeout(state.debounceTimer);}
  state.debounceTimer=window.setTimeout(function(){state.debounceTimer=null;runNow(state.input.value);},state.debounceMs);
}
function clearSearch(){
  if(state.input){state.input.value="";}
  if(state.debounceTimer!==null&&typeof window.clearTimeout==="function"){window.clearTimeout(state.debounceTimer);state.debounceTimer=null;}
  clearResults();setStatus("");
}
function init(){
  if(state.initialized){return;}
  var mount=q("chat-search-mount");
  if(!mount){return;}
  state.initialized=true;state.mount=mount;
  var form=el("form","orch-search");form.setAttribute("role","search");form.setAttribute("aria-label","Search chat results");
  var label=el("label","orch-sr","Search this chat");label.setAttribute("for","orch-chat-search-input");
  var input=el("input","orch-search-input");input.type="search";input.id="orch-chat-search-input";
  input.setAttribute("autocomplete","off");input.setAttribute("maxlength","120");
  input.setAttribute("placeholder","Search messages, jobs and files");
  input.setAttribute("aria-label","Search public chat messages, jobs and changed files");
  var clearBtn=el("button","orch-search-clear","\u00d7");clearBtn.type="button";clearBtn.setAttribute("aria-label","Clear search");
  var statusEl=el("span","orch-search-status","");statusEl.setAttribute("role","status");statusEl.setAttribute("aria-live","polite");
  var list=el("ul","orch-search-results");list.setAttribute("aria-label","Search results");
  form.appendChild(label);form.appendChild(input);form.appendChild(clearBtn);form.appendChild(statusEl);
  mount.appendChild(form);mount.appendChild(list);
  state.input=input;state.statusEl=statusEl;state.list=list;state.clearBtn=clearBtn;
  if(!allowed()){
    input.disabled=true;clearBtn.disabled=true;setStatus("Search needs orch serve.","is-note");return;
  }
  input.addEventListener("input",schedule);
  form.addEventListener("submit",function(ev){if(ev&&ev.preventDefault){ev.preventDefault();}if(state.debounceTimer!==null&&typeof window.clearTimeout==="function"){window.clearTimeout(state.debounceTimer);state.debounceTimer=null;}runNow(input.value);});
  input.addEventListener("keydown",function(ev){
    if(ev&&ev.key==="Escape"){if(ev.preventDefault){ev.preventDefault();}clearSearch();setStatus("Search cleared.","is-note");}
  });
  clearBtn.addEventListener("click",function(){clearSearch();try{input.focus();}catch(e){}});
}
function setContext(ctx){
  var next=ctx&&ctx.name?String(ctx.name):"";
  if(next!==state.ctxName){state.ctxName=next;clearSearch();}
}
function setNavigate(fn){customNavigate=typeof fn==="function"?fn:null;}
function setDebounce(ms){var n=Number(ms);if(isFinite(n)&&n>=50&&n<=2000){state.debounceMs=n;}}
if(document.readyState==="loading"){document.addEventListener("DOMContentLoaded",init);}else{init();}
window.__ORCH_CHAT_SEARCH__={
  init:init,
  search:runNow,
  clear:clearSearch,
  navigate:navigate,
  setContext:setContext,
  setNavigate:setNavigate,
  setDebounce:setDebounce,
  available:function(){return true;}
};
})();
'@
}
