# SummaryTestFixture.ps1 - deterministic transcript/session/bridge fixtures for Test-Summary.ps1.
# Everything is created under the lab's test-state; no real Claude transcript is read.
function Write-SummaryTestText {
    param([string] $Path, [string] $Text)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

function Write-SummaryTestJson {
    param([string] $Path, $Object)
    Write-SummaryTestText $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n")
}

function New-SummaryTestChat {
    param(
        [string] $Root,
        [string] $Chat = 'test-chat',
        [string] $Title = 'Test Chat',
        [string] $State = 'idle',
        [string] $AssistantText = 'The build failed.',
        [string] $NeedsAction = '',
        [Nullable[int]] $RunExit = $null,
        [int] $CompletedTurns = 2,
        [int] $RunMinute = 0
    )
    $sessions = Join-Path $Root 'chats\sessions'
    $projects = Join-Path $Root 'chats\projects'
    $bridge = Join-Path $Root 'chats\bridge'
    $notes = Join-Path $Root 'chats\notes'
    $null = New-Item -ItemType Directory -Path $sessions, $projects, $bridge, $notes -Force
    $proj = Join-Path $projects 'A--Zombera'
    $null = New-Item -ItemType Directory -Path $proj -Force
    $cli = 'cli-' + $Chat
    $lab = 'A:\ZomberaTemp\lab-' + $Chat
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $latest = $now
    $edge = $now
    if ($State -eq 'working') { $latest = $now + 5000 }
    elseif ($State -eq 'waiting') { $latest = $now - 10000; $edge = $now - 5000 }
    $sess = [ordered]@{
        sessionId = 'sess-' + $Chat; cliSessionId = $cli; title = $Title; branch = 'main'
        cwd = 'A:\Zombera'; originCwd = 'A:\Zombera'; worktreeName = ''
        isArchived = $false; createdAt = $now - 100000; lastActivityAt = $now; lastTurnEdgeAt = $edge
        latestUserFrameAt = $latest; completedTurns = $CompletedTurns; model = 'claude-test'
        postTurnSummary = [ordered]@{ status_detail = $AssistantText; needs_action = $NeedsAction }
        lastTurnReport = $AssistantText; interruptedAwaitingPerson = ''; spawnedFrom = $null
    }
    Write-SummaryTestJson (Join-Path $sessions ('local_' + $Chat + '.json')) $sess
    $assistant = [string]$AssistantText
    if ($null -ne $RunExit) { $assistant = $assistant + ' Lab is ' + $lab + '.' }
    $lines = @()
    $lines += (ConvertTo-Json ([ordered]@{
        type = 'user'; timestamp = '2026-11-05T00:00:00Z'
        message = [ordered]@{ content = ('Please work on ' + $Title + '.') }
    }) -Depth 8 -Compress)
    $lines += (ConvertTo-Json ([ordered]@{
        type = 'assistant'; timestamp = '2026-11-05T00:01:00Z'
        message = [ordered]@{ id = 'msg-1'; content = @([ordered]@{ type = 'text'; text = $assistant }) }
    }) -Depth 8 -Compress)
    Write-SummaryTestText (Join-Path $proj ($cli + '.jsonl')) (($lines -join "`n") + "`n")
    if ($null -ne $RunExit) {
        $stamp = '20261105-12' + ([string]$RunMinute).PadLeft(2, '0') + '00-4100'
        $run = Join-Path $bridge $stamp
        $null = New-Item -ItemType Directory -Path $run -Force
        Write-SummaryTestText (Join-Path $run 'summary.txt') ("workdir: " + $lab + "`nexit: " + [string]$RunExit + "`n")
    }
    $env:ORCH_TEST_CHATS_SESSIONS_ROOT = $sessions
    $env:ORCH_TEST_CHATS_PROJECTS_ROOT = $projects
    $env:ORCH_TEST_CHATS_NOTES_ROOT = $notes
    $env:ORCH_TEST_CHATS_BRIDGE_ROOT = $bridge
    return [pscustomobject]@{
        Root = $Root; Chat = $Chat; Title = $Title; Sessions = $sessions; Projects = $projects
        Bridge = $bridge; Notes = $notes; Lab = $lab
    }
}

function Set-SummaryTestFake {
    param([string] $Path)
    $text = @'
function Invoke-OrchOllamaRequest {
    param([string] $Method = 'GET', [string] $Path = '/api/version', $Body = $null, [int] $TimeoutSec = 120, [string] $Root = '')
    $mode = [string]$env:ORCH_TEST_SUMMARY_MODE
    if ([string]::IsNullOrWhiteSpace($mode)) { $mode = 'ok' }
    if ($Path -eq '/api/version') {
        if ($mode -eq 'down') { return [pscustomobject]@{ ok = $false; status = 0; json = $null; text = ''; error = 'fake: connection refused' } }
        return [pscustomobject]@{ ok = $true; status = 200; json = [pscustomobject]@{ version = '0.40.13-fake' }; text = '{}'; error = '' }
    }
    if ($Path -eq '/api/tags' -or $Path -eq '/api/ps') {
        return [pscustomobject]@{ ok = $true; status = 200; json = [pscustomobject]@{ models = @() }; text = '{}'; error = '' }
    }
    if ($Path -eq '/api/chat') {
        $count = [string]$env:ORCH_TEST_SUMMARY_COUNT
        if (-not [string]::IsNullOrWhiteSpace($count)) { Add-Content -LiteralPath $count -Value 'x' }
        $bodyFile = [string]$env:ORCH_TEST_SUMMARY_BODY
        if (-not [string]::IsNullOrWhiteSpace($bodyFile)) {
            [IO.File]::WriteAllText($bodyFile, (ConvertTo-Json -InputObject $Body -Depth 12 -Compress), (New-Object Text.UTF8Encoding($false)))
        }
        if ($mode -eq 'down') { return [pscustomobject]@{ ok = $false; status = 0; json = $null; text = ''; error = 'fake: connection refused' } }
        $reply = [string]$env:ORCH_TEST_SUMMARY_REPLY
        if ([string]::IsNullOrWhiteSpace($reply)) { $reply = 'The build failed.' }
        $json = [pscustomobject]@{ message = [pscustomobject]@{ role = 'assistant'; content = $reply }; done = $true }
        return [pscustomobject]@{ ok = $true; status = 200; json = $json; text = '{}'; error = '' }
    }
    return [pscustomobject]@{ ok = $false; status = 404; json = $null; text = ''; error = 'fake: unknown path' }
}
'@
    Write-SummaryTestText $Path $text
    $env:ORCH_TEST_OLLAMA_SEAM = $Path
    return $Path
}

function New-SummaryTestState {
    param([string] $Base, [string] $Name)
    $dir = Join-Path $Base $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
