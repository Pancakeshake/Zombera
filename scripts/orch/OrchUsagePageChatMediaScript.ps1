# OrchUsagePageChatMediaScript.ps1 - browser redraw for chat media, inside the Chat IIFE.
# Static pages never emit /media URLs; placeholders stay honest.
function Get-OrchUsageChatMediaScript {
@'
function chatMediaGenText(ms){
  var s=String(Math.floor(ms)),out="";
  for(var i=0;i<s.length;i++){if(i>0&&(s.length-i)%3===0){out+=",";}out+=s.charAt(i);}
  return "generated in "+out+" ms";
}
function chatMediaNode(m){
  var list=arr(val(m,"media",[]));
  if(!list.length){return null;}
  var wrap=el("div","chat-media-list");
  list.forEach(function(x){
    if(!x){return;}
    var localUrl=String(val(x,"localPreviewUrl",""));
    if(String(val(m,"kind",""))==="local-pending"&&/^blob:[^\s]*$/.test(localUrl)){
      var localFig=el("figure","chat-media chat-media-local"),localImg=el("img");
      localImg.src=localUrl;localImg.alt=String(val(x,"alt","image preview"));localFig.appendChild(localImg);
      var localCaption=String(val(x,"caption",""));if(localCaption){localFig.appendChild(el("figcaption",null,localCaption));}
      wrap.appendChild(localFig);return;
    }
    var placeholder=val(x,"placeholder",false)===true;
    var id=String(val(x,"id",""));
    var alt=String(val(x,"alt",""));
    var caption=String(val(x,"caption",""))||alt;
    if(placeholder||!/^[a-f0-9]{64}$/.test(id)){
      var why=String(val(x,"reason",""))||"unsupported";
      wrap.appendChild(el("div","chat-media-placeholder","image unavailable ("+why+")"));
      return;
    }
    if(!serverMode()){
      var staticBox=el("div","chat-media-static","image \u00b7 "+(alt||"attachment")+" (available when served)");
      staticBox.setAttribute("data-media-id",id);wrap.appendChild(staticBox);return;
    }
    var url="/media/"+encodeURIComponent(id);
    var fig=el("figure","chat-media");fig.setAttribute("data-media-id",id);
    var a=el("a");a.href=url;a.target="_blank";a.rel="noopener noreferrer";
    var img=el("img");img.src=url;img.alt=alt||"chat image";img.width=320;img.height=200;img.loading="lazy";img.decoding="async";
    a.appendChild(img);fig.appendChild(a);
    if(caption){fig.appendChild(el("figcaption",null,caption));}
    wrap.appendChild(fig);
  });
  var genMs=val(m,"genMs",null);
  if(typeof genMs==="number"&&isFinite(genMs)&&genMs>=0){wrap.appendChild(el("div","chat-media-gen",chatMediaGenText(genMs)));}
  return wrap;
}
'@
}
