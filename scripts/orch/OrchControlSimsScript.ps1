# OrchControlSimsScript.ps1 - client behavior for the Simulations Hub tab.
# Self-contained IIFE; zero external URLs; passes node --check.

function Get-OrchControlSimsScript {
@'
(function(){
"use strict";
var panel=document.getElementById("panel-sims");
if(!panel){return;}
var dataNode=document.getElementById("usage-data");
var ROOT=null;
try{ROOT=dataNode?JSON.parse(dataNode.textContent):null;}catch(e){ROOT=null;}
var S=(ROOT&&ROOT.controlCentre&&ROOT.controlCentre.sims)?ROOT.controlCentre.sims:null;
var CTRL=null;
try{if(window.__ORCH_CTRL__&&window.__ORCH_CTRL__.token){CTRL=window.__ORCH_CTRL__;}}catch(e){CTRL=null;}
var NS="http"+":"+"//"+"www.w3.org/2000/svg";
var activeCat="All";

function el(tag,cls,txt){var e=document.createElement(tag);if(cls){e.className=cls;}if(txt!==undefined&&txt!==null){e.textContent=String(txt);}return e;}
function svgEl(tag,attrs){var e=document.createElementNS(NS,tag);if(attrs){Object.keys(attrs).forEach(function(k){e.setAttribute(k,String(attrs[k]));});}return e;}
function clear(n){while(n&&n.firstChild){n.removeChild(n.firstChild);}}
function canAct(){return !!(CTRL&&CTRL.token);}
function fmtMs(ms){ms=Number(ms||0);return ms<=0?"-":(ms>=1000?(ms/1000).toFixed(2)+"s":Math.round(ms)+"ms");}
function setSimStatus(txt,cls){var n=document.getElementById("sim-action-status");if(!n){return;}n.textContent=String(txt||"");n.className="world-status"+(cls?" "+cls:"");}

function postSim(payload){
  if(!canAct()){setSimStatus("Start orch serve to run simulations.","err");return;}
  setSimStatus("Sending...");
  fetch("/api/action",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":CTRL.token},body:JSON.stringify(payload)})
    .then(function(r){return r.json();})
    .then(function(j){
      var box=document.getElementById("action-reply");
      if(box){try{box.textContent=JSON.stringify(j,null,2);}catch(e){}}
      if(j&&j.ok){setSimStatus(j.message||"Queued.","ok");}
      else{setSimStatus((j&&j.error)?String(j.error):"Action failed.","err");}
    })
    .catch(function(e){setSimStatus(String(e),"err");});
}

function renderMatrix(){
  var tbl=document.getElementById("sim-matrix-table");
  if(!tbl||!S){return;}
  clear(tbl);
  var thead=el("thead"),hr=el("tr");
  ["simulation","category","status","last duration","delta","actions"].forEach(function(h,ix){
    hr.appendChild(el("th",(ix===3||ix===4||ix===5)?"num":"",h));
  });
  thead.appendChild(hr);tbl.appendChild(thead);
  var tb=el("tbody");
  var rows=(S.sims||[]).filter(function(r){return activeCat==="All"||String(r.category)===activeCat;});
  if(!rows.length){var tr=el("tr"),td=el("td","empty","No simulations match.");td.colSpan=6;tr.appendChild(td);tb.appendChild(tr);tbl.appendChild(tb);return;}
  rows.forEach(function(r){
    var tr=el("tr");
    var tTd=el("td");tTd.appendChild(el("div","title",r.title));tTd.appendChild(el("div","sub",r.entry));
    tr.appendChild(tTd);
    tr.appendChild(el("td",null,r.category));
    var stTd=el("td");stTd.appendChild(el("span","sim-pill "+String(r.status||"idle"),String(r.status||"idle")));tr.appendChild(stTd);
    tr.appendChild(el("td","num",fmtMs(r.lastMs)));
    var dTxt="-",dCls="num";
    if(r.deltaMs!==null&&r.deltaMs!==undefined){
      var d=Number(r.deltaMs);dTxt=(d>0?"+":"")+Math.round(d)+"ms";
      dCls="num "+(d>500?"slower":(d<-500?"faster":""));
    }
    tr.appendChild(el("td",dCls,dTxt));
    var aTd=el("td","num");
    var wrap=el("div","sim-actions");
    var runBtn=el("button","btn primary",r.running?"Running...":"Run Sim");
    runBtn.type="button";runBtn.disabled=!canAct()||!r.available||r.running;
    runBtn.addEventListener("click",function(){postSim({action:"control-run-sim",simId:r.id});});
    var digBtn=el("button","btn","Digest -> Agent");
    digBtn.type="button";digBtn.disabled=!canAct();
    digBtn.title="Send compact <=400-token diagnostic packet for this simulation";
    digBtn.addEventListener("click",function(){postSim({action:"control-send-digest",kind:"sim-failure",targetId:r.id,agent:"auto"});});
    wrap.appendChild(runBtn);wrap.appendChild(digBtn);aTd.appendChild(wrap);tr.appendChild(aTd);
    tb.appendChild(tr);
  });
  tbl.appendChild(tb);
}

function initFilters(){
  var host=document.getElementById("sim-filters");
  if(!host||!S){return;}
  clear(host);
  var cats=["All"];
  (S.sims||[]).forEach(function(r){if(cats.indexOf(r.category)<0){cats.push(r.category);}});
  cats.forEach(function(c){
    var b=el("button","sim-filter",c);b.type="button";b.setAttribute("aria-pressed",c===activeCat?"true":"false");
    b.addEventListener("click",function(){
      activeCat=c;
      var all=host.querySelectorAll(".sim-filter");
      for(var i=0;i<all.length;i++){all[i].setAttribute("aria-pressed",all[i].textContent===activeCat?"true":"false");}
      renderMatrix();
    });
    host.appendChild(b);
  });
}

function drawSpark(title,unit,values,budgetVal){
  var box=el("div","spark-box");
  var valid=values.filter(function(v){return isFinite(v)&&v>=0;});
  var last=valid.length?valid[valid.length-1]:0;
  var head=el("div","spark-head");head.appendChild(el("span",null,title));head.appendChild(el("b",null,valid.length?(last.toFixed(unit==="s"?1:0)+unit):"-"));
  box.appendChild(head);
  if(valid.length<2){box.appendChild(el("div","empty","Need >= 2 runs for trend."));return box;}
  var W=320,H=76,P=6,max=Math.max.apply(null,valid);if(budgetVal&&budgetVal>max){max=budgetVal;}if(max<=0){max=1;}
  var svg=svgEl("svg",{viewBox:"0 0 "+W+" "+H,role:"img","aria-label":title});
  if(budgetVal&&budgetVal>0){
    var by=H-P-((budgetVal/max)*(H-P*2));
    svg.appendChild(svgEl("line",{x1:P,y1:by,x2:W-P,y2:by,stroke:"var(--amber)","stroke-dasharray":"4 3","stroke-width":"1"}));
  }
  var pts=[];
  for(var i=0;i<valid.length;i++){
    var x=P+(i*(W-P*2)/Math.max(1,valid.length-1));
    var y=H-P-((valid[i]/max)*(H-P*2));
    pts.push(x.toFixed(1)+","+y.toFixed(1));
  }
  svg.appendChild(svgEl("polyline",{points:pts.join(" "),fill:"none",stroke:"var(--accent)","stroke-width":"2"}));
  box.appendChild(svg);
  return box;
}

function renderPlaytest(){
  var sp=document.getElementById("playtest-sparks");
  var meta=document.getElementById("playtest-trend-meta");
  var tbl=document.getElementById("playtest-ledger-table");
  if(!S||!S.playtest){return;}
  var rows=S.playtest.rows||[];
  if(meta){meta.textContent="Last "+rows.length+" ledger runs · budget 14.0s";}
  if(sp){
    clear(sp);
    sp.appendChild(drawSpark("Joined Time (s)","s",rows.map(function(r){return Number(r.joinedMs)/1000;}),14.0));
    sp.appendChild(drawSpark("Settle p50 (ms)","ms",rows.map(function(r){return Number(r.settleP50);}),50));
    sp.appendChild(drawSpark("Draw Calls p95","",rows.map(function(r){return Number(r.drawCalls);}),0));
  }
  if(tbl){
    clear(tbl);
    var thead=el("thead"),hr=el("tr");
    ["run","label","joined","settle p50","settle p95","draw calls","W/E/X"].forEach(function(h,ix){hr.appendChild(el("th",ix>=2?"num":"",h));});
    thead.appendChild(hr);tbl.appendChild(thead);
    var tb=el("tbody");
    var recent=rows.slice().reverse().slice(0,12);
    if(!recent.length){var tr=el("tr"),td=el("td","empty","No playtest ledger entries.");td.colSpan=7;tr.appendChild(td);tb.appendChild(tr);}
    else{recent.forEach(function(r){
      var tr=el("tr");
      tr.appendChild(el("td",null,r.runId));tr.appendChild(el("td",null,r.label));
      tr.appendChild(el("td","num",r.joinedMs>=0?(Number(r.joinedMs)/1000).toFixed(1)+"s":"FAIL"));
      tr.appendChild(el("td","num",r.settleP50+"ms"));tr.appendChild(el("td","num",r.settleP95+"ms"));
      tr.appendChild(el("td","num",String(r.drawCalls)));
      tr.appendChild(el("td","num "+(r.errors>0||r.exceptions>0?"bad":""),r.warnings+"/"+r.errors+"/"+r.exceptions));
      tb.appendChild(tr);
    });}
    tbl.appendChild(tb);
  }
}

function renderSimHistory(){
  var tbl=document.getElementById("sim-history-table");if(!tbl||!S){return;}
  clear(tbl);
  var thead=el("thead"),hr=el("tr");
  ["time","simulation","status","duration","exit","note"].forEach(function(h,ix){hr.appendChild(el("th",(ix===3||ix===4)?"num":"",h));});
  thead.appendChild(hr);tbl.appendChild(thead);
  var tb=el("tbody");
  var hist=S.history||[];
  if(!hist.length){var tr=el("tr"),td=el("td","empty","No simulation runs logged yet.");td.colSpan=6;tr.appendChild(td);tb.appendChild(tr);}
  else{hist.forEach(function(h){
    var tr=el("tr");
    tr.appendChild(el("td",null,String(h.utc||"")));tr.appendChild(el("td",null,String(h.simId||"")));
    var td=el("td");td.appendChild(el("span","sim-pill "+String(h.status||"idle"),String(h.status||"idle")));tr.appendChild(td);
    tr.appendChild(el("td","num",fmtMs(h.durationMs)));tr.appendChild(el("td","num",String(h.exitCode)));
    tr.appendChild(el("td",null,String(h.note||"")));tb.appendChild(tr);
  });}
  tbl.appendChild(tb);
}

initFilters();
renderMatrix();
renderPlaytest();
renderSimHistory();
})();
'@
}
