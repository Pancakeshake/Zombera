# Chat composer preferences, worker selection and image upload/send behavior.
function Get-OrchUsageChatComposerScript {
@'
var COMPOSER_PROFILES=[
  {id:"gpt62-astra-medium",label:"GPT-6.2 Astra Medium",provider:"luna"},
  {id:"deepseek-flash",label:"DeepSeek Flash",provider:"deepseek"},
  {id:"claude55-opus-high",label:"Claude 5.5 Opus High",provider:"claude"},
  {id:"gpt62-astra-high",label:"GPT-6.2 Astra High",provider:"gpt"},
  {id:"antigravity-neon-xhigh",label:"Antigravity Neon XHigh",provider:"antigravity"},
  {id:"antigravity-hydrogen-high",label:"Antigravity Hydrogen High",provider:"antigravity"},
  {id:"antigravity-flash-medium",label:"Antigravity Flash Medium",provider:"antigravity"}
];
var COMPOSER_WORKERS=[{id:"local",label:"Local"},{id:"luna",label:"Luna (Astra medium)"},{id:"sol",label:"Sol (Astra high)"},{id:"deepseek",label:"DeepSeek"},{id:"antigravity",label:"Antigravity"}];
var COMPOSER_MAX_FILES=4,COMPOSER_MAX_BYTES=4*1024*1024;
var COMPOSER_MIMES={"image/png":true,"image/jpeg":true,"image/webp":true,"image/gif":true};
var composerItems=[],composerSending=false,composerInitialized=false,composerRouteResult=null,optimisticMessages=Object.create(null);
var cleanJobSequence=0,cleanDraftId="",cleanDraftText="",cleanOriginalText="",cleanUsingDraft=false,cleanBusy=false,cleanTimeoutTimer=null;
var PROFILE_KEY="orchChatProfile",WORKERS_KEY="orchChatWorkers",AUTO_KEY="orchChatWorkerAuto";
function composerStatus(text,stateName){var node=q("chat-composer-status");if(node){node.textContent=String(text||"");if(stateName){node.setAttribute("data-state",stateName);}else{node.removeAttribute("data-state");}}}
function newClientSendId(){if(window.crypto&&window.crypto.randomUUID){try{return window.crypto.randomUUID();}catch(e){}}
  return "xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx".replace(/[xy]/g,function(c){var r=Math.random()*16|0;return (c==="x"?r:(r&3|8)).toString(16);});}
function localPreviewMedia(items){return items.map(function(item){var url="";try{url=URL.createObjectURL(item.file);}catch(e){url=item.preview;}
  return {localPreviewUrl:url,alt:String(item.file.name||"image preview"),caption:String(item.file.name||"")};});}
function releaseLocalPreviewMedia(row){arr(row&&row.media).forEach(function(item){var url=String(val(item,"localPreviewUrl",""));if(url.indexOf("blob:")===0){try{URL.revokeObjectURL(url);}catch(e){}}});}
function mergeOptimisticMessages(name,msgs){
  var merged=arr(msgs).slice(),serverIds=Object.create(null),serverKeys=Object.create(null);
  merged.forEach(function(m){if(val(m,"kind","")==="local-pending"||String(val(m,"from","")).toLowerCase()!=="user"){return;}var key=String(val(m,"clientSendId","")),id=String(val(m,"id",""));if(key){serverKeys[key]=true;}if(id){serverIds[id]=true;}});
  Object.keys(optimisticMessages).forEach(function(key){var row=optimisticMessages[key];if(row.name!==name){return;}
    if(serverKeys[key]||(row.serverId&&serverIds[row.serverId])){releaseLocalPreviewMedia(row);delete optimisticMessages[key];return;}
    if(!merged.some(function(m){return val(m,"kind","")==="local-pending"&&String(val(m,"clientSendId",""))===key;})){merged.push(row);}
  });
  return merged;
}
function renderOptimisticThread(name){renderMessages(mergeOptimisticMessages(name,mergeProgress(name,chat.threads&&chat.threads[name])),false);}
function appendLocalMessageControls(host,message){
  if(val(message,"kind","")!=="local-pending"){return;}
  if(message.status==="checking"){var check=el("button","chat-send-check","Check send");check.type="button";check.addEventListener("click",function(){checkOptimisticSend(message);});host.appendChild(check);}
  if(message.status==="failed"&&!message.serverId){var dismiss=el("button","chat-send-dismiss","Dismiss");dismiss.type="button";dismiss.addEventListener("click",function(){releaseLocalPreviewMedia(message);delete optimisticMessages[message.clientSendId];refreshOptimisticMessage(message);});host.appendChild(dismiss);}
}
function refreshOptimisticMessage(message){renderOptimisticThread(message.name);}
function updateOptimisticFromProgress(update){
  var key=String(val(update,"clientSendId","")),message=optimisticMessages[key];if(!message){return;}
  var status=String(val(update,"status","")).toLowerCase(),mapped="";
  if(status==="queued"||status==="sent"){mapped="queued";}else if(status==="started"||status==="running"||status==="working"||status==="active"){mapped="working";}
  else if(status==="waiting"){mapped="waiting";}else if(status==="needs-you"||status==="needs_you"){mapped="needs-you";}
  else if(status==="failed"){mapped="failed";}else if(status==="finished"||status==="completed"){mapped="finished";}
  else if(status==="quiet"){mapped="quiet";}else if(status==="unverified"){mapped="unverified";}
  if(mapped){message.status=mapped;message.retryable=mapped==="failed"&&!!message.serverId;refreshOptimisticMessage(message);}
}
function retryProgressJob(update,button){
  if(!update||update.retryEligible!==true||!update.messageId||update.retrying){return;}
  update.retrying=true;var requestId=update.retryClientSendId||newClientSendId();update.retryClientSendId=requestId;
  button.disabled=true;button.textContent="Retrying…";
  postAction({action:"retry",kind:"chat-job",name:String(update.name||update.sourceChat||""),messageId:String(update.messageId),clientSendId:requestId},
    function(result){update.retrying=false;if(result&&result.ok===true){update.retryEligible=false;button.textContent="Queued";}else{button.disabled=false;button.textContent="Retry failed";button.title=String(val(result,"error","Retry was refused."));}},
    function(){update.retrying=false;button.disabled=false;button.textContent="Check retry";button.title="Retry status is uncertain; clicking again uses the same request ID.";});
}
function composerCatalog(){var orch=val(chat,"orchestrator",null),list=arr(val(orch,"profiles",[]));return list.length?list:COMPOSER_PROFILES;}
function composerProfileById(id){var list=composerCatalog();for(var i=0;i<list.length;i++){if(String(val(list[i],"id",""))===id){return list[i];}}return null;}
function composerWorkers(){var out=[];var boxes=document.querySelectorAll('input[name="chat-worker"]');for(var i=0;i<boxes.length;i++){if(boxes[i].checked){out.push(String(boxes[i].value));}}return out;}
function composerSelectedProfile(){var select=q("chat-profile");return select?String(select.value||""):"";}
function profileLabel(id){
  for(var i=0;i<COMPOSER_PROFILES.length;i++){if(COMPOSER_PROFILES[i].id===id){return COMPOSER_PROFILES[i].label;}}
  var p=composerProfileById(id);return p?String(val(p,"label",id)):id;
}
function syncProfileOptions(){
  var select=q("chat-profile");if(!select){return;}
  var saved=lsGet(PROFILE_KEY),current=composerSelectedProfile(),serverValue=String(val(val(chat,"orchestrator",null),"selectedProfile",""));
  var wanted=(current&&composerProfileById(current))?current:((saved&&composerProfileById(saved))?saved:(serverValue||"gpt62-astra-medium"));
  clear(select);
  composerCatalog().forEach(function(p){
    var id=String(val(p,"id",""));if(!id){return;}
    var option=el("option",null,profileLabel(id));option.value=id;
    var available=val(p,"available",true)!==false;option.disabled=!available;
    if(!available){option.textContent+=" · unavailable";}
    if(p.reason){option.title=String(p.reason);}
    option.setAttribute("data-profile-id",id);select.appendChild(option);
  });
  var selected=composerProfileById(wanted);
  if(!selected){
    var fallback=composerProfileById("gpt62-astra-medium");
    if(fallback&&val(fallback,"available",true)!==false){wanted="gpt62-astra-medium";}
    else{wanted="";composerCatalog().some(function(p){if(val(p,"available",true)!==false){wanted=String(p.id);return true;}return false;});}
  }
  select.value=wanted;
  if(wanted){lsSet(PROFILE_KEY,wanted);}
}
function syncWorkers(){
  var orch=val(chat,"orchestrator",null),boxes=document.querySelectorAll('input[name="chat-worker"]');
  if(!composerInitialized){
    var savedWorkers=null;try{savedWorkers=JSON.parse(lsGet(WORKERS_KEY)||"null");}catch(e){savedWorkers=null;}
    var initial=Array.isArray(savedWorkers)?savedWorkers:arr(val(orch,"workers",COMPOSER_WORKERS.map(function(x){return x.id;})));
    boxes.forEach(function(box){box.checked=initial.indexOf(String(box.value))>=0;});
    var auto=q("chat-worker-auto"),savedAuto=lsGet(AUTO_KEY);
    if(auto){auto.checked=savedAuto===null?val(orch,"workerAuto",true)!==false:savedAuto==="1";}
  }
  var autoBox=q("chat-worker-auto");
  if(autoBox){lsSet(AUTO_KEY,autoBox.checked?"1":"0");}
  lsSet(WORKERS_KEY,JSON.stringify(composerWorkers()));
  composerInitialized=true;
}
function composerRoutingNotice(){
  var route=composerRouteResult||val(val(chat,"orchestrator",null),"usageRouting",null),node=q("chat-routing-notice");if(!node){return;}
  var requested=String(val(route,"requestedProfile",val(route,"requestedProfileId","")));
  var effective=String(val(route,"effectiveProfile",val(route,"effectiveProfileId","")));
  var reason=String(val(route,"routingReason",val(route,"reason","")));
  if(requested&&effective&&(requested!==effective||reason)){
    node.textContent="Requested "+profileLabel(requested)+"; using "+profileLabel(effective)+(reason?" · "+reason:"");node.hidden=false;
  }
  else if(reason&&route&&val(route,"showNotice",false)===true){node.textContent=reason;node.hidden=false;}
  else{node.textContent="";node.hidden=true;}
}
function showComposerRouting(result){
  if(!result){return;}
  var requested=String(val(result,"requestedProfile",val(result,"requestedProfileId","")));
  var effective=String(val(result,"effectiveProfile",val(result,"effectiveProfileId","")));
  if(requested||effective){composerRouteResult=result;composerRoutingNotice();}
}
function composerProfileSupportsImages(){var p=composerProfileById(composerSelectedProfile());return !p||val(p,"imageSupport",true)!==false;}
function syncComposer(){syncProfileOptions();syncWorkers();composerRoutingNotice();updateComposerControls();}
function cleanPreviewNode(){return q("chat-clean-preview");}
function clearCleanTimeout(){if(cleanTimeoutTimer!==null){clearTimeout(cleanTimeoutTimer);cleanTimeoutTimer=null;}}
function invalidateCleanPreview(){clearCleanTimeout();cleanJobSequence++;cleanDraftId="";cleanDraftText="";cleanOriginalText="";cleanUsingDraft=false;cleanBusy=false;
  var preview=cleanPreviewNode(),draft=q("chat-clean-draft");if(preview){preview.hidden=true;}if(draft){draft.textContent="";}updateCleanControls();}
function updateCleanControls(){
  var button=q("chat-clean"),preview=cleanPreviewNode(),original=q("chat-clean-original"),use=q("chat-clean-use");
  var input=q("chat-input"),text=input?String(input.value||""):"",hasText=text.replace(/^\s+|\s+$/g,"").length>0;
  if(button){button.disabled=!serverMode()||!canAct()||!hasText||composerSending||cleanBusy;button.textContent=cleanBusy?"Cleaning…":"Clean prompt";}
  if(preview){preview.hidden=!cleanDraftId;}
  if(original){original.disabled=composerSending;}
  if(use){use.disabled=composerSending||!cleanDraftId;use.textContent=cleanUsingDraft?"Draft selected":"Use draft";}
}
function cleanPrompt(){
  var input=q("chat-input"),original=input?String(input.value||""):"";
  if(!serverMode()||!canAct()){composerStatus("Start the chat server to clean a prompt.","error");return;}
  if(!original.replace(/^\s+|\s+$/g,"")){composerStatus(composerItems.length?"Add text before cleaning; image-only prompts cannot be cleaned.":"Type a prompt before cleaning.","error");return;}
  invalidateCleanPreview();cleanOriginalText=original;cleanBusy=true;var sequence=cleanJobSequence;composerStatus("Preparing a preview…");updateCleanControls();
  cleanTimeoutTimer=setTimeout(function(){if(sequence===cleanJobSequence){cleanTimeoutTimer=null;cleanJobSequence++;cleanBusy=false;composerStatus("Prompt preview timed out. Your original is unchanged; you can still send it.","error");updateCleanControls();}},15000);
  fetch("/api/prompt-clean",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":token()},body:JSON.stringify({text:original})})
    .then(function(r){return r.json().then(function(j){if(!r.ok||!j||j.ok!==true||!/^[a-f0-9]{32}$/.test(String(j.jobId||""))){throw new Error(String(val(j,"error","Could not start prompt cleanup.")));}return String(j.jobId);});})
    .then(function(jobId){return pollCleanJob(jobId,sequence,0);})
    .catch(function(error){if(sequence!==cleanJobSequence){return;}clearCleanTimeout();cleanBusy=false;composerStatus(String(error&&error.message||"Prompt cleanup failed. Your original is unchanged."),"error");updateCleanControls();});
}
function pollCleanJob(jobId,sequence,attempt){
  if(sequence!==cleanJobSequence){return Promise.resolve();}
  if(attempt>=50){if(sequence===cleanJobSequence){clearCleanTimeout();cleanBusy=false;composerStatus("Prompt preview timed out. Your original is unchanged; you can still send it.","error");updateCleanControls();}return Promise.resolve();}
  return fetch("/api/prompt-clean?id="+encodeURIComponent(jobId),{headers:{"X-Orch-Token":token()}}).then(function(r){return r.json().then(function(j){
    if(sequence!==cleanJobSequence){return;}
    if(!r.ok||!j){throw new Error("Prompt preview request failed.");}
    if(j.status==="pending"){return new Promise(function(resolve){setTimeout(resolve,300);}).then(function(){return pollCleanJob(jobId,sequence,attempt+1);});}
    if(j.status==="failed"){throw new Error(String(val(j,"error","Prompt cleanup failed. Your original is unchanged.")));}
    if(j.status!=="ready"||String(j.draftId||"")!==jobId||typeof j.draft!=="string"){throw new Error("Prompt cleanup returned an invalid preview.");}
    if(!inputStillMatchesCleanOriginal()){return;}
    clearCleanTimeout();cleanDraftId=String(j.draftId);cleanDraftText=j.draft;cleanBusy=false;cleanUsingDraft=false;
    var preview=cleanPreviewNode(),draft=q("chat-clean-draft");if(draft){draft.textContent=cleanDraftText;}if(preview){preview.hidden=false;}
    composerStatus("Review the suggestion; nothing was sent.","success");updateCleanControls();
  });}).catch(function(error){if(sequence!==cleanJobSequence){return;}clearCleanTimeout();cleanBusy=false;composerStatus(String(error&&error.message||"Prompt preview failed. Your original is unchanged."),"error");updateCleanControls();});
}
function inputStillMatchesCleanOriginal(){var input=q("chat-input");return input&&String(input.value||"")===cleanOriginalText;}
function useCleanDraft(){if(!cleanDraftId||!inputStillMatchesCleanOriginal()){return;}cleanUsingDraft=true;composerStatus("Draft selected for the next send. The message box and send text remain original-authoritative.","success");updateCleanControls();}
function updateComposerControls(){
  var attach=q("chat-attach"),input=q("chat-file-input"),sendBtn=q("chat-send"),count=q("chat-attachment-count");
  var available=serverMode()&&canAct();
  if(attach){attach.disabled=!available||!composerProfileSupportsImages();}
  if(input){input.disabled=!available||!composerProfileSupportsImages();}
  if(count){count.textContent=composerItems.length+" / "+COMPOSER_MAX_FILES+" images";}
  var workers=composerWorkers(),profile=composerProfileById(composerSelectedProfile()),hasUploadError=composerItems.some(function(x){return x.state==="error";});
  var busy=composerSending||composerItems.some(function(x){return x.state==="uploading";});
  var blocked=busy||hasUploadError||(serverMode()&&(!available||!profile||val(profile,"available",true)===false||workers.length===0))||
    (composerItems.length>0&&!composerProfileSupportsImages());
  if(sendBtn){sendBtn.disabled=blocked;}
  if(composerItems.length>0&&!composerProfileSupportsImages()){composerStatus("This model does not accept images. Choose another model or remove the images.","error");}
  else if(workers.length===0){composerStatus("Choose at least one worker to continue.","error");}
  else if(profile&&val(profile,"available",true)===false){composerStatus(String(val(profile,"reason","This model is unavailable right now.")),"error");}
  else if(!serverMode()){composerStatus("Start the chat server to attach images.");}
  updateCleanControls();
}
function renderComposerAttachments(){
  var host=q("chat-attachments");if(!host){return;}clear(host);
  composerItems.forEach(function(item,index){
    var card=el("div","chat-attachment"),img=el("img"),info=el("div","chat-attachment-name"),remove=el("button","chat-attachment-remove","Remove");
    img.src=item.preview;img.alt=item.file.name||"Image preview";info.textContent=item.file.name||"Image";
    var status=el("span","chat-attachment-state",item.state==="ready"?"Ready":(item.state==="uploading"?"Uploading…":(item.state==="error"?item.error:"Waiting")));
    info.appendChild(status);remove.type="button";remove.setAttribute("aria-label","Remove "+(item.file.name||"image"));
    remove.disabled=composerSending;remove.addEventListener("click",function(){removeComposerItem(index);});
    card.appendChild(img);card.appendChild(info);
    if(item.state==="error"){
      var retry=el("button","chat-attachment-retry","Retry");retry.type="button";retry.disabled=composerSending;
      retry.setAttribute("aria-label","Retry upload for "+(item.file.name||"image"));retry.addEventListener("click",function(){uploadComposerItem(item);});card.appendChild(retry);
    }
    card.appendChild(remove);host.appendChild(card);
  });
  updateComposerControls();
}
function removeComposerItem(index){var item=composerItems[index];if(!item){return;}if(item.preview){try{URL.revokeObjectURL(item.preview);}catch(e){}}
  composerItems.splice(index,1);renderComposerAttachments();composerStatus("");}
function clearComposerItems(items){var removeItems=items?items.slice():composerItems.slice();
  removeItems.forEach(function(item){if(item.preview){try{URL.revokeObjectURL(item.preview);}catch(e){}}});
  composerItems=composerItems.filter(function(item){return removeItems.indexOf(item)<0;});renderComposerAttachments();}
function addComposerFiles(files){
  var added=0;
  Array.prototype.forEach.call(files||[],function(file){
    if(composerItems.length>=COMPOSER_MAX_FILES){composerStatus("You can attach up to four images.","error");return;}
    var mime=String(file.type||"").toLowerCase();
    if(!COMPOSER_MIMES[mime]){composerStatus("Choose PNG, JPEG, WebP or GIF images only.","error");return;}
    if(Number(file.size)>COMPOSER_MAX_BYTES){composerStatus("Each image must be 4 MiB or smaller.","error");return;}
    var preview="";try{preview=URL.createObjectURL(file);}catch(e){}
    if(!preview){composerStatus("Could not preview this image.","error");return;}
    var item={file:file,preview:preview,state:"waiting",media:null,error:""};composerItems.push(item);added++;uploadComposerItem(item);
  });
  renderComposerAttachments();return added;
}
function fileToBase64(file){return new Promise(function(resolve,reject){
  if(typeof FileReader==="undefined"){reject(new Error("Image upload is not supported in this page."));return;}
  var reader=new FileReader();reader.onload=function(){var data=String(reader.result||"").split(",");if(data.length<2){reject(new Error("Could not read image data."));return;}resolve(data[1]);};
  reader.onerror=function(){reject(new Error("Could not read image data."));};reader.readAsDataURL(file);
});}
function uploadComposerItem(item){
  if(item.state==="uploading"||item.state==="ready"){return item.promise||Promise.resolve(item);}
  if(!canAct()){item.state="error";item.error="Start the chat server to upload.";renderComposerAttachments();return Promise.resolve(item);}
  item.state="uploading";item.error="";renderComposerAttachments();
  item.promise=fileToBase64(item.file).then(function(data){
    return fetch("/api/chat-media",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":token()},
      body:JSON.stringify({name:item.file.name,mime:item.file.type,data:data})});
  }).then(function(response){return response.json().then(function(body){if(!response.ok||!body||body.ok!==true){throw new Error(String(val(body,"error","Image upload failed.")));}return body.media;});})
    .then(function(media){if(!media||!/^[a-f0-9]{64}$/i.test(String(media.id||""))){throw new Error("Upload returned invalid image details.");}
      item.media=media;item.state="ready";item.error="";renderComposerAttachments();return item;})
    .catch(function(error){item.state="error";item.error=String(error&&error.message||"Image upload failed.");composerStatus(item.error,"error");renderComposerAttachments();return item;});
  return item.promise;
}
function uploadComposerItems(items){var selected=items||composerItems;return selected.reduce(function(p,item){return p.then(function(){return uploadComposerItem(item);});},Promise.resolve()).then(function(){return selected.every(function(item){return item.state==="ready"&&item.media&&item.media.id;});});}
function composerPayload(text,sendOriginal,items,clientSendId){var payload={action:"chat-send",name:state.name,profileId:composerSelectedProfile(),workerAuto:!!(q("chat-worker-auto")&&q("chat-worker-auto").checked),
  workers:composerWorkers(),attachmentIds:(items||composerItems).map(function(x){return String(x.media.id);}),text:text,clientSendId:clientSendId};
  if(!sendOriginal&&cleanUsingDraft&&cleanDraftId&&inputStillMatchesCleanOriginal()){payload.promptDraftId=cleanDraftId;}return payload;}
function updateLocalReceipt(message,result){
  if(result&&result.clientSendId&&String(result.clientSendId)!==message.clientSendId){message.status="checking";return;}
  if(result&&result.id){message.serverId=String(result.id);message.id=String(result.id);}
  if(result&&result.ok===true&&String(val(result,"status","")).toLowerCase()==="checking"){message.status="checking";message.retryable=false;}
  else if(result&&result.ok===true){message.status="queued";message.retryable=false;}
  else if(result&&result.status==="failed"&&message.serverId){message.status="failed";message.retryable=true;}
  else{message.status="failed";message.retryable=false;}
  refreshOptimisticMessage(message);
}
function checkOptimisticSend(message){
  if(!message||!message.payload||message.retrying){return;}message.retrying=true;message.status="checking";refreshOptimisticMessage(message);
  postAction(message.payload,function(result){message.retrying=false;updateLocalReceipt(message,result);if(result&&result.ok){loadThread(message.name);}},
    function(){message.retrying=false;message.status="checking";refreshOptimisticMessage(message);});
}
function retryOptimisticSend(message){
  if(!message||!message.serverId||!message.retryable||message.retrying){return;}
  message.retrying=true;message.status="sending";refreshOptimisticMessage(message);
  postAction({action:"retry",kind:"chat-job",name:message.name,messageId:message.serverId,clientSendId:message.clientSendId},
    function(result){message.retrying=false;if(result&&result.ok===true){message.status="queued";message.retryable=false;loadThread(message.name);}else{message.status=result&&result.status==="failed"?"failed":"checking";message.retryable=message.status==="failed";}refreshOptimisticMessage(message);},
    function(){message.retrying=false;message.status="checking";refreshOptimisticMessage(message);});
}
function sameUncertainPayload(message,text,sendOriginal){
  if(!message.payload||message.payload.text!==text||message.payload.name!==state.name){return false;}
  var next=composerPayload(text,sendOriginal,composerItems,""),prior=Object.assign({},message.payload);delete next.clientSendId;delete prior.clientSendId;
  return JSON.stringify(next)===JSON.stringify(prior);
}
function sendComposer(sendOriginal){
  var input=q("chat-input"),text=input?String(input.value||""):"",hasText=text.replace(/^\s+|\s+$/g,"").length>0;
  if(!serverMode()){
    if(composerItems.length){composerStatus("Start the chat server to send images.","error");return;}
    if(!hasText){note("type a message first");if(input&&input.focus){input.focus();}return;}
    var command="orch chat "+state.name+" -Text \""+text.replace(/"/g,"\\\"")+"\"";
    copyText(command,function(ok){note(ok?"copied the chat command":"copy failed");});return;
  }
  if(!canAct()){note("start orch serve to enable actions");return;}
  if(!hasText&&!composerItems.length){composerStatus("Type a message or attach an image.","error");return;}
  if(!composerSelectedProfile()){composerStatus("Choose an available orchestrator model.","error");return;}
  if(!composerProfileById(composerSelectedProfile())||val(composerProfileById(composerSelectedProfile()),"available",true)===false){
    composerStatus(String(val(composerProfileById(composerSelectedProfile()),"reason","This model is unavailable right now.")),"error");return;
  }
  if(!composerWorkers().length){composerStatus("Choose at least one worker to continue.","error");return;}
  if(composerItems.length&&!composerProfileSupportsImages()){composerStatus("This model does not accept images.","error");return;}
  if(composerSending){return;}
  var uncertain=Object.keys(optimisticMessages).map(function(key){return optimisticMessages[key];}).find(function(item){
    return item.name===state.name&&item.status==="checking"&&sameUncertainPayload(item,text,!!sendOriginal);
  });
  if(uncertain){checkOptimisticSend(uncertain);return;}
  var sendItems=composerItems.slice(),clientSendId=newClientSendId();
  var localMessage={id:"local:"+clientSendId,clientSendId:clientSendId,name:state.name,from:"user",text:text,utc:new Date().toISOString(),
    kind:"local-pending",status:"sending",derived:true,canAuthorize:false,media:localPreviewMedia(sendItems),serverId:"",payload:null,retryable:false};
  optimisticMessages[clientSendId]=localMessage;renderOptimisticThread(state.name);
  composerSending=true;updateComposerControls();
  uploadComposerItems(sendItems).then(function(ready){
    if(!ready){composerSending=false;localMessage.status="failed";refreshOptimisticMessage(localMessage);updateComposerControls();return;}
    var uploadedMedia=sendItems.map(function(item){return item.media;});releaseLocalPreviewMedia(localMessage);localMessage.media=uploadedMedia;
    var payload=composerPayload(text,!!sendOriginal,sendItems,clientSendId);localMessage.payload=payload;refreshOptimisticMessage(localMessage);
    postAction(payload,function(result){
      composerSending=false;
      showComposerRouting(result);
      updateLocalReceipt(localMessage,result);
      if(result&&result.ok===true&&String(val(result,"status","")).toLowerCase()!=="checking"){if(input&&String(input.value||"")===text){input.value="";invalidateCleanPreview();}clearComposerItems(sendItems);composerStatus("Message queued.","success");}
      else if(result&&result.ok===true){composerStatus("Send is still checking. Your draft and images are preserved.","error");}
      else{composerStatus(String(val(result,"error",val(result,"note","Message was not sent. Your draft is still here."))),"error");}
      updateComposerControls();if(result&&result.ok){loadThread(state.name);setTimeout(function(){if(serverMode()){poll();}},700);}
    },function(error){composerSending=false;localMessage.status="checking";refreshOptimisticMessage(localMessage);composerStatus(String(error&&error.message||"Send status is uncertain. Check the thread before retrying."),"error");updateComposerControls();});
  });
}
function initComposer(){
  syncComposer();
  var profile=q("chat-profile"),auto=q("chat-worker-auto"),attach=q("chat-attach"),fileInput=q("chat-file-input"),input=q("chat-input");
  var clean=q("chat-clean"),use=q("chat-clean-use"),original=q("chat-clean-original"),cancel=q("chat-clean-cancel");
  if(clean){clean.addEventListener("click",cleanPrompt);}
  if(use){use.addEventListener("click",useCleanDraft);}
  if(original){original.addEventListener("click",function(){sendComposer(true);});}
  if(cancel){cancel.addEventListener("click",function(){invalidateCleanPreview();composerStatus("Preview canceled. Your original is unchanged.");});}
  if(profile){profile.addEventListener("change",function(){lsSet(PROFILE_KEY,profile.value);composerRouteResult=null;composerRoutingNotice();composerStatus("");updateComposerControls();});}
  if(auto){auto.addEventListener("change",function(){syncWorkers();composerStatus(auto.checked?"Auto chooses from the checked worker pool.":"Only checked workers are available.");});}
  document.querySelectorAll('input[name="chat-worker"]').forEach(function(box){box.addEventListener("change",function(){
    var checked=composerWorkers();if(!checked.length){box.checked=true;composerStatus("Choose at least one worker to continue.","error");}
    else{lsSet(WORKERS_KEY,JSON.stringify(checked));composerStatus("");}updateComposerControls();
  });});
  if(attach&&fileInput){attach.addEventListener("click",function(){if(!attach.disabled){fileInput.click();}});fileInput.addEventListener("change",function(){addComposerFiles(fileInput.files);fileInput.value="";});}
  if(input){input.addEventListener("input",function(){if(cleanBusy||cleanDraftId||cleanUsingDraft){invalidateCleanPreview();composerStatus("Message edited; the old preview was discarded.");}updateComposerControls();});input.addEventListener("paste",function(event){var files=[];var items=event.clipboardData&&event.clipboardData.items||[];
    for(var i=0;i<items.length;i++){if(items[i].kind==="file"){var file=items[i].getAsFile();if(file){files.push(file);}}}
    if(files.length){event.preventDefault();addComposerFiles(files);}});}
}
function send(){sendComposer();}
function chatDraftGet(){var input=q("chat-input");return {thread:String(state.name||""),text:input?String(input.value||""):"",attachments:composerItems.map(function(item){return String(item.file&&item.file.name||"");})};}
function chatDraftSet(draft){draft=draft||{};if(draft.thread&&rowByName(String(draft.thread))){selectThread(String(draft.thread),false);}var input=q("chat-input");if(input&&!String(input.value||"")&&typeof draft.text==="string"){input.value=draft.text;}}
window.__ORCH_CHAT_DRAFT__={get:chatDraftGet,set:chatDraftSet};
'@
}
