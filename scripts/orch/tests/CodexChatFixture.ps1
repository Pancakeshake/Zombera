# CodexChatFixture.ps1 - synthetic Codex session_index/rollout fixtures for Test-CodexChat.
# Every path is under the caller's lab test-state. No real conversation text is copied.
# Windows PowerShell 5.1 only.

function Write-CodexFixtureText {
    param([string] $Path, [string] $Text)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

function New-CodexFixtureLine {
    param($Object)
    return (ConvertTo-Json -InputObject $Object -Compress -Depth 12)
}

function Add-CodexFixtureLine {
    param([string] $Path, $Object)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::AppendAllText($Path, ((New-CodexFixtureLine $Object) + "`n"), (New-Object Text.UTF8Encoding($false)))
}

function New-CodexMessageLine {
    param([string] $Role, [string] $Id, [string] $Text, [string] $Stamp, [string[]] $Kinds = @(), [string[]] $Provenance = @(),
        [string] $Channel = '', [string] $Recipient = '')
    $content = @([ordered]@{ type = 'input_text'; text = $Text })
    $meta = $null
    if ($Kinds.Count -gt 0 -or $Provenance.Count -gt 0) {
        $items = @()
        for ($i = 0; $i -lt [Math]::Max($Kinds.Count, $Provenance.Count); $i++) {
            $p = $(if ($i -lt $Provenance.Count) { $Provenance[$i] } else { 'harness' })
            $items += [ordered]@{ provenance = [ordered]@{ type = $p } }
        }
        $meta = [ordered]@{ content_item_kinds = @($Kinds); content_item_metadata = @($items) }
    }
    $payload = [ordered]@{ type = 'message'; id = $Id; role = $Role; content = $content; internal_chat_message_metadata_passthrough = $meta }
    if ($Channel) { $payload['channel'] = $Channel }
    if ($Recipient) { $payload['recipient'] = $Recipient }
    return [ordered]@{
        timestamp = $Stamp; ordinal = 0; type = 'response_item'
        payload = $payload
    }
}

function New-CodexHumanMessageLine {
    param([string] $Id, [string] $Text, [string] $Stamp)
    $content = @(
        [ordered]@{ type = 'input_text'; text = '# AGENTS.md instructions for A:\Zombera`n<INSTRUCTIONS>fixture instructions</INSTRUCTIONS>' },
        [ordered]@{ type = 'input_text'; text = '<environment_context><cwd>A:\Zombera</cwd></environment_context>' },
        [ordered]@{ type = 'input_text'; text = $Text }
    )
    $meta = [ordered]@{
        content_item_kinds = @('agents_md.instructions', 'environments.environment_context', 'user.text')
        content_item_metadata = @(
            [ordered]@{ provenance = [ordered]@{ type = 'agents_md' } },
            [ordered]@{ provenance = [ordered]@{ type = 'harness' } },
            [ordered]@{ provenance = [ordered]@{ type = 'user' } }
        )
    }
    return [ordered]@{
        timestamp = $Stamp; ordinal = 0; type = 'response_item'
        payload = [ordered]@{ type = 'message'; id = $Id; role = 'user'; content = $content; internal_chat_message_metadata_passthrough = $meta }
    }
}

function New-CodexRollout {
    param([string] $CodexHome, [string] $SessionId, [string] $Cwd, [string] $Title, [string] $Model,
        [string] $UserText, [string] $Answer, [string] $State = 'idle', [long] $Tokens = 100)
    $dir = Join-Path (Join-Path $CodexHome 'sessions') ('2026\11\' + $SessionId.Substring(0, 2))
    $path = Join-Path $dir ('rollout-2026-11-07T10-00-00-' + $SessionId + '.jsonl')
    $meta = [ordered]@{
        timestamp = '2026-11-07T10:00:00.000Z'; ordinal = 0; type = 'session_meta'
        payload = [ordered]@{
            id = $SessionId; session_id = $SessionId; cwd = $Cwd; originator = 'Codex Desktop'; source = 'vscode'
            creator_user_id = 'SECRET_CREATOR_USER'; creator_account_id = 'SECRET_CREATOR_ACCOUNT'
            base_instructions = [ordered]@{ text = 'fixture instructions only' }
        }
    }
    Write-CodexFixtureText $path ((New-CodexFixtureLine $meta) + "`n")
    Add-CodexFixtureLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:01.000Z'; ordinal = 1; type = 'turn_context'; payload = [ordered]@{ cwd = $Cwd; model = $Model } })
    Add-CodexFixtureLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:02.000Z'; ordinal = 2; type = 'event_msg'; payload = [ordered]@{ type = 'task_started'; turn_id = 'turn-1' } })
    Add-CodexFixtureLine $path (New-CodexHumanMessageLine ('user-' + $SessionId) $UserText '2026-11-07T10:00:03.000Z')
    Add-CodexFixtureLine $path (New-CodexMessageLine 'developer' ('dev-' + $SessionId) 'DEVELOPER ONLY TEXT' '2026-11-07T10:00:03.500Z')
    Add-CodexFixtureLine $path (New-CodexMessageLine 'assistant' ('msg-a-' + $SessionId) 'I will inspect the fixture.' '2026-11-07T10:00:04.000Z')
    Add-CodexFixtureLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:04.500Z'; ordinal = 2; type = 'event_msg'; payload = [ordered]@{ type = 'token_count'; info = [ordered]@{ total_token_usage = [ordered]@{ input_tokens = 20; cached_input_tokens = 5; output_tokens = 10; reasoning_output_tokens = 1; total_tokens = 100 } } } })
    Add-CodexFixtureLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:05.000Z'; ordinal = 3; type = 'event_msg'; payload = [ordered]@{ type = 'token_count'; info = [ordered]@{ total_token_usage = [ordered]@{ input_tokens = 70; cached_input_tokens = 20; output_tokens = 30; reasoning_output_tokens = 5; total_tokens = $Tokens } } } })
    Add-CodexFixtureLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:06.000Z'; ordinal = 4; type = 'event_msg'; payload = [ordered]@{ type = 'task_complete'; last_agent_message = $Answer } })
    if ($State -eq 'working') {
        Add-CodexFixtureLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:07.000Z'; ordinal = 5; type = 'event_msg'; payload = [ordered]@{ type = 'task_started'; turn_id = 'turn-2' } })
    }
    Add-CodexFixtureLine $path (New-CodexMessageLine 'assistant' ('msg-b-' + $SessionId) $Answer '2026-11-07T10:00:08.000Z')
    # The same assistant text appears again as a quoted transcript and as an item_completed
    # event: the reader must dedupe by message id and ignore the item duplicate.
    Add-CodexFixtureLine $path (New-CodexMessageLine 'assistant' ('msg-b-' + $SessionId) 'QUOTED DUPLICATE TEXT' '2026-11-07T10:00:09.000Z')
    Add-CodexFixtureLine $path ([ordered]@{ timestamp = '2026-11-07T10:00:10.000Z'; ordinal = 6; type = 'event_msg'; payload = [ordered]@{ type = 'item_completed'; item = [ordered]@{ id = 'dup-item'; type = 'AgentMessage'; content = @([ordered]@{ type = 'Text'; text = 'ITEM QUOTED DUPLICATE' }) } } })
    Add-CodexFixtureLine $path (New-CodexMessageLine 'assistant' ('hidden-' + $SessionId) 'HIDDEN_CHANNEL_CANARY' '2026-11-07T10:00:11.000Z' @() @() 'analysis')
    Add-CodexFixtureLine $path (New-CodexMessageLine 'assistant' ('tool-target-' + $SessionId) 'TOOL_RECIPIENT_CANARY' '2026-11-07T10:00:12.000Z' @() @() '' 'tool')
    Add-CodexFixtureLine $path (New-CodexMessageLine 'assistant' '' 'NO_ID_ONE_CANARY' '2026-11-07T10:00:13.000Z')
    Add-CodexFixtureLine $path (New-CodexMessageLine 'assistant' '' 'NO_ID_TWO_CANARY' '2026-11-07T10:00:14.000Z')
    return [pscustomobject]@{ Path = $path; SessionId = $SessionId }
}

function New-CodexChatFixture {
    param([string] $Root)
    $codexHome = Join-Path $Root 'codex-home'
    $null = New-Item -ItemType Directory -Path $codexHome -Force
    $indexPath = Join-Path $codexHome 'session_index.jsonl'
    $current = '01a1b31e-c9bc-72e3-910d-6b5ba409f798'
    $rename = '01a0a0a0-1111-2222-3333-444444444444'
    $other = '01a0b0b0-1111-2222-3333-444444444444'
    $prefix = '01a0c0c0-1111-2222-3333-444444444444'
    $missing = '01a0d0d0-1111-2222-3333-444444444444'
    $big = '01a0e0e0-1111-2222-3333-444444444444'
    $rows = @(
        [ordered]@{ id = $current; thread_name = 'Continue Zombera orch lab handoff'; updated_at = '2026-11-07T10:05:00Z' },
        [ordered]@{ id = $rename; thread_name = 'Rename me'; updated_at = '2026-11-07T09:05:00Z' },
        [ordered]@{ id = $other; thread_name = 'Other repository thread'; updated_at = '2026-11-07T08:05:00Z' },
        [ordered]@{ id = $prefix; thread_name = 'Prefix repository thread'; updated_at = '2026-11-07T07:05:00Z' },
        [ordered]@{ id = $missing; thread_name = 'Missing rollout thread'; updated_at = '2026-11-07T06:05:00Z' },
        [ordered]@{ id = $big; thread_name = 'Bounded thread'; updated_at = '2026-11-07T05:05:00Z' }
    )
    $lines = @('this is a malformed index line')
    foreach ($r in $rows) { $lines += (New-CodexFixtureLine $r) }
    Write-CodexFixtureText $indexPath (($lines -join "`n") + "`n")
    $cur = New-CodexRollout $codexHome $current 'A:\Zombera' 'Continue Zombera orch lab handoff' 'gpt-6.2-astra' 'Please inspect the orch bridge fixture.' 'Done: bridge fixture checked.' 'working' 400
    $ren = New-CodexRollout $codexHome $rename 'A:\Zombera\Assets' 'Rename me' 'gpt-5.6-sol' 'Rename identity fixture.' 'Rename answer.' 'idle' 50
    $o = New-CodexRollout $codexHome $other 'A:\ZomberaOther' 'Other repository thread' 'gpt-5' 'Other repo.' 'OTHER_REPO_CANARY' 'idle' 10
    $p = New-CodexRollout $codexHome $prefix 'A:\Zombera2' 'Prefix repository thread' 'gpt-5' 'Prefix repo.' 'Prefix answer.' 'idle' 10
    # A large rollout: head is session_meta + user, tail is the final answer. The reader must
    # not read the whole multi-megabyte body.
    $bigPath = Join-Path (Join-Path $codexHome 'sessions') ('2026\11\' + $big.Substring(0, 2) + '\rollout-2026-11-07T10-00-00-' + $big + '.jsonl')
    $bigMeta = [ordered]@{ timestamp = '2026-11-07T10:00:00.000Z'; ordinal = 0; type = 'session_meta'; payload = [ordered]@{ id = $big; cwd = 'A:\Zombera'; creator_user_id = 'SECRET_CREATOR_USER' } }
    Write-CodexFixtureText $bigPath ((New-CodexFixtureLine $bigMeta) + "`n")
    Add-CodexFixtureLine $bigPath (New-CodexHumanMessageLine ('user-' + $big) 'Large fixture goal.' '2026-11-07T10:00:01.000Z')
    Add-CodexFixtureLine $bigPath ([ordered]@{ timestamp = '2026-11-07T10:00:02.000Z'; ordinal = 1; type = 'world_state'; payload = [ordered]@{ text = ('x' * 2097152) } })
    Add-CodexFixtureLine $bigPath ([ordered]@{ timestamp = '2026-11-07T10:00:03.000Z'; ordinal = 2; type = 'event_msg'; payload = [ordered]@{ type = 'token_count'; info = [ordered]@{ total_token_usage = [ordered]@{ input_tokens = 5; output_tokens = 5; total_tokens = 10 } } } })
    Add-CodexFixtureLine $bigPath (New-CodexMessageLine 'assistant' ('msg-big') 'Large fixture answer.' '2026-11-07T10:00:04.000Z')
    return [pscustomobject]@{
        Root = $Root; CodexHome = $codexHome; IndexPath = $indexPath
        Current = $current; Rename = $rename; Other = $other; Prefix = $prefix; Missing = $missing; Big = $big
        CurrentRollout = $cur.Path; RenameRollout = $ren.Path; BigRollout = $bigPath
    }
}

function New-CodexClaudeFixture {
    param([string] $Root)
    $sessions = Join-Path $Root 'claude-sessions\acct\org'
    $projects = Join-Path $Root 'claude-projects\A--Zombera'
    $null = New-Item -ItemType Directory -Path $sessions -Force
    $null = New-Item -ItemType Directory -Path $projects -Force
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $session = [ordered]@{
        sessionId = 'local_claude_fixture'; cliSessionId = 'cli-claude-fixture'; title = 'Claude fixture chat'
        branch = 'main'; cwd = 'A:\Zombera'; originCwd = 'A:\Zombera'; worktreeName = ''
        isArchived = $false; createdAt = $now - 100000; lastActivityAt = $now - 1000
        lastTurnEdgeAt = $now - 2000; latestUserFrameAt = $now - 3000; completedTurns = 1; model = 'claude-fixture'
        postTurnSummary = [ordered]@{ status_detail = 'Claude fixture status'; needs_action = '' }
        lastTurnReport = 'Claude fixture report'; interruptedAwaitingPerson = ''
    }
    Write-CodexFixtureText (Join-Path $sessions 'local_claude_fixture.json') ((ConvertTo-Json $session -Depth 8) + "`n")
    return [pscustomobject]@{ Sessions = (Join-Path $Root 'claude-sessions'); Projects = (Join-Path $Root 'claude-projects') }
}
