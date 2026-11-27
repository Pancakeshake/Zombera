# UI for the read-only retained CLI history endpoint.
function Get-OrchUsageCliHistoryHtml {
    return @'
<section class="card" id="cli-history-card">
  <div class="card-head"><span>Retained CLI history</span><span>read-only · latest 50</span></div>
  <div class="cli-history-controls">
    <label for="cli-history-query">Search command or tool<input id="cli-history-query" type="search" maxlength="80" autocomplete="off"></label>
    <label for="cli-history-tool">Tool<select id="cli-history-tool"><option value="">All tools</option></select></label>
  </div>
  <div id="cli-history-status" class="note" role="status" aria-live="polite">Open Jobs &amp; CLI to load retained history.</div>
  <div id="cli-history-scope" class="note"></div>
  <div class="table-scroll"><table id="cli-history-table"><thead><tr><th>start</th><th>end</th><th>duration</th><th>tool</th><th>source</th><th>command</th><th>status</th><th class="num">exit</th></tr></thead><tbody></tbody></table></div>
  <div class="cli-history-page"><span id="cli-history-page-label" aria-live="polite">Not loaded</span><button type="button" class="btn" id="cli-history-prev" disabled>Previous</button><button type="button" class="btn" id="cli-history-next" disabled>Next</button></div>
  <details class="cli-history-frequent"><summary>Frequent tools and commands</summary><div class="table-scroll"><table id="cli-history-frequent"><thead><tr><th>tool</th><th>command</th><th class="num">count</th><th class="num">median</th><th>last used</th></tr></thead><tbody></tbody></table></div></details>
</section>
'@
}

function Get-OrchUsageCliHistoryCss {
    return @'
.cli-history-controls{display:grid;grid-template-columns:minmax(180px,2fr) minmax(140px,1fr);gap:10px;margin:8px 0}
.cli-history-controls label{display:grid;gap:4px;color:var(--muted);font-size:12px}
.cli-history-controls input,.cli-history-controls select{min-width:0;border:1px solid var(--border);border-radius:8px;background:var(--card);color:var(--ink);padding:7px;font:inherit}
.cli-history-page{display:flex;align-items:center;gap:8px;flex-wrap:wrap;margin-top:8px}
.cli-history-page span{margin-right:auto;color:var(--muted);font-size:12px}
.cli-history-frequent{margin-top:12px;border-top:1px solid var(--grid);padding-top:8px}
.cli-history-frequent>summary{cursor:pointer;color:var(--muted);font-size:12px;font-weight:650}
@media(max-width:700px){.cli-history-controls{grid-template-columns:minmax(0,1fr)}}
'@
}

function Get-OrchUsageCliHistoryScript {
    return @'
(function(){
"use strict";
var card=document.getElementById("cli-history-card");if(!card){return;}
var endpoint="/api/cli-history",pageSize=50,offset=0,nextOffset=null,requestId=0,timer=null,loaded=false;
var query=document.getElementById("cli-history-query"),tool=document.getElementById("cli-history-tool");
var status=document.getElementById("cli-history-status"),scope=document.getElementById("cli-history-scope");
var table=document.getElementById("cli-history-table"),frequent=document.getElementById("cli-history-frequent");
var pageLabel=document.getElementById("cli-history-page-label"),previous=document.getElementById("cli-history-prev"),next=document.getElementById("cli-history-next");
function node(tag,text){var e=document.createElement(tag);if(text!==undefined){e.textContent=String(text);}return e;}
function safe(v){return v===null||v===undefined||String(v)===""?"n/a":String(v);}
function time(v){if(!v){return "n/a";}var d=new Date(v);return isNaN(d.getTime())?"n/a":d.toLocaleString();}
function duration(v,timed){if(v===null||v===undefined||v===""){return "n/a";}var n=Number(v);return timed===true&&isFinite(n)&&n>=0?(n/1000).toFixed(2)+" s":"n/a";}
function fill(body,rows,columns){
  while(body.firstChild){body.removeChild(body.firstChild);}
  if(!rows.length){var tr=node("tr"),td=node("td","No retained rows.");td.colSpan=columns;tr.appendChild(td);body.appendChild(tr);return;}
  rows.forEach(function(row){var tr=node("tr");columns===8?[
    time(row.startUtc),time(row.endUtc),duration(row.durationMs,row.timed),safe(row.tool),safe(row.source),safe(row.command),safe(row.status),safe(row.exit)
  ].forEach(function(value,i){var td=node("td",value);if(i===7){td.className="num";}tr.appendChild(td);}):[
    safe(row.tool),safe(row.command),safe(row.count),duration(row.medianDurationMs,true),time(row.lastSeenUtc)
  ].forEach(function(value,i){var td=node("td",value);if(i===2||i===3){td.className="num";}tr.appendChild(td);});
    body.appendChild(tr);
  });
}
function setTools(rows){
  var selected=tool.value,known=Object.create(null);known[""]=true;
  (rows||[]).forEach(function(row){var name=String(row.tool||"");if(!/^[a-z0-9][a-z0-9_.+-]{0,39}$/i.test(name)||known[name]){return;}known[name]=true;});
  var current=Array.prototype.slice.call(tool.options||[]).map(function(o){return o.value;});
  if(Object.keys(known).length===current.length&&current.every(function(v){return known[v];})){return;}
  while(tool.firstChild){tool.removeChild(tool.firstChild);}
  tool.appendChild(node("option","All tools"));tool.firstChild.value="";
  Object.keys(known).filter(function(v){return v;}).sort().forEach(function(v){var option=node("option",v);option.value=v;tool.appendChild(option);});
  tool.value=known[selected]?selected:"";
}
function showStatic(){status.textContent="Static copy: retained CLI history requires the running dashboard.";previous.disabled=true;next.disabled=true;}
function load(){
  if(!window.__ORCH_CTRL__||!window.__ORCH_CTRL__.token){showStatic();return;}
  var id=++requestId,params=new URLSearchParams({offset:String(offset),limit:String(pageSize),q:query.value.slice(0,80),tool:tool.value});
  status.textContent="Loading retained CLI history…";
  fetch(endpoint+"?"+params.toString(),{headers:{"X-Orch-Token":String(window.__ORCH_CTRL__.token)}})
    .then(function(response){if(!response||!response.ok){throw Error("HTTP "+(response?response.status:"unavailable"));}return response.json();})
    .then(function(data){
      if(id!==requestId){return;}
      if(!data||data.ok!==true||!Array.isArray(data.rows)||!Array.isArray(data.frequent)){throw Error("invalid response");}
      var rows=data.rows.slice(0,pageSize),freq=data.frequent.slice(0,10);
      fill(table.querySelector("tbody"),rows,8);fill(frequent.querySelector("tbody"),freq,5);setTools(freq.concat(rows));
      var total=Number(data.total),start=rows.length?Number(data.offset||0)+1:0,end=rows.length?Number(data.offset||0)+rows.length:0;
      pageLabel.textContent="Showing "+start+"–"+end+" of "+(isFinite(total)&&total>=0?total:"n/a");
      nextOffset=Number.isInteger(data.nextOffset)&&data.nextOffset>=0?data.nextOffset:null;
      previous.disabled=offset<=0;next.disabled=nextOffset===null;
      scope.textContent=[safe(data.scope),safe(data.notice)].filter(function(v){return v!=="n/a";}).join(" · ");
      loaded=true;status.textContent="Updated "+new Date().toLocaleTimeString();
    })
    .catch(function(error){
      if(id!==requestId){return;}
      status.textContent=(loaded?"Refresh failed; showing last response. ":"History unavailable. ")+String(error&&error.message||"request failed");
    });
}
function loadActive(){var panel=document.getElementById("panel-jobs");if(panel&&!panel.hidden){load();}}
document.querySelectorAll('[role="tab"]').forEach(function(tab){
  tab.addEventListener("click",loadActive);
  tab.addEventListener("keydown",function(ev){if(["ArrowRight","ArrowLeft","Home","End"].indexOf(ev.key)>=0){setTimeout(loadActive,0);}});
});
query.addEventListener("input",function(){offset=0;requestId++;if(timer){clearTimeout(timer);}timer=setTimeout(load,250);});
tool.addEventListener("change",function(){offset=0;if(timer){clearTimeout(timer);timer=null;}load();});
previous.addEventListener("click",function(){offset=Math.max(0,offset-pageSize);load();});
next.addEventListener("click",function(){if(nextOffset!==null){offset=nextOffset;load();}});
if(!window.__ORCH_CTRL__||!window.__ORCH_CTRL__.token){showStatic();}
else if(!document.getElementById("panel-jobs").hidden){load();}
})();
'@
}
