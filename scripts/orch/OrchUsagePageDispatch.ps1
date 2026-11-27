# OrchUsagePageDispatch.ps1 - Chat view "Dispatch" box: HTML, script and CSS, plus the
# /api/action handlers that back it. Self-contained: no dot-sourcing of sibling files.
# Windows PowerShell 5.1 only.

function Get-OrchUsageDispatchProp {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    $p = $Object.PSObject.Properties[$Name]
    if ($null -eq $p) { return $Default }
    return $p.Value
}

function ConvertTo-OrchUsageDispatchText {
    param($Value)
    # The Chat view already owns the escaper; use it when the caller loaded that file.
    if (Test-Path function:ConvertTo-OrchUsageChatText) {
        return [string](ConvertTo-OrchUsageChatText $Value)
    }
    if ($null -eq $Value) { return '' }
    return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
}

# ---------------------------------------------------------------------------
# HTML: the card that sits inside the chat main area.
# ---------------------------------------------------------------------------
function Get-OrchUsageChatDispatchHtml {
    param([string] $Selected = '', [bool] $ServerMode = $false)
    $sel = ConvertTo-OrchUsageDispatchText $Selected
    $dis = $(if ($ServerMode) { '' } else { ' disabled' })
    $noteHidden = $(if ($ServerMode) { ' hidden' } else { '' })
    $html = '<section class="chat-dispatch" id="chat-dispatch" data-chat-dispatch-selected="' + $sel + '">'
    $html += '<div class="chat-dispatch-head"><h3 id="chat-dispatch-title">Dispatch · send new work to the chat with the context</h3>'
    $html += '<span class="chat-dispatch-tag">new work</span></div>'
    $html += '<label class="sr-only" for="dispatch-task">New task</label>'
    $html += '<textarea id="dispatch-task" rows="2" placeholder="New task for the chat that already has the context"></textarea>'
    $html += '<div class="chat-dispatch-row"><div class="chat-dispatch-actions">'
    $html += '<button type="button" class="btn chat-dispatch-btn" id="chat-dispatch-suggest"' + $dis + '>Suggest</button>'
    $html += '<button type="button" class="btn chat-dispatch-btn" id="chat-dispatch-send"' + $dis + '>Send</button>'
    $html += '<button type="button" class="btn chat-dispatch-btn" id="chat-dispatch-pick"' + $dis + '>Pick another</button>'
    $html += '<button type="button" class="btn chat-dispatch-btn" id="chat-dispatch-fresh"' + $dis + '>Fresh run</button>'
    $html += '</div><span class="chat-dispatch-note" id="chat-dispatch-note"' + $noteHidden + '>start orch serve to dispatch</span></div>'
    $html += '<div class="chat-dispatch-result" id="dispatch-result" aria-live="polite">'
    $html += '<div class="chat-dispatch-line"><span class="chat-dispatch-k">chat</span><span class="chat-dispatch-v" id="dispatch-target">type a task and press Suggest</span></div>'
    $html += '<div class="chat-dispatch-line"><span class="chat-dispatch-k">score</span><span class="chat-dispatch-v" id="dispatch-score"></span></div>'
    $html += '<div class="chat-dispatch-line"><span class="chat-dispatch-k">why</span><span class="chat-dispatch-v" id="dispatch-reason"></span></div>'
    $html += '<div class="chat-dispatch-line"><span class="chat-dispatch-k">runner-up</span><span class="chat-dispatch-v" id="dispatch-runner"></span></div>'
    $html += '<div class="chat-dispatch-line"><span class="chat-dispatch-k">decision</span><span class="chat-dispatch-v" id="dispatch-decision"></span></div>'
    $html += '<div class="chat-dispatch-status" id="dispatch-status" hidden></div>'
    $html += '</div></section>'
    return $html
}

# ---------------------------------------------------------------------------
# Script: one IIFE, no external URL and no server-side template placeholder.
# ---------------------------------------------------------------------------
function Get-OrchUsageDispatchScript {
@'
(function(){
"use strict";
var root=document.getElementById("chat-dispatch");
if(!root){return;}
function q(id){try{return root.querySelector("#"+id);}catch(e){return document.getElementById(id);}}
function val(o,k,d){try{if(o===null||o===undefined){return d;}if(typeof o[k]==="undefined"||o[k]===null){return d;}return o[k];}catch(e){return d;}}
function has(o,k){try{return o!==null&&o!==undefined&&typeof o[k]!=="undefined"&&o[k]!==null;}catch(e){return false;}}
function arr(v){return Array.isArray(v)?v:[];}
function token(){try{return (window.__ORCH_CTRL__&&window.__ORCH_CTRL__.token)?String(window.__ORCH_CTRL__.token):"";}catch(e){return "";}}
function put(id,text){var n=q(id);if(n){n.textContent=String(text===undefined||text===null?"":text);}}
function task(){var t=q("dispatch-task");return t?String(t.value).replace(/^\s+|\s+$/g,""):"";}
function score(v){if(v===""||v===null||v===undefined){return "";}var n=Number(v);if(!isFinite(n)){return String(v);}return (Math.round(n*100)/100).toFixed(2);}
function decision(v){v=String(v||"");if(v==="resume-deepseek"){return "resume DeepSeek";}if(v==="message-claude"){return "message Claude";}if(v==="fresh-seeded"){return "fresh run, seeded";}if(v==="fresh"){return "fresh run";}return v;}
var state={candidates:[],target:"",score:"",reason:"",runnerUp:"",runnerUpScore:"",decision:""};
function show(){
  put("dispatch-target",state.target||"type a task and press Suggest");
  put("dispatch-score",state.score===""?"":score(state.score));
  put("dispatch-reason",state.reason||"");
  put("dispatch-runner",state.runnerUp?(state.runnerUp+(state.runnerUpScore===""?"":" ("+score(state.runnerUpScore)+")")):"");
  put("dispatch-decision",decision(state.decision));
}
function status(text,bad){
  var n=q("dispatch-status");if(!n){return;}
  n.textContent=String(text===undefined||text===null?"":text);
  n.hidden=!n.textContent;
  n.className="chat-dispatch-status"+(bad?" error":"");
}
function busy(on){
  ["chat-dispatch-suggest","chat-dispatch-send","chat-dispatch-pick","chat-dispatch-fresh"].forEach(function(id){
    var b=q(id);if(b){b.disabled=!!on||!token();}
  });
  if(!on){var p=q("chat-dispatch-pick");if(p){p.disabled=!token()||state.candidates.length<2;}}
}
function updateNote(){var n=q("chat-dispatch-note");if(n){n.hidden=!!token();}}
function fromReply(j,keep){
  if(has(j,"target")){state.target=String(val(j,"target",""));}
  if(has(j,"score")){state.score=val(j,"score","");}
  if(has(j,"reason")){state.reason=String(val(j,"reason",""));}
  if(has(j,"runnerUp")){state.runnerUp=String(val(j,"runnerUp",""));state.runnerUpScore=has(j,"runnerUpScore")?val(j,"runnerUpScore",""):"";}
  if(has(j,"decision")){state.decision=String(val(j,"decision",""));}
  if(!keep&&has(j,"candidates")){state.candidates=arr(val(j,"candidates",[]));}
  show();
}
function fail(j){status(String(val(j,"error","dispatch failed")),true);}
function post(payload,done){
  if(!token()){status("start orch serve to dispatch",true);return;}
  busy(true);status("");
  fetch("/api/action",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":token()},body:JSON.stringify(payload)})
    .then(function(r){return r.json();})
    .then(function(j){busy(false);if(done){done(j);}})
    .catch(function(e){busy(false);status(String(e),true);});
}
function suggest(){
  if(!token()){return;}
  var text=task();
  if(!text){status("type a task first",true);var t=q("dispatch-task");if(t){t.focus();}return;}
  post({action:"dispatch-suggest",text:text,files:[]},function(j){
    if(!j||!j.ok){fail(j);return;}
    fromReply(j,false);busy(false);status("");
  });
}
function send(force){
  if(!token()){return;}
  var text=task();
  if(!text){status("type a task first",true);var t=q("dispatch-task");if(t){t.focus();}return;}
  if(force){state.decision="fresh";show();}
  if(state.decision!=="fresh"&&!state.target){status("press Suggest first, or use Fresh run",true);return;}
  post({action:"dispatch-send",text:text,target:state.target,decision:state.decision},function(j){
    if(!j||!j.ok){fail(j);return;}
    fromReply(j,true);busy(false);
    var st=String(val(j,"status","")),note=String(val(j,"note","")),mail=String(val(j,"mailId",""));
    var line="dispatch sent"+(st?" · "+st:"")+(note?" · "+note:"")+(mail?" · mail "+mail:"");
    status(line,false);
  });
}
function pick(){
  if(!token()){return;}
  var list=state.candidates;
  if(list.length<2){status("no other candidates yet - press Suggest first",true);return;}
  var idx=-1,i;
  for(i=0;i<list.length;i++){if(String(val(list[i],"name",""))===state.target){idx=i;break;}}
  var c=list[(idx+1)%list.length];
  state.target=String(val(c,"name",""));
  state.score=val(c,"score","");
  state.reason=String(val(c,"reason",""));
  var d=String(val(c,"decision",""));
  if(d){state.decision=d;}
  var best=null;
  for(i=0;i<list.length;i++){
    var name=String(val(list[i],"name",""));
    if(name===state.target){continue;}
    if(!best||Number(val(list[i],"score",0))>Number(val(best,"score",0))){best=list[i];}
  }
  state.runnerUp=best?String(val(best,"name","")):"";
  state.runnerUpScore=best?val(best,"score",""):"";
  status("picked "+state.target,false);
  show();busy(false);
}
var bSuggest=q("chat-dispatch-suggest"),bSend=q("chat-dispatch-send"),bPick=q("chat-dispatch-pick"),bFresh=q("chat-dispatch-fresh");
if(bSuggest){bSuggest.addEventListener("click",suggest);}
if(bSend){bSend.addEventListener("click",function(){send(false);});}
if(bPick){bPick.addEventListener("click",pick);}
if(bFresh){bFresh.addEventListener("click",function(){send(true);});}
updateNote();busy(false);show();
})();
'@
}

# ---------------------------------------------------------------------------
# CSS: dark card look, reusing the page tokens.
# ---------------------------------------------------------------------------
function Get-OrchUsageDispatchCss {
@'
.chat-dispatch{margin:10px 14px 0;border:1px solid var(--border);border-radius:10px;background:var(--soft);
  padding:9px 11px;display:flex;flex-direction:column;gap:6px;flex:none}
.chat-dispatch-head{display:flex;align-items:center;justify-content:space-between;gap:8px;min-width:0}
.chat-dispatch h3{margin:0;font-size:10.5px;letter-spacing:.09em;text-transform:uppercase;color:var(--muted);
  font-weight:700;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.chat-dispatch-tag{flex:none;border:1px solid var(--border);border-radius:999px;padding:0 6px;color:var(--accent);
  font-size:9px;font-weight:700;letter-spacing:.05em;text-transform:lowercase}
.chat-dispatch textarea{width:100%;min-height:44px;max-height:130px;resize:vertical;border:1px solid var(--border);
  border-radius:8px;background:var(--card);color:var(--ink);padding:7px 9px;font:inherit;font-size:12.5px}
.chat-dispatch textarea:focus-visible{outline:2px solid var(--accent);outline-offset:1px}
.chat-dispatch-row{display:flex;align-items:center;gap:6px;flex-wrap:wrap}
.chat-dispatch-actions{display:flex;align-items:center;gap:6px;flex-wrap:wrap}
.chat-dispatch-btn{font-size:11px;padding:4px 9px}
.chat-dispatch-note{margin-left:auto;color:var(--amber);font-size:10.5px}
.chat-dispatch-note[hidden]{display:none}
.chat-dispatch-result{display:grid;grid-template-columns:auto minmax(0,1fr);gap:2px 9px;
  border-top:1px solid var(--grid);padding-top:6px}
.chat-dispatch-line{display:contents}
.chat-dispatch-k{color:var(--muted);font-size:9.5px;letter-spacing:.08em;text-transform:uppercase;
  font-weight:700;padding-top:2px;white-space:nowrap}
.chat-dispatch-v{font-size:11.5px;overflow-wrap:anywhere;min-height:14px}
.chat-dispatch-v:empty::after{content:"\2014";color:var(--muted)}
#dispatch-target{font-weight:650}
#dispatch-score{font-family:Consolas,"Cascadia Mono",monospace;font-variant-numeric:tabular-nums}
#dispatch-decision{font-weight:650;color:var(--accent)}
.chat-dispatch-status{grid-column:1/-1;border-top:1px solid var(--grid);margin-top:3px;padding-top:4px;
  color:var(--green);font-size:10.5px;overflow-wrap:anywhere}
.chat-dispatch-status.error{color:var(--red)}
.chat-dispatch-status[hidden]{display:none}
.chat-dispatch .btn[disabled]{opacity:.45;cursor:not-allowed}
@media (max-width:760px){.chat-dispatch{margin:8px 10px 0}.chat-dispatch-note{display:none}}
'@
}

# ---------------------------------------------------------------------------
# /api/action handlers. Kept in this file so the page unit is one file.
# ---------------------------------------------------------------------------
function Get-OrchUsageDispatchFiles {
    param($Body)
    $out = @()
    foreach ($f in @(Get-OrchUsageDispatchProp $Body 'files' @())) {
        if ($null -eq $f) { continue }
        $path = ([string]$f).Trim()
        if ([string]::IsNullOrWhiteSpace($path)) { continue }
        if ($path.Length -gt 500) { Throw-Orch 3 'dispatch: file path is too long' }
        $out += $path
        if ($out.Count -ge 40) { break }
    }
    return $out
}

function Test-OrchUsageDispatchParam {
    param($Command, [string] $Name)
    if ($null -eq $Command) { return $false }
    foreach ($key in @($Command.Parameters.Keys)) { if ([string]$key -ieq $Name) { return $true } }
    return $false
}

function Test-OrchUsageDispatchHas {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $false }
    if ($Object -is [System.Collections.IDictionary]) { return $Object.Contains($Name) }
    return ($null -ne $Object.PSObject.Properties[$Name])
}

function Get-OrchUsageDispatchName {
    param($Value)
    if ($null -eq $Value) { return '' }
    if ($Value -is [string]) { return $Value.Trim() }
    return ([string](Get-OrchUsageDispatchProp $Value 'name' '')).Trim()
}

function Find-OrchUsageDispatchProfile {
    param($Profiles, [string] $Name)
    if ([string]::IsNullOrWhiteSpace($Name)) { return $null }
    foreach ($p in @($Profiles)) {
        if ((Get-OrchUsageDispatchName $p) -ieq $Name) { return $p }
    }
    return $null
}

function Add-OrchUsageDispatchCandidateDecisions {
    param($Match, $Config, [string] $Root, $Profiles = @())
    if ($null -eq $Match) { return $Match }
    $targetName = Get-OrchUsageDispatchName (Get-OrchUsageDispatchProp $Match 'target' '')
    $decision = [string](Get-OrchUsageDispatchProp $Match 'decision' '')
    $out = @()
    foreach ($c in @(Get-OrchUsageDispatchProp $Match 'candidates' @())) {
        $name = [string](Get-OrchUsageDispatchProp $c 'name' '')
        if ([string]::IsNullOrWhiteSpace($name)) { continue }
        $candidateDecision = [string](Get-OrchUsageDispatchProp $c 'decision' '')
        if ([string]::IsNullOrWhiteSpace($candidateDecision)) {
            if ($name -eq $targetName) { $candidateDecision = $decision }
            elseif ($null -ne $Config -and (Test-Path function:Resolve-OrchDispatchDecision)) {
                try {
                    $clone = $Match | Select-Object -Property *
                    $profile = Find-OrchUsageDispatchProfile $Profiles $name
                    if ($null -ne $profile) { $clone.target = $profile } else { $clone.target = $name }
                    $clone.score = (Get-OrchUsageDispatchProp $c 'score' 0)
                    $clone.reason = [string](Get-OrchUsageDispatchProp $c 'reason' '')
                    $clone.decision = ''
                    $resolved = Resolve-OrchDispatchDecision -Match $clone -Config $Config -Root $Root
                    $candidateDecision = [string](Get-OrchUsageDispatchProp $resolved 'decision' '')
                } catch { $candidateDecision = '' }
            }
        }
        $out += [pscustomobject]@{
            name = $name
            score = (Get-OrchUsageDispatchProp $c 'score' 0)
            reason = [string](Get-OrchUsageDispatchProp $c 'reason' '')
            decision = $candidateDecision
        }
    }
    $Match.candidates = @($out)
    return $Match
}

function New-OrchUsageDispatchReply {
    param([string] $Action, $Match, [string] $Text, [bool] $Ok = $true)
    $reply = [ordered]@{
        ok = $Ok; action = $Action; text = $Text
        target = (Get-OrchUsageDispatchName (Get-OrchUsageDispatchProp $Match 'target' ''))
        score = (Get-OrchUsageDispatchProp $Match 'score' 0)
        reason = [string](Get-OrchUsageDispatchProp $Match 'reason' '')
        runnerUp = (Get-OrchUsageDispatchName (Get-OrchUsageDispatchProp $Match 'runnerUp' ''))
        runnerUpScore = (Get-OrchUsageDispatchProp $Match 'runnerUpScore' 0)
        decision = [string](Get-OrchUsageDispatchProp $Match 'decision' '')
        candidates = @(Get-OrchUsageDispatchProp $Match 'candidates' @())
        ranker = [string](Get-OrchUsageDispatchProp $Match 'ranker' '')
        rankerReason = [string](Get-OrchUsageDispatchProp $Match 'rankerReason' '')
        grounded = (Get-OrchUsageDispatchProp $Match 'grounded' $null)
        droppedReason = [string](Get-OrchUsageDispatchProp $Match 'droppedReason' '')
    }
    return $reply
}

function Invoke-OrchServeDispatchSuggest {
    param($Body, [string] $Root)
    $text = [string](Get-OrchUsageDispatchProp $Body 'text' '')
    if ([string]::IsNullOrWhiteSpace($text)) { Throw-Orch 3 'dispatch-suggest: text is required' }
    if ($text.Length -gt 4000) { Throw-Orch 3 'dispatch-suggest: text is limited to 4000 characters' }
    if (-not (Test-Path function:Find-OrchDispatchTarget)) {
        Throw-Orch 4 'dispatch: the dispatcher is not installed'
    }
    $files = @(Get-OrchUsageDispatchFiles $Body)
    $config = $null
    $profiles = @()
    if (Test-Path function:Get-OrchDispatchConfig) { $config = Get-OrchDispatchConfig -Root $Root }
    if (Test-Path function:Get-OrchDispatchProfiles) {
        try { $profiles = @(Get-OrchDispatchProfiles -Root $Root) } catch { $profiles = @() }
    }
    $find = @{ Task = $text; Root = $Root }
    if ($files.Count -gt 0) { $find.Files = $files }
    if ($null -ne $config) { $find.Config = $config }
    if ($profiles.Count -gt 0) { $find.Profiles = $profiles }
    $match = Find-OrchDispatchTarget @find
    # Resolve needs the target profile (carrier, state, session), not the bare name.
    $targetName = Get-OrchUsageDispatchName (Get-OrchUsageDispatchProp $match 'target' '')
    $targetProfile = Find-OrchUsageDispatchProfile $profiles $targetName
    if ($null -ne $targetProfile) { $match.target = $targetProfile }
    if ($null -ne $config -and (Test-Path function:Resolve-OrchDispatchDecision)) {
        $match = Resolve-OrchDispatchDecision -Match $match -Config $config -Root $Root
    }
    $match = Add-OrchUsageDispatchCandidateDecisions -Match $match -Config $config -Root $Root -Profiles $profiles
    return (New-OrchUsageDispatchReply 'dispatch-suggest' $match $text)
}

function Invoke-OrchServeDispatchSend {
    param($Body, [string] $Root)
    $text = [string](Get-OrchUsageDispatchProp $Body 'text' '')
    if ([string]::IsNullOrWhiteSpace($text)) { Throw-Orch 3 'dispatch-send: text is required' }
    if ($text.Length -gt 4000) { Throw-Orch 3 'dispatch-send: text is limited to 4000 characters' }
    $decision = [string](Get-OrchUsageDispatchProp $Body 'decision' '')
    if (-not [string]::IsNullOrWhiteSpace($decision) -and
        $decision -notin @('resume-deepseek', 'message-claude', 'fresh-seeded', 'fresh')) {
        Throw-Orch 3 'dispatch-send: decision must be resume-deepseek|message-claude|fresh-seeded|fresh'
    }
    $files = @(Get-OrchUsageDispatchFiles $Body)
    # SAFETY 3: the task is stored as data only. The user.say is recorded first and its
    # seq is the one Send-OrchDispatch is allowed to name.
    $say = Invoke-UserSay (New-OrchServeParsed @() @{ words = $text; chat = 'dashboard-dispatch' }) $Root 'user-dashboard'
    $userSeq = [int]$say.Data.seq
    if (-not (Test-Path function:Send-OrchDispatch)) {
        Throw-Orch 4 'dispatch: the dispatcher is not installed'
    }
    $command = Get-Command Send-OrchDispatch
    $send = @{ Root = $Root; Task = $text; UserSeq = $userSeq; Actor = 'user-dashboard' }
    if ($files.Count -gt 0) { $send.Files = $files }
    $target = [string](Get-OrchUsageDispatchProp $Body 'target' '')
    if (-not [string]::IsNullOrWhiteSpace($target) -and (Test-OrchUsageDispatchParam $command 'Target')) { $send.Target = $target }
    if (-not [string]::IsNullOrWhiteSpace($decision) -and (Test-OrchUsageDispatchParam $command 'Decision')) { $send.Decision = $decision }
    $result = Send-OrchDispatch @send
    $ok = [bool](Get-OrchUsageDispatchProp $result 'ok' $true)
    $reply = New-OrchUsageDispatchReply 'dispatch-send' $result $text $ok
    $reply['userSeq'] = $userSeq
    foreach ($name in @('id', 'status', 'launched', 'pid', 'runDir', 'mailId', 'messageId', 'note')) {
        $value = Get-OrchUsageDispatchProp $result $name $null
        if ($null -ne $value) { $reply[$name] = $value }
    }
    # Do not fabricate empty suggest fields: the page keeps its last suggestion when the
    # send reply does not repeat a value.
    foreach ($name in @('target', 'score', 'reason', 'runnerUp', 'runnerUpScore', 'decision',
            'candidates', 'ranker', 'rankerReason', 'grounded', 'droppedReason')) {
        if (-not (Test-OrchUsageDispatchHas $result $name)) { $reply.Remove($name) }
    }
    if ([string]::IsNullOrWhiteSpace([string]$reply['target']) -and -not [string]::IsNullOrWhiteSpace($target)) { $reply['target'] = $target }
    if ([string]::IsNullOrWhiteSpace([string]$reply['decision']) -and -not [string]::IsNullOrWhiteSpace($decision)) { $reply['decision'] = $decision }
    return $reply
}
