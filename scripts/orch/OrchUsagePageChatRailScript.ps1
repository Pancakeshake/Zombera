# OrchUsagePageChatRailScript.ps1 - client rail: operational summary first, audit collapsed.
# Inserted inside the Chat IIFE so the existing closure helpers are in scope.
function Get-OrchUsageChatRailScript {
@'
function railDetails(host,title){
  var d=el("details","chat-rail-details");d.appendChild(el("summary",null,title));host.appendChild(d);return d;
}
function railOllamaSvg(){
  var svg=document.createElementNS(NS,"svg");svg.setAttribute("viewBox","0 0 16 16");svg.setAttribute("focusable","false");
  var ears=document.createElementNS(NS,"path");ears.setAttribute("d","M5.6 4.6V1.5M8.1 4.6V1.5");ears.setAttribute("fill","none");ears.setAttribute("stroke","currentColor");ears.setAttribute("stroke-width","1.2");ears.setAttribute("stroke-linecap","round");svg.appendChild(ears);
  var head=document.createElementNS(NS,"path");head.setAttribute("d","M5 4.8h3.7c1.6 0 2.9 1.3 2.9 2.9v1.1c0 .7-.6 1.3-1.3 1.3H9.1v3.4H5.9v-3.4H5c-.9 0-1.6-.7-1.6-1.6V6.4c0-.9.7-1.6 1.6-1.6z");head.setAttribute("fill","none");head.setAttribute("stroke","currentColor");head.setAttribute("stroke-width","1.25");head.setAttribute("stroke-linejoin","round");svg.appendChild(head);
  var muzzle=document.createElementNS(NS,"path");muzzle.setAttribute("d","M9.6 8.4h2.2c.4 0 .7.3.7.7v.3c0 .4-.3.7-.7.7H9.4");muzzle.setAttribute("fill","none");muzzle.setAttribute("stroke","currentColor");muzzle.setAttribute("stroke-width","1.1");muzzle.setAttribute("stroke-linecap","round");muzzle.setAttribute("stroke-linejoin","round");svg.appendChild(muzzle);
  var eye=document.createElementNS(NS,"circle");eye.setAttribute("cx","7.1");eye.setAttribute("cy","6.7");eye.setAttribute("r",".65");eye.setAttribute("fill","currentColor");svg.appendChild(eye);
  return svg;
}
function railOpsMark(name,label){
  var key=String(name||"").toLowerCase();
  if(key==="ollama"){var oll=el("span","chat-ops-icon ico ico-ollama");oll.setAttribute("role","img");oll.setAttribute("aria-label",label);oll.title=label;oll.appendChild(railOllamaSvg());return oll;}
  if(["claude","deepseek","codex","qwen"].indexOf(key)>=0){return providerMark(key);}
  if(key==="unity"||key==="blender"){var icon=el("span","chat-ops-icon ico ico-"+key);icon.setAttribute("role","img");icon.setAttribute("aria-label",label);icon.title=label;return icon;}
  var neutral=el("span","chat-agent-mark chat-agent-mark-neutral");neutral.setAttribute("aria-hidden","true");return neutral;
}
function railOpsRow(host,id,label,iconName,value,title){
  var row=el("div","chat-rail-row");row.setAttribute("data-op",id);if(id.indexOf("weekly-")===0){row.setAttribute("data-weekly",id.substring(7));}
  var key=el("span","k chat-ops-key");key.appendChild(railOpsMark(iconName,label));key.appendChild(el("span",null,label));row.appendChild(key);
  var v=el("span","v",value);if(title){v.title=title;}row.appendChild(v);host.appendChild(row);return row;
}
function railOps(host){
  var ops=val(val(chat,"orch",null),"ops",null);
  var sec=railCard(host,"ops","Now");
  if(!ops){sec.appendChild(el("div","chat-rail-note","operational summary unavailable"));return;}
  var unity=val(ops,"unity",null),holder=val(unity,"holder",null),next=val(unity,"next",null);
  var slot="free";
  if(holder){slot="held by "+String(val(holder,"owner","?"));var kind=String(val(holder,"kind",""));if(kind){slot+=" \u00b7 "+kind;}}
  railOpsRow(sec,"unity","Unity slot","unity",slot);
  if(next){var nextText="next "+String(val(next,"owner","?"));var nk=String(val(next,"kind",""));if(nk){nextText+=" \u00b7 "+nk;}railOpsRow(sec,"unity-next","Unity next","unity",nextText);}
  railOpsRow(sec,"blender","Blender","blender",String(val(val(ops,"blender",null),"count",0))+" running (activity)");
  var oll=val(ops,"ollama",null),ollText=String(val(oll,"value","unknown")),ollTitle=String(val(oll,"title",""));
  if(!ollText){ollText="unknown";}
  if(val(oll,"stale",false)===true){ollText+=" \u00b7 stale";}
  railOpsRow(sec,"ollama","Ollama","ollama",ollText,ollTitle);
  var bal=val(ops,"balance",null),paid=val(bal,"toppedUp",null),cur=String(val(bal,"currency",""));
  var money=(paid===null||typeof paid==="undefined")?"unknown":("$"+Number(paid).toFixed(2)+(cur?" "+cur:""));
  if(val(bal,"stale",false)===true){money+=" \u00b7 stale";}
  railOpsRow(sec,"balance","DeepSeek paid","deepseek",money);
  var weekly=val(ops,"weekly",null);
  ["codex","claude"].forEach(function(p){
    var w=val(weekly,p,null),label="unknown";
    if(w&&val(w,"available",false)===true&&val(w,"leftPercent",null)!==null){
      label=Number(val(w,"leftPercent",0)).toFixed(1).replace(/\.0$/,"")+"% left";
      if(String(val(w,"freshness",""))==="manual"){label+=" (manual)";}
      else if(val(w,"stale",false)===true){label+=" (stale)";}
    }
    var title=p+" weekly window \u00b7 source="+String(val(w,"source","unknown"))+" asOf="+String(val(w,"asOfUtc","unknown"))+" window="+String(val(w,"windowSlot",""));
    railOpsRow(sec,"weekly-"+p,p.charAt(0).toUpperCase()+p.slice(1)+" weekly",p,label,title);
  });
  var list=arr(val(ops,"agents",[])),agentSec=railCard(host,"agents","Running agents");
  if(!list.length){agentSec.appendChild(el("div","chat-empty","(none verified)"));}
  list.forEach(function(a){
    var item=el("div","chat-rail-agent");item.setAttribute("data-agent",String(val(a,"name","")));item.setAttribute("data-provider",String(val(a,"provider","")));
    var provider=String(val(a,"provider","")).toLowerCase(),providerLabel={codex:"Codex",deepseek:"DeepSeek",claude:"Claude",qwen:"Qwen (local)",local:"Local",ollama:"Local"}[provider]||provider||"Agent";
    var agentTitle=providerLabel+" \u00b7 "+String(val(a,"name","")),b=el("button","chat-agent-ref");b.type="button";b.setAttribute("data-chat-ref",String(val(a,"name","")));
    b.setAttribute("aria-label","Open "+agentTitle+" chat");b.title=agentTitle;b.appendChild(railOpsMark(provider,providerLabel));b.appendChild(el("span","chat-agent-title",agentTitle));
    b.addEventListener("click",function(){selectThread(String(val(a,"name","")),true);});
    var verified=val(a,"verified",false)===true,kind=String(val(a,"kind","")),status=String(val(a,"status","")),statusText="";
    if(kind==="activity"||!verified){statusText="Activity \u00b7 unverified";}else{statusText=(status==="running"?"Running":(status||"Status unavailable"))+" \u00b7 verified";}
    var task=String(val(a,"task","")),taskNode=el("div","chat-agent-task",task);taskNode.title=task;
    item.appendChild(b);item.appendChild(el("div","sub",statusText));item.appendChild(taskNode);agentSec.appendChild(item);
  });
}
function railOrch(host){
  railOps(host);
  var body=railDetails(host,"Audit, holds and hand-offs");
  var orch=val(chat,"orch",null),holds=arr(val(orch,"holds",[])),acts=canAct();
  var holdSec=railCard(body,"holds","Holds");
  holds.forEach(function(h){railItem(holdSec,String(val(h,"name","")),String(val(h,"reason",""))+" \u00b7 since "+when(val(h,"since","")));});
  var holdActions=el("div","chat-rail-actions");
  holdActions.appendChild(actionButton("Pause all",{action:"pause"},acts));
  holdActions.appendChild(actionButton("Resume",{action:"resume"},acts));
  holdSec.appendChild(holdActions);
  if(!acts){holdSec.appendChild(el("div","chat-rail-note","start orch serve to enable actions"));}
  var delegations=arr(val(orch,"delegations",[]));
  if(delegations.length){
    var dsec=railCard(body,"delegations","Hand-offs");
    delegations.forEach(function(d){
      var ref=String(val(d,"ref",""));
      var btn=el("button","chat-delegation");btn.type="button";
      btn.setAttribute("data-chat-delegation","1");btn.setAttribute("data-chat-ref",ref);
      btn.appendChild(el("span","chat-delegation-line",String(val(d,"from",""))+" -> "+String(val(d,"to",""))+": "+String(val(d,"text",""))));
      btn.appendChild(el("span","chat-delegation-time",relative(val(d,"utc",""))));
      if(ref){btn.addEventListener("click",function(){selectThread(ref,true);});}
      dsec.appendChild(btn);
    });
  }
  var queue=arr(val(orch,"queue",[])),active=["active","running","started","go","granted","in-progress"];
  var queueSec=railCard(body,"queue","Queue \u00b7 active first");
  if(!queue.length){queueSec.appendChild(el("div","chat-empty","(none)"));}
  queue.map(function(r,i){var s=String(val(r,"state","")).toLowerCase();return {row:r,rank:active.indexOf(s)>=0?0:1,index:i};})
    .sort(function(a,b){return a.rank!==b.rank?a.rank-b.rank:a.index-b.index;})
    .forEach(function(item){var r=item.row;railItem(queueSec,String(val(r,"id",""))+" \u00b7 "+String(val(r,"state","")),String(val(r,"owner","")));});
  var decisions=arr(val(orch,"decisions",[]));
  if(decisions.length){
    var sec=railCard(body,"decisions","Open decisions");
    decisions.forEach(function(d){
      var id=String(val(d,"id",""));
      var box=el("div","chat-decision");box.setAttribute("data-decision-id",id);
      box.appendChild(el("div","q",String(val(d,"question",""))));
      var opts=arr(val(d,"options",[])).join(" / ");if(opts){box.appendChild(el("div","opts",opts));}
      var input=el("input","chat-decision-input");input.type="text";input.placeholder="Type an answer";
      input.setAttribute("data-decision-words",id);input.setAttribute("aria-label","Answer decision "+id);
      var answer=el("button","btn","Answer");answer.type="button";answer.setAttribute("data-action","decide-answer");answer.setAttribute("data-decision",id);answer.disabled=true;
      input.addEventListener("input",function(){answer.disabled=!canAct()||!input.value.trim();});
      answer.addEventListener("click",function(){var words=input.value.trim();if(!words){return;}
        postAction({action:"decide-answer",id:id,words:words},function(j){if(j&&j.ok){input.value="";answer.disabled=true;refreshAfterAction();}});});
      box.appendChild(input);box.appendChild(answer);sec.appendChild(box);
    });
    if(!acts){sec.appendChild(el("div","chat-rail-note","start orch serve to enable actions"));}
  }
  railCard(body,"mode","Mode \u00b7 read-only").appendChild(el("div","chat-rail-item",String(val(chat,"mode",""))||"n/a"));
  var fleet=arr(val(orch,"fleet",[]));
  if(fleet.length){var fsec=railCard(body,"fleet","Fleet running jobs");fleet.forEach(function(f){railItem(fsec,String(val(f,"area","")),String(val(f,"state","")));});}
  railCard(body,"budget","Budget").appendChild(el("div","chat-rail-item",String(val(orch,"budget",""))||"n/a"));
}
function railSystem(host){
  railOps(host);
  var body=railDetails(host,"Thread details");
  var info=infoFor(state.name),acts=canAct();
  var sec=railCard(body,"system","System");railRow(sec,"state",stateName(val(rowByName(state.name)?rowByName(state.name).row:null,"state","idle")));
  railRow(sec,"branch",String(val(info,"branch",""))||"n/a");
  var codexAddress=String(val(info,"address",""));
  if(codexAddress){
    var csec=railCard(body,"codex","Codex");
    railRow(csec,"address",codexAddress);
    railRow(csec,"model",String(val(info,"codexModel",""))||"unknown");
    railRow(csec,"tokens",val(info,"tokensKnown",false)===true?String(val(info,"tokens",0)):"unknown");
    csec.appendChild(el("div","chat-rail-note","Desktop thread - read-only here. Send queues mailbox mail; Pause does not stop a desktop turn."));
  }
  var labs=arr(val(info,"labs",[]));
  if(labs.length){var lsec=railCard(body,"labs","Labs");labs.forEach(function(l){railItem(lsec,String(l));});}
  var runs=arr(val(info,"runs",[])).slice(0,5);
  if(runs.length){var rsec=railCard(body,"runs","Last bridge runs");
    runs.forEach(function(r){var item=railItem(rsec,baseName(val(r,"dir","")),when(val(r,"utc",""))+" \u00b7 "+String(val(r,"result","")));
      if(/(fail|exit\s*[1-9]|error)/i.test(String(val(r,"result","")))){var box=el("div","chat-rail-actions");box.appendChild(actionButton("Retry",{action:"retry",run:baseName(val(r,"dir",""))},acts));item.appendChild(box);}});}
  var bookings=arr(val(info,"bookings",[]));
  if(bookings.length){var bsec=railCard(body,"bookings","Orch bookings");bookings.forEach(function(b){railItem(bsec,String(val(b,"id",""))+" \u00b7 "+String(val(b,"state","")));});}
  var questions=arr(val(info,"questions",[]));
  if(questions.length){var qsec=railCard(body,"questions","Open questions");questions.forEach(function(x){railItem(qsec,String(x));});}
  var ssec=railCard(body,"status","Status file");railRow(ssec,"next",String(val(info,"next",""))||"n/a");railRow(ssec,"waiting-on",String(val(info,"waitingOn",""))||"n/a");
}
function renderRail(){
  var host=q("chat-rail-body");if(!host){return;}
  var active=document.activeElement;
  if(active&&host.contains(active)&&/^(INPUT|TEXTAREA|SELECT)$/.test(active.tagName)){return;}
  clear(host);
  if(state.name==="grandplan"){railOrch(host);}else{railSystem(host);}
}
'@
}
