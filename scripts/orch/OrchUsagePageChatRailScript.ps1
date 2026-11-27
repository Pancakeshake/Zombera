# OrchUsagePageChatRailScript.ps1 - client updater for the seven top-bar chips.
# Inserted inside the Chat IIFE so the existing closure helpers are in scope.
function Get-OrchUsageChatTopChipsScript {
@'
function topChipSet(host,id,value,title,level){
  var chip=host.querySelector('[data-op="'+id+'"]');if(!chip){return;}
  var v=chip.querySelector(".top-chip-value");if(v){v.textContent=value;if(title){v.title=title;}else{v.removeAttribute("title");}}
  if(level){chip.setAttribute("data-quota-level",level);}else{chip.removeAttribute("data-quota-level");}
  chip.title=v?v.textContent:"";
}
function renderTopChips(){
  var host=q("orch-top-chips");if(!host){return;}
  var ops=val(val(chat,"orch",null),"ops",null);
  if(!ops){
    ["unity","unity-next","blender","ollama","balance","weekly-codex","weekly-claude","antigravity"].forEach(function(id){topChipSet(host,id,"unknown","","");});
    return;
  }
  var unity=val(ops,"unity",null),holder=val(unity,"holder",null),next=val(unity,"next",null);
  var slot="free";
  if(holder){slot="held by "+String(val(holder,"owner","?"));var kind=String(val(holder,"kind",""));if(kind){slot+=" \u00b7 "+kind;}}
  topChipSet(host,"unity",slot,"","");
  var nextText="none";
  if(next){nextText=String(val(next,"owner","?"));var nk=String(val(next,"kind",""));if(nk){nextText+=" \u00b7 "+nk;}}
  topChipSet(host,"unity-next",nextText,"","");
  topChipSet(host,"blender",String(val(val(ops,"blender",null),"count",0))+" running (activity)","","");
  var oll=val(ops,"ollama",null),ollText=String(val(oll,"value","unknown")),ollTitle=String(val(oll,"title",""));
  if(!ollText){ollText="unknown";}
  if(val(oll,"stale",false)===true){ollText+=" \u00b7 stale";}
  topChipSet(host,"ollama",ollText,ollTitle,"");
  var bal=val(ops,"balance",null),paid=val(bal,"toppedUp",null),cur=String(val(bal,"currency",""));
  var money=(paid===null||typeof paid==="undefined")?"unknown":("$"+Number(paid).toFixed(2)+(cur?" "+cur:""));
  if(val(bal,"stale",false)===true){money+=" \u00b7 stale";}
  topChipSet(host,"balance",money,"","");
  var weekly=val(ops,"weekly",null);
  ["codex","claude"].forEach(function(p){
    var w=val(weekly,p,null),label="unknown",qLevel="";
    if(w&&val(w,"available",false)===true&&val(w,"leftPercent",null)!==null){
      var pct=Number(val(w,"leftPercent",0));
      label=pct.toFixed(1).replace(/\.0$/,"")+"% left";
      if(String(val(w,"freshness",""))==="manual"){label+=" (manual)";}
      else if(val(w,"stale",false)===true){label+=" (stale)";}
      qLevel=pct<10?"crit":(pct<20?"warn":"ok");
    }
    var title=p+" weekly window \u00b7 source="+String(val(w,"source","unknown"))+" asOf="+String(val(w,"asOfUtc","unknown"))+" window="+String(val(w,"windowSlot",""));
    topChipSet(host,"weekly-"+p,label,title,qLevel);
  });
  var agy=val(ops,"antigravity",null),agyVal=String(val(agy,"value","unknown")),agyTitle=String(val(agy,"title","Antigravity local telemetry")),agyLvl=String(val(agy,"quotaLevel",""));
  if(!agyVal){agyVal="unknown";}
  topChipSet(host,"antigravity",agyVal,agyTitle,agyLvl);
  if(window.__orchNavSyncSystems){window.__orchNavSyncSystems();}
}
window.__orchRefreshTopChips=renderTopChips;
'@
}
