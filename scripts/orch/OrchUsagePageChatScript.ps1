# OrchUsagePageChatScript.ps1 - Chat view behaviour. Same-origin calls only; all data rendered as text.
. (Join-Path $PSScriptRoot 'OrchUsagePageChatSidebarScript.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatLogosScript.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatRailScript.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatMediaScript.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatComposerScript.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatProgressScript.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatDate.ps1')
foreach ($featureFile in @('OrchUsagePageChatResultCardsScript.ps1', 'OrchUsagePageChatSearchScript.ps1', 'OrchUsagePageChatAskScript.ps1')) {
    $featurePath = Join-Path $PSScriptRoot $featureFile
    if ([IO.File]::Exists($featurePath)) { . $featurePath }
}

function Get-OrchUsageChatScript {
$js = @'
(function(){
"use strict";
var panel=document.getElementById("panel-chat");
if(!panel){return;}
var dataEl=document.getElementById("orch-chat-data");
if(!dataEl){dataEl=document.getElementById("usage-data");} // full page keeps chat inside usage-data
var RAW=null;
try{RAW=dataEl?JSON.parse(dataEl.textContent):null;}catch(e){RAW=null;}
if(!RAW){return;}
var chat=RAW.chat||RAW;
var CTRL=null;
try{if(window.__ORCH_CTRL__&&window.__ORCH_CTRL__.token){CTRL=window.__ORCH_CTRL__;}}catch(e){CTRL=null;}
var SEEN_PREFIX="orchChatSeen:",COLLAPSE_KEY="orchChatCollapsed:",HEAD_KEY="orchChatHeadCollapsed",COMPOSE_KEY="orchChatComposeCollapsed";
var ACTIONS=[
 {action:"chat-send",label:"Send message"},
 {action:"chat-handoff",label:"Request handoff"},
 {action:"chat-pause",label:"Pause"},
 {action:"chat-resume",label:"Resume"}
];
var state={name:"grandplan",filter:"",loading:false,archived:false,collapsed:{}};
var headCollapsed=false,composeCollapsed=false;
var view=document.getElementById("chat-view");
var NS="http" + ":" + "//" + "www.w3.org/2000/svg";
function el(tag,cls,text){var e=document.createElement(tag);if(cls){e.className=cls;}if(text!==undefined&&text!==null){e.textContent=String(text);}return e;}
function q(id){return document.getElementById(id);}
function clear(node){while(node.firstChild){node.removeChild(node.firstChild);}}
function val(obj,key,def){if(obj===null||obj===undefined){return def;}if(typeof obj[key]==="undefined"||obj[key]===null){return def;}return obj[key];}
function arr(v){return Array.isArray(v)?v:[];}
function lsGet(key){try{return window.localStorage.getItem(key);}catch(e){return null;}}
function lsSet(key,value){try{window.localStorage.setItem(key,value);}catch(e){}}
function serverMode(){return (chat&&chat.serverMode===true)||!!(CTRL&&CTRL.token);}
function token(){return (CTRL&&CTRL.token)?String(CTRL.token):"";}
function canAct(){return serverMode()&&token().length>0;}
function note(text){var n=q("chat-send-note");if(n){n.textContent=String(text||"");}}
function stateName(v){v=String(v||"").toLowerCase();if(v==="working"||v==="running"){return "running";}if(v==="activity"||v==="active"){return "activity";}if(v==="waiting"){return "waiting";}if(v==="archived"){return "archived";}return "idle";}
function stateClass(v){return stateName(v);}
function driverName(v){v=String(v||"").toLowerCase();if(v==="deepseek"){return "DeepSeek";}if(v==="qwen"){return "Qwen (local)";}if(v==="codex"){return "Codex";}if(v==="antigravity"){return "Antigravity";}return "Claude";}
function actionsForDriver(d){d=String(d||"").toLowerCase();if(d==="codex"){return [ACTIONS[0]];}return ACTIONS;}
function pad(n){return (n<10?"0":"")+n;}
function when(stamp){var d=Date.parse(String(stamp||""));if(isNaN(d)){return String(stamp||"");}var x=new Date(d);var now=new Date();
  if(x.getFullYear()===now.getFullYear()&&x.getMonth()===now.getMonth()&&x.getDate()===now.getDate()){return pad(x.getHours())+":"+pad(x.getMinutes());}
  return pad(x.getMonth()+1)+"-"+pad(x.getDate())+" "+pad(x.getHours())+":"+pad(x.getMinutes());}
function relative(stamp){var d=Date.parse(String(stamp||""));if(isNaN(d)){return "";}var s=Math.max(0,(Date.now()-d)/1000);
  if(s<60){return "just now";}if(s<3600){return Math.floor(s/60)+"m";}if(s<86400){return Math.floor(s/3600)+"h";}
  if(s<604800){return Math.floor(s/86400)+"d";}var x=new Date(d);return pad(x.getMonth()+1)+"-"+pad(x.getDate());}
function baseName(path){var p=String(path||"");var parts=p.split(/[\\\/]/);return parts[parts.length-1]||p;}
function providerMark(driver,root){
  var d=String(driver||"claude").toLowerCase();if(["claude","deepseek","qwen","codex","antigravity"].indexOf(d)<0){d="claude";}
  var isRoot=root===true,label=isRoot?"Grand Orchestrator":driverName(d);
  var span=el("span","provider-mark driver-"+d);span.title=label+(isRoot?" - orch icon":" - current driver");
  span.setAttribute("data-driver",d);span.setAttribute("role","img");span.setAttribute("aria-label",label);
  var extra="";try{if(typeof window.__ORCH_PROVIDER_LOGO_CLASS__==="function"){extra=String(window.__ORCH_PROVIDER_LOGO_CLASS__(d,isRoot)||"");}}catch(e){extra="";}
  if(extra){span.className+=extra;span.appendChild(el("span","sr-only",label));return span;}
  var svg=document.createElementNS(NS,"svg");svg.setAttribute("viewBox","0 0 16 16");svg.setAttribute("focusable","false");
  var title=document.createElementNS(NS,"title");title.textContent=label;svg.appendChild(title);
  if(d==="deepseek"){
    var w=document.createElementNS(NS,"path");w.setAttribute("d","M1.6 9.2c2.4 0 3.2-2.4 5.3-2.4 1.4 0 2.1.9 2.7 1.8.7 1.1 1.4 1.8 2.6 1.8 1.1 0 1.8-.5 2.2-1.1");w.setAttribute("fill","none");w.setAttribute("stroke","currentColor");w.setAttribute("stroke-width","1.5");w.setAttribute("stroke-linecap","round");svg.appendChild(w);
    var c=document.createElementNS(NS,"circle");c.setAttribute("cx","11.8");c.setAttribute("cy","5.1");c.setAttribute("r","1.15");c.setAttribute("fill","currentColor");svg.appendChild(c);
  }else if(d==="qwen"){
    var h=document.createElementNS(NS,"path");h.setAttribute("d","M8 1.2l5.6 3.2v7.2L8 14.8l-5.6-3.2V4.4z");h.setAttribute("fill","none");h.setAttribute("stroke","currentColor");h.setAttribute("stroke-width","1.3");svg.appendChild(h);
    var o=document.createElementNS(NS,"circle");o.setAttribute("cx","8");o.setAttribute("cy","8");o.setAttribute("r","2.4");o.setAttribute("fill","none");o.setAttribute("stroke","currentColor");o.setAttribute("stroke-width","1.3");svg.appendChild(o);
  }else if(d==="codex"){
    var c=document.createElementNS(NS,"path");c.setAttribute("d","M11.9 4.4a5.1 5.1 0 1 0 0 7.2");c.setAttribute("fill","none");c.setAttribute("stroke","currentColor");c.setAttribute("stroke-width","1.5");c.setAttribute("stroke-linecap","round");svg.appendChild(c);
    var b1=document.createElementNS(NS,"path");b1.setAttribute("d","M6.6 6.1 4.8 8l1.8 1.9M9.4 6.1 11.2 8l-1.8 1.9");b1.setAttribute("fill","none");b1.setAttribute("stroke","currentColor");b1.setAttribute("stroke-width","1.2");b1.setAttribute("stroke-linecap","round");b1.setAttribute("stroke-linejoin","round");svg.appendChild(b1);
  }else if(d==="antigravity"){var a=document.createElementNS(NS,"path");a.setAttribute("d","M8 1.2 10 6l4.8 2L10 10l-2 4.8L6 10 1.2 8 6 6z");a.setAttribute("fill","none");a.setAttribute("stroke","currentColor");a.setAttribute("stroke-width","1.35");a.setAttribute("stroke-linejoin","round");svg.appendChild(a);}else{
    var s=document.createElementNS(NS,"path");s.setAttribute("d","M8 1.2v4.2M8 10.6v4.2M1.2 8h4.2M10.6 8h4.2M3.2 3.2l3 3M9.8 9.8l3 3M12.8 3.2l-3 3M6.2 9.8l-3 3");s.setAttribute("fill","none");s.setAttribute("stroke","currentColor");s.setAttribute("stroke-width","1.35");s.setAttribute("stroke-linecap","round");svg.appendChild(s);
  }
  span.appendChild(svg);span.appendChild(el("span","sr-only",label));return span;
}
function groups(){
  var out=[],raw=arr(val(chat,"sidebar",[]));
  raw.forEach(function(g){if(!g){return;}var rows=[];arr(val(g,"rows",[])).forEach(function(r){if(r){rows.push(r);}});
    out.push({title:String(val(g,"group","")),rows:rows});});
  var gp=null;
  out.forEach(function(g){var keep=[];g.rows.forEach(function(r){if(!gp&&String(val(r,"name",""))==="grandplan"){gp=r;}else{keep.push(r);}});g.rows=keep;});
  if(gp){out.unshift({title:"Grand Orchestrator",rows:[gp]});}
  return out;
}
function allRows(){
  var out=[],byName={};
  groups().forEach(function(g){
    g.rows.forEach(function(r){
      var name=String(val(r,"name",""));if(!name){return;}
      var d=Number(val(r,"depth",0));if(!isFinite(d)||d<0){d=0;}
      var parent=String(val(r,"parent",""));
      var m={row:r,name:name,title:String(val(r,"title",name)),depth:d,parent:parent,group:g.title,
        driver:String(val(r,"driver",val(r,"carrier","claude"))),stateWord:String(val(r,"stateWord",stateName(val(r,"state","idle")))),
        isArchived:val(r,"isArchived",false)===true,hasChildren:val(r,"hasChildren",false)===true,
        readOnly:val(r,"readOnly",false)===true,isOlder:val(r,"isOlder",false)===true,
        childCount:Number(val(r,"childCount",0))||0,runningChildCount:Number(val(r,"runningChildCount",0))||0};
      out.push(m);byName[name]=m;
    });
  });
  for(var i=0;i<out.length;i++){if(out[i].name!=="grandplan"&&!byName[out[i].parent]){out[i].parent="grandplan";out[i].depth=1;}}
  if(byName["grandplan"]){byName["grandplan"].parent="";byName["grandplan"].depth=0;byName["grandplan"].hasChildren=out.length>1;}
  return out;
}
function rowByName(name){var list=allRows();for(var i=0;i<list.length;i++){if(list[i].name===name){return list[i];}}return null;}
function childrenOf(name,list){var out=[];list.forEach(function(m){if(m.parent===name){out.push(m);}});return out;}
function descendantsRunning(name,list){var n=0;list.forEach(function(m){var p=m.parent,guard=0;while(p&&guard<100){if(p===name){if(m.stateWord==="running"){n++;}break;}var pm=null;for(var i=0;i<list.length;i++){if(list[i].name===p){pm=list[i];break;}}p=pm?pm.parent:"";guard++;}});return n;}
function isCollapsed(name){return state.collapsed[name]===true;}
function hiddenByCollapse(m,list){var p=m.parent,guard=0;while(p&&guard<100){if(isCollapsed(p)){return true;}var pm=null;for(var i=0;i<list.length;i++){if(list[i].name===p){pm=list[i];break;}}p=pm?pm.parent:"";guard++;}return false;}
function visibleForFilter(list){
  var filter=state.filter.toLowerCase(),visible={};
  if(!filter){list.forEach(function(m){visible[m.name]=true;});return visible;}
  function matches(m){return ((m.title+" "+m.name).toLowerCase()).indexOf(filter)>=0;}
  list.forEach(function(m){if(matches(m)){visible[m.name]=true;}});
  list.forEach(function(m){if(!visible[m.name]){return;}var p=m.parent,guard=0;while(p&&guard<100){visible[p]=true;var pm=null;for(var i=0;i<list.length;i++){if(list[i].name===p){pm=list[i];break;}}p=pm?pm.parent:"";guard++;}});
  // Showing a matching parent also keeps its children visible.
  list.forEach(function(m){if(visible[m.parent]){visible[m.name]=true;}});
  return visible;
}
function infoFor(name){var info=val(chat,"info",null);if(!info){return null;}return val(info,name,null);}
function threadFor(name){var t=val(chat,"threads",null);if(!t){return null;}var v=t[name];return Array.isArray(v)?v:null;}
function seenFor(name){return lsGet(SEEN_PREFIX+name)||"";}
function setSeen(name,utc){lsSet(SEEN_PREFIX+name,utc||new Date().toISOString());}
function unreadFor(m){
  var seen=seenFor(m.name);if(!seen){return 0;}
  var msgs=threadFor(m.name),n=0;
  if(msgs&&msgs.length){msgs.forEach(function(x){if(String(val(x,"utc",""))>seen&&String(val(x,"from",""))!=="user"){n++;}});return n;}
  if(String(val(m.row,"lastUtc",""))>seen&&String(val(m.row,"lastFrom",""))!=="user"){return 1;}
  return 0;
}
function markSeen(name,msgs){var latest="";arr(msgs).forEach(function(m){var u=String(val(m,"utc",""));if(u>latest){latest=u;}});
  if(!latest){var m=rowByName(name);latest=String(val(m?m.row:null,"lastUtc",""));}
  if(!latest){latest=new Date().toISOString();}setSeen(name,latest);}
function statePill(s){var p=el("span","chat-state-pill "+stateClass(s));p.appendChild(el("span","chat-dot "+stateClass(s)));p.appendChild(el("span",null,stateName(s)));return p;}
function actionButton(label,payload,enabled){
  var b=el("button","chat-action",label);b.type="button";b.setAttribute("data-chat-action",payload.action);b.disabled=!enabled;
  b.addEventListener("click",function(){
    if(payload.action==="chat-send"){expandComposer();note("Message "+state.name);return;}
    postAction(payload,function(j){if(j&&j.ok){refreshAfterAction();}});
  });
  return b;
}
function actionMenu(m){
  var wrap=el("div","chat-action-wrap"),toggle=el("button","chat-icon-btn chat-action-toggle","\u22ee");
  toggle.type="button";toggle.setAttribute("data-chat-menu",m.name);toggle.setAttribute("aria-label","Actions for "+m.title);toggle.setAttribute("aria-expanded","false");
  var menu=el("div","chat-action-menu");menu.setAttribute("data-action-menu",m.name);menu.hidden=true;
  actionsForDriver(m.driver).forEach(function(a){menu.appendChild(actionButton(a.label,{action:a.action,name:m.name},canAct()));});
  if(String(m.driver).toLowerCase()==="codex"){menu.appendChild(el("div","chat-action-note","queued mailbox only; no desktop pause"));}
  if(!canAct()){menu.appendChild(el("div","chat-action-note","actions off"));}
  toggle.addEventListener("click",function(ev){ev.stopPropagation();var show=menu.hidden;menu.hidden=!show;toggle.setAttribute("aria-expanded",show?"true":"false");});
  wrap.appendChild(toggle);wrap.appendChild(menu);return wrap;
}
function rowButton(m){
  var row=el("div","chat-tree-row");row.setAttribute("data-chat-node",m.name);row.style.paddingLeft=(4+m.depth*14)+"px";
  if(m.hasChildren){var col=el("button","chat-collapse",isCollapsed(m.name)?"\u25b8":"\u25be");col.type="button";col.setAttribute("data-collapse",m.name);col.setAttribute("aria-label",(isCollapsed(m.name)?"Expand ":"Collapse ")+m.title);col.setAttribute("aria-expanded",isCollapsed(m.name)?"false":"true");
    col.addEventListener("click",function(ev){ev.stopPropagation();state.collapsed[m.name]=!isCollapsed(m.name);renderSidebar();});row.appendChild(col);}
  else{row.appendChild(el("span","chat-collapse-spacer"));}
  var b=el("button","chat-row state-"+stateClass(m.stateWord));b.type="button";
  b.setAttribute("data-chat-name",m.name);b.setAttribute("data-depth",String(m.depth));
  b.setAttribute("data-parent",m.parent||"");b.setAttribute("data-state",m.stateWord);b.setAttribute("aria-current",m.name===state.name?"true":"false");
  b.appendChild(providerMark(m.driver,m.name==="grandplan"));
  b.appendChild(el("span","chat-dot "+stateClass(m.stateWord)));
  b.appendChild(el("span","chat-row-title",m.title||m.name));
  var side=el("span","chat-row-side");side.appendChild(el("span","chat-state-word",m.stateWord));
  var ago=relative(val(m.row,"lastUtc",""));if(ago){var w=el("span","chat-when",ago);w.title=String(val(m.row,"lastUtc",""));side.appendChild(w);}
  var u=unreadFor(m);if(u>0){side.appendChild(el("span","chat-unread",String(u)));}
  b.appendChild(side);b.addEventListener("click",function(){selectThread(m.name,true);});row.appendChild(b);
  if(m.isArchived){row.appendChild(el("span","chat-archived-tag","archived"));}
  row.appendChild(actionMenu(m));
  return row;
}
function topicsCtx(){return {chat:chat,stateRef:function(){return state;},el:el,clear:clear,val:val,arr:arr,lsGet:lsGet,lsSet:lsSet,providerMark:providerMark,driverName:driverName,stateName:stateName,relative:relative,rowButton:rowButton,allRows:allRows,rowByName:rowByName,childrenOf:childrenOf,descendantsRunning:descendantsRunning,isCollapsed:isCollapsed,hiddenByCollapse:hiddenByCollapse};}
function renderPinned(){
  var host=q("chat-pinned-row");if(!host){return;}
  clear(host);
  var m=rowByName("grandplan");
  if(m){host.appendChild(rowButton(m));}
  else{host.appendChild(el("div","chat-empty","Grand Orchestrator is unavailable in this state root."));}
}
function renderSidebar(){
  var host=q("chat-groups");if(!host){return;}
  renderPinned();
  if(!window.__orchChatSidebarRerender){window.__orchChatSidebarRerender=renderSidebar;}window.__orchChatOpenThread=function(n){selectThread(n,true);};
  if(window.__ORCH_CHAT_TOPICS__&&window.__ORCH_CHAT_TOPICS__.available(chat)){window.__ORCH_CHAT_TOPICS__.render(host,topicsCtx());return;}
  clear(host);
  var list=allRows(),visible=visibleForFilter(list),shown=0;
  var box=el("div","chat-group");box.setAttribute("data-chat-group","Grand Orchestrator");box.appendChild(el("div","chat-group-title","Grand Orchestrator"));host.appendChild(box);
  list.forEach(function(m){
    if(m.name==="grandplan"){return;}
    if(m.isArchived&&!state.archived){return;}
    if(!visible[m.name]){return;}
    if(hiddenByCollapse(m,list)){return;}
    box.appendChild(rowButton(m));shown++;
    if(isCollapsed(m.name)){var run=descendantsRunning(m.name,list);if(run>0){var kid=el("span","chat-run-kids",run+" running");kid.setAttribute("data-run-kids",m.name);box.appendChild(kid);}}
  });
  if(!shown){box.appendChild(el("div","chat-empty","No chats match the filter."));}
}
function renderHeadStatus(){
  var holder=q("chat-head-status"),off=q("chat-head-offline"),age=q("chat-head-age");
  if(!holder||!off||!age){return;}
  off.hidden=serverMode();
  var generated=String(val(chat,"generatedUtc","")),text="",made=Date.parse(generated);
  if(!isNaN(made)&&((Date.now()-made)/1000)>120){text=relative(generated);}
  if(text){age.textContent="data "+text+" old";}else{age.textContent="";}
  age.hidden=!text;
  holder.hidden=off.hidden&&age.hidden;
}
function renderHeader(){
  var m=rowByName(state.name),info=infoFor(state.name);
  var title=m?m.title:state.name;
  var t=q("chat-title");if(t){t.textContent=title||state.name;}
  var headToggleText=q("chat-head-toggle-text");if(headToggleText){headToggleText.textContent=title||state.name;}
  var b=q("chat-branch");if(b){var branch=String(val(info,"branch",""));b.textContent=branch||"no branch";}
  if(b&&b.parentNode){var oldMark=b.parentNode.querySelector(".chat-head-mark");if(oldMark){var nextMark=providerMark(m?m.driver:"claude",state.name==="grandplan");nextMark.className+=" chat-head-mark";b.parentNode.replaceChild(nextMark,oldMark);}}
  var s=q("chat-state");if(s){clear(s);s.appendChild(statePill(m?m.stateWord:"idle"));}
  var target=q("chat-composer-target");if(target){target.textContent="Message "+(title||state.name);target.setAttribute("data-chat-target",state.name);}
  var input=q("chat-input");if(input){input.placeholder="Message "+(title||state.name);}
  var hand=q("chat-handoff-text");
  if(hand){var text=String(val(info,"handoffText",""))||String(val(info,"handoffPath",""))||"No handoff file recorded.";hand.textContent=text;}
  renderHeadStatus();
  if(window.__ORCH_CHAT_TOPICS__&&window.__ORCH_CHAT_TOPICS__.available(chat)){window.__ORCH_CHAT_TOPICS__.header(q("chat-related"),topicsCtx());}
}
/*__ORCH_CHAT_MEDIA_JS__*/ /*__ORCH_CHAT_ASK_JS__*/
/*__ORCH_CHAT_DATE_JS__*/
function messageNode(m){
  var from=String(val(m,"from","system")).toLowerCase();
  if(["user","deepseek","claude","qwen","codex","antigravity","system","grandplan"].indexOf(from)<0){from="system";}
  var wrap=el("div","chat-msg from-"+from);
  wrap.setAttribute("data-message-id",String(val(m,"id","")));
  wrap.setAttribute("data-source-id",String(val(m,"sourceId","")));
  wrap.setAttribute("data-client-send-id",String(val(m,"clientSendId","")));
  var driver=from;var row=rowByName(state.name);
  if(from==="user"){driver="";}else if(from==="system"||from==="grandplan"){driver=row?row.driver:"claude";}
  wrap.setAttribute("data-driver",driver);
  var head=el("div","chat-msg-head");
  if(from!=="user"){head.appendChild(providerMark(driver,from==="system"||from==="grandplan"));}
  head.appendChild(el("span","chat-from",from));
  var feedProvider=String(val(m,"provider","")).toLowerCase();
  if(feedProvider==="codex"||feedProvider==="deepseek"||feedProvider==="claude"||feedProvider==="antigravity"){
    var sourceTitle=String(val(m,"sourceTitle",""))||String(val(m,"sourceChat",""));
    if(feedProvider==="codex"||feedProvider==="antigravity"){head.appendChild(providerMark(feedProvider));}
    var providerLabel=feedProvider==="codex"?"Codex":(feedProvider==="antigravity"?"Antigravity":feedProvider);
    head.appendChild(el("span","chat-feed-provider "+feedProvider,providerLabel+(sourceTitle?" \u00b7 "+sourceTitle:"")));
  }
  var route=String(val(m,"route","")).toLowerCase();
  if(route&&route!=="none"){head.appendChild(el("span","chat-route-tag",route));}
  var utc=String(val(m,"sourceUtc",""))||String(val(m,"utc",""));
  if(utc){var time=el("span","chat-time",when(utc));time.title=utc;head.appendChild(time);}
  var status=String(val(m,"delivery",""))||String(val(m,"status","")).toLowerCase();
  if(String(val(m,"kind",""))==="progress"&&typeof progressStateLabel==="function"){status=progressStateLabel(status);}
  if(val(m,"kind","")==="local-pending"){var labels={sending:"Sending",queued:"Queued",checking:"Checking status",working:"Working",waiting:"Waiting", "needs-you":"Needs you",failed:"Failed",finished:"Run finished · landing not verified",quiet:"Working · no activity",unverified:"Unverified"};
    status=labels[status]||"Sending";}
  if(status&&status!=="done"&&status!=="sent"){head.appendChild(el("span","chat-status chat-delivery",status));}
  wrap.appendChild(head);
  wrap.appendChild(el("div","chat-text",String(val(m,"text",""))));
  var media=chatMediaNode(m);if(media){wrap.appendChild(media);}var ask=typeof chatAskNode==="function"?chatAskNode(m):null;if(ask){wrap.appendChild(ask);}
  if(typeof appendLocalMessageControls==="function"){appendLocalMessageControls(wrap,m);}
  if(window.__ORCH_CHAT_RESULT_CARDS__&&typeof window.__ORCH_CHAT_RESULT_CARDS__.append==="function"){
    window.__ORCH_CHAT_RESULT_CARDS__.append(m,wrap);
  }
  var runDir=String(val(m,"runDir",""));
  if(runDir){var run=el("button","chat-rundir","run: "+baseName(runDir));run.type="button";run.title=runDir;run.setAttribute("data-run-dir",runDir);
    run.addEventListener("click",function(){copyText(runDir,function(ok){note(ok?"copied the run path":"copy failed");});});wrap.appendChild(run);}
  var ref=String(val(m,"ref",""));
  if(ref){var open=el("button","chat-ref","open "+ref);open.type="button";open.setAttribute("data-chat-ref",ref);
    open.addEventListener("click",function(){selectThread(ref,true);});wrap.appendChild(open);}
  return wrap;
}
var chatFollowBottom=true,chatLastScrollTop=0,chatRenderSignature="",chatRenderThread="";
function setChatScroll(host,top){if(!host){return;}host.scrollTop=top;chatLastScrollTop=host.scrollTop;}
function chatPinBottom(host){if(host){setChatScroll(host,host.scrollHeight);}}
function chatRenderFingerprint(msgs,loading){
  var out=[String(state.name||""),loading===true?"1":"0",String(arr(msgs).length),typeof progressActiveByRun==="undefined"?"":JSON.stringify(progressActiveByRun)];
  arr(msgs).forEach(function(m){if(!m){out.push("-");return;}var media=arr(val(m,"media",[]));out.push([String(val(m,"id","")),String(val(m,"status","")),String(val(m,"delivery","")),String(val(m,"kind","")),String(val(m,"text","")),
    String(media.length),String(val(m,"from","")),String(val(m,"provider","")),String(val(m,"sourceTitle","")),String(val(m,"sourceChat","")),String(val(m,"runId","")),String(val(m,"sourceId","")),String(val(m,"genMs","")),String(val(m,"jobId","")),String(val(m,"serverId","")),val(m,"retryable",false)===true?"1":"0",
    String(val(m,"messageId","")),String(val(m,"clientSendId","")),String(val(m,"utc","")),String(val(m,"sourceUtc","")),String(val(m,"route","")),String(val(m,"ref","")),String(val(m,"runDir","")),val(m,"retryEligible",false)===true?"1":"0",
    media.map(function(x){return String(val(x,"id",""))+"|"+String(val(x,"caption",""))+"|"+String(val(x,"alt",""))+"|"+String(val(x,"localPreviewUrl",""))+"|"+(val(x,"placeholder",false)===true?"1":"0");}).join(",")].join("\u001f"));});
  return out.join("\u001e");
}
function chatWatchImages(host){
  if(!host||typeof host.querySelectorAll!=="function"){return;}
  var imgs=host.querySelectorAll("img");for(var i=0;i<imgs.length;i++){(function(img){var done=false;function repin(){if(done){return;}done=true;if(chatFollowBottom){chatPinBottom(host);}}img.addEventListener("load",repin);img.addEventListener("error",repin);})(imgs[i]);}
}
function renderMessages(msgs,loading){
  var host=q("chat-messages");if(!host){return;}
  if(typeof mergeOptimisticMessages==="function"){msgs=mergeOptimisticMessages(state.name,arr(msgs));}
  var name=String(state.name||"");if(name!==chatRenderThread){chatRenderThread=name;chatFollowBottom=true;chatRenderSignature="";}
  var pending=q("chat-pending"),m=rowByName(state.name);
  if(pending){var provider=String(m?m.driver:"deepseek").toLowerCase();pending.textContent=(provider==="codex"?"Codex working...":(provider==="antigravity"?"Antigravity working...":(provider==="claude"?"Claude working...":"DeepSeek working...")));pending.hidden=!(m&&val(m.row,"pending",false)===true);}
  var signature=chatRenderFingerprint(msgs,loading);
  if(signature!==chatRenderSignature){chatRenderSignature=signature;if(typeof chatAskIndex==="function"){chatAskIndex(msgs);}var previousTop=host.scrollTop;clear(host);
    if(!msgs||!msgs.length){host.appendChild(el("div","chat-empty",loading?"Loading thread...":"No messages yet."));}else{appendChatMessages(host,msgs);applyChatDateDividers(host,msgs);}
    if(chatFollowBottom){chatPinBottom(host);}else{setChatScroll(host,previousTop);}chatWatchImages(host);}
  progressJumpButton(host);
}
function refreshAfterAction(){loadThread(state.name);poll();}
/*__ORCH_CHAT_TOP_CHIPS_JS__*/
function selectThread(name,user){
  state.name=name||"grandplan";if(user){resetProgressUnread();}
  var progressStatus=q("chat-progress-status");if(progressStatus){progressStatus.hidden=state.name!=="grandplan"||!serverMode();}
  if(window.__ORCH_CHAT_RESULT_CARDS__&&window.__ORCH_CHAT_RESULT_CARDS__.setContext){window.__ORCH_CHAT_RESULT_CARDS__.setContext({name:state.name,serverMode:serverMode()});}
  if(window.__ORCH_CHAT_SEARCH__&&window.__ORCH_CHAT_SEARCH__.setContext){window.__ORCH_CHAT_SEARCH__.setContext({name:state.name,serverMode:serverMode()});}
  if(user&&view){view.classList.remove("chat-sidebar-open");var menu=q("chat-menu");if(menu){menu.setAttribute("aria-expanded","false");}}
  var m=rowByName(name);
  if(m&&m.readOnly&&!threadFor(name)){
    state.loading=false;renderMessages([],false);note("read-only run - no thread to open");
    renderSidebar();renderHeader();renderTopChips();return;
  }
  var msgs=threadFor(state.name);
  if(msgs){state.loading=false;renderMessages(msgs,false);markSeen(state.name,msgs);}
  else if(serverMode()){state.loading=true;renderMessages([],true);loadThread(state.name);}
  else{state.loading=false;renderMessages([],false);}
  renderSidebar();renderHeader();renderTopChips();
}
var chatStateBusy=false,chatStateSequence=0,chatStateController=null,chatStateTimer=null,chatStateRefreshPending=false;
var threadBusy=false,threadBusyName="",threadSequence=0,threadController=null,threadTimer=null,threadRefreshPending=false,chatThreadLoaded={};
function chatPollingActive(){return document.visibilityState!=="hidden"&&(!document.body||document.body.classList.contains("tab-chat"));}
function chatKeepLoadedThreads(cached){if(!chat.threads){chat.threads={};}Object.keys(cached).forEach(function(k){if(chatThreadLoaded[k]){chat.threads[k]=cached[k];}else if(!chat.threads[k]){chat.threads[k]=cached[k];}});} // a loaded thread owns its array: the thread poll brings new messages in, a preview must not shrink it
function cancelChatPoll(controller,timer){window.clearTimeout(timer);if(controller){controller.abort();}}
function loadThread(name){
  if(!serverMode()||!chatPollingActive()){return;}
  if(threadBusy&&threadBusyName===name){threadRefreshPending=true;return;}
  if(threadBusy&&threadController){threadSequence++;cancelChatPoll(threadController,threadTimer);threadBusy=false;threadController=threadTimer=null;}
  var sequence=++threadSequence,controller=new AbortController(),timer=window.setTimeout(function(){controller.abort();},15000);threadBusy=true;threadBusyName=name;threadController=controller;threadTimer=timer;threadRefreshPending=false;
  fetch("/api/thread?name="+encodeURIComponent(name)+"&last=80",{signal:controller.signal}).then(function(r){if(controller.signal.aborted){throw new Error("thread poll aborted");}return r.json();}).then(function(j){
    if(controller.signal.aborted||sequence!==threadSequence||!chatPollingActive()||state.name!==name){return;}
    var msgs=mergeProgress(name,arr(j?j.messages:[]));
    if(!chat.threads){chat.threads={};}
    chat.threads[name]=msgs;state.loading=false;chatThreadLoaded[name]=true;
    renderMessages(msgs,false);markSeen(name,msgs);renderSidebar();
  }).catch(function(){if(sequence===threadSequence&&chatPollingActive()){state.loading=false;}})
    .then(function(){window.clearTimeout(timer);if(sequence!==threadSequence){return;}threadBusy=false;threadBusyName="";threadController=threadTimer=null;if(threadRefreshPending&&chatPollingActive()&&state.name===name){loadThread(name);}});
}
/*__ORCH_CHAT_PROGRESS_JS__*/
function postAction(payload,done,failed){
  if(!canAct()){note("start orch serve to enable actions");return;}
  fetch("/api/action",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":token()},body:JSON.stringify(payload)})
    .then(function(r){return r.json();}).then(function(j){note(replyText(j));if(done){done(j);}})
    .catch(function(e){note(String(e));if(failed){failed(e);}});
}
function replyText(j){if(!j){return "no reply";}if(j.ok){var text=String(j.action||"done");if(j.status){text+=" \u00b7 "+j.status;}if(j.note){text+=" \u00b7 "+j.note;}return text;}return String(j.error||j.note||"request failed");}
function copyText(text,done){
  function fallback(){var a=document.createElement("textarea");a.value=text;a.setAttribute("readonly","");a.style.position="fixed";a.style.left="-9999px";
    document.body.appendChild(a);a.select();var ok=false;try{ok=document.execCommand("copy");}catch(e){ok=false;}document.body.removeChild(a);done(ok);}
  if(navigator.clipboard&&navigator.clipboard.writeText){navigator.clipboard.writeText(text).then(function(){done(true);},fallback);}else{fallback();}
}
/*__ORCH_CHAT_COMPOSER_JS__*/
var HIGHLIGHTS_KEY="orchChatHighlightsCollapsed",highlightsItems=[],highlightsCollapsed=false;
function renderHighlights(){
  var host=q("chat-highlights"),list=q("chat-highlights-list"),btn=q("chat-highlights-toggle");
  if(!host||!list||!btn){return;}
  clear(list);
  var n=highlightsItems.length;host.hidden=!n;
  if(!n){btn.textContent="Highlights";return;}
  var collapsed=highlightsCollapsed===true;
  host.setAttribute("data-collapsed",collapsed?"true":"false");
  btn.setAttribute("aria-expanded",collapsed?"false":"true");
  btn.textContent=collapsed?("Highlights ("+n+" new)"):("Highlights ("+n+")");
  highlightsItems.slice(0,3).forEach(function(h){
    var row=el("li","chat-highlight");
    row.appendChild(el("span","chat-highlight-meta",when(val(h,"utc",""))+" \u00b7 "+String(val(h,"thread",""))));
    row.appendChild(el("span","chat-highlight-text",String(val(h,"sentence",""))));
    arr(val(h,"images",[])).forEach(function(img){
      var id=String(val(img,"id",""));
      if(!/^[a-f0-9]{64}$/.test(id)){return;}
      var a=el("a","chat-highlight-image");a.href="/media/"+encodeURIComponent(id);
      a.target="_blank";a.rel="noopener noreferrer";
      var im=el("img");im.src=a.href;im.alt=String(val(img,"alt","highlight image"));im.width=320;im.height=200;im.loading="lazy";im.decoding="async";
      a.appendChild(im);row.appendChild(a);
    });
    list.appendChild(row);
  });
}
function loadHighlights(){
  if(!chatPollingActive()||!serverMode()||!canAct()){return;}
  fetch("/api/highlights",{headers:{"X-Orch-Token":token()}}).then(function(r){return r.json();}).then(function(j){
    if(!chatPollingActive()||!j||j.ok!==true){return;}
    highlightsItems=arr(j.highlights);renderHighlights();
  }).catch(function(){});
}
function initHighlights(){
  highlightsCollapsed=lsGet(HIGHLIGHTS_KEY)==="1";
  var btn=q("chat-highlights-toggle");
  if(btn){btn.addEventListener("click",function(){
    highlightsCollapsed=!highlightsCollapsed;
    lsSet(HIGHLIGHTS_KEY,highlightsCollapsed?"1":"0");
    renderHighlights();
  });}
  renderHighlights();
}
function poll(){
  if(!serverMode()||!chatPollingActive()){return;}if(chatStateBusy){chatStateRefreshPending=true;return;}
  chatStateBusy=true;var sequence=++chatStateSequence,controller=new AbortController(),timer=window.setTimeout(function(){controller.abort();},15000);chatStateController=controller;chatStateTimer=timer;
  fetch("/api/state",{signal:controller.signal}).then(function(r){if(controller.signal.aborted){throw new Error("state poll aborted");}if(r.status===304){return null;}return r.json();}).then(function(s){
    if(controller.signal.aborted||sequence!==chatStateSequence||!chatPollingActive()||!s||!s.chat){return;}
    var cached=chat.threads||{};chat=s.chat;
    if(composerInitialized){syncComposer();}
    chatKeepLoadedThreads(cached);
    if(chat.serverMode!==true){chat.serverMode=true;}
    applyMode();renderSidebar();renderHeader();renderTopChips();
    if(serverMode()){loadThread(state.name);}if(window.__orchPlaygroundRefresh){window.__orchPlaygroundRefresh();}
  }).catch(function(){}).then(function(){window.clearTimeout(timer);if(sequence!==chatStateSequence){return;}chatStateBusy=false;chatStateController=chatStateTimer=null;if(chatStateRefreshPending){chatStateRefreshPending=false;if(chatPollingActive()&&serverMode()){poll();}}});
}
function resumeChatPolling(){if(chatPollingActive()&&serverMode()){loadThread(state.name);poll();pollProgress();loadHighlights();}}
function suspendChatPolling(){
  chatStateSequence++;cancelChatPoll(chatStateController,chatStateTimer);chatStateBusy=false;chatStateController=chatStateTimer=null;chatStateRefreshPending=false;
  threadSequence++;cancelChatPoll(threadController,threadTimer);threadBusy=false;threadBusyName="";threadController=threadTimer=null;threadRefreshPending=false;
  progressSequence++;cancelChatPoll(progressController,progressTimer);progressBusy=false;progressController=progressTimer=null;
}
function syncChatPolling(){if(chatPollingActive()){resumeChatPolling();}else{suspendChatPolling();}}
function applyHeadCollapse(){
  var head=q("chat-head"),btn=q("chat-head-toggle"),icon=q("chat-head-toggle-icon");
  if(head){head.setAttribute("data-collapsed",headCollapsed?"true":"false");}
  if(btn){btn.setAttribute("aria-expanded",headCollapsed?"false":"true");}
  if(icon){icon.textContent=headCollapsed?"▸":"▾";}
}
function applyComposeCollapse(){
  var wrap=q("chat-compose"),btn=q("chat-compose-toggle");
  if(wrap){wrap.setAttribute("data-collapsed",composeCollapsed?"true":"false");}
  if(btn){btn.setAttribute("aria-expanded",composeCollapsed?"false":"true");btn.textContent=composeCollapsed?"Message bar (collapsed)":"Hide message bar";}
}
function setComposeCollapsed(next){
  composeCollapsed=!!next;lsSet(COMPOSE_KEY,composeCollapsed?"1":"0");applyComposeCollapse();
}
function expandComposer(){
  if(composeCollapsed){setComposeCollapsed(false);}
  var input=q("chat-input");if(input&&input.focus){input.focus();}
}
function initCollapse(){
  headCollapsed=lsGet(HEAD_KEY)==="1";composeCollapsed=lsGet(COMPOSE_KEY)==="1";
  var headBtn=q("chat-head-toggle");if(headBtn){headBtn.addEventListener("click",function(){headCollapsed=!headCollapsed;lsSet(HEAD_KEY,headCollapsed?"1":"0");applyHeadCollapse();});}
  var composeBtn=q("chat-compose-toggle");if(composeBtn){composeBtn.addEventListener("click",function(){setComposeCollapsed(!composeCollapsed);});}
  applyHeadCollapse();applyComposeCollapse();
  document.addEventListener("keydown",function(ev){
    if(ev.defaultPrevented||ev.ctrlKey||ev.metaKey||ev.altKey){return;}
    var t=ev.target||{},tag=String(t.tagName||"").toUpperCase();
    if(tag==="INPUT"||tag==="TEXTAREA"||tag==="SELECT"||t.isContentEditable){return;}
    if(ev.key==="/"){ev.preventDefault();expandComposer();}
  });
}
function applyMode(){
  var sendBtn=q("chat-send"),noteEl=q("chat-send-note"),panel=q("panel-chat");
  var server=serverMode(),ready=canAct();
  if(sendBtn){
    sendBtn.textContent=server?"Send":"Copy command";
    sendBtn.setAttribute("data-chat-mode",server?"server":"static");
    sendBtn.disabled=(server&&!ready);
  }
  if(noteEl){
    var text=server?(ready?"Enter sends \u00b7 Shift+Enter adds a line":"start orch serve to enable actions"):"Static page \u00b7 Copy command copies the orch chat line";
    noteEl.textContent=text;noteEl.setAttribute("data-chat-mode",server?"server":"static");
  }
  if(panel){panel.setAttribute("data-chat-server",server?"true":"false");}
}
function init(){
  var sendBtn=q("chat-send");applyMode();initComposer();initHighlights();initCollapse();
  var filter=q("chat-filter");
  if(filter){filter.addEventListener("input",function(){state.filter=this.value;renderSidebar();});}
  var archived=q("chat-archived-toggle");
  if(archived){archived.addEventListener("change",function(){state.archived=!!this.checked;renderSidebar();});}
  var input=q("chat-input");
  if(input){input.addEventListener("input",function(){});input.addEventListener("keydown",function(ev){
    if(ev.key==="Enter"&&!ev.shiftKey&&!ev.isComposing){ev.preventDefault();send();}});}
  if(sendBtn){sendBtn.addEventListener("click",send);}
  var hand=q("chat-handoff"),handPanel=q("chat-handoff-panel"),handClose=q("chat-handoff-close");
  if(hand&&handPanel){hand.addEventListener("click",function(){var show=handPanel.hidden;handPanel.hidden=!show;hand.setAttribute("aria-expanded",show?"true":"false");});}
  if(handClose&&handPanel){handClose.addEventListener("click",function(){handPanel.hidden=true;if(hand){hand.setAttribute("aria-expanded","false");}});}
  var jumpLatest=q("chat-jump-latest");if(jumpLatest){jumpLatest.addEventListener("click",function(){var host=q("chat-messages");chatFollowBottom=true;if(host){chatPinBottom(host);}resetProgressUnread();});}
  var messagesHost=q("chat-messages");if(messagesHost){messagesHost.addEventListener("scroll",function(){if(messagesHost.scrollTop<chatLastScrollTop-2){chatFollowBottom=false;}else if(progressAtBottom(messagesHost)){chatFollowBottom=true;}chatLastScrollTop=messagesHost.scrollTop;if(progressAtBottom(messagesHost)){progressUnread=0;}progressJumpButton(messagesHost);});}
  var menu=q("chat-menu");if(menu){menu.addEventListener("click",function(){var on=view.classList.toggle("chat-sidebar-open");menu.setAttribute("aria-expanded",on?"true":"false");});}
  var sideClose=q("chat-sidebar-close");if(sideClose){sideClose.addEventListener("click",function(){view.classList.remove("chat-sidebar-open");if(menu){menu.setAttribute("aria-expanded","false");}});}
  document.addEventListener("click",function(ev){var t=ev.target;if(!t||!t.closest){return;}
    document.querySelectorAll(".chat-action-menu").forEach(function(m){if(!m.hidden&&!m.contains(t)&&!t.closest(".chat-action-toggle")){m.hidden=true;}});});
  if(chat&&chat.chatsError){note("chats unavailable: "+String(chat.chatsError));}
  if(chat&&chat.codexError){note("codex chats unavailable: "+String(chat.codexError));}
  var rows=allRows(),names=rows.map(function(m){return m.name;});
  if(names.indexOf("grandplan")>=0){state.name="grandplan";}else if(names.length){state.name=names[0];}
  selectThread(state.name,false);
  if(serverMode()){loadThread(state.name);if(!chat||chat.serverMode!==true){poll();}pollProgress();window.setInterval(function(){if(document.visibilityState!=="hidden"){pollProgress();}},8000);loadHighlights();window.setInterval(function(){if(document.visibilityState!=="hidden"){loadHighlights();}},30000);}
  document.addEventListener("visibilitychange",syncChatPolling);
  var chatTabChanged=function(ev){var t=ev.target;if(t&&t.closest&&t.closest("[role=tab]")){window.setTimeout(syncChatPolling,0);}};
  document.addEventListener("click",chatTabChanged);document.addEventListener("keydown",chatTabChanged);
  window.addEventListener("hashchange",function(){window.setTimeout(syncChatPolling,0);});
  window.setInterval(function(){renderSidebar();renderHeader();},60000);
  window.setInterval(renderHeadStatus,30000);
  if(!window.__orchChatSidebarRerender){window.__orchChatSidebarRerender=renderSidebar;}window.__orchChatOpenThread=function(n){selectThread(n,true);};
  if(window.__ORCH_CHAT_TOPICS__&&window.__ORCH_CHAT_TOPICS__.available(chat)){window.__ORCH_CHAT_TOPICS__.init(topicsCtx());}
}
/* T13r live redraw hook: /api/live carries the same chat section; keep threads cached. */
window.__orchChatLive=function(next){
  if(!next||!serverMode()){return;}
  var cached=chat.threads||{};
  chat=next;
  if(composerInitialized){syncComposer();}
  chatKeepLoadedThreads(cached);
  if(chat.serverMode!==true){chat.serverMode=true;}
  applyMode();
  renderSidebar();renderHeader();renderTopChips();
  if(serverMode()){loadThread(state.name);}if(window.__orchPlaygroundRefresh){window.__orchPlaygroundRefresh();}
};
window.__ORCH_CHAT_RETRY_JOB__=function(body){
  if(!canAct()){return Promise.reject(new Error("Start the chat server to retry a failed job."));}
  if(!body||!body.name||!body.messageId||!/^[0-9a-f-]{36}$/i.test(String(body.clientSendId||""))){
    return Promise.reject(new Error("Retry request is missing a valid job or attempt ID."));
  }
  return fetch("/api/action",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":token()},
    body:JSON.stringify({action:"retry",kind:"chat-job",name:String(body.name),messageId:String(body.messageId),clientSendId:String(body.clientSendId)})})
    .then(function(r){return r.json().then(function(j){if(!r.ok){j.httpStatus=r.status;}return j;});});
};
/*__ORCH_CHAT_RESULT_CARDS_JS__*/
/*__ORCH_CHAT_SEARCH_JS__*/
if(document.readyState==="loading"){document.addEventListener("DOMContentLoaded",init);}else{init();}
})();
'@
    if (Test-Path function:Get-OrchUsageChatSidebarScript) {
        $js += "`r`n" + (Get-OrchUsageChatSidebarScript)
    }
    if (Test-Path function:Get-OrchUsageChatTopChipsScript) {
        $js = $js.Replace('/*__ORCH_CHAT_TOP_CHIPS_JS__*/', (Get-OrchUsageChatTopChipsScript))
    }
    if (Test-Path function:Get-OrchUsageChatMediaScript) {
        $js = $js.Replace('/*__ORCH_CHAT_MEDIA_JS__*/', (Get-OrchUsageChatMediaScript))
    }
    if (Test-Path function:Get-OrchUsageChatAskScript) { $js = $js.Replace('/*__ORCH_CHAT_ASK_JS__*/', (Get-OrchUsageChatAskScript)) }
    if (Test-Path function:Get-OrchUsageChatComposerScript) {
        $js = $js.Replace('/*__ORCH_CHAT_COMPOSER_JS__*/', (Get-OrchUsageChatComposerScript))
    }
    if (Test-Path function:Get-OrchUsageChatProgressScript) {
        $js = $js.Replace('/*__ORCH_CHAT_PROGRESS_JS__*/', (Get-OrchUsageChatProgressScript))
    }
    if (Test-Path function:Get-OrchUsageChatResultCardsScript) {
        $js = $js.Replace('/*__ORCH_CHAT_RESULT_CARDS_JS__*/', (Get-OrchUsageChatResultCardsScript))
    } else {
        $js = $js.Replace('/*__ORCH_CHAT_RESULT_CARDS_JS__*/', '')
    }
    if (Test-Path function:Get-OrchUsageChatSearchScript) {
        $js = $js.Replace('/*__ORCH_CHAT_SEARCH_JS__*/', (Get-OrchUsageChatSearchScript))
    } else {
        $js = $js.Replace('/*__ORCH_CHAT_SEARCH_JS__*/', '')
    }
    $js = $js.Replace('/*__ORCH_CHAT_DATE_JS__*/', (Get-OrchUsageChatDateScript))
    if ($js.Contains('/*__ORCH_CHAT_')) { throw 'chat: a client-script placeholder was not replaced' }
    $prefix = ''
    if (Test-Path function:Get-OrchUsageChatLogosScript) {
        $prefix = (Get-OrchUsageChatLogosScript) + "`r`n"
    }
    return $prefix + $js
}
