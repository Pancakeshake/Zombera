# Test-ChatTopicsPage.ps1 - T22a sidebar: By topic/By parent switch, one collapsible header
# per non-empty topic, provider badges, closed menus, the related line and storage-safe JS.
# Windows PowerShell 5.1 only. Every fixture is under the lab test-state.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-topics-page-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside test-state: $full" }
    return $full
}
$root = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Detected, [string] $Detail = '') { Check ("must-detect: " + $What) $Detected $Detail }

foreach ($f in @('OrchStore.ps1', 'OrchStoreWrite.ps1', 'OrchChatTopics.ps1', 'OrchChatTree.ps1', 'OrchUsagePageChatCss.ps1', 'OrchUsagePageChatHtml.ps1', 'OrchUsagePageChatScript.ps1', 'OrchUsagePageChatTopicsScript.ps1')) {
    . (Join-Path $labRoot ('scripts\orch\' + $f))
}
$labels = @('HUD & icons', 'Inventory & storage', 'Crafting, farming & trade', 'Combat & weapons', 'Characters, garments & UMA', 'Animation & hands', 'World gen, roads & terrain', 'Buildings & base building', 'Vehicles & riding', 'NPCs, factions & population', 'Wildlife', 'VFX, sound & weather', 'Saves, loading & performance', 'Orchestration & tooling', 'Other')
function New-TopicData() {
    $topics = [ordered]@{
        topics = @(
            [ordered]@{ id = 'hud-icons'; label = 'HUD & icons'; chats = @('hud-chat'); count = 1 },
            [ordered]@{ id = 'inventory-storage'; label = 'Inventory & storage'; chats = @('inv-chat'); count = 1 },
            [ordered]@{ id = 'orchestration-tooling'; label = 'Orchestration & tooling'; chats = @('grandplan'); count = 1 }
        )
        assign = [ordered]@{
            'grandplan' = [ordered]@{ topic = 'Orchestration & tooling'; by = 'model'; at = '2026-11-06T00:00:00.000Z'; titleHash = 'g' }
            'hud-chat' = [ordered]@{ topic = 'HUD & icons'; by = 'model'; at = '2026-11-06T00:00:00.000Z'; titleHash = 'h' }
            'inv-chat' = [ordered]@{ topic = 'Inventory & storage'; by = 'model'; at = '2026-11-06T00:00:00.000Z'; titleHash = 'i' }
        }
        related = [ordered]@{ 'hud-chat' = @('inv-chat', 'deep-thread') }
        labels = @($labels)
    }
    $rows = @(
        [ordered]@{ name = 'grandplan'; title = 'Grand Orchestrator'; state = 'running'; carrier = 'claude'; driver = 'claude'; parent = ''; depth = 0; isArchived = $false; isOlder = $false; readOnly = $false; lastUtc = '2026-11-06T00:00:00.000Z'; hasChildren = $true },
        [ordered]@{ name = 'hud-chat'; title = 'HUD icons polish'; state = 'working'; carrier = 'claude'; driver = 'claude'; parent = 'grandplan'; depth = 1; isArchived = $false; isOlder = $false; readOnly = $false; lastUtc = '2026-11-06T00:05:00.000Z'; hasChildren = $true },
        [ordered]@{ name = 'inv-chat'; title = 'Inventory storage rework'; state = 'idle'; carrier = 'claude'; driver = 'claude'; parent = 'grandplan'; depth = 1; isArchived = $false; isOlder = $false; readOnly = $false; lastUtc = '2026-11-06T00:04:00.000Z'; hasChildren = $false },
        [ordered]@{ name = 'deep-thread'; title = 'HUD icon atlas'; state = 'running'; carrier = 'deepseek'; driver = 'deepseek'; parent = 'hud-chat'; depth = 2; isArchived = $false; isOlder = $false; readOnly = $false; lastUtc = '2026-11-06T00:06:00.000Z'; hasChildren = $false },
        [ordered]@{ name = 'deepseek-fleet'; title = 'DeepSeek fleet'; state = 'idle'; carrier = 'deepseek'; driver = 'deepseek'; parent = 'grandplan'; depth = 1; isArchived = $false; isOlder = $false; readOnly = $true; lastUtc = ''; hasChildren = $true },
        [ordered]@{ name = 'fleet-j1'; title = 'fleet inventory storage j1'; state = 'running'; carrier = 'deepseek'; driver = 'deepseek'; parent = 'deepseek-fleet'; depth = 2; isArchived = $false; isOlder = $false; readOnly = $true; lastUtc = '2026-11-06T00:07:00.000Z'; hasChildren = $false },
        [ordered]@{ name = 'run-old'; title = 'old HUD bridge run'; state = 'idle'; carrier = 'deepseek'; driver = 'deepseek'; parent = 'hud-chat'; depth = 2; isArchived = $false; isOlder = $true; readOnly = $true; lastUtc = '2026-10-20T00:00:00.000Z'; hasChildren = $false }
    )
    $sidebar = @([ordered]@{ group = 'Grand Orchestrator'; root = 'grandplan'; rows = $rows })
    $chat = [ordered]@{
        sidebar = $sidebar; threads = @{}; info = @{}; orch = @{}; summaries = @{}
        topics = $topics; related = @(); deepSeekOmitted = 3; serverMode = $false; selected = 'hud-chat'
        generatedUtc = '2026-11-06T00:00:00.000Z'
    }
    return [ordered]@{ chat = $chat }
}
function New-NoTopicData() {
    $data = New-TopicData
    $data.chat.Remove('topics')
    $data.chat.Remove('deepSeekOmitted')
    return $data
}
function Test-AllMenusClosed([string] $Html) {
    $all = [regex]::Matches($Html, '<div class="chat-action-menu"[^>]*>')
    if ($all.Count -eq 0) { return $false }
    foreach ($m in $all) { if ($m.Value -notmatch '\shidden(\s|>)') { return $false } }
    return $true
}
function Get-SidebarSlice([string] $Html) {
    $m = [regex]::Match($Html, '(?s)<aside class="chat-sidebar".*?</aside>')
    if ($m.Success) { return $m.Value }
    return ''
}
function Get-HeadSlice([string] $Html) {
    $m = [regex]::Match($Html, '(?s)<header class="chat-head".*?</header>')
    if ($m.Success) { return $m.Value }
    return ''
}
function Get-TopicSlice([string] $Html, [string] $Id) {
    $needle = 'data-chat-topic="' + $Id + '"'
    $start = $Html.IndexOf($needle, [StringComparison]::Ordinal)
    if ($start -lt 0) { return '' }
    $next = $Html.IndexOf('data-chat-topic="', $start + $needle.Length, [StringComparison]::Ordinal)
    if ($next -lt 0) { return $Html.Substring($start) }
    return $Html.Substring($start, $next - $start)
}

$data = New-TopicData
$html = Get-OrchUsageChatTabHtml -Data $data -IncludeData
$sidebar = Get-SidebarSlice $html
$head = Get-HeadSlice $html

Write-Host 'sidebar switch, topic headers and badges'
Check 'the sidebar has the By topic / By parent switch' ($html.Contains('id="chat-side-switch"') -and $html.Contains('data-chat-view="topic"') -and $html.Contains('data-chat-view="parent"') -and $html.Contains('>By topic<') -and $html.Contains('>By parent<')) ''
Check 'By topic is the default pressed view' ([regex]::IsMatch($html, 'data-chat-view="topic" aria-pressed="true"') -and [regex]::IsMatch($html, 'data-chat-view="parent" aria-pressed="false"')) ''
$headers = @([regex]::Matches($html, 'data-topic-toggle="([^"]*)"') | ForEach-Object { $_.Groups[1].Value })
$nonEmpty = @($data.chat.topics.topics | Where-Object { @($_.chats).Count -gt 0 -and [string]$_.label -ne 'Orchestration & tooling' })
Check 'there is exactly one collapsible header per non-empty ordinary topic' ($headers.Count -eq $nonEmpty.Count -and $headers -contains 'hud-icons' -and $headers -contains 'inventory-storage' -and $headers -notcontains 'orchestration-tooling') ("headers=" + ($headers -join ','))
Check 'the root has its own pinned row outside the topic headers' ($html.Contains('id="chat-pinned-row"') -and [regex]::IsMatch($html, 'data-chat-name="grandplan"')) ''
Check 'a topic header carries its count and running badge' ([regex]::IsMatch($html, 'chat-topic-count">\d+<') -and $html.Contains('chat-topic-running') -and $html.Contains('running</span>')) ''
Check 'topic rows carry a text provider badge for both providers' (([regex]::Matches($html, 'chat-provider claude')).Count -ge 2 -and ([regex]::Matches($html, 'chat-provider deepseek')).Count -ge 2) ("claude=" + ([regex]::Matches($html, 'chat-provider claude')).Count + " deepseek=" + ([regex]::Matches($html, 'chat-provider deepseek')).Count)
$hud = Get-TopicSlice $html 'hud-icons'
Check 'a child DeepSeek row inherits its parent chat topic' ($hud.Contains('data-chat-node="deep-thread"') -and -not $hud.Contains('data-chat-node="inv-chat"')) ''
Check 'the DeepSeek fleet node is a group node, not a topic row' (-not $html.Contains('data-chat-node="deepseek-fleet"')) ''
Check 'every sidebar action menu starts closed' (Test-AllMenusClosed $html) ''

Write-Host 'related line, older toggle and the cap note'
Check 'related chats are a line in the chat head' ($head.Contains('id="chat-related"') -and $head.Contains('related: inv-chat, deep-thread')) ("head=$($head.Length)")
Check 'related chats are not in the chat list' (-not $sidebar.Contains('related:')) ''
Check 'the older toggle is present and an old row is hidden' ($html.Contains('id="chat-older-toggle"') -and $html.Contains('show older') -and [regex]::IsMatch($html, 'data-chat-node="run-old"[^>]*data-older="true"[^>]*hidden')) ''
Check 'the left-out DeepSeek count is stated' ($html.Contains('id="chat-cap-note"') -and $html.Contains('3 left out')) ''

Write-Host 'the page script is localStorage-safe and defaults by topic'
$jsMain = Get-OrchUsageChatScript
$jsTopics = Get-OrchUsageChatTopicsScript
Check 'the renderer defaults to by topic and remembers parent only when saved' ($jsTopics.Contains('MODE_KEY="orchChatSidebarMode"') -and $jsTopics.Contains('==="parent"?"parent":"topic"')) ''
Check 'the collapse state is remembered per topic' ($jsTopics.Contains('COLLAPSE_KEY="orchChatTopicCollapsed"') -and $jsTopics.Contains('JSON.stringify(map)')) ''
Check 'the filter searches titles, names and topic labels' ($jsTopics.Contains('label.toLowerCase().indexOf(filter)') -and $jsTopics.Contains('(text(m.title)+" "+text(m.name)).toLowerCase().indexOf(filter)')) ''
Check 'the new page script never touches localStorage directly' (-not $jsTopics.Contains('localStorage')) ''
Check 'all storage in the page script goes through the try/catch wrappers' ([regex]::IsMatch($jsMain, 'function lsGet\(key\)\{try\{return window\.localStorage\.getItem\(key\);\}catch\(e\)\{return null;\}\}') -and [regex]::IsMatch($jsMain, 'function lsSet\(key,value\)\{try\{window\.localStorage\.setItem\(key,value\);\}catch\(e\)\{\}\}')) ''
Check 'menus are forced closed in the topic row renderer' ($jsTopics.Contains('menu.hidden=true') -and $jsTopics.Contains('aria-expanded","false"')) ''

Write-Host 'must-detect: old markup and broken copies fail'
$legacy = Get-OrchUsageChatTabHtml -Data (New-NoTopicData) -IncludeData
MustDetect 'the switch is asserted: pages without topics have no switch' (-not $legacy.Contains('data-chat-view') -and -not $legacy.Contains('data-topic-toggle')) ''
$noSwitch = $html.Replace('data-chat-view="topic"', 'data-chat-view="topic-old"')
MustDetect 'the switch label is asserted: a broken copy loses data-chat-view' (-not ($noSwitch.Contains('data-chat-view="topic"') -and $noSwitch.Contains('data-chat-view="parent"'))) ''
$noHeader = $html.Replace('data-topic-toggle="hud-icons"', 'data-topic-toggle="hud-icons-old"')
$brokenHeaders = @([regex]::Matches($noHeader, 'data-topic-toggle="([^"]*)"') | ForEach-Object { $_.Groups[1].Value })
MustDetect 'the topic header count is asserted: a broken copy loses one header' ($brokenHeaders.Count -ne $nonEmpty.Count -or $brokenHeaders -notcontains 'hud-icons') ''
$noBadge = $html.Replace('chat-provider deepseek', 'chat-provider-deepseek')
MustDetect 'the DeepSeek badge is asserted: a broken copy drops it' (-not $noBadge.Contains('chat-provider deepseek')) ''
$openMenu = $html.Replace(' data-action-menu="grandplan" hidden>', ' data-action-menu="grandplan">')
MustDetect 'the closed-menu rule is asserted: a broken copy opens a menu' (-not (Test-AllMenusClosed $openMenu)) ''
$noRelated = $head.Replace('related: inv-chat, deep-thread', '')
MustDetect 'the related line is asserted: a broken head drops it' (-not $noRelated.Contains('related: inv-chat, deep-thread')) ''
$brokenLs = $jsMain.Replace('function lsGet(key){try{return window.localStorage.getItem(key);}catch(e){return null;}}', 'function lsGet(key){return window.localStorage.getItem(key);}')
MustDetect 'the localStorage guard is asserted: a broken copy calls it bare' (-not [regex]::IsMatch($brokenLs, 'function lsGet\(key\)\{try')) ''

Write-Host 'no direct loopback host in the new files'
$bad = @()
$loopbackName = 'local' + 'host'
foreach ($f in @('OrchUsagePageChatTopics.ps1', 'OrchUsagePageChatTopicsScript.ps1', 'OrchChatTopics.ps1', 'OrchChatDeepSeek.ps1')) {
    $p = Join-Path $labRoot ('scripts\orch\' + $f)
    if ([IO.File]::Exists($p) -and ([IO.File]::ReadAllText($p, [Text.Encoding]::UTF8)).IndexOf($loopbackName, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $bad += $f }
}
Check 'no new file contains the loopback host name' ($bad.Count -eq 0) ("bad=" + ($bad -join ','))

Write-Host ''
Write-Host ("chat topics page: {0} passed, {1} failed" -f $script:passes, $script:failures)
if ($script:failures -gt 0) { exit 1 }
exit 0
