<#
.SYNOPSIS
    Fixture-only tests for the desktop-row -> GrandPlan feed adapter.
.DESCRIPTION
    Builds one synthetic Codex desktop rollout (no local thread), reads it through the
    real Get-OrchCodexChatRows/Get-OrchThreadRows path, then exercises the new helper,
    the existing Add-OrchGrandPlanFeed and the existing owner cursor writer. No real
    rollout, model, network, process, user.say or live state is touched.
#>
[CmdletBinding()]
param([string] $Only)
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$state = Join-Path (Join-Path $labRoot 'test-state') ('desktop-feed-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $state -Force
$script:passes = 0
$script:failures = 0
$envNames = @('ORCH_TEST_CODEX_ROOT', 'ORCH_TEST_CHATS_SESSIONS_ROOT', 'ORCH_TEST_CHATS_PROJECTS_ROOT',
    'ORCH_TEST_CHATS_BRIDGE_ROOT', 'ORCH_TEST_USAGE_BRIDGE_ROOTS', 'ORCH_TEST_THREAD_BRIDGE_ROOT', 'ORCH_REPO_ROOT')
$savedEnv = @{}
foreach ($n in $envNames) { $savedEnv[$n] = [Environment]::GetEnvironmentVariable($n, 'Process') }
trap {
    foreach ($n in $envNames) {
        if ($null -eq $savedEnv[$n]) { Remove-Item ("Env:\" + $n) -ErrorAction SilentlyContinue }
        else { Set-Item ("Env:\" + $n) $savedEnv[$n] }
    }
    throw
}

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Test-Only([string] $Name) { return ([string]::IsNullOrWhiteSpace($Only) -or $Only -eq $Name) }

function Write-TestText([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function New-TestLine($Object) { return (ConvertTo-Json -InputObject $Object -Compress -Depth 12) }
function Add-TestLine([string] $Path, $Object) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::AppendAllText($Path, ((New-TestLine $Object) + "`n"), (New-Object Text.UTF8Encoding($false)))
}

$script:UserPng = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAusB9Wl2nXQAAAAASUVORK5CYII='
$script:UserGif = 'R0lGODlhAQABAIAAAAAAAP///ywAAAAAAQABAAACAUwAOw=='

function New-TestMessageLine {
    param([string] $Role, [string] $Id, $Content, [string] $Stamp, [string] $Channel = '',
        [string] $Recipient = '', $Meta = $null)
    $payload = [ordered]@{ type = 'message'; id = $Id; role = $Role; content = @($Content) }
    if (-not [string]::IsNullOrWhiteSpace($Channel)) { $payload['channel'] = $Channel }
    if (-not [string]::IsNullOrWhiteSpace($Recipient)) { $payload['recipient'] = $Recipient }
    if ($null -ne $Meta) { $payload['internal_chat_message_metadata_passthrough'] = $Meta }
    return [ordered]@{ timestamp = $Stamp; ordinal = 0; type = 'response_item'; payload = $payload }
}
function New-TestTextLine {
    param([string] $Role, [string] $Id, [string] $Text, [string] $Stamp, [string] $Channel = '', [string] $Recipient = '')
    return (New-TestMessageLine $Role $Id @([ordered]@{ type = 'output_text'; text = $Text }) $Stamp $Channel $Recipient)
}
function New-TestImageOnlyLine {
    param([string] $Id, [string] $Stamp, [string] $Channel = 'commentary')
    $part = [ordered]@{ type = 'output_image'; image_url = ('data:image/png;base64,' + $script:UserPng); alt = 'assistant fixture image' }
    return (New-TestMessageLine 'assistant' $Id @($part) $Stamp $Channel)
}
function New-TestUserImageLine {
    param([string] $Id, [string] $Stamp)
    $content = @(
        [ordered]@{ type = 'input_text'; text = 'USER_IMAGE_GOAL' },
        [ordered]@{ type = 'input_image'; image_url = ('data:image/gif;base64,' + $script:UserGif); alt = 'user fixture image' }
    )
    $meta = [ordered]@{
        content_item_kinds = @('user.text', 'user.image')
        content_item_metadata = @(
            [ordered]@{ provenance = [ordered]@{ type = 'user' } },
            [ordered]@{ provenance = [ordered]@{ type = 'user' } }
        )
    }
    return (New-TestMessageLine 'user' $Id $content $Stamp '' '' $meta)
}

function New-TestDesktopFixture {
    param([string] $Root)
    $codexHome = Join-Path $Root 'codex-home'
    $sessions = Join-Path $Root 'claude-sessions'
    $projects = Join-Path $Root 'claude-projects'
    $null = New-Item -ItemType Directory -Path $codexHome, $sessions, $projects -Force
    $current = '01a1b31e-c9bc-72e3-910d-6b5ba409f798'
    $other = '01a0b0b0-1111-2222-3333-444444444444'
    $index = Join-Path $codexHome 'session_index.jsonl'
    Write-TestText $index (((New-TestLine ([ordered]@{ id = $current; thread_name = 'Desktop fixture thread'; updated_at = '2026-11-07T10:05:00Z' })) + "`n" +
        (New-TestLine ([ordered]@{ id = $other; thread_name = 'Other repository thread'; updated_at = '2026-11-07T09:05:00Z' })) + "`n"))
    $sub = Join-Path (Join-Path $codexHome 'sessions') ('2026\11\' + $current.Substring(0, 2))
    $path = Join-Path $sub ('rollout-2026-11-07T10-00-00-' + $current + '.jsonl')
    Add-TestLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:00.000Z'; ordinal = 0; type = 'session_meta'; payload = [ordered]@{ id = $current; cwd = 'A:\Zombera' } })
    Add-TestLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:01.000Z'; ordinal = 1; type = 'turn_context'; payload = [ordered]@{ cwd = 'A:\Zombera'; model = 'gpt-fixture' } })
    Add-TestLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:02.000Z'; ordinal = 2; type = 'event_msg'; payload = [ordered]@{ type = 'task_started'; turn_id = 'turn-1' } })
    Add-TestLine $path (New-TestUserImageLine 'msg-user-image' '2026-11-07T10:00:03.000Z')
    Add-TestLine $path (New-TestTextLine 'assistant' 'msg-commentary' 'COMMENTARY_MARKER' '2026-11-07T10:00:04.000Z' 'commentary')
    Add-TestLine $path (New-TestImageOnlyLine 'msg-image-only' '2026-11-07T10:00:05.000Z' 'commentary')
    Add-TestLine $path (New-TestTextLine 'assistant' 'msg-final' 'FINAL_MARKER' '2026-11-07T10:00:06.000Z')
    Add-TestLine $path (New-TestTextLine 'assistant' 'msg-plain' 'PLAIN_INTERMEDIATE' '2026-11-07T10:00:07.000Z')
    Add-TestLine $path (New-TestTextLine 'assistant' 'msg-private' 'PRIVATE_CANARY' '2026-11-07T10:00:08.000Z' 'analysis')
    Add-TestLine $path (New-TestTextLine 'assistant' 'msg-tool' 'TOOL_CANARY' '2026-11-07T10:00:09.000Z' '' 'tool')
    Add-TestLine $path (New-TestTextLine 'assistant' 'msg-hidden' 'HIDDEN_CANARY' '2026-11-07T10:00:10.000Z' 'thinking')
    Add-TestLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:11.000Z'; ordinal = 9; type = 'event_msg'; payload = [ordered]@{ type = 'task_complete'; last_agent_message = 'FINAL_MARKER' } })
    $otherPath = Join-Path (Join-Path $codexHome 'sessions') ('2026\11\' + $other.Substring(0, 2) + '\rollout-2026-11-07T09-00-00-' + $other + '.jsonl')
    Add-TestLine $otherPath ([ordered]@{ timestamp = '2026-11-07T09:00:00.000Z'; ordinal = 0; type = 'session_meta'; payload = [ordered]@{ id = $other; cwd = 'A:\ZomberaOther' } })
    Add-TestLine $otherPath (New-TestTextLine 'assistant' 'msg-other' 'OTHER_REPO_CANARY' '2026-11-07T09:00:01.000Z' 'commentary')
    return [pscustomobject]@{
        CodexHome = $codexHome; Sessions = $sessions; Projects = $projects
        Current = $current; Other = $other; IndexPath = $index; RolloutPath = $path
    }
}

function New-TestRow {
    param([string] $SessionId, [string] $Name = 'fixture-chat', [string] $Title = 'Fixture Chat',
        [string] $Carrier = 'codex', [string] $Cwd = 'A:\Zombera', $Messages = @())
    return [pscustomobject]@{
        sessionId = $SessionId; name = $Name; title = $Title; carrier = $Carrier
        cwd = $Cwd; isArchived = $false; messages = @($Messages)
    }
}
function New-TestMessage {
    param([string] $Id, [string] $Provider = 'codex', [string] $Text = '', [string] $Channel = 'commentary',
        [string] $Utc = '2026-11-07T12:00:00Z', [bool] $Final = $false, $Media = @())
    return [pscustomobject]@{
        id = $Id; from = $Provider; text = $Text; utc = $Utc
        channel = $Channel; recipient = ''; final = $Final; media = @($Media)
    }
}
function New-TestPlaceholderMedia {
    return [ordered]@{
        id = ''; kind = 'image'; placeholder = $true; reason = 'fixture-missing'
        mime = ''; bytes = [long]0; alt = ''; caption = ''; source = ''; sourceKind = ''
    }
}
function Get-TestSkippedReason($Result, [string] $Reason) {
    $count = @($Result.Skipped | Where-Object { [string]$_.Reason -eq $Reason }).Count
    return ($count -ge 1)
}

$fx = New-TestDesktopFixture $state
$env:ORCH_TEST_CODEX_ROOT = $fx.CodexHome
$env:ORCH_TEST_CHATS_SESSIONS_ROOT = $fx.Sessions
$env:ORCH_TEST_CHATS_PROJECTS_ROOT = $fx.Projects
$env:ORCH_TEST_CHATS_BRIDGE_ROOT = (Join-Path $state 'bridge')
$env:ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $state 'bridge')
$env:ORCH_TEST_THREAD_BRIDGE_ROOT = (Join-Path $state 'bridge')
$env:ORCH_REPO_ROOT = 'A:\Zombera'

. (Join-Path $labRoot 'scripts\orch\OrchChats.ps1')
if (-not (Test-Path function:Get-OrchThreadRows)) { . (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1') }
if (-not (Test-Path function:Read-OrchGrandPlanCursor)) { . (Join-Path $labRoot 'scripts\orch\OrchThreadGrandPlan.ps1') }
if (-not (Test-Path function:Test-OrchGrandPlanFeedMessage)) { . (Join-Path $labRoot 'scripts\orch\OrchGrandPlanFeed.ps1') }
. (Join-Path $labRoot 'scripts\orch\OrchGrandPlanDesktopFeed.ps1')

# The feed path is append-only system messages. Stub the human-say seam so a future
# integration that accidentally calls it is caught by the counter below.
$script:desktopUserSayCalls = 0
function Invoke-UserSay {
    param($Parsed, [string] $Root, [string] $Actor)
    $script:desktopUserSayCalls++
    return [pscustomobject]@{ Data = [pscustomobject]@{ seq = $script:desktopUserSayCalls } }
}

function Invoke-DesktopPass {
    param([string] $Root, $Rows, [int] $MaxCursorSessions = 0)
    $cursor = Read-OrchGrandPlanCursor $Root
    $before = @(Read-OrchThreadMessages -Root $Root -Name 'grandplan').Count
    $result = Get-OrchGrandPlanDesktopFeedCandidates -Root $Root -Rows $Rows -Cursor $cursor -MaxCursorSessions $MaxCursorSessions
    $added = 0
    if (@($result.Candidates).Count -gt 0) {
        $added = [int](Add-OrchGrandPlanFeed -Root $Root -Candidates @($result.Candidates))
    }
    $merged = Merge-OrchGrandPlanDesktopFeedCursor -FeedCursor $cursor.feed -DesktopCursor $result.DesktopCursor
    Write-OrchGrandPlanCursor -Root $Root -LastEventSeq ([int]$cursor.lastEventSeq) -Feed $merged
    $after = @(Read-OrchThreadMessages -Root $Root -Name 'grandplan').Count
    return [pscustomobject]@{ Result = $result; Added = $added; Before = $before; After = $after; Cursor = $merged }
}

Write-Host 'desktop GrandPlan feed: synthetic rollout-only fixture'

if (Test-Only 'discovery') {
    $threadsDir = Join-Path $state 'threads'
    Check 'the fixture has no local Codex thread' (-not (Test-Path -LiteralPath $threadsDir) -or
        @(Get-ChildItem -LiteralPath $threadsDir -Recurse -Filter 'thread.jsonl' -ErrorAction SilentlyContinue).Count -eq 0)
    $rows = @(Get-OrchThreadRows -Root $state)
    $codex = @($rows | Where-Object { [string]$_.sessionId -eq $fx.Current })
    Check 'Get-OrchThreadRows discovers the normalized Codex row' ($codex.Count -eq 1 -and [string]$codex[0].carrier -eq 'codex') "rows=$(@($rows).Count)"
    Check 'the off-project rollout is not a row' (@($rows | Where-Object { [string]$_.sessionId -eq $fx.Other }).Count -eq 0)
    Check 'the row carries normalized messages and media' ($codex.Count -eq 1 -and @($codex[0].messages).Count -eq 5) "messages=$(@($codex[0].messages).Count)"
    $rowText = (@($codex[0].messages) | ForEach-Object { [string]$_.text }) -join "`n"
    Check 'private/tool/hidden canaries never enter the row' (-not $rowText.Contains('PRIVATE_CANARY') -and
        -not $rowText.Contains('TOOL_CANARY') -and -not $rowText.Contains('HIDDEN_CANARY'))
    $read = Get-OrchCodexChatRows -StateRoot $state -RepoPrefix 'A:\Zombera'
    $cached = @($read.rows | Where-Object { [string]$_.sessionId -eq $fx.Current })
    Check 'a cached adapter re-read still yields the desktop row' ([string]::IsNullOrWhiteSpace([string]$read.error) -and
        $cached.Count -eq 1 -and @($cached[0].messages).Count -eq 5) "error=$($read.error)"
}
$rows = @(Get-OrchThreadRows -Root $state)
$codex = @($rows | Where-Object { [string]$_.sessionId -eq $fx.Current })[0]
if ($null -eq $codex) { throw 'fixture Codex row was not discovered' }
$userMessage = @($codex.messages | Where-Object { [string]$_.id -eq 'msg-user-image' })[0]
$imageMessage = @($codex.messages | Where-Object { [string]$_.id -eq 'msg-image-only' })[0]
$finalMessage = @($codex.messages | Where-Object { [string]$_.id -eq 'msg-final' })[0]
$userMediaId = [string](@($userMessage.media)[0].id)
$assistantMediaId = [string](@($imageMessage.media)[0].id)
Check 'the fixture staged distinct fake user/assistant images' ($userMediaId -match '^[a-f0-9]{64}$' -and
    $assistantMediaId -match '^[a-f0-9]{64}$' -and $userMediaId -ne $assistantMediaId) "user=$userMediaId assistant=$assistantMediaId"
Check 'the user image remains visible in its own chat message' ([string]$userMessage.from -eq 'user' -and
    @($userMessage.media).Count -eq 1 -and [string](@($userMessage.media)[0].id) -eq $userMediaId)

if (Test-Only 'feed') {
    $cursorPath = Join-Path (Join-Path $state 'threads\grandplan') 'cursor.json'
    $emptyCursor = Read-OrchGrandPlanCursor $state
    $first = Get-OrchGrandPlanDesktopFeedCandidates -Root $state -Rows $rows -Cursor $emptyCursor
    Check 'the helper alone writes no cursor' (-not (Test-Path -LiteralPath $cursorPath))
    Check 'commentary + final + image-only produce three candidates' (@($first.Candidates).Count -eq 3) "candidates=$(@($first.Candidates).Count)"
    $ids = @($first.Candidates | ForEach-Object { [string]$_.SourceId })
    Check 'source ids are stable desktop session+message ids' ($ids -contains ('desktop:' + $fx.Current + ':msg-commentary') -and
        $ids -contains ('desktop:' + $fx.Current + ':msg-final') -and $ids -contains ('desktop:' + $fx.Current + ':msg-image-only'))
    $imageCandidate = @($first.Candidates | Where-Object { [string]$_.SourceId -eq ('desktop:' + $fx.Current + ':msg-image-only') })[0]
    $finalCandidate = @($first.Candidates | Where-Object { [string]$_.SourceId -eq ('desktop:' + $fx.Current + ':msg-final') })[0]
    Check 'the image-only candidate keeps structured media and a placeholder text' ([string]$imageCandidate.Text -eq '[image]' -and
        @($imageCandidate.Media).Count -eq 1 -and [string](@($imageCandidate.Media)[0].id) -eq $assistantMediaId)
    Check 'the visible final carries final=true and the real source time' ([bool]$finalCandidate.Final -and
        [string]$finalCandidate.SourceUtc -eq '2026-11-07T10:00:06.000Z')
    $candidateText = (@($first.Candidates) | ForEach-Object { [string]$_.Text }) -join "`n"
    Check 'the helper never surfaces user text or private/tool/plain canaries' (-not $candidateText.Contains('USER_IMAGE_GOAL') -and
        -not $candidateText.Contains('PRIVATE_CANARY') -and -not $candidateText.Contains('TOOL_CANARY') -and
        -not $candidateText.Contains('HIDDEN_CANARY') -and -not $candidateText.Contains('PLAIN_INTERMEDIATE'))

    $pass1 = Invoke-DesktopPass $state $rows
    Check 'the owner path appends exactly three feed lines' ([int]$pass1.Added -eq 3 -and [int]$pass1.After -eq 3) "added=$($pass1.Added) after=$($pass1.After)"
    $feed1 = @(Read-OrchThreadMessages -Root $state -Name 'grandplan')
    $feedImage = @($feed1 | Where-Object { [string]$_.sourceId -eq ('desktop:' + $fx.Current + ':msg-image-only') })
    Check 'the root feed carries provider/title/time/media for the image update' ($feedImage.Count -eq 1 -and
        [string]$feedImage[0].kind -eq 'feed' -and [string]$feedImage[0].provider -eq 'codex' -and
        [string]$feedImage[0].sourceChat -eq [string]$codex.name -and [string]$feedImage[0].ref -eq [string]$codex.name -and
        [string]$feedImage[0].sourceTitle -eq 'Desktop fixture thread' -and
        [string]$feedImage[0].media[0].id -eq $assistantMediaId)
    $feedFinal = @($feed1 | Where-Object { [string]$_.sourceId -eq ('desktop:' + $fx.Current + ':msg-final') })
    Check 'the final feed line keeps its visible-final flag' ($feedFinal.Count -eq 1 -and [bool]$feedFinal[0].final)
    $feedJson = (ConvertTo-Json -InputObject @($feed1) -Depth 12 -Compress)
    Check 'the root feed never contains the user image, user goal or private canaries' (-not $feedJson.Contains($userMediaId) -and
        -not $feedJson.Contains('USER_IMAGE_GOAL') -and -not $feedJson.Contains('PRIVATE_CANARY') -and
        -not $feedJson.Contains('TOOL_CANARY') -and -not $feedJson.Contains('HIDDEN_CANARY'))
    $cursor1 = Read-OrchGrandPlanCursor $state
    $desktopKey = 'desktop:' + $fx.Current
    Check 'the desktop cursor advances to the last eligible message' ($null -ne $cursor1.feed.PSObject.Properties[$desktopKey] -and
        [string]$cursor1.feed.$desktopKey -eq 'msg-final') "cursor=$($cursor1.feed.$desktopKey)"
    $pass2 = Invoke-DesktopPass $state $rows
    Check 'a repeated refresh posts zero lines' ([int]$pass2.Added -eq 0 -and [int]$pass2.After -eq [int]$pass1.After) "added=$($pass2.Added)"

    $indexLines = @([IO.File]::ReadAllLines($fx.IndexPath) | ForEach-Object {
        if ($_.Contains($fx.Current)) { $_.Replace('Desktop fixture thread', 'Renamed desktop title') } else { $_ }
    })
    [IO.File]::WriteAllLines($fx.IndexPath, $indexLines, (New-Object Text.UTF8Encoding($false)))
    $renamedRows = @(Get-OrchThreadRows -Root $state)
    $renamed = @($renamedRows | Where-Object { [string]$_.sessionId -eq $fx.Current })[0]
    Check 'a rename changes only the current sidebar name/title' ($null -ne $renamed -and [string]$renamed.name -ne [string]$codex.name -and
        [string]$renamed.title -eq 'Renamed desktop title')
    $empty = Read-OrchGrandPlanCursor (Join-Path $state 'no-cursor-state')
    $rerender = Get-OrchGrandPlanDesktopFeedCandidates -Root $state -Rows $renamedRows -Cursor $empty
    $rerenderAdded = [int](Add-OrchGrandPlanFeed -Root $state -Candidates @($rerender.Candidates))
    Check 'stable source ids make a renamed-title rerender post zero lines' ($rerenderAdded -eq 0 -and @($rerender.Candidates).Count -eq 3) "added=$rerenderAdded"
}
if (Test-Only 'newmessage') {
    $stamp = '2026-11-07T10:10:00.000Z'
    Add-TestLine $fx.RolloutPath (New-TestTextLine 'assistant' 'msg-new' 'NEW_MARKER' $stamp 'commentary')
    $newRows = @(Get-OrchThreadRows -Root $state)
    $renamed = @($newRows | Where-Object { [string]$_.sessionId -eq $fx.Current })[0]
    $pass3 = Invoke-DesktopPass $state $newRows
    Check 'one appended assistant update posts exactly one line' ([int]$pass3.Added -eq 1) "added=$($pass3.Added)"
    $feed = @(Read-OrchThreadMessages -Root $state -Name 'grandplan')
    $newLine = @($feed | Where-Object { [string]$_.sourceId -eq ('desktop:' + $fx.Current + ':msg-new') })
    Check 'the new line points at the renamed current sidebar name and title' ($newLine.Count -eq 1 -and
        [string]$newLine[0].sourceChat -eq [string]$renamed.name -and
        [string]$newLine[0].sourceTitle -eq 'Renamed desktop title' -and
        [string]$newLine[0].text -like '*NEW_MARKER*' -and [string]$newLine[0].sourceUtc -eq $stamp)
    $cursor = Read-OrchGrandPlanCursor $state
    Check 'the cursor advances to the new message' ([string]$cursor.feed.('desktop:' + $fx.Current) -eq 'msg-new')
}
if (Test-Only 'negatives') {
    if ($null -eq $renamed) {
        $renamedRows = @(Get-OrchThreadRows -Root $state)
        $renamed = @($renamedRows | Where-Object { [string]$_.sessionId -eq $fx.Current })[0]
    }
    $empty = Read-OrchGrandPlanCursor (Join-Path $state 'no-cursor-negatives')
    $dupRows = @($renamed, $renamed)
    $dup = Get-OrchGrandPlanDesktopFeedCandidates -Root $state -Rows $dupRows -Cursor $empty
    Check 'duplicate local+desktop identities dedupe to one candidate each' (@($dup.Candidates).Count -eq 4 -and [int]$dup.Counts.Deduped -ge 4) "candidates=$(@($dup.Candidates).Count) deduped=$($dup.Counts.Deduped)"
    $missingMsg = New-TestRow 'session-missing-msg' 'missing-msg-chat' 'Missing Msg' 'codex' 'A:\Zombera' @((New-TestMessage '' 'codex' 'NO_ID_TEXT'))
    $missingSession = New-TestRow '' 'missing-session-chat' 'Missing Session' 'codex' 'A:\Zombera' @((New-TestMessage 'm1' 'codex' 'NO_SESSION_TEXT'))
    $offProject = New-TestRow 'session-off' 'off-project-chat' 'Off Project' 'codex' 'A:\ZomberaOther' @((New-TestMessage 'm-off' 'codex' 'OFF_PROJECT_TEXT'))
    $unknown = New-TestRow 'session-unknown' 'unknown-chat' 'Unknown' 'gemini' 'A:\Zombera' @((New-TestMessage 'm-u' 'gemini' 'UNKNOWN_PROVIDER_TEXT'))
    $gpRow = New-TestRow 'session-gp' 'grandplan' 'Grand Orchestrator' 'codex' 'A:\Zombera' @((New-TestMessage 'm-gp' 'codex' 'SELF_INGEST_TEXT'))
    $archived = New-TestRow 'session-arch' 'archived-chat' 'Archived' 'codex' 'A:\Zombera' @((New-TestMessage 'm-arch' 'codex' 'ARCHIVED_TEXT'))
    $archived.isArchived = $true
    $neg = Get-OrchGrandPlanDesktopFeedCandidates -Root $state -Rows @($missingMsg, $missingSession, $offProject, $unknown, $gpRow, $archived) -Cursor $empty
    $negReasons = (@($neg.Skipped) | ForEach-Object { [string]$_.Reason }) -join ','
    Check 'missing message/session ids fail closed' (@($neg.Candidates).Count -eq 0 -and (Get-TestSkippedReason $neg 'missing-message-id') -and (Get-TestSkippedReason $neg 'missing-session-id')) "candidates=$(@($neg.Candidates).Count) reasons=$negReasons"
    Check 'off-project, unknown-provider, archived and grandplan rows fail closed' ((Get-TestSkippedReason $neg 'off-project') -and
        (Get-TestSkippedReason $neg 'unknown-provider') -and (Get-TestSkippedReason $neg 'archived') -and
        (Get-TestSkippedReason $neg 'grandplan-self')) "reasons=$negReasons"

    $claudeRow = New-TestRow 'claude-session' 'claude-chat' 'Claude Chat' 'claude' 'A:\Zombera' @((New-TestMessage 'c1' 'claude' 'CLAUDE_PUBLIC' '2026-11-07T13:00:00Z'))
    $deepRow = New-TestRow 'deepseek-session' 'deepseek-chat' 'DeepSeek Chat' 'deepseek' 'A:\Zombera' @((New-TestMessage 'd1' 'deepseek' 'DEEPSEEK_PUBLIC' '2026-11-07T13:00:01Z'))
    $statusOnly = New-TestRow 'deepseek-status' 'deepseek-status-chat' 'Status Only' 'deepseek' 'A:\Zombera' @()
    $prov = Get-OrchGrandPlanDesktopFeedCandidates -Root $state -Rows @($claudeRow, $deepRow, $statusOnly) -Cursor $empty
    $providers = @($prov.Candidates | ForEach-Object { [string]$_.Provider })
    Check 'Claude/DeepSeek normalized visible rows still feed' (@($prov.Candidates).Count -eq 2 -and $providers -contains 'claude' -and $providers -contains 'deepseek')
    Check 'a provider status without messages is not fabricated into a feed line' (-not (@($prov.Candidates) | Where-Object { [string]$_.Provider -eq 'deepseek' -and [string]$_.SourceChat -eq 'deepseek-status-chat' }))
}
if (Test-Only 'bounds') {
    $empty = Read-OrchGrandPlanCursor (Join-Path $state 'no-cursor-bounds')
    if ($null -eq $claudeRow) {
        $claudeRow = New-TestRow 'claude-session' 'claude-chat' 'Claude Chat' 'claude' 'A:\Zombera' @((New-TestMessage 'c1' 'claude' 'CLAUDE_PUBLIC' '2026-11-07T13:00:00Z'))
    }
    $messages = @()
    for ($i = 0; $i -lt 20; $i++) {
        $media = @()
        for ($j = 0; $j -lt 5; $j++) { $media += (New-TestPlaceholderMedia) }
        $messages += (New-TestMessage ('bm-' + $i) 'codex' ('BOUNDED_' + $i) 'commentary' '2026-11-07T14:00:00Z' $false $media)
    }
    $boundedRow = New-TestRow 'session-bounded' 'bounded-chat' 'Bounded Chat' 'codex' 'A:\Zombera' $messages
    $bounded = Get-OrchGrandPlanDesktopFeedCandidates -Root $state -Rows @($boundedRow) -Cursor $empty
    $firstMedia = @(@($bounded.Candidates)[0].Media).Count
    Check 'messages and media per update are bounded' ([int]$bounded.Counts.Messages -le 12 -and @($bounded.Candidates).Count -le 12 -and $firstMedia -le 4) "messages=$($bounded.Counts.Messages) candidates=$(@($bounded.Candidates).Count) media=$firstMedia"
    $badMedia = @([ordered]@{ id = 'C:\secret\image.png'; placeholder = $false; reason = ''; mime = 'image/png'; bytes = [long]1; alt = 'fixture alt'; caption = ''; source = ''; sourceKind = '' })
    $badMediaRow = New-TestRow 'session-bad-media' 'bad-media-chat' 'Bad Media' 'codex' 'A:\Zombera' @((New-TestMessage 'bm-bad' 'codex' 'BAD_MEDIA_TEXT' 'commentary' '2026-11-07T14:00:00Z' $false $badMedia))
    $badMediaResult = Get-OrchGrandPlanDesktopFeedCandidates -Root $state -Rows @($badMediaRow) -Cursor $empty
    $badEntry = @(@($badMediaResult.Candidates)[0].Media)[0]
    $badJson = ConvertTo-Json -InputObject @($badEntry) -Depth 8 -Compress
    Check 'a raw media path becomes an honest unregistered placeholder' (@($badEntry).Count -eq 1 -and [bool]$badEntry.placeholder -and
        [string]$badEntry.reason -eq 'unregistered' -and [string]$badEntry.id -eq '' -and -not $badJson.Contains('secret')) "json=$badJson"
    $many = @()
    for ($i = 0; $i -lt 70; $i++) {
        $many += (New-TestRow ('session-' + $i) ('many-chat-' + $i) ('Many ' + $i) 'codex' 'A:\Zombera' @((New-TestMessage ('mm-' + $i) 'codex' ('MANY_' + $i))))
    }
    $manyResult = Get-OrchGrandPlanDesktopFeedCandidates -Root $state -Rows $many -Cursor $empty
    Check 'rows are bounded before messages are scanned' ([int]$manyResult.Counts.Rows -le 60 -and [int]$manyResult.Counts.AvailableRows -eq 70) "rows=$($manyResult.Counts.Rows) available=$($manyResult.Counts.AvailableRows)"
    $localState = Join-Path $state 'local-cursor-state'
    $localMessage = Add-OrchThreadMessage -Root $localState -Name 'local-chat' -From 'deepseek' -Route 'deepseek' -Text 'LOCAL_FEED_MARKER' -Status 'done'
    $localRow = New-TestRow 'local-session' 'local-chat' 'Local Chat' 'deepseek' 'A:\Zombera' @()
    $cursorWithDesktop = [pscustomobject]@{ lastEventSeq = 0; feed = [pscustomobject]@{ 'desktop:kept' = 'm-kept' } }
    $localFeed = Get-OrchGrandPlanFeedCandidates -Root $localState -Rows @($localRow) -Cursor $cursorWithDesktop
    Check 'the existing local feed keeps namespaced desktop keys' ([string]$localFeed.Cursor.'desktop:kept' -eq 'm-kept' -and
        [string]$localFeed.Cursor.'local-chat' -eq [string]$localMessage.id) "desktop=$($localFeed.Cursor.'desktop:kept') local=$($localFeed.Cursor.'local-chat') message=$($localMessage.id)"
    $merge = Merge-OrchGrandPlanDesktopFeedCursor -FeedCursor ([pscustomobject]@{ 'local-chat' = 'm-local' }) -DesktopCursor ([pscustomobject]@{ ('desktop:' + $fx.Current) = 'm-desk' })
    Check 'the merge helper preserves local thread keys beside desktop keys' ($null -ne $merge.PSObject.Properties['local-chat'] -and
        [string]$merge.'local-chat' -eq 'm-local' -and $null -ne $merge.PSObject.Properties[('desktop:' + $fx.Current)] -and
        [string]$merge.('desktop:' + $fx.Current) -eq 'm-desk')
    $withLocal = [pscustomobject]@{ lastEventSeq = 0; feed = [pscustomobject]@{ 'local-chat' = 'm-local' } }
    $kept = Get-OrchGrandPlanDesktopFeedCandidates -Root $state -Rows @($claudeRow) -Cursor $withLocal
    Check 'the candidate cursor keeps existing local keys' ($null -ne $kept.Cursor.PSObject.Properties['local-chat'] -and
        [string]$kept.Cursor.'local-chat' -eq 'm-local' -and [string]$kept.Cursor.('desktop:claude-session') -eq 'c1')
}

if (Test-Only 'retention') {
    $savedMaxCursor = $script:OrchGrandPlanDesktopMaxCursorSessions
    $script:OrchGrandPlanDesktopMaxCursorSessions = 2
    Check 'production cursor retention default is 64 sessions' ($savedMaxCursor -eq 64) "default=$savedMaxCursor"
    try {
        $retState = Join-Path $state 'retention-state'
        $now = [DateTime]::UtcNow
        $stampA1 = Format-OrchGrandPlanDesktopStamp $now.AddHours(-3)
        $stampB1 = Format-OrchGrandPlanDesktopStamp $now.AddHours(-3).AddMinutes(1)
        $stampC1 = Format-OrchGrandPlanDesktopStamp $now.AddHours(-2)
        $stampD1 = Format-OrchGrandPlanDesktopStamp $now.AddHours(-2).AddMinutes(1)
        $stampA2 = Format-OrchGrandPlanDesktopStamp $now.AddMinutes(5)
        $stampA3 = Format-OrchGrandPlanDesktopStamp $now.AddMinutes(10)
        $a1 = New-TestMessage 'a1' 'codex' 'A_ONE' 'commentary' $stampA1
        $b1 = New-TestMessage 'b1' 'codex' 'B_ONE' 'commentary' $stampB1
        $c1 = New-TestMessage 'c1' 'codex' 'C_ONE' 'commentary' $stampC1
        $d1 = New-TestMessage 'd1' 'codex' 'D_ONE' 'commentary' $stampD1
        $a2 = New-TestMessage 'a2' 'codex' 'A_TWO' 'commentary' $stampA2
        $a3 = New-TestMessage 'a3' 'codex' 'A_THREE' 'commentary' $stampA3
        $rowA = New-TestRow 'session-ret-a' 'ret-a' 'Ret A' 'codex' 'A:\Zombera' @($a1)
        $rowB = New-TestRow 'session-ret-b' 'ret-b' 'Ret B' 'codex' 'A:\Zombera' @($b1)
        $rowC = New-TestRow 'session-ret-c' 'ret-c' 'Ret C' 'codex' 'A:\Zombera' @($c1)
        $rowD = New-TestRow 'session-ret-d' 'ret-d' 'Ret D' 'codex' 'A:\Zombera' @($d1)
        $rowA2 = New-TestRow 'session-ret-a' 'ret-a' 'Ret A' 'codex' 'A:\Zombera' @($a1, $a2)
        $rowA3 = New-TestRow 'session-ret-a' 'ret-a-renamed' 'Ret A Renamed' 'codex' 'A:\Zombera' @($a1, $a2, $a3)
        $p1 = Invoke-DesktopPass -Root $retState -Rows @($rowA, $rowB) -MaxCursorSessions 2
        $c1s = Read-OrchGrandPlanCursor $retState
        $n1 = @($c1s.feed.PSObject.Properties | Where-Object { [string]$_.Name -like 'desktop:*' }).Count
        Check 'retention: first pass retains both active sessions' ([int]$p1.Added -eq 2 -and $n1 -eq 2 -and
            [string]$c1s.feed.'desktop:session-ret-a' -eq 'a1') "added=$($p1.Added) sessions=$n1"
        $p2 = Invoke-DesktopPass -Root $retState -Rows @($rowC, $rowD) -MaxCursorSessions 2
        $c2s = Read-OrchGrandPlanCursor $retState
        $n2 = @($c2s.feed.PSObject.Properties | Where-Object { [string]$_.Name -like 'desktop:*' }).Count
        $prunedMeta = @($c2s.feed.PSObject.Properties | Where-Object { [string]$_.Name -eq 'desktop!prunedBeforeUtc' })
        Check 'retention: two disjoint sessions evict the older pair' ([int]$p2.Added -eq 2 -and $n2 -eq 2 -and
            [int]$p2.Result.Counts.PrunedSessions -eq 2 -and $prunedMeta.Count -eq 1 -and
            $null -eq $c2s.feed.PSObject.Properties['desktop:session-ret-a'] -and
            $null -eq $c2s.feed.PSObject.Properties['desktop:session-ret-b']) "added=$($p2.Added) sessions=$n2 pruned=$($p2.Result.Counts.PrunedSessions)"
        $p3 = Invoke-DesktopPass -Root $retState -Rows @($rowA2) -MaxCursorSessions 2
        $c3s = Read-OrchGrandPlanCursor $retState
        $feed3 = @(Read-OrchThreadMessages -Root $retState -Name 'grandplan')
        $ones = @($feed3 | Where-Object { [string]$_.text -like '*A_ONE*' }).Count
        $twos = @($feed3 | Where-Object { [string]$_.text -like '*A_TWO*' }).Count
        $n3 = @($c3s.feed.PSObject.Properties | Where-Object { [string]$_.Name -like 'desktop:*' }).Count
        Check 'retention: a returning evicted session posts only the new message' ([int]$p3.Added -eq 1 -and
            [int]$p3.Result.Counts.PrunedHistory -ge 1 -and $ones -eq 1 -and $twos -eq 1 -and $n3 -eq 2 -and
            [string]$c3s.feed.'desktop:session-ret-a' -eq 'a2') "added=$($p3.Added) pruned=$($p3.Result.Counts.PrunedHistory) a1=$ones a2=$twos"
        $p4 = Invoke-DesktopPass -Root $retState -Rows @($rowA3) -MaxCursorSessions 2
        $c4s = Read-OrchGrandPlanCursor $retState
        $feed4 = @(Read-OrchThreadMessages -Root $retState -Name 'grandplan')
        $threeLine = @($feed4 | Where-Object { [string]$_.sourceId -eq 'desktop:session-ret-a:a3' })
        $n4 = @($c4s.feed.PSObject.Properties | Where-Object { [string]$_.Name -like 'desktop:*' }).Count
        Check 'retention: a retained session posts its renamed new message once' ([int]$p4.Added -eq 1 -and
            $threeLine.Count -eq 1 -and [string]$threeLine[0].sourceChat -eq 'ret-a-renamed' -and
            [string]$threeLine[0].sourceTitle -eq 'Ret A Renamed' -and $n4 -eq 2 -and
            [string]$c4s.feed.'desktop:session-ret-a' -eq 'a3') "added=$($p4.Added) sessions=$n4"
        $p5 = Invoke-DesktopPass -Root $retState -Rows @($rowA3) -MaxCursorSessions 2
        $c5s = Read-OrchGrandPlanCursor $retState
        $feed5 = @(Read-OrchThreadMessages -Root $retState -Name 'grandplan')
        $ones5 = @($feed5 | Where-Object { [string]$_.text -like '*A_ONE*' }).Count
        $twos5 = @($feed5 | Where-Object { [string]$_.text -like '*A_TWO*' }).Count
        $threes5 = @($feed5 | Where-Object { [string]$_.text -like '*A_THREE*' }).Count
        $n5 = @($c5s.feed.PSObject.Properties | Where-Object { [string]$_.Name -like 'desktop:*' }).Count
        Check 'retention: repeated refresh on a retained session posts zero and never replays pruned history' ([int]$p5.Added -eq 0 -and
            $ones5 -eq 1 -and $twos5 -eq 1 -and $threes5 -eq 1 -and $n5 -eq 2 -and
            $null -ne $c5s.feed.PSObject.Properties['desktop!prunedBeforeUtc']) "added=$($p5.Added) a1=$ones5 a2=$twos5 a3=$threes5 sessions=$n5"
    } finally {
        $script:OrchGrandPlanDesktopMaxCursorSessions = $savedMaxCursor
    }
}

$eventsPath = Join-Path $state 'events.jsonl'
$eventsText = $(if (Test-Path -LiteralPath $eventsPath) { [IO.File]::ReadAllText($eventsPath, [Text.Encoding]::UTF8) } else { '' })
Check 'no agent/feed text calls user.say' ($script:desktopUserSayCalls -eq 0 -and -not $eventsText.Contains('user.say')) "calls=$($script:desktopUserSayCalls) events=$($eventsText.Length)"

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Fixtures: $state"
foreach ($n in $envNames) {
    if ($null -eq $savedEnv[$n]) { Remove-Item ("Env:\" + $n) -ErrorAction SilentlyContinue }
    else { Set-Item ("Env:\" + $n) $savedEnv[$n] }
}
if ($script:failures -gt 0) { exit 1 }
exit 0
