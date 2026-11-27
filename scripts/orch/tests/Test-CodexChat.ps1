<#
.SYNOPSIS
    Fixture-only tests for Codex chat discovery, provider rendering, mail identity and
    bridge attribution. No real Codex root, no model, no network, no user.say beyond the
    existing dashboard send path in a lab state root.
#>
[CmdletBinding()]
param([string] $Only)
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot 'CodexChatFixture.ps1')

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$state = Join-Path (Join-Path $labRoot 'test-state') ('codex-chat-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $state -Force
$script:passes = 0
$script:failures = 0
$envNames = @('ORCH_TEST_CODEX_ROOT', 'ORCH_TEST_CHATS_SESSIONS_ROOT', 'ORCH_TEST_CHATS_PROJECTS_ROOT',
    'ORCH_TEST_CHATS_BRIDGE_ROOT', 'ORCH_TEST_USAGE_BRIDGE_ROOTS', 'ORCH_TEST_THREAD_BRIDGE_ROOT')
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
function Read-JsonText([string] $Path) { if (Test-Path $Path) { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) } return '' }
function Get-CodexRow($Rows, [string] $SessionId) {
    foreach ($r in @($Rows)) { if ([string]$r.sessionId -eq $SessionId) { return $r } }
    return $null
}

$fx = New-CodexChatFixture $state
$claude = New-CodexClaudeFixture $state
$env:ORCH_TEST_CODEX_ROOT = $fx.CodexHome
$env:ORCH_TEST_CHATS_SESSIONS_ROOT = $claude.Sessions
$env:ORCH_TEST_CHATS_PROJECTS_ROOT = $claude.Projects
$env:ORCH_TEST_CHATS_BRIDGE_ROOT = (Join-Path $state 'bridge')
$env:ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $state 'bridge')
$env:ORCH_TEST_THREAD_BRIDGE_ROOT = (Join-Path $state 'bridge')
$null = New-Item -ItemType Directory -Path (Join-Path $state 'bridge') -Force

. (Join-Path $labRoot 'scripts\orch\OrchChats.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatLogo.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatTopics.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatMail.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeHttp.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeActions.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchMailCommand.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatDeepSeek.ps1')
if (-not (Test-Path function:Read-OrchThreadMessages)) { . (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1') }
if (-not (Test-Path function:Assert-OrchThreadName)) { . (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1') }
if (-not (Test-Path function:Throw-Orch)) { . (Join-Path $labRoot 'scripts\orch\OrchCommands.ps1') }

Write-Host 'codex chat: fixture-only discovery/provider/mail tests'

if (Test-Only 'discover') {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $read = Get-OrchCodexChatRows -StateRoot $state -RepoPrefix 'A:\Zombera'
    $sw.Stop()
    $firstBytes = [long]$script:OrchCodexStats.TranscriptBytesRead
    $rows = @($read.rows)
    Check 'the adapter reads the fixture without an error' ([string]::IsNullOrWhiteSpace([string]$read.error)) "error=$($read.error)"
    Check 'only the requested repository rows are present' ($rows.Count -eq 3) "rows=$($rows.Count) titles=$((@($rows | ForEach-Object { $_.title })) -join ' | ')"
    $cur = Get-CodexRow $rows $fx.Current
    $ren = Get-CodexRow $rows $fx.Rename
    $big = Get-CodexRow $rows $fx.Big
    if ($null -eq $cur) { throw 'fixture current Codex row was not discovered' }
    Check 'the current desktop thread is discovered' ($null -ne $cur)
    Check 'the current thread keeps the coordinating address' ($null -ne $cur -and [string]$cur.address -eq 'codex-orch') "address=$($cur.address)"
    Check 'another Codex thread gets a session-derived stable address' ($null -ne $ren -and [string]$ren.address -like 'codex-*' -and [string]$ren.address -ne 'codex-orch') "address=$($ren.address)"
    Check 'the repository boundary excludes A:\ZomberaOther and A:\Zombera2' ($null -eq (Get-CodexRow $rows $fx.Other) -and $null -eq (Get-CodexRow $rows $fx.Prefix))
    Check 'a missing rollout is skipped, not guessed into the repo' ($null -eq (Get-CodexRow $rows $fx.Missing) -and [int]$script:OrchCodexStats.SkippedNoRollout -ge 1)
    Check 'a malformed index line does not hide the good rows' ($rows.Count -eq 3)
    Check 'the current lifecycle is working (task_started after task_complete)' ($null -ne $cur -and [string]$cur.state -eq 'working') "state=$($cur.state)"
    Check 'the idle thread is idle' ($null -ne $ren -and [string]$ren.state -eq 'idle') "state=$($ren.state)"
    Check 'the model comes from turn_context' ($null -ne $cur -and [string]$cur.model -eq 'gpt-6.2-astra') "model=$($cur.model)"
    Check 'cumulative token_count keeps the last total, not the sum' ($null -ne $cur -and [long]$cur.tokens -eq 400 -and [bool]$cur.tokensKnown) "tokens=$($cur.tokens)"
    Check 'the first human goal excludes AGENTS/environment text' ($null -ne $cur -and [string]$cur.firstUser -eq 'Please inspect the orch bridge fixture.') "first=$($cur.firstUser)"
    $msgText = (@($cur.messages) | ForEach-Object { [string]$_.text }) -join "`n"
    Check 'messages include the human goal and the assistant answer' ($msgText.Contains('Please inspect the orch bridge fixture.') -and $msgText.Contains('Done: bridge fixture checked.'))
    Check 'developer/tool/quoted text never appears as a human message' (-not $msgText.Contains('DEVELOPER ONLY') -and -not $msgText.Contains('AGENTS.md') -and -not $msgText.Contains('environment_context') -and -not $msgText.Contains('QUOTED DUPLICATE') -and -not $msgText.Contains('ITEM QUOTED DUPLICATE'))
    Check 'hidden-channel and tool-recipient assistant text is excluded' (-not $msgText.Contains('HIDDEN_CHANNEL_CANARY') -and -not $msgText.Contains('TOOL_RECIPIENT_CANARY'))
    Check 'two messages with no id are both retained by stable line identity' ($msgText.Contains('NO_ID_ONE_CANARY') -and $msgText.Contains('NO_ID_TWO_CANARY'))
    Check 'a duplicate assistant id is parsed once' (@($cur.messages | Where-Object { [string]$_.id -eq ('msg-b-' + $fx.Current) }).Count -eq 1)
    $cacheText = Read-JsonText (Join-Path $state 'usage\codex-chats-cache.json')
    Check 'hidden and tool-directed text never enters the Codex cache' (-not $cacheText.Contains('HIDDEN_CHANNEL_CANARY') -and -not $cacheText.Contains('TOOL_RECIPIENT_CANARY'))
    Check 'an unrelated repository transcript never enters the Codex cache' (-not $cacheText.Contains('OTHER_REPO_CANARY'))
    Check 'creator/account identifiers are not carried into the row' (-not ((ConvertTo-Json -InputObject $cur -Depth 8 -Compress).Contains('SECRET_CREATOR')))
    Check 'the bounded large rollout still yields its answer' ($null -ne $big -and (@($big.messages | ForEach-Object { $_.text }) -join ' ').Contains('Large fixture answer.'))
    Check 'the first read is bounded per thread, not whole-file' ($firstBytes -lt (3 * 800000)) "bytes=$firstBytes ms=$($sw.ElapsedMilliseconds)"
    Write-Host "  info  first read bytes=$firstBytes ms=$($sw.ElapsedMilliseconds)"

    # Rename: address/session id are stable, even though the sidebar name may change.
    $indexLines = @([IO.File]::ReadAllLines($fx.IndexPath) | ForEach-Object {
        if ($_.Contains($fx.Rename)) { $_.Replace('Rename me', 'Renamed title') } else { $_ }
    })
    [IO.File]::WriteAllLines($fx.IndexPath, $indexLines, (New-Object Text.UTF8Encoding($false)))
    $again = Get-OrchCodexChatRows -StateRoot $state -RepoPrefix 'A:\Zombera'
    $ren2 = Get-CodexRow @($again.rows) $fx.Rename
    Check 'a rename does not change the session-derived mailbox address' ($null -ne $ren2 -and [string]$ren2.address -eq [string]$ren.address) "before=$($ren.address) after=$($ren2.address)"
    Check 'a rename does not change the session id' ($null -ne $ren2 -and [string]$ren2.sessionId -eq $fx.Rename)
}

if (Test-Only 'cache') {
    $read1 = Get-OrchCodexChatRows -StateRoot $state -RepoPrefix 'A:\Zombera'
    $first = [long]$script:OrchCodexStats.TranscriptBytesRead
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $read2 = Get-OrchCodexChatRows -StateRoot $state -RepoPrefix 'A:\Zombera'
    $sw.Stop()
    $unchanged = [long]$script:OrchCodexStats.TranscriptBytesRead
    Check 'an unchanged cache reads zero transcript bytes' ($unchanged -eq 0) "bytes=$unchanged"
    Check 'an unchanged cache hits every readable rollout' ([int]$script:OrchCodexStats.CacheHits -eq 5 -and [int]$script:OrchCodexStats.CacheMisses -eq 0) "hits=$($script:OrchCodexStats.CacheHits) misses=$($script:OrchCodexStats.CacheMisses)"
    Write-Host "  info  unchanged cache ms=$($sw.ElapsedMilliseconds) bytes=$unchanged first=$first"

    $appendStamp = '2026-11-07T10:10:00.000Z'
    $appendLine = New-CodexFixtureLine ([ordered]@{ timestamp = $appendStamp; ordinal = 90; type = 'response_item'; payload = [ordered]@{ type = 'message'; id = 'msg-append'; role = 'assistant'; content = @([ordered]@{ type = 'output_text'; text = 'Appended answer.' }) } })
    $tokenLine = New-CodexFixtureLine ([ordered]@{ timestamp = $appendStamp; ordinal = 91; type = 'event_msg'; payload = [ordered]@{ type = 'token_count'; info = [ordered]@{ total_token_usage = [ordered]@{ input_tokens = 100; output_tokens = 50; total_tokens = 500 } } } })
    $partial = '{"timestamp":"2026-11-07T10:11:00.000Z","ordinal":92,"type":"response_item"'
    $appendText = $appendLine + "`n" + $tokenLine + "`n" + $partial
    [IO.File]::AppendAllText($fx.CurrentRollout, $appendText, (New-Object Text.UTF8Encoding($false)))
    $sw2 = [Diagnostics.Stopwatch]::StartNew()
    $read3 = Get-OrchCodexChatRows -StateRoot $state -RepoPrefix 'A:\Zombera'
    $sw2.Stop()
    $appendBytes = [long]$script:OrchCodexStats.TranscriptBytesRead
    $cur3 = Get-CodexRow @($read3.rows) $fx.Current
    Check 'an append is read incrementally, not whole-file' (($appendBytes -gt 0) -and ($appendBytes -lt ($appendText.Length + 200))) "bytes=$appendBytes appended=$($appendText.Length)"
    Check 'an appended assistant message appears after the cache refresh' ($null -ne $cur3 -and ((@($cur3.messages) | ForEach-Object { [string]$_.text }) -join ' ').Contains('Appended answer.'))
    Check 'an appended cumulative token total replaces the old one' ($null -ne $cur3 -and [long]$cur3.tokens -eq 500) "tokens=$($cur3.tokens)"
    Check 'a partial trailing JSONL line is not parsed or fatal' ($null -ne $cur3) "rows=$(@($read3.rows).Count)"
    Write-Host "  info  append ms=$($sw2.ElapsedMilliseconds) bytes=$appendBytes appended=$($appendText.Length)"

    # Growth larger than the append cap must take more than one bounded read. Use
    # complete lines smaller than the cap so the cap is the only reason for a split.
    $bigLines = @()
    for ($i = 0; $i -lt 15; $i++) {
        $text = ('APPEND_PAD_' + $i + '_' + ('y' * 60000))
        if ($i -eq 14) { $text = 'BOUNDED_APPEND_CANARY_' + $text }
        $bigLines += (New-CodexFixtureLine ([ordered]@{ timestamp = '2026-11-07T10:20:00.000Z'; ordinal = (93 + $i); type = 'response_item'; payload = [ordered]@{ type = 'message'; id = ('msg-big-append-' + $i); role = 'assistant'; content = @([ordered]@{ type = 'output_text'; text = $text }) } }))
    }
    [IO.File]::AppendAllText($fx.CurrentRollout, (($bigLines -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
    $null = Get-OrchCodexChatRows -StateRoot $state -RepoPrefix 'A:\Zombera'
    $firstAppendBytes = [long]$script:OrchCodexStats.TranscriptBytesRead
    $readBig = Get-OrchCodexChatRows -StateRoot $state -RepoPrefix 'A:\Zombera'
    $secondAppendBytes = [long]$script:OrchCodexStats.TranscriptBytesRead
    $curBig = Get-CodexRow @($readBig.rows) $fx.Current
    Check 'a growth larger than the append cap is read incrementally' ($firstAppendBytes -gt 0 -and $firstAppendBytes -le 524288 -and $secondAppendBytes -gt 0) "first=$firstAppendBytes second=$secondAppendBytes"
    Check 'the bounded append eventually parses the complete message' ($null -ne $curBig -and ((@($curBig.messages) | ForEach-Object { [string]$_.text }) -join ' ').Contains('BOUNDED_APPEND_CANARY')) "first=$firstAppendBytes second=$secondAppendBytes msgs=$(@($curBig.messages).Count)"
}

if (Test-Only 'bounded') {
    $script:OrchCodexStats = [pscustomobject]@{ TranscriptBytesRead = [long]0; TranscriptHeadBytesRead = [long]0; IndexBytesRead = [long]0; CacheHits = 0; CacheMisses = 0; Rows = 0; SkippedNoRollout = 0; ReaderErrors = 0 }
    $r = Read-OrchCodexRollout -Path $fx.BigRollout
    Check 'a multi-megabyte rollout is read within the head+tail bound' ([bool]$r.ok -and [long]$script:OrchCodexStats.TranscriptBytesRead -le 1100000) "bytes=$($script:OrchCodexStats.TranscriptBytesRead)"
    Check 'the bounded read still carries the answer' ($null -ne $r.record -and (@($r.record.messages | ForEach-Object { $_.text }) -join ' ').Contains('Large fixture answer.'))
}

if (Test-Only 'provider') {
    $rows = @((Get-OrchCodexChatRows -StateRoot $state -RepoPrefix 'A:\Zombera').rows)
    $cur = Get-CodexRow $rows $fx.Current
    $titleOnly = [ordered]@{ name = 'x'; title = 'Claude and DeepSeek notes'; carrier = 'codex'; model = '' }
    $claudeTitle = [ordered]@{ name = 'y'; title = 'DeepSeek notes'; carrier = 'claude'; model = 'claude-opus' }
    Check 'an explicit codex carrier wins over Claude/DeepSeek words in the title' ((Get-OrchChatDriver $titleOnly) -eq 'codex')
    Check 'an explicit claude carrier wins over a DeepSeek word in the title' ((Get-OrchChatDriver $claudeTitle) -eq 'claude')
    $tree = @(New-OrchChatTree -Infos @($cur, [ordered]@{ name = 'grandplan'; title = 'Grand Orchestrator'; carrier = 'claude' }))
    $node = @($tree | Where-Object { [string]$_.name -eq [string]$cur.name })
    Check 'the tree carries driver=codex for the Codex row' ($node.Count -eq 1 -and [string]$node[0].driver -eq 'codex') "driver=$($node[0].driver)"
    $mark = Get-OrchUsageProviderMark 'codex'
    Check 'the server provider mark uses the exact accessible Codex logo asset' ($mark.Contains('driver-codex') -and $mark.Contains('provider-codex') -and $mark.Contains('aria-label="Codex"') -and -not $mark.Contains('<svg'))
    $codexUri = Get-OrchUsageLogoDataUri 'codex-logo-64'
    $codexBytes = [IO.File]::ReadAllBytes((Join-Path $labRoot 'scripts\orch\assets\codex-logo-64.png'))
    $codexExpectedUri = 'data:image/png;base64,' + [Convert]::ToBase64String($codexBytes)
    $providerCss = Get-OrchUsageChatProviderCss
    Check 'the self-contained page CSS embeds the copied Codex PNG and class mapping' ($codexUri -eq $codexExpectedUri -and $providerCss.Contains('--provider-codex:url(' + $codexUri + ')') -and $providerCss.Contains('.provider-mark.provider-codex{background-image:var(--provider-codex)}'))
    $orchUri = Get-OrchUsageLogoDataUri 'orch-icon-64'
    Check 'the self-contained page CSS maps system root marks to the existing game icon' ($providerCss.Contains('--provider-orch:url(' + $orchUri + ')') -and $providerCss.Contains('.provider-mark.provider-root{background-image:var(--provider-orch)}'))
    Check 'the existing Claude mark is unchanged' ((Get-OrchUsageProviderMark 'claude').Contains('driver-claude'))

    $row = [ordered]@{
        name = [string]$cur.name; title = [string]$cur.title; state = 'working'; carrier = 'codex'; driver = 'codex'
        lastUtc = [string]$cur.lastActivityUtc; depth = 1; parent = 'grandplan'; address = 'codex-orch'
        tokens = [long]$cur.tokens; tokensKnown = $true; model = [string]$cur.model; sessionId = [string]$cur.sessionId
        status = [string]$cur.status
    }
    $info = [ordered]@{ $row.name = [ordered]@{ branch = ''; address = 'codex-orch'; codexModel = 'gpt-6.2-astra'; tokens = 400; tokensKnown = $true; labs = @(); runs = @(); bookings = @(); questions = @(); next = ''; waitingOn = '' } }
    $threads = [ordered]@{}
    $threads[$row.name] = @(
        [ordered]@{ id = 'm1'; from = 'user'; text = 'fixture question'; utc = '2026-11-07T10:00:03Z' },
        [ordered]@{ id = 'm2'; from = 'codex'; text = 'fixture answer'; utc = '2026-11-07T10:00:08Z' },
        [ordered]@{ id = 'm3'; from = 'system'; provider = 'codex'; sourceTitle = 'delegated Codex source'; sourceChat = 'codex-orch'; text = 'root feed update'; utc = '2026-11-07T10:00:09Z' }
    )
    $chat = [ordered]@{
        sidebar = @([ordered]@{ group = 'Grand Orchestrator'; rows = @($row) }); board = @($row)
        info = $info; threads = $threads; selected = $row.name; serverMode = $true; mode = 'claude'; chatsError = ''
    }
    $html = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = $chat }) -IncludeData
    Check 'the server sidebar/tree shows the Codex carrier and mark' (($html.Contains('chat-carrier codex') -or $html.Contains('chat-provider codex')) -and $html.Contains('driver-codex') -and $html.Contains('aria-label="Codex"')) "carrier=$($html.Contains('chat-provider codex')) driver=$($html.Contains('driver-codex')) aria=$($html.Contains('aria-label=\"Codex\"'))"
    Check 'the server messages path renders from-codex' ($html.Contains('chat-msg from-codex') -and $html.Contains('data-driver="codex"'))
    $systemAt = $html.IndexOf('<div class="chat-msg from-system"')
    $systemHeadEnd = if ($systemAt -ge 0) { $html.IndexOf('</div>', $systemAt) } else { -1 }
    $systemHead = if ($systemHeadEnd -gt $systemAt) { $html.Substring($systemAt, $systemHeadEnd - $systemAt) } else { '' }
    Check 'system feed messages use the existing Grand Orchestrator game mark' ($systemHead.Contains('provider-root') -and $systemHead.Contains('aria-label="Grand Orchestrator"')) $systemHead
    Check 'root feed delegated Codex source places its own mark immediately before Codex label' ($systemHead.Contains('</span></span><span class="chat-feed-provider codex">Codex · delegated Codex source</span>')) $systemHead
    Check 'the server rail shows address/model/tokens' ($html.Contains('codex-orch') -and $html.Contains('gpt-6.2-astra') -and $html.Contains('400'))
    $codexMenu = Get-OrchUsageChatActionMenuHtml 'x' $true 'codex'
    Check 'the server Codex menu offers only queued Send' ($codexMenu.Contains('data-chat-action="chat-send"') -and -not $codexMenu.Contains('chat-handoff') -and -not $codexMenu.Contains('chat-pause') -and -not $codexMenu.Contains('chat-resume'))
    $js = Get-OrchUsageChatScript
    Check 'the browser path knows Codex and filters to its supported actions' ($js.Contains('driverName') -and $js.Contains('function actionsForDriver') -and $js.Contains('if(d==="codex"){return [ACTIONS[0]];}') -and $js.Contains('Codex'))
    Check 'the browser redraw uses the game mark for system rows and Codex mark before its source label' ($js.Contains('providerMark(driver,from==="system"||from==="grandplan")') -and $js.Contains('if(feedProvider==="codex"){head.appendChild(providerMark(feedProvider));}') -and $js.Contains('providerLabel=feedProvider==="codex"?"Codex":feedProvider'))
    Check 'the browser path uses the Codex image class when the logo asset exists' ((Get-OrchUsageProviderLogoFlagsJson).Contains('"codex":true') -and $js.Contains('driver === "codex" && FLAGS.codex !== false') -and $js.Contains('provider-logo provider-codex'))
}

if (Test-Only 'missing') {
    $saved = $env:ORCH_TEST_CODEX_ROOT
    $env:ORCH_TEST_CODEX_ROOT = Join-Path $state 'does-not-exist'
    $read = Get-OrchChatRows -StateRoot $state
    Check 'missing Codex does not hide the Claude row' (@($read | Where-Object { [string]$_.carrier -eq 'claude' }).Count -ge 1) "rows=$(@($read).Count)"
    Check 'missing Codex is not a visible error' ([string]::IsNullOrWhiteSpace([string]$script:OrchChatCodexError)) "error=$($script:OrchChatCodexError)"
    $env:ORCH_TEST_CODEX_ROOT = $saved

    $fs = [IO.File]::Open($fx.IndexPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
    try {
        $read2 = Get-OrchChatRows -StateRoot $state
        Check 'a locked Codex index leaves the Claude row visible' (@($read2 | Where-Object { [string]$_.carrier -eq 'claude' }).Count -ge 1) "rows=$(@($read2).Count)"
        Check 'a genuine Codex reader error uses the visible error field' (-not [string]::IsNullOrWhiteSpace([string]$script:OrchChatCodexError)) "error=$($script:OrchChatCodexError)"
        $failedClosed = $false
        $message = ''
        try { $null = Invoke-OrchChatAction -Action 'chat-pause' -Body ([pscustomobject]@{ name = 'continue-zombera-orch-lab-handoff' }) -Root $state } catch { $failedClosed = $true; $message = $_.Exception.Message }
        Check 'an unavailable Codex source fails chat control closed' ($failedClosed -and $message.Contains('identity unavailable')) "message=$message"
    } finally { $fs.Dispose() }

    $rolloutLock = [IO.File]::Open($fx.CurrentRollout, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
    try {
        $lockedRead = Get-OrchCodexChatRows -StateRoot (Join-Path $state 'locked-rollout') -RepoPrefix 'A:\Zombera'
        Check 'a locked rollout is visible as a Codex reader error' (-not [string]::IsNullOrWhiteSpace([string]$lockedRead.error)) "error=$($lockedRead.error)"
        Check 'a locked rollout does not hide the other Codex rows' (@($lockedRead.rows | Where-Object { [string]$_.sessionId -eq $fx.Rename }).Count -eq 1) "rows=$(@($lockedRead.rows).Count)"
    } finally { $rolloutLock.Dispose() }
}

if (Test-Only 'mail') {
    # The suite must not write user.say. Stub the recorder in this test scope; the queued
    # mail/thread path below is the production path under test.
    $script:userSayCalls = 0
    function Invoke-UserSay {
        param($Parsed, [string] $Root, [string] $Actor)
        $script:userSayCalls++
        return [pscustomobject]@{ Data = [pscustomobject]@{ seq = $script:userSayCalls } }
    }
    $rows = @((Get-OrchChatRows -StateRoot $state))
    $cur = @($rows | Where-Object { [string]$_.sessionId -eq $fx.Current })[0]
    $send = Send-OrchCodexChatMail -Root $state -Name ([string]$cur.name) -Address 'codex-orch' -Text 'queued fixture message'
    $inbox = @(Get-ChildItem -LiteralPath (Join-Path $state 'mail\codex-orch\inbox') -File -Filter '*.json' -ErrorAction SilentlyContinue)
    $delivered = @(Get-ChildItem -LiteralPath (Join-Path $state 'mail\codex-orch\delivered') -File -Filter '*.json' -ErrorAction SilentlyContinue)
    Check 'Codex Send writes one queued inbox message' ($inbox.Count -eq 1 -and $delivered.Count -eq 0) "inbox=$($inbox.Count) delivered=$($delivered.Count)"
    Check 'the recorded delivery is queued, not delivered' ([string]$send.status -eq 'queued') "status=$($send.status)"
    $thread = @(Read-OrchThreadMessages -Root $state -Name ([string]$cur.name))
    Check 'the thread message exists with queued delivery' ($thread.Count -ge 1 -and [string]$thread[0].delivery -eq 'queued') "messages=$($thread.Count)"
    $action = Invoke-OrchChatAction -Action 'chat-send' -Body ([pscustomobject]@{ name = [string]$cur.name; text = 'action fixture message' }) -Root $state
    Check 'the chat action routes Codex Send to codex-orch' ([string]$action.to -eq 'codex-orch' -and [string]$action.status -eq 'queued') "to=$($action.to) status=$($action.status)"
    $serveSend = Invoke-OrchServeChatSend -Body ([pscustomobject]@{ name = [string]$cur.name; text = 'serve fixture message'; route = 'auto' }) -Root $state
    Check 'the served Send path routes Codex to codex-orch, not the title slug' ([string]$serveSend.to -eq 'codex-orch') "to=$($serveSend.to)"
    $serveInbox = @(Get-ChildItem -LiteralPath (Join-Path $state 'mail\codex-orch\inbox') -File -Filter '*.json' -ErrorAction SilentlyContinue)
    Check 'the served Send path leaves a queued message at codex-orch' ($serveInbox.Count -ge 1) "inbox=$($serveInbox.Count)"
    # A legacy DeepSeek session in the address must not let a Codex-targeted message wake dsh.
    Set-OrchMailSession $state 'codex-orch' ([ordered]@{ sessionId = 'legacy-deepseek-session'; labRoot = $state; workDir = $state; lastRunDir = ''; lastExit = 0 })
    $inboxBefore = @(Get-ChildItem -LiteralPath (Join-Path $state 'mail\codex-orch\inbox') -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
    $resume = Resume-OrchMailAddress $state 'codex-orch'
    $inboxAfter = @(Get-ChildItem -LiteralPath (Join-Path $state 'mail\codex-orch\inbox') -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
    $deliveredAfter = @(Get-ChildItem -LiteralPath (Join-Path $state 'mail\codex-orch\delivered') -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
    Check 'a legacy DeepSeek session cannot resume a Codex address' ([string]$resume -eq 'codex queued') "resume=$resume"
    Check 'Codex-targeted mail stays queued when no Codex consumer exists' ($inboxAfter -eq $inboxBefore -and $deliveredAfter -eq 0) "before=$inboxBefore after=$inboxAfter delivered=$deliveredAfter"
    $mailDeliver = Invoke-OrchMailDeliver -Root $state -To 'codex-orch'
    Check 'the mailbox runner reports Codex as queued, never woken' ((@($mailDeliver.Text) -join ' ').Contains('codex queued')) "text=$($mailDeliver.Text)"
    $threw = $false
    try { $null = Invoke-OrchChatAction -Action 'chat-pause' -Body ([pscustomobject]@{ name = [string]$cur.name }) -Root $state } catch { $threw = $true }
    Check 'Pause is refused for a Codex row instead of using a Claude path' ($threw)
    foreach ($act in @('chat-handoff', 'chat-resume')) {
        $refused = $false
        try { $null = Invoke-OrchChatAction -Action $act -Body ([pscustomobject]@{ name = [string]$cur.name }) -Root $state } catch { $refused = $true }
        Check ("$act is refused for a Codex row") ($refused)
    }
    $servePause = $false
    try { $null = Invoke-OrchServeChatPause -Body ([pscustomobject]@{ name = [string]$cur.name }) -Root $state } catch { $servePause = $true }
    Check 'the served Pause path refuses a Codex row' ($servePause)
    $eventsText = Read-JsonText (Join-Path $state 'events.jsonl')
    Check 'the send path calls the user.say seam while the test stub writes no event' ($script:userSayCalls -ge 3 -and -not $eventsText.Contains('"user.say"')) "calls=$($script:userSayCalls)"
    $mailText = Read-JsonText (Join-Path $labRoot 'scripts\orch\OrchCodexMail.ps1')
    Check 'the Codex mail module starts no process' (-not $mailText.Contains('Start-Process') -and -not $mailText.Contains('Invoke-DeepSeek'))
    Check 'the production Codex mail path still calls the user.say seam' ($mailText.Contains('Invoke-UserSay'))
}

if (Test-Only 'attribution') {
    $runBase = Join-Path $state 'bridge'
    $run1 = Join-Path $runBase '20261107-110000-1111'
    $run2 = Join-Path $runBase '20261107-110100-2222'
    foreach ($r in @($run1, $run2)) { $null = New-Item -ItemType Directory -Path $r -Force }
    [IO.File]::WriteAllText((Join-Path $run1 'task.txt'), '# DeepSeek implementer fixture', (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run1 'summary.txt'), "provider: deepseek`nexit: 0`n", (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run1 'final.txt'), 'deepseek fixture final', (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run1 'address.txt'), 'codex-orch', (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run1 'provider.txt'), 'deepseek', (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run2 'task.txt'), '# Codex headless fixture', (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run2 'summary.txt'), "provider: codex`nexit: 0`n", (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run2 'final.txt'), 'codex fixture final', (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run2 'address.txt'), 'codex-orch', (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run2 'provider.txt'), 'codex', (New-Object Text.UTF8Encoding($false)))
    $codexRow = [pscustomobject]@{
        name = 'continue-zombera-orch-lab-handoff'; title = 'Continue Zombera orch lab handoff'; carrier = 'codex'; driver = 'codex'
        address = 'codex-orch'; sessionId = $fx.Current; cliSessionId = ''; state = 'working'; model = 'gpt-6.2-astra'
        isArchived = $false; spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''
    }
    $deep = Get-OrchChatDeepSeekRows -Root $state -Rows @($codexRow) -Max 50 -IncludeOlder
    $runRows = @($deep.rows | Where-Object { [string]$_.kind -eq 'bridge' })
    $deepRun = @($runRows | Where-Object { [string]$_.title -like '*DeepSeek implementer fixture*' })
    $codexRun = @($runRows | Where-Object { [string]$_.title -like '*Codex headless fixture*' })
    Check 'the DeepSeek bridge run is parented to the Codex row' ($deepRun.Count -eq 1 -and [string]$deepRun[0].parent -eq 'continue-zombera-orch-lab-handoff') "parent=$($deepRun[0].parent)"
    Check 'DeepSeek implementer work stays labelled DeepSeek' ($deepRun.Count -eq 1 -and [string]$deepRun[0].carrier -eq 'deepseek') "carrier=$($deepRun[0].carrier)"
    Check 'a Codex bridge run is labelled Codex' ($codexRun.Count -eq 1 -and [string]$codexRun[0].carrier -eq 'codex') "carrier=$($codexRun[0].carrier)"
    $payload = Get-OrchServeThreadPayload -Root $state -Query @{ name = 'continue-zombera-orch-lab-handoff'; last = '20' }
    $payloadText = (@($payload.messages) | ForEach-Object { [string]$_.text }) -join "`n"
    Check 'the thread payload merges actual Codex rollout messages, not just mail text' ($payloadText.Contains('BOUNDED_APPEND_CANARY') -or $payloadText.Contains('Done: bridge fixture checked.') -or $payloadText.Contains('NO_ID_TWO_CANARY')) "messages=$(@($payload.messages).Count)"
}

if (Test-Only 'cacheversion') {
    $cvState = Join-Path $state 'cacheversion'
    $usageDir = Join-Path $cvState 'usage'
    $null = New-Item -ItemType Directory -Path $usageDir -Force
    $oldCache = [ordered]@{ version = 1; sessions = [ordered]@{ 'old' = [ordered]@{ messages = @([ordered]@{ text = 'HIDDEN_CHANNEL_CANARY' }) } } }
    [IO.File]::WriteAllText((Join-Path $usageDir 'codex-chats-cache.json'), (ConvertTo-Json $oldCache -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
    $read = Get-OrchCodexChatRows -StateRoot $cvState -RepoPrefix 'A:\Zombera'
    $cacheText = Read-JsonText (Join-Path $usageDir 'codex-chats-cache.json')
    Check 'an old cache schema is discarded and rebuilt' ($cacheText.Contains('"version":3') -and -not $cacheText.Contains('HIDDEN_CHANNEL_CANARY')) "cache=$cacheText"
    Check 'the rebuilt cache still returns the fixture rows' (@($read.rows).Count -eq 3) "rows=$(@($read.rows).Count)"
    # Same cache file identity, version2: the version gate must discard/backfill it.
    $v2Cache = [ordered]@{ version = 2; sessions = [ordered]@{ 'old' = [ordered]@{ messages = @([ordered]@{ text = 'HIDDEN_V2_CANARY' }) } } }
    [IO.File]::WriteAllText((Join-Path $usageDir 'codex-chats-cache.json'), (ConvertTo-Json $v2Cache -Depth 8 -Compress), (New-Object Text.UTF8Encoding($false)))
    $read2 = Get-OrchCodexChatRows -StateRoot $cvState -RepoPrefix 'A:\Zombera'
    $cacheText2 = Read-JsonText (Join-Path $usageDir 'codex-chats-cache.json')
    Check 'a version2 cache with the same path is discarded and backfilled' ($cacheText2.Contains('"version":3') -and -not $cacheText2.Contains('HIDDEN_V2_CANARY') -and @($read2.rows).Count -eq 3) "rows=$(@($read2.rows).Count)"
}

if (Test-Only 'complete') {
    $cvState = Join-Path $state 'complete'
    $before = Get-OrchCodexChatRows -StateRoot $cvState -RepoPrefix 'A:\Zombera'
    $curBefore = Get-CodexRow @($before.rows) $fx.Current
    $line = New-CodexFixtureLine ([ordered]@{ timestamp = '2026-11-07T10:30:00.000Z'; ordinal = 94; type = 'event_msg'; payload = [ordered]@{ type = 'task_complete'; last_agent_message = 'unterminated complete' } })
    [IO.File]::AppendAllText($fx.CurrentRollout, $line, (New-Object Text.UTF8Encoding($false)))
    $partial = Get-OrchCodexChatRows -StateRoot $cvState -RepoPrefix 'A:\Zombera'
    $curPartial = Get-CodexRow @($partial.rows) $fx.Current
    Check 'an unterminated task_complete is not processed' ([int]$curPartial.turns -eq [int]$curBefore.turns) "before=$($curBefore.turns) partial=$($curPartial.turns)"
    [IO.File]::AppendAllText($fx.CurrentRollout, "`n", (New-Object Text.UTF8Encoding($false)))
    $after = Get-OrchCodexChatRows -StateRoot $cvState -RepoPrefix 'A:\Zombera'
    $curAfter = Get-CodexRow @($after.rows) $fx.Current
    Check 'the task_complete is processed exactly once after its newline arrives' ([int]$curAfter.turns -eq ([int]$curBefore.turns + 1)) "before=$($curBefore.turns) after=$($curAfter.turns)"
}

if (Test-Only 'duplicate') {
    $dupDir = Join-Path $state 'duplicate'
    $fx2 = New-CodexChatFixture $dupDir
    $dupId = '01a0f0f0-1111-2222-3333-444444444444'
    $dupRollout = New-CodexRollout $fx2.CodexHome $dupId 'A:\Zombera' 'Continue Zombera orch lab handoff' 'gpt-6.2-astra' 'Duplicate title question.' 'DUPLICATE_TITLE_CANARY' 'idle' 7
    Add-CodexFixtureLine $fx2.IndexPath ([ordered]@{ id = $dupId; thread_name = 'Continue Zombera orch lab handoff'; updated_at = '2026-11-07T11:00:00Z' })
    $savedRoot = $env:ORCH_TEST_CODEX_ROOT
    $env:ORCH_TEST_CODEX_ROOT = $fx2.CodexHome
    try {
        $rows = @(Get-OrchChatRows -StateRoot $dupDir)
        $codexRows = @($rows | Where-Object { [string]$_.carrier -eq 'codex' -and [string]$_.title -eq 'Continue Zombera orch lab handoff' })
        $unique = @($codexRows | Where-Object { [string]$_.sessionId -eq $dupId })[0]
        $names = @($codexRows | ForEach-Object { [string]$_.name })
        Check 'duplicate Codex titles receive unique merged sidebar names' ($codexRows.Count -eq 2 -and @($names | Select-Object -Unique).Count -eq 2) "names=$($names -join ',')"
        $thread = Get-OrchCodexThreadMessages -StateRoot $dupDir -Name ([string]$unique.name)
        Check 'the unique sidebar name resolves to its own Codex thread' ([bool]$thread.found -and ((@($thread.messages) | ForEach-Object { $_.text }) -join ' ').Contains('DUPLICATE_TITLE_CANARY')) "found=$($thread.found) msgs=$(@($thread.messages).Count)"
    } finally { $env:ORCH_TEST_CODEX_ROOT = $savedRoot }
}

if (Test-Only 'index') {
    $dir = Join-Path $state 'indexcase'
    $fx2 = New-CodexChatFixture $dir
    $savedRoot = $env:ORCH_TEST_CODEX_ROOT
    $env:ORCH_TEST_CODEX_ROOT = $fx2.CodexHome
    try {
        $original = @([IO.File]::ReadAllLines($fx2.IndexPath))
        $lines = New-Object System.Collections.Generic.List[string]
        for ($i = 0; $i -lt 30000; $i++) {
            $lines.Add((New-CodexFixtureLine ([ordered]@{ id = ('pad-{0:d5}' -f $i); thread_name = 'padding'; updated_at = '2026-09-01T00:00:00Z' })))
        }
        foreach ($line in $original) { $lines.Add($line) }
        $lines.Add((New-CodexFixtureLine ([ordered]@{ id = $fx2.Current; thread_name = 'Tail title after cap'; updated_at = '2026-11-07T12:00:00Z' })))
        [IO.File]::WriteAllLines($fx2.IndexPath, $lines, (New-Object Text.UTF8Encoding($false)))
        $read = Get-OrchCodexChatRows -StateRoot (Join-Path $state 'indexstate') -RepoPrefix 'A:\Zombera'
        $cur = Get-CodexRow @($read.rows) $fx2.Current
        Check 'a recent index row after the head cap is discovered from the bounded tail' ($null -ne $cur -and [string]$cur.title -eq 'Tail title after cap') "title=$($cur.title) rows=$(@($read.rows).Count)"
        Check 'the index tail read stays bounded' ([long]$script:OrchCodexStats.IndexBytesRead -le 2200000) "indexBytes=$($script:OrchCodexStats.IndexBytesRead)"
    } finally { $env:ORCH_TEST_CODEX_ROOT = $savedRoot }
}

if (Test-Only 'usage') {
    . (Join-Path $labRoot 'scripts\orch\OrchUsageRead.ps1')
    . (Join-Path $labRoot 'scripts\orch\OrchUsageNow.ps1')
    $run = Join-Path $state 'bridge\20261107-120000-3333'
    $null = New-Item -ItemType Directory -Path $run -Force
    [IO.File]::WriteAllText((Join-Path $run 'task.txt'), "# codex usage fixture`n", (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run 'summary.txt'), "provider: codex`nelapsed: 1.0s`nexit: 0`n", (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $run 'provider.txt'), 'codex', (New-Object Text.UTF8Encoding($false)))
    $meta = Get-OrchUsageRunMeta $run
    Check 'a Codex bridge run row reads provider=codex from its run record' ([string]$meta.Provider -eq 'codex' -and [string]$meta.Status -eq 'pass') "provider=$($meta.Provider) status=$($meta.Status)"
    $deepRun = Join-Path $state 'bridge\20261107-120100-4444'
    $null = New-Item -ItemType Directory -Path $deepRun -Force
    [IO.File]::WriteAllText((Join-Path $deepRun 'task.txt'), "# deepseek usage fixture`n", (New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $deepRun 'summary.txt'), "exit: 0`n", (New-Object Text.UTF8Encoding($false)))
    $deepMeta = Get-OrchUsageRunMeta $deepRun
    Check 'a run without a provider record still defaults to DeepSeek' ([string]$deepMeta.Provider -eq 'deepseek') "provider=$($deepMeta.Provider)"
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Fixtures: $state"
foreach ($n in $envNames) {
    if ($null -eq $savedEnv[$n]) { Remove-Item ("Env:\" + $n) -ErrorAction SilentlyContinue }
    else { Set-Item ("Env:\" + $n) $savedEnv[$n] }
}
if ($script:failures -gt 0) { exit 1 }
exit 0
