<#
.SYNOPSIS
    Offline tests for the Chat view: sidebar order/nesting, hidden action menus, escaping,
    no network, static vs served composer, board order and hand-offs.
.DESCRIPTION
    Every must-detect check is run against a deliberately broken copy first, then the real
    page. No server is started and nothing outside the lab test-state is written.
#>
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-view-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
. (Join-Path $PSScriptRoot 'ChatViewFixture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatCss.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatRail.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatTopicsScript.ps1')
. (Join-Path $PSScriptRoot 'ChatMenuCss.ps1')
if (-not (Get-Command Get-OrchUsageIconCss -ErrorAction SilentlyContinue)) { function Get-OrchUsageIconCss { return '' } }
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageStyle.ps1')
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function New-ChatPage {
    param([switch] $ServerMode)
    $data = $(if ($ServerMode) { New-OrchChatViewFixture -ServerMode } else { New-OrchChatViewFixture })
    $html = Get-OrchUsageChatTabHtml -Data $data -IncludeData
    $css = $script:OrchUsagePageCss
    $js = Get-OrchUsageChatScript
    $page = '<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">'
    $page += '<title>ORCH / LAB - Chat</title><style>' + $css + '</style></head><body><div class="wrap">'
    $page += '<div class="tabs" role="tablist" aria-label="Sections"><button type="button" role="tab" id="tab-chat" data-tab="chat" aria-controls="panel-chat" aria-selected="true">Chat</button></div>'
    $page += $html + '</div><script>' + $js + '</script></body></html>'
    return [pscustomobject]@{ Data = $data; Html = $html; Css = $css; Js = $js; Page = $page }
}
function Copy-ChatPage($Page) {
    return [pscustomobject]@{ Data = $Page.Data; Html = $Page.Html; Css = $Page.Css; Js = $Page.Js; Page = $Page.Page }
}
function New-BrokenPage($Page, [string] $Old, [string] $New) {
    $b = Copy-ChatPage $Page
    $b.Html = $b.Html.Replace($Old, $New)
    $b.Page = $b.Page.Replace($Old, $New)
    return $b
}
function Get-ChatSidebar([string] $Html) {
    $m = [regex]::Match($Html, '(?s)<nav class="chat-groups".*?</nav>')
    if (-not $m.Success) { return '' }
    return $m.Value
}
function Get-ChatSidebarNames([string] $Html) {
    $names = @()
    foreach ($m in [regex]::Matches((Get-ChatSidebar $Html), 'data-chat-name="([^"]*)"')) { $names += $m.Groups[1].Value }
    return $names
}
function Get-ChatRow([string] $Html, [string] $Name) {
    return [regex]::Match($Html, '<button type="button" class="chat-row[^"]*"[^>]*data-chat-name="' + [regex]::Escape($Name) + '"[^>]*>')
}
function Get-ChatBoardStates([string] $Html) {
    $states = @()
    foreach ($m in [regex]::Matches($Html, 'data-chat-board="[^"]*" data-state="([^"]*)"')) { $states += $m.Groups[1].Value }
    return $states
}
function Get-ChatRail([string] $Html, [string] $Name) {
    return [regex]::Match($Html, '(?s)data-rail="' + [regex]::Escape($Name) + '".*?</section>')
}
function Get-ChatPinned([string] $Html) {
    $m = [regex]::Match($Html, '(?s)<section class="chat-pinned".*?</section>')
    if (-not $m.Success) { return '' }
    return $m.Value
}
function Get-ChatPinnedNames([string] $Html) {
    $names = @()
    foreach ($m in [regex]::Matches((Get-ChatPinned $Html), 'data-chat-name="([^"]*)"')) { $names += $m.Groups[1].Value }
    return $names
}
function Test-PinnedRoot([string] $Html) {
    $pinned = @(Get-ChatPinnedNames $Html)
    $ordinary = @(Get-ChatSidebarNames $Html)
    return ($pinned.Count -eq 1 -and [string]$pinned[0] -eq 'grandplan' -and $ordinary -notcontains 'grandplan')
}
function Test-GrandplanFirst([string] $Html) {
    return (Test-PinnedRoot $Html)
}
function Test-ChildNested([string] $Html) {
    $child = Get-ChatRow $Html 'wanted-police'
    $parent = Get-ChatRow $Html 'building-gen-lab'
    $deep = Get-ChatRow $Html 'police-props'
    if (-not $child.Success -or -not $parent.Success -or -not $deep.Success) { return $false }
    $childDepth = [regex]::Match($child.Value, 'data-depth="(\d+)"').Groups[1].Value
    $childParent = [regex]::Match($child.Value, 'data-parent="([^"]*)"').Groups[1].Value
    $deepParent = [regex]::Match($deep.Value, 'data-parent="([^"]*)"').Groups[1].Value
    $order = $Html.IndexOf($parent.Value) -lt $Html.IndexOf($child.Value)
    return ($childDepth -eq '2' -and $childParent -eq 'building-gen-lab' -and $deepParent -eq 'wanted-police' -and $order)
}
function Test-EscapedTitle([string] $Text) {
    $escaped = "Wanted Police &lt;script&gt;alert('x')&lt;/script&gt;"
    return ($Text.Contains($escaped) -and -not $Text.Contains("Wanted Police <script>alert('x')"))
}
function Test-NoExternal([string] $Text) {
    return (-not [regex]::IsMatch($Text, '(?i)https?://') -and -not [regex]::IsMatch($Text, '(?i)<script\s+src'))
}
function Test-StaticCopy($Page) {
    $m = [regex]::Match($Page.Html, 'id="chat-send">([^<]*)</button>')
    return ($m.Success -and $m.Groups[1].Value -eq 'Copy command' -and -not [bool]$Page.Data.chat.serverMode -and $Page.Js.Contains('orch chat '))
}
function Test-ServerSend($Page) {
    $m = [regex]::Match($Page.Html, 'id="chat-send">([^<]*)</button>')
    return ($m.Success -and $m.Groups[1].Value -eq 'Send' -and [bool]$Page.Data.chat.serverMode -and $Page.Js.Contains('chat-send'))
}
function Test-BoardOrder([string] $Html) {
    $states = @(Get-ChatBoardStates $Html)
    if ($states.Count -lt 3 -or $states -notcontains 'working' -or $states -notcontains 'idle') { return $false }
    $sawIdle = $false
    foreach ($s in $states) {
        if ($s -eq 'idle') { $sawIdle = $true }
        elseif (($s -eq 'working' -or $s -eq 'waiting') -and $sawIdle) { return $false }
    }
    return $true
}
function Test-RailHoldsDecisions([string] $Html) {
    $holds = Get-ChatRail $Html 'holds'
    $decisions = Get-ChatRail $Html 'decisions'
    if (-not $holds.Success -or -not $decisions.Success) { return $false }
    return ($holds.Value.Contains('bridge-launch') -and $holds.Value.Contains('daily budget pause') -and
        $decisions.Value.Contains('d-14') -and $decisions.Value.Contains('Should the jail use &lt;script&gt; markup?'))
}
function Test-Delegations($Page) {
    $section = Get-ChatRail $Page.Html 'delegations'
    if (-not $section.Success) { return $false }
    $refs = @()
    foreach ($m in [regex]::Matches($section.Value, 'data-chat-delegation="1" data-chat-ref="([^"]*)"')) { $refs += $m.Groups[1].Value }
    $known = @(Get-ChatSidebarNames $Page.Html)
    $allKnown = $refs.Count -eq 6
    foreach ($r in $refs) { if ([string]::IsNullOrWhiteSpace($r) -or $known -notcontains $r) { $allKnown = $false } }
    $escaped = $section.Value.Contains('Probe &lt;script&gt;delegated()&lt;/script&gt; wired')
    $raw = $section.Value.Contains('Probe <script>delegated()</script> wired')
    $click = $Page.Js.Contains('data-chat-delegation') -and $Page.Js -match 'selectThread\(ref,true\)'
    return ($allKnown -and $escaped -and -not $raw -and $click)
}
function Test-NoDelegations([string] $Html) {
    if ([string]::IsNullOrWhiteSpace($Html) -or $Html.Length -lt 1000) { return $false }
    return (-not $Html.Contains('data-rail="delegations"') -and -not $Html.Contains('chat-delegation') -and
        -not $Html.Contains('Hand-offs') -and $Html.Contains('data-rail="holds"'))
}
function Test-AllActionMenusHidden([string] $Html) {
    $tags = [regex]::Matches($Html, '<div\b[^>]*\bclass="chat-action-menu"[^>]*>')
    if ($tags.Count -ne 12) { return $false }
    foreach ($tag in $tags) {
        if (-not [regex]::IsMatch($tag.Value, '(?i)\shidden(?=\s|=|>|$)')) { return $false }
    }
    return $true
}
function Test-MustDetect([string] $Name, [scriptblock] $Good, [scriptblock] $Broken, [scriptblock] $Predicate) {
    $brokenPass = $false
    try { $brokenPass = [bool](& $Predicate (& $Broken)) } catch { $brokenPass = $false }
    $goodPass = $false
    try { $goodPass = [bool](& $Predicate (& $Good)) } catch { $goodPass = $false }
    Check ("must-detect: {0} (broken copy fails)" -f $Name) (-not $brokenPass)
    Check ("{0} (real copy passes)" -f $Name) $goodPass
}

$static = New-ChatPage
$server = New-ChatPage -ServerMode
Write-Text (Join-Path $StateRoot 'chat-page.html') $static.Page
Write-Text (Join-Path $StateRoot 'chat-page-server.html') $server.Page

Write-Host 'chat view: fixture shape, pinned root, transcript and header'
Check 'one pinned root plus eleven filtered systems' ((@(Get-ChatPinnedNames $static.Html)).Count -eq 1 -and @(Get-ChatSidebarNames $static.Html).Count -eq 11 -and (Test-PinnedRoot $static.Html))
Check 'grandplan is selected and the header names the Grand Orchestrator' ($static.Html.Contains('id="chat-title">Grand Orchestrator<') -and $static.Html.Contains('id="chat-branch">main<'))
Check 'the grandplan thread renders its messages' (([regex]::Matches($static.Html, 'class="chat-msg from-')).Count -eq 34)
Check 'messages carry route, time and a run-dir button' ($static.Html.Contains('class="chat-route-tag"') -and $static.Html.Contains('class="chat-rundir"'))
Check 'handoff link and read-only handoff text are present' ($static.Html.Contains('id="chat-handoff"') -and $static.Html.Contains('handoffs\grandplan.md'))
Check 'the related-chat board deck is absent from the chat view' (-not $static.Html.Contains('id="chat-board-wrap"') -and -not $static.Html.Contains('data-chat-board='))
Check 'the separate Dispatch form is absent from the chat view' (-not $static.Html.Contains('id="chat-dispatch') -and -not $static.Html.Contains('class="chat-dispatch'))
$topicData = New-OrchChatViewFixture
$topicData.chat.topics = [ordered]@{
    topics = @([ordered]@{ id = 'orchestration'; label = 'Orchestration & tooling' }, [ordered]@{ id = 'other'; label = 'Other' })
    labels = @('Orchestration & tooling', 'Other'); assign = @{}
}
$topicHtml = Get-OrchUsageChatTabHtml -Data $topicData -IncludeData
$topicStart = $topicHtml.IndexOf('id="chat-topic-groups"')
$topicSection = $(if ($topicStart -ge 0) { $topicHtml.Substring($topicStart) } else { '' })
Check 'By-topic mode keeps the root pinned and out of the topic groups' ((Test-PinnedRoot $topicHtml) -and $topicSection -notmatch 'data-chat-name="grandplan"') 'root duplicated or hidden'
$impostorData = New-OrchChatViewFixture
$impostorData.chat.sidebar[0]['rows'][1]['title'] = 'Grand Orchestrator'
$impostorHtml = Get-OrchUsageChatTabHtml -Data $impostorData -IncludeData
$impostorPinned = @(Get-ChatPinnedNames $impostorHtml)
$impostorRoot = ($impostorPinned.Count -eq 1 -and [string]$impostorPinned[0] -eq 'grandplan')
$impostorOrdinary = $impostorHtml.Contains('data-chat-name="fleet-ops"')
Check 'a duplicate-title impostor is not pinned' ($impostorRoot -and $impostorOrdinary) "pinned=$($impostorPinned -join ',') ordinary=$impostorOrdinary"
$topicsJs = Get-OrchUsageChatTopicsScript
Check 'the browser redraw keeps the pinned renderer outside topic re-render' ($static.Js.Contains('function renderPinned') -and $static.Js.Contains('renderPinned();') -and $topicsJs.Contains('m.name==="grandplan"')) 'missing pinned redraw hook'
$policeData = New-OrchChatViewFixture
$policeData.chat.selected = 'wanted-police'
$policeHtml = Get-OrchUsageChatTabHtml -Data $policeData -IncludeData
Check 'a system thread keeps the pinned root and has no board/Dispatch surface' ($policeHtml.Contains('feature/wanted-police') -and (Test-PinnedRoot $policeHtml) -and -not $policeHtml.Contains('id="chat-board-wrap"') -and -not $policeHtml.Contains('id="chat-dispatch') -and -not $policeHtml.Contains('class="chat-rail"')) ''

Write-Host 'chat view: script behaviour and narrow-screen CSS'
Check 'unread counts use localStorage inside try/catch' ($static.Js -match 'function lsGet\(key\)\{\s*try\{' -and $static.Js -match 'function lsSet\(key,value\)\{try\{' -and $static.Js.Contains('unreadFor'))
Check 'refresh uses /api/state on demand, /api/thread, and /api/live hook' ($static.Js.Contains('/api/state') -and $static.Js.Contains('/api/thread') -and $static.Js.Contains('window.__orchChatLive'))
Check 'send uses chat-send and the static page copies the orch chat line' ($static.Js.Contains('chat-send') -and $static.Js.Contains('orch chat ') -and $static.Js.Contains('" -Route "'))
Check 'Enter sends and Shift+Enter keeps a newline' ($static.Js.Contains('ev.key==="Enter"&&!ev.shiftKey') -and $static.Js.Contains('ev.shiftKey'))
Check 'no innerHTML with page data anywhere' (-not $static.Page.Contains('innerHTML'))
Check 'the layout collapses below 760 px' ($static.Css.Contains('@media (max-width:760px)') -and $static.Css.Contains('chat-sidebar-open') -and $static.Css.Contains('.chat-compose[data-collapsed="true"]') -and $static.Css.Contains('.chat-head[data-collapsed="true"]'))
Check 'controls only call existing actions' (-not $static.Html.Contains('data-action="shell"') -and -not $static.Html.Contains('data-action="decide-answer"') -and $static.Js -notmatch 'action:"shell"')
$oldCss = $static.Css.Replace('[hidden]{display:none !important}', '')
Check 'before: old page CSS without the page-wide [hidden] rule fails' (-not (Test-ChatPageHiddenRule $oldCss))
Check 'after: the full page CSS has the page-wide [hidden] rule' (Test-ChatPageHiddenRule $static.Css)
Check 'the sidebar renders twelve row action menus' (([regex]::Matches($static.Html, '<div\b[^>]*\bclass="chat-action-menu"')).Count -eq 12)
Check 'the script builds each row menu hidden' ([regex]::IsMatch($static.Js, '(?s)var menu=el\("div","chat-action-menu"\).*?menu\.hidden=true;'))
Check 'the outside-click handler closes an open menu with m.hidden=true' ($static.Js.Contains('document.querySelectorAll(".chat-action-menu")') -and $static.Js.Contains('m.hidden=true'))
Check 'the action menu keeps Send message, Request handoff, Pause and Resume' ($static.Js.Contains('{action:"chat-send",label:"Send message"}') -and $static.Js.Contains('{action:"chat-handoff",label:"Request handoff"}') -and $static.Js.Contains('{action:"chat-pause",label:"Pause"}') -and $static.Js.Contains('{action:"chat-resume",label:"Resume"}'))

Write-Host 'chat view: must-detect checks on a deliberately broken copy first'
Test-MustDetect 'every server-rendered sidebar row menu starts hidden' { $static.Html } { $static.Html.Replace(' data-action-menu="grandplan" hidden>', ' data-action-menu="grandplan">') } { param($h) Test-AllActionMenusHidden $h }
Test-MustDetect 'grandplan row first' { $static.Html } { $static.Html.Replace('data-chat-name="grandplan"', 'data-chat-name="not-grandplan"') } { param($h) Test-GrandplanFirst $h }
Test-MustDetect 'a child nested under its parent' { $static.Html } { $static.Html.Replace('data-chat-name="wanted-police" data-depth="2" data-parent="building-gen-lab"', 'data-chat-name="wanted-police" data-depth="2" data-parent=""') } { param($h) Test-ChildNested $h }
Test-MustDetect 'a <script> title escaped' { $static.Page } { $static.Page.Replace("Wanted Police &lt;script&gt;alert('x')&lt;/script&gt;", "Wanted Police <script>alert('x')</script>") } { param($p) Test-EscapedTitle $p }
Test-MustDetect 'no http or https URL and no script src' { $static.Page } { $static.Page.Replace('</body>', '<script src="https://evil.example/x.js"></script></body>') } { param($p) Test-NoExternal $p }
Test-MustDetect 'static mode shows Copy command' { $static } { New-BrokenPage $static 'id="chat-send">Copy command<' 'id="chat-send">Send<' } { param($r) Test-StaticCopy $r }
Test-MustDetect 'server mode shows a Send button' { $server } { New-BrokenPage $server 'id="chat-send">Send<' 'id="chat-send">Copy command<' } { param($r) Test-ServerSend $r }
Test-MustDetect 'pinned root exists exactly once outside the filtered list' { $static.Html } { $static.Html.Replace('data-chat-name="grandplan"', 'data-chat-name="not-grandplan"') } { param($h) Test-PinnedRoot $h }
$noDelData = New-OrchChatViewFixture
$null = $noDelData.chat.orch.Remove('delegations')
$noDelError = ''
$noDelHtml = ''
try { $noDelHtml = Get-OrchUsageChatTabHtml -Data $noDelData -IncludeData } catch { $noDelError = $_.Exception.Message }
Write-Text (Join-Path $StateRoot 'chat-page-no-delegations.html') $noDelHtml
Check 'missing delegations key renders without an error' ([string]::IsNullOrWhiteSpace($noDelError))

$chipOps = [ordered]@{
    unity = [ordered]@{ holder = [ordered]@{ owner = 'unit-a'; kind = 'unity' }; next = [ordered]@{ owner = 'unit-b'; kind = 'deepseek' } }
    blender = [ordered]@{ count = 2 }
    ollama = [ordered]@{ value = 'running · qwen2.5-coder:7b'; stale = $false }
    balance = [ordered]@{ toppedUp = 34.86; currency = 'USD'; stale = $false }
    weekly = [ordered]@{ codex = [ordered]@{ available = $true; leftPercent = 96 }; claude = [ordered]@{ available = $true; leftPercent = 0; freshness = 'manual' } }
}
$chips = Get-OrchUsageTopChipsHtml $chipOps
$shell = Get-Content (Join-Path $labRoot 'scripts\orch\OrchUsagePageHtml.ps1') -Raw
Check 'the page holds eight top-bar chips (incl. Antigravity) and no right sidebar element' (([regex]::Matches($chips, 'class="top-chip"')).Count -eq 8 -and
    $chips -match 'data-op="unity"' -and $chips -match 'data-op="unity-next"' -and $chips -match 'data-op="blender"' -and
    $chips -match 'data-op="ollama"' -and $chips -match 'data-op="balance"' -and $chips -match 'data-weekly="codex"' -and $chips -match 'data-weekly="claude"' -and $chips -match 'data-op="antigravity"' -and
    -not $static.Html.Contains('class="chat-rail"') -and -not $static.Html.Contains('id="chat-rail-body"') -and
    $static.Html.Contains('id="chat-head-toggle"') -and $static.Html.Contains('id="chat-compose"') -and
    $shell.Contains('Get-OrchUsageTopChipsHtml') -and $shell.Contains('$topChips')) ''

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
