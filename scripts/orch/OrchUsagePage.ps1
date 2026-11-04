# OrchUsagePage.ps1 - one self-contained HTML page; no network, no external assets.
# Data goes in as JSON, never as HTML: a stray "</script>" or quote must not break the page.

function Format-OrchUsageNumber {
    param($Value)
    $n = 0.0
    if ($null -eq $Value) { return '0' }
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$n)) { return '0' }
    if ([math]::Abs($n) -ge 1000000000) { return ($n / 1000000000.0).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'B' }
    if ([math]::Abs($n) -ge 1000000) { return ($n / 1000000.0).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'M' }
    if ([math]::Abs($n) -ge 1000) { return ($n / 1000.0).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'K' }
    return $n.ToString('0', [Globalization.CultureInfo]::InvariantCulture)
}

function Format-OrchUsageMoney {
    param([double] $Value)
    return '$' + $Value.ToString('0.0000', [Globalization.CultureInfo]::InvariantCulture)
}

function New-OrchUsageTotalsZero {
    return [ordered]@{ input = [long]0; cacheWrite = [long]0; cacheRead = [long]0; output = [long]0; total = [long]0; messages = [long]0 }
}

function Add-OrchUsageDayTotals {
    param($Sum, $Row)
    foreach ($n in @('input', 'cacheWrite', 'cacheRead', 'output', 'messages')) {
        $Sum[$n] = [long]$Sum[$n] + [long]$Row.$n
    }
    $Sum.total = [long]$Sum.input + [long]$Sum.cacheWrite + [long]$Sum.cacheRead + [long]$Sum.output
}

function Get-OrchUsageProviderWindow {
    param($Days, [string] $Provider, [string] $FromDate)
    $sum = New-OrchUsageTotalsZero
    foreach ($d in @($Days)) {
        if ([string]$d.provider -ne $Provider) { continue }
        if (-not [string]::IsNullOrWhiteSpace($FromDate) -and [string]$d.date -lt $FromDate) { continue }
        Add-OrchUsageDayTotals $sum $d
    }
    $sum.cacheReadShare = 0.0
    if ([long]$sum.total -gt 0) {
        $sum.cacheReadShare = [math]::Round(100.0 * [double]$sum.cacheRead / [double]$sum.total, 1)
    }
    return $sum
}

function Get-OrchUsageViewData {
    param([string] $Root, $Totals, $Now, [string] $Since, [string] $By)
    $names = Read-OrchUsageNames $Root
    $prices = Read-OrchUsagePrices $Root
    $today = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $weekFrom = (Get-Date).Date.AddDays(-6).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $fromDay = $Since
    $days = @()
    foreach ($d in @($Totals.days)) {
        if (-not [string]::IsNullOrWhiteSpace($fromDay) -and [string]$d.date -lt $fromDay) { continue }
        $days += $d
    }
    $sessions = @()
    foreach ($s in @($Totals.sessions)) {
        $lastDay = Get-OrchUsageLocalDay ([string]$s.last)
        if (-not [string]::IsNullOrWhiteSpace($fromDay) -and -not [string]::IsNullOrWhiteSpace($lastDay) -and $lastDay -lt $fromDay) { continue }
        $name = Get-OrchUsageSessionName $s $names
        $sessions += [pscustomobject]@{
            id = [string]$s.id; name = $name; project = [string]$s.project; branch = [string]$s.branch
            last = [string]$s.last; messages = [long]$s.messages; input = [long]$s.input
            cacheWrite = [long]$s.cacheWrite; cacheRead = [long]$s.cacheRead; output = [long]$s.output
            thinking = [long]$s.thinking; total = [long]$s.total; cacheReadShare = [double]$s.cacheReadShare
        }
    }
    $sessions = @($sessions | Sort-Object total -Descending)
    if ($sessions.Count -gt 100) { $sessions = @($sessions[0..99]) }
    $runs = @()
    foreach ($r in @($Totals.runs)) {
        if (-not [string]::IsNullOrWhiteSpace($fromDay) -and [string]$r.start.Substring(0, [Math]::Min(10, [string]$r.start.Length)) -lt $fromDay) { continue }
        $cost = $null
        if ($null -ne $prices) {
            # Cache writes are billed at the input rate: prices.json has no cacheWrite field.
            $cost = ([double]$r.input * $prices.input + [double]$r.cacheWrite * $prices.input +
                [double]$r.cacheRead * $prices.cacheRead + [double]$r.output * $prices.output) / 1000000.0
        }
        $runs += [pscustomobject]@{
            folder = [string]$r.folder; brief = [string]$r.brief; kind = [string]$r.kind
            start = [string]$r.start; elapsed = $r.elapsed; exit = $r.exit; status = [string]$r.status
            input = [long]$r.input; cacheWrite = [long]$r.cacheWrite; cacheRead = [long]$r.cacheRead
            output = [long]$r.output; total = [long]$r.total; steps = [long]$r.steps; cost = $cost
        }
    }
    $runs = @($runs | Sort-Object start -Descending)
    if ($runs.Count -gt 200) { $runs = @($runs[0..199]) }
    $finished = @($runs | Where-Object { $null -ne $_.exit })
    $passed = @($finished | Where-Object { [int]$_.exit -eq 0 })
    $runSeconds = 0.0
    foreach ($r in $finished) { if ($null -ne $r.elapsed) { $runSeconds += [double]$r.elapsed } }
    $runTokens = [long]0
    $runCost = 0.0
    foreach ($r in $runs) {
        $runTokens += [long]$r.total
        if ($null -ne $r.cost) { $runCost += [double]$r.cost }
    }
    $rate = 0.0
    if ($finished.Count -gt 0) { $rate = [math]::Round(100.0 * $passed.Count / $finished.Count, 1) }
    $runStats = [ordered]@{
        count = $runs.Count; finished = $finished.Count; passed = $passed.Count
        passRate = $rate; tokens = $runTokens; seconds = [math]::Round($runSeconds, 1)
        cost = $(if ($null -eq $prices) { $null } else { [math]::Round($runCost, 4) })
    }
    $checks = $Totals.checks
    $checkView = [ordered]@{
        available = $false; todayRuns = 0; todayPassRuns = 0; todayFailRuns = 0; totalRecords = 0
    }
    if ($null -ne $checks) {
        $checkView.available = [bool]$checks.available
        $checkView.todayRuns = [int]$checks.todayRuns
        $checkView.todayPassRuns = [int]$checks.todayPassRuns
        $checkView.todayFailRuns = [int]$checks.todayFailRuns
        $checkView.totalRecords = [int]$checks.totalRecords
    }
    $todayClaude = Get-OrchUsageProviderWindow $days 'claude' $today
    $todayDeepSeek = Get-OrchUsageProviderWindow $days 'deepseek' $today
    $weekClaude = Get-OrchUsageProviderWindow $days 'claude' $weekFrom
    $weekDeepSeek = Get-OrchUsageProviderWindow $days 'deepseek' $weekFrom
    $bookings = @(($Totals.bookings | Select-Object -Last 100))
    $priceView = $null
    if ($null -ne $prices) {
        $priceView = [ordered]@{ input = $prices.input; cacheRead = $prices.cacheRead; output = $prices.output }
    }
    return [ordered]@{
        generatedUtc = (Get-OrchUtc); staleAfterSeconds = 60; catchingUp = [bool]$Totals.catchingUp
        since = $Since; by = $By; names = $names; prices = $priceView
        today = $today; days = @($days); sessions = @($sessions); runs = @($runs)
        runStats = $runStats; bookings = @($bookings); checks = $checkView
        tokens = [ordered]@{
            todayClaude = $todayClaude; todayDeepSeek = $todayDeepSeek
            weekClaude = $weekClaude; weekDeepSeek = $weekDeepSeek
        }
        now = $Now
    }
}

$script:OrchUsageHtml = @'
<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>orch usage</title>
<style>
:root{color-scheme:light;--surface-1:#fcfcfb;--page:#f9f9f7;--ink:#0b0b0b;--ink-2:#52514e;--muted:#898781;--grid:#e1e0d9;--axis:#c3c2b7;--border:rgba(11,11,11,.10);--series-1:#2a78d6;--series-2:#eb6834;--series-3:#1baf7a;--series-4:#eda100;--good:#0ca30c;--warn:#fab219;--bad:#d03b3b;--surface-2:#f0efec}
@media (prefers-color-scheme:dark){:root:where(:not([data-theme="light"])){color-scheme:dark;--surface-1:#1a1a19;--page:#0d0d0d;--ink:#f0efec;--ink-2:#c3c2b7;--muted:#898781;--grid:#2c2c2a;--axis:#383835;--border:rgba(255,255,255,.10);--series-1:#3987e5;--series-2:#d95926;--series-3:#199e70;--series-4:#c98500;--surface-2:#383835}}
:root[data-theme="dark"]{color-scheme:dark;--surface-1:#1a1a19;--page:#0d0d0d;--ink:#f0efec;--ink-2:#c3c2b7;--muted:#898781;--grid:#2c2c2a;--axis:#383835;--border:rgba(255,255,255,.10);--series-1:#3987e5;--series-2:#d95926;--series-3:#199e70;--series-4:#c98500;--surface-2:#383835}
*{box-sizing:border-box}html{background:var(--page)}body{margin:0;background:var(--page);color:var(--ink);font:14px/1.45 system-ui,-apple-system,"Segoe UI",sans-serif}main{max-width:1180px;margin:0 auto;padding:0 22px 64px}header{max-width:1180px;margin:0 auto;padding:22px 22px 8px;display:flex;gap:15px;align-items:baseline;flex-wrap:wrap}h1{font-size:22px;margin:0;font-weight:650}.stamp{color:var(--ink-2);font-size:12px}.stale{margin-left:8px;border:1px solid var(--bad);color:var(--bad);border-radius:99px;padding:1px 8px;font-weight:600}.stale[hidden]{display:none}.spacer{flex:1}.theme{border:1px solid var(--border);background:var(--surface-1);color:var(--ink-2);border-radius:8px;padding:6px 10px;cursor:pointer;font:inherit;font-size:12px}.section{background:var(--surface-1);border:1px solid var(--border);border-radius:12px;margin:14px 0;padding:0 18px 16px}details.section>summary{cursor:pointer;font-weight:650;font-size:15px;padding:15px 0 8px;list-style:none}details.section>summary::-webkit-details-marker{display:none}details.section>summary::before{content:"▸";display:inline-block;width:18px;color:var(--muted);transition:transform .12s}details.section[open]>summary::before{transform:rotate(90deg)}.rows{display:flex;flex-direction:column}.row{display:grid;grid-template-columns:120px 1fr auto;gap:10px;padding:8px 0;border-top:1px solid var(--grid);align-items:center}.row:first-child{border-top:0}.row .k{color:var(--muted);font-size:12px}.row .v{min-width:0;overflow-wrap:anywhere}.row .when{color:var(--muted);font-size:12px;white-space:nowrap}.badge{display:inline-flex;align-items:center;gap:5px;border:1px solid var(--border);border-radius:99px;padding:1px 8px;font-size:12px;color:var(--ink-2);white-space:nowrap}.badge.good{border-color:var(--good)}.badge.warn{border-color:var(--warn)}.badge.bad{border-color:var(--bad)}.empty{color:var(--muted);padding:8px 0}.grid4{display:grid;grid-template-columns:repeat(auto-fit,minmax(240px,1fr));gap:12px}.tile{border:1px solid var(--grid);border-radius:10px;padding:14px 15px;background:var(--surface-1)}.tile h3{font-size:12px;color:var(--ink-2);margin:0 0 6px;font-weight:600}.stat-value{font-size:40px;line-height:1.1;font-weight:650;letter-spacing:-.02em;margin:0 0 3px}.sub{color:var(--muted);font-size:12px}.split{display:grid;grid-template-columns:1fr auto;gap:3px 12px;margin-top:10px;font-size:12px}.split .n{text-align:right;font-variant-numeric:tabular-nums}.share{margin-top:8px;color:var(--ink-2);font-size:12px}.chart-wrap{margin-top:10px}.chart{width:100%;height:auto;display:block;overflow:visible}.gridline{stroke:var(--grid);stroke-width:1}.axis{stroke:var(--axis);stroke-width:1}.tick{fill:var(--muted);font-size:10px;font-variant-numeric:tabular-nums}.seg{stroke:var(--surface-1);stroke-width:2}.hit{fill:transparent;cursor:pointer;outline:none}.hit:focus{fill:rgba(42,120,214,.06)}.legend{display:flex;gap:14px;flex-wrap:wrap;color:var(--ink-2);font-size:12px;margin:8px 0 0}.key{display:inline-block;width:10px;height:10px;border-radius:2px;margin-right:5px;vertical-align:middle}.chart-title{font-weight:650;margin:12px 0 0}.table-view{margin-top:10px}.table-view summary{cursor:pointer;color:var(--ink-2);font-size:12px}.table-scroll{overflow:auto;margin-top:10px}table{border-collapse:collapse;width:100%;font-size:12px}th,td{text-align:left;padding:7px 8px;border-top:1px solid var(--grid);vertical-align:top}th{color:var(--ink-2);font-weight:600;white-space:nowrap}td.num,th.num{text-align:right;font-variant-numeric:tabular-nums}.sort{font:inherit;color:inherit;background:none;border:0;padding:0;cursor:pointer}.sort:hover{text-decoration:underline}.runs{display:grid;grid-template-columns:repeat(auto-fit,minmax(120px,1fr));gap:10px;margin:8px 0}.metric{border-left:2px solid var(--series-1);padding-left:9px}.metric b{display:block;font-size:20px;font-weight:650}.metric span{color:var(--muted);font-size:11px}.tooltip{position:fixed;pointer-events:none;z-index:9;background:var(--surface-1);color:var(--ink);border:1px solid var(--border);border-radius:8px;padding:8px 10px;font-size:12px;box-shadow:0 5px 18px rgba(0,0,0,.18);max-width:280px}.tooltip[hidden]{display:none}.tip-date{color:var(--ink-2);margin-bottom:5px}.tip-row{display:flex;gap:10px;justify-content:space-between}.tip-row b{font-variant-numeric:tabular-nums}.kline{display:inline-block;width:12px;height:2px;vertical-align:middle;margin-right:5px}.note{color:var(--muted);font-size:12px;margin-top:6px}@media(max-width:640px){.row{grid-template-columns:95px 1fr}.row .when{display:none}.stat-value{font-size:32px}}
</style>
</head>
<body>
<header>
<h1>orch usage</h1>
<div class="stamp">updated <span id="updated">-</span><span id="stale" class="stale" hidden>stale</span></div>
<div class="spacer"></div>
<button class="theme" id="theme" type="button">theme</button>
</header>
<main>
<details class="section" id="now" open>
<summary>Running now</summary>
<div id="now-body"></div>
</details>
<details class="section" id="stopped">
<summary id="stopped-title">Stopped without a report (last 24 h)</summary>
<div id="stopped-body"></div>
</details>
<details class="section" id="today" open>
<summary>Today and last 7 days</summary>
<div class="grid4" id="tiles"></div>
<p class="note">Days use the machine's local date and time zone.</p>
</details>
<details class="section" id="charts" open>
<summary>Tokens per day</summary>
<div id="chart-claude"><svg viewBox="0 0 820 270" aria-hidden="true"></svg></div>
<div id="chart-deepseek"><svg viewBox="0 0 820 270" aria-hidden="true"></svg></div>
<p class="note">Each provider has its own scale. Stacked segments are input, cache write, cache read and output.</p>
</details>
<details class="section" id="chats" open>
<summary>Top chats by tokens</summary>
<div class="table-scroll"><table id="sessions-table"></table></div>
</details>
<details class="section" id="runs" open>
<summary>DeepSeek runs</summary>
<div class="runs" id="run-metrics"></div>
<div class="table-scroll"><table id="runs-table"></table></div>
</details>
<details class="section" id="queue" open>
<summary>Editor queue</summary>
<div class="table-scroll"><table id="queue-table"></table></div>
</details>
<details class="section" id="checks" open>
<summary>Checks</summary>
<div id="checks-body"></div>
</details>
</main>
<div class="tooltip" id="tip" hidden></div>
<script type="application/json" id="usage-data">__DATA__</script>
<script>
(function(){
"use strict";
var DATA = JSON.parse(document.getElementById("usage-data").textContent);
var NS = "http" + ":" + "/" + "/www.w3.org/2000/svg";
var TYPES = [["input","input","--series-1"],["cacheWrite","cache write","--series-2"],["cacheRead","cache read","--series-3"],["output","output","--series-4"]];
function el(tag, cls, text){var e=document.createElement(tag);if(cls){e.className=cls;}if(text!==undefined){e.textContent=String(text);}return e;}
function fmt(n){n=Number(n||0);if(Math.abs(n)>=1e9){return (n/1e9).toFixed(1)+"B";}if(Math.abs(n)>=1e6){return (n/1e6).toFixed(1)+"M";}if(Math.abs(n)>=1e3){return (n/1e3).toFixed(1)+"K";}return String(Math.round(n));}
function fmt1(n){return Number(n||0).toLocaleString(undefined,{maximumFractionDigits:1});}
function money(n){return "$"+Number(n||0).toFixed(4);}
function fmtElapsed(v){
  if(v===null||v===undefined||isNaN(Number(v))){return "-";}
  var n=Number(v);
  if(n>86400){var d=Math.floor(n/86400);var h=Math.floor((n%86400)/3600);return d+"d "+h+"h";}
  if(n>3600){var hh=Math.floor(n/3600);var m=Math.floor((n%3600)/60);return hh+"h "+m+"m";}
  return n.toFixed(1)+"s";
}
function ssGet(k){try{return window.sessionStorage.getItem(k);}catch(e){return null;}}
function ssSet(k,v){try{window.sessionStorage.setItem(k,v);}catch(e){}}
function saveState(){
  try{
    var open={};var ds=document.querySelectorAll("details[id]");
    for(var i=0;i<ds.length;i++){open[ds[i].id]=ds[i].open;}
    ssSet("orchUsageOpen",JSON.stringify(open));
    ssSet("orchUsageScroll",String(window.scrollY||0));
  }catch(e){}
}
function restoreState(){
  try{
    var raw=ssGet("orchUsageOpen");
    if(raw){var open=JSON.parse(raw);var ds=document.querySelectorAll("details[id]");for(var i=0;i<ds.length;i++){if(Object.prototype.hasOwnProperty.call(open,ds[i].id)){ds[i].open=!!open[ds[i].id];}}}
    var y=parseInt(ssGet("orchUsageScroll")||"0",10);if(y>0){window.scrollTo(0,y);}
  }catch(e){}
}
function row(kind,label,text,when,badge,cls){
  var r=el("div","row");
  r.appendChild(el("div","k",label));
  var v=el("div","v");v.appendChild(document.createTextNode(text||""));
  if(badge){var b=el("span","badge "+(cls||""));b.textContent=badge;v.appendChild(document.createTextNode(" "));v.appendChild(b);}
  r.appendChild(v);r.appendChild(el("div","when",when||""));return r;
}
function renderNow(){
  var box=document.getElementById("now-body");box.textContent="";
  var group=el("div","rows");
  var cl=DATA.now.claude||[];
  if(!cl.length){group.appendChild(el("div","empty","No Claude session working or waiting on a tool call."));}
  for(var i=0;i<cl.length;i++){
    var c=cl[i];var badge=c.status==="working"?"● writing":"◌ awaiting tool";
    var cls=c.status==="working"?"good":"warn";
    group.appendChild(row("claude",c.name,c.project+(c.branch?" · "+c.branch:"")+(c.cwd?" · "+c.cwd:""),fmtElapsed(c.ageSeconds)+" ago",badge,cls));
  }
  var ds=DATA.now.deepseek||[];
  for(var j=0;j<ds.length;j++){
    var d=ds[j];
    var elapsed=d.elapsedSeconds===null?"":fmtElapsed(d.elapsedSeconds);
    group.appendChild(row("deepseek",d.kind+" · "+d.brief,(d.pid?"pid "+d.pid:"")+" · "+d.folder,elapsed,"● running","good"));
  }
  var ed=DATA.now.editor||{};
  var holder=ed.holder?ed.holder.owner+" on "+ed.holder.id:"no holder";
  var holds=(ed.holds||[]).map(function(h){return h.name+" ("+h.reason+")";}).join(", ")||"no holds";
  group.appendChild(row("editor","editor",holder+" · "+holds,"processes "+fmt1(ed.processCount),""));
  var job=ed.job||{};
  if(job.running){group.appendChild(row("editor","current job",job.job||"(unnamed)","running "+fmtElapsed(job.elapsedSeconds),"● running","good"));}
  else if(job.available){group.appendChild(row("editor","current job",job.job||"(none)","not running",""));}
  var bp=DATA.now.blender||{count:0,starts:[]};var pp=DATA.now.player||{count:0,starts:[]};
  group.appendChild(row("process","Blender / player",bp.count+" / "+pp.count,(bp.starts||[]).concat(pp.starts||[]).join(", "),""));
  var q=DATA.now.queue||[];
  if(!q.length){group.appendChild(row("queue","next bookings","(none)","",""));}
  for(var k=0;k<q.length;k++){group.appendChild(row("queue","next booking",q[k].booking+" · "+q[k].kind+" · "+q[k].owner,q[k].id,""));}
  var dec=DATA.now.decisions||[];
  if(!dec.length){group.appendChild(row("queue","open decisions","(none)","",""));}
  for(var m=0;m<dec.length;m++){group.appendChild(row("queue","open decision",dec[m].question,dec[m].id,""));}
  box.appendChild(group);
}
function renderStopped(){
  var box=document.getElementById("stopped-body");box.textContent="";
  var s=DATA.now.stopped||{hours:24,recent:[],olderCount:0,oldest:""};
  document.getElementById("stopped-title").textContent="Stopped without a report (last "+Number(s.hours||24)+" h)";
  var group=el("div","rows");
  var recent=s.recent||[];
  for(var i=0;i<recent.length;i++){
    var d=recent[i];
    group.appendChild(row("deepseek",d.kind+" · "+d.brief,(d.pid?"pid "+d.pid:"")+" · "+d.folder,fmtElapsed(d.elapsedSeconds),"⚠ stopped without report","bad"));
  }
  if(Number(s.olderCount||0)>0){
    group.appendChild(row("deepseek","stopped",Number(s.olderCount)+" older runs stopped without report (oldest "+(s.oldest||"?")+")","",""));
  }
  if(group.childNodes.length){box.appendChild(group);}
}
function tile(title,sum,label){
  var t=el("div","tile");t.appendChild(el("h3",null,title));t.appendChild(el("p","stat-value",fmt(sum.total)));
  t.appendChild(el("div","sub",label+" · "+fmt1(sum.messages)+" steps/messages"));
  var sp=el("div","split");
  var rows=[["input",sum.input],["cache write",sum.cacheWrite],["cache read",sum.cacheRead],["output",sum.output]];
  for(var i=0;i<rows.length;i++){sp.appendChild(el("span",null,rows[i][0]));sp.appendChild(el("span","n",fmt(rows[i][1])));}
  t.appendChild(sp);t.appendChild(el("div","share","cache-read share "+fmt1(sum.cacheReadShare)+"%"));
  return t;
}
function renderTiles(){
  var box=document.getElementById("tiles");box.textContent="";
  var tok=DATA.tokens||{};
  box.appendChild(tile("Claude · today",tok.todayClaude||{total:0,input:0,cacheWrite:0,cacheRead:0,output:0,messages:0,cacheReadShare:0},"Claude tokens"));
  box.appendChild(tile("DeepSeek · today",tok.todayDeepSeek||{total:0,input:0,cacheWrite:0,cacheRead:0,output:0,messages:0,cacheReadShare:0},"DeepSeek tokens"));
  box.appendChild(tile("Claude · last 7 days",tok.weekClaude||{total:0,input:0,cacheWrite:0,cacheRead:0,output:0,messages:0,cacheReadShare:0},"Claude tokens"));
  box.appendChild(tile("DeepSeek · last 7 days",tok.weekDeepSeek||{total:0,input:0,cacheWrite:0,cacheRead:0,output:0,messages:0,cacheReadShare:0},"DeepSeek tokens"));
  if(!DATA.prices){var n=el("div","note","DeepSeek price not set (usage\\prices.json). Claude is tokens only.");box.appendChild(n);}
}
function svgEl(tag,attrs){var e=document.createElementNS(NS,tag);for(var k in attrs){if(Object.prototype.hasOwnProperty.call(attrs,k)){e.setAttribute(k,attrs[k]);}}return e;}
function cleanMax(v){if(v<=0){return 1;}var p=Math.pow(10,Math.floor(Math.log(v)/Math.LN10));var n=v/p;if(n<=1){return p;}if(n<=2){return 2*p;}if(n<=5){return 5*p;}return 10*p;}
function roundedTop(x,y,w,h){
  var r=Math.min(4,w/2,Math.max(0,h));
  return "M"+x+","+(y+h)+" L"+x+","+(y+r)+" Q"+x+","+y+" "+(x+r)+","+y+" L"+(x+w-r)+","+y+" Q"+(x+w)+","+y+" "+(x+w)+","+(y+r)+" L"+(x+w)+","+(y+h)+" Z";
}
function renderChart(provider,hostId){
  var host=document.getElementById(hostId);host.textContent="";
  var by={};var all=DATA.days||[];
  for(var i=0;i<all.length;i++){if(all[i].provider===provider){by[all[i].date]=all[i];}}
  var dates=Object.keys(by).sort();if(dates.length>30){dates=dates.slice(dates.length-30);}
  var title=el("div","chart-title",provider==="claude"?"Claude tokens per day":"DeepSeek tokens per day");host.appendChild(title);
  if(!dates.length){host.appendChild(el("div","empty","No data in this range."));return;}
  var W=820,H=270,L=58,R=18,T=18,B=38,pw=W-L-R,ph=H-T-B;
  var max=0;
  for(var a=0;a<dates.length;a++){var d=by[dates[a]];max=Math.max(max,d.input+d.cacheWrite+d.cacheRead+d.output);}
  var top=cleanMax(max),svg=svgEl("svg",{viewBox:"0 0 "+W+" "+H,class:"chart",role:"img","aria-label":title.textContent});
  for(var t=0;t<=4;t++){var val=top*t/4;var y=T+ph-(ph*t/4);svg.appendChild(svgEl("line",{x1:L,y1:y,x2:W-R,y2:y,class:"gridline"}));var tx=svgEl("text",{x:L-8,y:y+3,class:"tick","text-anchor":"end"});tx.textContent=fmt(val);svg.appendChild(tx);}
  svg.appendChild(svgEl("line",{x1:L,y1:T+ph,x2:W-R,y2:T+ph,class:"axis"}));
  var band=pw/dates.length,bw=Math.min(24,Math.max(4,band*.62));
  var tip=document.getElementById("tip");
  function showTip(ev,date){
    var d=by[date];tip.textContent="";tip.appendChild(el("div","tip-date",date));
    for(var z=0;z<TYPES.length;z++){var rowEl=el("div","tip-row");var lab=el("span");var key=el("span","kline");key.style.background="var("+TYPES[z][2]+")";lab.appendChild(key);lab.appendChild(document.createTextNode(TYPES[z][1]));var num=el("b",null,fmt(d[TYPES[z][0]]));rowEl.appendChild(lab);rowEl.appendChild(num);tip.appendChild(rowEl);}
    var tot=el("div","tip-row");tot.appendChild(el("span",null,"total"));tot.appendChild(el("b",null,fmt(d.input+d.cacheWrite+d.cacheRead+d.output)));tip.appendChild(tot);
    tip.hidden=false;var x=ev&&ev.clientX?ev.clientX:10;var y=ev&&ev.clientY?ev.clientY:10;tip.style.left=Math.min(window.innerWidth-300,x+12)+"px";tip.style.top=Math.min(window.innerHeight-170,y+12)+"px";
  }
  function hideTip(){tip.hidden=true;}
  for(var b=0;b<dates.length;b++){
    (function(date,b){
      var d=by[date],x=L+b*band+(band-bw)/2,bottom=T+ph,acc=0;
      var g=svgEl("g",{tabindex:"0",role:"img","aria-label":date});
      var hit=svgEl("rect",{x:L+b*band,y:T,width:band,height:ph,class:"hit"});g.appendChild(hit);
      for(var s=0;s<TYPES.length;s++){
        var v=Number(d[TYPES[s][0]]||0);if(v<=0){continue;}var h=ph*v/top;var y2=bottom-h-acc;var hh=Math.max(0,h-(s<TYPES.length-1?2:0));if(hh<=0){continue;}
        var seg=s===TYPES.length-1?svgEl("path",{d:roundedTop(x,y2,bw,hh),fill:"var("+TYPES[s][2]+")",class:"seg"}):svgEl("rect",{x:x,y:y2,width:bw,height:hh,fill:"var("+TYPES[s][2]+")",class:"seg"});
        g.appendChild(seg);acc+=h;
      }
      hit.addEventListener("pointermove",function(ev){showTip(ev,date);});hit.addEventListener("pointerleave",hideTip);
      hit.addEventListener("focus",function(ev){showTip(ev,date);});hit.addEventListener("blur",hideTip);
      svg.appendChild(g);
    })(dates[b],b);
    if(b===0||b===dates.length-1||b%Math.ceil(dates.length/8)===0){var lab=svgEl("text",{x:L+b*band+band/2,y:H-14,class:"tick","text-anchor":"middle"});lab.textContent=dates[b].slice(5);svg.appendChild(lab);}
  }
  host.appendChild(svg);
  var legend=el("div","legend");
  for(var q=0;q<TYPES.length;q++){var item=el("span");var sw=el("span","key");sw.style.background="var("+TYPES[q][2]+")";item.appendChild(sw);item.appendChild(document.createTextNode(TYPES[q][1]));legend.appendChild(item);}
  host.appendChild(legend);
  var det=el("details","table-view");det.appendChild(el("summary",null,"Table view"));
  var scroll=el("div","table-scroll"),table=el("table"),head=el("tr");
  ["date","input","cache write","cache read","output","total"].forEach(function(h,ix){head.appendChild(el("th",ix>0?"num":"",h));});table.appendChild(head);
  for(var r=0;r<dates.length;r++){var rd=by[dates[r]],tr=el("tr");[rd.date,rd.input,rd.cacheWrite,rd.cacheRead,rd.output,rd.input+rd.cacheWrite+rd.cacheRead+rd.output].forEach(function(v,ix){tr.appendChild(el("td",ix>0?"num":"",ix>0?fmt(v):v));});table.appendChild(tr);}
  scroll.appendChild(table);det.appendChild(scroll);host.appendChild(det);
}
function renderTable(headers,rows,id){
  var table=document.getElementById(id);table.textContent="";var thead=el("thead"),tr=el("tr");
  for(var i=0;i<headers.length;i++){var th=el("th",headers[i].num?"num":"");var btn=el("button","sort",headers[i].label);btn.type="button";btn.setAttribute("data-key",headers[i].key);th.appendChild(btn);tr.appendChild(th);}
  thead.appendChild(tr);table.appendChild(thead);var tb=el("tbody");
  for(var r=0;r<rows.length;r++){var rowEl=el("tr");for(var c=0;c<headers.length;c++){var td=el("td",headers[c].num?"num":"");td.textContent=headers[c].fmt?headers[c].fmt(rows[r][headers[c].key],rows[r]):String(rows[r][headers[c].key]===null||rows[r][headers[c].key]===undefined?"-":rows[r][headers[c].key]);rowEl.appendChild(td);}tb.appendChild(rowEl);}
  table.appendChild(tb);
  var sortKey=null,dir=1;
  table.querySelectorAll("button.sort").forEach(function(btn){btn.addEventListener("click",function(){var key=btn.getAttribute("data-key");dir=(sortKey===key)?-dir:1;sortKey=key;rows.sort(function(a,b){var x=a[key],y=b[key];if(x===null||x===undefined){x="";}if(y===null||y===undefined){y="";}if(typeof x==="number"&&typeof y==="number"){return (x-y)*dir;}return String(x).localeCompare(String(y))*dir;});renderTable(headers,rows,id);});});
}
function renderSessions(){
  var h=[{key:"name",label:"chat"},{key:"project",label:"project"},{key:"branch",label:"branch"},{key:"messages",label:"messages",num:true,fmt:fmt1},{key:"input",label:"input",num:true,fmt:fmt},{key:"cacheWrite",label:"cache write",num:true,fmt:fmt},{key:"cacheRead",label:"cache read",num:true,fmt:fmt},{key:"output",label:"output",num:true,fmt:fmt},{key:"total",label:"total",num:true,fmt:fmt}];
  renderTable(h,DATA.sessions.slice(),"sessions-table");
}
function renderRuns(){
  var stats=DATA.runStats||{};
  var box=document.getElementById("run-metrics");box.textContent="";
  var metrics=[["runs",fmt1(stats.count)],["pass rate",fmt1(stats.passRate)+"%"],["tokens",fmt(stats.tokens)],["time",fmtElapsed(stats.seconds)]];
  if(stats.cost!==null&&stats.cost!==undefined){metrics.push(["price",money(stats.cost)]);}
  metrics.forEach(function(p){var m=el("div","metric");m.appendChild(el("b",null,p[1]));m.appendChild(el("span",null,p[0]));box.appendChild(m);});
  var h=[{key:"brief",label:"brief"},{key:"kind",label:"lab/live"},{key:"start",label:"start"},{key:"elapsed",label:"time",num:true,fmt:function(v){return fmtElapsed(v);}},{key:"total",label:"tokens",num:true,fmt:fmt},{key:"steps",label:"steps",num:true,fmt:fmt1},{key:"status",label:"status"},{key:"cost",label:"price",num:true,fmt:function(v){return v===null?"price not set":money(v);}}];
  renderTable(h,DATA.runs.slice(),"runs-table");
}
function renderQueue(){
  var h=[{key:"id",label:"booking"},{key:"booking",label:"what"},{key:"owner",label:"owner"},{key:"state",label:"state"},{key:"waitSeconds",label:"book→go",num:true,fmt:function(v){return fmtElapsed(v);}},{key:"holdSeconds",label:"go→release",num:true,fmt:function(v){return fmtElapsed(v);}}];
  renderTable(h,DATA.bookings.slice(),"queue-table");
}
function renderChecks(){
  var box=document.getElementById("checks-body");box.textContent="";
  var c=DATA.checks||{};
  if(!c.available){box.appendChild(el("div","empty","No results ledger at this state root."));return;}
  var line=el("div","rows");
  line.appendChild(row("checks","checks today","run "+fmt1(c.todayRuns)+" · pass "+fmt1(c.todayPassRuns)+" · fail "+fmt1(c.todayFailRuns),"",""));
  line.appendChild(row("checks","ledger records",fmt1(c.totalRecords)+" records","",""));
  box.appendChild(line);
}
function markStale(){
  var made=Date.parse(DATA.generatedUtc||"");var age=isNaN(made)?0:(Date.now()-made)/1000;var s=document.getElementById("stale");
  if(age>DATA.staleAfterSeconds){s.hidden=false;s.textContent="stale · "+Math.round(age)+"s";}else{s.hidden=true;}
}
function initTheme(){
  var saved=ssGet("orchUsageTheme");if(saved){document.documentElement.setAttribute("data-theme",saved);}
  document.getElementById("theme").addEventListener("click",function(){var cur=document.documentElement.getAttribute("data-theme");if(!cur){cur=window.matchMedia&&window.matchMedia("(prefers-color-scheme: dark)").matches?"dark":"light";}var next=cur==="dark"?"light":"dark";document.documentElement.setAttribute("data-theme",next);ssSet("orchUsageTheme",next);});
}
document.getElementById("updated").textContent=DATA.generatedUtc.replace("T"," ").replace("Z"," UTC");
initTheme();renderNow();renderStopped();renderTiles();renderChart("claude","chart-claude");renderChart("deepseek","chart-deepseek");renderSessions();renderRuns();renderQueue();renderChecks();restoreState();markStale();
document.querySelectorAll("details[id]").forEach(function(d){d.addEventListener("toggle",saveState);});
window.addEventListener("scroll",function(){try{ssSet("orchUsageScroll",String(window.scrollY||0));}catch(e){}},{passive:true});
setInterval(markStale,5000);
setInterval(function(){saveState();window.location.reload();},15000);
})();
</script>
</body>
</html>
'@

function Write-OrchUsagePage {
    param([string] $Root, $Totals, $Now, [string] $Since, [string] $By)
    $view = Get-OrchUsageViewData -Root $Root -Totals $Totals -Now $Now -Since $Since -By $By
    $json = ConvertTo-Json -InputObject $view -Depth 14 -Compress
    $json = $json.Replace('&', '\u0026').Replace('<', '\u003c').Replace('>', '\u003e')
    $json = $json.Replace(([string][char]0x2028), '\u2028').Replace(([string][char]0x2029), '\u2029')
    $html = $script:OrchUsageHtml.Replace('__DATA__', $json)
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($html)
    if ($bytes.Length -ge 2 * 1024 * 1024) {
        # Never let a long history break the browser: keep the page useful and small.
        $view.sessions = @($view.sessions | Select-Object -First 20)
        $view.runs = @($view.runs | Select-Object -First 50)
        $view.bookings = @($view.bookings | Select-Object -First 20)
        $json = ConvertTo-Json -InputObject $view -Depth 14 -Compress
        $json = $json.Replace('&', '\u0026').Replace('<', '\u003c').Replace('>', '\u003e')
        $html = $script:OrchUsageHtml.Replace('__DATA__', $json)
        $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($html)
    }
    if ($bytes.Length -ge 2 * 1024 * 1024) { Throw-Orch 4 'usage page would exceed 2 MB' }
    $usageDir = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($usageDir)) { $null = [IO.Directory]::CreateDirectory($usageDir) }
    $path = Join-Path $usageDir 'index.html'
    Write-OrchTextAtomic -Path $path -Text $html
    return [pscustomobject]@{ Path = $path; Bytes = $bytes.Length }
}
