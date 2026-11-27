# OrchUsagePageChatResultCardsScript.ps1 - self-contained result-card module for the Chat
# view. Exposes window.__ORCH_CHAT_RESULT_CARDS__; no common client file is edited.
# All external text reaches the DOM through textContent. No innerHTML.
function Get-OrchUsageChatResultCardsScript {
@'
(function(){
"use strict";
if(typeof window==="undefined"||typeof document==="undefined"){return;}
var API="__ORCH_CHAT_RESULT_CARDS__";
var state={ctxName:"",name:"",jobs:[],loaded:false,error:"",busy:false,seq:0,pollTimer:null,controller:null,requestTimer:null,nodes:Object.create(null)};
var pollingWasActive=false;
var byReply=Object.create(null),byMessage=Object.create(null),retryOverride=null;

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
function prop(obj,key,def){if(obj===null||obj===undefined){return def;}if(typeof obj[key]==="undefined"||obj[key]===null){return def;}return obj[key];}
function arr(v){return Array.isArray(v)?v:[];}
function hasNodes(){for(var k in state.nodes){if(Object.prototype.hasOwnProperty.call(state.nodes,k)){return true;}}return false;}
function clearNodes(){
  for(var k in state.nodes){if(!Object.prototype.hasOwnProperty.call(state.nodes,k)){continue;}var n=state.nodes[k]&&state.nodes[k].node;if(n&&n.parentNode){n.parentNode.removeChild(n);}}
  state.nodes=Object.create(null);
}
function providerLabel(v){v=String(v||"").toLowerCase();if(v==="deepseek"){return "DeepSeek";}if(v==="codex"){return "Codex";}if(v==="claude"){return "Claude";}if(v==="qwen"){return "Qwen";}if(v==="antigravity"){return "Antigravity";}return "Provider unavailable";}
function stateLabel(v){v=String(v||"").toLowerCase();if(v==="finished"){return "run finished";}if(v==="failed"){return "run failed";}return "state unavailable";}
function stateTitle(v){v=String(v||"").toLowerCase();if(v==="finished"){return "The bridge run finished cleanly. This does not prove the fix landed.";}if(v==="failed"){return "The bridge run is recorded as failed.";}return "No valid terminal bridge record was found.";}
function basisLabel(v){v=String(v||"").toLowerCase();return v==="agent-reported"?"agent-reported":"recorded";}
function money(value,currency){
  var n=Number(value);if(!isFinite(n)){return "";}
  var s;
  if(n===0){s="0.00";}
  else if(n<0.01){s=n.toFixed(4);}
  else if(n<1){s=n.toFixed(3);}
  else{s=n.toFixed(2);}
  s=s.replace(/(\.\d*?)0+$/,"$1").replace(/\.$/,"");
  if(!s){s="0";}
  var c=currency?String(currency):"";
  return (c==="USD"?"$":"")+s+(c&&c!=="USD"?" "+c:"");
}
function uuid(){
  try{if(window.crypto&&typeof window.crypto.randomUUID==="function"){return String(window.crypto.randomUUID());}}catch(e){}
  var s="";for(var i=0;i<32;i++){s+=Math.floor(Math.random()*16).toString(16);}
  return s.substr(0,8)+"-"+s.substr(8,4)+"-4"+s.substr(13,3)+"-"+((8+Math.floor(Math.random()*4)).toString(16))+s.substr(17,3)+"-"+s.substr(20,12);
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
function isJobMessage(m){
  if(!m){return false;}
  var source=String(prop(m,"sourceId",""));
  if(/^(run:|run-failed:|launch-failed:)/i.test(source)){return true;}
  if(String(prop(m,"jobId",""))){return true;}
  var run=String(prop(m,"runDir",""));
  return run.length>0&&/[\\\/]\d{8}-\d{6}-\d+[\\\/]?$/.test(run);
}
function jobKey(m){return String(prop(m,"id",prop(m,"sourceId","")));}
function findJob(m){
  var id=String(prop(m,"id",""));
  if(id&&byReply[id]){return byReply[id];}
  if(id&&byMessage[id]){return byMessage[id];}
  var run=String(prop(m,"runDir",""));
  if(run){
    var base=run.replace(/[\\\/]+$/,"").split(/[\\\/]/).pop();
    for(var i=0;i<state.jobs.length;i++){if(String(prop(state.jobs[i],"runId",""))===base){return state.jobs[i];}}
  }
  return null;
}
function indexJobs(){
  byReply=Object.create(null);byMessage=Object.create(null);
  state.jobs.forEach(function(job){
    var r=String(prop(job,"replyMessageId",""));if(r){byReply[r]=job;}
    var m=String(prop(job,"messageId",""));if(m){byMessage[m]=job;}
  });
}
function statusLine(host,text,cls){
  var n=el("div",cls||"orch-rc-status",text);host.appendChild(n);return n;
}
function retryHandler(){
  if(typeof retryOverride==="function"){return retryOverride;}
  if(typeof window.__ORCH_CHAT_RETRY_JOB__==="function"){return window.__ORCH_CHAT_RETRY_JOB__;}
  return null;
}
function row(labelText,valueNode){
  var r=el("div","orch-rc-row");
  r.appendChild(el("span","orch-rc-k",labelText));
  var v=el("div","orch-rc-v");if(valueNode){v.appendChild(valueNode);}r.appendChild(v);return r;
}
function renderFiles(job){
  var files=prop(job,"files",{})||{};
  var items=arr(prop(files,"items",[]));
  var available=prop(files,"available",false)===true;
  var label="Changed files unavailable";
  if(available){label="Changed files - "+basisLabel(prop(files,"basis",""));}
  var box=el("div","orch-rc-files");
  if(!available){
    box.appendChild(el("span","orch-rc-muted","Not recorded for this job."));
    return row(label,box);
  }
  if(!items.length){
    var count=Number(prop(files,"count",0))||0;
    box.appendChild(el("span","orch-rc-muted",count>0?(count+" changed file(s) recorded; paths were not recorded"):"No changed files recorded."));
    return row(label,box);
  }
  items.forEach(function(item){
    var path=String(prop(item,"path",""));if(!path){return;}
    var line=el("div","orch-rc-file");
    line.appendChild(el("code","orch-rc-path",path));
    line.appendChild(el("span","orch-rc-change",String(prop(item,"change",""))));
    var copy=el("button","orch-rc-copy","copy path");copy.type="button";
    copy.setAttribute("aria-label","Copy path "+path);copy.title="Copy this lab-relative path. Nothing is opened from the page.";
    copy.addEventListener("click",function(){copyPath(path,copy);});
    line.appendChild(copy);box.appendChild(line);
  });
  return row(label,box);
}
function renderTests(job){
  var tests=prop(job,"tests",{})||{};
  var available=prop(tests,"available",false)===true;
  var label=available?("Tests - "+basisLabel(prop(tests,"basis",""))):"Tests unavailable";
  var box=el("div","orch-rc-tests");
  box.appendChild(el("span",available?"orch-rc-summary":"orch-rc-muted",available?String(prop(tests,"summary","")):"Not recorded for this job."));
  return row(label,box);
}
function renderCost(job){
  var cost=prop(job,"cost",{})||{};
  var available=prop(cost,"available",false)===true;
  var estimated=prop(cost,"estimated",false)===true;
  var label=available?("Cost - "+(estimated?"estimated":"recorded")):"Cost unavailable";
  var box=el("div","orch-rc-cost");
  var text=available?(money(prop(cost,"value",null),prop(cost,"currency",""))+(estimated?" estimated":"")):"Not recorded for this job.";
  box.appendChild(el("span",available?"orch-rc-summary":"orch-rc-muted",text));
  return row(label,box);
}
function renderRetry(job,node){
  if(String(prop(job,"state",""))!=="failed"){return;}
  var fn=retryHandler();
  if(!fn){statusLine(node,"Retry is not available in this client.","orch-rc-status orch-rc-retry-note");return;}
  var eligible=prop(job,"retryEligible",false)===true;
  var b=el("button","orch-rc-retry","Retry job");b.type="button";
  b.setAttribute("data-retry-message-id",String(prop(job,"messageId","")));
  b.disabled=!eligible;b.setAttribute("aria-disabled",eligible?"false":"true");
  b.title=eligible?"Retry the original job request. The server still applies its gates.":"Retry is not available for this job.";
  if(eligible){
    b.addEventListener("click",function(){
      if(b.disabled){return;}
      b.disabled=true;b.textContent="Retrying...";
      var body={name:String(prop(job,"threadName","")),messageId:String(prop(job,"messageId","")),clientSendId:uuid()};
      var done=function(result){
        if(result&&result.ok===false){
          b.disabled=false;b.textContent="Retry job";
          var reason=String(result.reason||result.error||result.note||"Retry was refused.");
          if(reason.length>200){reason=reason.substring(0,200);}
          statusLine(node,reason,"orch-rc-status orch-rc-error");
          return;
        }
        var status=result&&result.status?String(result.status):"requested";
        b.textContent=status==="queued"?"Retry queued":("Retry "+status);
      };
      var failed=function(){b.disabled=false;b.textContent="Retry job";statusLine(node,"Retry failed.","orch-rc-status orch-rc-error");};
      var result;
      try{result=fn(body);}catch(e){failed();return;}
      if(result&&typeof result.then==="function"){result.then(done,failed);}else{done(result);}
    });
  }
  node.appendChild(b);
}
function renderCard(node,message){
  clear(node);
  if(!allowed()){node.setAttribute("data-orch-rc-state","static");statusLine(node,"Result details need orch serve.");return;}
  var job=findJob(message);
  if(!job){
    node.setAttribute("data-orch-rc-state",state.error?"error":"loading");
    statusLine(node,state.error||(state.loaded?"No result in the recent jobs window.":"Loading result..."));
    return;
  }
  node.setAttribute("data-orch-rc-state",String(prop(job,"state","unknown")));
  var head=el("div","orch-rc-head");
  head.appendChild(el("span","orch-rc-provider",providerLabel(prop(job,"provider",""))));
  var model=String(prop(job,"model",""));if(model){head.appendChild(el("span","orch-rc-model",model));}
  var badge=el("span","orch-rc-badge is-"+String(prop(job,"state","unknown")),stateLabel(prop(job,"state","")));
  badge.title=stateTitle(prop(job,"state",""));head.appendChild(badge);
  node.appendChild(head);
  if(String(prop(job,"state",""))==="finished"){statusLine(node,"Run finished; landing is not verified.","orch-rc-status orch-rc-caveat");}
  node.appendChild(renderFiles(job));
  node.appendChild(renderTests(job));
  node.appendChild(renderCost(job));
  var reason=String(prop(job,"unavailableReason",""));
  if(reason){statusLine(node,reason,"orch-rc-status orch-rc-note");}
  renderRetry(job,node);
  if(state.error){statusLine(node,"Refresh failed; showing the last recorded result.","orch-rc-status orch-rc-stale");}
}
function renderAll(){
  for(var k in state.nodes){
    if(!Object.prototype.hasOwnProperty.call(state.nodes,k)){continue;}
    var item=state.nodes[k];
    if(item&&item.node&&item.node.parentNode){renderCard(item.node,item.message);}
  }
}
function pollingActive(){var tabs=document.querySelectorAll("[role=tab]");return document.visibilityState!=="hidden"&&(!tabs.length||!document.body||document.body.classList.contains("tab-chat"));}
function syncPolling(){
  var active=pollingActive();
  if(!active){
    if(state.pollTimer!==null){window.clearInterval(state.pollTimer);state.pollTimer=null;}
    if(state.busy){window.clearTimeout(state.requestTimer);state.requestTimer=null;state.seq++;if(state.controller){state.controller.abort();state.controller=null;}state.busy=false;state.inflight=null;}
    pollingWasActive=false;return;
  }
  if(!pollingWasActive){pollingWasActive=true;if(hasNodes()&&allowed()){ensurePoll();refresh();}}
}
function refresh(){
  if(!pollingActive()){return Promise.resolve();}
  if(!allowed()){state.error="Result details need orch serve.";state.loaded=false;renderAll();return Promise.resolve();}
  if(!hasNodes()){return Promise.resolve();}
  if(state.busy){return state.inflight||Promise.resolve();}
  var name=contextName();
  if(!name){state.error="No chat selected.";renderAll();return Promise.resolve();}
  if(name!==state.name){clearNodes();state.name=name;state.jobs=[];byReply=Object.create(null);byMessage=Object.create(null);state.loaded=false;}
  state.busy=true;state.error="";var seq=++state.seq,controller=new AbortController(),timer=window.setTimeout(function(){controller.abort();},15000);state.controller=controller;state.requestTimer=timer;
  var promise;
  try{
    promise=window.fetch("/api/chat-jobs?name="+encodeURIComponent(name)+"&last=20",{headers:{"X-Orch-Token":token()},credentials:"same-origin",signal:controller.signal})
      .then(function(r){if(controller.signal.aborted){throw new Error("result poll aborted");}if(!r||!r.ok){throw new Error("result request failed");}return r.json();})
      .then(function(j){
        if(controller.signal.aborted||seq!==state.seq||name!==contextName()||!pollingActive()){return;}
        if(!j||j.ok!==true||j.name!==name||!Array.isArray(j.jobs)){throw new Error("invalid result payload");}
        state.jobs=j.jobs;state.name=name;state.loaded=true;state.error="";indexJobs();
      })
      .catch(function(){if(seq===state.seq&&pollingActive()){state.error="Result details unavailable.";}})
      .then(function(){window.clearTimeout(timer);if(seq!==state.seq){return;}state.busy=false;state.inflight=null;state.controller=state.requestTimer=null;renderAll();});
  }catch(e){
    window.clearTimeout(timer);state.busy=false;state.controller=state.requestTimer=null;state.error="Result details unavailable.";renderAll();return Promise.resolve();
  }
  state.inflight=promise;return promise;
}
function ensurePoll(){
  if(!allowed()||!pollingActive()||state.pollTimer!==null||typeof window.setInterval!=="function"){return;}
  state.pollTimer=window.setInterval(function(){if(pollingActive()&&hasNodes()){refresh();}},10000);
}
function resetData(){
  window.clearTimeout(state.requestTimer);state.requestTimer=null;
  if(state.controller){state.controller.abort();state.controller=null;}
  state.name="";state.jobs=[];state.loaded=false;state.error="";state.busy=false;state.inflight=null;
  state.seq++;byReply=Object.create(null);byMessage=Object.create(null);
}
function append(message,host){
  if(!host||!isJobMessage(message)){return null;}
  var key=jobKey(message);if(!key){return null;}
  var name=contextName();
  if(name&&name!==state.name){clearNodes();state.name=name;state.jobs=[];byReply=Object.create(null);byMessage=Object.create(null);state.loaded=false;}
  var existing=state.nodes[key];
  if(existing&&existing.node&&existing.node.parentNode===host){existing.message=message;renderCard(existing.node,message);return existing.node;}
  var node=el("section","orch-rc");node.setAttribute("data-card-message-id",String(prop(message,"id","")));
  node.setAttribute("data-orch-rc",key);node.setAttribute("aria-label","Result for this agent job");
  host.appendChild(node);
  state.nodes[key]={node:node,message:message};
  var keys=Object.keys(state.nodes);
  if(keys.length>200){keys.forEach(function(k){if(!state.nodes[k]||!state.nodes[k].node.parentNode){try{delete state.nodes[k];}catch(e){}}});}
  renderCard(node,message);
  ensurePoll();
  if(!findJob(message)||!state.loaded||state.error){refresh();}
  return node;
}
function setContext(ctx){
  var nextName=ctx&&ctx.name?String(ctx.name):"";
  if(nextName&&nextName!==state.ctxName){
    state.ctxName=nextName;
    if(nextName!==state.name){resetData();state.ctxName=nextName;}
    refresh();
  }else if(!nextName&&state.ctxName){
    state.ctxName="";
  }
}
function reset(){
  clearNodes();resetData();state.ctxName="";
}
if(document.addEventListener){
  document.addEventListener("visibilitychange",syncPolling);
  var cardTabChanged=function(ev){var t=ev.target;if(t&&t.closest&&t.closest("[role=tab]")){window.setTimeout(syncPolling,0);}};
  document.addEventListener("click",cardTabChanged);document.addEventListener("keydown",cardTabChanged);
}
if(window.addEventListener){window.addEventListener("hashchange",function(){window.setTimeout(syncPolling,0);});}
syncPolling();
window.__ORCH_CHAT_RESULT_CARDS__={
  append:append,
  refresh:refresh,
  setContext:setContext,
  reset:reset,
  setRetryHandler:function(fn){retryOverride=typeof fn==="function"?fn:null;renderAll();},
  available:function(){return true;}
};
})();
'@
}
