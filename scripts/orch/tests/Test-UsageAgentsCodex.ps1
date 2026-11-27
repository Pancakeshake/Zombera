# Test-UsageAgentsCodex.ps1 - focused checks for the Agents tab's Codex chats,
# provider-preserving bridge runs, fabricated fixtures and the generated renderer.
# Every root is a fake root under this lab's test-state. Windows PowerShell 5.1 only.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
function Write-TestText([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
function New-TestDir([string] $Path) {
    $full = Assert-TestPath $Path
    if (-not [IO.Directory]::Exists($full)) { $null = [IO.Directory]::CreateDirectory($full) }
    return $full
}
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
$Case = Join-Path $labRoot ('test-state\usage-agents-codex-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $Case -Force
$claude = New-TestDir (Join-Path $Case 'claude\A--Zombera-fixture')
$bridge = New-TestDir (Join-Path $Case 'bridge')
$chatsSessions = New-TestDir (Join-Path $Case 'chats-sessions')
$chatsProjects = New-TestDir (Join-Path $Case 'chats-projects')
$chatsBridge = New-TestDir (Join-Path $Case 'chats-bridge')
$threadBridge = New-TestDir (Join-Path $Case 'thread-bridge')
$codexHome = New-TestDir (Join-Path $Case 'codex-home')
$null = New-TestDir (Join-Path $codexHome 'sessions')
$vars = @{
    ORCH_TEST_CODEX_ROOT = $codexHome
    ORCH_TEST_CODEX_SESSIONS_ROOT = (Join-Path $codexHome 'sessions')
    ORCH_TEST_CHATS_SESSIONS_ROOT = $chatsSessions
    ORCH_TEST_CHATS_PROJECTS_ROOT = $chatsProjects
    ORCH_TEST_CHATS_BRIDGE_ROOT = $chatsBridge
    ORCH_TEST_THREAD_BRIDGE_ROOT = $threadBridge
    ORCH_TEST_USAGE_CLAUDE_ROOTS = $claude
    ORCH_TEST_USAGE_BRIDGE_ROOTS = $bridge
    ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $Case 'no-job.txt')
    ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
    ORCH_TEST_USAGE_HIDE_BLENDER = '1'
}
foreach ($key in $vars.Keys) { [Environment]::SetEnvironmentVariable($key, [string]$vars[$key], 'Process') }
# No production helper is loaded before every fake root above is in place.
. (Join-Path $PSScriptRoot 'CodexChatFixture.ps1')
$malicious = '<img src=x onerror=alert(1)> Codex "fixture" & more'
$knownId = 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee'
$unknownId = 'bbbbbbbb-cccc-4ddd-8eee-ffffffffffff'
$null = New-CodexRollout $codexHome $knownId 'A:\Zombera' $malicious 'gpt-6.2-astra' 'FIXTURE_PROMPT_CANARY known prompt' 'FIXTURE_ANSWER_CANARY known answer' 'working' 4321
$unknownPath = Join-Path $codexHome ('sessions\2026\11\08\rollout-2026-11-08T00-00-00-' + $unknownId + '.jsonl')
$unknownLines = @(
    (New-CodexFixtureLine ([ordered]@{ timestamp = '2026-11-08T00:00:00.000Z'; type = 'session_meta'; payload = [ordered]@{ id = $unknownId; cwd = 'A:\Zombera'; originator = 'Codex Desktop' } })),
    (New-CodexFixtureLine ([ordered]@{ timestamp = '2026-11-08T00:00:01.000Z'; type = 'turn_context'; payload = [ordered]@{ cwd = 'A:\Zombera' } })),
    (New-CodexFixtureLine (New-CodexHumanMessageLine ('user-' + $unknownId) 'FIXTURE_PROMPT_CANARY unknown prompt' '2026-11-08T00:00:02.000Z')),
    (New-CodexFixtureLine ([ordered]@{ timestamp = '2026-11-08T00:00:03.000Z'; type = 'event_msg'; payload = [ordered]@{ type = 'task_complete'; last_agent_message = 'FIXTURE_ANSWER_CANARY unknown answer' } }))
)
Write-TestText $unknownPath (($unknownLines -join "`n") + "`n")
$indexRows = @(
    [ordered]@{ id = $knownId; thread_name = $malicious; updated_at = (Get-Date).ToUniversalTime().ToString('o') },
    [ordered]@{ id = $unknownId; thread_name = 'Codex unknown tokens'; updated_at = (Get-Date).AddMinutes(-5).ToUniversalTime().ToString('o') }
)
$index = @($indexRows | ForEach-Object { New-CodexFixtureLine $_ })
Write-TestText (Join-Path $codexHome 'session_index.jsonl') (($index -join "`n") + "`n")
$stamp = [DateTime]::UtcNow.AddMinutes(-2).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
$claudeLines = @(
    [ordered]@{
        type = 'user'; timestamp = $stamp; cwd = 'A:\Zombera'; gitBranch = 'feature/agents'
        message = [ordered]@{ role = 'user'; content = @([ordered]@{ type = 'text'; text = 'FIXTURE_PROMPT_CANARY claude prompt' }) }
    },
    [ordered]@{
        type = 'assistant'; timestamp = $stamp; cwd = 'A:\Zombera'; gitBranch = 'feature/agents'
        message = [ordered]@{
            id = 'claude-fixture-1'; model = 'claude-fixture'; role = 'assistant'; content = @()
            usage = [ordered]@{ input_tokens = 100; cache_creation_input_tokens = 0; cache_read_input_tokens = 0; output_tokens = 10; output_tokens_details = [ordered]@{ thinking_tokens = 0 } }
            stop_reason = 'end_turn'
        }
    }
) | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress -Depth 10 }
Write-TestText (Join-Path $claude 'chat.jsonl') (($claudeLines -join "`n") + "`n")
function New-FakeRun([string] $Name, [string] $Provider, [int] $Exit, [string] $Brief) {
    $folder = New-TestDir (Join-Path $bridge $Name)
    Write-TestText (Join-Path $folder 'task.txt') ("# " + $Brief + "`nbody`n")
    Write-TestText (Join-Path $folder 'summary.txt') ("elapsed: 5s`nexit: " + [string]$Exit + "`n")
    Write-TestText (Join-Path $folder 'provider.txt') $Provider
    $event = [ordered]@{ type = 'status'; phase = 'step_end'; turn = 1; step = 1; usage = [ordered]@{ inputTokens = 100; outputTokens = 10; cacheReadTokens = 5; cacheWriteTokens = 0; totalTokens = 115 } }
    Write-TestText (Join-Path $folder 'events.ndjson') ((ConvertTo-Json -InputObject $event -Compress -Depth 8) + "`n")
    return $folder
}
$base = Get-Date
$codexRun = New-FakeRun ($base.AddMinutes(-3).ToString('yyyyMMdd-HHmmss') + '-7101') 'codex' 0 'Codex bridge fixture'
$deepRun = New-FakeRun ($base.AddMinutes(-2).ToString('yyyyMMdd-HHmmss') + '-7102') 'deepseek' 1 'DeepSeek bridge fixture'
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$childOut = @(& $psExe -NoProfile -ExecutionPolicy Bypass -File $orch usage -Html -StateRoot $Case 2>&1)
$childExit = $LASTEXITCODE
Check 'fixture-only usage -Html exits 0' ($childExit -eq 0) (($childOut | Select-Object -Last 12) -join [Environment]::NewLine)
$pagePath = Join-Path $Case 'usage\index.html'
$html = ''
$data = $null
if ([IO.File]::Exists($pagePath)) {
    $html = [IO.File]::ReadAllText($pagePath)
    $match = [regex]::Match($html, '<script type="application/json" id="usage-data">(.*?)</script>')
    if ($match.Success) { $data = ConvertFrom-Json -InputObject $match.Groups[1].Value -ErrorAction Stop }
}
Check 'page carries parsed usage-data' ($null -ne $data)
Check 'fixture page stays under the 2 MiB cap' ([IO.File]::Exists($pagePath) -and ((Get-Item -LiteralPath $pagePath).Length -lt 2 * 1024 * 1024)) $(if ([IO.File]::Exists($pagePath)) { 'bytes=' + (Get-Item -LiteralPath $pagePath).Length } else { 'missing' })
if ($null -ne $data) {
    $codexChatRows = @($data.chats | Where-Object { [string]$_.carrier -eq 'codex' })
    $known = @($codexChatRows | Where-Object { [string]$_.sessionId -eq $knownId })
    $unknown = @($codexChatRows | Where-Object { [string]$_.sessionId -eq $unknownId })
    Check 'mixed fixture carries both Codex chat rows, a count and the Claude session' (
        $codexChatRows.Count -eq 2 -and [int]$data.codexChats -eq 2 -and @($data.sessions).Count -ge 1) (
        "codexRows=$($codexChatRows.Count) count=$($data.codexChats) claude=" + @($data.sessions).Count)
    Check 'known Codex chat keeps public metadata and a known total' (
        $known.Count -eq 1 -and [string]$known[0].title -eq $malicious -and
        [string]$known[0].model -eq 'gpt-6.2-astra' -and [string]$known[0].cwd -eq 'A:\Zombera' -and
        [string]$known[0].carrier -eq 'codex' -and
        [long]$known[0].tokens -eq 4321 -and [bool]$known[0].tokensKnown -eq $true) ($known | ConvertTo-Json -Depth 6 -Compress)
    Check 'unknown Codex tokens stay null/false, never a coerced zero' (
        $unknown.Count -eq 1 -and -not [bool]$unknown[0].tokensKnown) ($unknown | ConvertTo-Json -Depth 6 -Compress)
    Check 'the compact Codex wire field is a count, not a duplicated 36-row DTO' (
        $data.codexChats -is [int] -or $data.codexChats -is [long]) ([string]$data.codexChats.GetType().Name)
    Check 'malicious title is not raw markup in the generated page' (-not $html.Contains('<img src=x onerror=')) ''
    Check 'Claude chat is accurately labelled and marked' ((@($data.sessions)[0].icons -contains 'claude') -and [string](@($data.sessions)[0].branch) -eq 'feature/agents') (@($data.sessions) | ConvertTo-Json -Depth 5 -Compress)
    $normalizedCodex = @($data.chats | Where-Object { [string]$_.carrier -eq 'codex' })
    Check 'normalized Codex chat carries cwd without claiming a worktree' (
        $normalizedCodex.Count -ge 1 -and [string]$normalizedCodex[0].cwd -eq 'A:\Zombera' -and
        [string]$normalizedCodex[0].worktree -eq '') ($normalizedCodex | Select-Object -First 1 | ConvertTo-Json -Depth 4 -Compress)
    $runs = @($data.runs)
    $codexRunRow = @($runs | Where-Object { [string]$_.provider -eq 'codex' })
    $deepRunRow = @($runs | Where-Object { [string]$_.provider -eq 'deepseek' })
    Check 'runs preserve both providers with provider marks and compact fields' (
        $codexRunRow.Count -eq 1 -and $deepRunRow.Count -eq 1 -and
        ($codexRunRow[0].icons -contains 'codex') -and ($deepRunRow[0].icons -contains 'deepseek') -and
        [string]$codexRunRow[0].provider -eq 'codex' -and [string]$deepRunRow[0].provider -eq 'deepseek' -and
        $codexRunRow[0].PSObject.Properties['providerLabel'] -eq $null -and
        $codexRunRow[0].PSObject.Properties['path'] -eq $null -and
        $codexRunRow[0].PSObject.Properties['input'] -eq $null -and
        $codexRunRow[0].PSObject.Properties['folder'] -ne $null) ($runs | ConvertTo-Json -Depth 5 -Compress)
    Check 'mixed bridge runs use the neutral label and keep the run statistics' ([string]$data.runLabel -eq 'Bridge runs' -and [int]$data.runStats.count -eq 2 -and [long]$data.runStats.tokens -eq 230) ([string]$data.runStats | ConvertTo-Json -Compress)
    Check 'Agents markup names Claude chats, Codex chats, bridge runs and the token scope' (
        $html.Contains('Claude chats by tokens') -and $html.Contains('Codex chats') -and $html.Contains('Bridge runs') -and
        $html.Contains('id="codex-chats-table"') -and $html.Contains('observed cumulative total') -and
        $html.Contains('not provider quota or billing') -and $html.Contains('no running process is verified')) ''
    $livePath = Join-Path $Case 'usage\live.json'
    $live = $null
    if ([IO.File]::Exists($livePath)) { $live = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($livePath)) -ErrorAction Stop }
    Check 'live DATA carries the Codex count, chats and provider-preserving runs' (
        $null -ne $live -and [int]$live.sections.codexChats -eq 2 -and
        @($live.sections.chats | Where-Object { [string]$_.carrier -eq 'codex' }).Count -eq 2 -and
        @($live.sections.runs | Where-Object { [string]$_.provider -eq 'codex' }).Count -eq 1) ''
}
# Load the production projection only after every fake root is set. OrchUsage.ps1
# supplies Get-OrchUsageLocalDay, the original Claude local-day filter.
. (Join-Path $labRoot 'scripts\orch\OrchUsage.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePage.ps1')
$now = [DateTime]::Parse('2026-11-08T01:00:00Z').ToUniversalTime()
$synthetic = @(
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'fresh'; title = $malicious; model = ''; cwd = 'A:\Zombera'; branch = 'main'; state = 'working'; lastActivityUtc = $now.AddMinutes(-2).ToString('o'); tokens = 1234; tokensKnown = $true; isArchived = $false; messages = @('SECRET_PROMPT') },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'fresh'; title = 'Duplicate id'; model = 'dup'; cwd = 'A:\Zombera'; branch = 'main'; state = 'idle'; lastActivityUtc = $now.AddMinutes(-1).ToString('o'); tokens = 9; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'archived'; title = 'Archived chat'; model = 'old'; cwd = 'A:\Zombera'; branch = 'main'; state = 'working'; lastActivityUtc = $now.ToString('o'); tokens = 9; tokensKnown = $true; isArchived = $true },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'unknown'; title = 'Unknown tokens'; model = ''; cwd = ''; branch = ''; state = 'working'; lastActivityUtc = $now.AddMinutes(-11).ToString('o'); tokens = 0; tokensKnown = $false; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'zero'; title = 'Zero tokens'; model = 'gpt'; cwd = 'A:\Other'; branch = 'dev'; state = 'idle'; lastActivityUtc = $now.AddMinutes(-1).ToString('o'); tokens = 0; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'string-false'; title = 'String false tokens'; model = 'gpt'; cwd = 'A:\Zombera'; branch = 'main'; state = 'idle'; lastActivityUtc = $now.AddMinutes(-2).ToString('o'); tokens = 100; tokensKnown = 'false'; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'string-true'; title = 'String true tokens'; model = 'gpt'; cwd = 'A:\Zombera'; branch = 'main'; state = 'idle'; lastActivityUtc = $now.AddMinutes(-2).ToString('o'); tokens = 200; tokensKnown = 'true'; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'truthy'; title = 'Truthy tokens flag'; model = 'gpt'; cwd = 'A:\Zombera'; branch = 'main'; state = 'idle'; lastActivityUtc = $now.AddMinutes(-2).ToString('o'); tokens = 300; tokensKnown = 1; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'negative'; title = 'Negative tokens'; model = 'gpt'; cwd = 'A:\Zombera'; branch = 'main'; state = 'idle'; lastActivityUtc = $now.AddMinutes(-2).ToString('o'); tokens = -7; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'overflow'; title = 'Overflow tokens'; model = 'gpt'; cwd = 'A:\Zombera'; branch = 'main'; state = 'idle'; lastActivityUtc = $now.AddMinutes(-2).ToString('o'); tokens = '999999999999999999999999'; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'invalid-tokens'; title = 'Invalid tokens'; model = 'gpt'; cwd = 'A:\Zombera'; branch = 'main'; state = 'idle'; lastActivityUtc = $now.AddMinutes(-2).ToString('o'); tokens = 'not-a-number'; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'missing-activity'; title = 'Missing activity'; model = 'gpt'; state = 'working'; tokens = 7; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'invalid-activity'; title = 'Invalid activity'; model = 'gpt'; state = 'working'; lastActivityUtc = 'not-a-date'; tokens = 8; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'future-activity'; title = 'Future activity'; model = 'gpt'; state = 'idle'; lastActivityUtc = $now.AddMinutes(10).ToString('o'); tokens = 9; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'old-working'; title = 'Old working activity'; model = 'gpt'; cwd = 'A:\Old'; branch = 'old'; state = 'working'; lastActivityUtc = $now.AddHours(-2).ToString('o'); tokens = 5; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'idle-missing'; title = 'Idle missing activity'; model = 'gpt'; state = 'idle'; tokens = 6; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'claude'; sessionId = 'claude'; title = 'Claude chat'; state = 'idle'; tokens = 5; tokensKnown = $true }
)
$before = ConvertTo-Json -InputObject $synthetic -Depth 8 -Compress
$projected = @(Get-OrchUsageAgentsCodexChats -Rows $synthetic -NowUtc $now)
$after = ConvertTo-Json -InputObject $synthetic -Depth 8 -Compress
Check 'duplicate ids, archived rows and non-Codex rows are filtered' ($projected.Count -eq 14 -and @($projected | Where-Object { [string]$_.id -eq 'fresh' }).Count -eq 1 -and @($projected | Where-Object { [string]$_.id -eq 'archived' }).Count -eq 0 -and @($projected | Where-Object { [string]$_.id -eq 'claude' }).Count -eq 0) ($projected | ConvertTo-Json -Depth 5 -Compress)
Check 'Codex projection never mutates its source rows' ($before -eq $after) ''
$fresh = @($projected | Where-Object { [string]$_.id -eq 'fresh' })[0]
$unknownRow = @($projected | Where-Object { [string]$_.id -eq 'unknown' })[0]
$zeroRow = @($projected | Where-Object { [string]$_.id -eq 'zero' })[0]
$stringFalseRow = @($projected | Where-Object { [string]$_.id -eq 'string-false' })[0]
$stringTrueRow = @($projected | Where-Object { [string]$_.id -eq 'string-true' })[0]
$truthyRow = @($projected | Where-Object { [string]$_.id -eq 'truthy' })[0]
$negativeRow = @($projected | Where-Object { [string]$_.id -eq 'negative' })[0]
$overflowRow = @($projected | Where-Object { [string]$_.id -eq 'overflow' })[0]
$invalidTokensRow = @($projected | Where-Object { [string]$_.id -eq 'invalid-tokens' })[0]
$missingRow = @($projected | Where-Object { [string]$_.id -eq 'missing-activity' })[0]
$invalidRow = @($projected | Where-Object { [string]$_.id -eq 'invalid-activity' })[0]
$futureRow = @($projected | Where-Object { [string]$_.id -eq 'future-activity' })[0]
$oldWorkingRow = @($projected | Where-Object { [string]$_.id -eq 'old-working' })[0]
$idleMissingRow = @($projected | Where-Object { [string]$_.id -eq 'idle-missing' })[0]
Check 'known, unknown and zero tokens are distinct' ([long]$fresh.tokens -eq 1234 -and [bool]$fresh.tokensKnown -and $null -eq $unknownRow.tokens -and -not [bool]$unknownRow.tokensKnown -and [long]$zeroRow.tokens -eq 0 -and [bool]$zeroRow.tokensKnown) ''
Check 'only an actual Boolean true tokensKnown asserts a thread total' (
    $null -eq $stringFalseRow.tokens -and -not [bool]$stringFalseRow.tokensKnown -and
    $null -eq $stringTrueRow.tokens -and -not [bool]$stringTrueRow.tokensKnown -and
    $null -eq $truthyRow.tokens -and -not [bool]$truthyRow.tokensKnown -and
    $null -eq $negativeRow.tokens -and -not [bool]$negativeRow.tokensKnown -and
    $null -eq $overflowRow.tokens -and -not [bool]$overflowRow.tokensKnown -and
    $null -eq $invalidTokensRow.tokens -and -not [bool]$invalidTokensRow.tokensKnown) (
    @($stringFalseRow, $stringTrueRow, $truthyRow, $negativeRow, $overflowRow, $invalidTokensRow) |
        ConvertTo-Json -Depth 4 -Compress)
Check 'activity never becomes verified running' (-not [bool]$fresh.verifiedRunning -and [string]$fresh.statusSource -eq 'Codex activity log' -and $fresh.PSObject.Properties['startEpochMs'] -eq $null) ''
Check 'fresh working activity is neutral last-observed, never verified' ([string]$fresh.stateLabel -eq 'Last-observed log state · working' -and -not [bool]$fresh.verifiedRunning) ([string]$fresh.stateLabel)
Check 'old working activity is explicit last-known stale, never active' (
    [string]$unknownRow.stateLabel -eq 'Last-known activity (stale)' -and
    [string]$oldWorkingRow.stateLabel -eq 'Last-known activity (stale)' -and
    [bool]$oldWorkingRow.stale -and -not [bool]$oldWorkingRow.verifiedRunning -and
    [string]$oldWorkingRow.lastActivityAge -match 'ago$') ([string]$unknownRow.stateLabel + ' / ' + [string]$oldWorkingRow.stateLabel)
Check 'missing, invalid and future activity are Unknown activity, not active or idle' (
    [string]$missingRow.stateLabel -eq 'Unknown activity' -and
    [string]$invalidRow.stateLabel -eq 'Unknown activity' -and
    [string]$futureRow.stateLabel -eq 'Unknown activity' -and
    [string]$idleMissingRow.stateLabel -eq 'Unknown activity') (
    @($missingRow, $invalidRow, $futureRow, $idleMissingRow) | ForEach-Object { [string]$_.stateLabel } | ConvertTo-Json -Compress)
Check 'unknown activity invents no timer and no stale assertion' (
    [bool]$missingRow.stale -eq $false -and [bool]$invalidRow.stale -eq $false -and
    [bool]$futureRow.stale -eq $false -and [bool]$idleMissingRow.stale -eq $false -and
    [string]$missingRow.lastActivityAge -eq 'unknown' -and [string]$missingRow.lastActivityUtc -eq '' -and
    [string]$missingRow.lastActivity -eq 'unknown' -and $missingRow.PSObject.Properties['startEpochMs'] -eq $null -and
    $missingRow.PSObject.Properties['elapsed'] -eq $null) ''
Check 'Codex path uses explicit cwd for directory and project' (
    [string]$fresh.cwd -eq 'A:\Zombera' -and [string]$fresh.project -eq 'Zombera' -and
    [string]$zeroRow.cwd -eq 'A:\Other' -and [string]$zeroRow.project -eq 'Other' -and
    [string]$stringFalseRow.cwd -eq 'A:\Zombera' -and [string]$stringFalseRow.project -eq 'Zombera') (
    [string]$fresh.cwd + '|' + [string]$fresh.project + '|' + [string]$zeroRow.cwd + '|' + [string]$stringFalseRow.cwd)
$worktreeOnly = [pscustomobject]@{ carrier = 'codex'; sessionId = 'worktree-only'; title = 'Worktree only'; worktree = 'A:\NotCwd'; state = 'idle'; lastActivityUtc = $now.AddMinutes(-1).ToString('o'); tokens = 1; tokensKnown = $true; isArchived = $false }
$worktreeOnlyRow = @(Get-OrchUsageAgentsCodexChats -Rows @($worktreeOnly) -NowUtc $now)[0]
Check 'worktree-only metadata does not become cwd or project' (
    [string]$worktreeOnlyRow.cwd -eq '' -and [string]$worktreeOnlyRow.project -eq '') (
    [string]$worktreeOnlyRow.cwd + '|' + [string]$worktreeOnlyRow.project)
Check 'malicious title and unknown model survive without message payloads' ([string]$fresh.title -eq $malicious -and [string]$fresh.model -eq 'unknown' -and $fresh.PSObject.Properties['messages'] -eq $null) ''
Check 'empty and missing row lists return no chats' (@(Get-OrchUsageAgentsCodexChats -Rows @() -NowUtc $now).Count -eq 0 -and @(Get-OrchUsageAgentsCodexChats -Rows $null -NowUtc $now).Count -eq 0) ''
Check 'newest Codex chat sorts first and the row cap is bounded' (@(Get-OrchUsageAgentsCodexChats -Rows $synthetic -NowUtc $now -Limit 1)[0].id -eq 'zero' -and @(Get-OrchUsageAgentsCodexChats -Rows $synthetic -NowUtc $now -Limit 1).Count -eq 1) ''
$longTitle = ('T' * 200) + ' tail'
$longCwd = 'A:\' + ('d' * 260)
$bounded = [pscustomobject]@{ carrier = 'codex'; sessionId = 'long'; title = $longTitle; model = 'm'; cwd = $longCwd; branch = ('b' * 120); state = 'idle'; lastActivityUtc = $now.ToString('o'); tokens = 1; tokensKnown = $true; isArchived = $false }
$boundedRow = @(Get-OrchUsageAgentsCodexChats -Rows @($bounded) -NowUtc $now)[0]
Check 'long title, cwd and branch fields are capped without truncating project' ($boundedRow.title.Length -le 120 -and $boundedRow.title.EndsWith('...') -and $boundedRow.cwd.Length -le 180 -and $boundedRow.cwd.EndsWith('...') -and $boundedRow.branch.Length -le 80 -and [string]$boundedRow.project -eq ('d' * 260)) ("title=" + $boundedRow.title.Length + " cwd=" + $boundedRow.cwd.Length + " branch=" + $boundedRow.branch.Length)
$runTotals = [pscustomobject]@{ runs = @(
    [pscustomobject]@{ folder = 'c1'; path = 'p1'; brief = 'Codex run'; kind = 'lab'; start = '2026-11-08T00:00:00'; elapsed = 5; exit = 0; status = 'pass'; input = 10; cacheWrite = 0; cacheRead = 0; output = 1; total = 11; steps = 1; provider = 'codex' },
    [pscustomobject]@{ folder = 'd1'; path = 'p2'; brief = 'DeepSeek run'; kind = 'live'; start = '2026-11-08T00:01:00'; elapsed = 3; exit = 1; status = 'fail'; input = 20; cacheWrite = 0; cacheRead = 0; output = 2; total = 22; steps = 2; provider = 'deepseek' },
    [pscustomobject]@{ folder = 'x1'; path = 'p3'; brief = 'No provider'; kind = 'live'; start = '2026-11-08T00:02:00'; elapsed = 2; exit = 0; status = 'pass'; input = 5; cacheWrite = 0; cacheRead = 0; output = 0; total = 5; steps = 1 }
) }
$runTotalsBefore = ConvertTo-Json -InputObject $runTotals -Depth 8 -Compress
$runView = Get-OrchUsageAgentsRuns -Totals $runTotals -FromDay ''
Check 'run projection preserves Codex and defaults an absent provider to DeepSeek' ($runView.Runs.Count -eq 3 -and @($runView.Runs | Where-Object { [string]$_.provider -eq 'codex' }).Count -eq 1 -and @($runView.Runs | Where-Object { [string]$_.folder -eq 'x1' })[0].provider -eq 'deepseek') ($runView.Runs | ConvertTo-Json -Depth 5 -Compress)
Check 'mixed run stats keep count, pass rate, tokens and seconds' ([int]$runView.RunStats.count -eq 3 -and [long]$runView.RunStats.tokens -eq 38 -and [double]$runView.RunStats.seconds -eq 10 -and [string]$runView.RunLabel -eq 'Bridge runs') ([string]$runView.RunStats | ConvertTo-Json -Compress)
Check 'raw run totals keep their CLI fields after Agents projection' ($runTotalsBefore -eq (ConvertTo-Json -InputObject $runTotals -Depth 8 -Compress)) ''
$wireInput = [pscustomobject]@{ folder = 'wire-1'; path = 'A:\ZomberaTemp\fixture\wire'; brief = 'Wire run'; kind = 'lab'; start = '2026-11-08T00:00:00'; elapsed = 1; exit = 0; status = 'pass'; input = 10; cacheWrite = 0; cacheRead = 2; output = 3; total = 15; steps = 1; provider = 'codex'; providerLabel = 'Codex'; icons = @('codex') }
$wireBefore = ConvertTo-Json -InputObject $wireInput -Depth 5 -Compress
$wire = @(ConvertTo-OrchUsageAgentsRunWire -Runs @($wireInput))[0]
$wireAfter = ConvertTo-Json -InputObject $wireInput -Depth 5 -Compress
Check 'run wire keeps rendered facts and never mutates raw/CLI run fields' (
    [string]$wire.folder -eq 'wire-1' -and [string]$wire.brief -eq 'Wire run' -and
    [string]$wire.provider -eq 'codex' -and ($wire.icons -contains 'codex') -and
    $wire.PSObject.Properties['path'] -eq $null -and $wire.PSObject.Properties['input'] -eq $null -and
    $wire.PSObject.Properties['cacheWrite'] -eq $null -and $wire.PSObject.Properties['cacheRead'] -eq $null -and
    $wire.PSObject.Properties['output'] -eq $null -and $wire.PSObject.Properties['exit'] -eq $null -and
    $wire.PSObject.Properties['providerLabel'] -eq $null -and $wireBefore -eq $wireAfter) ($wire | ConvertTo-Json -Depth 5 -Compress)
$deepOnly = Get-OrchUsageAgentsRuns -Totals ([pscustomobject]@{ runs = @($runTotals.runs[1]) }) -FromDay ''
Check 'DeepSeek-only run projection keeps its original label' ([string]$deepOnly.RunLabel -eq 'DeepSeek runs') ''
Check 'Codex and DeepSeek icons come from the shared provider marks' ((Get-OrchUsageAgentsIcons 'codex' $false @()) -contains 'codex' -and (Get-OrchUsageAgentsIcons 'deepseek' $false @('deepseek')) -contains 'deepseek') ''
$realAgents = [IO.File]::ReadAllText((Join-Path $labRoot 'scripts\orch\OrchUsagePageAgents.ps1'))
$brokenAgents = $realAgents.Replace("if ([bool](Get-OrchUsageAgentsField `$row 'isArchived' `$false)) { continue }", "if (`$false) { continue }")
$brokenPath = Assert-TestPath (Join-Path $Case 'broken-agents.ps1')
Write-TestText $brokenPath $brokenAgents
. $brokenPath
$brokenProjection = @(Get-OrchUsageAgentsCodexChats -Rows $synthetic -NowUtc $now)
Check 'must-detect: removing the archived filter is caught' ($brokenAgents -ne $realAgents -and $brokenProjection.Count -eq 15 -and $brokenProjection.Count -ne $projected.Count) ("broken=" + $brokenProjection.Count)
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageAgents.ps1')
# Claude date filtering must stay on the original local-day helper. Poison the newer
# helper so a regression back to Get-OrchUsageDayOf is visible, and use a stamp whose
# UTC date differs from the local date for this machine's offset.
$savedDayOf = Get-Item Function:\Get-OrchUsageDayOf
$script:dayOfCalls = 0
function global:Get-OrchUsageDayOf {
    param([string] $Stamp)
    $script:dayOfCalls++
    return '1900-01-01'
}
try {
    $offsetHours = [TimeZoneInfo]::Local.BaseUtcOffset.TotalHours
    $localPoint = [DateTime]::Today.AddHours($(if ($offsetHours -ge 0) { 0.5 } else { 23.5 }))
    $localDay = $localPoint.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $utcStamp = $localPoint.ToUniversalTime().ToString('o', [Globalization.CultureInfo]::InvariantCulture)
    $utcDay = $localPoint.ToUniversalTime().ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $midnightTotals = [pscustomobject]@{ sessions = @([pscustomobject]@{
        id = 'local-midnight'; last = $utcStamp; project = 'A--Zombera'; branch = 'main'
        messages = 1; input = 1; cacheWrite = 0; cacheRead = 2; output = 3; thinking = 0
        total = 6; cacheReadShare = 33.3
    }) }
    $localSessions = @(Get-OrchUsageAgentsSessions -Totals $midnightTotals -Names @{} -FromDay $localDay)
} finally {
    $null = Set-Item -Path Function:\Get-OrchUsageDayOf -Value $savedDayOf.ScriptBlock
}
Check 'Claude sessions filter by local day across a UTC date boundary' (
    $localSessions.Count -eq 1 -and $script:dayOfCalls -eq 0 -and
    ($offsetHours -eq 0 -or $utcDay -ne $localDay)) (
    "offset=$offsetHours local=$localDay utc=$utcDay dayOfCalls=$script:dayOfCalls")
# Old-draft negative control: load the immutable draft projection in an isolated
# child process (never edited here) and show its truth bugs with the same fixtures.
$oldAgentsPath = [IO.Path]::GetFullPath((Join-Path (Split-Path $labRoot -Parent) 'orch-lab-agents-codex-20261108\scripts\orch\OrchUsagePageAgents.ps1'))
if ([IO.File]::Exists($oldAgentsPath)) {
    $probePath = Assert-TestPath (Join-Path $Case 'old-draft-probe.ps1')
    $probe = @'
param([string] $AgentsPath)
$ErrorActionPreference = 'Stop'
function Format-OrchUsageAge($Seconds) { return ([int]$Seconds).ToString() + 's' }
function Get-OrchUsageSessionName($Session, $Names) { return 'legacy' }
function Get-OrchUsageDayOf([string] $Stamp) { return '1900-01-01' }
. $AgentsPath
$now = [DateTime]::Parse('2026-11-08T01:00:00Z').ToUniversalTime()
$rows = @(
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'legacy-string-false'; title = 'legacy string false'; state = 'idle'; lastActivityUtc = $now.AddMinutes(-1).ToString('o'); tokens = 100; tokensKnown = 'false'; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'legacy-missing'; title = 'legacy missing'; state = 'working'; tokens = 1; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'legacy-future'; title = 'legacy future'; state = 'idle'; lastActivityUtc = $now.AddMinutes(10).ToString('o'); tokens = 1; tokensKnown = $true; isArchived = $false },
    [pscustomobject]@{ carrier = 'codex'; sessionId = 'legacy-old'; title = 'legacy old'; state = 'working'; lastActivityUtc = $now.AddHours(-2).ToString('o'); tokens = 1; tokensKnown = $true; isArchived = $false }
)
$out = @(Get-OrchUsageAgentsCodexChats -Rows $rows -NowUtc $now | ForEach-Object {
    [pscustomobject]@{ id = $_.id; tokens = $_.tokens; tokensKnown = $_.tokensKnown
        stateLabel = $_.stateLabel; stale = $_.stale; lastActivity = $_.lastActivity }
})
ConvertTo-Json -InputObject $out -Depth 6 -Compress
'@
    Write-TestText $probePath $probe
    $oldOut = @(& $psExe -NoProfile -ExecutionPolicy Bypass -File $probePath $oldAgentsPath 2>&1)
    $oldExit = $LASTEXITCODE
    $oldRows = @()
    if ($oldExit -eq 0) {
        try {
            $parsedOld = ConvertFrom-Json -InputObject ($oldOut -join [Environment]::NewLine) -ErrorAction Stop
            # Windows PowerShell 5.1 returns a JSON array as one object; enumerate it.
            $oldRows = @($parsedOld | ForEach-Object { $_ })
        } catch { $oldRows = @() }
    }
    Check 'old-draft projection loads isolated and returns four rows' ($oldExit -eq 0 -and $oldRows.Count -eq 4) (($oldOut | Select-Object -Last 8) -join [Environment]::NewLine)
    if ($oldRows.Count -eq 4) {
        $oldStringFalse = @($oldRows | Where-Object { [string]$_.id -eq 'legacy-string-false' })[0]
        $oldMissing = @($oldRows | Where-Object { [string]$_.id -eq 'legacy-missing' })[0]
        $oldFuture = @($oldRows | Where-Object { [string]$_.id -eq 'legacy-future' })[0]
        $oldOld = @($oldRows | Where-Object { [string]$_.id -eq 'legacy-old' })[0]
        Check 'must-detect: old draft string false tokensKnown asserts a total' ($oldStringFalse.tokensKnown -eq $true -and [long]$oldStringFalse.tokens -eq 100) ([string]$oldStringFalse | ConvertTo-Json -Compress)
        Check 'must-detect: old draft missing activity becomes active stale' ([string]$oldMissing.stateLabel -eq 'Active · log activity (stale)') ([string]$oldMissing.stateLabel)
        Check 'must-detect: old draft future idle activity becomes Idle' ([string]$oldFuture.stateLabel -eq 'Idle') ([string]$oldFuture.stateLabel)
        Check 'must-detect: old draft old working activity stays Active' ([string]$oldOld.stateLabel -eq 'Active · log activity (stale)') ([string]$oldOld.stateLabel)
    }
} else {
    Write-Host '  skip  old-draft negative controls (immutable draft not present)'
}
. (Join-Path $labRoot 'scripts\orch\OrchUsageCli.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageCliPage.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageStyle.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageScript.ps1')
# Real-body size regression: actual page body + CSS/JS + normal fallback. The view is
# synthetic test-state metadata only; no raw HTML, view or prompt payload is retained.
if ($null -ne $data) {
    $sizeView = $data | ConvertTo-Json -Depth 20 | ConvertFrom-Json
    $extraChats = @()
    for ($i = 0; $i -lt 34; $i++) {
        $extraChats += [pscustomobject][ordered]@{
            name = 'size-codex-' + $i; sessionId = ('size-codex-' + $i); title = ('Synthetic Codex chat ' + $i)
            branch = 'main'; worktree = ''; cwd = 'A:\ZomberaTemp\fixture'; state = $(if ($i % 5 -eq 0) { 'working' } else { 'idle' })
            carrier = 'codex'; status = ''; needsAction = ''; lastActivityUtc = $now.AddMinutes(-$i).ToString('o')
            lastActivityAge = 'n/a'; turns = 1; spawnedFrom = ''; cliSessionId = ''; spawnedFromId = ''
            spawnedFromTitle = ''; model = 'gpt-6.2-astra'; isArchived = $false; address = ''; kind = 'codex'
            archivedKnown = $false; tokens = (1000 + $i); tokensKnown = $true; tokenInput = 1; tokenOutput = 1
            tokenCached = 0; tokenReasoning = 0; messages = @(('SYNTHETIC_PADDING_' + $i + '_') + ('X' * 2048))
            verifiedRunning = $false; statusLabel = ''; statusSource = ''; activityAgeSeconds = 1
            statusActivityUtc = $now.AddMinutes(-$i).ToString('o')
        }
    }
    $sizeView | Add-Member -NotePropertyName chats -NotePropertyValue @(@($sizeView.chats) + $extraChats) -Force
    $sizeView | Add-Member -NotePropertyName codexChats -NotePropertyValue 36 -Force
    $smallRuns = @()
    for ($i = 0; $i -lt 60; $i++) {
        $smallRuns += [pscustomobject]@{ brief = ('Synthetic run ' + $i); provider = 'deepseek'; kind = 'live'
            start = $now.AddMinutes(-$i).ToString('o'); elapsed = 1; total = 1; steps = 1; status = 'pass'
            icons = @('deepseek'); folder = ('synthetic-run-' + $i) }
    }
    $benchRuns = @()
    for ($i = 0; $i -lt 16; $i++) {
        $benchRuns += [pscustomobject]@{ brief = ('BENCHMARK-BINDING-' + $i + '-' + ('B' * 120000)); provider = 'codex'
            kind = 'lab'; start = $now.AddMinutes(-$i).ToString('o'); elapsed = 1; total = 1; steps = 1
            status = 'pass'; icons = @('codex'); folder = ('synthetic-benchmark-' + $i) }
    }
    $sizeView | Add-Member -NotePropertyName runs -NotePropertyValue @(@($sizeView.runs) + $smallRuns + $benchRuns) -Force
    $legacyCodex = @(Get-OrchUsageAgentsCodexChats -Rows @($sizeView.chats | Where-Object { [string]$_.carrier -eq 'codex' }) -NowUtc $now)
    $legacyCodexJson = ConvertTo-OrchUsagePageJson ([ordered]@{ codexChats = @($legacyCodex); codexChatsError = '' })
    $newCodexJson = ConvertTo-OrchUsagePageJson ([ordered]@{ codexChats = 36 })
    $fullRuns = @(); $compactRuns = @()
    for ($i = 0; $i -lt 50; $i++) {
        $start = $now.AddMinutes(-$i).ToString('o')
        $fullRuns += [pscustomobject]@{ folder = ('synthetic-run-' + $i); path = ('A:\ZomberaTemp\fixture\run\' + $i)
            brief = ('Synthetic run ' + $i); kind = 'live'; start = $start; elapsed = 1; exit = 0; status = 'pass'
            input = 1; cacheWrite = 0; cacheRead = 0; output = 1; total = 2; steps = 1; provider = 'codex'
            providerLabel = 'Codex'; icons = @('codex') }
        $compactRuns += [pscustomobject]@{ folder = ('synthetic-run-' + $i); brief = ('Synthetic run ' + $i)
            kind = 'live'; start = $start; elapsed = 1; total = 2; steps = 1; status = 'pass'; provider = 'codex'
            icons = @('codex') }
    }
    $legacyRunsJson = ConvertTo-OrchUsagePageJson @($fullRuns)
    $compactRunsJson = ConvertTo-OrchUsagePageJson @($compactRuns)
    $legacyCodexBytes = [Text.Encoding]::UTF8.GetByteCount($legacyCodexJson)
    $newCodexBytes = [Text.Encoding]::UTF8.GetByteCount($newCodexJson)
    $legacyRunsBytes = [Text.Encoding]::UTF8.GetByteCount($legacyRunsJson)
    $compactRunsBytes = [Text.Encoding]::UTF8.GetByteCount($compactRunsJson)
    $initialHtml = New-OrchUsagePageDocument -View $sizeView -BuildMs '0'
    $initialBytes = [Text.Encoding]::UTF8.GetByteCount($initialHtml)
    $fallbackApplied = ($initialBytes -ge (2 * 1024 * 1024))
    if ($fallbackApplied) {
        $null = Limit-OrchUsagePageView -View $sizeView
        $afterHtml = New-OrchUsagePageDocument -View $sizeView -BuildMs '0'
    } else { $afterHtml = $initialHtml }
    $afterBytes = [Text.Encoding]::UTF8.GetByteCount($afterHtml)
    $serializedMatch = [regex]::Match($afterHtml, '<script type="application/json" id="usage-data">(.*?)</script>', 'Singleline')
    $serialized = $null
    if ($serializedMatch.Success) { $serialized = ConvertFrom-Json -InputObject $serializedMatch.Groups[1].Value -ErrorAction Stop }
    $serializedCodex = @()
    if ($null -ne $serialized) { $serializedCodex = @($serialized.chats | Where-Object { [string]$_.carrier -eq 'codex' }) }
    $proof = [ordered]@{
        initialBytes = $initialBytes; fallbackApplied = [bool]$fallbackApplied; fallbackBytes = $afterBytes
        belowCapAfterFallback = ($afterBytes -lt (2 * 1024 * 1024)); syntheticCodexRows = 36
        serializedCodexRows = $serializedCodex.Count; serializedCodexCount = $(if ($null -ne $serialized) { [int]$serialized.codexChats } else { -1 })
        serializedRuns = $(if ($null -ne $serialized) { @($serialized.runs).Count } else { -1 })
        benchmarkBindings = 16; allCodexRowsSurvived = ($serializedCodex.Count -eq 36)
        legacyCodexDtoBytes = $legacyCodexBytes; newCodexCountBytes = $newCodexBytes
        legacyRunsBytes = $legacyRunsBytes; compactRunsBytes = $compactRunsBytes
        estimatedWireSavings = (($legacyCodexBytes + $legacyRunsBytes) - ($newCodexBytes + $compactRunsBytes))
        runProviderLabelAbsent = $(if ($null -ne $serialized -and @($serialized.runs).Count -gt 0) { @($serialized.runs)[0].PSObject.Properties['providerLabel'] -eq $null } else { $false })
        runPathAbsent = $(if ($null -ne $serialized -and @($serialized.runs).Count -gt 0) { @($serialized.runs)[0].PSObject.Properties['path'] -eq $null } else { $false })
    }
    Write-TestText (Join-Path $Case 'size-proof.json') (ConvertTo-Json -InputObject $proof -Compress)
    Check 'real-body synthetic page triggers the normal fallback' ([bool]$fallbackApplied -and $afterBytes -lt $initialBytes) ("initial=$initialBytes after=$afterBytes")
    Check 'fallback retains all 36 Codex rows and the compact count' ($serializedCodex.Count -eq 36 -and [int]$serialized.codexChats -eq 36) ("rows=$($serializedCodex.Count) count=$($serialized.codexChats)")
    Check 'fallback page is under 2 MiB with compact run rows' ($afterBytes -lt (2 * 1024 * 1024) -and @($serialized.runs).Count -le 50 -and $proof.runProviderLabelAbsent -and $proof.runPathAbsent) ("after=$afterBytes runs=" + @($serialized.runs).Count)
}
$pageJsPath = Assert-TestPath (Join-Path $Case 'page.js')
[IO.File]::WriteAllText($pageJsPath, $script:OrchUsagePageJs, (New-Object Text.UTF8Encoding($false)))
& node --check $pageJsPath
Check 'generated page JS passes node --check' ($LASTEXITCODE -eq 0) ''
$nodeOut = @(& node (Join-Path $PSScriptRoot 'UsageAgentsCodex.fixture.js') $pageJsPath 2>&1)
$nodeExit = $LASTEXITCODE
Check 'generated Codex renderer: escaping, sorting, empty and live replacement' ($nodeExit -eq 0) ($nodeOut -join [Environment]::NewLine)
Write-Host ''
Write-Host ("usage Agents Codex: {0} passed, {1} failed. Evidence: {2}" -f $script:passes, $script:failures, $Case)
if ($script:failures -gt 0) { exit 1 }
exit 0
