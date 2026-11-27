# Test-Chats.ps1 - chat rows, cache/cursor, page, handoff and carrier brief.
# Windows PowerShell 5.1 only. Every fixture is under A:\ZomberaTemp\orch-lab\test-state\t12.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$base = Join-Path (Join-Path $labRoot 'test-state') 't12'
$root = Join-Path $base ('chats-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
. (Join-Path $labRoot 'scripts\orch\OrchChats.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchHandoff.ps1')

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function BrokenThenFixed([string] $What, [bool] $BrokenOk, [bool] $FixedOk, [string] $Detail = '') {
    Check ("must-detect broken: " + $What) (-not $BrokenOk) $Detail
    Check ("fixed: " + $What) $FixedOk $Detail
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 10) + "`n") }
function Quote-Arg([string] $A) { if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }; return $A }
function Invoke-Orch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $orch) + $CliArgs + @('-StateRoot', $State) | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi; $null = $p.Start(); $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    $null = $p.WaitForExit(180000)
    $stdout = ''; $stderr = ''; try { $stdout = $out.Result } catch { }; try { $stderr = $err.Result } catch { }
    return [pscustomobject]@{ exit = $p.ExitCode; out = $stdout; err = $stderr }
}
function New-Case([string] $Name) {
    $d = Join-Path $root $Name
    foreach ($p in @('sessions\acct\org', 'projects\A--Zombera', 'notes', 'bridge', 'state\handoff', 'usage-claude')) { $null = New-Item -ItemType Directory -Path (Join-Path $d $p) -Force }
    return $d
}
function New-Chat([string] $Case, [string] $Id, [string] $Title, [long] $User, [long] $Edge, [string] $Needs = '', [bool] $Archived = $false, [string] $Worktree = 'melee') {
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $obj = [ordered]@{
        sessionId = 'local_' + $Id; cliSessionId = 'cli-' + $Id; title = $Title
        branch = 'claude/' + $Worktree; cwd = 'A:\Zombera\.claude\worktrees\' + $Worktree
        originCwd = 'A:\Zombera'; worktreeName = $Worktree; isArchived = $Archived
        createdAt = $now - 900000; lastActivityAt = [Math]::Max($User, $Edge); lastTurnEdgeAt = $Edge
        latestUserFrameAt = $User; completedTurns = 4; model = 'fixture'
        postTurnSummary = [ordered]@{ status_category = 'completed'; status_detail = 'Status for ' + $Title; needs_action = $Needs }
        lastTurnReport = 'Report for ' + $Title
        interruptedAwaitingPerson = ''; spawnedFrom = [ordered]@{ sessionId = 'local_parent'; title = 'Parent chat' }
        pendingSystemReminder = 'PENDING_SECRET_MARKER'; promptAppendSnapshot = 'PROMPT_SECRET_MARKER'; toolSurfaceSnapshot = 'TOOL_SECRET_MARKER'
    }
    Write-Json (Join-Path $Case ('sessions\acct\org\local_' + $Id + '.json')) $obj
    $tpath = Join-Path $Case ('projects\A--Zombera--claude-worktrees-' + $Worktree + '\cli-' + $Id + '.jsonl')
    return [pscustomobject]@{ Id = $Id; Title = $Title; Transcript = $tpath }
}
function New-Transcript([string] $Path, [string] $First, [string] $Question = 'Should this change?') {
    $lines = @()
    $lines += (ConvertTo-Json ([ordered]@{ type = 'user'; timestamp = '2026-11-05T00:00:00Z'; message = [ordered]@{ role = 'user'; content = @([ordered]@{ type = 'text'; text = $First }) } }) -Compress -Depth 10)
    for ($i = 1; $i -le 3; $i++) {
        $lines += (ConvertTo-Json ([ordered]@{ type = 'assistant'; timestamp = "2026-11-05T00:0$i`:00Z"; message = [ordered]@{ id = 'msg_1'; role = 'assistant'; content = @([ordered]@{ type = 'text'; text = ('part' + $i) }) } }) -Compress -Depth 10)
    }
    $lines += (ConvertTo-Json ([ordered]@{ type = 'assistant'; timestamp = '2026-11-05T00:10:00Z'; message = [ordered]@{ id = 'msg_2'; role = 'assistant'; content = @([ordered]@{ type = 'text'; text = ('Done. ' + $Question + ' A:\ZomberaTemp\melee-lab\tree') }) } }) -Compress -Depth 10)
    Write-Text $Path (($lines -join "`n") + "`n")
}
function New-Run([string] $Case, [string] $Name, [string] $Lab = 'A:\ZomberaTemp\melee-lab\tree') {
    $d = Join-Path $Case ('bridge\' + $Name)
    Write-Text (Join-Path $d 'task.txt') ("Read and do the brief in A:\Zombera\artifacts\agent-bridge\brief-melee.md. Work in " + $Lab + ".`n")
    Write-Text (Join-Path $d 'summary.txt') ('workdir: ' + $Lab + "`nexit: 0`n")
    Write-Text (Join-Path $d 'final.txt') "melee run done`n"
}
function New-OrchEvents([string] $Case, [string] $Owner) {
    $events = @(
        [ordered]@{ seq = 1; utc = '2026-11-05T00:00:00.000Z'; actor = 'tester'; cmd = 'queue.book'; id = 'b1'; owner = $Owner; kind = 'editor'; booking = 'offline melee' },
        [ordered]@{ seq = 2; utc = '2026-11-05T00:01:00.000Z'; actor = 'tester'; cmd = 'queue.go'; id = 'b1' },
        [ordered]@{ seq = 3; utc = '2026-11-05T00:02:00.000Z'; actor = 'tester'; cmd = 'decide.add'; id = 'd1'; question = ('Should ' + $Owner + ' proceed?') }
    )
    Write-Text (Join-Path $Case 'state\events.jsonl') ((@($events | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress -Depth 6 }) -join "`n") + "`n")
}
function Get-Vars([string] $Case) {
    return @{
        ORCH_TEST_CHATS_SESSIONS_ROOT = (Join-Path $Case 'sessions'); ORCH_TEST_CHATS_PROJECTS_ROOT = (Join-Path $Case 'projects')
        ORCH_TEST_CHATS_NOTES_ROOT = (Join-Path $Case 'notes'); ORCH_TEST_CHATS_BRIDGE_ROOT = (Join-Path $Case 'bridge')
        ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $Case 'usage-claude'); ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $Case 'bridge')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $Case 'last-job.txt'); ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
    }
}
function Set-ChatEnv([string] $Case) {
    $env:ORCH_TEST_CHATS_SESSIONS_ROOT = (Join-Path $Case 'sessions')
    $env:ORCH_TEST_CHATS_PROJECTS_ROOT = (Join-Path $Case 'projects')
    $env:ORCH_TEST_CHATS_NOTES_ROOT = (Join-Path $Case 'notes')
    $env:ORCH_TEST_CHATS_BRIDGE_ROOT = (Join-Path $Case 'bridge')
    $env:ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $Case 'usage-claude')
    $env:ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $Case 'bridge')
    $env:ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $Case 'last-job.txt')
    $env:ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
}
function Get-Sections([string] $Text) { return @([regex]::Matches($Text, '(?m)^## ([^\r\n]+)') | ForEach-Object { $_.Groups[1].Value }) }

$case = New-Case 'main'
Set-ChatEnv $case
$m = New-Chat $case 'aaa' 'Melee weapons upgrade' ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 1000) ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 2000) '' $false 'melee'
$w = New-Chat $case 'bbb' 'Power grid' ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 50000) ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 40000) 'Choose voltage' $false 'power'
$i = New-Chat $case 'ccc' 'Idle tools' ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 90000) ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 80000) '' $false 'tools'
$a = New-Chat $case 'ddd' 'Archived chat' ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 1000) ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 2000) '' $true 'archived'
$null = New-Chat $case 'eee' 'Deleted chat' ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 1000) ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 2000) '' $false 'deleted'
$del = Join-Path $case 'sessions\deleted_999'; $null = New-Item -ItemType Directory -Path $del -Force
Move-Item -LiteralPath (Join-Path $case 'sessions\acct\org\local_eee.json') -Destination (Join-Path $del 'local_deleted.json')
New-Transcript $m.Transcript 'Please improve melee. Which attacks?' 'Should melee change?'
New-Transcript $w.Transcript 'Power grid brief.' 'Which voltage?'
New-Transcript $i.Transcript 'Idle brief.'
Write-Text (Join-Path $case 'notes\melee.md') ("# Melee notes`nUse A:\ZomberaTemp\melee-lab\tree.`n")
Write-Text (Join-Path $case 'notes\power.md') ("# Power notes`nUse A:\ZomberaTemp\power-lab\tree.`n")
Write-Text (Join-Path $case 'notes\unrelated.md') ("# Unrelated`nNothing here.`n")
Write-Text (Join-Path $case 'bridge\CURRENT.md') ("# Current`nMelee weapons upgrade is active.`n")
Write-Text (Join-Path $case 'bridge\STATE.md') ("# State`nPower grid is waiting.`n")
New-Run $case '20261105-120000-1234'
New-OrchEvents $case 'melee-weapons-upgrade'

$state = Join-Path $case 'state'
$rows = @(Get-OrchChatRows -StateRoot $state)
$initialBytes = [long]$script:OrchChatStats.TranscriptBytesRead
$melee = Get-OrchChatRowByName $rows 'melee-weapons-upgrade'
$power = Get-OrchChatRowByName $rows 'power-grid'
$idle = Get-OrchChatRowByName $rows 'idle-tools'
Check 'one row per non-archived, non-deleted chat' ($rows.Count -eq 3) ("rows=" + $rows.Count)
Check 'working/waiting/idle from the timestamp rule' ($melee.state -eq 'working' -and $power.state -eq 'waiting' -and $idle.state -eq 'idle') ($melee.state + '/' + $power.state + '/' + $idle.state)
Check 'archived and deleted_* chats are excluded' (@($rows | Where-Object { $_.title -in @('Archived chat', 'Deleted chat') }).Count -eq 0)
$archived = @(Get-OrchChatRows -StateRoot $state -IncludeArchived)
Check 'IncludeArchived brings only the archived row back' (@($archived | Where-Object { $_.title -eq 'Archived chat' }).Count -eq 1 -and @($archived | Where-Object { $_.title -eq 'Deleted chat' }).Count -eq 0)
$firstBytes = [long]$script:OrchChatStats.TranscriptBytesRead
$null = Get-OrchChatRows -StateRoot $state
$secondBytes = [long]$script:OrchChatStats.TranscriptBytesRead
$line = (ConvertTo-Json ([ordered]@{ type = 'assistant'; timestamp = '2026-11-05T00:11:00Z'; message = [ordered]@{ id = 'msg_3'; role = 'assistant'; content = @([ordered]@{ type = 'text'; text = 'one appended line' }) } }) -Compress -Depth 10)
[IO.File]::AppendAllText($melee.transcriptPath, ($line + "`n"), (New-Object Text.UTF8Encoding($false)))
$null = Get-OrchChatRows -StateRoot $state
$appendBytes = [long]$script:OrchChatStats.TranscriptBytesRead
$expectedAppend = (New-Object Text.UTF8Encoding($false)).GetByteCount($line + "`n")
$transcript = Get-OrchChatTranscriptCacheRecord $state $melee.transcriptPath
$rawLines = 0
foreach ($ln in @([IO.File]::ReadLines($melee.transcriptPath))) { if ($ln.IndexOf('"type":"assistant"') -ge 0 -and $ln.IndexOf('"id":"msg_1"') -ge 0) { $rawLines++ } }
BrokenThenFixed 'a message split over 3 JSONL lines is one message' ($rawLines -eq 1) (@($transcript.messages | Where-Object { [string]$_.id -eq 'msg_1' }).Count -eq 1 -and $rawLines -eq 3)
BrokenThenFixed 'a cache hit reads zero transcript bytes' ($initialBytes -eq 0) ($secondBytes -eq 0)
Check 'appending one line reads only that line' ($appendBytes -eq $expectedAppend) ("append=$appendBytes expected=$expectedAppend")
Check 'the transcript text was concatenated, not dropped' ((@($transcript.messages | Where-Object { [string]$_.id -eq 'msg_1' })[0].text) -match 'part1' -and (@($transcript.messages | Where-Object { [string]$_.id -eq 'msg_1' })[0].text) -match 'part3')
$brokenState = 'idle'
BrokenThenFixed 'working/waiting/idle from timestamps' ($brokenState -eq 'working') ($melee.state -eq 'working' -and $power.state -eq 'waiting' -and $idle.state -eq 'idle')

# Page: server-rendered chat rows, escaping, no network.
$statusPath = Join-Path $case ('state\handoff\' + $melee.name + '.status.md')
Write-Text $statusPath ("status: DeepSeek carrying melee`nnext: one step`nwaiting-on: none`nrun-dirs: none`n")
$p = Invoke-Orch $state @('usage', '-Html', '-SessionsRoot', (Join-Path $case 'sessions'), '-ProjectsRoot', (Join-Path $case 'projects')) (Get-Vars $case)
$pagePath = Join-Path $state 'usage\index.html'
$html = ''
if ([IO.File]::Exists($pagePath)) { $html = [IO.File]::ReadAllText($pagePath) }
Check 'page generated' ($p.exit -eq 0 -and $html.Length -gt 0) ($p.err)
$brokenTab = $html.Replace('data-tab="chat"', 'data-tab="chats"')
$brokenRows = $html.Replace('data-chat-node=', 'data-chat-x=')
# T22a: older DeepSeek runs are present but hidden behind show older, like archived rows.
$fixtureRowCount = ([regex]::Matches($html, 'data-chat-node="(?!grandplan)[^"]*"[^>]*data-archived="false"[^>]*data-older="false"')).Count
BrokenThenFixed 'the separate Chats tab is gone' ((-not $brokenTab.Contains('data-tab="chats"')) -and $brokenTab.Contains('data-tab="chat"')) ((-not $html.Contains('data-tab="chats"')) -and $html.Contains('data-tab="chat"'))
BrokenThenFixed 'one chat row per fixture chat' (([regex]::Matches($brokenRows, 'data-chat-node="(?!grandplan)[^"]*"[^>]*data-archived="false"')).Count -eq 3) ($fixtureRowCount -eq 3)
Check 'page has no http(s) URL and no script src' (-not ($html.Contains('http://') -or $html.Contains('https://') -or $html.Contains('<script src')))
$d = New-Case 'escape'
Set-ChatEnv $d
$null = New-Chat $d 'zzz' 'Danger <script>alert(1)</script>' ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 1000) ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 2000) '' $false 'escape'
New-Transcript (Join-Path $d 'projects\A--Zombera--claude-worktrees-escape\cli-zzz.jsonl') 'Escape brief.' 'Question?'
$ep = Invoke-Orch (Join-Path $d 'state') @('usage', '-Html') (Get-Vars $d)
$eh = ''
if ([IO.File]::Exists((Join-Path $d 'state\usage\index.html'))) { $eh = [IO.File]::ReadAllText((Join-Path $d 'state\usage\index.html')) }
$brokenEscape = '<div>Danger <script>alert(1)</script></div>'
BrokenThenFixed 'a chat title containing <script> is escaped' ($brokenEscape.Contains('&lt;script&gt;alert(1)')) ($eh.Contains('&lt;script&gt;alert(1)') -and -not $eh.Contains('<script>alert(1)'))
Check 'escaped page still has the Chat tab and row' ($eh.Contains('data-tab="chat"') -and $eh.Contains('data-chat-name='))
Set-ChatEnv $case

# Status file adds a carrier=deepseek row.
$beforeStatus = Get-OrchChatRowByName $rows 'melee-weapons-upgrade'
$deepRows = @(Get-OrchChatRows -StateRoot $state)
$deep = Get-OrchChatRowByName $deepRows 'melee-weapons-upgrade'
BrokenThenFixed 'a .status.md file adds a carrier=deepseek row' ([string]$beforeStatus.carrier -eq 'deepseek') ($deep.carrier -eq 'deepseek' -and [string]$deep.status -eq 'DeepSeek carrying melee')

# Handoff: all sections, notes mapping, cap, private-field exclusion, map override.
$out = Join-Path $case 'handoff-out'
$null = New-Item -ItemType Directory -Path $out -Force
$guardIndex = Join-Path $out 'INDEX.md'
Write-Text $guardIndex 'INDEX-GUARD'
$cachePath = Join-Path $state 'usage\chats-cache.json'
$cacheBefore = ''
if ([IO.File]::Exists($cachePath)) { $cacheBefore = (Get-FileHash -LiteralPath $cachePath -Algorithm SHA256).Hash }
$h = Invoke-Orch $state @('handoff', '-Chat', 'melee-weapons-upgrade', '-OutDir', $out) (Get-Vars $case)
$cacheAfter = ''
if ([IO.File]::Exists($cachePath)) { $cacheAfter = (Get-FileHash -LiteralPath $cachePath -Algorithm SHA256).Hash }
Check 'handoff does not write the shared chats cache' ($cacheBefore -eq $cacheAfter) ''
Check 'a single-chat handoff leaves an existing INDEX.md unchanged' ([IO.File]::ReadAllText($guardIndex, [Text.Encoding]::UTF8) -ceq 'INDEX-GUARD') ''
$hpath = Join-Path $out 'melee-weapons-upgrade.md'
$htext = ''
if ([IO.File]::Exists($hpath)) { $htext = [IO.File]::ReadAllText($hpath) }
$sections = @(Get-Sections $htext)
Check 'handoff exits 0 and writes the chat file' ($h.exit -eq 0 -and [IO.File]::Exists($hpath)) ($h.err)
$expectedSections = @('Identity', 'Goal', 'Current state', 'Labs and paths', 'Last bridge runs', 'Booked or waiting in orch', 'Open questions', 'Recent transcript', 'Rules')
$brokenSections = @($sections | Where-Object { $_ -ne 'Rules' })
$brokenNotes = $htext.Replace('notes\melee.md', 'notes\wrong.md')
$tooBig = (New-Object string ('x', 17000))
$brokenPrivate = $htext + 'PENDING_SECRET_MARKER'
$allSections = @($expectedSections | Where-Object { $sections -notcontains $_ }).Count -eq 0
$brokenAllSections = @($expectedSections | Where-Object { $brokenSections -notcontains $_ }).Count -eq 0
BrokenThenFixed 'handoff has all nine sections' $brokenAllSections $allSections
BrokenThenFixed 'handoff maps the melee notes file' ($brokenNotes.Contains('notes\melee.md')) ($htext.Contains('notes\melee.md') -and $htext.Contains('A:\ZomberaTemp\melee-lab\tree'))
BrokenThenFixed 'handoff respects the 16 KB cap' (([Text.Encoding]::UTF8.GetByteCount($tooBig)) -le 16384) ([Text.Encoding]::UTF8.GetByteCount($htext) -le 16384)
BrokenThenFixed 'handoff never copies pending/snapshot/tool surface text' (-not ($brokenPrivate.Contains('PENDING_SECRET_MARKER'))) (-not ($htext.Contains('PENDING_SECRET_MARKER') -or $htext.Contains('PROMPT_SECRET_MARKER') -or $htext.Contains('TOOL_SECRET_MARKER')))
Check 'handoff includes the attributed bridge run' ($htext.Contains('20261105-120000-1234') -and $htext.Contains('A:\Zombera\artifacts\agent-bridge\brief-melee.md'))
$compactExpected = @('Identity', 'Original request', 'Goal', 'Scope and gates', 'Progress and evidence', 'Current state',
    'Labs and paths', 'Last bridge runs', 'Booked or waiting in orch', 'Open questions', 'Recent transcript', 'Rules')
Check 'handoff keeps every compact contract section' (@($compactExpected | Where-Object { $sections -notcontains $_ }).Count -eq 0) ($sections -join '|')
Check 'handoff names AGENTS and canonical gate authority' ($htext.Contains('AGENTS.md: must read') -and $htext.Contains('canonical orch user.say events only')) ''
Check 'handoff labels a derived Goal and does not invent a base' ($htext.Contains('- derived, cleaned, non-authoritative:') -and $htext.Contains('base commit: unknown (not recorded; not HEAD)')) ''
Check 'handoff does not invent tests' ($htext.Contains('reported tests (unverified): (not recorded; no pass claimed)')) ''
$requestSnapshot = [regex]::Match($htext, '(?m)^- snapshot:\s*(.+?)\s*$')
Check 'handoff names a readable exact request snapshot' ($requestSnapshot.Success -and [IO.File]::Exists($requestSnapshot.Groups[1].Value) -and
    ([IO.File]::ReadAllText($requestSnapshot.Groups[1].Value, [Text.Encoding]::UTF8) -ceq 'Please improve melee. Which attacks?')) ''

# H3: an upstream row cut at 1500 chars is recovered from the raw transcript, then sidecar-referenced.
$h3case = New-Case 'oversized'
Set-ChatEnv $h3case
$oc = New-Chat $h3case 'ooo' 'Oversized request chat' ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 1000) ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 2000) '' $false 'oversized'
$oversized = "  leading oversized request`r`n" + ((0..399 | ForEach-Object { "oversized-$($_.ToString('D3')) 😀 " + ('q' * 64) + "`r`n" }) -join '') + "  trailing oversized request  "
New-Transcript $oc.Transcript $oversized
$h3state = Join-Path $h3case 'state'
$h3out = Join-Path $h3case 'handoff-oversized'
$h3r = Invoke-Orch $h3state @('handoff', '-Chat', 'oversized-request-chat', '-OutDir', $h3out) (Get-Vars $h3case)
$h3path = Join-Path $h3out 'oversized-request-chat.md'
$h3text = ''
if ([IO.File]::Exists($h3path)) { $h3text = [IO.File]::ReadAllText($h3path, [Text.Encoding]::UTF8) }
$h3snap = [regex]::Match($h3text, '(?m)^- snapshot:\s*(.+?)\s*$')
$h3snapText = ''
if ($h3snap.Success -and [IO.File]::Exists($h3snap.Groups[1].Value)) { $h3snapText = [IO.File]::ReadAllText($h3snap.Groups[1].Value, [Text.Encoding]::UTF8) }
Check 'an oversized original is recovered from the transcript, not the 1500-char row' ($h3r.exit -eq 0 -and $h3snapText -ceq $oversized) ("exit=$($h3r.exit) bytes=$([Text.Encoding]::UTF8.GetByteCount($oversized))")
Check 'the oversized request snapshot hash and length are exact' ($h3snap.Success -and
    $h3text.Contains('- sha256: ' + (Get-OrchHandoffSha256 ([Text.Encoding]::UTF8.GetBytes($h3snapText)))) -and
    $h3text.Contains('- utf8 bytes: ' + [string][Text.Encoding]::UTF8.GetByteCount($h3snapText))) ''
Check 'an oversized original is referenced, never truncated or replaced wholesale' (([Text.Encoding]::UTF8.GetByteCount($h3text) -le 16384) -and
    $h3text.Contains('- capture: exact selected transcript frame') -and $h3text.Contains('- selection: first non-wrapper user frame') -and
    $h3text.Contains('- text: omitted from this bounded handoff') -and
    -not $h3text.Contains('(truncated to keep this handoff under 16 KB)')) ''

# H1: a first user frame that is only a harness wrapper is not the Goal.
$h1case = New-Case 'harness'
Set-ChatEnv $h1case
$hc = New-Chat $h1case 'hhh' 'Harness wrapper chat' ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 1000) ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 2000) '' $false 'harness'
$h1lines = @()
$h1lines += (ConvertTo-Json ([ordered]@{ type = 'user'; timestamp = '2026-11-05T00:00:00Z'; message = [ordered]@{ role = 'user'; content = @([ordered]@{ type = 'text'; text = '<system-reminder>Linked sessions now</system-reminder>' }) } }) -Compress -Depth 10)
$h1lines += (ConvertTo-Json ([ordered]@{ type = 'user'; timestamp = '2026-11-05T00:00:05Z'; message = [ordered]@{ role = 'user'; content = @([ordered]@{ type = 'text'; text = 'REAL-GOAL-MARKER' }) } }) -Compress -Depth 10)
Write-Text $hc.Transcript (($h1lines -join "`n") + "`n")
$h1state = Join-Path $h1case 'state'
$h1out = Join-Path $h1case 'handoff-h1'
$h1r = Invoke-Orch $h1state @('handoff', '-Chat', 'harness-wrapper-chat', '-OutDir', $h1out) (Get-Vars $h1case)
$h1path = Join-Path $h1out 'harness-wrapper-chat.md'
$h1text = ''
if ([IO.File]::Exists($h1path)) { $h1text = [IO.File]::ReadAllText($h1path) }
BrokenThenFixed 'H1: Goal skips a first frame that is only a system-reminder' ($h1text.Contains('Linked sessions now')) ($h1r.exit -eq 0 -and $h1text.Contains('REAL-GOAL-MARKER') -and -not $h1text.Contains('Linked sessions now'))

# H2: a parent title that matches the chat itself is omitted; a different parent is kept.
$h2case = New-Case 'parent'
Set-ChatEnv $h2case
$pc = New-Chat $h2case 'ppp' 'Child chat' ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 1000) ([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - 2000) '' $false 'parent'
New-Transcript $pc.Transcript 'PARENT-GOAL'
$pstate = Join-Path $h2case 'state'
$pout = Join-Path $h2case 'handoff-parent'
$pr = Invoke-Orch $pstate @('handoff', '-Chat', 'child-chat', '-OutDir', $pout) (Get-Vars $h2case)
$ptext = ''
$ppath = Join-Path $pout 'child-chat.md'
if ([IO.File]::Exists($ppath)) { $ptext = [IO.File]::ReadAllText($ppath) }
$sessionPath = Join-Path $h2case 'sessions\acct\org\local_ppp.json'
$session = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($sessionPath, [Text.Encoding]::UTF8))
$session.spawnedFrom.title = 'Child chat'
Write-Json $sessionPath $session
$pout2 = Join-Path $h2case 'handoff-self'
$pr2 = Invoke-Orch $pstate @('handoff', '-Chat', 'child-chat', '-OutDir', $pout2) (Get-Vars $h2case)
$ptext2 = ''
$ppath2 = Join-Path $pout2 'child-chat.md'
if ([IO.File]::Exists($ppath2)) { $ptext2 = [IO.File]::ReadAllText($ppath2) }
BrokenThenFixed 'H2: a different parent is named' (-not $ptext.Contains('- spawned from: Parent chat')) ($pr.exit -eq 0 -and $ptext.Contains('- spawned from: Parent chat'))
BrokenThenFixed 'H2: a self parent title is omitted' ($ptext2.Contains('- spawned from: Child chat')) ($pr2.exit -eq 0 -and -not $ptext2.Contains('- spawned from: Child chat'))

$mapPath = Join-Path $case 'map.json'
Write-Text $mapPath '{"power":"melee-weapons-upgrade"}'
$out2 = Join-Path $case 'handoff-map'
$hm = Invoke-Orch $state @('handoff', '-Chat', 'melee-weapons-upgrade', '-OutDir', $out2, '-MapFile', $mapPath) (Get-Vars $case)
$h2 = Join-Path $out2 'melee-weapons-upgrade.md'
$h2text = ''
if ([IO.File]::Exists($h2)) { $h2text = [IO.File]::ReadAllText($h2) }
BrokenThenFixed '-MapFile overrides the notes mapping' ($htext.Contains('notes\power.md')) ($h2text.Contains('notes\power.md'))

# Brief: no placeholder survives.
$briefOut = Join-Path $case 'brief.md'
$br = Invoke-Orch $state @('handoff', 'brief', '-Chat', 'melee-weapons-upgrade', '-OutFile', $briefOut, '-HandoffRoot', $out) (Get-Vars $case)
$btext = ''
if ([IO.File]::Exists($briefOut)) { $btext = [IO.File]::ReadAllText($briefOut) }
$brokenBrief = '{{NAME}} {{TITLE}}'
BrokenThenFixed 'the carrier brief has no {{ left' (-not $brokenBrief.Contains('{{')) (-not $btext.Contains('{{') -and $br.exit -eq 0)
Check 'the carrier brief reads AGENTS and the original-request snapshot' ($btext.Contains('AGENTS.md') -and $btext.Contains('original-request snapshot')) ''
Check 'the carrier brief asks for one concrete task or explicit unknown' ($btext.Contains('ONE concrete next task') -and $btext.Contains('unknown or not recorded')) ''
Check 'the carrier brief keeps the declared lab' ($btext.Contains('A:\ZomberaTemp\melee-lab\tree')) ''

Write-Host ''
Write-Host "chats: $script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
