# Test-ChatDeepSeek.ps1 - T22a DeepSeek rows: threads, fleet jobs and bridge runs join the
# one-root chat tree, with parents, drivers, read-only rows, older filtering and the cap.
# Windows PowerShell 5.1 only. Every fixture is under the lab test-state.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-deepseek-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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
function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n") }
function New-Utc([int] $MinutesAgo = 0) {
    return [DateTime]::UtcNow.AddMinutes(-$MinutesAgo).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}
function New-Message([string] $Text, [string] $From = 'deepseek', [string] $Utc = '', $Extra = $null) {
    $m = [ordered]@{ id = [guid]::NewGuid().ToString('N'); utc = $(if ($Utc) { $Utc } else { New-Utc 10 }); from = $From; route = 'deepseek'; text = $Text; status = 'done' }
    if ($null -ne $Extra) { foreach ($k in @($Extra.Keys)) { $m[$k] = $Extra[$k] } }
    return $m
}
function Write-Thread([string] $Root, [string] $Name, $Messages) {
    $dir = Assert-TestPath (Join-Path $Root ('threads\' + $Name))
    $null = New-Item -ItemType Directory -Path $dir -Force
    $lines = @()
    foreach ($m in @($Messages)) { $lines += (ConvertTo-Json -InputObject $m -Compress -Depth 8) }
    Write-Text (Join-Path $dir 'thread.jsonl') (($lines -join "`n") + "`n")
}
function New-ClaudeInfo([string] $Name, [string] $Title) {
    return [pscustomobject]@{
        name = $Name; title = $Title; state = 'idle'; carrier = 'claude'; driver = 'claude'
        spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''; sessionId = ('s-' + $Name); cliSessionId = ('c-' + $Name)
        parent = 'grandplan'; depth = 1; lastUtc = (New-Utc 5); status = ''; needsAction = ''; isArchived = $false
        pending = $false; model = 'claude'
    }
}
function Get-Rows($Sidebar) {
    $rows = @()
    foreach ($g in @($Sidebar)) { foreach ($r in @($g.rows)) { if ($null -ne $r) { $rows += ,$r } } }
    return @($rows)
}
function Find-Row($Rows, [string] $Name) {
    foreach ($r in @($Rows)) { if ([string]$r.name -eq $Name) { return $r } }
    return $null
}
function New-FleetJob([string] $Root, [string] $Id, [string] $Area, [string] $JobState, [string] $FinishedUtc, [string] $QueueChat = '') {
    $path = Assert-TestPath (Join-Path $Root 'fleet\state.json')
    $state = $null
    if ([IO.File]::Exists($path)) { try { $state = ConvertFrom-Json ([IO.File]::ReadAllText($path)) } catch { $state = $null } }
    if ($null -eq $state) { $state = [ordered]@{ version = 1; nextId = 1; jobs = @() } }
    $job = [ordered]@{ id = $Id; area = $Area; kind = 'deepseek'; state = $JobState; finishedUtc = $FinishedUtc; queueChat = $QueueChat }
    $existing = @()
    if ($state -is [System.Collections.IDictionary]) { $existing = @($state['jobs']) }
    elseif ($null -ne $state.PSObject.Properties['jobs']) { $existing = @($state.jobs) }
    $allJobs = @($existing) + $job
    if ($state -is [System.Collections.IDictionary]) { $state['jobs'] = $allJobs }
    else { $state | Add-Member -NotePropertyName jobs -NotePropertyValue $allJobs -Force }
    Write-Json $path $state
}
function New-BridgeRun([string] $Root, [string] $Name, [string] $Address, [string] $Task) {
    $dir = Assert-TestPath (Join-Path $Root ('bridge\' + $Name))
    $null = New-Item -ItemType Directory -Path $dir -Force
    Write-Text (Join-Path $dir 'task.txt') ($Task + "`n")
    Write-Text (Join-Path $dir 'address.txt') ($Address + "`n")
    Write-Text (Join-Path $dir 'summary.txt') "done`n"
    return $dir
}

# Load the real code once.
foreach ($f in @('OrchStore.ps1', 'OrchStoreWrite.ps1', 'OrchChats.ps1', 'OrchThreads.ps1', 'OrchThreadsTurns.ps1', 'OrchThreadsDelegations.ps1', 'OrchChatAttribution.ps1', 'OrchChatTree.ps1', 'OrchThreadState.ps1', 'OrchChatDeepSeek.ps1')) {
    . (Join-Path $labRoot ('scripts\orch\' + $f))
}
$env:ORCH_TEST_THREAD_BRIDGE_ROOT = (Join-Path $root 'bridge')
$env:ORCH_TEST_CHATS_BRIDGE_ROOT = (Join-Path $root 'bridge')

Write-Host 'fixture: 3 Claude chats, 2 DeepSeek threads, 1 fleet job, 1 bridge run'
$infos = @(
    [pscustomobject]@{ name = 'grandplan'; title = 'Grand Orchestrator'; state = 'idle'; carrier = 'claude'; driver = 'claude'; spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''; sessionId = 'root'; cliSessionId = 'root-cli'; parent = ''; depth = 0; lastUtc = (New-Utc 1); status = ''; needsAction = ''; isArchived = $false; pending = $false; model = 'claude' },
    (New-ClaudeInfo 'hud-chat' 'HUD icons'),
    (New-ClaudeInfo 'inv-chat' 'Inventory storage'),
    (New-ClaudeInfo 'misc-chat' 'Characters garments')
)
$bridge1 = New-BridgeRun $root '20261106-120000-1' 'inv-chat' 'inventory storage follow-up for inv-chat'
Write-Thread $root 'hud-thread' @((New-Message 'HUD icon polish for hud-chat' 'deepseek' (New-Utc 8) @{ owner = 'hud-chat' }))
Write-Thread $root 'inv-thread' @((New-Message 'Inventory storage rework' 'deepseek' (New-Utc 7) @{ runDir = $bridge1 }))
New-FleetJob $root 'j1' 'unowned-area' 'finished' (New-Utc 30)
$sidebar = @(New-OrchThreadSidebar -Root $root -Infos $infos)
$rows = @(Get-Rows $sidebar)
$nonRoot = @($rows | Where-Object { [string]$_.name -ne 'grandplan' -and [string]$_.name -ne 'deepseek-fleet' })
Check 'exactly one Grand Orchestrator group' (@($sidebar).Count -eq 1 -and [string]$sidebar[0].group -eq 'Grand Orchestrator') ''
Check 'the tree holds all 7 fixture rows' ($nonRoot.Count -eq 7) ("count=$($nonRoot.Count) names=" + (@($nonRoot | ForEach-Object { $_.name }) -join ','))
$expected = @('hud-chat', 'inv-chat', 'misc-chat', 'hud-thread', 'inv-thread', 'fleet-j1', 'run-20261106-120000-1')
$missing = @($expected | Where-Object { $null -eq (Find-Row $rows $_) })
Check 'every expected row is present' ($missing.Count -eq 0) ("missing=" + ($missing -join ','))
$claudeRows = @($nonRoot | Where-Object { [string]$_.name -in @('hud-chat', 'inv-chat', 'misc-chat') })
$deepRows = @($nonRoot | Where-Object { [string]$_.name -notin @('hud-chat', 'inv-chat', 'misc-chat') })
Check 'the three Claude chats keep driver=claude' (@($claudeRows | Where-Object { [string]$_.driver -ne 'claude' }).Count -eq 0) ''
Check 'the four DeepSeek rows carry driver=deepseek' ($deepRows.Count -eq 4 -and @($deepRows | Where-Object { [string]$_.driver -ne 'deepseek' }).Count -eq 0) ("deep=$($deepRows.Count)")
Check 'a thread nests under the Claude chat that owns it' ([string](Find-Row $rows 'hud-thread').parent -eq 'hud-chat' -and [int](Find-Row $rows 'hud-thread').depth -eq 2) ("parent=" + [string](Find-Row $rows 'hud-thread').parent)
Check 'a run-task chat id nests the thread and its bridge run under that chat' ([string](Find-Row $rows 'inv-thread').parent -eq 'inv-chat' -and [string](Find-Row $rows 'run-20261106-120000-1').parent -eq 'inv-chat') ("thread=" + [string](Find-Row $rows 'inv-thread').parent + " run=" + [string](Find-Row $rows 'run-20261106-120000-1').parent)
Check 'an unattributed fleet job hangs from the DeepSeek fleet node' ([string](Find-Row $rows 'fleet-j1').parent -eq 'deepseek-fleet' -and [string](Find-Row $rows 'deepseek-fleet').title -eq 'DeepSeek fleet') ''
Check 'thread rows are openable and fleet/run rows are read-only' ([bool](Find-Row $rows 'hud-thread').readOnly -eq $false -and [bool](Find-Row $rows 'fleet-j1').readOnly -eq $true -and [bool](Find-Row $rows 'run-20261106-120000-1').readOnly -eq $true) ''
Check 'no page render happens here: the reader wrote no topics or cursor' (-not [IO.File]::Exists((Join-Path $root 'topics\topics.json')) -and -not [IO.File]::Exists((Join-Path $root 'threads\delegation-cursor.json'))) ''

Write-Host 'cap and older filtering'
$capRoot = Assert-TestPath (Join-Path $root 'cap')
$env:ORCH_TEST_THREAD_BRIDGE_ROOT = (Join-Path $capRoot 'bridge')
$env:ORCH_TEST_CHATS_BRIDGE_ROOT = (Join-Path $capRoot 'bridge')
for ($i = 1; $i -le 85; $i++) {
    $name = 'cap-thread-{0:d3}' -f $i
    Write-Thread $capRoot $name @((New-Message ('cap work ' + $name) 'deepseek' (New-Utc ($i))) )
}
$cap = Get-OrchChatDeepSeekRows -Root $capRoot -Max 80
Check 'the DeepSeek reader caps at 80 and reports the left-out count' (@($cap.rows).Count -eq 80 -and [int]$cap.omitted -eq 5 -and [int]$cap.total -eq 85) ("rows=$(@($cap.rows).Count) omitted=$($cap.omitted)")
$capInfos = Add-OrchChatDeepSeekInfos -Root $capRoot -Infos @()
Check 'the infos helper carries the cap/omitted count' ([int]$capInfos.omitted -eq 5 -and @($capInfos.infos | Where-Object { [string]$_.name -eq 'deepseek-fleet' }).Count -eq 1) ''
$oldRoot = Assert-TestPath (Join-Path $root 'older')
$env:ORCH_TEST_THREAD_BRIDGE_ROOT = (Join-Path $oldRoot 'bridge')
$env:ORCH_TEST_CHATS_BRIDGE_ROOT = (Join-Path $oldRoot 'bridge')
Write-Thread $oldRoot 'old-thread' @((New-Message 'old work' 'deepseek' ([DateTime]::UtcNow.AddHours(-30).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'))))
Write-Thread $oldRoot 'new-thread' @((New-Message 'new work' 'deepseek' (New-Utc 5)))
$recentOnly = Get-OrchChatDeepSeekRows -Root $oldRoot
$withOlder = Get-OrchChatDeepSeekRows -Root $oldRoot -IncludeOlder
Check 'work older than 24 h is behind the include-older switch' (@($recentOnly.rows).Count -eq 1 -and [string]@($recentOnly.rows)[0].name -eq 'new-thread' -and @($withOlder.rows).Count -eq 2) ("recent=$(@($recentOnly.rows).Count) all=$(@($withOlder.rows).Count)")
Write-Thread $oldRoot 'running-old' @((New-Message 'still running' 'deepseek' ([DateTime]::UtcNow.AddHours(-30).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'))))
$pendingPath = Assert-TestPath (Join-Path $oldRoot 'threads\running-old\.pending-x.json')
Write-Text $pendingPath '{"run":"x"}'
$running = Get-OrchChatDeepSeekRows -Root $oldRoot
Check 'a running row is never hidden by the 24 h filter' (@($running.rows | Where-Object { [string]$_.name -eq 'running-old' }).Count -eq 1) ''

Write-Host 'must-detect: the old code has no DeepSeek rows in the tree'
$oldScripts = Assert-TestPath (Join-Path $root 'old-scripts')
Copy-Item -LiteralPath (Join-Path $labRoot 'scripts') -Destination $oldScripts -Recurse -Force
$oldState = Join-Path $oldScripts 'orch\OrchThreadState.ps1'
$oldText = [IO.File]::ReadAllText($oldState, [Text.Encoding]::UTF8)
$oldLine = '        $deep = Add-OrchChatDeepSeekInfos -Root $Root -Infos $Infos'
if ($oldText.IndexOf($oldLine, [StringComparison]::Ordinal) -lt 0) { throw 'must-detect: the Add-OrchChatDeepSeekInfos hook line was not found' }
Write-Text $oldState ($oldText.Replace($oldLine, '        $deep = [pscustomobject]@{ infos = @($Infos); omitted = 0; total = 0 }'))
foreach ($f in @('OrchStore.ps1', 'OrchStoreWrite.ps1', 'OrchChats.ps1', 'OrchThreads.ps1', 'OrchThreadsTurns.ps1', 'OrchThreadsDelegations.ps1', 'OrchChatAttribution.ps1', 'OrchChatTree.ps1', 'OrchThreadState.ps1', 'OrchChatDeepSeek.ps1')) {
    . (Join-Path $oldScripts ('orch\' + $f))
}
$oldSidebar = @(New-OrchThreadSidebar -Root $root -Infos $infos)
$oldRows = @(Get-Rows $oldSidebar)
MustDetect 'the DeepSeek rows are asserted: the old tree has none' (@($oldRows | Where-Object { [string]$_.name -in @('hud-thread', 'inv-thread', 'fleet-j1', 'run-20261106-120000-1') }).Count -eq 0) ("oldRows=$(@($oldRows).Count)")
# Restore the real modules for any later suite state.
foreach ($f in @('OrchStore.ps1', 'OrchStoreWrite.ps1', 'OrchChats.ps1', 'OrchThreads.ps1', 'OrchThreadsTurns.ps1', 'OrchThreadsDelegations.ps1', 'OrchChatAttribution.ps1', 'OrchChatTree.ps1', 'OrchThreadState.ps1', 'OrchChatDeepSeek.ps1')) {
    . (Join-Path $labRoot ('scripts\orch\' + $f))
}

Write-Host 'no direct loopback host in the new files'
$newFiles = @('OrchChatDeepSeek.ps1', 'OrchChatTopics.ps1', 'OrchUsagePageChatTopics.ps1', 'OrchUsagePageChatTopicsScript.ps1')
$bad = @()
$loopbackName = 'local' + 'host'
foreach ($f in $newFiles) {
    $p = Join-Path $labRoot ('scripts\orch\' + $f)
    if (-not [IO.File]::Exists($p)) { continue }
    $t = [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8)
    if ($t.IndexOf($loopbackName, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $bad += $f }
}
Check 'no new file contains the loopback host name' ($bad.Count -eq 0) ("bad=" + ($bad -join ','))

Write-Host ''
Write-Host ("chat deepseek: {0} passed, {1} failed" -f $script:passes, $script:failures)
if ($script:failures -gt 0) { exit 1 }
exit 0
