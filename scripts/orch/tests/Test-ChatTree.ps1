<#
.SYNOPSIS
    T17 chat tree, watcher path, attribution, mailbox send, per-chat holds, actions and page.
.DESCRIPTION
    Every must-detect check runs against a deliberately broken copy first. All fixtures
    and copies live under the lab test-state. No live path is named or touched.
#>
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-tree-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside test-state: $full" }
    return $full
}
$root = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $root -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Detected, [string] $Detail = '') {
    Check ("must-detect: " + $What) $Detected $Detail
}
function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n") }
function Quote-Arg([string] $A) { if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }; return $A }
function Get-Vars([string] $Case) {
    return @{
        ORCH_TEST_CHATS_SESSIONS_ROOT = (Join-Path $Case 'sessions')
        ORCH_TEST_CHATS_PROJECTS_ROOT = (Join-Path $Case 'projects')
        ORCH_TEST_CHATS_BRIDGE_ROOT = (Join-Path $Case 'bridge')
        ORCH_TEST_THREAD_BRIDGE_ROOT = (Join-Path $Case 'bridge')
        ORCH_TEST_THREAD_TRANSCRIPTS_ROOT = (Join-Path $Case 'projects')
        ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $Case 'usage-claude')
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $Case 'bridge')
        ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
    }
}
function Set-ChatEnv([string] $Case) {
    $vars = Get-Vars $Case
    foreach ($k in $vars.Keys) { Set-Item -Path ('env:' + $k) -Value ([string]$vars[$k]) }
}
function Start-OrchWatch([string] $Case) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $orch, 'usage', 'watch',
        '-NowSeconds', '1', '-TotalsSeconds', '1', '-StateRoot', (Join-Path $Case 'state')) | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $Case; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi; $null = $p.Start(); $p.StandardInput.Close()
    return $p
}
function Invoke-Orch([string] $Case, [string[]] $CliArgs) {    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $orch) + $CliArgs + @('-StateRoot', (Join-Path $Case 'state')) | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $Case; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    foreach ($k in (Get-Vars $Case).Keys) { $psi.EnvironmentVariables[$k] = [string](Get-Vars $Case)[$k] }
    $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi; $null = $p.Start(); $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    $null = $p.WaitForExit(180000)
    $stdout = ''; $stderr = ''; try { $stdout = $out.Result } catch { }; try { $stderr = $err.Result } catch { }
    return [pscustomobject]@{ exit = $p.ExitCode; out = $stdout; err = $stderr }
}
function Copy-Orch([string] $Case, [string] $Name) {
    $dest = Join-Path $Case ('scripts-' + $Name)
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts') -Destination $dest -Recurse -Force
    return (Join-Path $dest 'orch')
}
function Invoke-BrokenOrch([string] $Case, [string] $File, [string] $Old, [string] $New, [string[]] $CliArgs) {
    $dest = Copy-Orch $Case ('broken-' + [guid]::NewGuid().ToString('N').Substring(0, 6))
    $target = Join-Path $dest $File
    $text = [IO.File]::ReadAllText($target, [Text.Encoding]::UTF8)
    if ($text.IndexOf($Old, [StringComparison]::Ordinal) -lt 0) { throw "broken copy: text not found in ${File}" }
    Write-Text $target $text.Replace($Old, $New)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $dest 'orch.ps1')) + $CliArgs + @('-StateRoot', (Join-Path $Case 'state')) | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $Case; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    foreach ($k in (Get-Vars $Case).Keys) { $psi.EnvironmentVariables[$k] = [string](Get-Vars $Case)[$k] }
    $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi; $null = $p.Start(); $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    $null = $p.WaitForExit(180000)
    $stdout = ''; $stderr = ''; try { $stdout = $out.Result } catch { }; try { $stderr = $err.Result } catch { }
    $pagePath = Join-Path $Case 'state\usage\index.html'
    $html = ''
    if ([IO.File]::Exists($pagePath)) { $html = [IO.File]::ReadAllText($pagePath, [Text.Encoding]::UTF8) }
    return [pscustomobject]@{ exit = $p.ExitCode; out = $stdout; err = $stderr; dir = $dest; Html = $html }
}
function New-Case([string] $Name) {
    $d = Join-Path $root $Name
    foreach ($p in @('sessions\acct\org', 'projects\A--Zombera', 'bridge', 'state', 'usage-claude')) { $null = New-Item -ItemType Directory -Path (Join-Path $d $p) -Force }
    return $d
}
function New-Session([string] $Case, [string] $Id, [string] $Title, [string] $ParentId = '', [switch] $Archived) {
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $obj = [ordered]@{
        sessionId = 'local_' + $Id; cliSessionId = 'cli-' + $Id; title = $Title
        branch = 'main'; cwd = 'A:\Zombera'; originCwd = 'A:\Zombera'; worktreeName = ''
        isArchived = [bool]$Archived; createdAt = $now - 900000
        lastActivityAt = $now - 2000; lastTurnEdgeAt = $now - 3000; latestUserFrameAt = $now - 4000
        completedTurns = 2; model = 'claude-opus-5-5'
        postTurnSummary = [ordered]@{ status_detail = 'fixture status'; needs_action = '' }
        lastTurnReport = 'fixture report'; interruptedAwaitingPerson = $false
        spawnedFrom = [ordered]@{ sessionId = $ParentId; title = '' }
        pendingSystemReminder = 'PENDING_SECRET'; promptAppendSnapshot = 'PROMPT_SECRET'; toolSurfaceSnapshot = 'TOOL_SECRET'
    }
    Write-Json (Join-Path $Case ('sessions\acct\org\local_' + $Id + '.json')) $obj
    $transcript = Join-Path $Case ('projects\A--Zombera\cli-' + $Id + '.jsonl')
    $lines = @(
        (ConvertTo-Json ([ordered]@{ type = 'user'; timestamp = '2026-11-05T00:00:00Z'; message = [ordered]@{ content = @([ordered]@{ type = 'text'; text = ('Goal for ' + $Title) }) } }) -Compress -Depth 10),
        (ConvertTo-Json ([ordered]@{ type = 'assistant'; timestamp = '2026-11-05T00:01:00Z'; message = [ordered]@{ id = 'm-' + $Id; content = @([ordered]@{ type = 'text'; text = ('Work on ' + $Title) }) } }) -Compress -Depth 10)
    )
    Write-Text $transcript (($lines -join "`n") + "`n")
    return [pscustomobject]@{ Id = $Id; SessionId = 'local_' + $Id; Title = $Title; Transcript = $transcript }
}
function Get-Page([string] $Case) {
    $r = Invoke-Orch $Case @('usage', '-Html')
    $path = Join-Path $Case 'state\usage\index.html'
    $html = ''
    if ([IO.File]::Exists($path)) { $html = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) }
    return [pscustomobject]@{ Exit = $r.exit; Out = $r.out; Err = $r.err; Path = $path; Html = $html }
}
function Get-Names([string] $Html) {
    $names = @()
    foreach ($m in [regex]::Matches($Html, 'data-chat-node="([^"]*)"[^>]*data-archived="false"')) { $names += $m.Groups[1].Value }
    return $names
}
function Get-PanelSlice([string] $Html, [string] $Name) {
    $m = [regex]::Match($Html, 'id="panel-' + $Name + '"[\s\S]*?(?=id="panel-|</main>|$)')
    if ($m.Success) { return $m.Value }
    return ''
}
function Get-TabLabel([string] $Html, [string] $Tab) {
    $m = [regex]::Match($Html, 'data-tab="' + $Tab + '"[^>]*>([\s\S]*?)</button>')
    if ($m.Success) { return ([regex]::Replace($m.Groups[1].Value, '<[^>]+>', '')).Trim() }
    return ''
}
function Get-StaleAfter([string] $Html) {
    $m = [regex]::Match($Html, '"staleAfterSeconds"\s*:\s*(\d+)')
    if ($m.Success) { return [int]$m.Groups[1].Value }
    return -1
}

# --- fixture: one root, parent/child/grandchild, orphan, archived -----------------
$case = New-Case 'main'
Set-ChatEnv $case
$rootChat = New-Session $case 'root' 'Grand Orchestrator'
$parent = New-Session $case 'parent' 'Parent Chat' $rootChat.SessionId
$child = New-Session $case 'child' 'Child Chat' $parent.SessionId
$deep = New-Session $case 'deep' 'Deep Chat' $child.SessionId
$orphan = New-Session $case 'orphan' 'Orphan Chat' 'local_missing_parent'
$archived = New-Session $case 'archived' 'Archived Chat' $rootChat.SessionId -Archived
$brief = Join-Path $case 'brief.md'
Write-Text $brief '# Parent bridge brief'
$run = Join-Path $case 'bridge\20261105-120000-1234'
Write-Text (Join-Path $run 'task.txt') ("# Parent bridge brief`r`nTaskFile: " + $brief + "`r`n")
Write-Text (Join-Path $run 'summary.txt') ("TaskFile: " + $brief + "`rnexit: 0`r`n")
$tool = [ordered]@{ type = 'tool_use'; id = 'tool-1'; name = 'pwsh'; input = [ordered]@{ command = ('-TaskFile ' + $brief) } }
$line = ConvertTo-Json ([ordered]@{ type = 'assistant'; message = [ordered]@{ id = 'tool-msg'; content = @($tool) } }) -Compress -Depth 10
[IO.File]::AppendAllText($parent.Transcript, ($line + "`n"), (New-Object Text.UTF8Encoding($false)))

. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChats.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchHandoff.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatAttribution.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchCommands.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchMailbox.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUserCommands.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadGrandPlan.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadState.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatMail.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatView.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatCss.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsage.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageStale.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageSlots.ps1')

Write-Host 'watcher path and chat tree'
$page = Get-Page $case
Check 'usage -Html builds with fixture sessions' ($page.Exit -eq 0 -and $page.Html.Length -gt 0) $page.Err
$watch = Start-OrchWatch $case
$watchOk = $false
try {
    $watchPath = Join-Path $case 'state\usage\index.html'
    $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline) {
        if ([IO.File]::Exists($watchPath)) {
            $watchHtml = [IO.File]::ReadAllText($watchPath, [Text.Encoding]::UTF8)
            if ($watchHtml.Contains('data-chat-node="parent-chat"') -and $watchHtml.Contains('data-chat-node="deep-chat"')) { $watchOk = $true; break }
        }
        Start-Sleep -Milliseconds 500
    }
} finally {
    $null = Invoke-Orch $case @('usage', 'watch', '-Stop')
    try { $null = $watch.WaitForExit(30000) } catch { }
    if (-not $watch.HasExited) { try { $watch.Kill() } catch { } }
}
Check 'the watcher path lists the fixture chats' $watchOk
$names = @(Get-Names $page.Html)
Check 'watcher/page path lists the fixture chats' ($names -contains 'parent-chat' -and $names -contains 'child-chat' -and $names -contains 'deep-chat' -and $names -contains 'orphan-chat') ("names=" + ($names -join ','))
$broken = Invoke-BrokenOrch $case 'OrchChatView.ps1' '$rows = @(Get-OrchChatRows -StateRoot $Root -IncludeArchived)' '$rows = @()' @('usage', '-Html')
$brokenNames = @(Get-Names $broken.Html)
MustDetect 'the fixture chats are asserted: a broken copy lists none' (-not ($brokenNames -contains 'parent-chat')) ("broken=" + ($brokenNames -join ','))

$state = Join-Path $case 'state'
$chat = Get-OrchChatState -Root $state
$group = @($chat.sidebar)[0]
$treeRows = @($group.rows)
$byName = @{}
foreach ($r in $treeRows) { $byName[[string]$r.name] = $r }
Check 'exactly one Grand Orchestrator root group' (@($chat.sidebar).Count -eq 1 -and [string]$group.group -eq 'Grand Orchestrator' -and [string]$treeRows[0].name -eq 'grandplan')
Check 'a child nests under its spawnedFrom parent' ([int]$byName['parent-chat'].depth -eq 1 -and [int]$byName['child-chat'].depth -eq 2 -and [string]$byName['child-chat'].parent -eq 'parent-chat' -and [int]$byName['deep-chat'].depth -eq 3)
Check 'an orphan becomes a direct child of Grand Orchestrator' ([string]$byName['orphan-chat'].parent -eq 'grandplan' -and [int]$byName['orphan-chat'].depth -eq 1)
Check 'the archived chat is present but flagged hidden' ([bool]$byName['archived-chat'].isArchived -and $page.Html.Contains('data-chat-node="archived-chat"'))
Check 'the Grand Orchestrator mark is its real driver (Claude)' ($page.Html.Contains('chat-head-mark') -and $page.Html.Contains('provider-mark driver-claude'))

$flat = Invoke-BrokenOrch $case 'OrchChatTree.ps1' '$nodes[$name].parent = $parent' '$nodes[$name].parent = ''grandplan''' @('chat', '-State')
$flatJson = $null
try { $flatJson = ConvertFrom-Json -InputObject ([string]$flat.out) } catch { $flatJson = $null }
$flatChild = $null
if ($null -ne $flatJson) { foreach ($r in @((@($flatJson.chat.sidebar)[0]).rows)) { if ([string]$r.name -eq 'child-chat') { $flatChild = $r } } }
MustDetect 'the spawnedFrom nesting is asserted: a broken copy flattens it' ($null -eq $flatChild -or [int]$flatChild.depth -ne 2)

Write-Host 'filter keeps parents'
$tree = @(New-OrchChatTree -Infos @($treeRows))
$filtered = @(Get-OrchChatTreeFilter $tree 'deep-chat')
$visible = @{}
foreach ($r in $filtered) { if ([bool]$r.visible) { $visible[[string]$r.name] = $true } }
Check 'filter keeps the parent of a match visible' ($visible.ContainsKey('deep-chat') -and $visible.ContainsKey('child-chat') -and $visible.ContainsKey('parent-chat') -and $visible.ContainsKey('grandplan'))
$brokenTreeDir = Copy-Orch $case 'filter-broken'
$filterPath = Join-Path $brokenTreeDir 'OrchChatTree.ps1'
$filterText = [IO.File]::ReadAllText($filterPath, [Text.Encoding]::UTF8)
Write-Text $filterPath ($filterText.Replace('$visible[$walk] = $true', '$null = $visible.Remove($walk)'))
. (Join-Path $brokenTreeDir 'OrchStore.ps1')
. (Join-Path $brokenTreeDir 'OrchChatTree.ps1')
$brokenFilter = @(Get-OrchChatTreeFilter $tree 'deep-chat')
$brokenVisible = @{}
foreach ($r in $brokenFilter) { if ([bool]$r.visible) { $brokenVisible[[string]$r.name] = $true } }
MustDetect 'the filter parents are asserted: a broken copy drops them' (-not $brokenVisible.ContainsKey('parent-chat'))
. (Join-Path $labRoot 'scripts\orch\OrchChatTree.ps1')

Write-Host 'DeepSeek launch attribution and the unavailable message'
Set-ChatEnv $case
$null = Update-OrchGrandPlanThread -Root $state
$messages = @(Read-OrchThreadMessages -Root $state -Name 'grandplan')
$launch = @($messages | Where-Object { [string]$_.text -like '*-> DeepSeek*' })
Check 'a DeepSeek launch line is attributed to its chat' ($launch.Count -ge 1 -and [string]$launch[0].text -like 'parent-chat -> DeepSeek:*') ("launch=" + (@($launch | ForEach-Object { $_.text }) -join '|'))
$unattributed = @($messages | Where-Object { [string]$_.text -like 'unattributed -> DeepSeek*' })
Check 'unattributed is only the no-rule fallback' ($unattributed.Count -eq 0)
$brokenCase = New-Case 'attrib-broken'
Copy-Item -Path (Join-Path $case 'sessions\*') -Destination (Join-Path $brokenCase 'sessions') -Recurse -Force
Copy-Item -Path (Join-Path $case 'projects\*') -Destination (Join-Path $brokenCase 'projects') -Recurse -Force
Copy-Item -Path (Join-Path $case 'bridge\*') -Destination (Join-Path $brokenCase 'bridge') -Recurse -Force
$brokenAttr = Copy-Orch $brokenCase 'attrib-broken'
$attrPath = Join-Path $brokenAttr 'OrchThreadsDelegations.ps1'
$attrText = [IO.File]::ReadAllText($attrPath, [Text.Encoding]::UTF8)
Write-Text $attrPath ($attrText.Replace('$from = [string]$attribution[$key]; break', '$from = ''unattributed''; break'))
Set-ChatEnv $brokenCase
foreach ($f in @('OrchStore.ps1', 'OrchChats.ps1', 'OrchHandoff.ps1', 'OrchChatAttribution.ps1', 'OrchCommands.ps1', 'OrchMailbox.ps1', 'OrchThreads.ps1', 'OrchThreadGrandPlan.ps1')) { . (Join-Path $brokenAttr $f) }
. (Join-Path $brokenAttr 'OrchThreadsDelegations.ps1')
$null = Update-OrchGrandPlanThread -Root (Join-Path $brokenCase 'state')
$brokenMsgs = @()
$brokenThread = Join-Path $brokenCase 'state\threads\grandplan\thread.jsonl'
if ([IO.File]::Exists($brokenThread)) { foreach ($l in [IO.File]::ReadLines($brokenThread)) { try { $brokenMsgs += (ConvertFrom-Json $l) } catch { } } }
MustDetect 'the launch attribution is asserted: a broken copy says unattributed' (@($brokenMsgs | Where-Object { [string]$_.text -like 'unattributed -> DeepSeek*' }).Count -ge 1)
Set-ChatEnv $case
foreach ($f in @('OrchStore.ps1', 'OrchChats.ps1', 'OrchHandoff.ps1', 'OrchChatAttribution.ps1', 'OrchCommands.ps1', 'OrchMailbox.ps1', 'OrchThreads.ps1', 'OrchThreadGrandPlan.ps1', 'OrchThreadsDelegations.ps1')) { . (Join-Path $labRoot ('scripts\orch\' + $f)) }

# Inject a cache write error: the page shows the message, never 0, and logs once.
$badState = Join-Path $case 'bad-state'
$null = New-Item -ItemType Directory -Path $badState -Force
$cachePath = Join-Path $badState 'usage\chats-cache.json'
$null = New-Item -ItemType Directory -Path $cachePath -Force
$oldLog = Join-Path $badState 'usage\watch.log'
$one = Get-OrchUsageChatViewResult -Root $badState
$two = Get-OrchUsageChatViewResult -Root $badState
Check 'an injected chat error returns chats unavailable, not 0' ([string]::IsNullOrWhiteSpace([string]$one.error) -eq $false -and @($one.rows).Count -eq 0) ([string]$one.error)
$logText = ''
if ([IO.File]::Exists($oldLog)) { $logText = [IO.File]::ReadAllText($oldLog) }
Check 'the injected error is logged once to watch.log' (([regex]::Matches($logText, 'chats unavailable:')).Count -eq 1)
# The in-process render covers the user-visible line for the injected state.
$rendered = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = [ordered]@{ sidebar = @(); threads = @{}; info = @{}; orch = @{}; serverMode = $false; chatsError = [string]$one.error } }) -IncludeData
Check 'the page renders chats unavailable: <message>' ($rendered.Contains('chats unavailable:') -and $rendered.Contains('chat-error')) ([string]$one.error)
$brokenView = Copy-Orch $case 'view-broken'
$viewPath = Join-Path $brokenView 'OrchChatView.ps1'
$viewText = [IO.File]::ReadAllText($viewPath, [Text.Encoding]::UTF8)
Write-Text $viewPath ($viewText.Replace('$result.error = $message', "`$result.error = ''").Replace('Add-OrchChatViewLog $Root $message', '$null = $Root'))
. (Join-Path $brokenView 'OrchChats.ps1')
. (Join-Path $brokenView 'OrchChatView.ps1')
$brokenResult = Get-OrchUsageChatViewResult -Root $badState
MustDetect 'the error message is asserted: a broken copy swallows it' ([string]::IsNullOrWhiteSpace([string]$brokenResult.error))
. (Join-Path $labRoot 'scripts\orch\OrchChats.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatView.ps1')

Write-Host 'message, holds and the action menu'
$mailCase = New-Case 'mail'
Set-ChatEnv $mailCase
$null = New-Session $mailCase 'target' 'Target Chat' 'local_root'
$mailState = Join-Path $mailCase 'state'
$sent = Send-OrchChatMail -Root $mailState -Name 'target-chat' -Text 'hello target'
$inbox = @(Get-ChildItem -LiteralPath (Join-Path $mailState 'mail\target-chat\inbox') -File -Filter '*.json' -ErrorAction SilentlyContinue)
$events = @()
$eventPath = Join-Path $mailState 'events.jsonl'
if ([IO.File]::Exists($eventPath)) { foreach ($l in [IO.File]::ReadLines($eventPath)) { try { $events += (ConvertFrom-Json $l) } catch { } } }
$says = @($events | Where-Object { [string]$_.cmd -eq 'user.say' })
Check 'a sent message creates exactly one mailbox file' ($inbox.Count -eq 1 -and [string]$sent.status -eq 'queued')
Check 'the sent message records one user.say with actor=user-dashboard' ($says.Count -eq 1 -and [string]$says[0].actor -eq 'user-dashboard' -and [string]$says[0].words -eq 'hello target')
$brokenMail = Copy-Orch $mailCase 'mail-broken'
$mailPath = Join-Path $brokenMail 'OrchChatMail.ps1'
$mailText = [IO.File]::ReadAllText($mailPath, [Text.Encoding]::UTF8)
Write-Text $mailPath ($mailText.Replace("`$say = Invoke-UserSay (Add-OrchChatParsed @() @{ words = `$Text; chat = `$Name }) `$Root 'user-dashboard'", "`$say = Invoke-UserSay (Add-OrchChatParsed @() @{ words = `$Text; chat = `$Name }) `$Root 'cli'"))
. (Join-Path $brokenMail 'OrchStore.ps1'); . (Join-Path $brokenMail 'OrchCommands.ps1'); . (Join-Path $brokenMail 'OrchMailbox.ps1'); . (Join-Path $brokenMail 'OrchUserCommands.ps1'); . (Join-Path $brokenMail 'OrchChatTree.ps1'); . (Join-Path $brokenMail 'OrchChatMail.ps1')
$brokenSent = Send-OrchChatMail -Root (Join-Path $mailCase 'broken-mail-state') -Name 'target-chat' -Text 'broken target'
$brokenEvents = @(); $bp = Join-Path $mailCase 'broken-mail-state\events.jsonl'; if ([IO.File]::Exists($bp)) { foreach ($l in [IO.File]::ReadLines($bp)) { try { $brokenEvents += (ConvertFrom-Json $l) } catch { } } }
MustDetect 'the user-dashboard actor is asserted: a broken copy says cli' (@($brokenEvents | Where-Object { [string]$_.cmd -eq 'user.say' -and [string]$_.actor -eq 'cli' }).Count -eq 1)
. (Join-Path $labRoot 'scripts\orch\OrchChatMail.ps1')

$holdCase = New-Case 'holds'
Set-ChatEnv $holdCase
$pause = Set-OrchChatPause -Root (Join-Path $holdCase 'state') -Name 'child-chat' -Words 'pause child'
$stateAfter = (Get-OrchReadState (Join-Path $holdCase 'state')).State
$holdNames = @($stateAfter.holds | ForEach-Object { [string]$_.name })
Check 'pause sets only chat:<slug>' ($holdNames.Count -eq 1 -and $holdNames[0] -eq 'chat:child-chat' -and [string]$pause.hold -eq 'chat:child-chat')
$resume = Clear-OrchChatPause -Root (Join-Path $holdCase 'state') -Name 'child-chat' -Words 'resume child'
$stateAfter2 = (Get-OrchReadState (Join-Path $holdCase 'state')).State
Check 'resume clears only chat:<slug>' (@($stateAfter2.holds).Count -eq 0 -and [string]$resume.hold -eq 'chat:child-chat')
$brokenHold = Copy-Orch $holdCase 'hold-broken'
$holdPath = Join-Path $brokenHold 'OrchChatMail.ps1'
$holdText = [IO.File]::ReadAllText($holdPath, [Text.Encoding]::UTF8)
Write-Text $holdPath ($holdText.Replace("return ('chat:' + (Get-OrchChatSlug `$Name))", "return 'bridge-launch'"))
. (Join-Path $brokenHold 'OrchStore.ps1'); . (Join-Path $brokenHold 'OrchCommands.ps1'); . (Join-Path $brokenHold 'OrchMailbox.ps1'); . (Join-Path $brokenHold 'OrchUserCommands.ps1'); . (Join-Path $brokenHold 'OrchChatTree.ps1'); . (Join-Path $brokenHold 'OrchChatMail.ps1')
$null = Set-OrchChatPause -Root (Join-Path $holdCase 'broken-hold-state') -Name 'child-chat' -Words 'pause'
$brokenHolds = @((Get-OrchReadState (Join-Path $holdCase 'broken-hold-state')).State.holds | ForEach-Object { [string]$_.name })
MustDetect 'the chat:<slug> hold name is asserted: a broken copy sets bridge-launch' ($brokenHolds -contains 'bridge-launch')
. (Join-Path $labRoot 'scripts\orch\OrchChatMail.ps1')

$actions = @(Get-OrchChatActionList)
$actionNames = @($actions | ForEach-Object { [string]$_.action })
$forbidden = @($actionNames | Where-Object { $_ -match '(?i)stop|kill|delete|archive|editor|blender' })
Check 'the action list is exactly send/handoff/pause/resume' ($actionNames.Count -eq 4 -and (@($actionNames | Sort-Object) -join ',') -eq 'chat-handoff,chat-pause,chat-resume,chat-send')
Check 'the action list contains no stop/kill/delete/archive' ($forbidden.Count -eq 0)
$brokenAction = Copy-Orch $case 'action-broken'
$actionPath = Join-Path $brokenAction 'OrchChatTree.ps1'
$actionText = [IO.File]::ReadAllText($actionPath, [Text.Encoding]::UTF8)
$stopLine = "    [ordered]@{ action = 'chat-send'; label = 'Send message' },"
Write-Text $actionPath ($actionText.Replace($stopLine, "    [ordered]@{ action = 'chat-send'; label = 'Send message' },`r`n    [ordered]@{ action = 'stop'; label = 'Stop' },"))
. (Join-Path $brokenAction 'OrchChatTree.ps1')
MustDetect 'the no-stop action list is asserted: a broken copy adds stop' (@(Get-OrchChatActionList | Where-Object { [string]$_.action -eq 'stop' }).Count -eq 1)
. (Join-Path $labRoot 'scripts\orch\OrchChatTree.ps1')

Write-Host 'page: no Chats tab, #chats, server down, no network'
Set-ChatEnv $case
$page = Get-Page $case
Check 'the separate Chats tab is gone' (-not $page.Html.Contains('data-tab="chats"') -and $page.Html.Contains('data-tab="chat"'))
Check '#chats opens the Chat view' ($page.Html.Contains('#chats') -and $page.Html.Contains('select("chat"'))
Check 'the static page has no server token' (-not $page.Html.Contains('window.__ORCH_CTRL__={'))
Check 'server-down actions are disabled with the reason' ($page.Html.Contains('data-chat-server="false"') -and $page.Html.Contains('actions off') -and $page.Html.Contains('disabled'))
Check 'the page has no http(s) resource URLs except 127.0.0.1' (-not [regex]::IsMatch($page.Html, '(?i)https?://(?!127\.0\.0\.1)'))
$emptyCase = New-Case 'empty'
Set-ChatEnv $emptyCase
$emptyPage = Get-Page $emptyCase
Check 'the page builds with no sessions and no mailbox' ($emptyPage.Exit -eq 0 -and $emptyPage.Html.Contains('data-chat-node="grandplan"') -and -not $emptyPage.Html.Contains('id="chats-unavailable"'))
Set-ChatEnv $case
$brokenPage = $page.Html.Replace('data-tab="chat"', 'data-tab="chats"')
MustDetect 'the missing Chats tab is asserted: a broken copy adds it back' ($brokenPage.Contains('data-tab="chats"'))
$external = $page.Html.Replace('</body>', '<script src="https://evil.example/x.js"></script></body>')
MustDetect 'the no-network rule is asserted: a broken copy adds an external script' ([regex]::IsMatch($external, '(?i)https?://(?!127\.0\.0\.1)'))
$noHash = $page.Html.Replace('==="#chats"', '==="#chats-old"')
MustDetect 'the #chats redirect is asserted: a broken copy drops it' (-not ($noHash.Contains('==="#chats"') -and $noHash.Contains('select("chat"')))

Write-Host 'page shell: eight tabs, chat-only panel, overview chrome'
Set-ChatEnv $case
$tabsSeen = @([regex]::Matches($page.Html, '<button[^>]*data-tab="([a-z]+)"') | ForEach-Object { $_.Groups[1].Value })
$tabOrder = @('chat', 'overview', 'running', 'slots', 'agents', 'jobs', 'usage', 'testing')
Check 'the eight tabs are Chat..Testing with Slots after Running' ((($tabsSeen | Select-Object -First 8) -join ',') -eq ($tabOrder -join ',')) ("tabs=" + ($tabsSeen -join ','))
Check 'the body starts in tab-chat' ([regex]::IsMatch($page.Html, '<body[^>]*class="tab-chat"'))
$panelChat = Get-PanelSlice $page.Html 'chat'
$panelOverview = Get-PanelSlice $page.Html 'overview'
$chromeIds = @('live-pill', 'hold-state', 'pause-btn', 'resume-btn', 'refresh-btn', 'serve-note', 'tile-spend', 'tile-tokens', 'tile-agents', 'tile-health', 'tile-mail', 'tile-over')
$chromeInChat = @($chromeIds | Where-Object { $panelChat.Contains('id="' + $_ + '"') })
Check 'the chat panel has only the chat: no header, action bar or KPI tiles' ($panelChat.Length -gt 0 -and $chromeInChat.Count -eq 0 -and -not $panelChat.Contains('class="action-bar"') -and -not $panelChat.Contains('class="top"')) ("found=" + ($chromeInChat -join ','))
$missingInOverview = @($chromeIds | Where-Object { $_ -notin @('live-pill', 'refresh-btn') -and -not $panelOverview.Contains('id="' + $_ + '"') })
Check 'the overview panel holds the header ids, action bar and six KPIs' ($panelOverview.Length -gt 0 -and $missingInOverview.Count -eq 0 -and $panelOverview.Contains('class="action-bar"')) ("missing=" + ($missingInOverview -join ','))
$brokenChrome = [regex]::Replace($page.Html, '(id="panel-chat"[^>]*>)', '$1<span id="tile-spend">broken</span>')
MustDetect 'the chat/overview split is asserted: a broken copy puts a tile in panel-chat' ((Get-PanelSlice $brokenChrome 'chat').Contains('id="tile-spend"'))

$headMatch = [regex]::Match($page.Html, '<([a-zA-Z]+)[^>]*class="chat-head[^"]*"[^>]*>([\s\S]*?)</\1>')
$headHtml = $headMatch.Value
$offline = 'actions off — orch serve not running'
$outsideHead = $page.Html
if ($headMatch.Success) { $outsideHead = $page.Html.Remove($headMatch.Index, $headMatch.Length) }
Check 'the offline line is inside .chat-head only' ($headMatch.Success -and $headHtml.Contains('id="chat-head-offline"') -and $headHtml.Contains($offline) -and -not $page.Html.Contains('id="chat-actions-off"') -and -not $outsideHead.Contains($offline)) ("head=" + [string]$headMatch.Success)
$brokenOffline = $page.Html.Replace('</body>', '<div class="chat-actions-off" id="chat-actions-off">' + $offline + '</div></body>')
MustDetect 'the offline line location is asserted: a broken copy restores the sidebar banner' ($brokenOffline.Contains('id="chat-actions-off"'))

Write-Host 'usage stale threshold from watch.log gaps'
$staleCase = New-Case 'stale'
$staleLines = @()
$staleBase = [DateTime]::UtcNow.AddMinutes(-20)
for ($i = 0; $i -lt 11; $i++) { $staleLines += $staleBase.AddSeconds($i * 80).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture) + ' page updated claude=0 deepseek=0 catchingUp=False nowMs=1 totalsMs=1' }
Write-Text (Join-Path $staleCase 'state\usage\watch.log') (($staleLines -join "`r`n") + "`r`n")
$staleRoot = Join-Path $staleCase 'state'
Set-ChatEnv $staleCase
$stale = Get-OrchUsageStaleAfterSeconds -Root $staleRoot
Check 'the stale threshold is the median gap x2 (11 lines 80 s apart -> 160)' ([int]$stale -eq 160) ("stale=" + [string]$stale)
$stalePage = Get-Page $staleCase
$staleEmbedded = Get-StaleAfter $stalePage.Html
Check 'the page embeds the computed staleAfterSeconds' ([int]$staleEmbedded -eq 160) ("embedded=" + [string]$staleEmbedded)
Check 'age 100 is live and age 200 is stale against the embedded threshold' (-not (100 -gt $staleEmbedded) -and (200 -gt $staleEmbedded)) ("threshold=" + [string]$staleEmbedded)
$forceSixty = "function Get-OrchUsageStaleAfterSeconds {`r`n    param([string] `$Root)`r`n    return 60`r`n}`r`nfunction Get-OrchUsageStaleAfterSecondsReal {"
$brokenStale = Invoke-BrokenOrch $staleCase 'OrchUsageStale.ps1' 'function Get-OrchUsageStaleAfterSeconds {' $forceSixty @('usage', '-Html')
$brokenThreshold = Get-StaleAfter $brokenStale.Html
MustDetect 'the stale threshold is asserted: a broken copy returns 60' ([int]$brokenThreshold -eq 60) ("broken=" + [string]$brokenThreshold)

Write-Host 'Slots tab: holder first, count, injected error'
$slotsCase = New-Case 'slots'
Set-ChatEnv $slotsCase
$null = New-Session $slotsCase 'holder-chat' 'holder-chat'
$null = New-Session $slotsCase 'queued-chat' 'queued-chat'
$null = New-Session $slotsCase 'idle-chat' 'idle-chat'
$slotEvents = @(
    [ordered]@{ seq = 1; utc = '2026-11-05T00:00:01.000Z'; actor = 'tester'; cmd = 'queue.book'; id = 'b1'; owner = 'holder-chat'; kind = 'editor'; booking = 'fixture holder' },
    [ordered]@{ seq = 2; utc = '2026-11-05T00:00:02.000Z'; actor = 'tester'; cmd = 'queue.go'; id = 'b1' },
    [ordered]@{ seq = 3; utc = '2026-11-05T00:00:03.000Z'; actor = 'tester'; cmd = 'queue.book'; id = 'b2'; owner = 'queued-chat'; kind = 'editor'; booking = 'fixture queued' },
    [ordered]@{ seq = 4; utc = '2026-11-05T00:00:04.000Z'; actor = 'tester'; cmd = 'hold.set'; name = 'chat:queued-chat'; reason = 'fixture hold' }
)
Write-Text (Join-Path $slotsCase 'state\events.jsonl') ((($slotEvents | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress -Depth 10 }) -join "`n") + "`n")
$forceZero = "function Get-OrchUsageSlots {`r`n    param([string] `$Root, `$Chats, `$Queue, `$Holds, `$EditorHolder)`r`n    `$r = Get-OrchUsageSlotsReal -Root `$Root -Chats `$Chats -Queue `$Queue -Holds `$Holds -EditorHolder `$EditorHolder`r`n    `$r.count = 0`r`n    return `$r`r`n}`r`nfunction Get-OrchUsageSlotsReal {"
$brokenSlots = Invoke-BrokenOrch $slotsCase 'OrchUsagePageSlots.ps1' 'function Get-OrchUsageSlots {' $forceZero @('usage', '-Html')
MustDetect 'the Slots count is asserted: a broken copy forces count 0' ($brokenSlots.Html.Contains('data-tab="slots"') -and -not $brokenSlots.Html.Contains('Slots (2)')) ("brokenLabel=" + (Get-TabLabel $brokenSlots.Html 'slots'))
$slotChats = @([ordered]@{ name = 'holder-chat'; title = 'holder-chat' }, [ordered]@{ name = 'queued-chat'; title = 'queued-chat' }, [ordered]@{ name = 'idle-chat'; title = 'idle-chat' })
$slotQueue = @([ordered]@{ id = 'b1'; owner = 'holder-chat'; state = 'holding'; booking = 'fixture holder'; holder = 'holder-chat'; bookSeq = 1 }, [ordered]@{ id = 'b2'; owner = 'queued-chat'; state = 'booked'; booking = 'fixture queued'; bookSeq = 3 })
$slotResult = Get-OrchUsageSlots -Root (Join-Path $slotsCase 'state') -Chats $slotChats -Queue $slotQueue -Holds @([ordered]@{ name = 'chat:queued-chat' }) -EditorHolder $null
Check 'the slots helper returns holder-first rows, idle last and count 2' ([int]$slotResult.count -eq 2 -and [string]$slotResult.error -eq '' -and @($slotResult.rows).Count -eq 3 -and [string]$slotResult.rows[0].name -eq 'holder-chat' -and [string]$slotResult.rows[1].name -eq 'queued-chat' -and [string]$slotResult.rows[2].name -eq 'idle-chat') ("count=" + [string]$slotResult.count)
Check 'the slots tab label counts bookings and hides the count on error' ((Get-OrchUsageSlotsTabLabel $slotResult) -eq 'Slots (2)' -and (Get-OrchUsageSlotsTabLabel ([pscustomobject]@{ rows = @(); count = 0; error = 'x' })) -eq 'Slots')
Set-ChatEnv $slotsCase
$slotsPage = Get-Page $slotsCase
$slotsTab = Get-TabLabel $slotsPage.Html 'slots'
$slotsPanel = Get-PanelSlice $slotsPage.Html 'slots'
$holderAt = $slotsPanel.IndexOf('holder-chat')
$queuedAt = $slotsPanel.IndexOf('queued-chat')
Check 'the page has the Slots tab and panel' ($slotsPage.Html.Contains('data-tab="slots"') -and $slotsPanel.Length -gt 0)
Check 'the Slots label counts the bookings and lists holder first with idle present' ($slotsTab -eq 'Slots (2)' -and $holderAt -ge 0 -and $queuedAt -gt $holderAt -and $slotsPanel.Contains('idle-chat')) ("label=$slotsTab")
$env:ORCH_TEST_SLOTS_ERROR = 'fixture slots failed'
try { $slotsErrorPage = Get-Page $slotsCase } finally { Remove-Item -Path Env:ORCH_TEST_SLOTS_ERROR -ErrorAction SilentlyContinue }
$errorLabel = Get-TabLabel $slotsErrorPage.Html 'slots'
Check 'an injected slots error shows slots unavailable and no (0)' ($slotsErrorPage.Html.Contains('slots unavailable:') -and $slotsErrorPage.Html.Contains('fixture slots failed') -and -not $errorLabel.Contains('(0)')) ("label=$errorLabel")
$swallowError = "function Get-OrchUsageSlots {`r`n    param([string] `$Root, `$Chats, `$Queue, `$Holds, `$EditorHolder)`r`n    `$r = Get-OrchUsageSlotsReal -Root `$Root -Chats `$Chats -Queue `$Queue -Holds `$Holds -EditorHolder `$EditorHolder`r`n    `$r.error = ''`r`n    return `$r`r`n}`r`nfunction Get-OrchUsageSlotsReal {"
$env:ORCH_TEST_SLOTS_ERROR = 'fixture slots failed'
try { $brokenError = Invoke-BrokenOrch $slotsCase 'OrchUsagePageSlots.ps1' 'function Get-OrchUsageSlots {' $swallowError @('usage', '-Html') } finally { Remove-Item -Path Env:ORCH_TEST_SLOTS_ERROR -ErrorAction SilentlyContinue }
MustDetect 'the slots error is asserted: a broken copy swallows it' (-not $brokenError.Html.Contains('slots unavailable:'))

Write-Host ''
Write-Host "chat tree: $script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
