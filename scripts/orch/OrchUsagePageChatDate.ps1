# Local-day separators derived only from the public message timestamp.
function Test-OrchUsageChatDateStamp {
    param([string] $Stamp)
    if ([string]::IsNullOrWhiteSpace($Stamp) -or $Stamp -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$') { return $false }
    $parsed = [DateTimeOffset]::MinValue
    return [DateTimeOffset]::TryParse($Stamp, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$parsed)
}
function Get-OrchUsageChatDateInfo {
    param([string] $Stamp)
    if (-not (Test-OrchUsageChatDateStamp $Stamp)) { return $null }
    $parsed = [DateTimeOffset]::Parse($Stamp, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None)
    $local = $parsed.LocalDateTime
    return [pscustomobject]@{
        key = $local.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
        label = $local.ToString('MMM dd', [Globalization.CultureInfo]::InvariantCulture)
    }
}
function Get-OrchUsageChatDateDividerHtml {
    param($DateInfo)
    if ($null -eq $DateInfo) { return '' }
    return '<div class="chat-date-divider" role="separator" aria-label="' + [string]$DateInfo.label + '" data-chat-day="' + [string]$DateInfo.key + '"><span class="chat-date-label">' + [string]$DateInfo.label + '</span></div>'
}
function Get-OrchUsageChatDateScript {
 return @'
function validChatIsoStamp(stamp){
  var m=/^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(?:\.\d+)?(Z|([+-])(\d{2}):(\d{2}))$/i.exec(String(stamp||""));if(!m){return false;}
  var y=Number(m[1]),mo=Number(m[2]),day=Number(m[3]),hour=Number(m[4]),minute=Number(m[5]),second=Number(m[6]);if(y<1||y>9999||mo<1||mo>12||day<1||hour>23||minute>59||second>59){return false;}
  var check=new Date(0);check.setUTCFullYear(y,mo-1,day);check.setUTCHours(hour,minute,second,0);
  if(check.getUTCFullYear()!==y||check.getUTCMonth()!==mo-1||check.getUTCDate()!==day){return false;}
  if(m[8]&&(Number(m[9])>14||(Number(m[9])===14&&Number(m[10])!==0)||Number(m[10])>59)){return false;}
  return isFinite(Date.parse(stamp));
}
function chatDateInfo(stamp){
  if(!validChatIsoStamp(stamp)){return null;}var d=new Date(Date.parse(stamp)),y=d.getFullYear(),m=d.getMonth()+1,day=d.getDate();
  var months=["Jan","Feb","Mar","Apr","May","Jun","Jul","Aug","Sep","Oct","Nov","Dec"];
  return {key:String(y)+"-"+(m<10?"0":"")+m+"-"+(day<10?"0":"")+day,label:months[d.getMonth()]+" "+(day<10?"0":"")+day};
}
function applyChatDateDividers(host,msgs){
  if(!host){return;}var utcById=Object.create(null);
  (Array.isArray(msgs)?msgs:[]).forEach(function(m){if(!m){return;}var id=String(val(m,"id",""));if(id){utcById[id]=String(val(m,"sourceUtc",""))||String(val(m,"utc",""));}});
  var children=Array.prototype.slice.call(host.children||[]);
  children.forEach(function(node){if(node.classList&&node.classList.contains("chat-date-divider")){host.removeChild(node);}});
  children=Array.prototype.slice.call(host.children||[]);var previous="";
  children.forEach(function(node){
    var normal=node.classList&&node.classList.contains("chat-msg"),group=node.classList&&node.classList.contains("chat-progress-group");if(!normal&&!group){return;}
    var id=node.getAttribute("data-message-id")||"",stamp=String(node.getAttribute("data-message-utc")||utcById[id]||"");
    if(normal&&!stamp&&node.querySelector){var t=node.querySelector(".chat-time");if(t){stamp=t.title||t.getAttribute("title")||"";}}
    var info=chatDateInfo(stamp);if(!info||info.key===previous){return;}
    var divider=document.createElement("div"),label=document.createElement("span");divider.className="chat-date-divider";divider.setAttribute("role","separator");divider.setAttribute("aria-label",info.label);divider.setAttribute("data-chat-day",info.key);label.className="chat-date-label";label.textContent=info.label;divider.appendChild(label);host.insertBefore(divider,node);previous=info.key;
  });
}
'@
}
