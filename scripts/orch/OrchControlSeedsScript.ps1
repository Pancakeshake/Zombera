# OrchControlSeedsScript.ps1 - client behavior for the World & Seeds Control Centre tab.
# Self-contained IIFE; zero external URLs; zero innerHTML; passes node --check.

function Get-OrchControlSeedsScript {
@'
(function(){
"use strict";
var panel=document.getElementById("panel-world");
if(!panel){return;}
var dataNode=document.getElementById("usage-data"),ROOT=null;
try{ROOT=dataNode?JSON.parse(dataNode.textContent):null;}catch(e){ROOT=null;}
var W=(ROOT&&ROOT.controlCentre&&ROOT.controlCentre.world)?ROOT.controlCentre.world:(ROOT&&ROOT.controlWorld?ROOT.controlWorld:null);
var CTRL=null;
try{if(window.__ORCH_CTRL__&&window.__ORCH_CTRL__.token){CTRL=window.__ORCH_CTRL__;}}catch(e){CTRL=null;}

var liveCatalog=null,allSeeds=(W&&W.seeds)?W.seeds.slice():[];
var sourceFilter="baseline",selectedSeedId="",compareSeedId="",mapVariant="regional";
var viewerLoaded=false,viewerActiveSceneId="";

function byId(id){return document.getElementById(id);}
function el(tag,cls,txt){var e=document.createElement(tag);if(cls){e.className=cls;}if(txt!==undefined&&txt!==null){e.textContent=String(txt);}return e;}
function clear(n){while(n&&n.firstChild){n.removeChild(n.firstChild);}}
function fmtMs(ms){ms=Number(ms||0);return ms>=1000?(ms/1000).toFixed(2)+"s":Math.round(ms)+"ms";}
function canAct(){return !!(CTRL&&CTRL.token);}
function setStatus(txt,cls){var n=byId("world-action-status");if(!n){return;}n.textContent=String(txt||"");n.className="world-status"+(cls?" "+cls:"");}
function fmtAge(iso){
  if(!iso){return "";}
  var t=Date.parse(iso);if(!isFinite(t)){return "";}
  var mins=Math.max(0,Math.round((Date.now()-t)/60000));
  if(mins<2){return "just now";}
  if(mins<60){return mins+"m ago";}
  var hrs=Math.round(mins/60);
  return hrs<48?(hrs+"h ago"):(Math.round(hrs/24)+"d ago");
}

function postControl(payload,done){
  if(!canAct()){setStatus("Start orch serve to enable actions.","err");return;}
  setStatus("Running...");
  fetch("/api/action",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":CTRL.token},body:JSON.stringify(payload)})
    .then(function(r){return r.json();})
    .then(function(j){
      var box=byId("action-reply");
      if(box){try{box.textContent=JSON.stringify(j,null,2);}catch(e){}}
      setStatus(j&&j.ok?(j.message||"Done."):((j&&j.error)?String(j.error):"Action failed."),j&&j.ok?"ok":"err");
      if(done){done(j);}
    })
    .catch(function(e){setStatus(String(e),"err");});
}

function filteredSeeds(){
  if(sourceFilter==="all-live"){return allSeeds.filter(function(s){return s.sourceGroup!=="repo-chain";});}
  if(sourceFilter==="baseline"||sourceFilter==="latest-run"||sourceFilter==="repo-chain"){
    return allSeeds.filter(function(s){return (s.sourceGroup||"repo-chain")===sourceFilter;});
  }
  return allSeeds.slice();
}

function seedById(id){
  for(var i=0;i<allSeeds.length;i++){if(String(allSeeds[i].id)===id){return allSeeds[i];}}
  return null;
}

function renderSeedWaterfall(seed,cmp){
  var host=byId("world-seed-waterfall"),tot=byId("world-wf-total");
  if(!host){return;}
  clear(host);
  if(!seed||!seed.steps||!seed.steps.length){host.appendChild(el("div","empty","No stage timings recorded."));if(tot){tot.textContent="";}return;}
  var cmpMap=Object.create(null),maxMs=1;
  if(cmp&&cmp.steps){cmp.steps.forEach(function(s){cmpMap[String(s.name)]=Number(s.ms||0);});}
  seed.steps.forEach(function(s){if(Number(s.ms||0)>maxMs){maxMs=Number(s.ms||0);}});
  if(tot){
    var txt="Total "+fmtMs(seed.totalMs);
    if(cmp){var d=Number(seed.totalMs||0)-Number(cmp.totalMs||0);txt+=" ("+(d>=0?"+":"")+fmtMs(d)+" vs "+(cmp.label||cmp.id)+")";}
    tot.textContent=txt;
  }
  seed.steps.forEach(function(s){
    var ms=Number(s.ms||0),pct=Math.max(2,Math.round((ms/maxMs)*100)),row=el("div","wf-row");
    var nm=el("span","wf-name",s.name);nm.title=s.name+" · "+s.allocMb+" MB alloc";
    var trk=el("div","wf-track"),fill=el("div","wf-fill"+(ms>=4000?" crit":(ms>=1800?" hot":"")));
    fill.style.width=pct+"%";trk.appendChild(fill);
    var dNode=el("span","wf-delta flat",s.allocMb+" MB");
    if(cmp&&cmpMap[String(s.name)]!==undefined){
      var diff=ms-cmpMap[String(s.name)];
      dNode.textContent=(diff>0?"+":"")+Math.round(diff)+"ms";
      dNode.className="wf-delta "+(diff>50?"slower":(diff<-50?"faster":"flat"));
    }
    row.appendChild(nm);row.appendChild(trk);row.appendChild(el("span","wf-ms",fmtMs(ms)));row.appendChild(dNode);
    host.appendChild(row);
  });
}

function resolveMapUrl(seed){
  if(!seed){return "";}
  if(seed.mapUrl){
    if(mapVariant==="regional"&&seed.regionalMapUrl){return seed.regionalMapUrl;}
    if(mapVariant==="chain"&&seed.chainMapUrl){return seed.chainMapUrl;}
    if(mapVariant==="terrain"&&seed.terrainMapUrl){return seed.terrainMapUrl;}
    return seed.regionalMapUrl||seed.chainMapUrl||seed.terrainMapUrl||seed.mapUrl;
  }
  if(seed.hasMapImage&&seed.mapId&&canAct()){return "/api/control-media?kind=chain-map&id="+encodeURIComponent(seed.mapId);}
  return "";
}

function renderMapVariants(seed){
  var host=byId("world-map-variants"),cap=byId("world-map-caption");
  if(!host){return;}
  clear(host);
  if(!seed){return;}
  var opts=[];
  if(seed.hasRegionalMap){opts.push(["regional","Regional"]);}
  if(seed.hasChainMap){opts.push(["chain","2D Chain"]);}
  if(seed.hasTerrainMap){opts.push(["terrain","Terrain"]);}
  if(cap){cap.textContent="2D World Map · "+(seed.runName||seed.sourceGroup||"chain")+(seed.updatedUtc?" · "+fmtAge(seed.updatedUtc):"");}
  if(opts.length<=1){return;}
  opts.forEach(function(pair){
    var b=el("button","world-fly-btn",pair[1]);b.type="button";
    if(mapVariant===pair[0]){b.style.fontWeight="700";}
    b.addEventListener("click",function(){mapVariant=pair[0];renderSelectedSeed();});
    host.appendChild(b);
  });
}

function renderSeedChecks(seed){
  var host=byId("world-seed-checks");
  if(!host){return;}
  clear(host);
  if(!seed||!seed.report||!seed.report.checks||!seed.report.checks.length){return;}
  var shown=0;
  seed.report.checks.forEach(function(ch){
    if(shown>=6||(ch.count===0&&shown>=3)){return;}
    shown++;
    var row=el("div","world-check-row "+(ch.count>0?"warn":"ok"));
    row.appendChild(el("span",null,ch.name+": "+ch.count+(ch.count>0?" (worst "+ch.worst+")":" ok")));
    if(ch.examples&&ch.examples.length&&seed.has3dViewer){
      var links=el("div","world-check-links");
      ch.examples.slice(0,2).forEach(function(ex,idx){
        var btn=el("button","world-fly-btn","Fly 3D #"+(idx+1)+" ("+Math.round(ex.x)+","+Math.round(ex.z)+")");
        btn.type="button";
        btn.addEventListener("click",function(){focus3dCoordinate(seed.viewerSeedId||("seed-"+seed.seed),ex.x,ex.z);});
        links.appendChild(btn);
      });
      row.appendChild(links);
    }
    host.appendChild(row);
  });
}

function renderSelectedSeed(){
  var seed=seedById(selectedSeedId),cmp=compareSeedId?seedById(compareSeedId):null;
  var pills=document.querySelectorAll("#world-seed-pills .seed-pill");
  for(var i=0;i<pills.length;i++){pills[i].setAttribute("aria-pressed",pills[i].getAttribute("data-seed-id")===selectedSeedId?"true":"false");}
  var sub=byId("world-seed-subtitle");
  if(sub&&seed){var age=fmtAge(seed.updatedUtc);sub.textContent=(seed.label||seed.id)+" · "+(seed.runName||seed.scale)+" · "+seed.grid+" · "+fmtMs(seed.totalMs)+(age?" · "+age:"");}
  renderMapVariants(seed);
  var mapBox=byId("world-map-box");
  if(mapBox){
    clear(mapBox);mapBox.className="world-map-box";
    var url=resolveMapUrl(seed);
    if(url){
      var img=el("img");img.alt="2D world map for "+(seed.label||seed.id);img.width=640;img.height=420;img.src=url;
      img.addEventListener("click",function(){mapBox.classList.toggle("zoomed");});
      mapBox.appendChild(img);
    } else if(seed&&seed.hasMapImage){mapBox.appendChild(el("div","empty","2D map ready — start Hub / orch serve to preview."));}
    else{mapBox.appendChild(el("div","empty","No rendered PNG map for "+(seed?(seed.label||seed.id):"selection")+"."));}
  }
  var stats=byId("world-seed-stats");
  if(stats){
    clear(stats);
    if(seed){
      var pairs=[["Total",fmtMs(seed.totalMs)],["Cities / Pads",seed.cities+" / "+seed.pads],["Rivers / Lakes",seed.rivers+" / "+seed.lakes],
        ["Highways",seed.highways+" ("+seed.highwayKm+" km)"],["Tunnels / Bridges",seed.tunnels+" / "+seed.crossings],["Biomes",seed.biomes]];
      if(seed.cityLayout){pairs.push(["Lots / Areas",seed.cityLayout.lots+" / "+seed.cityLayout.areas],["Streets",seed.cityLayout.streets]);}
      pairs.forEach(function(p){var c=el("div","world-stat");c.appendChild(el("span","k",p[0]));c.appendChild(el("b",null,p[1]));stats.appendChild(c);});
    }
  }
  var val=byId("world-seed-validate");
  if(val&&seed){val.textContent=(seed.validateClean?"Validation clean. ":"Validation note: ")+(seed.validate||"");}
  renderSeedChecks(seed);
  renderSeedWaterfall(seed,cmp);
  sync3dSelectToSeed(seed);
}

function renderSeedsExplorer(){
  var pills=byId("world-seed-pills"),cmpSel=byId("world-compare-select");
  if(!pills){return;}
  clear(pills);
  var list=filteredSeeds();
  if(!list.length&&allSeeds.length){list=allSeeds.slice();}
  if(!list.length){pills.appendChild(el("div","empty","No recorded seeds found."));return;}
  if(!list.some(function(s){return String(s.id)===selectedSeedId;})){selectedSeedId=String(list[0].id);}
  if(cmpSel){
    clear(cmpSel);cmpSel.appendChild(el("option",null,"None")).value="";
    allSeeds.forEach(function(s){
      var o=el("option",null,(s.label||s.id)+" · "+(s.runName||s.sourceGroup||"")+" ("+fmtMs(s.totalMs)+")");
      o.value=s.id;cmpSel.appendChild(o);
    });
    cmpSel.value=compareSeedId;
  }
  list.forEach(function(s){
    var b=el("button","seed-pill");b.type="button";b.setAttribute("data-seed-id",s.id);
    b.appendChild(el("span","dot"+(s.validateClean?"":" warn")));
    b.appendChild(document.createTextNode((s.label||s.id)+" · "+fmtMs(s.totalMs)));
    if(s.has3dViewer){b.appendChild(el("span","tag3d","3D"));}
    b.addEventListener("click",function(){selectedSeedId=String(s.id);renderSelectedSeed();});
    pills.appendChild(b);
  });
  renderSelectedSeed();
}

function get3dSceneOptions(){
  var opts=[],vc=liveCatalog&&liveCatalog.viewerCurrent?liveCatalog.viewerCurrent:null;
  if(vc&&vc.available&&vc.seeds&&vc.seeds.length){
    vc.seeds.forEach(function(v){
      opts.push({id:v.id,label:v.label+" · "+(v.sourceRun||"viewer-current")+" ("+v.sceneMb+" MB)",
        url:"/world-viewer/app/index.html?seed="+encodeURIComponent(v.id)});
    });
  } else {
    allSeeds.forEach(function(s){
      if(s.has3dViewer&&s.viewer3dUrl){
        var sid=s.viewerSeedId||("seed-"+s.seed);
        if(!opts.some(function(o){return o.id===sid;})){
          opts.push({id:sid,label:(s.label||s.id)+" · 3D",
            url:"/world-viewer/app/index.html?seed="+encodeURIComponent(sid)});
        }
      }
    });
  }
  if(liveCatalog&&liveCatalog.savedCityViewer&&liveCatalog.savedCityViewer.available){
    opts.push({id:"saved-city",label:"Saved Unity City 3D Archive (Nov 13)",url:liveCatalog.savedCityViewer.url});
  }
  return opts;
}

function populate3dSceneDropdown(){
  var sel=byId("world-3d-scene"),meta=byId("world-3d-meta"),desc=byId("world-3d-desc");
  var loadBtn=byId("world-3d-load"),ctaBtn=byId("world-3d-load-cta");
  if(!sel){return;}
  var prev=sel.value,opts=get3dSceneOptions();
  clear(sel);
  if(!opts.length){
    sel.appendChild(el("option",null,"No 3D world viewer builds detected")).value="";
    if(meta){meta.textContent="No viewer-current scene found";}
    if(loadBtn){loadBtn.disabled=true;}
    if(ctaBtn){ctaBtn.disabled=true;}
    return;
  }
  opts.forEach(function(o){var op=el("option",null,o.label);op.value=o.id;sel.appendChild(op);});
  sel.value=(prev&&opts.some(function(o){return o.id===prev;}))?prev:opts[0].id;
  if(loadBtn){loadBtn.disabled=false;}
  if(ctaBtn){ctaBtn.disabled=false;}
  var vc=liveCatalog&&liveCatalog.viewerCurrent?liveCatalog.viewerCurrent:null;
  if(meta&&vc){
    var bits=["viewer-current"];
    if(vc.sourceRun){bits.push(vc.sourceRun);}
    if(vc.seedCount){bits.push(vc.seedCount+" seeds");}
    if(vc.hasKit){bits.push("GLB kit");}
    if(vc.hasEdgeKit){bits.push("edge-kit");}
    if(vc.updatedUtc){bits.push("updated "+fmtAge(vc.updatedUtc));}
    meta.textContent=bits.join(" · ");
  }
  if(desc&&vc&&vc.available){
    desc.textContent="Most recent 3D world viewer from "+(vc.sourceRun||"baseline")+" ("+vc.seedCount+" seeds, "+fmtAge(vc.updatedUtc)+"). Loads on demand so GPU & RAM stay free until opened.";
  }
}

function sync3dSelectToSeed(seed){
  if(!seed||!seed.has3dViewer){return;}
  var sel=byId("world-3d-scene");if(!sel){return;}
  var want=seed.viewerSeedId||("seed-"+seed.seed);
  for(var i=0;i<sel.options.length;i++){
    if(sel.options[i].value===want){
      sel.value=want;
      if(viewerLoaded&&viewerActiveSceneId!==want){load3dViewer(null,null);}
      break;
    }
  }
}

function selected3dTargetUrl(focusX,focusZ){
  var sel=byId("world-3d-scene"),opts=get3dSceneOptions();
  if(!opts.length){return "";}
  var pick=opts[0];
  if(sel&&sel.value){for(var i=0;i<opts.length;i++){if(opts[i].id===sel.value){pick=opts[i];break;}}}
  var url=pick.url||"";
  if(url&&focusX!==null&&focusZ!==null&&isFinite(focusX)&&isFinite(focusZ)){
    url+=(url.indexOf("?")>=0?"&":"?")+"x="+encodeURIComponent(String(focusX))+"&z="+encodeURIComponent(String(focusZ))+"&dist=400";
  }
  return url;
}

function load3dViewer(focusX,focusZ){
  var sel=byId("world-3d-scene"),stage=byId("world-3d-stage"),ph=byId("world-3d-placeholder");
  var frame=byId("world-3d-frame"),unloadBtn=byId("world-3d-unload"),loadBtn=byId("world-3d-load");
  var url=selected3dTargetUrl(focusX,focusZ);
  if(!url||!frame||!stage){return;}
  viewerLoaded=true;viewerActiveSceneId=sel?sel.value:"";
  stage.classList.remove("idle");if(ph){ph.hidden=true;}
  frame.hidden=false;frame.src=url;
  if(unloadBtn){unloadBtn.disabled=false;}
  if(loadBtn){loadBtn.textContent="Reload 3D Viewer";}
}

function unload3dViewer(){
  var stage=byId("world-3d-stage"),ph=byId("world-3d-placeholder"),frame=byId("world-3d-frame");
  var unloadBtn=byId("world-3d-unload"),loadBtn=byId("world-3d-load");
  viewerLoaded=false;viewerActiveSceneId="";
  if(frame){frame.src="about:blank";frame.hidden=true;}
  if(stage){stage.classList.add("idle");}
  if(ph){ph.hidden=false;}
  if(unloadBtn){unloadBtn.disabled=true;}
  if(loadBtn){loadBtn.textContent="Load 3D World Viewer";}
}

function focus3dCoordinate(sceneId,x,z){
  var card=byId("world-3d-card"),sel=byId("world-3d-scene"),frame=byId("world-3d-frame");
  if(card&&card.scrollIntoView){card.scrollIntoView({behavior:"smooth",block:"start"});}
  if(sel&&sceneId){for(var i=0;i<sel.options.length;i++){if(sel.options[i].value===sceneId){sel.value=sceneId;break;}}}
  if(viewerLoaded&&viewerActiveSceneId===sceneId&&frame&&frame.contentWindow){
    try{frame.contentWindow.postMessage({type:"seedview.focus",x:Number(x),z:Number(z)},window.location.origin);return;}catch(e){}
  }
  load3dViewer(Number(x),Number(z));
}

function updateLiveKpis(cat){
  if(!cat){return;}
  var bTitle=byId("world-kpi-baseline"),bSub=byId("world-kpi-baseline-sub");
  var sBig=byId("world-kpi-seeds"),sSub=byId("world-kpi-seeds-sub");
  var vBig=byId("world-kpi-viewer"),vSub=byId("world-kpi-viewer-sub"),stamp=byId("world-live-stamp");
  if(bTitle&&cat.baselineRun){bTitle.textContent=cat.baselineRun;}
  if(bSub&&cat.latestRun){bSub.textContent="Adopted baseline · latest run: "+cat.latestRun;}
  if(sBig){sBig.textContent=(cat.fullSeedCount||0)+" live ("+(cat.totalSeedCount||0)+" total)";}
  if(sSub&&cat.fastestFullMs){sSub.textContent="Creation range: "+fmtMs(cat.fastestFullMs)+" – "+fmtMs(cat.slowestFullMs);}
  if(cat.viewerCurrent&&cat.viewerCurrent.available){
    if(vBig){vBig.textContent=cat.viewerCurrent.seedCount+" 3D seeds";}
    if(vSub){vSub.textContent=(cat.viewerCurrent.sourceRun||"viewer-current")+" · "+fmtAge(cat.viewerCurrent.updatedUtc);}
  }
  if(stamp&&cat.generatedUtc){stamp.textContent="Synced "+fmtAge(cat.generatedUtc);}
  var srcSel=byId("world-source-select");
  if(srcSel){
    for(var i=0;i<srcSel.options.length;i++){
      var op=srcSel.options[i];
      if(op.value==="baseline"&&cat.baselineRun){op.textContent="Adopted Baseline ("+cat.baselineRun+")";}
      else if(op.value==="latest-run"&&cat.latestRun){op.textContent="Latest Run ("+cat.latestRun+")";}
    }
  }
}

function fetchLiveWorldSeeds(forceRefresh){
  var stamp=byId("world-live-stamp");
  if(stamp){stamp.textContent="Refreshing...";}
  fetch("/api/world/seeds"+(forceRefresh?"?refresh=1":""),{cache:"no-store"})
    .then(function(r){if(!r.ok){throw new Error("HTTP "+r.status);}return r.json();})
    .then(function(cat){
      if(!cat||!cat.ok){return;}
      liveCatalog=cat;
      if(cat.seeds&&cat.seeds.length){allSeeds=cat.seeds;}
      if(!allSeeds.some(function(s){return s.sourceGroup===sourceFilter;})){
        sourceFilter=allSeeds.some(function(s){return s.sourceGroup==="baseline";})?"baseline":"repo-chain";
        var srcSel=byId("world-source-select");if(srcSel){srcSel.value=sourceFilter;}
      }
      updateLiveKpis(cat);populate3dSceneDropdown();renderSeedsExplorer();
    })
    .catch(function(){if(stamp){stamp.textContent="Offline snapshot";}populate3dSceneDropdown();});
}

function renderPipeline3d(){
  var host=byId("world-p3d-waterfall"),meta=byId("world-p3d-meta");
  if(!host||!W||!W.pipeline3d){return;}
  clear(host);
  var p=W.pipeline3d;
  if(meta){meta.textContent=p.available?(p.stageCount+" stages · "+fmtMs(p.totalMs)+" · "+p.warningCount+" warn"):"No progress.txt run";}
  if(!p.available||!p.stages||!p.stages.length){host.appendChild(el("div","empty","No 3D WorldBuilder run recorded in progress.txt."));return;}
  var maxMs=1;p.stages.forEach(function(s){if(Number(s.ms||0)>maxMs){maxMs=Number(s.ms||0);}});
  p.stages.forEach(function(s){
    var ms=Number(s.ms||0),pct=Math.max(2,Math.round((ms/maxMs)*100)),row=el("div","wf-row");
    var nm=el("span","wf-name",s.name);nm.title=s.message||s.name;
    var trk=el("div","wf-track"),fill=el("div","wf-fill"+(s.warnings>0?" crit":(ms>=5000?" hot":"")));
    fill.style.width=pct+"%";trk.appendChild(fill);
    row.appendChild(nm);row.appendChild(trk);row.appendChild(el("span","wf-ms",fmtMs(ms)));
    row.appendChild(el("span","wf-delta "+(s.warnings>0?"slower":"flat"),s.warnings>0?(s.warnings+" warn"):(Math.round(Number(s.progress||0)*100)+"%")));
    host.appendChild(row);
  });
}

function fillSimpleTable(id,headers,rows){
  var tbl=byId(id);if(!tbl){return;}
  clear(tbl);
  var thead=el("thead"),hr=el("tr");
  headers.forEach(function(h){hr.appendChild(el("th",h.num?"num":"",h.label));});
  thead.appendChild(hr);tbl.appendChild(thead);
  var tb=el("tbody");
  if(!rows||!rows.length){var tr=el("tr"),td=el("td","empty","(none yet)");td.colSpan=headers.length;tr.appendChild(td);tb.appendChild(tr);}
  else{rows.forEach(function(r){var tr=el("tr");headers.forEach(function(h){var v=h.fmt?h.fmt(r[h.key],r):r[h.key];tr.appendChild(el("td",h.num?"num":"",v===undefined||v===null?"-":String(v)));});tb.appendChild(tr);});}
  tbl.appendChild(tb);
}

function initActions(){
  var b2d=byId("world-run-2d"),b3d=byId("world-queue-3d"),bdg=byId("world-send-digest");
  [b2d,b3d,bdg].forEach(function(b){if(b){b.disabled=!canAct();}});
  var on=function(id,ev,fn){var n=byId(id);if(n){n.addEventListener(ev,fn);}};
  on("world-source-select","change",function(e){sourceFilter=e.target.value;renderSeedsExplorer();});
  on("world-compare-select","change",function(e){compareSeedId=String(e.target.value||"");renderSelectedSeed();});
  on("world-refresh-seeds","click",function(){fetchLiveWorldSeeds(true);});
  on("world-open-3d-for-seed","click",function(){var c=byId("world-3d-card");if(c&&c.scrollIntoView){c.scrollIntoView({behavior:"smooth",block:"start"});}load3dViewer(null,null);});
  on("world-3d-load","click",function(){load3dViewer(null,null);});
  on("world-3d-load-cta","click",function(){load3dViewer(null,null);});
  on("world-3d-unload","click",unload3dViewer);
  on("world-3d-expand","click",function(e){var s=byId("world-3d-stage");if(!s){return;}s.classList.toggle("tall");e.target.textContent=s.classList.contains("tall")?"Compact Height":"Expand Height";});
  on("world-3d-open-tab","click",function(){var u=selected3dTargetUrl(null,null);if(u){window.open(u,"_blank","noopener");}});
  on("world-3d-scene","change",function(){if(viewerLoaded){load3dViewer(null,null);}});
  on("world-open-buildings","click",function(){if(typeof window.__orchSelectTab==="function"){window.__orchSelectTab("buildings");}else{var t=byId("tab-buildings");if(t){t.click();}}});
  on("world-run-2d","click",function(){var sc=byId("world-city-scope"),sd=seedById(selectedSeedId);postControl({action:"control-run-city-layout",scope:sc?sc.value:"all",seed:sd?sd.seed:1});});
  on("world-queue-3d","click",function(){var md=byId("world-3d-mode"),sd=seedById(selectedSeedId);postControl({action:"control-queue-world",mode:md?md.value:"content",seed:sd?sd.seed:1});});
  on("world-send-digest","click",function(){var ag=byId("world-digest-agent");postControl({action:"control-send-digest",kind:"world-seed",targetId:selectedSeedId,agent:ag?ag.value:"auto"});});
}

if(!allSeeds.some(function(s){return s.sourceGroup==="baseline";})){
  sourceFilter="repo-chain";var initSrc=byId("world-source-select");if(initSrc){initSrc.value=sourceFilter;}
}
populate3dSceneDropdown();renderSeedsExplorer();renderPipeline3d();
fillSimpleTable("world-bench-table",[{key:"suite",label:"suite"},{key:"method",label:"method"},{key:"mean",label:"mean",num:true},{key:"stdDev",label:"stddev",num:true},{key:"allocated",label:"alloc",num:true}],(W&&W.benchmarks)||[]);
fillSimpleTable("world-history-table",[{key:"utc",label:"time"},{key:"mode",label:"mode"},{key:"seed",label:"seed",num:true},{key:"preset",label:"preset"},{key:"totalMs",label:"time",num:true,fmt:function(v){return v>0?fmtMs(v):"-";}},{key:"verdict",label:"verdict"},{key:"note",label:"note"}],(W&&W.history)||[]);
initActions();fetchLiveWorldSeeds(false);
})();
'@
}
