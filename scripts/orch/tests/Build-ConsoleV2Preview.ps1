# Build-ConsoleV2Preview.ps1 - isolated synthetic full page with the real client JS.
# No live conversation text, no server, no model. Windows PowerShell 5.1 only.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) { $StateRoot = Join-Path $labRoot 'test-state\preview\console-v2' }
$StateRoot = [IO.Path]::GetFullPath($StateRoot)
if (-not $StateRoot.StartsWith((Join-Path $labRoot 'test-state'), [StringComparison]::OrdinalIgnoreCase)) { throw 'preview path outside test-state' }
$null = New-Item -ItemType Directory -Path (Join-Path $StateRoot 'artifacts') -Force
$png = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=')
$shot = Join-Path $StateRoot 'artifacts\synthetic.png'; [IO.File]::WriteAllBytes($shot, $png)
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatCss.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatTopicsScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeHttp.ps1')
if (-not (Get-Command Get-OrchUsageIconCss -ErrorAction SilentlyContinue)) { function Get-OrchUsageIconCss { return '' } }
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageStyle.ps1')
$media = @([ordered]@{ id = ('c' * 64); kind='image'; placeholder=$false; mime='image/png'; bytes=$png.Length; alt='synthetic fixture image'; caption='synthetic fixture'; source='fixture'; sourceKind='assistant-artifact' })
$ops = [ordered]@{
    unity = [ordered]@{ holder = [ordered]@{ owner='unity-agent'; kind='unity'; booking='slot-a' }; next = [ordered]@{ owner='deepseek-agent'; kind='deepseek' } }
    blender = [ordered]@{ count = 2; basis = 'desktop process activity' }
    balance = [ordered]@{ toppedUp=34.86; currency='USD'; stale=$true }
    weekly = [ordered]@{
        codex = [ordered]@{ available=$true; leftPercent=96; usedPercent=4; freshness='fresh'; source='codex-rollout'; asOfUtc='2026-11-07T16:00:00Z'; stale=$false; windowSlot='primary' }
        claude = [ordered]@{ available=$true; leftPercent=0; usedPercent=100; freshness='manual'; source='user-manual'; asOfUtc='2026-11-07T16:00:00Z'; stale=$false; windowSlot='Weekly · all models' }
    }
    agents = @(
        [ordered]@{ provider='codex'; name='live-chat'; task='synthetic orchestration task'; status='running'; kind='bridge'; verified=$true },
        [ordered]@{ provider='claude'; name='claude-desktop'; task='desktop activity'; status='working (activity)'; kind='activity'; verified=$false }
    )
}
$rows = @(
    [ordered]@{ name='grandplan'; title='Grand Orchestrator'; state='idle'; carrier='claude'; depth=0; parent=''; hasChildren=$true },
    [ordered]@{ name='live-chat'; title='Codex orchestration'; state='working'; carrier='codex'; depth=1; parent='grandplan' },
    [ordered]@{ name='claude-desktop'; title='Claude desktop'; state='working'; carrier='claude'; depth=1; parent='grandplan' }
)
$messages = @(
    [ordered]@{ id='u1'; from='user'; text='synthetic user message'; utc='2026-11-07T15:59:00Z'; route='codex' },
    [ordered]@{ id='f1'; from='system'; text='Codex orchestration · codex: synthetic progress update'; utc='2026-11-07T16:00:00Z'; sourceUtc='2026-11-07T15:58:00Z'; provider='codex'; sourceChat='live-chat'; sourceTitle='Codex orchestration'; ref='live-chat'; media=$media },
    [ordered]@{ id='a1'; from='codex'; text='synthetic final reply'; utc='2026-11-07T16:00:05Z'; route='codex'; media=$media }
)
$chat = [ordered]@{
    generatedUtc = '2026-11-07T16:00:00Z'; serverMode = $false; mode='claude'; root=$StateRoot
    selected='grandplan'; sidebar=@([ordered]@{ group='Grand Orchestrator'; root='grandplan'; rows=$rows })
    info=@{ grandplan=[ordered]@{ branch='main' }; 'live-chat'=[ordered]@{ branch='main' } }
    threads=[ordered]@{ grandplan=$messages }; topics=$null; deepSeekOmitted=0; chatsError=''; codexError=''
    orch=[ordered]@{ ops=$ops; holds=@(); queue=@(); decisions=@(); delegations=@(); fleet=@(); budget='mode=claude' }
}
$html = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat=$chat }) -IncludeData
$css = Get-OrchUsageChatCss
$js = (Get-OrchUsageChatScript) + "`r`n" + (Get-OrchUsageChatTopicsScript)
$page = '<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Console v2 synthetic</title><style>' + $css + '</style></head><body class="tab-chat"><div class="wrap"><div class="tabs" role="tablist"><button type="button" role="tab" id="tab-chat" data-tab="chat" aria-controls="panel-chat" aria-selected="true">Chat</button></div>' + $html + '</div><script>' + $js + '</script></body></html>'
$outDir = Join-Path (Join-Path $labRoot 'test-state') 'preview'; $null = New-Item -ItemType Directory -Path $outDir -Force
$pagePath = Join-Path $outDir 'console-v2.html'; $jsPath = Join-Path $outDir 'console-v2.js'
[IO.File]::WriteAllText($pagePath, $page, (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText($jsPath, $js, (New-Object Text.UTF8Encoding($false)))
# The served initial HTML is the same static page plus the runtime token/mode rewrite.
$previewRoot = Join-Path $StateRoot 'preview-state'; $usageDir = Join-Path $previewRoot 'usage'
$null = New-Item -ItemType Directory -Path $usageDir -Force
[IO.File]::WriteAllText((Join-Path $usageDir 'index.html'), $page, (New-Object Text.UTF8Encoding($false)))
$served = Get-OrchServePageHtml -Root $previewRoot -Token 'preview-token' -Port 12345
$servedPath = Join-Path $outDir 'console-v2-served.html'
[IO.File]::WriteAllText($servedPath, $served, (New-Object Text.UTF8Encoding($false)))
$checks = [ordered]@{
    pageChars = $page.Length; jsChars = $js.Length
    opsFirst = ($page.IndexOf('data-rail="ops"') -lt $page.IndexOf('data-rail="agents"'))
    auditCollapsed = ($page -match '<details[^>]+data-rail="audit"')
    mediaRoute = ($js -match '"/media/"')
    staticHonest = ($page -notmatch '<img[^>]+src="/media/')
    servedMediaPlaceholder = ($served -match 'available when served' -and $served -match ('data-media-id="' + ('c' * 64) + '"'))
    servedSend = ($served -match 'data-chat-mode="server" id="chat-send">Send<' -and $served -match 'data-chat-server="true"' -and $served -notmatch 'id="chat-send">Copy command<')
    noPlaceholder = ($js -notmatch '/\*__ORCH_CHAT_')
    noBase64 = ($html -notmatch 'data:image')
    noExternal = ($page -notmatch '(?i)src="https?://')
}
if (-not ($checks.opsFirst -and $checks.auditCollapsed -and $checks.mediaRoute -and $checks.staticHonest -and
    $checks.servedMediaPlaceholder -and $checks.servedSend -and $checks.noPlaceholder -and $checks.noBase64 -and $checks.noExternal)) {
    throw ('preview checks failed: ' + (ConvertTo-Json $checks -Compress))
}
"preview: $pagePath ($($page.Length) chars)"
"js: $jsPath ($($js.Length) chars)"
(ConvertTo-Json $checks -Compress)
