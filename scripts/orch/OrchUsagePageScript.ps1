# OrchUsagePageScript.ps1 - the page's only script. No network and no external asset.
$script:OrchUsagePageJs = @'
(function(){
"use strict";
var DATA = JSON.parse(document.getElementById("usage-data").textContent);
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
function money(n){return "$"+Number(n||0).toFixed(4);}
function clock(v){v=Number(v||0);if(v<0){v=0;}var h=Math.floor(v/3600);var m=Math.floor((v%3600)/60);var s=Math.floor(v%60);function p(x){return (x<10?"0":"")+x;}return h>0?(h+":"+p(m)+":"+p(s)):(p(m)+":"+p(s));}
function ssGet(k){try{return window.sessionStorage.getItem(k);}catch(e){return null;}}
function ssSet(k,v){try{window.sessionStorage.setItem(k,v);}catch(e){}}
function actionsOn(){return !!(CTRL&&CTRL.token);}
function showReply(obj){
  var node=document.getElementById("action-reply");if(!node){return;}
  var text="";try{text=JSON.stringify(obj,null,2);}catch(e){text=String(obj);}
  node.textContent=text||"(no reply)";
}
function postAction(payload,done){
  if(!actionsOn()){showReply({ok:false,error:"start orch serve to enable actions"});return;}
  fetch("/api/action",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":CTRL.token},body:JSON.stringify(payload)})
    .then(function(r){return r.json();})
    .then(function(j){showReply(j);if(done){done(j);}})
    .catch(function(e){showReply({ok:false,error:String(e)});});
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
  fetch("/api/state").then(function(r){return r.json();}).then(function(s){
    DATA.holds=s.holds||[];updateHoldState();updateInbox(s.inboxNew);renderHolds();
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
  if(pause){pause.disabled=false;pause.addEventListener("click",function(){postAction({action:"pause"},function(j){if(j&&j.ok){refreshState();}});});}
  if(resume){resume.disabled=false;resume.addEventListener("click",function(){postAction({action:"resume"},function(j){if(j&&j.ok){refreshState();}});});}
  updateHoldState();
  updateInbox(DATA.dispatch?DATA.dispatch.inboxNew:0);
  refreshState();
  setInterval(refreshState,5000);
}
function statusClass(s){if(s==="Running"){return "running";}if(s==="Waiting"){return "waiting";}if(s==="Stopped / no report"){return "stopped";}if(s==="Failed"){return "failed";}return "completed";}
function statusIcon(s){if(s==="Running"){return "\u25B6";}if(s==="Waiting"){return "\u25F7";}if(s==="Stopped / no report"){return "!";}if(s==="Failed"){return "\u2715";}return "\u2713";}
function copyText(text, done){
  function fallback(){
    var a=document.createElement("textarea");a.value=text;a.setAttribute("readonly","");a.style.position="fixed";a.style.left="-9999px";
    document.body.appendChild(a);a.select();var ok=false;try{ok=document.execCommand("copy");}catch(e){ok=false;}document.body.removeChild(a);done(ok);
  }
  if(navigator.clipboard&&navigator.clipboard.writeText){
    navigator.clipboard.writeText(text).then(function(){done(true);},fallback);
  } else { fallback(); }
}
function openDetail(index, row){
  var box=document.getElementById("process-detail");
  var p=DATA.processes[index];
  while(box.firstChild){box.removeChild(box.firstChild);}
  box.hidden=false;
  var dl=el("dl");
  var pairs=[["id",p.id],["owner",p.owner]];
  if(p.branch){pairs.push(["branch",p.branch]);}
  if(p.folder){pairs.push(["folder",p.folder]);}
  pairs.push(["path",p.path||"n/a"],["last event",p.lastEvent||"n/a"],["summary",p.summary||"n/a"]);
  pairs.forEach(function(pair){
    dl.appendChild(el("dt",null,pair[0]));dl.appendChild(el("dd",null,pair[1]||"n/a"));
  });
  box.appendChild(dl);
  var actions=el("div","actions");
  if(p.kind==="deepseek"&&(p.status==="Stopped / no report"||p.status==="Failed")){
    var retry=el("button","btn","Retry job");retry.type="button";retry.disabled=!actionsOn();
    retry.title="queued for GrandPlan; this does not start a run";
    retry.addEventListener("click",function(){
      postAction({action:"retry",run:String(p.folder||"")},function(j){if(j&&j.ok){retry.textContent="queued for GrandPlan";}});
    });
    actions.appendChild(retry);
  }
  var copy=el("button","btn","Copy path");copy.type="button";
  copy.addEventListener("click",function(){copyText(String(p.path||""),function(ok){copy.textContent=ok?"copied":"copy failed";});});
  var close=el("button","btn","Close");close.type="button";
  close.addEventListener("click",function(){box.hidden=true;});
  actions.appendChild(copy);actions.appendChild(close);box.appendChild(actions);
  var rows=document.querySelectorAll("#process-list .prow");
  for(var i=0;i<rows.length;i++){rows[i].setAttribute("aria-expanded",i===index?"true":"false");}
  box.scrollIntoView({block:"nearest"});
}
function renderProcesses(){
  var list=document.getElementById("process-list");if(!list){return;}
  while(list.firstChild){list.removeChild(list.firstChild);}
  if(!DATA.processes.length){list.appendChild(el("div","empty","No processes in the last 12 h."));return;}
  DATA.processes.forEach(function(p,idx){
    var row=el("button","prow");row.type="button";row.setAttribute("aria-expanded","false");
    var t=el("div","t");
    var titleLine=el("div","title");appendIcons(titleLine,p.icons);titleLine.appendChild(document.createTextNode(p.label||p.title||"(unnamed)"));t.appendChild(titleLine);
    t.appendChild(el("div","meta",p.sub||""));
    if(p.note){t.appendChild(el("div","meta",p.note));}
    row.appendChild(t);
    var ep=el("span","epoch");
    if(p.running&&p.startEpochMs){ep.setAttribute("data-start",String(p.startEpochMs));ep.textContent=clock((Date.now()-p.startEpochMs)/1000);}
    else if(p.elapsedSeconds!==null&&p.elapsedSeconds!==undefined){ep.textContent=clock(p.elapsedSeconds);}
    row.appendChild(ep);
    var pills=el("div","pills");
    var pill=el("span","status "+statusClass(p.status));
    pill.appendChild(el("span","ico",statusIcon(p.status)));
    pill.appendChild(document.createTextNode(p.status));
    pills.appendChild(pill);
    if(p.over){pills.appendChild(el("span","pill over "+(p.overRed?"red":"amber"),"Over "+Number(p.overRatio||0).toFixed(1)+"x"));}
    row.appendChild(pills);
    row.addEventListener("click",function(){openDetail(idx,row);});
    list.appendChild(row);
  });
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
function renderActivity(){
  var host=document.getElementById("activity-chart");if(!host){return;}
  var all=DATA.activity&&DATA.activity.hours?DATA.activity.hours:[];
  var hours=all.slice(Math.max(0,all.length-12));
  host.appendChild(el("div","chart-title","Steps per hour \u00b7 last 12 h"));
  if(!hours.length){host.appendChild(el("div","empty","No hourly data cached yet."));return;}
  var W=760,H=220,L=38,R=14,T=14,B=30,pw=W-L-R,ph=H-T-B;
  var max=0;hours.forEach(function(h){max=Math.max(max,Number(h.claude||0)+Number(h.deepseek||0));});
  var top=Math.max(1,max);
  var svg=document.createElementNS(NS,"svg");svg.setAttribute("viewBox","0 0 "+W+" "+H);svg.setAttribute("class","chart");svg.setAttribute("role","img");svg.setAttribute("aria-label","Agent steps per hour");
  for(var g=0;g<=2;g++){var y=T+ph-(ph*g/2);var line=document.createElementNS(NS,"line");line.setAttribute("x1",L);line.setAttribute("y1",y);line.setAttribute("x2",W-R);line.setAttribute("y2",y);line.setAttribute("class","gridline");svg.appendChild(line);var tx=document.createElementNS(NS,"text");tx.setAttribute("x",L-6);tx.setAttribute("y",y+3);tx.setAttribute("text-anchor","end");tx.setAttribute("class","tick");tx.textContent=String(Math.round(top*g/2));svg.appendChild(tx);}
  var step=hours.length>1?pw/(hours.length-1):0;var pts=[];
  hours.forEach(function(h,i){var v=Number(h.claude||0)+Number(h.deepseek||0);var x=L+i*step;var y=T+ph-(ph*v/top);pts.push([x,y,v,h.hour]);});
  var d="M"+pts.map(function(p){return p[0]+","+p[1];}).join(" L");
  var path=document.createElementNS(NS,"path");path.setAttribute("d",d);path.setAttribute("class","line");svg.appendChild(path);
  pts.forEach(function(p,i){var dot=document.createElementNS(NS,"circle");dot.setAttribute("cx",p[0]);dot.setAttribute("cy",p[1]);dot.setAttribute("r","3");dot.setAttribute("class","dot");var title=document.createElementNS(NS,"title");title.textContent=p[3]+" \u00b7 "+p[2]+" steps";dot.appendChild(title);svg.appendChild(dot);if(i===0||i===pts.length-1||i%2===0){var tx=document.createElementNS(NS,"text");tx.setAttribute("x",p[0]);tx.setAttribute("y",H-10);tx.setAttribute("text-anchor","middle");tx.setAttribute("class","tick");tx.textContent=String(p[3]).slice(11);svg.appendChild(tx);}});
  host.appendChild(svg);
  var det=el("details","table-view");det.appendChild(el("summary",null,"Table view"));
  var scroll=el("div","table-scroll"),table=el("table"),head=el("tr");
  ["hour","claude","deepseek","total"].forEach(function(h,ix){head.appendChild(el("th",ix?"num":"",h));});table.appendChild(head);
  hours.forEach(function(h){var tr=el("tr");tr.appendChild(el("td",null,h.hour));tr.appendChild(el("td","num",fmt1(h.claude)));tr.appendChild(el("td","num",fmt1(h.deepseek)));tr.appendChild(el("td","num",fmt1(Number(h.claude||0)+Number(h.deepseek||0))));table.appendChild(tr);});
  scroll.appendChild(table);det.appendChild(scroll);host.appendChild(det);
}
function renderSplit(){
  var host=document.getElementById("token-split");if(!host){return;}
  var s=DATA.split||{};var cl=Number(s.claudeTotal||0),ds=Number(s.deepseekTotal||0);var max=Math.max(1,cl,ds);
  host.appendChild(el("div","chart-title","Today by provider"));
  [["Claude",cl,"",s.claudeIcons],["DeepSeek",ds,"ds",s.deepseekIcons]].forEach(function(p){
    var row=el("div","split-row "+p[2]);var name=el("div","name");var label=el("span");appendIcons(label,p[3]);label.appendChild(document.createTextNode(p[0]));name.appendChild(label);name.appendChild(el("span",null,fmt(p[1])+" tokens"));row.appendChild(name);
    var track=el("div","track"),fill=el("div","fill");fill.style.width=(100*p[1]/max).toFixed(1)+"%";track.appendChild(fill);row.appendChild(track);host.appendChild(row);
  });
  host.appendChild(el("div","note","Claude cache-read share: "+fmt1(s.claudeCacheReadShare)+"%"));
}
function renderUsageTiles(){
  var box=document.getElementById("usage-tiles");if(!box){return;}
  while(box.firstChild){box.removeChild(box.firstChild);}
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
function renderChart(provider,hostId){
  var host=document.getElementById(hostId);if(!host){return;}while(host.firstChild){host.removeChild(host.firstChild);}
  var by={};(DATA.days||[]).forEach(function(d){if(d.provider===provider){by[d.date]=d;}});
  var dates=Object.keys(by).sort();if(dates.length>30){dates=dates.slice(dates.length-30);}
  host.appendChild(el("div","chart-title",provider==="claude"?"Claude tokens per day":"DeepSeek tokens per day"));
  if(!dates.length){host.appendChild(el("div","empty","No data in this range."));return;}
  var W=820,H=260,L=54,R=16,T=16,B=34,pw=W-L-R,ph=H-T-B,max=0;
  dates.forEach(function(date){var d=by[date];max=Math.max(max,d.input+d.cacheWrite+d.cacheRead+d.output);});
  var top=cleanMax(max),svg=svgEl("svg",{viewBox:"0 0 "+W+" "+H,class:"chart",role:"img","aria-label":provider+" tokens per day"});
  for(var t=0;t<=4;t++){var y=T+ph-(ph*t/4);svg.appendChild(svgEl("line",{x1:L,y1:y,x2:W-R,y2:y,class:"gridline"}));var tx=svgEl("text",{x:L-7,y:y+3,class:"tick","text-anchor":"end"});tx.textContent=fmt(top*t/4);svg.appendChild(tx);}
  var band=pw/dates.length,bw=Math.min(24,Math.max(3,band*.62));
  dates.forEach(function(date,i){
    var d=by[date],x=L+i*band+(band-bw)/2,bottom=T+ph,acc=0;
    TYPES.forEach(function(kind,ix){var v=Number(d[kind[0]]||0);if(v<=0){return;}var h=ph*v/top;var y2=bottom-h-acc;var hh=Math.max(0,h-(ix<TYPES.length-1?2:0));if(hh<=0){return;}var node=ix===TYPES.length-1?svgEl("path",{d:roundedTop(x,y2,bw,hh),fill:"var("+kind[2]+")"}):svgEl("rect",{x:x,y:y2,width:bw,height:hh,fill:"var("+kind[2]+")"});svg.appendChild(node);acc+=h;});
    if(i===0||i===dates.length-1||i%Math.ceil(dates.length/8)===0){var lab=svgEl("text",{x:L+i*band+band/2,y:H-12,class:"tick","text-anchor":"middle"});lab.textContent=date.slice(5);svg.appendChild(lab);}
  });
  host.appendChild(svg);
  var legend=el("div","legend");TYPES.forEach(function(k){var item=el("span");var sw=el("span","key");sw.style.background="var("+k[2]+")";item.appendChild(sw);item.appendChild(document.createTextNode(k[1]));legend.appendChild(item);});host.appendChild(legend);
  var det=el("details","table-view");det.appendChild(el("summary",null,"Table view"));var scroll=el("div","table-scroll"),table=el("table"),head=el("tr");
  ["date","input","cache write","cache read","output","total"].forEach(function(h,ix){head.appendChild(el("th",ix?"num":"",h));});table.appendChild(head);
  dates.forEach(function(date){var d=by[date],tr=el("tr");[d.date,d.input,d.cacheWrite,d.cacheRead,d.output,d.input+d.cacheWrite+d.cacheRead+d.output].forEach(function(v,ix){tr.appendChild(el("td",ix?"num":"",ix?fmt(v):v));});table.appendChild(tr);});
  scroll.appendChild(table);det.appendChild(scroll);host.appendChild(det);
}
function renderTable(headers,rows,id){
  var table=document.getElementById(id);if(!table){return;}while(table.firstChild){table.removeChild(table.firstChild);}
  var thead=el("thead"),tr=el("tr");
  headers.forEach(function(h){var th=el("th",h.num?"num":"");var btn=el("button","sort",h.label);btn.type="button";btn.setAttribute("data-key",h.key);th.appendChild(btn);tr.appendChild(th);});
  thead.appendChild(tr);table.appendChild(thead);var tb=el("tbody");
  if(!rows.length){var empty=el("tr"),td=el("td","empty","(none)");td.colSpan=headers.length;empty.appendChild(td);tb.appendChild(empty);}
  rows.forEach(function(row){var tr2=el("tr");headers.forEach(function(h){var td=el("td",h.num?"num":"");if(h.icons){appendIcons(td,row[h.key]);}else{td.textContent=h.fmt?h.fmt(row[h.key],row):String(row[h.key]===null||row[h.key]===undefined?"-":row[h.key]);}tr2.appendChild(td);});tb.appendChild(tr2);});
  table.appendChild(tb);
  var sortKey=null,dir=1;
  table.querySelectorAll("button.sort").forEach(function(btn){btn.addEventListener("click",function(){var key=btn.getAttribute("data-key");dir=(sortKey===key)?-dir:1;sortKey=key;rows.sort(function(a,b){var x=a[key],y=b[key];if(x===null||x===undefined){x="";}if(y===null||y===undefined){y="";}if(typeof x==="number"&&typeof y==="number"){return (x-y)*dir;}return String(x).localeCompare(String(y))*dir;});renderTable(headers,rows,id);});});
}
function renderSessions(){
  renderTable([{key:"icons",label:"",icons:true},{key:"name",label:"chat"},{key:"project",label:"project"},{key:"branch",label:"branch"},{key:"messages",label:"messages",num:true,fmt:fmt1},{key:"input",label:"input",num:true,fmt:fmt},{key:"cacheWrite",label:"cache write",num:true,fmt:fmt},{key:"cacheRead",label:"cache read",num:true,fmt:fmt},{key:"output",label:"output",num:true,fmt:fmt},{key:"total",label:"total",num:true,fmt:fmt}],DATA.sessions.slice(),"sessions-table");
}
function renderRuns(){
  var stats=DATA.runStats||{};var box=document.getElementById("run-metrics");
  if(box){while(box.firstChild){box.removeChild(box.firstChild);}[["runs",fmt1(stats.count)],["pass rate",fmt1(stats.passRate)+"%"],["tokens",fmt(stats.tokens)],["time",clock(stats.seconds)]].forEach(function(p){var m=el("div","metric");m.appendChild(el("b",null,p[1]));m.appendChild(el("span",null,p[0]));box.appendChild(m);});}
  renderTable([{key:"icons",label:"",icons:true},{key:"brief",label:"brief"},{key:"kind",label:"lab/live"},{key:"start",label:"start"},{key:"elapsed",label:"time",num:true,fmt:function(v){return v===null?"-":clock(v);}},{key:"total",label:"tokens",num:true,fmt:fmt},{key:"steps",label:"steps",num:true,fmt:fmt1},{key:"status",label:"status"}],DATA.runs.slice(),"runs-table");
}
function renderQueue(){
  renderTable([{key:"id",label:"booking"},{key:"booking",label:"what"},{key:"owner",label:"owner"},{key:"state",label:"state"},{key:"waitSeconds",label:"book\u2192go",num:true,fmt:function(v){return v===null?"-":clock(v);}},{key:"holdSeconds",label:"go\u2192release",num:true,fmt:function(v){return v===null?"-":clock(v);}}],DATA.bookings.slice(),"queue-table");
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
function renderDecisions(){
  var box=document.getElementById("decisions-body");if(!box){return;}while(box.firstChild){box.removeChild(box.firstChild);}
  var list=(DATA.decisions||[]);
  if(!list.length){box.appendChild(el("div","empty","(no open decisions)"));return;}
  list.forEach(function(d){var r=el("div","res-row");r.appendChild(el("span","k",d.id));r.appendChild(el("b",null,d.question));box.appendChild(r);});
}
function renderHolds(){
  var box=document.getElementById("holds-body");if(!box){return;}while(box.firstChild){box.removeChild(box.firstChild);}
  var list=(DATA.holds||[]);
  if(!list.length){box.appendChild(el("div","empty","(no holds)"));return;}
  list.forEach(function(h){var r=el("div","res-row");r.appendChild(el("span","k",h.name));r.appendChild(el("b",null,h.reason));box.appendChild(r);});
}
function initTabs(){
  var tabs=Array.prototype.slice.call(document.querySelectorAll("[role=tab]"));
  function select(name,save){
    tabs.forEach(function(t){var on=t.getAttribute("data-tab")===name;t.setAttribute("aria-selected",on?"true":"false");t.tabIndex=on?0:-1;var p=document.getElementById("panel-"+t.getAttribute("data-tab"));if(p){p.hidden=!on;}});
    if(save){ssSet(TAB_KEY,name);}
  }
  tabs.forEach(function(t){t.addEventListener("click",function(){select(t.getAttribute("data-tab"),true);});t.addEventListener("keydown",function(ev){var i=tabs.indexOf(t);var next=-1;if(ev.key==="ArrowRight"){next=(i+1)%tabs.length;}else if(ev.key==="ArrowLeft"){next=(i-1+tabs.length)%tabs.length;}else if(ev.key==="Home"){next=0;}else if(ev.key==="End"){next=tabs.length-1;}if(next>=0){ev.preventDefault();tabs[next].focus();select(tabs[next].getAttribute("data-tab"),true);}});});
  var saved=ssGet(TAB_KEY);var known=tabs.filter(function(t){return t.getAttribute("data-tab")===saved;});
  select(known.length?saved:"overview",false);
}
function initDispatch(){
  var send=document.getElementById("dispatch-send"),copy=document.getElementById("dispatch-copy");
  function agent(){var s=document.getElementById("dispatch-agent");return s?String(s.value).toLowerCase():"deepseek";}
  function text(){var t=document.getElementById("dispatch-text");return t?String(t.value).trim():"";}
  if(send){
    send.addEventListener("click",function(){
      var note=document.getElementById("dispatch-note");
      var body=text();
      if(!body){note.textContent="type a request first";return;}
      if(!actionsOn()){showReply({ok:false,error:"start orch serve to enable actions"});return;}
      postAction({action:"dispatch",agent:agent(),text:body},function(j){
        if(j&&j.ok){note.textContent="queued for GrandPlan";}else{note.textContent=(j&&j.error)?String(j.error):"dispatch failed";}
      });
    });
  }
  if(!copy){return;}
  copy.addEventListener("click",function(){
    var body=text();
    var note=document.getElementById("dispatch-note");
    if(!body){note.textContent="type a request first";return;}
    var payload="Dispatch request ("+agent()+"): "+body;
    copyText(payload,function(ok){note.textContent=ok?"copied - paste it into the GrandPlan chat":"copy failed - select the text manually";});
  });
}
function initTheme(){
  var saved=ssGet(THEME_KEY);if(saved){document.documentElement.setAttribute("data-theme",saved);}
  var btn=document.getElementById("theme");if(!btn){return;}
  btn.addEventListener("click",function(){var cur=document.documentElement.getAttribute("data-theme");if(!cur){cur=window.matchMedia&&window.matchMedia("(prefers-color-scheme: dark)").matches?"dark":"light";}var next=cur==="dark"?"light":"dark";document.documentElement.setAttribute("data-theme",next);ssSet(THEME_KEY,next);});
}
function markStale(){
  var pill=document.getElementById("live-pill");if(!pill){return;}
  var made=Date.parse(DATA.generatedUtc||"");var age=isNaN(made)?0:(Date.now()-made)/1000;
  if(age>Number(DATA.staleAfterSeconds||60)){pill.className="pill stale";pill.textContent="STALE ("+clock(age)+")";}
  else{pill.className="pill live";pill.textContent="LIVE";}
}
function initClock(){
  var node=document.getElementById("local-clock");if(!node){return;}
  function draw(){var d=new Date();node.textContent="LOCAL \u00b7 "+String(d.getHours()).padStart(2,"0")+":"+String(d.getMinutes()).padStart(2,"0");}
  draw();setInterval(draw,30000);
}
document.getElementById("refresh-btn").addEventListener("click",function(){
  if(actionsOn()){postAction({action:"refresh"},function(){setTimeout(refreshState,300);});}
  else{window.location.reload();}
});
initTheme();initTabs();initClock();renderProcesses();renderActivity();renderSplit();renderUsageTiles();renderChart("claude","chart-claude");renderChart("deepseek","chart-deepseek");renderSessions();renderRuns();renderQueue();renderCalls();renderResults();renderChecks();renderDecisions();renderHolds();initControls();initDispatch();initCliFilters();markStale();
setInterval(tickElapsed,1000);setInterval(markStale,5000);
})();
'@
