# Redraw Running from the existing published process delta, without another poll.
function Get-OrchUsageRunningLiveScript {
return @'
function renderRunningAgents(){
  var host=document.getElementById("running-list");if(!host){return;}
  while(host.firstChild){host.removeChild(host.firstChild);}
  var rows=(DATA.processes||[]).filter(function(p){return !!p.running;});
  var tab=document.getElementById("tab-running");if(tab){var bdg=tab.querySelector(".nav-badge");if(bdg){bdg.textContent=String(rows.length);}else{tab.textContent="Running ("+rows.length+")";}}
  if(!rows.length){host.appendChild(el("div","empty","Nothing running"));return;}
  rows.forEach(function(p){
    var row=el("div","prow running-row");row.setAttribute("data-kind",p.kind||"");
    var body=el("div","t"),title=el("div","title");appendIcons(title,p.icons);title.appendChild(document.createTextNode(p.label||p.title||"(unnamed)"));body.appendChild(title);
    var meta=p.sub||"",extra=[];if(p.area){extra.push("area "+p.area);}if(p.lab){extra.push("lab "+p.lab);}if(p.ownedGlobs!==null&&p.ownedGlobs!==undefined){extra.push(String(p.ownedGlobs)+" globs");}if(extra.length){meta+=(meta?" · ":"")+extra.join(" · ");}
    body.appendChild(el("div","meta",meta));if(p.note){body.appendChild(el("div","meta",p.note));}row.appendChild(body);
    var epoch=el("span","epoch");if(p.running&&p.startEpochMs){epoch.setAttribute("data-start",String(p.startEpochMs));epoch.textContent=clock((Date.now()-p.startEpochMs)/1000);}else if(p.elapsedSeconds!==null&&p.elapsedSeconds!==undefined){epoch.textContent=clock(p.elapsedSeconds);}row.appendChild(epoch);
    var pills=el("div","pills"),status=p.status||"Running",activity=status==="Working (activity)",statusType=activity?"":" "+statusClass(status),icon=activity?"\u2022":statusIcon(status),pill=el("span","status"+statusType);
    pill.appendChild(el("span","ico",icon));pill.appendChild(document.createTextNode(status));pills.appendChild(pill);
    if(p.mailAddress){var mail=el("span","pill mail",String(p.mailWaiting||0)+" waiting");mail.title=String(p.mailUrgent||0)+" urgent";pills.appendChild(mail);}
    if(p.over){pills.appendChild(el("span","pill over "+(p.overRed?"red":"amber"),"Over "+Number(p.overRatio||0).toFixed(1)+"x"));}
    row.appendChild(pills);host.appendChild(row);
  });
}
'@
}
function Get-OrchUsageRunningCss {
return @'
.ico-codex{background-image:var(--provider-codex)}
'@
}
