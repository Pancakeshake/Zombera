# OrchUsagePageChatTopicsScript.ps1 - by-topic sidebar renderer for the Chat tab.
# A second page script so OrchUsagePageChatScript.ps1 stays under 500 lines.
# All data strings become textContent; storage is reached only through ctx.lsGet/ctx.lsSet.
# Windows PowerShell 5.1 only.
function Get-OrchUsageChatTopicsScript {
@'
(function(){
"use strict";
/* Server hooks: #chat-side-switch [data-chat-view], #chat-older-toggle, #chat-related. */
var MODE_KEY="orchChatSidebarMode",COLLAPSE_KEY="orchChatTopicCollapsed";
var DEFAULT_LABELS=["HUD & icons","Inventory & storage","Crafting, farming & trade","Combat & weapons",
  "Characters, garments & UMA","Animation & hands","World gen, roads & terrain","Buildings & base building",
  "Vehicles & riding","NPCs, factions & population","Wildlife","VFX, sound & weather",
  "Saves, loading & performance","Orchestration & tooling","Other"];
var RULE_RES={
  hud:/hud|icon|reticle|crosshair/i,
  inventory:/inventory|storage|chest|container|stack|warehouse/i,
  craft:/craft|farm|trade|shop|merchant|recipe|economy/i,
  combat:/combat|weapon|gun|melee|damage|attack|enemy/i,
  character:/character|garment|clothing|cloth|uma|wardrobe|body|face/i,
  animation:/animat|animation|hand|rig|ik/i,
  world:/world.?gen|road|terrain|biome|map/i,
  building:/building|base.?build|foundation|wall|roof|construction/i,
  vehicle:/vehicle|riding|horse|car|bike|drive/i,
  npc:/npc|faction|population|villager|civilian/i,
  wildlife:/wildlife|animal|creature|hunt|spawn/i,
  vfx:/vfx|sound|audio|weather|particle|rain|storm/i,
  save:/save|load|performance|fps|lag|optimi|memory/i,
  orch:/orch|fleet|tool|sidebar|bridge|deepseek|chat|workspace|prompt/i
};
function text(v){return (v===null||v===undefined)?"":String(v);}
function ruleKey(label){
  var s=text(label).toLowerCase();
  if(/hud|icon/.test(s)){return "hud";}
  if(/inventory|storage/.test(s)){return "inventory";}
  if(/craft|farm|trade/.test(s)){return "craft";}
  if(/combat|weapon/.test(s)){return "combat";}
  if(/character|garment|uma/.test(s)){return "character";}
  if(/animation|hand|rig/.test(s)){return "animation";}
  if(/world|road|terrain/.test(s)){return "world";}
  if(/building|base|wall/.test(s)){return "building";}
  if(/vehicle|ride/.test(s)){return "vehicle";}
  if(/npc|faction/.test(s)){return "npc";}
  if(/wildlife|animal/.test(s)){return "wildlife";}
  if(/vfx|sound|weather/.test(s)){return "vfx";}
  if(/save|load|performance/.test(s)){return "save";}
  if(/orch|fleet|tool|chat/.test(s)){return "orch";}
  return "";
}
function available(chat){
  return !!(chat&&chat.topics&&Array.isArray(chat.topics.topics)&&chat.topics.topics.length>0);
}
function modeNow(ctx){
  return ctx.lsGet(MODE_KEY)==="parent"?"parent":"topic";
}
function markSwitch(mode){
  var sw=document.getElementById("chat-side-switch");
  if(!sw){return;}
  var btns=sw.querySelectorAll("[data-chat-view]");
  for(var i=0;i<btns.length;i++){
    btns[i].setAttribute("aria-pressed",btns[i].getAttribute("data-chat-view")===mode?"true":"false");
  }
}
function olderChecked(){
  var box=document.getElementById("chat-older-toggle");
  return !!(box&&box.checked);
}
function collapseMap(ctx){
  var raw=ctx.lsGet(COLLAPSE_KEY),map=Object.create(null);
  if(raw){
    try{
      var parsed=JSON.parse(raw);
      if(parsed&&typeof parsed==="object"&&!Array.isArray(parsed)){map=parsed;}
    }catch(e){map={};}
  }
  return map;
}
function slugId(label){
  var id=text(label).toLowerCase().replace(/[^a-z0-9]+/g,"-").replace(/^-+|-+$/g,"");
  if(id.length>50){id=id.substring(0,50).replace(/-+$/g,"");}
  return id||"other";
}
function buildIndex(chat,ctx){
  var entries=ctx.arr(chat&&chat.topics?chat.topics.topics:[]),byLabel=Object.create(null),byLabelLower=Object.create(null),byId=Object.create(null);
  entries.forEach(function(e){
    if(!e){return;}
    var id=text(ctx.val(e,"id",""));
    var label=text(ctx.val(e,"label",id));
    if(!label){label=id;}
    if(!label){return;}
    if(!Object.prototype.hasOwnProperty.call(byLabel,label)){byLabel[label]=id;}
    var low=label.toLowerCase();
    if(!Object.prototype.hasOwnProperty.call(byLabelLower,low)){byLabelLower[low]=id;}
    if(id&&!Object.prototype.hasOwnProperty.call(byId,id)){byId[id]=label;}
  });
  return {
    idForLabel:function(label){
      var s=text(label),id="";
      if(Object.prototype.hasOwnProperty.call(byLabel,s)){id=byLabel[s];}
      else if(Object.prototype.hasOwnProperty.call(byLabelLower,s.toLowerCase())){id=byLabelLower[s.toLowerCase()];}
      return id||slugId(s);
    },
    labelOf:function(raw){
      var s=text(raw);
      if(!s){return "";}
      if(Object.prototype.hasOwnProperty.call(byLabel,s)||Object.prototype.hasOwnProperty.call(byLabelLower,s.toLowerCase())){return s;}
      if(Object.prototype.hasOwnProperty.call(byId,s)){return byId[s];}
      return s;
    }
  };
}
function labelsFor(chat,ctx){
  var out=[],seen=Object.create(null);
  function add(v){
    var s=text(v).replace(/^\s+|\s+$/g,"");
    if(s&&!seen[s]){seen[s]=true;out.push(s);}
  }
  ctx.arr(chat&&chat.topics?chat.topics.labels:[]).forEach(add);
  if(!out.length){
    var entries=ctx.arr(chat&&chat.topics?chat.topics.topics:[]);
    entries.forEach(function(e){add(ctx.val(e,"label",ctx.val(e,"id","")));});
  }
  if(!out.length){DEFAULT_LABELS.forEach(add);}
  return out;
}
function ownTopic(chat,name,idx,ctx){
  var assign=chat&&chat.topics?chat.topics.assign:null;
  if(!assign||!Object.prototype.hasOwnProperty.call(assign,name)){return "";}
  var rec=assign[name];
  if(!rec){return "";}
  var raw=text(ctx.val(rec,"topic","")).replace(/^\s+|\s+$/g,"");
  return raw?idx.labelOf(raw):"";
}
function keywordTopic(chat,title,idx,ctx){
  var value=text(title),labels=labelsFor(chat,ctx);
  for(var i=0;i<labels.length;i++){
    var key=ruleKey(labels[i]);
    if(!key){continue;}
    var rule=RULE_RES[key];
    if(rule&&rule.test(value)){return labels[i];}
  }
  return "";
}
function topicFor(chat,m,idx,ctx){
  var own=ownTopic(chat,m.name,idx,ctx);
  if(own){return own;}
  var parent=text(m.parent);
  if(parent&&parent!=="grandplan"&&parent!=="deepseek-fleet"){
    var inherited=ownTopic(chat,parent,idx,ctx);
    if(inherited){return inherited;}
  }
  if(m.name==="grandplan"){return "Orchestration & tooling";}
  return keywordTopic(chat,text(m.title)||text(m.name),idx,ctx)||"Other";
}
function topicGroups(chat,ctx,older){
  var state=ctx.stateRef()||{},groups=Object.create(null),first=[],idx=buildIndex(chat,ctx);
  ctx.allRows().forEach(function(m){
    if(!m||m.name==="deepseek-fleet"||m.name==="grandplan"){return;}
    if(m.isArchived&&!state.archived){return;}
    if(m.isOlder&&!older){return;}
    var label=topicFor(chat,m,idx,ctx);
    if(label.toLowerCase()==="other"){label="Other";}
    if(!Object.prototype.hasOwnProperty.call(groups,label)){groups[label]=[];first.push(label);}
    groups[label].push(m);
  });
  var ordered=[],seen=Object.create(null);
  function add(label){
    if(groups[label]&&!seen[label]){seen[label]=true;ordered.push(label);}
  }
  labelsFor(chat,ctx).forEach(add);
  first.forEach(add);
  ordered=ordered.filter(function(label){return label!=="Other";});
  if(groups.Other){ordered.push("Other");}
  var filter=text((ctx.stateRef()||{}).filter).toLowerCase(),out=[];
  ordered.forEach(function(label){
    var rows=groups[label],labelHit=!filter||label.toLowerCase().indexOf(filter)>=0,keep=[];
    rows.forEach(function(m){
      if(!filter||labelHit||(text(m.title)+" "+text(m.name)).toLowerCase().indexOf(filter)>=0){keep.push(m);}
    });
    if(keep.length){out.push({label:label,rows:keep});}
  });
  return out;
}
function rowNode(m,ctx){
  var node=ctx.rowButton(m);
  var b=node&&node.querySelector?node.querySelector("[data-chat-name]"):null;
  if(!b){return node;}
  var provider=text(m.driver).toLowerCase();
  if(provider!=="deepseek"&&provider!=="qwen"&&provider!=="codex"&&provider!=="antigravity"){provider="claude";}
  var providerLabel=provider==="deepseek"?"DeepSeek":(provider==="qwen"?"Qwen":(provider==="codex"?"Codex":(provider==="antigravity"?"Antigravity":"Claude")));
  var badge=ctx.el("span","chat-provider "+provider,providerLabel);
  badge.title=ctx.driverName(m.driver);
  var mark=b.querySelector(".provider-mark");
  if(mark&&mark.parentNode===b){b.insertBefore(badge,mark.nextSibling);}else{b.insertBefore(badge,b.firstChild);}
  if(m.readOnly===true){b.setAttribute("data-readonly","true");}
  var menu=node.querySelector(".chat-action-menu");
  if(menu){menu.hidden=true;}
  var toggle=node.querySelector(".chat-action-toggle");
  if(toggle){toggle.setAttribute("aria-expanded","false");}
  return node;
}
function renderTopics(host,ctx){
  var chat=ctx.chat,idx=buildIndex(chat,ctx),groups=topicGroups(chat,ctx,olderChecked()),collapsedMap=collapseMap(ctx);
  var st=ctx.stateRef()||{},hasFilter=!!text(st.filter).replace(/^\s+|\s+$/g,""),selName=text(st.name);
  if(!groups.length){host.appendChild(ctx.el("div","chat-empty","No chats match the filter."));return;}
  groups.forEach(function(group){
    var id=idx.idForLabel(group.label),running=0,hasSel=false;
    group.rows.forEach(function(m){
      var s=text(m.stateWord).toLowerCase();if(s==="running"||s==="working"){running++;}
      if(text(m.name)===selName){hasSel=true;}
    });
    var hasPref=Object.prototype.hasOwnProperty.call(collapsedMap,id);
    var collapsed=hasFilter?false:(hasPref?(collapsedMap[id]===true):(running===0&&!hasSel));
    var box=ctx.el("div","chat-topic");
    box.setAttribute("data-chat-topic",id);
    var head=ctx.el("button","chat-topic-head");
    head.type="button";
    head.setAttribute("data-topic-toggle",id);
    head.setAttribute("aria-expanded",collapsed?"false":"true");
    head.appendChild(ctx.el("span","chat-topic-caret",collapsed?"\u25b8":"\u25be"));
    head.appendChild(ctx.el("span","chat-topic-label",group.label));
    head.appendChild(ctx.el("span","chat-topic-count",String(group.rows.length)));
    if(running>0){head.appendChild(ctx.el("span","chat-topic-running","\u25cf "+running+" running"));}
    box.appendChild(head);
    var rows=ctx.el("div","chat-topic-rows");
    if(collapsed){rows.hidden=true;}
    else{group.rows.forEach(function(m){rows.appendChild(rowNode(m,ctx));});}
    box.appendChild(rows);
    host.appendChild(box);
  });
}
function parentVisible(list,filter){
  var visible=Object.create(null),labelHit=!filter||"grand orchestrator".indexOf(filter)>=0;
  list.forEach(function(m){
    var hit=labelHit||(text(m.title)+" "+text(m.name)).toLowerCase().indexOf(filter)>=0;
    if(hit){visible[m.name]=true;}
  });
  return visible;
}
function renderParent(host,ctx){
  var state=ctx.stateRef()||{},older=olderChecked(),list=ctx.allRows();
  var visible=parentVisible(list,text(state.filter).toLowerCase());
  var box=ctx.el("div","chat-group");
  box.setAttribute("data-chat-group","Grand Orchestrator");
  box.appendChild(ctx.el("div","chat-group-title","Grand Orchestrator"));
  var shown=0;
  list.forEach(function(m){
    if(m.name==="grandplan"){return;}
    if(m.isArchived&&!state.archived){return;}
    if(m.isOlder&&!older){return;}
    if(!visible[m.name]){return;}
    if(ctx.hiddenByCollapse(m,list)){return;}
    box.appendChild(ctx.rowButton(m));
    shown++;
    if(ctx.isCollapsed(m.name)){
      var run=ctx.descendantsRunning(m.name,list);
      if(run>0){
        var kid=ctx.el("span","chat-run-kids",run+" running");
        kid.setAttribute("data-run-kids",m.name);
        box.appendChild(kid);
      }
    }
  });
  if(!shown){box.appendChild(ctx.el("div","chat-empty","No chats match the filter."));}
  host.appendChild(box);
}
function render(host,ctx){
  if(!host||!ctx){return;}
  var mode=modeNow(ctx);
  markSwitch(mode);
  host.setAttribute("data-mode",mode);
  ctx.clear(host);
  if(mode==="parent"){renderParent(host,ctx);}else{renderTopics(host,ctx);}
}
function rerender(ctx){
  if(typeof window.__orchChatSidebarRerender==="function"){
    window.__orchChatSidebarRerender();
    return;
  }
  var host=document.getElementById("chat-groups");
  if(host&&ctx){render(host,ctx);}
}
function init(ctx){
  if(!ctx){return;}
  var root=document.documentElement;
  if(root&&root.getAttribute("data-orch-chat-topics-init")==="1"){return;}
  if(root){root.setAttribute("data-orch-chat-topics-init","1");}
  var sw=document.getElementById("chat-side-switch");
  if(sw){
    sw.addEventListener("click",function(ev){
      var t=ev.target;
      if(!t||!t.closest){return;}
      var btn=t.closest("[data-chat-view]");
      if(!btn||!sw.contains(btn)){return;}
      var mode=btn.getAttribute("data-chat-view")==="parent"?"parent":"topic";
      ctx.lsSet(MODE_KEY,mode);
      markSwitch(mode);
      rerender(ctx);
    });
  }
  var older=document.getElementById("chat-older-toggle");
  if(older){older.addEventListener("change",function(){rerender(ctx);});}
  document.addEventListener("click",function(ev){
    var t=ev.target;
    if(!t||!t.closest){return;}
    var head=t.closest("[data-topic-toggle]");
    if(!head){return;}
    var id=head.getAttribute("data-topic-toggle");
    if(id===null){return;}
    var map=collapseMap(ctx);
    var isExpanded=head.getAttribute("aria-expanded")==="true";
    map[id]=isExpanded?true:false;
    ctx.lsSet(COLLAPSE_KEY,JSON.stringify(map));
    rerender(ctx);
  });
}
function header(node,ctx){
  if(!node||!ctx){return;}
  var related=ctx.chat&&ctx.chat.topics?ctx.chat.topics.related:null;
  var name=text((ctx.stateRef()||{}).name),list=(related&&Object.prototype.hasOwnProperty.call(related,name))?ctx.arr(related[name]):[],names=[];
  list.forEach(function(n){n=text(n);if(n){names.push(n);}});
  if(names.length){
    node.textContent="related: "+names.join(", ");
    node.hidden=false;
  }else{
    node.textContent="";
    node.hidden=true;
  }
}
function readOnlyMessage(){
  return "read-only run - no thread to open";
}
window.__ORCH_CHAT_TOPICS__={
  available:available,
  render:render,
  init:init,
  header:header,
  readOnlyMessage:readOnlyMessage
};
})();
'@
}
