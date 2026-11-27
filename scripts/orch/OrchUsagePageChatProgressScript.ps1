# Progress and transient-message merging for the Chat IIFE.
function Get-OrchUsageChatProgressScript {
@'
var progressBySource=Object.create(null),progressExpanded=Object.create(null),progressSeenSource=Object.create(null),progressSeenOrder=[],progressActiveByRun=Object.create(null),progressCacheOrder=0,progressBusy=false,progressSequence=0,progressController=null,progressTimer=null,progressUnread=0;
function progressRunKey(item){var run=String(val(item,"runId","")),provider=String(val(item,"provider","")).toLowerCase();return run?(provider+":"+run):(String(val(item,"sourceChat",""))||String(val(item,"sourceId",val(item,"id",""))));}
function rememberProgressSource(source){if(progressSeenSource[source]){return false;}progressSeenSource[source]=true;progressSeenOrder.push(source);if(progressSeenOrder.length>512){delete progressSeenSource[progressSeenOrder.shift()];}return true;}
function trimProgressCache(){
  var keys=Object.keys(progressBySource),runs=Object.create(null);keys.forEach(function(key){var item=progressBySource[key],run=progressRunKey(item);if(!runs[run]){runs[run]=[];}runs[run].push(key);});
  Object.keys(runs).forEach(function(run){runs[run].sort(function(a,b){return progressBySource[a].cacheOrder-progressBySource[b].cacheOrder;});while(runs[run].length>24){delete progressBySource[runs[run].shift()];}});
  while(Object.keys(progressBySource).length>80){var largest="";Object.keys(runs).forEach(function(run){runs[run]=runs[run].filter(function(key){return !!progressBySource[key];});if(runs[run].length>(runs[largest]||[]).length){largest=run;}});if(!largest||!runs[largest].length){break;}delete progressBySource[runs[largest].shift()];}
}
function progressActiveStatus(status){return ["queued","started","running","working","waiting","needs-you","needs_you","quiet"].indexOf(String(status||"").toLowerCase())>=0;}
function mergeProgress(name,msgs){
  var merged=arr(msgs).filter(function(m){return !(val(m,"kind","")==="progress"&&val(m,"derived",false)===true);});if(name!=="grandplan"){return mergeLocal(name,merged);}
  var seen=Object.create(null);
  merged.forEach(function(m,index){var source=String(val(m,"sourceId","")),id=String(val(m,"id","")),kind=String(val(m,"kind",""));
    if(source){seen[source]=index;}if(id&&(kind==="feed"||kind==="progress"||val(m,"derived",false)===true)){seen[id]=index;}});
  Object.keys(progressBySource).forEach(function(key){var item=progressBySource[key],existing=seen[key];if(typeof existing==="undefined"){existing=seen[String(item.id)];}
    if(typeof existing==="undefined"){seen[key]=merged.length;seen[String(item.id)]=merged.length;merged.push(item);}else{merged[existing]=item;seen[key]=existing;seen[String(item.id)]=existing;}});
  merged=mergeLocal(name,merged);merged.sort(function(a,b){return String(val(a,"utc","")).localeCompare(String(val(b,"utc","")));});return merged;
}
function setProgressStatus(text){var n=q("chat-progress-status");if(n){n.textContent=String(text||"");}}
function progressAtBottom(host){return !host||host.scrollHeight-host.scrollTop-host.clientHeight<48;}
function progressJumpButton(host){
  var button=q("chat-jump-latest");if(!button){return;}
  button.hidden=progressUnread===0||progressAtBottom(host);
  button.textContent=progressUnread?"↓ "+progressUnread+" new":"↓ Latest";
}
function chatProgressGroupNode(items){
  var latest=items[items.length-1],provider=String(val(latest,"provider","deepseek")).toLowerCase();
  var title=String(val(latest,"sourceTitle",""))||String(val(latest,"sourceChat",""))||"Orchestrator work";
  var group=el("details","chat-progress-group"),summary=el("summary","chat-progress-summary");
  var runKey=progressRunKey(latest);
  group.setAttribute("data-progress-run",runKey);group.open=progressExpanded[runKey]===true;
  group.addEventListener("toggle",function(){if(group.open){progressExpanded[runKey]=true;}else{delete progressExpanded[runKey];}});
  group.setAttribute("data-update-count",String(items.length));group.setAttribute("data-message-id",String(val(latest,"id","")));
  group.setAttribute("data-source-id",String(val(latest,"sourceId","")));
  summary.appendChild(providerMark("claude",true));summary.appendChild(el("span","chat-from","system"));
  summary.appendChild(providerMark(provider));
  summary.appendChild(el("span","chat-feed-provider "+provider,(provider==="codex"?"Codex":(provider==="antigravity"?"Antigravity":provider))+" · "+title));
  var eventStatus=String(val(latest,"status","")),runStatus=progressActiveByRun[runKey],status=runStatus?progressRunStateLabel(runStatus):progressEventStateLabel(eventStatus);if(status){summary.appendChild(el("span","chat-status chat-delivery",status));}
  summary.appendChild(el("span","chat-progress-latest",String(val(latest,"text",""))));
  group.appendChild(summary);
  if(val(latest,"retryEligible",false)===true&&val(latest,"messageId","")&&typeof retryProgressJob==="function"){
    var retry=el("button","chat-progress-retry","Retry failed job");retry.type="button";
    retry.addEventListener("click",function(event){event.preventDefault();event.stopPropagation();retryProgressJob(latest,retry);});group.appendChild(retry);
  }
  if(items.length>1){var history=el("div","chat-progress-history");items.slice(0,-1).forEach(function(m){history.appendChild(messageNode(m));});group.appendChild(history);}
  return group;
}
function progressStateLabel(value){
  var state=String(value||"").toLowerCase(),labels={queued:"Queued",started:"Working",running:"Working",working:"Working",waiting:"Waiting",
    "needs-you":"Needs you",needs_you:"Needs you",failed:"Tool failed",finished:"Run finished · landing not verified",
    completed:"Tool finished",quiet:"Working · no activity",unverified:"Unverified"};
  return labels[state]||state;
}
function progressEventStateLabel(value){var state=String(value||"").toLowerCase();if(state==="failed"){return "Tool failed";}return progressStateLabel(state);}
function progressRunStateLabel(value){var state=String(value||"").toLowerCase(),labels={running:"Working",quiet:"Working · no activity",waiting:"Waiting",unverified:"Unverified",completed:"Run finished · landing not verified",failed:"Run failed",unknown:"Unverified"};return labels[state]||progressStateLabel(state);}
function appendChatMessages(host,msgs){
  var groups=Object.create(null),latestIndexes=Object.create(null);
  msgs.forEach(function(m,index){if(String(val(m,"kind",""))!=="progress"){return;}
    var key=progressRunKey(m);
    if(!groups[key]){groups[key]=[];}groups[key].push(m);latestIndexes[key]=index;});
  msgs.forEach(function(m,index){if(String(val(m,"kind",""))!=="progress"){host.appendChild(messageNode(m));return;}
    var key=progressRunKey(m);
    if(latestIndexes[key]===index){host.appendChild(chatProgressGroupNode(groups[key]));}});
}
function pollProgress(){
  if(!serverMode()||!chatPollingActive()||state.name!=="grandplan"||progressBusy){return;}
  if(!token()){setProgressStatus("Live progress unavailable");return;}
  progressBusy=true;var requestedName=state.name,sequence=++progressSequence,controller=new AbortController(),timer=window.setTimeout(function(){controller.abort();},15000);progressController=controller;progressTimer=timer;
  fetch("/api/progress?name="+encodeURIComponent(requestedName)+"&last=40",{headers:{"X-Orch-Token":token()},signal:controller.signal})
    .then(function(r){if(controller.signal.aborted){throw new Error("progress poll aborted");}if(!r||!r.ok){throw new Error("progress unavailable");}return r.json();})
    .then(function(j){
      if(controller.signal.aborted||sequence!==progressSequence||state.name!==requestedName||!serverMode()||!chatPollingActive()){return;}
      if(!j||j.ok!==true||j.name!==requestedName||!Array.isArray(j.updates)){throw new Error("progress unavailable");}
      var host=q("chat-messages"),wasAtBottom=progressAtBottom(host),newUpdates=0;progressActiveByRun=Object.create(null);
      arr(j.activeRuns).forEach(function(run){var id=String(val(run,"id","")),provider=String(val(run,"provider","" )).toLowerCase(),status=String(val(run,"status",""));if(id.indexOf("active:")===0){var parts=id.split(":");if(!provider&&parts.length>=3){provider=parts[1];}if(parts.length>=3&&!val(run,"runId","")){run={runId:parts.slice(2).join(":"),provider:provider,status:status};}}
        var runId=String(val(run,"runId",""));if(!runId&&id.indexOf("active:")===0){runId=id.substring(id.indexOf(":",7)+1);}if(provider&&runId){progressActiveByRun[provider+":"+runId]=status;}});
      j.updates.forEach(function(m){
        if(!m||m.derived!==true||m.canAuthorize!==false||m.kind!=="progress"){return;}
        var source=String(val(m,"sourceId",""));if(!source){return;}
        var provider=String(val(m,"provider","")).toLowerCase();if(provider!=="codex"&&provider!=="deepseek"&&provider!=="antigravity"){return;}
        if(rememberProgressSource(source)){newUpdates++;}
        if(typeof updateOptimisticFromProgress==="function"){updateOptimisticFromProgress(m);}
        progressBySource[source]={id:String(val(m,"id",source)),sourceId:source,utc:String(val(m,"utc","")),from:"system",provider:provider,
          sourceChat:String(val(m,"sourceChat","")),sourceTitle:String(val(m,"sourceTitle","")),kind:"progress",status:String(val(m,"status","")),
          text:String(val(m,"text","")),derived:true,canAuthorize:false,runId:String(val(m,"runId","")),name:String(val(m,"name","")),
          messageId:String(val(m,"messageId","")),retryEligible:val(m,"retryEligible",false)===true,clientSendId:String(val(m,"clientSendId","")),cacheOrder:++progressCacheOrder};
      });
      trimProgressCache();
      var active=arr(j.activeRuns).filter(function(run){return progressActiveStatus(val(run,"status",""));}).length;
      setProgressStatus("Live progress checked"+(active?" · "+active+" active":""));
      if(state.name===requestedName){var msgs=mergeProgress(requestedName,chat.threads&&chat.threads[requestedName]);renderMessages(msgs,false);
        if(!wasAtBottom){progressUnread+=newUpdates;}progressJumpButton(host);}
    })
    .catch(function(){if(sequence===progressSequence&&state.name===requestedName&&chatPollingActive()){setProgressStatus("Live progress unavailable");}})
    .then(function(){window.clearTimeout(timer);if(sequence===progressSequence){progressBusy=false;progressController=progressTimer=null;}});
}
function resetProgressUnread(){progressUnread=0;progressJumpButton(q("chat-messages"));}
function mergeLocal(name,msgs){return typeof mergeOptimisticMessages==="function"?mergeOptimisticMessages(name,msgs):msgs;}
'@
}
