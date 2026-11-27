# OrchUsagePageChatAskScript.ps1 - browser ask cards for the Chat IIFE.
# Question, context, options and typed words are untrusted text rendered with textContent only.
function Get-OrchUsageChatAskScript {
@'
var chatAskAnswers={};
function chatAskIndex(msgs){
  chatAskAnswers={};
  arr(msgs).forEach(function(m){
    var a=val(m,"askAnswer",null);
    if(a&&typeof a==="object"&&a.id){chatAskAnswers[String(a.id)]=a;}
  });
}
function chatAskSetDisabled(card,on){
  var controls=card.querySelectorAll("button");
  for(var i=0;i<controls.length;i++){controls[i].disabled=on;}
  var areas=card.querySelectorAll("textarea");
  for(var j=0;j<areas.length;j++){areas[j].disabled=on;}
}
function chatAskResultText(choice,words){
  choice=String(choice||"");words=String(words||"");
  if(choice==="closed"){return "Closed: "+words;}
  return choice&&choice!=="other"?"Chosen: "+choice:"Answered: "+words;
}
function chatAskClearActions(card){
  var kids=Array.prototype.slice.call(card.children);
  for(var i=kids.length-1;i>=0;i--){
    var k=kids[i],c=String(k.className||"");
    if(k.tagName==="BUTTON"||k.tagName==="TEXTAREA"||c==="chat-ask-input"||c==="chat-ask-status"){card.removeChild(k);}
  }
}
function chatAskShowResult(card,answer){
  var id=String(card.getAttribute("data-ask-id")||"");
  if(!id){return;}
  chatAskAnswers[id]=answer;
  chatAskClearActions(card);
  var via=String(val(answer,"via",""));
  card.appendChild(el("div","chat-ask-chosen"+(via==="withdrawn"?" chat-ask-closed":""),
    chatAskResultText(val(answer,"choice",""),val(answer,"words",""))));
}
function chatAskDismiss(card,id,status){
  var b=el("button","chat-ask-dismiss","Dismiss");b.type="button";
  b.addEventListener("click",function(){chatAskPost({action:"chat-ask-close",id:id},card,status);});
  return b;
}
function chatAskPost(payload,card,status){
  if(typeof canAct==="function"&&!canAct()){status.textContent="start orch serve to enable actions";return;}
  chatAskSetDisabled(card,true);
  status.textContent="Saving...";
  postAction(payload,function(j){
    if(j&&j.ok){
      status.textContent="Sent";
      chatAskShowResult(card,{id:(payload&&payload.id)||"",choice:j.choice,words:j.words,via:j.via});
      if(typeof refreshAfterAction==="function"){refreshAfterAction();}
      return;
    }
    status.textContent="Refused: "+String((j&&(j.error||j.note))||"request failed");
    chatAskSetDisabled(card,false);
  },function(e){
    status.textContent="Refused: "+String((e&&e.message)?e.message:e);
    chatAskSetDisabled(card,false);
  });
}
function chatAskWords(card,id,status){
  var area=el("div","chat-ask-input"),words=el("textarea","chat-ask-words");
  words.setAttribute("rows","3");words.setAttribute("placeholder","Type your answer");
  var send=el("button","chat-ask-send","Send");send.type="button";
  send.addEventListener("click",function(){
    var text=String(words.value||"").replace(/^\s+|\s+$/g,"");
    if(!text){status.textContent="Type an answer first.";return;}
    chatAskPost({action:"chat-ask-answer",id:id,words:text},card,status);
  });
  area.appendChild(words);area.appendChild(send);card.appendChild(area);
  return area;
}
function chatAskNode(m){
  var ask=val(m,"ask",null);
  if(!ask||typeof ask!=="object"){return null;}
  var id=String(val(ask,"id",""));
  if(!id){return null;}
  var card=el("div","chat-ask");
  card.setAttribute("data-ask-id",id);
  var question=String(val(ask,"question",""));
  if(question!==String(val(m,"text",""))){card.appendChild(el("strong",null,question));}
  var context=String(val(ask,"context",""));
  if(context){card.appendChild(el("div","chat-ask-context",context));}
  var status=el("div","chat-ask-status");
  var answered=chatAskAnswers[id];
  if(answered){
    var via=String(val(answered,"via",""));
    card.appendChild(el("div","chat-ask-chosen"+(via==="withdrawn"?" chat-ask-closed":""),
      chatAskResultText(val(answered,"choice",""),val(answered,"words",""))));
    return card;
  }
  var options=arr(val(ask,"options",[]));
  if(val(ask,"gated",false)===true){
    card.appendChild(el("div","chat-ask-note","This step needs your typed words - a button can't approve it."));
    if(options.length){card.appendChild(el("div","chat-ask-hint","Options: "+options.join(" | ")));}
    chatAskWords(card,id,status);card.appendChild(chatAskDismiss(card,id,status));card.appendChild(status);
    return card;
  }
  options.forEach(function(option){
    var b=el("button","chat-ask-opt",String(option));b.type="button";
    b.addEventListener("click",function(){chatAskPost({action:"chat-ask-answer",id:id,option:String(option)},card,status);});
    card.appendChild(b);
  });
  var other=el("button","chat-ask-other","Other...");other.type="button";
  var area=null;
  other.addEventListener("click",function(){if(area){return;}other.hidden=true;area=chatAskWords(card,id,status);});
  card.appendChild(other);card.appendChild(chatAskDismiss(card,id,status));card.appendChild(status);
  return card;
}
'@
}

function Get-OrchUsageChatAskCss {
@'
.chat-ask{display:flex;flex-direction:column;gap:6px;margin:8px 0 0;padding:9px 10px;border:1px solid var(--border);border-radius:10px;background:var(--soft)}
.chat-ask strong{font-size:12.5px;line-height:1.35;overflow-wrap:anywhere}
.chat-ask-context,.chat-ask-hint,.chat-ask-note{font-size:10.5px;line-height:1.35;color:var(--muted);overflow-wrap:anywhere}
.chat-ask-opt,.chat-ask-other,.chat-ask-dismiss,.chat-ask-send{align-self:flex-start;border:1px solid var(--border);border-radius:8px;background:var(--card);color:var(--text);font:inherit;font-size:11.5px;padding:4px 10px;cursor:pointer}
.chat-ask-opt:hover,.chat-ask-other:hover,.chat-ask-dismiss:hover,.chat-ask-send:hover{border-color:var(--accent)}
.chat-ask-opt:disabled,.chat-ask-other:disabled,.chat-ask-dismiss:disabled,.chat-ask-send:disabled{opacity:.55;cursor:default}
.chat-ask-words{width:100%;box-sizing:border-box;border:1px solid var(--border);border-radius:8px;background:var(--card);color:var(--text);font:inherit;font-size:12px;padding:6px 8px;resize:vertical}
.chat-ask-input{display:flex;flex-direction:column;gap:6px}
.chat-ask-chosen{font-size:11.5px;font-weight:600;color:var(--green);overflow-wrap:anywhere}
.chat-ask-chosen.chat-ask-closed{font-weight:400;color:var(--muted)}
.chat-ask-status{font-size:10.5px;color:var(--muted);min-height:0}
'@
}
