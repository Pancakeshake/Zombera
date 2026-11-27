# OrchUsagePageScript.ps1 - the page's only script. No network and no external asset.
. (Join-Path $PSScriptRoot 'OrchUsagePageLive.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageAgents.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageCliHistoryUi.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageUx.ps1')
if (-not (Test-Path function:Get-OrchUsagePlanScript)) { . (Join-Path $PSScriptRoot 'OrchUsagePagePlan.ps1') }
$script:OrchUsagePageJs = @'
(function(){
"use strict";
var DATA = JSON.parse(document.getElementById("usage-data").textContent);
var refreshAttempt=0,refreshBaseline=null;
var CTRL = null;
try { if (window.__ORCH_CTRL__ && window.__ORCH_CTRL__.token) { CTRL = window.__ORCH_CTRL__; } } catch (e) { CTRL = null; }
var NS = "http" + ":" + "//" + "www.w3.org/2000/svg";
var TAB_KEY = "orchUsageTab", THEME_KEY = "orchUsageTheme";
function el(tag, cls, text){var e=document.createElement(tag);if(cls){e.className=cls;}if(text!==undefined&&text!==null){e.textContent=String(text);}return e;}
function iconEl(name){var s=el("span","ico ico-"+name);s.setAttribute("aria-hidden","true");return s;}
function appendIcons(parent,names){if(!names){return;}names.forEach(function(n){if(n){parent.appendChild(iconEl(n));}});}
function fmtDur(ms){var s=Math.max(0,Number(ms||0)/1000);var h=Math.floor(s/3600);var m=Math.floor((s%3600)/60);var sec=s-h*3600-m*60;function p(x){return (x<10?"0":"")+x;}var tail=sec.toFixed(1);if(sec<10){tail="0"+tail;}return h>0?(h+":"+p(m)+":"+tail):(m+":"+tail);}
function fmt(n){n=Number(n||0);if(Math.abs(n)>=1e9){return (n/1e9).toFixed(1)+"B";}if(Math.abs(n)>=1e6){return (n/1e6).toFixed(1)+"M";}if(Math.abs(n)>=1e3){return (n/1e3).toFixed(1)+"K";}return String(Math.round(n));}
function fmt1(n){return Number(n||0).toLocaleString(undefined,{maximumFractionDigits:1});}
function money(n){var usd="$"+Number(n||0).toFixed(4);var fx=DATA.fx;if(fx&&fx.available&&Number(fx.rate)>0){return usd+" USD \u00b7 A"+"$"+(Number(n||0)*Number(fx.rate)).toFixed(2);}return usd;}
function clock(v){v=Number(v||0);if(v<0){v=0;}var h=Math.floor(v/3600);var m=Math.floor((v%3600)/60);var s=Math.floor(v%60);function p(x){return (x<10?"0":"")+x;}return h>0?(h+":"+p(m)+":"+p(s)):(p(m)+":"+p(s));}
function ssGet(k){try{return window.sessionStorage.getItem(k);}catch(e){return null;}}
function ssSet(k,v){try{window.sessionStorage.setItem(k,v);}catch(e){}}
function actionsOn(){return !!(CTRL&&CTRL.token);}
function showReply(obj){
  var node=document.getElementById("action-reply");if(!node){return;}
  var text="";try{text=JSON.stringify(obj,null,2);}catch(e){text=String(obj);}
  node.textContent=text||"(no reply)";
}
function postAction(payload,done,failed){
  if(!actionsOn()){showReply({ok:false,error:"start orch serve to enable actions"});return;}
  fetch("/api/action",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":CTRL.token},body:JSON.stringify(payload)})
    .then(function(r){return r.json();})
    .then(function(j){showReply(j);if(done){done(j);}})
    .catch(function(e){showReply({ok:false,error:String(e)});if(failed){failed(e);}});
}
function holdNames(holds){var out=[];(holds||[]).forEach(function(h){if(h&&h.name){out.push(String(h.name));}});return out;}
function updateHoldState(){
  var node=document.getElementById("hold-state");if(!node){return;}
  var names=holdNames(DATA.holds||[]);
  node.textContent=names.length?("paused \u00b7 "+names.join(", ")):"running \u00b7 no holds";
  var pause=document.getElementById("pause-btn"),resume=document.getElementById("resume-btn");
  var all=["bridge-launch","blender","commits"].every(function(n){return names.indexOf(n)>=0;});
  var dash=(DATA.holds||[]).some(function(h){return h&&h.actor==="user-dashboard";});
  if(pause){pause.disabled=!actionsOn()||all;}
  if(resume){resume.disabled=!actionsOn()||!dash;}
}
function updateInbox(n){
  var node=document.getElementById("inbox-line");if(node){node.textContent="dispatch inbox: "+Number(n||0)+" new";}
}
function refreshState(){
  if(!actionsOn()){return;}
  fetch("/api/state").then(function(r){if(r.status===304){return null;}return r.json();}).then(function(s){
    if(!s){return;}
    DATA.holds=s.holds||[];if(DATA.orch){DATA.orch.holds=DATA.holds;}updateHoldState();updateInbox(s.inboxNew);
  }).catch(function(){});
}
function initControls(){
  var note=document.getElementById("serve-note");
  var pause=document.getElementById("pause-btn"),resume=document.getElementById("resume-btn");
  if(!actionsOn()){
    if(note){note.hidden=false;}
    if(pause){pause.disabled=true;}
    if(resume){resume.disabled=true;}
    return;
  }
  if(note){note.hidden=true;}
  if(pause){pause.disabled=false;pause.addEventListener("click",function(){postAction({action:"pause"},function(j){if(j&&j.ok){if(Array.isArray(j.holds)&&window.__orchSyncLiveHolds){window.__orchSyncLiveHolds(j.holds);}else{refreshState();}}});});}
  if(resume){resume.disabled=false;resume.addEventListener("click",function(){postAction({action:"resume"},function(j){if(j&&j.ok){if(Array.isArray(j.holds)&&window.__orchSyncLiveHolds){window.__orchSyncLiveHolds(j.holds);}else{refreshState();}}});});}
  if(Array.isArray(window.__ORCH_LIVE_HOLDS__)){DATA.holds=window.__ORCH_LIVE_HOLDS__;if(DATA.orch){DATA.orch.holds=DATA.holds;}}
  window.__orchSyncLiveHolds=function(h){if(!Array.isArray(h)){return;}DATA.holds=h;if(DATA.orch){DATA.orch.holds=h;}updateHoldState();if(window.__orchPlaygroundSyncHolds){window.__orchPlaygroundSyncHolds(h);}};
  updateHoldState();
  updateInbox(DATA.dispatch?DATA.dispatch.inboxNew:0);
}
function statusClass(s){if(s==="Running"){return "running";}if(s==="Working (activity)"){return "waiting";}if(s==="Waiting"){return "waiting";}if(s==="Stopped / no report"){return "stopped";}if(s==="Failed"){return "failed";}return "completed";}
function statusIcon(s){if(s==="Running"){return "\u25B6";}if(s==="Working (activity)"){return "\u2022";}if(s==="Waiting"){return "\u25F7";}if(s==="Stopped / no report"){return "!";}if(s==="Failed"){return "\u2715";}return "\u2713";}
function copyText(text, done){
  function fallback(){
    var a=document.createElement("textarea");a.value=text;a.setAttribute("readonly","");a.style.position="fixed";a.style.left="-9999px";
    document.body.appendChild(a);a.select();var ok=false;try{ok=document.execCommand("copy");}catch(e){ok=false;}document.body.removeChild(a);done(ok);
  }
  if(navigator.clipboard&&navigator.clipboard.writeText){
    navigator.clipboard.writeText(text).then(function(){done(true);},fallback);
  } else { fallback(); }
}
function tickElapsed(){
  var nodes=document.querySelectorAll("[data-start]");
  for(var i=0;i<nodes.length;i++){var s=(Date.now()-Number(nodes[i].getAttribute("data-start")))/1000;nodes[i].textContent=clock(s);}
  var cli=document.querySelectorAll("[data-cli-start]");
  for(var j=0;j<cli.length;j++){var ms=Date.now()-Number(cli[j].getAttribute("data-cli-start"));cli[j].textContent=fmtDur(ms);}
}
function initCliFilters(){
  var buttons=document.querySelectorAll("[data-cli-filter]");
  if(!buttons.length){return;}
  function apply(tool){
    buttons.forEach(function(b){b.setAttribute("aria-pressed",b.getAttribute("data-cli-filter")===tool?"true":"false");});
    var rows=document.querySelectorAll("#cli-table tbody tr");
    for(var i=0;i<rows.length;i++){rows[i].style.display=(tool==="all"||rows[i].getAttribute("data-tool")===tool)?"":"none";}
  }
  buttons.forEach(function(b){b.addEventListener("click",function(){apply(b.getAttribute("data-cli-filter"));});});
  apply("all");
}
function renderUsageTiles(){
  var box=document.getElementById("usage-tiles");if(!box){renderTokenTotals();return;}
  while(box.children.length>1){box.removeChild(box.lastChild);}
  var tok=DATA.tokens||{};
  function tile(title,sum,label){
    var t=el("div","card");t.appendChild(el("div","label",title));t.appendChild(el("div","big",fmt(sum.total)));
    t.appendChild(el("div","sub",label+" \u00b7 "+fmt1(sum.messages)+" messages/steps"));
    var sp=el("div","split");
    [["input",sum.input],["cache write",sum.cacheWrite],["cache read",sum.cacheRead],["output",sum.output]].forEach(function(r){sp.appendChild(el("span",null,r[0]));sp.appendChild(el("span",null,fmt(r[1])+"  "));});
    t.appendChild(sp);t.appendChild(el("div","sub","cache-read share "+fmt1(sum.cacheReadShare)+"%"));return t;
  }
  box.appendChild(tile("Claude today",tok.todayClaude||{}, "Claude tokens"));
  box.appendChild(tile("DeepSeek today",tok.todayDeepSeek||{}, "DeepSeek tokens"));
  box.appendChild(tile("Claude last 7 days",tok.weekClaude||{}, "Claude tokens"));
  box.appendChild(tile("DeepSeek last 7 days",tok.weekDeepSeek||{}, "DeepSeek tokens"));
}
function svgEl(tag,attrs){var e=document.createElementNS(NS,tag);for(var k in attrs){if(Object.prototype.hasOwnProperty.call(attrs,k)){e.setAttribute(k,attrs[k]);}}return e;}
function cleanMax(v){if(v<=0){return 1;}var p=Math.pow(10,Math.floor(Math.log(v)/Math.LN10));var n=v/p;if(n<=1){return p;}if(n<=2){return 2*p;}if(n<=5){return 5*p;}return 10*p;}
function roundedTop(x,y,w,h){var r=Math.min(4,w/2,Math.max(0,h));return "M"+x+","+(y+h)+" L"+x+","+(y+r)+" Q"+x+","+y+" "+(x+r)+","+y+" L"+(x+w-r)+","+y+" Q"+(x+w)+","+y+" "+(x+w)+","+(y+r)+" L"+(x+w)+","+(y+h)+" Z";}
var TYPES=[["input","input","--accent"],["cacheWrite","cache write","--green"],["cacheRead","cache read","--blue"],["output","output","--amber"]];
function chartProviderTitle(p){return p==="claude"?"Claude":(p==="codex"?"Codex":(p==="antigravity"?"Antigravity":"DeepSeek"));}
function renderChart(provider,hostId){
  var host=document.getElementById(hostId);if(!host){return;}while(host.firstChild){host.removeChild(host.firstChild);}
  var by={};(DATA.days||[]).forEach(function(d){if(d.provider===provider){by[d.date]=d;}});
  var dates=Object.keys(by).sort();if(dates.length>30){dates=dates.slice(dates.length-30);}
  var pTitle=chartProviderTitle(provider);
  host.appendChild(el("div","chart-title",pTitle+" tokens per day"));
  if(!dates.length){var emptyMsg=(provider==="codex"&&DATA.codexUsage&&DATA.codexUsage.notice)?String(DATA.codexUsage.notice):((provider==="antigravity"&&DATA.antigravityUsage&&DATA.antigravityUsage.notice)?String(DATA.antigravityUsage.notice):"No data in this range.");host.appendChild(el("div","empty",emptyMsg));return;}
  var W=820,H=260,L=54,R=16,T=16,B=34,pw=W-L-R,ph=H-T-B,max=0;
  dates.forEach(function(date){var d=by[date];max=Math.max(max,d.input+d.cacheWrite+d.cacheRead+d.output);});
  var top=cleanMax(max),svg=svgEl("svg",{viewBox:"0 0 "+W+" "+H,class:"chart",role:"img","aria-label":pTitle+" tokens per day"});
  for(var t=0;t<=4;t++){var y=T+ph-(ph*t/4);svg.appendChild(svgEl("line",{x1:L,y1:y,x2:W-R,y2:y,class:"gridline"}));var tx=svgEl("text",{x:L-7,y:y+3,class:"tick","text-anchor":"end"});tx.textContent=fmt(top*t/4);svg.appendChild(tx);}
  var band=pw/dates.length,bw=Math.min(24,Math.max(3,band*.62));
  dates.forEach(function(date,i){
    var d=by[date],x=L+i*band+(band-bw)/2,bottom=T+ph,acc=0;
    TYPES.forEach(function(kind,ix){var v=Number(d[kind[0]]||0);if(v<=0){return;}var h=ph*v/top;var y2=bottom-h-acc;var hh=Math.max(0,h-(ix<TYPES.length-1?2:0));if(hh<=0){return;}var node=ix===TYPES.length-1?svgEl("path",{d:roundedTop(x,y2,bw,hh),fill:"var("+kind[2]+")"}):svgEl("rect",{x:x,y:y2,width:bw,height:hh,fill:"var("+kind[2]+")"});svg.appendChild(node);acc+=h;});
    if(i===0||i===dates.length-1||i%Math.ceil(dates.length/8)===0){var lab=svgEl("text",{x:L+i*band+band/2,y:H-12,class:"tick","text-anchor":"middle"});lab.textContent=date.slice(5);svg.appendChild(lab);}
  });
  host.appendChild(svg);
  var legend=el("div","legend");TYPES.forEach(function(k){if(provider==="codex"&&k[0]==="cacheWrite"){return;}var item=el("span");var sw=el("span","key");sw.style.background="var("+k[2]+")";item.appendChild(sw);item.appendChild(document.createTextNode(k[1]));legend.appendChild(item);});host.appendChild(legend);if(provider==="codex"){host.appendChild(el("div","note","Codex cache writes are not separately reported; the bars show input, cache read and output."));}
  var det=el("details","table-view");det.appendChild(el("summary",null,"Table view"));var scroll=el("div","table-scroll"),table=el("table"),head=el("tr");
  var headers=["date","input","cache write","cache read","output"];if(provider==="claude"||provider==="codex"||provider==="antigravity"){headers.push("reasoning");}headers.push("total");headers.forEach(function(h,ix){head.appendChild(el("th",ix?"num":"",h));});table.appendChild(head);
  dates.forEach(function(date){var d=by[date],tr=el("tr");var vals=[d.date,fmt(d.input),provider==="codex"?"not reported":fmt(d.cacheWrite),fmt(d.cacheRead),fmt(d.output)];if(provider==="claude"||provider==="codex"||provider==="antigravity"){vals.push(fmt(d.thinking||0));}vals.push(fmt(Number(d.input||0)+Number(d.cacheWrite||0)+Number(d.cacheRead||0)+Number(d.output||0)));vals.forEach(function(v,ix){tr.appendChild(el("td",ix?"num":"",String(v)));});table.appendChild(tr);});
  scroll.appendChild(table);det.appendChild(scroll);host.appendChild(det);
}
function renderTable(headers,rows,id,nextKey,nextDir,pageSize){
  var table=document.getElementById(id);if(!table){return;}
  var key=nextKey===undefined?table.getAttribute("data-sort-key"):nextKey;
  var dir=nextDir===undefined?(Number(table.getAttribute("data-sort-dir"))===-1?-1:1):(nextDir===-1?-1:1);
  var sortHeader=null;for(var hi=0;hi<headers.length;hi++){if(headers[hi].key===key&&!headers[hi].icons){sortHeader=headers[hi];break;}}
  if(!sortHeader){key=null;dir=1;}
  var ordered=rows.slice();
  function empty(v){return v===null||v===undefined||v==="";}
  function compare(a,b){
    var x=a[key],y=b[key],xe=empty(x),ye=empty(y);if(xe!==ye){return xe?1:-1;}if(xe){return 0;}
    if(sortHeader.num){var nx=Number(x),ny=Number(y);if(isFinite(nx)&&isFinite(ny)){return (nx-ny)*dir;}}
    return String(x).localeCompare(String(y))*dir;
  }
  if(key){ordered.sort(compare);}
  table.setAttribute("data-sort-key",key||"");table.setAttribute("data-sort-dir",String(dir));
  while(table.firstChild){table.removeChild(table.firstChild);}
  var thead=el("thead"),tr=el("tr");
  headers.forEach(function(h){var th=el("th",h.num?"num":"");
    if(!h.icons){var btn=el("button","sort",h.label);btn.type="button";btn.setAttribute("data-key",h.key);th.appendChild(btn);
      if(h.key===key){th.setAttribute("aria-sort",dir===1?"ascending":"descending");}
    }
    tr.appendChild(th);
  });
  thead.appendChild(tr);table.appendChild(thead);var tb=el("tbody");
  var lim=pageSize?(Number(table.getAttribute("data-page-limit"))||pageSize):ordered.length;
  var slice=ordered.length>lim?ordered.slice(0,lim):ordered;
  if(!slice.length){var emptyRow=el("tr"),td=el("td","empty","(none)");td.colSpan=headers.length;emptyRow.appendChild(td);tb.appendChild(emptyRow);}
  slice.forEach(function(row){var rowNode=el("tr");headers.forEach(function(h){var td=el("td",h.num?"num":"");if(h.icons){appendIcons(td,row[h.key]);}else{td.textContent=h.fmt?h.fmt(row[h.key],row):String(row[h.key]===null||row[h.key]===undefined?"-":row[h.key]);}rowNode.appendChild(td);});tb.appendChild(rowNode);});
  table.appendChild(tb);
  var pagerId=id+"-pager",oldPager=document.getElementById(pagerId);
  if(oldPager&&oldPager.parentNode){oldPager.parentNode.removeChild(oldPager);}
  if(pageSize&&ordered.length>slice.length&&table.parentNode){
    var pager=el("div","table-pager");pager.id=pagerId;
    pager.appendChild(el("span","sub","Showing "+slice.length+" of "+ordered.length));
    var more=el("button","btn","Show "+Math.min(pageSize,ordered.length-slice.length)+" more");more.type="button";
    more.addEventListener("click",function(){table.setAttribute("data-page-limit",String(slice.length+pageSize));renderTable(headers,rows,id,key,dir,pageSize);});
    var allB=el("button","btn secondary","Show all");allB.type="button";
    allB.addEventListener("click",function(){table.setAttribute("data-page-limit",String(ordered.length));renderTable(headers,rows,id,key,dir,pageSize);});
    pager.appendChild(more);pager.appendChild(allB);
    if(typeof table.parentNode.insertBefore==="function"){table.parentNode.insertBefore(pager,table.nextSibling);}else{table.parentNode.appendChild(pager);}
  }
  table.querySelectorAll("button.sort").forEach(function(btn){btn.addEventListener("click",function(){
    var clicked=btn.getAttribute("data-key"),next=clicked===key?-dir:1;renderTable(headers,rows,id,clicked,next,pageSize);
    var buttons=table.querySelectorAll("button.sort");for(var i=0;i<buttons.length;i++){if(buttons[i].getAttribute("data-key")===clicked){buttons[i].focus();break;}}
  });});
}
function renderSessions(){
  renderTable([{key:"icons",label:"",icons:true},{key:"name",label:"chat"},{key:"project",label:"project"},{key:"branch",label:"branch"},{key:"messages",label:"messages",num:true,fmt:fmt1},{key:"input",label:"input",num:true,fmt:fmt},{key:"cacheWrite",label:"cache write",num:true,fmt:fmt},{key:"cacheRead",label:"cache read",num:true,fmt:fmt},{key:"output",label:"output",num:true,fmt:fmt},{key:"total",label:"total",num:true,fmt:fmt}],DATA.sessions.slice(),"sessions-table",undefined,undefined,25);
}
function renderRuns(){
  var stats=DATA.runStats||{};var box=document.getElementById("run-metrics");
  var label=document.getElementById("runs-label");if(label){label.textContent=String(DATA.runLabel||"DeepSeek runs");}
  if(box){while(box.firstChild){box.removeChild(box.firstChild);}[["runs",fmt1(stats.count)],["pass rate",fmt1(stats.passRate)+"%"],["tokens",fmt(stats.tokens)],["time",clock(stats.seconds)]].forEach(function(p){var m=el("div","metric");m.appendChild(el("b",null,p[1]));m.appendChild(el("span",null,p[0]));box.appendChild(m);});}
  renderTable([{key:"icons",label:"",icons:true},{key:"brief",label:"brief"},{key:"provider",label:"provider",fmt:function(v){var p=String(v||"").toLowerCase();return p==="codex"?"Codex":(p==="antigravity"?"Antigravity":"DeepSeek");}},{key:"kind",label:"lab/live"},{key:"start",label:"start"},{key:"elapsed",label:"time",num:true,fmt:function(v){return v===null?"-":clock(v);}},{key:"total",label:"tokens",num:true,fmt:fmt},{key:"steps",label:"steps",num:true,fmt:fmt1},{key:"status",label:"status"}],DATA.runs.slice(),"runs-table",undefined,undefined,25);
}
function renderCalls(){
  renderTable([{key:"local",label:"time"},{key:"slot",label:"slot"},{key:"actor",label:"actor"},{key:"exit",label:"exit"}],DATA.calls.slice(),"calls-table");
}
function renderResults(){
  renderTable([{key:"local",label:"time"},{key:"runId",label:"run"},{key:"requirement",label:"requirement"},{key:"status",label:"status"},{key:"passed",label:"passed",num:true},{key:"failed",label:"failed",num:true},{key:"skipped",label:"skipped",num:true},{key:"durationMs",label:"ms",num:true},{key:"agent",label:"agent"},{key:"slot",label:"slot"}],DATA.results.slice(),"results-table");
}
function renderChecks(){
  var box=document.getElementById("checks-body");if(!box){return;}while(box.firstChild){box.removeChild(box.firstChild);}
  var c=DATA.checks||{};
  if(!c.available){box.appendChild(el("div","empty","No results ledger at this state root."));return;}
  var line=el("div","res-row");line.appendChild(el("span","k","checks today"));line.appendChild(el("b",null,"run "+fmt1(c.todayRuns)+" \u00b7 pass "+fmt1(c.todayPassRuns)+" \u00b7 fail "+fmt1(c.todayFailRuns)));box.appendChild(line);
  var rec=el("div","res-row");rec.appendChild(el("span","k","ledger records"));rec.appendChild(el("b",null,fmt1(c.totalRecords)+" records"));box.appendChild(rec);
}
var activeTab="chat",tabRendered=Object.create(null),tabDirty=Object.create(null);
function renderTabContent(name){
  if(name==="agents"){renderSessions();renderRuns();if(typeof renderCodexChats==="function"){renderCodexChats();}}
  else if(name==="jobs"){renderCalls();}
  else if(name==="usage"){renderPlanUsage();renderUsageTiles();renderChart("claude","chart-claude");renderChart("codex","chart-codex");renderChart("deepseek","chart-deepseek");renderChart("antigravity","chart-antigravity");}
  else if(name==="testing"){renderResults();renderChecks();}
  else if(name==="asset-viewer"||name==="buildings"||name==="props"||name==="game"){
    var fid=name==="game"?"orch-game-sim":(name==="buildings"?"orch-building-viewer":(name==="props"?"orch-prop-catalog":"orch-asset-viewer")),f=document.getElementById(fid);
    var route=name==="game"?"game-sim":(name==="buildings"?"building-viewer":(name==="props"?"prop-catalog":"asset-viewer"));
    if(f&&!f.hasAttribute("src")){f.src=location.protocol==="file:"?f.getAttribute("data-file-url"):("/"+route+"/index.html");}
  }
  tabRendered[name]=true;tabDirty[name]=false;
}
function ensureTabRendered(name){if(!tabRendered[name]||tabDirty[name]){renderTabContent(name);}}
function markTabOrRender(name,fn){if(activeTab===name&&tabRendered[name]){if(fn){fn();}}else{tabDirty[name]=true;}}
function initTabs(){
  var tabs=Array.prototype.slice.call(document.querySelectorAll("[role=tab]"));
  function select(name,save){
    activeTab=name;
    tabs.forEach(function(t){var on=t.getAttribute("data-tab")===name;t.setAttribute("aria-selected",on?"true":"false");t.tabIndex=on?0:-1;var p=document.getElementById("panel-"+t.getAttribute("data-tab"));if(p){p.hidden=!on;}});
    document.body.classList.toggle("tab-chat",name==="chat");
    ensureTabRendered(name);
    if(save){ssSet(TAB_KEY,name);}
  }
  tabs.forEach(function(t){t.addEventListener("click",function(){select(t.getAttribute("data-tab"),true);});t.addEventListener("keydown",function(ev){var i=tabs.indexOf(t);var next=-1;if(ev.key==="ArrowRight"){next=(i+1)%tabs.length;}else if(ev.key==="ArrowLeft"){next=(i-1+tabs.length)%tabs.length;}else if(ev.key==="Home"){next=0;}else if(ev.key==="End"){next=tabs.length-1;}if(next>=0){ev.preventDefault();tabs[next].focus();select(tabs[next].getAttribute("data-tab"),true);}});});
  window.__orchSelectTab=function(name){
    select(name,true);
    var t=document.getElementById("tab-"+name);
    if(t){t.click();}
  };
  window.__orchOpenGameTab=function(seed,x,z){
    var f=document.getElementById("orch-game-sim");
    var q=(seed?"?seed="+encodeURIComponent(String(seed)):"")+(isFinite(Number(x))&&isFinite(Number(z))?((seed?"&":"?")+"x="+Math.round(Number(x))+"&z="+Math.round(Number(z))):"");
    if(f){
      if(!f.hasAttribute("src")){f.src=(location.protocol==="file:"?f.getAttribute("data-file-url"):"/game-sim/index.html")+q;}
      else if(f.contentWindow){try{f.contentWindow.postMessage({type:"gamesim.focus",seed:seed,x:Number(x),z:Number(z)},window.location.origin);}catch(e){}}
    }
    window.__orchSelectTab("game");
  };
  window.addEventListener("message",function(ev){
    if(ev.origin!==window.location.origin||!ev.data||ev.data.type!=="orch.openGameTab"){return;}
    window.__orchOpenGameTab(ev.data.seed,ev.data.x,ev.data.z);
  });
  function resolveHashTab(raw){
    var h=String(raw||"").toLowerCase().replace(/^#/,"");
    if(!h){return "";}
    if(h==="chats"||h==="overview"){return "chat";}
    return tabs.some(function(t){return t.getAttribute("data-tab")===h;})?h:"";
  }
  var saved=ssGet(TAB_KEY);var known=tabs.filter(function(t){return t.getAttribute("data-tab")===saved;});
  // Legacy #chats/#overview hashes open Playground; any valid #<tab> hash opens that tab directly.
  var fromHash=resolveHashTab(location.hash);
  if(fromHash){select(fromHash,true);}else{select(known.length?saved:"chat",false);}
  window.addEventListener("hashchange",function(){var next=resolveHashTab(location.hash);if(next){select(next,true);}});
}
function readThemePreference(){
  var saved=null;try{saved=window.localStorage.getItem(THEME_KEY);}catch(e){}
  if(saved==="dark"||saved==="light"){return saved;}
  try{saved=window.sessionStorage.getItem(THEME_KEY);}catch(e){saved=null;}
  if(saved==="dark"||saved==="light"){try{window.localStorage.setItem(THEME_KEY,saved);}catch(e){}return saved;}
  return "dark";
}
function applyTheme(value,persist){
  if(value!=="dark"&&value!=="light"){return false;}
  document.documentElement.setAttribute("data-theme",value);
  var choice=document.getElementById("theme-select");if(choice){choice.value=value;}
  var hdr=document.getElementById("theme-header-btn");if(hdr){hdr.textContent=value==="dark"?"\u2600":"\u263d";hdr.title="Switch to "+(value==="dark"?"light":"dark")+" theme";}
  if(persist){try{window.localStorage.setItem(THEME_KEY,value);}catch(e){try{window.sessionStorage.setItem(THEME_KEY,value);}catch(ignore){}}}
  return true;
}
function initTheme(){
  applyTheme(readThemePreference(),false);
  function toggleTheme(){var cur=document.documentElement.getAttribute("data-theme");applyTheme(cur==="dark"?"light":"dark",true);}
  var btn=document.getElementById("theme");if(btn){btn.addEventListener("click",toggleTheme);}
  var hdr=document.getElementById("theme-header-btn");if(hdr){hdr.addEventListener("click",toggleTheme);}
  var choice=document.getElementById("theme-select");
  if(choice){choice.addEventListener("change",function(){if(!applyTheme(choice.value,true)){choice.value=document.documentElement.getAttribute("data-theme")||"dark";}});}
}
function markStale(){
  var pill=document.getElementById("live-pill"),bar=document.getElementById("page-snapshot-age");if(!pill){return;}
  var made=Date.parse(DATA.generatedUtc||""),now=Date.now(),limit=Number(DATA.staleAfterSeconds);if(!isFinite(limit)||limit<=0){limit=60;}
  var valid=isFinite(made)&&made>0&&made<=now,age=valid?(now-made)/1000:0,state=valid?(age>limit?"stale":"current"):"unknown";
  if(bar){bar.setAttribute("data-age-state",state);}
  pill.className="pill "+(state==="current"?"live":"stale");
  pill.textContent=valid?(state==="stale"?"Stale "+clock(age):"Updated "+clock(age)+" ago"):"Age unknown";
}
function setRefreshStatus(phase,text){
  var node=document.getElementById("refresh-status"),button=document.getElementById("refresh-btn");
  if(node){node.textContent=text;node.setAttribute("data-refresh-state",phase);}
  if(button){button.setAttribute("aria-busy",phase==="requesting"?"true":"false");}
}
function acceptCompletedRefresh(stamp){
  var made=Date.parse(stamp||""),current=Date.parse(DATA.generatedUtc||"");
  if(!isFinite(made)||made<=0||made>Date.now()||(isFinite(current)&&current>0&&current<=Date.now()&&made<current)){return;}
  DATA.generatedUtc=stamp;
  if(refreshBaseline!==null&&made>refreshBaseline){refreshBaseline=null;setRefreshStatus("","");}
  markStale();
}
function requestPageRefresh(){
  if(!actionsOn()){window.location.reload();return;}
  var attempt=++refreshAttempt;refreshBaseline=null;
  setRefreshStatus("requesting","Requesting refresh...");
  postAction({action:"refresh"},function(j){
    if(attempt!==refreshAttempt){return;}
    if(!j||j.ok!==true){refreshBaseline=null;setRefreshStatus("error",String(j&&(j.message||j.error)||"Refresh failed. Try again."));return;}
    var phase=j.result==="already-running"?"refreshing":(j.result==="throttled"?"throttled":"queued");
    var text=phase==="refreshing"?"Refreshing...":(phase==="throttled"?"Refresh throttled; try again shortly.":"Refresh queued");
    var made=Date.parse(DATA.generatedUtc||"");refreshBaseline=isFinite(made)&&made>0&&made<=Date.now()?made:0;
    setRefreshStatus(phase,text);setTimeout(refreshState,300);
  },function(){if(attempt===refreshAttempt){refreshBaseline=null;setRefreshStatus("error","Refresh failed. Try again.");}});
}
function applyCancelledBookings(ids){
  var removed={};(ids||[]).forEach(function(id){if(id){removed[String(id)]=true;}});
  if(!Object.keys(removed).length){return;}
  if(DATA.slots&&Array.isArray(DATA.slots.rows)){
    DATA.slots.rows=DATA.slots.rows.map(function(r){
      if(r&&removed[String(r.bookingId||"")]){return Object.assign({},r,{state:"idle",bookingId:"",booking:""});}
      return r;
    });
    var activeCnt=DATA.slots.rows.filter(function(r){return r&&r.state&&r.state!=="idle";}).length;
    DATA.slots.count=activeCnt;
    var badge=document.querySelector('[data-nav-badge="slots"]');if(badge){badge.textContent=String(activeCnt);}
  }
  if(Array.isArray(DATA.bookings)){DATA.bookings=DATA.bookings.filter(function(b){return !b||!removed[String(b.id||"")];});}
  if(DATA.orch&&Array.isArray(DATA.orch.queueActive)){DATA.orch.queueActive=DATA.orch.queueActive.filter(function(b){return !b||!removed[String(b.id||"")];});}
  document.querySelectorAll("[data-cancel-booking]").forEach(function(btn){
    var bid=btn.getAttribute("data-cancel-booking");
    if(!removed[bid]){return;}
    var row=btn.closest(".slots-row");
    if(row){row.className="slots-row state-idle";row.setAttribute("data-slot-state","idle");var st=row.querySelector(".slots-state");if(st){st.textContent="idle";}var meta=row.querySelector(".slots-meta");if(meta){meta.textContent="cancelled";}}
    btn.remove();
  });
  if(window.__orchPlaygroundSync){window.__orchPlaygroundSync(DATA);}
}
function initSlotsActions(){
  var list=document.getElementById("slots-list"),status=document.getElementById("slots-action-status");
  var oldBtn=document.getElementById("slots-clear-old-btn"),allBtn=document.getElementById("slots-clear-all-btn");
  function note(t){if(status){status.textContent=String(t||"");}}
  function runClear(hrs,btn){
    if(!actionsOn()){note("Hub actions unavailable");return;}
    if(btn){btn.disabled=true;}note("Clearing bookings...");
    postAction({action:"queue-clear-old",olderThanHours:hrs},function(j){
      if(btn){btn.disabled=false;}
      if(j&&j.ok){applyCancelledBookings(j.cancelled||[]);note(j.message||("Cleared "+(j.count||0)+" booking(s)"));postAction({action:"refresh"});}
      else{note(String((j&&j.error)||"Clear failed"));}
    },function(){if(btn){btn.disabled=false;}note("Clear failed");});
  }
  if(oldBtn){oldBtn.disabled=!actionsOn();oldBtn.addEventListener("click",function(){runClear(24,oldBtn);});}
  if(allBtn){allBtn.disabled=!actionsOn();allBtn.addEventListener("click",function(){runClear(0,allBtn);});}
  if(list){
    list.addEventListener("click",function(ev){
      var btn=ev.target&&ev.target.closest?ev.target.closest("[data-cancel-booking]"):null;
      if(!btn||!actionsOn()){return;}
      var bid=btn.getAttribute("data-cancel-booking");if(!bid){return;}
      btn.disabled=true;note("Cancelling "+bid+"...");
      postAction({action:"queue-cancel",id:bid},function(j){
        if(j&&j.ok){applyCancelledBookings([bid]);note("Cancelled "+bid);postAction({action:"refresh"});}
        else{btn.disabled=false;note(String((j&&j.error)||"Cancel failed"));}
      },function(){btn.disabled=false;note("Cancel failed");});
    });
  }
}
var refreshButton=document.getElementById("refresh-btn");if(refreshButton){refreshButton.addEventListener("click",requestPageRefresh);}
initTheme();initTabs();initControls();initSlotsActions();initCliFilters();markStale();
setInterval(tickElapsed,1000);setInterval(markStale,1000);
})();
'@
$script:OrchUsagePageJs = $script:OrchUsagePageJs.Replace("`n})();", ("`n" + (Get-OrchUsageLiveScript) + "`n})();"))
if (Test-Path function:Get-OrchUsagePlanScript) {
    $script:OrchUsagePageJs = $script:OrchUsagePageJs.Replace("`n})();", ("`n" + (Get-OrchUsagePlanScript) + "`n})();"))
}
# Agents-tab Codex chat renderer stays in the main IIFE so it reuses renderTable.
if (Test-Path function:Get-OrchUsageAgentsScript) {
    $script:OrchUsagePageJs = $script:OrchUsagePageJs.Replace("`n})();", ("`n" + (Get-OrchUsageAgentsScript) + "`n})();"))
}
# Page snapshot/accessibility helper runs immediately after the immutable page-data script.
if (Test-Path function:Get-OrchUsageUxScript) {
    $script:OrchUsagePageJs += [Environment]::NewLine + (Get-OrchUsageUxScript)
}
# T13c Chat behaviour runs after the page shell; its own IIFE guards a missing panel.
if (Test-Path function:Get-OrchUsageChatScript) {
    $script:OrchUsagePageJs += "`r`n" + (Get-OrchUsageChatScript)
}
# T22a: the by-topic sidebar renderer is a second page script, keeping the main one under 500 lines.
if (Test-Path function:Get-OrchUsageChatTopicsScript) {
    $script:OrchUsagePageJs += "`r`n" + (Get-OrchUsageChatTopicsScript)
}
# T18: the Dispatch box is its own IIFE, after the chat shell.
if (Test-Path function:Get-OrchUsageCliHistoryScript) {
    $script:OrchUsagePageJs += [Environment]::NewLine + (Get-OrchUsageCliHistoryScript)
}
if (Test-Path function:Get-OrchUsageDispatchScript) {
    $script:OrchUsagePageJs += "`r`n" + (Get-OrchUsageDispatchScript)
}
if (-not (Test-Path function:Get-OrchControlSeedsScript)) { . (Join-Path $PSScriptRoot 'OrchControlSeedsScript.ps1') }
if (-not (Test-Path function:Get-OrchControlSimsScript)) { . (Join-Path $PSScriptRoot 'OrchControlSimsScript.ps1') }
if (-not (Test-Path function:Get-OrchControlDiagScript)) { . (Join-Path $PSScriptRoot 'OrchControlDiagScript.ps1') }
if (Test-Path function:Get-OrchControlSeedsScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchControlSeedsScript) }
if (Test-Path function:Get-OrchControlSimsScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchControlSimsScript) }
if (Test-Path function:Get-OrchControlDiagScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchControlDiagScript) }
if (-not (Test-Path function:Get-OrchPlaygroundCyclesScript)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundCyclesScript.ps1') }
if (Test-Path function:Get-OrchPlaygroundCyclesScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchPlaygroundCyclesScript) }
if (-not (Test-Path function:Get-OrchPlaygroundCyclesRenderScript)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundCyclesRender.ps1') }
if (Test-Path function:Get-OrchPlaygroundCyclesRenderScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchPlaygroundCyclesRenderScript) }
if (-not (Test-Path function:Get-OrchPlaygroundPyramidScript)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundPyramidScript.ps1') }
if (Test-Path function:Get-OrchPlaygroundPyramidScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchPlaygroundPyramidScript) }
if (-not (Test-Path function:Get-OrchPlaygroundScript)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundScript.ps1') }
if (Test-Path function:Get-OrchPlaygroundScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchPlaygroundScript) }
if (-not (Test-Path function:Get-OrchTopBarNavScript)) { . (Join-Path $PSScriptRoot 'OrchTopBarNav.ps1') }
if (Test-Path function:Get-OrchTopBarNavScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchTopBarNavScript) }
if (-not (Test-Path function:Get-OrchPlaygroundAnnotatorScript)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundAnnotatorScript.ps1') }
if (Test-Path function:Get-OrchPlaygroundAnnotatorScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchPlaygroundAnnotatorScript) }
if (-not (Test-Path function:Get-OrchTopBarBugScript)) { . (Join-Path $PSScriptRoot 'OrchTopBarBugScript.ps1') }
if (Test-Path function:Get-OrchTopBarBugScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchTopBarBugScript) }
if (-not (Test-Path function:Get-OrchTopBarPromptScript)) { . (Join-Path $PSScriptRoot 'OrchTopBarPromptScript.ps1') }
if (Test-Path function:Get-OrchTopBarPromptScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchTopBarPromptScript) }
if (-not (Test-Path function:Get-OrchPlaygroundNotesScript)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundNotesScript.ps1') }
if (Test-Path function:Get-OrchPlaygroundNotesScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchPlaygroundNotesScript) }
if (-not (Test-Path function:Get-OrchPlaygroundOrchDevScript)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundOrchDevScript.ps1') }
if (Test-Path function:Get-OrchPlaygroundOrchDevScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchPlaygroundOrchDevScript) }
if (-not (Test-Path function:Get-OrchPlaygroundPrototypeScript)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundPrototypeScript.ps1') }
if (Test-Path function:Get-OrchPlaygroundPrototypeScript) { $script:OrchUsagePageJs += "`r`n" + (Get-OrchPlaygroundPrototypeScript) }
