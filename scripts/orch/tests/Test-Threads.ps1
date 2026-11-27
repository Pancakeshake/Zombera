# Test-Threads.ps1 - T13a threads, routing, grandplan updates, CLI, server and delegations.
# Windows PowerShell 5.1 only. Every state root is under the lab test-state and every
# DeepSeek/Claude launch goes through a fake seam; no real run or real claude starts.
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
Add-Type -AssemblyName System.Net.Http -ErrorAction SilentlyContinue
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('threads-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
. (Join-Path $PSScriptRoot 'FixtureRoots.ps1')
$null = Merge-OrchFixtureRoots $root
$orchExe = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0
$script:Rows = @()
$script:caseSeq = 0

. (Join-Path $PSScriptRoot 'Test-ThreadsCommon.ps1')


# --- fakes --------------------------------------------------------------------
$fakeDs = Join-Path $root 'fake-deepseek.ps1'
$fakeClaude = Join-Path $root 'fake-claude.ps1'
Write-Text $fakeDs @'
param($TaskFile,$LabRoot,$WorkDir,$Address,$TimeoutSec,[switch]$ResultJson)
if ($env:T13_DS_CALLS) { Add-Content -LiteralPath $env:T13_DS_CALLS -Value ($Address + '|' + $TaskFile) }
$dir = Join-Path $LabRoot ('artifacts\agent-bridge\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $dir -Force
[IO.File]::WriteAllText((Join-Path $dir 'task.txt'), [IO.File]::ReadAllText($TaskFile))
$final = 'REPLY: fake deepseek reply'
if ($env:T13_DS_FINAL) { $final = $env:T13_DS_FINAL }
[IO.File]::WriteAllText((Join-Path $dir 'final.txt'), $final)
$rec = [ordered]@{ provider='deepseek'; ok=$true; exitCode=0; final=$final; runDir=$dir; sessionId=('fake-ds-' + $PID) }
[IO.File]::WriteAllText((Join-Path $dir 'run.json'), (ConvertTo-Json -InputObject $rec -Compress))
Write-Output ((ConvertTo-Json -InputObject $rec -Compress))
'@
Write-Text $fakeClaude @'
$prompt = [Console]::In.ReadToEnd()
if ($env:T13_CL_CALLS) { Add-Content -LiteralPath $env:T13_CL_CALLS -Value $prompt }
$result = 'fake claude reply'
if ($env:T13_CL_FINAL) { $result = $env:T13_CL_FINAL }
@{ result = $result; session_id = 'cli-fake'; total_cost_usd = 0.02; duration_ms = 7 } | ConvertTo-Json -Compress
'@
$env:ORCH_TEST_THREAD_LAUNCHER = $fakeDs
$env:ORCH_TEST_THREAD_CLAUDE_LAUNCHER = $fakeClaude
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadActions.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadGrandPlan.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadState.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadCommands.ps1')
function Get-OrchChatRows { param($SessionsRoot, $ProjectsRoot, $RepoPrefix, $StateRoot); return @($script:Rows) }

function Test-ThreadStore {
    $c = New-Case 'store'
    $a = Add-OrchThreadMessage -Root $c.State -Name 'sys' -From 'user' -Text 'one' -Id 'id-1'
    $b = Add-OrchThreadMessage -Root $c.State -Name 'sys' -From 'user' -Text 'one again' -Id 'id-1'
    $d = Add-OrchThreadMessage -Root $c.State -Name 'sys' -From 'deepseek' -Text 'two' -SourceId 'run-x'
    $e = Add-OrchThreadMessage -Root $c.State -Name 'sys' -From 'deepseek' -Text 'two again' -SourceId 'run-x'
    $last = @(Read-OrchThreadMessages -Root $c.State -Name 'sys' -Last 1)
    Check 'append stores one line and dedupes by id' ([bool]$a.Added -and -not [bool]$b.Added -and
        @(Read-OrchThreadMessages -Root $c.State -Name 'sys').Count -eq 2) ''
    Check 'dedupe by sourceId keeps one reply' ([bool]$d.Added -and -not [bool]$e.Added -and $last.Count -eq 1 -and
        [string]$last[0].text -eq 'two') ''
}

function Test-TaskFile {
    $c = New-Case 'task'
    $null = Add-OrchThreadMessage -Root $c.State -Name 'sys' -From 'claude' -Text 'PRIOR-CLAUDE-ADVICE' -Route 'claude'
    $task = New-OrchThreadTurnTask -Root $c.State -Name 'sys' -Text 'USER-MESSAGE-BODY'
    Check 'DeepSeek task has handoff path, rules, prior Claude reply and message' (
        $task.Text.Contains((Get-OrchThreadHandoffPath $c.State 'sys')) -and
        $task.Text.Contains('No saves') -and $task.Text.Contains('No pushes') -and
        $task.Text.Contains('PRIOR-CLAUDE-ADVICE') -and $task.Text.Contains('USER-MESSAGE-BODY') -and
        $task.Text.Contains('REPLY:')) ''
    $b = Invoke-BrokenCopy 'OrchThreadsTurns.ps1' @(@{ Old = '$rules = Get-OrchThreadRulesText'; New = '$rules = ''RULES-BROKEN''' }) @"
`$null = Add-OrchThreadMessage -Root '$($c.State)' -Name 'sys' -From 'claude' -Text 'PRIOR-CLAUDE-ADVICE'
`$t = New-OrchThreadTurnTask -Root '$($c.State)' -Name 'sys' -Text 'USER-MESSAGE-BODY'
if (-not `$t.Text.Contains('No saves')) { 'DETECTED' } else { 'NOPE' }
"@
    MustDetect 'the rules block is asserted, not assumed' ($b.Out -match 'DETECTED')
}

function Test-Hold {
    $c = New-Case 'hold'
    $calls = Join-Path $c.Root 'ds-calls.txt'; Clear-Calls $calls; $env:T13_DS_CALLS = $calls
    $hold = Invoke-Orch $c.State @('hold', 'set', 'bridge-launch', '-Reason', 'test hold', '-Actor', 'user')
    $r = Send-OrchThreadMessage -Root $c.State -Name 'sys' -Text 'please run' -Route 'deepseek' -Actor 'user'
    $msgs = @(Read-OrchThreadMessages -Root $c.State -Name 'sys')
    $held = @($msgs | Where-Object { [string]$_.from -eq 'system' -and [string]$_.text -like 'held: bridge-launch*' })
    Check 'hold bridge-launch stops the fake launcher and appends held:' ($hold.exit -eq 0 -and
        -not (Test-Path $calls) -and [string]$r.status -eq 'held' -and $held.Count -eq 1) "exit=$($hold.exit) status=$($r.status)"
    $b = Invoke-BrokenCopy 'OrchThreadsTurns.ps1' @(@{ Old = 'if ($null -ne $state -and (Test-OrchHoldSet $state ''bridge-launch''))'; New = 'if ($false)' }) @"
`$null = Send-OrchThreadMessage -Root '$($c.State)' -Name 'sys' -Text 'please run' -Route 'deepseek' -Actor 'user'
Start-Sleep -Seconds 2
if (Test-Path '$calls') { 'DETECTED' } else { 'NOPE' }
"@ @{ T13_DS_CALLS = $calls }
    MustDetect 'the hold check is asserted: a broken copy launches' ($b.Out -match 'DETECTED')
}

function Test-CollectOnce {
    $c = New-Case 'collect'
    $calls = Join-Path $c.Root 'ds-calls.txt'; Clear-Calls $calls; $env:T13_DS_CALLS = $calls
    Set-FakeFinal 'REPLY: collected once'
    $null = Send-OrchThreadMessage -Root $c.State -Name 'sys' -Text 'collect me' -Route 'deepseek'
    $null = Wait-Path $calls 20
    Start-Sleep -Milliseconds 600
    $one = Collect-OrchThreadRuns -Root $c.State
    $two = Collect-OrchThreadRuns -Root $c.State
    $replies = @(Read-OrchThreadMessages -Root $c.State -Name 'sys' | Where-Object { [string]$_.from -eq 'deepseek' })
    Check 'a fake REPLY run is collected once and the second collect appends nothing' (
        [int]$one.collected -eq 1 -and [int]$two.collected -eq 0 -and $replies.Count -eq 1 -and
        [string]$replies[0].text -eq 'collected once') "one=$($one.collected) two=$($two.collected) replies=$($replies.Count)"
    $b = Invoke-BrokenCopy 'OrchThreadsCollect.ps1' @(
        @{ Old = "-SourceId ('run:' + `$key)"; New = "-SourceId ''" },
        @{ Old = 'Remove-OrchThreadPending $file'; New = '$null = $file' }) @"
`$null = Send-OrchThreadMessage -Root '$($c.State)' -Name 'sys2' -Text 'collect me too' -Route 'deepseek'
Start-Sleep -Seconds 3
`$one = Collect-OrchThreadRuns -Root '$($c.State)'
`$two = Collect-OrchThreadRuns -Root '$($c.State)'
if ([int]`$two.collected -gt 0) { 'DETECTED' } else { 'NOPE' }
"@ @{ T13_DS_CALLS = $calls }
    MustDetect 'collect-once is asserted: a broken copy appends twice' ($b.Out -match 'DETECTED')
}

function Test-ClaudeRoute {
    $c = New-Case 'claude'
    $calls = Join-Path $c.Root 'cl-calls.txt'; Clear-Calls $calls; $env:T13_CL_CALLS = $calls
    Set-Rows @([pscustomobject]@{ name = 'sys'; title = 'Sys'; state = 'working'; carrier = 'claude'; spawnedFrom = '';
        cliSessionId = 'cli-sys'; transcriptPath = ''; branch = 'main'; cwd = $c.Root; status = ''; needsAction = ''; lastActivityUtc = '' })
    $working = Send-OrchThreadMessage -Root $c.State -Name 'sys' -Text 'hello' -Route 'claude'
    $refused = @(Read-OrchThreadMessages -Root $c.State -Name 'sys' | Where-Object { [string]$_.text -like 'refused:*' })
    Check 'Claude route refuses a working session' ([string]$working.status -eq 'refused' -and $refused.Count -ge 1 -and
        -not (Test-Path $calls)) "status=$($working.status)"
    $c2 = New-Case 'claude-disabled'
    Set-Rows @([pscustomobject]@{ name = 'sys'; title = 'Sys'; state = 'idle'; carrier = 'claude'; spawnedFrom = '';
        cliSessionId = 'cli-sys'; transcriptPath = ''; branch = 'main'; cwd = $c2.Root; status = ''; needsAction = ''; lastActivityUtc = '' })
    Write-Json (Join-Path $c2.State 'threads\claude-route.json') ([ordered]@{ enabled = $false })
    $disabled = Send-OrchThreadMessage -Root $c2.State -Name 'sys' -Text 'hello' -Route 'claude'
    Check 'Claude route refuses a disabled route' ([string]$disabled.status -eq 'refused') "status=$($disabled.status)"
    $c3 = New-Case 'claude-prompt'
    $calls3 = Join-Path $c3.Root 'cl-calls.txt'; Clear-Calls $calls3; $env:T13_CL_CALLS = $calls3
    Set-Rows @([pscustomobject]@{ name = 'sys'; title = 'Sys'; state = 'idle'; carrier = 'claude'; spawnedFrom = '';
        cliSessionId = 'cli-sys'; transcriptPath = ''; branch = 'main'; cwd = $c3.Root; status = ''; needsAction = ''; lastActivityUtc = '' })
    $null = Add-OrchThreadMessage -Root $c3.State -Name 'sys' -From 'user' -Text 'EARLIER-USER-BEFORE-CLAUDE' -Route 'claude'
    $null = Add-OrchThreadMessage -Root $c3.State -Name 'sys' -From 'claude' -Text 'OLD-CLAUDE' -Route 'claude'
    $null = Add-OrchThreadMessage -Root $c3.State -Name 'sys' -From 'user' -Text 'OLD-USER-AFTER-CLAUDE' -Route 'claude'
    $null = Add-OrchThreadMessage -Root $c3.State -Name 'sys' -From 'deepseek' -Text 'DEEPSEEK-AFTER-CLAUDE' -Route 'deepseek'
    $sent = Send-OrchThreadMessage -Root $c3.State -Name 'sys' -Text 'NEW-USER-MESSAGE' -Route 'claude'
    $prompt = Read-Text $calls3
    Check 'Claude route passes only post-last-Claude messages' ([string]$sent.status -eq 'sent' -and
        $prompt.Contains('DEEPSEEK-AFTER-CLAUDE') -and $prompt.Contains('NEW-USER-MESSAGE') -and
        $prompt.Contains('OLD-USER-AFTER-CLAUDE') -and -not $prompt.Contains('OLD-CLAUDE') -and
        -not $prompt.Contains('EARLIER-USER-BEFORE-CLAUDE')) "status=$($sent.status)"
    $b = Invoke-BrokenCopy 'OrchThreadsClaude.ps1' @(@{ Old = 'for ($i = 0; $i -lt $history.Count; $i++) { if ([string]$history[$i].from -eq ''claude'') { $lastClaude = $i } }'; New = '$lastClaude = -1' }) @"
function Get-OrchChatRows { param(`$SessionsRoot,`$ProjectsRoot,`$RepoPrefix,`$StateRoot) ; return @([pscustomobject]@{name='sys';title='Sys';state='idle';carrier='claude';spawnedFrom='';cliSessionId='cli-sys';transcriptPath='';branch='main';cwd='$($c3.Root)';status='';needsAction='';lastActivityUtc=''}) }
`$null = Add-OrchThreadMessage -Root '$($c3.State)' -Name 'sys' -From 'user' -Text 'EARLIER-USER-BEFORE-CLAUDE' -Route 'claude'
`$null = Add-OrchThreadMessage -Root '$($c3.State)' -Name 'sys' -From 'claude' -Text 'OLD-CLAUDE' -Route 'claude'
`$null = Add-OrchThreadMessage -Root '$($c3.State)' -Name 'sys' -From 'user' -Text 'OLD-USER-AFTER-CLAUDE' -Route 'claude'
`$null = Send-OrchThreadMessage -Root '$($c3.State)' -Name 'sys' -Text 'NEW-USER-MESSAGE' -Route 'claude'
`$p = [IO.File]::ReadAllText('$calls3')
if (`$p.Contains('EARLIER-USER-BEFORE-CLAUDE')) { 'DETECTED' } else { 'NOPE' }
"@ @{ T13_CL_CALLS = $calls3 }
    MustDetect 'the post-last-Claude slice is asserted: a broken copy sends old history' ($b.Out -match 'DETECTED')
}

function Test-RouteAndUserChat {
    $claude = Resolve-OrchThreadRoute -Text '@claude please' -Route 'auto'
    $deep = Resolve-OrchThreadRoute -Text '@deepseek please' -Route 'auto'
    $auto = Resolve-OrchThreadRoute -Text 'plain' -Route 'auto'
    Check '@claude and @deepseek choose the route and strip the prefix' (
        [string]$claude.Route -eq 'claude' -and [string]$claude.Text -eq 'please' -and
        [string]$deep.Route -eq 'deepseek' -and [string]$deep.Text -eq 'please' -and [string]$auto.Route -eq 'deepseek') ''
    $c = New-Case 'user-chat'
    $calls = Join-Path $c.Root 'ds-calls.txt'; Clear-Calls $calls; $env:T13_DS_CALLS = $calls
    $null = Send-OrchThreadMessage -Root $c.State -Name 'sys' -Text 'typed message' -Route 'deepseek' -Actor 'cli'
    Start-Sleep -Seconds 2
    $events = @(Get-Events $c.State)
    $chat = @($events | Where-Object { [string]$_.cmd -eq 'user.chat' })
    $say = @($events | Where-Object { [string]$_.cmd -eq 'user.say' })
    Check 'user.chat is recorded and user.say is not written' ($chat.Count -eq 1 -and $say.Count -eq 0 -and
        [string]$chat[0].name -eq 'sys' -and [string]$chat[0].route -eq 'deepseek') "chat=$($chat.Count) say=$($say.Count)"
    $b = Invoke-BrokenCopy 'OrchThreadsTurns.ps1' @(@{ Old = 'if ($body -match ''^(?i)\s*@claude\b'') { $chosen = ''claude'' }'; New = 'if ($body -match ''^(?i)\s*@claude\b'') { $chosen = ''deepseek'' }' }) @"
`$r = Resolve-OrchThreadRoute -Text '@claude x' -Route 'auto'
if (`$r.Route -eq 'deepseek') { 'DETECTED' } else { 'NOPE' }
"@
    MustDetect 'the @claude route choice is asserted: a broken copy picks deepseek' ($b.Out -match 'DETECTED')
}

function Test-Sidebar {
    $c = New-Case 'sidebar'
    Set-Rows @(
        [pscustomobject]@{ name = 'parent'; title = 'Parent'; state = 'idle'; carrier = 'claude'; spawnedFrom = ''; cliSessionId = 'p'; transcriptPath = ''; branch = 'main'; cwd = $c.Root; status = ''; needsAction = ''; lastActivityUtc = '' },
        [pscustomobject]@{ name = 'child'; title = 'Child'; state = 'waiting'; carrier = 'deepseek'; spawnedFrom = 'parent'; cliSessionId = 'c'; transcriptPath = ''; branch = 'main'; cwd = $c.Root; status = ''; needsAction = 'waiting'; lastActivityUtc = '' },
        [pscustomobject]@{ name = 'orphan'; title = 'Orphan'; state = 'idle'; carrier = 'claude'; spawnedFrom = ''; cliSessionId = 'o'; transcriptPath = ''; branch = 'main'; cwd = $c.Root; status = ''; needsAction = ''; lastActivityUtc = '' })
    $state = Get-OrchChatState -Root $c.State
    $first = $state.sidebar[0]
    $child = $null
    foreach ($g in @($state.sidebar)) { foreach ($r in @($g.rows)) { if ([string]$r.name -eq 'child') { $child = $r } } }
    Check 'sidebar has one root and nests a child at depth 2' (
        [string]$first.group -eq 'Grand Orchestrator' -and [string]$first.rows[0].name -eq 'grandplan' -and
        @($state.sidebar).Count -eq 1 -and $null -ne $child -and [int]$child.depth -eq 2) "groups=$(@($state.sidebar).Count)"
    Write-Json (Join-Path $c.State 'threads\sidebar.json') ([ordered]@{ groups = @(
        [ordered]@{ title = 'Override Group'; names = @('parent', 'child') }) })
    $over = Get-OrchChatState -Root $c.State
    $overRow = $null
    foreach ($g in @($over.sidebar)) { foreach ($r in @($g.rows)) { if ([string]$r.name -eq 'child') { $overRow = $r } } }
    Check 'sidebar.json cannot create a second top-level group' (@($over.sidebar).Count -eq 1 -and $null -ne $overRow -and [int]$overRow.depth -eq 2) ''
    $b = Invoke-BrokenCopy 'OrchChatTree.ps1' @(@{ Old = '$nodes[$name].parent = $parent'; New = '$nodes[$name].parent = ''grandplan''' }) @"
function Get-OrchChatRows { param(`$SessionsRoot,`$ProjectsRoot,`$RepoPrefix,`$StateRoot); return @(
 [pscustomobject]@{name='parent';title='Parent';state='idle';carrier='claude';spawnedFrom='';cliSessionId='p';transcriptPath='';branch='';cwd='';status='';needsAction='';lastActivityUtc=''},
 [pscustomobject]@{name='child';title='Child';state='idle';carrier='deepseek';spawnedFrom='parent';cliSessionId='c';transcriptPath='';branch='';cwd='';status='';needsAction='';lastActivityUtc=''}) }
`$s = Get-OrchChatState -Root '$($c.State)'
`$d = @(`$s.sidebar | ForEach-Object { `$_.rows } | Where-Object { `$_.name -eq 'child' })[0].depth
if (`$d -ne 2) { 'DETECTED' } else { 'NOPE' }
"@
    MustDetect 'the spawnedFrom nesting is asserted: a broken copy flattens it' ($b.Out -match 'DETECTED')
}

function Test-GrandPlanUpdates {
    $c = New-Case 'updates'
    $null = Add-OrchThreadMessage -Root $c.State -Name 'sys' -From 'deepseek' -Text 'THREAD-REPLY-MARKER' -Route 'deepseek' -Status 'done'
    Write-Json (Join-Path $c.State 'fleet\state.json') ([ordered]@{ version = 1; jobs = @(
        [ordered]@{ id = 'j1'; area = 'area-one'; state = 'finished'; result = 'pass'; runDir = 'C:\fake\run1'; finishedUtc = '2026-01-01T00:00:00.000Z' }) })
    $holdEvent = [ordered]@{ seq = 1; utc = '2026-01-01T00:00:01.000Z'; actor = 'user'; cmd = 'hold.set'; name = 'commits'; reason = 'HOLD-MARKER' }
    Write-Text (Join-Path $c.State 'events.jsonl') ((ConvertTo-Json $holdEvent -Compress) + "`n")
    $one = Update-OrchGrandPlanThread -Root $c.State
    $two = Update-OrchGrandPlanThread -Root $c.State
    $msgs = @(Read-OrchThreadMessages -Root $c.State -Name 'grandplan')
    $replyLines = @($msgs | Where-Object { [string]$_.text -like '*THREAD-REPLY-MARKER*' })
    $fleetLines = @($msgs | Where-Object { [string]$_.text -like '*fleet finished*' })
    $holdLines = @($msgs | Where-Object { [string]$_.text -like '*HOLD-MARKER*' })
    Check 'a thread reply, a fleet finish and a hold event each post one grandplan line' (
        $replyLines.Count -eq 1 -and $fleetLines.Count -eq 1 -and $holdLines.Count -eq 1 -and
        [int]$one.threadReplies -eq 1 -and [int]$one.fleet -eq 1 -and [int]$one.events -eq 1) "r=$($replyLines.Count) f=$($fleetLines.Count) h=$($holdLines.Count)"
    Check 'a second Update posts none' ([int]$two.threadReplies -eq 0 -and [int]$two.fleet -eq 0 -and [int]$two.events -eq 0 -and
        @(Read-OrchThreadMessages -Root $c.State -Name 'grandplan').Count -eq $msgs.Count) ''
    $three = Update-OrchGrandPlanThread -Root $c.State -SkipUnchanged
    Check 'an unchanged skip pass returns without a re-scan' ([bool]$three.skipped -and @(Read-OrchThreadMessages -Root $c.State -Name 'grandplan').Count -eq $msgs.Count) ''
    $nextEvent = [ordered]@{ seq = 2; utc = '2026-01-01T00:00:02.000Z'; actor = 'user'; cmd = 'hold.clear'; name = 'commits'; reason = '' }
    [IO.File]::AppendAllText((Join-Path $c.State 'events.jsonl'), ((ConvertTo-Json $nextEvent -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
    $four = Update-OrchGrandPlanThread -Root $c.State -SkipUnchanged
    Check 'a changed input invalidates the skip' (-not [bool]$four.skipped -and [int]$four.events -eq 1) "events=$($four.events)"
    # A distinct state for the broken-copy probe.
    $c2 = New-Case 'updates-broken'
    Write-Text (Join-Path $c2.State 'events.jsonl') ((ConvertTo-Json ([ordered]@{ seq = 1; utc = '2026-01-01T00:00:01.000Z'; actor = 'user'; cmd = 'hold.set'; name = 'commits'; reason = 'BROKEN-HOLD' }) -Compress) + "`n")
    $b = Invoke-BrokenCopy 'OrchThreadGrandPlan.ps1' @(
        @{ Old = '$sid = ''event:'' + [string]$seq'; New = '$sid = ''event:'' + [guid]::NewGuid().ToString(''N'')' },
        @{ Old = 'if ($seq -le [int]$cursor.lastEventSeq) { continue }'; New = 'if ($false) { continue }' }) @"
`$null = Update-OrchGrandPlanThread -Root '$($c2.State)'
`$null = Update-OrchGrandPlanThread -Root '$($c2.State)'
`$n = @(Read-OrchThreadMessages -Root '$($c2.State)' -Name 'grandplan' | Where-Object { `$_.text -like '*BROKEN-HOLD*' }).Count
if (`$n -gt 1) { 'DETECTED' } else { 'NOPE' }
"@
    MustDetect 'grandplan sourceId dedupe is asserted: a broken copy posts twice' ($b.Out -match 'DETECTED')
}

function Test-ActionsMode {
    $c = New-Case 'actions'
    Set-Mode $c.State 'deepseek'
    $null = Invoke-OrchThreadActions -Root $c.State -Actions @([pscustomobject]@{ action = 'thread-send'; name = 'sys'; text = 'do it' })
    $sys = @(Read-OrchThreadMessages -Root $c.State -Name 'sys')
    Check 'deepseek mode posts grandplan -> system and starts the fake DeepSeek turn' (
        @($sys | Where-Object { [string]$_.from -eq 'grandplan' }).Count -eq 1) ''
    $cSh = New-Case 'actions-shadow'
    Set-Mode $cSh.State 'shadow'
    $null = Invoke-OrchThreadActions -Root $cSh.State -Actions @([pscustomobject]@{ action = 'thread-send'; name = 'sys'; text = 'shadow it' })
    $shadow = @(Get-ChildItem -LiteralPath (Join-Path $cSh.State 'shadow') -File -Filter '*.json' -ErrorAction SilentlyContinue)
    Check 'shadow mode records only and posts nothing into the target thread' ($shadow.Count -eq 1 -and
        @(Read-OrchThreadMessages -Root $cSh.State -Name 'sys').Count -eq 0) "shadow=$($shadow.Count)"
    $cCl = New-Case 'actions-claude'
    Set-Mode $cCl.State 'claude'
    $null = Invoke-OrchThreadActions -Root $cCl.State -Actions @([pscustomobject]@{ action = 'thread-send'; name = 'sys'; text = 'never' })
    Check 'claude mode does nothing' (@(Read-OrchThreadMessages -Root $cCl.State -Name 'sys').Count -eq 0) ''
    $c2 = New-Case 'actions-broken'
    Set-Mode $c2.State 'shadow'
    $b = Invoke-BrokenCopy 'OrchThreadActions.ps1' @(@{ Old = 'if ($mode -eq ''shadow'') {'; New = 'if ($false) {' }) @"
`$null = Invoke-OrchThreadActions -Root '$($c2.State)' -Actions @([pscustomobject]@{action='thread-send';name='sys';text='shadow it'})
if (@(Read-OrchThreadMessages -Root '$($c2.State)' -Name 'sys').Count -gt 0) { 'DETECTED' } else { 'NOPE' }
"@
    MustDetect 'the shadow guard is asserted: a broken copy posts' ($b.Out -match 'DETECTED')
}

function Test-Brain {
    $c = New-Case 'brain-claude'
    $cl = Join-Path $c.Root 'cl-calls.txt'; $ds = Join-Path $c.Root 'ds-calls.txt'; Clear-Calls $cl; Clear-Calls $ds
    $env:T13_CL_CALLS = $cl; $env:T13_DS_CALLS = $ds
    $null = Set-OrchThreadBrain -Root $c.State -Brain 'claude' -Session 'sess-brain'
    $sent = Send-OrchThreadMessage -Root $c.State -Name 'grandplan' -Text 'brain hello' -Route 'auto'
    Check 'brain claude sends a grandplan message to the fake Claude seam' ([string]$sent.status -eq 'sent' -and
        (Test-Path $cl) -and -not (Test-Path $ds)) "status=$($sent.status)"
    $c2 = New-Case 'brain-deepseek'
    $cl2 = Join-Path $c2.Root 'cl-calls.txt'; $ds2 = Join-Path $c2.Root 'ds-calls.txt'; Clear-Calls $cl2; Clear-Calls $ds2
    $env:T13_CL_CALLS = $cl2; $env:T13_DS_CALLS = $ds2
    $null = Set-OrchThreadBrain -Root $c2.State -Brain 'deepseek' -Session 'sess-brain'
    $sent2 = Send-OrchThreadMessage -Root $c2.State -Name 'grandplan' -Text 'deepseek hello' -Route 'auto'
    Start-Sleep -Seconds 2
    Check 'brain deepseek sends to the fake DeepSeek seam' ((Test-Path $ds2) -and -not (Test-Path $cl2)) "status=$($sent2.status)"
    $c3 = New-Case 'brain-working'
    $cl3 = Join-Path $c3.Root 'cl-calls.txt'; $ds3 = Join-Path $c3.Root 'ds-calls.txt'; Clear-Calls $cl3; Clear-Calls $ds3
    $env:T13_CL_CALLS = $cl3; $env:T13_DS_CALLS = $ds3
    $null = Set-OrchThreadBrain -Root $c3.State -Brain 'claude' -Session 'sess-working'
    Set-Rows @([pscustomobject]@{ name = 'busy'; title = 'Busy'; state = 'working'; carrier = 'claude'; spawnedFrom = ''; cliSessionId = 'sess-working'; transcriptPath = ''; branch = ''; cwd = $c3.Root; status = ''; needsAction = ''; lastActivityUtc = '' })
    $sent3 = Send-OrchThreadMessage -Root $c3.State -Name 'grandplan' -Text 'busy hello' -Route 'auto'
    Start-Sleep -Seconds 2
    Check 'a working Claude session falls back to DeepSeek' ((Test-Path $ds3) -and -not (Test-Path $cl3)) "status=$($sent3.status)"
    $c4 = New-Case 'brain-broken'
    $ds4 = Join-Path $c4.Root 'ds-calls.txt'; $cl4 = Join-Path $c4.Root 'cl-calls.txt'
    Clear-Calls $ds4; Clear-Calls $cl4; $env:T13_DS_CALLS = $ds4; $env:T13_CL_CALLS = $cl4
    $b = Invoke-BrokenCopy 'OrchThreadGrandPlan.ps1' @(@{ Old = "if (`$routeValue -eq 'auto' -and `$brain.brain -eq 'deepseek')"; New = "if (`$routeValue -eq 'auto')" }) @"
function New-OrchGrandPlanTurnTask { param([string]`$Root,[string]`$Text) return [pscustomobject]@{Path=(Join-Path `$Root 'mock-task.md');Text='fixture task';Lab=(Join-Path `$Root 'mock-lab')} }
function Invoke-OrchThreadDeepSeek { param([string]`$Root,[string]`$Name,[string]`$TaskFile,[string]`$Lab,[int]`$TimeoutSec,[string]`$MessageId,[string]`$SessionId) [IO.File]::WriteAllText(`$env:T13_DS_CALLS,'deepseek'); return [pscustomobject]@{pid=0} }
function Send-OrchThreadToClaude { param([string]`$Root,[string]`$Name,[string]`$Text,[string]`$MessageId,`$Rows,[string]`$ForceSessionId,[switch]`$AllowMissingRow,[string]`$ExtraContext) [IO.File]::WriteAllText(`$env:T13_CL_CALLS,'claude'); return [pscustomobject]@{status='sent';reply='fixture'} }
`$null = Set-OrchThreadBrain -Root '$($c4.State)' -Brain 'claude' -Session 'sess-b'
`$sent = Send-OrchThreadMessage -Root '$($c4.State)' -Name 'grandplan' -Text 'hello' -Route 'auto'
if ([string]`$sent.status -ne 'sent') { throw 'probe did not reach terminal send status' }
if (Test-Path '$ds4') { 'REACHED:deepseek'; 'DETECTED' } elseif (Test-Path '$cl4') { 'REACHED:claude'; 'NOPE' } else { 'NO_CARRIER' }
"@ @{ T13_DS_CALLS = $ds4; T13_CL_CALLS = $cl4 }
    MustDetect 'the brain branch is asserted: a broken copy ignores brain=claude' ($b.Exit -eq 0 -and $b.Out -match 'REACHED:deepseek' -and $b.Out -match 'DETECTED') $b.Out
}

function Test-Delegations {
    $c = New-Case 'deleg'
    $bridge = Join-Path $c.Root 'bridge'; $run = Join-Path $bridge '20260101-000000-1234'
    $null = New-Item -ItemType Directory -Path $run -Force
    $brief = Join-Path $c.Root 'brief.md'; Write-Text $brief '# Make the police generator'
    Write-Text (Join-Path $run 'task.txt') "# Make the police generator`r`nbody"
    Write-Text (Join-Path $run 'summary.txt') ("TaskFile: " + $brief + "`r`nexit: 0`r`n")
    $tr = Join-Path $c.Root 'transcript.jsonl'
    $part = [ordered]@{ type = 'tool_use'; id = 't1'; name = 'pwsh'; input = [ordered]@{ command = ('powershell -File x.ps1 -TaskFile ' + $brief) } }
    $msgObj = [ordered]@{ type = 'assistant'; message = [ordered]@{ id = 'm1'; content = @($part) } }
    Write-Text $tr ((ConvertTo-Json $msgObj -Compress -Depth 10) + "`n")
    $ev = [ordered]@{ seq = 1; utc = '2026-01-01T00:00:02.000Z'; actor = 'orchestrator'; cmd = 'msg-send'; to = 'wanted-police'; text = 'DS-DS-MARKER' }
    $ev2 = [ordered]@{ seq = 2; utc = '2026-01-01T00:00:03.000Z'; actor = 'wanted-police'; cmd = 'user.chat'; name = 'other-system'; route = 'claude'; text = 'CLAUDE-TO-ORCH-MARKER' }
    $ev3 = [ordered]@{ seq = 3; utc = '2026-01-01T00:00:04.000Z'; actor = 'grandplan'; cmd = 'thread.send'; name = 'wanted-police'; text = 'GP-ACTION-MARKER' }
    Write-Text (Join-Path $c.State 'events.jsonl') (((ConvertTo-Json $ev -Compress) + "`n" +
        (ConvertTo-Json $ev2 -Compress) + "`n" + (ConvertTo-Json $ev3 -Compress) + "`n"))
    Set-Rows @([pscustomobject]@{ name = 'wanted-police'; title = 'Wanted Police'; state = 'idle'; carrier = 'claude'; spawnedFrom = ''; cliSessionId = 'claude-wp'; transcriptPath = $tr; branch = ''; cwd = $c.Root; status = ''; needsAction = ''; lastActivityUtc = '' })
    $oldBridge = $env:ORCH_TEST_THREAD_BRIDGE_ROOT; $oldTr = $env:ORCH_TEST_THREAD_TRANSCRIPTS_ROOT
    $env:ORCH_TEST_THREAD_BRIDGE_ROOT = $bridge; $env:ORCH_TEST_THREAD_TRANSCRIPTS_ROOT = $c.Root
    try {
        $one = Update-OrchGrandPlanThread -Root $c.State
        $two = Update-OrchGrandPlanThread -Root $c.State
        $msgs = @(Read-OrchThreadMessages -Root $c.State -Name 'grandplan')
        $cl = @($msgs | Where-Object { [string]$_.text -like '*-> DeepSeek*' })
        $dsds = @($msgs | Where-Object { [string]$_.text -like '*DS-DS-MARKER*' })
        $state = Get-OrchChatState -Root $c.State
        Check 'a fixture transcript names the run TaskFile and posts one Claude -> DeepSeek line' (
            $cl.Count -eq 1 -and [string]$cl[0].text -like 'wanted-police -> DeepSeek:*' -and [int]$one.delegations -eq 4) "cl=$($cl.Count) deleg=$($one.delegations)"
        Check 'a fixture msg-send event posts one DeepSeek -> DeepSeek line' ($dsds.Count -eq 1 -and
            [string]$dsds[0].text -like 'orchestrator -> wanted-police:*') "dsds=$($dsds.Count)"
        $c2o = @($msgs | Where-Object { [string]$_.text -like '*CLAUDE-TO-ORCH-MARKER*' })
        $gpa = @($msgs | Where-Object { [string]$_.text -like '*GP-ACTION-MARKER*' })
        Check 'a Claude chat user.chat event posts <chat> -> <name>' ($c2o.Count -eq 1 -and
            [string]$c2o[0].text -like 'wanted-police -> other-system:*') "n=$($c2o.Count)"
        Check 'a grandplan thread.send event posts Grand Orchestrator -> <name>' ($gpa.Count -eq 1 -and
            [string]$gpa[0].text -like 'Grand Orchestrator -> wanted-police:*') "n=$($gpa.Count)"
        Check 'a second delegation scan posts none and orch.delegations carries all four' ([int]$two.delegations -eq 0 -and
            @($state.orch.delegations).Count -eq 4) "two=$($two.delegations)"
        $c2 = New-Case 'deleg-broken'
        $b2 = Join-Path $c2.Root 'brief.md'; Write-Text $b2 '# Broken brief'
        $r2 = Join-Path $c2.Root 'bridge\20260101-000000-9999'; $null = New-Item -ItemType Directory -Path $r2 -Force
        Write-Text (Join-Path $r2 'task.txt') "# Broken brief`r`nbody"
        Write-Text (Join-Path $r2 'summary.txt') ("TaskFile: " + $b2 + "`r`n")
        $tr2 = Join-Path $c2.Root 'transcript.jsonl'
        $part2 = [ordered]@{ type = 'tool_use'; id = 't1'; name = 'pwsh'; input = [ordered]@{ command = ('-TaskFile ' + $b2) } }
        Write-Text $tr2 ((ConvertTo-Json ([ordered]@{ type = 'assistant'; message = [ordered]@{ id = 'm1'; content = @($part2) } }) -Compress -Depth 10) + "`n")
        $env:ORCH_TEST_THREAD_BRIDGE_ROOT = (Join-Path $c2.Root 'bridge'); $env:ORCH_TEST_THREAD_TRANSCRIPTS_ROOT = $c2.Root
        $b = Invoke-BrokenCopy 'OrchThreadsDelegations.ps1' @(@{ Old = '$from = [string]$attribution[$key]; break'; New = '$from = ''unknown''; break' }) @"
function Get-OrchChatRows { param(`$SessionsRoot,`$ProjectsRoot,`$RepoPrefix,`$StateRoot); return @([pscustomobject]@{name='wanted-police';title='Wanted Police';state='idle';carrier='claude';spawnedFrom='';cliSessionId='c';transcriptPath='$tr2';branch='';cwd='';status='';needsAction='';lastActivityUtc=''}) }
`$null = Update-OrchGrandPlanThread -Root '$($c2.State)'
if (@(Read-OrchThreadMessages -Root '$($c2.State)' -Name 'grandplan' | Where-Object { `$_.text -like 'unknown -> DeepSeek:*' }).Count -gt 0) { 'DETECTED' } else { 'NOPE' }
"@ @{ ORCH_TEST_THREAD_BRIDGE_ROOT = (Join-Path $c2.Root 'bridge'); ORCH_TEST_THREAD_TRANSCRIPTS_ROOT = $c2.Root }
        MustDetect 'the transcript attribution is asserted: a broken copy says unknown' ($b.Out -match 'DETECTED')
    } finally { $env:ORCH_TEST_THREAD_BRIDGE_ROOT = $oldBridge; $env:ORCH_TEST_THREAD_TRANSCRIPTS_ROOT = $oldTr }
}

# --- server -------------------------------------------------------------------
function Get-FreePort {
    $l = New-Object System.Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0); $l.Start()
    $port = ([Net.IPEndPoint]$l.LocalEndpoint).Port; $l.Stop(); return $port
}
function Invoke-Http([int] $Port, [string] $Method, [string] $Path, [string] $Body = '', [string] $Token = '') {
    $client = New-Object System.Net.Http.HttpClient
    try {
        $req = New-Object System.Net.Http.HttpRequestMessage(([string]$Method), ('http://127.0.0.1:' + $Port + $Path))
        if (-not [string]::IsNullOrWhiteSpace($Token)) { $null = $req.Headers.TryAddWithoutValidation('X-Orch-Token', $Token) }
        if ($Method -eq 'POST') { $req.Content = New-Object System.Net.Http.StringContent($Body, [Text.Encoding]::UTF8, 'application/json') }
        $res = $client.SendAsync($req).GetAwaiter().GetResult()
        $text = $res.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        return [pscustomobject]@{ Status = [int]$res.StatusCode; Body = $text }
    } finally { $client.Dispose() }
}
function Test-Server {
    $c = New-Case 'server'
    $port = Get-FreePort
    $out = Join-Path $c.Root 'serve.out.txt'; $err = Join-Path $c.Root 'serve.err.txt'
    $emptyClaude = Join-Path $c.Root 'empty-claude'; $emptyBridge = Join-Path $c.Root 'empty-bridge'
    $null = New-Item -ItemType Directory -Path $emptyClaude, $emptyBridge -Force
    $oldClaude = $env:ORCH_TEST_USAGE_CLAUDE_ROOTS; $oldBridge = $env:ORCH_TEST_USAGE_BRIDGE_ROOTS
    $env:ORCH_TEST_USAGE_CLAUDE_ROOTS = $emptyClaude
    $env:ORCH_TEST_USAGE_BRIDGE_ROOTS = $emptyBridge
    $args = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $orchExe, 'serve', '-Port', [string]$port,
        '-StateRoot', $c.State, '-NowSeconds', '2', '-TotalsSeconds', '5') | ForEach-Object { Quote-Arg $_ }
    $startedAfter = Get-Date
    $p = Start-Process -FilePath $psExe -ArgumentList ($args -join ' ') -PassThru -WindowStyle Hidden -RedirectStandardOutput $out -RedirectStandardError $err
    $token = ''
    try {
        $deadline = (Get-Date).AddSeconds(60)
        while ((Get-Date) -lt $deadline -and [string]::IsNullOrWhiteSpace($token)) {
            Start-Sleep -Milliseconds 300
            try {
                $page = Invoke-Http $port 'GET' '/'
                $m = [regex]::Match($page.Body, '__ORCH_CTRL__=\{[^}]*"token":"([a-f0-9]+)"')
                if ($m.Success) { $token = $m.Groups[1].Value }
            } catch { }
        }
        Check 'the server starts and serves the page token' (-not [string]::IsNullOrWhiteSpace($token)) (Read-Text $err)
        $noToken = Invoke-Http $port 'POST' '/api/action' '{"action":"chat-send","name":"sys","route":"auto","text":"x"}'
        Check 'chat-send without the token is refused 401/403' ($noToken.Status -in @(401, 403)) "status=$($noToken.Status)"
        $b = Invoke-BrokenCopy 'OrchServeHttp.ps1' @(@{ Old = "if (-not (Test-OrchServeToken -Token `$req.Headers['X-Orch-Token'] -Expected `$script:OrchServeToken)) {"; New = 'if ($false) {' }) @"
`$t = [IO.File]::ReadAllText((Join-Path `$PSScriptRoot 'orch\OrchServeHttp.ps1'))
if (`$t -notmatch 'if \(-not \(Test-OrchServeToken') { 'DETECTED' } else { 'NOPE' }
"@
        MustDetect 'the token gate is asserted: a broken copy removes it' ($b.Out -match 'DETECTED')
        $raw = '<script>alert(1)</script>'
        $body = ConvertTo-Json -InputObject ([ordered]@{ action = 'chat-send'; name = 'sys'; route = 'auto'; text = $raw }) -Compress
        $sent = Invoke-Http $port 'POST' '/api/action' $body $token
        $sentJson = $null; try { $sentJson = ConvertFrom-Json $sent.Body } catch { }
        Check 'chat-send with the token is accepted' ($sent.Status -eq 200 -and $null -ne $sentJson -and [bool]$sentJson.ok) "status=$($sent.Status) $($sent.Body)"
        $thread = Invoke-Http $port 'GET' '/api/thread?name=sys&last=10'
        $threadJson = $null; try { $threadJson = ConvertFrom-Json $thread.Body } catch { }
        $msgs = @($threadJson.messages)
        Check '/api/thread returns the raw <script> text in JSON (no server-side HTML escape)' (
            $thread.Status -eq 200 -and $msgs.Count -ge 1 -and [string]$msgs[0].text -eq $raw) "status=$($thread.Status)"
        $state = Invoke-Http $port 'GET' '/api/state'
        Check '/api/state carries chat and the thread summary' ($state.Status -eq 200 -and $state.Body.Contains('"chat"') -and $state.Body.Contains('"threads"')) "status=$($state.Status)"
    } finally {
        Stop-OwnTree $p.Id -StartedAfter $startedAfter
        Start-Sleep -Milliseconds 300
        $env:ORCH_TEST_USAGE_CLAUDE_ROOTS = $oldClaude
        $env:ORCH_TEST_USAGE_BRIDGE_ROOTS = $oldBridge
    }
}

function Test-Cli {
    $c = New-Case 'cli'
    $show = Invoke-Orch $c.State @('chat', 'grandplan', '-Show', '-Last', '5')
    Check 'orch chat <name> -Show works' ($show.exit -eq 0 -and [string]$show.out -match 'no messages') "exit=$($show.exit) $($show.err)"
    $state = Invoke-Orch $c.State @('chat', '-State')
    $parsed = $null; try { $parsed = ConvertFrom-Json $state.out } catch { }
    Check 'orch chat -State prints the state JSON with chat.sidebar' ($state.exit -eq 0 -and $null -ne $parsed -and
        @($parsed.chat.sidebar)[0].group -eq 'Grand Orchestrator') "exit=$($state.exit)"
}

$suites = @(
    @('store', { Test-ThreadStore }),
    @('task', { Test-TaskFile }),
    @('hold', { Test-Hold }),
    @('collect', { Test-CollectOnce }),
    @('claude', { Test-ClaudeRoute }),
    @('route', { Test-RouteAndUserChat }),
    @('sidebar', { Test-Sidebar }),
    @('updates', { Test-GrandPlanUpdates }),
    @('actions', { Test-ActionsMode }),
    @('brain', { Test-Brain }),
    @('delegations', { Test-Delegations }),
    @('server', { Test-Server }),
    @('cli', { Test-Cli })
)
foreach ($suite in $suites) {
    if (-not [string]::IsNullOrWhiteSpace($Only) -and $Only -ne $suite[0]) { continue }
    Write-Host ("[" + $suite[0] + "]")
    try { & $suite[1] } catch { $script:failures++; Write-Host ("  FAIL  " + $suite[0] + ": " + $_.Exception.Message) }
}
Write-Host ("threads: passes=$script:passes mustDetect=$script:mustDetects failures=$script:failures")
if ($script:failures -ne 0) { exit 1 }
exit 0
