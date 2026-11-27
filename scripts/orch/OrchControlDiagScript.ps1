# OrchControlDiagScript.ps1 - client behavior for Phase 3 Command Diagnostics & Phase 4 Digest Bus.
# Self-contained IIFE; zero external URLs; passes node --check.

function Get-OrchControlDiagScript {
@'
(function(){
"use strict";
var card=document.getElementById("diag-verbs-card");
if(!card){return;}
var dataNode=document.getElementById("usage-data");
var ROOT=null;
try{ROOT=dataNode?JSON.parse(dataNode.textContent):null;}catch(e){ROOT=null;}
var CC=ROOT&&ROOT.controlCentre?ROOT.controlCentre:null;
var D=CC&&CC.diag?CC.diag:null;
var DIG=CC&&CC.digests?CC.digests:[];
var CTRL=null;
try{if(window.__ORCH_CTRL__&&window.__ORCH_CTRL__.token){CTRL=window.__ORCH_CTRL__;}}catch(e){CTRL=null;}

function el(tag,cls,txt){var e=document.createElement(tag);if(cls){e.className=cls;}if(txt!==undefined&&txt!==null){e.textContent=String(txt);}return e;}
function clear(n){while(n&&n.firstChild){n.removeChild(n.firstChild);}}
function canAct(){return !!(CTRL&&CTRL.token);}
function fmtMs(ms){ms=Number(ms||0);return ms>=1000?(ms/1000).toFixed(2)+"s":Math.round(ms)+"ms";}
function setDiagStatus(txt,cls){var n=document.getElementById("diag-action-status");if(!n){return;}n.textContent=String(txt||"");n.className="world-status"+(cls?" "+cls:"");}

function sendDiagDigest(verb){
  if(!canAct()){setDiagStatus("Start orch serve to dispatch digests.","err");return;}
  setDiagStatus("Sending compact digest...");
  fetch("/api/action",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":CTRL.token},
    body:JSON.stringify({action:"control-send-digest",kind:"cli-slowdown",targetId:String(verb||""),agent:"auto"})})
    .then(function(r){return r.json();})
    .then(function(j){
      var box=document.getElementById("action-reply");
      if(box){try{box.textContent=JSON.stringify(j,null,2);}catch(e){}}
      if(j&&j.ok){setDiagStatus(j.message||"Digest queued.","ok");}
      else{setDiagStatus((j&&j.error)?String(j.error):"Digest failed.","err");}
    })
    .catch(function(e){setDiagStatus(String(e),"err");});
}

function renderSavers(){
  var host=document.getElementById("diag-savers");if(!host||!D||!D.tokenSavers){return;}
  clear(host);
  var ts=D.tokenSavers;
  var tiles=[
    {k:"RTK Command Filter",v:ts.rtk&&ts.rtk.available?(ts.rtk.savingsPct+"% saved"):"Inactive",
      sub:ts.rtk&&ts.rtk.available?(ts.rtk.commands+" cmds · "+ts.rtk.savedTokens+" tokens"):(ts.rtk?ts.rtk.note:"")},
    {k:"Context Mode Plugin",v:ts.contextMode&&ts.contextMode.installed?("v"+ts.contextMode.version+" active"):"Not installed",
      sub:"SQLite cache: "+(ts.contextMode?ts.contextMode.dbKb:0)+" KB · 8 KB cutoff"},
    {k:"Compact Cap Hook",v:ts.compactCapHook&&ts.compactCapHook.active?("Capped @ "+(ts.compactCapHook.capTokens/1000)+"k"):"Off",
      sub:"PreInvocation guard · 0-token warn @ 220k"},
    {k:"CLI Quota Guard",v:ts.cliSettings&&ts.cliSettings.model?ts.cliSettings.model:"Default",
      sub:"useG1Credits: "+(ts.cliSettings&&ts.cliSettings.useG1Credits?"ON":"false (hard stop)")}
  ];
  tiles.forEach(function(t){
    var d=el("div","diag-saver");
    d.appendChild(el("span","k",t.k));d.appendChild(el("b",null,t.v));d.appendChild(el("span","sub",t.sub));
    host.appendChild(d);
  });
}

function renderVerbs(){
  var ban=document.getElementById("diag-regression-banner");
  var tbl=document.getElementById("diag-verbs-table");
  var cmd=D&&D.commands?D.commands:null;
  if(ban){
    clear(ban);
    if(cmd&&cmd.regressedCount>0){
      var box=el("div","diag-banner");
      var top=cmd.regressions[0];
      box.appendChild(el("span",null,cmd.regressedCount+" command regression(s) detected — top: "+top.verb+" ("+top.reason+")"));
      var btn=el("button","btn primary","Send Top Regression Digest (Auto-Route)");btn.type="button";btn.disabled=!canAct();
      btn.addEventListener("click",function(){sendDiagDigest(top.verb);});
      box.appendChild(btn);ban.appendChild(box);
    } else if(cmd&&cmd.available){
      var ok=el("div","diag-banner clean");
      ok.appendChild(el("span",null,"All "+cmd.verbCount+" tracked command verbs are within 1.5x of their 7-day p50 baseline."));
      ban.appendChild(ok);
    }
  }
  if(!tbl){return;}
  clear(tbl);
  var thead=el("thead"),hr=el("tr");
  ["command verb","runs","fail %","p50","p95","max","7d drift","sources","agent"].forEach(function(h,ix){
    hr.appendChild(el("th",(ix>=1&&ix<=6)||ix===8?"num":"",h));
  });
  thead.appendChild(hr);tbl.appendChild(thead);
  var tb=el("tbody");
  var rows=(cmd&&cmd.verbs)||[];
  if(!rows.length){var tr=el("tr"),td=el("td","empty",(cmd&&cmd.notice)||"No CLI command diagnostics yet.");td.colSpan=9;tr.appendChild(td);tb.appendChild(tr);tbl.appendChild(tb);return;}
  rows.forEach(function(r){
    var tr=el("tr");
    tr.appendChild(el("td","wf-name",r.verb));
    tr.appendChild(el("td","num",String(r.count)));
    tr.appendChild(el("td","num "+(r.failRatePct>=20?"bad":""),r.failRatePct+"%"));
    tr.appendChild(el("td","num",fmtMs(r.p50Ms)));
    tr.appendChild(el("td","num",fmtMs(r.p95Ms)));
    tr.appendChild(el("td","num",fmtMs(r.maxMs)));
    var dTd=el("td","num");
    dTd.appendChild(el("span","drift-badge "+(r.regressed?"bad":"ok"),r.driftRatio+"x"));
    tr.appendChild(dTd);
    tr.appendChild(el("td",null,(r.sources||[]).join(", ")));
    var aTd=el("td","num");
    var b=el("button","btn","Digest");b.type="button";b.disabled=!canAct();b.style.padding="3px 8px";b.style.fontSize="11px";
    b.addEventListener("click",function(){sendDiagDigest(r.verb);});
    aTd.appendChild(b);tr.appendChild(aTd);
    tb.appendChild(tr);
  });
  tbl.appendChild(tb);
}

function renderDigests(){
  var tbl=document.getElementById("diag-digests-table");if(!tbl){return;}
  clear(tbl);
  var thead=el("thead"),hr=el("tr");
  ["time","kind","target","routed to","tier reason","est. tokens"].forEach(function(h,ix){hr.appendChild(el("th",ix===5?"num":"",h));});
  thead.appendChild(hr);tbl.appendChild(thead);
  var tb=el("tbody");
  if(!DIG||!DIG.length){var tr=el("tr"),td=el("td","empty","No compact digests dispatched yet.");td.colSpan=6;tr.appendChild(td);tb.appendChild(tr);}
  else{DIG.forEach(function(d){
    var tr=el("tr");
    tr.appendChild(el("td",null,String(d.utc||"")));
    tr.appendChild(el("td",null,String(d.kind||"")));
    tr.appendChild(el("td",null,String(d.targetId||"")));
    tr.appendChild(el("td",null,String(d.routedTarget||"")));
    tr.appendChild(el("td",null,String(d.routeReason||"")));
    tr.appendChild(el("td","num","~"+String(d.estTokens||0)));
    tb.appendChild(tr);
  });}
  tbl.appendChild(tb);
}

renderSavers();
renderVerbs();
renderDigests();
})();
'@
}
