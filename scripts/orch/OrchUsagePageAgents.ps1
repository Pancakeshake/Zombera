# OrchUsagePageAgents.ps1 - the Agents tab's data projection: Claude chat rows,
# provider-preserving bridge runs and read-only Codex chat metadata. It reuses the
# already-read chat rows and never carries prompts, transcripts or messages.
# Windows PowerShell 5.1 only.

function Get-OrchUsageAgentsField {
    param($Row, [string] $Name, $Default = $null)
    if ($null -eq $Row) { return $Default }
    if ($Row -is [System.Collections.IDictionary]) {
        if ($Row.Contains($Name)) { return $Row[$Name] }
        return $Default
    }
    $property = $Row.PSObject.Properties[$Name]
    if ($null -eq $property) { return $Default }
    return $property.Value
}

function Get-OrchUsageAgentsText {
    param($Value, [int] $Max = 0)
    if ($null -eq $Value) { return '' }
    $text = ([string]$Value) -replace '\s+', ' '
    $text = $text.Trim()
    if ($Max -gt 3 -and $text.Length -gt $Max) {
        $text = $text.Substring(0, $Max - 3).TrimEnd() + '...'
    }
    return $text
}

function Get-OrchUsageAgentsProvider {
    param([string] $Provider)
    if (([string]$Provider).Trim().ToLowerInvariant() -eq 'codex') { return 'codex' }
    return 'deepseek'
}

function Get-OrchUsageAgentsProviderLabel {
    param([string] $Provider)
    if ([string]$Provider -eq 'codex') { return 'Codex' }
    return 'DeepSeek'
}

function Get-OrchUsageAgentsIcons {
    param([string] $Provider, [bool] $HasBlender = $false, $Available = $null)
    if ([string]$Provider -eq 'codex') { return @('codex') }
    if (-not (Test-Path function:Get-OrchRowIcons)) {
        if ([string]$Provider -in @('claude', 'deepseek')) { return @([string]$Provider) }
        return @()
    }
    return @(Get-OrchRowIcons $Provider '' $HasBlender $Available)
}

function Get-OrchUsageAgentsProject {
    param([string] $Cwd)
    $text = ([string]$Cwd).Trim().TrimEnd('\', '/')
    if ([string]::IsNullOrWhiteSpace($text)) { return '' }
    $parts = @($text -split '[\\/]')
    if ($parts.Count -eq 0) { return '' }
    return [string]$parts[$parts.Count - 1]
}

function Get-OrchUsageAgentsTokens {
    param($Row)
    $rawKnown = Get-OrchUsageAgentsField $Row 'tokensKnown' $false
    # Only an actual Boolean true asserts a measured total. A string such as 'false' or
    # any other truthy value is not evidence of a known count.
    if (-not ($rawKnown -is [bool]) -or -not [bool]$rawKnown) {
        return [pscustomobject]@{ Known = $false; Value = $null }
    }
    $rawTokens = Get-OrchUsageAgentsField $Row 'tokens' $null
    if ($null -eq $rawTokens) { return [pscustomobject]@{ Known = $false; Value = $null } }
    $parsed = [long]0
    if (-not [long]::TryParse([string]$rawTokens, [Globalization.NumberStyles]::Integer,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$parsed) -or $parsed -lt 0) {
        return [pscustomobject]@{ Known = $false; Value = $null }
    }
    return [pscustomobject]@{ Known = $true; Value = [long]$parsed }
}

function Get-OrchUsageAgentsActivity {
    param([string] $Stamp, [string] $State, [DateTime] $NowUtc)
    $result = [ordered]@{
        Label = 'Unknown activity'; Utc = ''; Local = 'unknown'; Age = 'unknown'
        Stale = $false; Valid = $false
    }
    if ([string]::IsNullOrWhiteSpace($Stamp)) { return [pscustomobject]$result }
    $activity = [DateTime]::MinValue
    try {
        $activity = [DateTime]::Parse($Stamp, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind)
    } catch { return [pscustomobject]$result }
    if ($activity -eq [DateTime]::MinValue) { return [pscustomobject]$result }
    $utc = $activity.ToUniversalTime()
    $seconds = ($NowUtc.ToUniversalTime() - $utc).TotalSeconds
    # A future stamp is not evidence of activity; it is unknown, not a stale timer.
    if ($seconds -lt 0) { return [pscustomobject]$result }
    $result.Utc = $utc.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
    $result.Local = $utc.ToLocalTime().ToString('MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
    $result.Age = (Format-OrchUsageAge $seconds) + ' ago'
    $result.Stale = ($seconds -gt 600)
    $result.Valid = $true
    if ($State -eq 'working') {
        $result.Label = $(if ($result.Stale) { 'Last-known activity (stale)' } else { 'Last-observed log state · working' })
    } elseif ($State -eq 'idle') { $result.Label = 'Last-observed log state · idle' }
    elseif (-not [string]::IsNullOrWhiteSpace($State)) { $result.Label = 'Last-observed log state · ' + $State }
    else { $result.Label = 'Unknown state' }
    return [pscustomobject]$result
}

function Get-OrchUsageAgentsSessions {
    param($Totals, $Names, [string] $FromDay, [int] $Limit = 100)
    $sessions = @()
    foreach ($s in @($Totals.sessions)) {
        $lastDay = Get-OrchUsageLocalDay ([string]$s.last)
        if (-not [string]::IsNullOrWhiteSpace($FromDay) -and
            -not [string]::IsNullOrWhiteSpace($lastDay) -and $lastDay -lt $FromDay) { continue }
        $sessions += [pscustomobject]@{
            id = [string]$s.id; name = (Get-OrchUsageSessionName $s $Names); project = [string]$s.project
            branch = [string]$s.branch; last = [string]$s.last; messages = [long]$s.messages
            input = [long]$s.input; cacheWrite = [long]$s.cacheWrite; cacheRead = [long]$s.cacheRead
            output = [long]$s.output; thinking = [long]$s.thinking; total = [long]$s.total
            cacheReadShare = [double]$s.cacheReadShare
        }
    }
    $sessions = @($sessions | Sort-Object total -Descending)
    if ($Limit -gt 0 -and $sessions.Count -gt $Limit) { $sessions = @($sessions[0..($Limit - 1)]) }
    return @($sessions)
}

function Get-OrchUsageAgentsRuns {
    param($Totals, [string] $FromDay, [int] $Limit = 200)
    $runs = @()
    $providers = @{}
    foreach ($r in @($Totals.runs)) {
        $start = [string]$r.start
        if (-not [string]::IsNullOrWhiteSpace($FromDay) -and $start.Length -ge 10 -and
            $start.Substring(0, 10) -lt $FromDay) { continue }
        $provider = Get-OrchUsageAgentsProvider ([string]$r.provider)
        $providers[$provider] = $true
        $runs += [pscustomobject]@{
            folder = [string]$r.folder; path = [string]$r.path; brief = [string]$r.brief
            kind = [string]$r.kind; start = $start; elapsed = $r.elapsed; exit = $r.exit
            status = [string]$r.status; input = [long]$r.input; cacheWrite = [long]$r.cacheWrite
            cacheRead = [long]$r.cacheRead; output = [long]$r.output; total = [long]$r.total
            steps = [long]$r.steps; provider = $provider
            providerLabel = (Get-OrchUsageAgentsProviderLabel $provider)
        }
    }
    $runs = @($runs | Sort-Object start -Descending)
    if ($Limit -gt 0 -and $runs.Count -gt $Limit) { $runs = @($runs[0..($Limit - 1)]) }
    $finished = @($runs | Where-Object { $null -ne $_.exit })
    $passed = @($finished | Where-Object { [int]$_.exit -eq 0 })
    $runSeconds = 0.0
    foreach ($r in $finished) { if ($null -ne $r.elapsed) { $runSeconds += [double]$r.elapsed } }
    $runTokens = [long]0
    foreach ($r in $runs) { $runTokens += [long]$r.total }
    $rate = 0.0
    if ($finished.Count -gt 0) { $rate = [math]::Round(100.0 * $passed.Count / $finished.Count, 1) }
    $stats = [ordered]@{
        count = $runs.Count; finished = $finished.Count; passed = $passed.Count
        passRate = $rate; tokens = $runTokens; seconds = [math]::Round($runSeconds, 1)
    }
    $label = $(if ($providers.ContainsKey('codex')) { 'Bridge runs' } else { 'DeepSeek runs' })
    return [pscustomobject]@{
        Runs = @($runs); RunStats = $stats; RunLabel = $label
        Providers = @($providers.Keys | Sort-Object)
    }
}

function ConvertTo-OrchUsageAgentsRunWire {
    param($Runs)
    $out = @()
    foreach ($r in @($Runs)) {
        $out += [pscustomobject][ordered]@{
            folder = [string]$r.folder; brief = [string]$r.brief; kind = [string]$r.kind
            start = [string]$r.start; elapsed = $r.elapsed; total = [long]$r.total
            steps = [long]$r.steps; status = [string]$r.status; provider = [string]$r.provider
            icons = @($r.icons)
        }
    }
    return @($out)
}

function Get-OrchUsageAgentsCodexChats {
    param($Rows, [DateTime] $NowUtc = [DateTime]::UtcNow, [int] $Limit = 100)
    $out = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    $now = $NowUtc.ToUniversalTime()
    foreach ($row in @($Rows)) {
        if ($null -eq $row) { continue }
        if ([string](Get-OrchUsageAgentsField $row 'carrier' '') -ne 'codex') { continue }
        if ([bool](Get-OrchUsageAgentsField $row 'isArchived' $false)) { continue }
        $id = [string](Get-OrchUsageAgentsField $row 'sessionId' '')
        if ([string]::IsNullOrWhiteSpace($id)) { $id = [string](Get-OrchUsageAgentsField $row 'name' '') }
        $title = Get-OrchUsageAgentsText (Get-OrchUsageAgentsField $row 'title' '') 120
        if ([string]::IsNullOrWhiteSpace($title)) { $title = '(untitled Codex chat)' }
        if ([string]::IsNullOrWhiteSpace($id)) { $id = 'codex-' + $title }
        if ($seen.ContainsKey($id)) { continue }
        $seen[$id] = $true
        $tokenInfo = Get-OrchUsageAgentsTokens $row
        $tokensKnown = [bool]$tokenInfo.Known
        $tokens = $tokenInfo.Value
        $rawCwd = [string](Get-OrchUsageAgentsField $row 'cwd' '')
        $cwd = Get-OrchUsageAgentsText $rawCwd 180
        $project = Get-OrchUsageAgentsProject $rawCwd
        $branch = Get-OrchUsageAgentsText (Get-OrchUsageAgentsField $row 'branch' '') 80
        $model = Get-OrchUsageAgentsText (Get-OrchUsageAgentsField $row 'model' '') 80
        if ([string]::IsNullOrWhiteSpace($model)) { $model = 'unknown' }
        $state = ([string](Get-OrchUsageAgentsField $row 'state' '')).Trim().ToLowerInvariant()
        $activity = Get-OrchUsageAgentsActivity ([string](Get-OrchUsageAgentsField $row 'lastActivityUtc' '')) $state $now
        $out.Add([pscustomobject][ordered]@{
            id = $id; title = $title; model = $model; project = $project
            cwd = $cwd; branch = $branch; state = $state; stateLabel = $activity.Label
            stale = [bool]$activity.Stale
            lastActivityUtc = $activity.Utc; lastActivityLocal = $activity.Local; lastActivityAge = $activity.Age
            lastActivity = $(if ($activity.Local -ne 'unknown') { $activity.Local + ' · ' + $activity.Age } else { 'unknown' })
            tokens = $tokens; tokensKnown = [bool]$tokensKnown
            verifiedRunning = $false; statusSource = 'Codex activity log'; icons = @('codex')
        })
    }
    $ordered = @($out.ToArray() | Sort-Object @{ Expression = { [string]$_.lastActivityUtc }; Descending = $true },
        @{ Expression = { [string]$_.title } })
    if ($Limit -gt 0 -and $ordered.Count -gt $Limit) { $ordered = @($ordered[0..($Limit - 1)]) }
    return @($ordered)
}

function Get-OrchUsageCodexChatsHtml {
    param($View)
    $html = '<section class="card" id="codex-chats-card"><div class="card-head"><span>Codex chats</span>'
    $html += '<span>log activity · no verified process</span></div>'
    $html += '<div class="table-scroll"><table id="codex-chats-table"></table></div>'
    $html += '<div id="codex-chats-state" class="note" role="status"></div>'
    $html += '<p class="note">Thread tokens are the observed cumulative total for the thread and may include inherited fork context. '
    $html += 'They are not provider quota or billing, and they are not a fresh per-turn delta. '
    $html += 'State and last activity come from the Codex log; no running process is verified.</p></section>'
    return $html
}

function Get-OrchUsageAgentsScript {
    return @'
function codexText(v,max){var s=String(v==null?"":v).replace(/\s+/g," ").trim();if(max>3&&s.length>max){s=s.slice(0,max-3).trim()+"...";}return s;}
function codexProject(v){var s=String(v==null?"":v).trim().replace(/[\\\/]+$/,"");if(!s){return "";}var p=s.split(/[\\\/]/);return p[p.length-1]||"";}
function codexAge(sec){sec=Math.floor(sec);if(sec>=86400){return Math.floor(sec/86400)+"d "+Math.floor((sec%86400)/3600)+"h";}if(sec>=3600){return Math.floor(sec/3600)+"h "+Math.floor((sec%3600)/60)+"m";}if(sec>=60){return Math.floor(sec/60)+"m";}return sec+"s";}
function codexActivity(row,now){
  var out={label:"Unknown activity",utc:"",last:"unknown"};
  var s=String((row&&row.lastActivityUtc)||"");if(!s){return out;}
  var t=Date.parse(s);if(!isFinite(t)){return out;}
  var sec=(now-t)/1000;if(sec<0){return out;}
  var d=new Date(t),pad=function(n){return String(n).padStart(2,"0");};
  out.utc=new Date(t).toISOString();
  out.last=pad(d.getMonth()+1)+"-"+pad(d.getDate())+" "+pad(d.getHours())+":"+pad(d.getMinutes())+" \u00b7 "+codexAge(sec)+" ago";
  var state=String((row&&row.state)||"").trim().toLowerCase();
  if(state==="working"){out.label=sec>600?"Last-known activity (stale)":"Last-observed log state \u00b7 working";}
  else if(state==="idle"){out.label="Last-observed log state \u00b7 idle";}
  else if(state){out.label="Last-observed log state \u00b7 "+state;}
  else{out.label="Unknown state";}
  return out;
}
function codexTokenValue(row){
  if(!row||row.tokensKnown!==true){return null;}
  var v=row.tokens;
  if(typeof v!=="number"||!isFinite(v)||Math.floor(v)!==v||v<0||!Number.isSafeInteger(v)){return null;}
  return v;
}
function codexRows(){
  var chats=Array.isArray(DATA.chats)?DATA.chats:[],out=[],seen=Object.create(null),now=Date.now();
  chats.forEach(function(r){
    if(!r||String(r.carrier||"").toLowerCase()!=="codex"||r.isArchived===true){return;}
    var id=String(r.sessionId||r.name||"");if(!id){id="codex-"+String(r.title||"");}
    if(seen[id]){return;}seen[id]=1;
    var raw=String(r.cwd||""),act=codexActivity(r,now),tok=codexTokenValue(r);
    out.push({title:codexText(r.title,120)||"(untitled Codex chat)",model:codexText(r.model,80)||"unknown",project:codexProject(raw),cwd:codexText(raw,180),branch:codexText(r.branch,80),stateLabel:act.label,lastActivity:act.last,tokens:tok,tokensKnown:tok!==null,icons:["codex"],_utc:act.utc});
  });
  out.sort(function(a,b){var x=a._utc||"",y=b._utc||"";if(x!==y){return x<y?1:-1;}return a.title<b.title?-1:a.title>b.title?1:0;});
  return out;
}
function renderCodexChats(){
  var host=document.getElementById("codex-chats-state");
  var rows=codexRows();
  var error=String((DATA.chat&&DATA.chat.codexError)||"");
  var chatsError=String((DATA.chat&&DATA.chat.chatsError)||"");
  var expected=Number(DATA.codexChats);
  if(host){
    if(error){host.className="note bad";host.textContent="Codex chats unavailable: "+error;}
    else if(chatsError){host.className="note bad";host.textContent=(rows.length?"Codex chat metadata partial: ":"Codex chat metadata unavailable: ")+chatsError;}
    else if(!rows.length){host.className="note";host.textContent="No unarchived Codex chats in the observed logs.";}
    else if(isFinite(expected)&&expected>rows.length){host.className="note bad";host.textContent="Codex metadata missing for "+(expected-rows.length)+" observed chat(s).";}
    else{host.className="note";host.textContent="Last-observed log state; no running process is verified.";}
  }
  renderTable([
    {key:"icons",label:"",icons:true},
    {key:"title",label:"chat"},
    {key:"model",label:"model"},
    {key:"project",label:"project",fmt:function(v){return v?String(v):"-";}},
    {key:"cwd",label:"cwd",fmt:function(v){return v?String(v):"-";}},
    {key:"branch",label:"branch",fmt:function(v){return v?String(v):"-";}},
    {key:"stateLabel",label:"state"},
    {key:"_utc",label:"last activity",fmt:function(v,row){return row.lastActivity;}},
    {key:"tokens",label:"thread tokens",num:true,fmt:function(v,row){return row&&row.tokensKnown===true&&v!==null&&v!==undefined?fmt(v):"unknown";}}
  ],rows,"codex-chats-table",undefined,undefined,25);
}
if(typeof activeTab==="undefined"||activeTab==="agents"){renderCodexChats();}
'@
}
