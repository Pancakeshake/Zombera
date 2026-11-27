# Build-CodexChatPreview.ps1 - isolated Codex chat preview from the synthetic fixture.
# Writes only under this lab's artifacts\preview. No live Codex root, no model.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot 'CodexChatFixture.ps1')
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$state = Join-Path (Join-Path $labRoot 'test-state') ('codex-preview-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $state -Force
$fx = New-CodexChatFixture $state
$env:ORCH_TEST_CODEX_ROOT = $fx.CodexHome
. (Join-Path $labRoot 'scripts\orch\OrchChats.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatTopicsScript.ps1')
if (-not (Get-Command Get-OrchUsageIconCss -ErrorAction SilentlyContinue)) { function Get-OrchUsageIconCss { return '' } }
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageStyle.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChats.ps1')
$rows = @((Get-OrchCodexChatRows -StateRoot $state -RepoPrefix 'A:\Zombera').rows)
$cur = @($rows | Where-Object { $_.sessionId -eq $fx.Current })[0]
$row = [ordered]@{
    name = [string]$cur.name; title = [string]$cur.title; state = 'working'; carrier = 'codex'; driver = 'codex'
    lastUtc = [string]$cur.lastActivityUtc; depth = 1; parent = 'grandplan'; address = 'codex-orch'
    tokens = [long]$cur.tokens; tokensKnown = $true; model = [string]$cur.model; sessionId = [string]$cur.sessionId
    status = [string]$cur.status
}
$gp = [ordered]@{ name = 'grandplan'; title = 'Grand Orchestrator'; state = 'idle'; carrier = 'claude'; driver = 'claude'; lastUtc = ''; depth = 0; parent = '' }
$info = [ordered]@{
    $row.name = [ordered]@{ branch = ''; address = 'codex-orch'; codexModel = [string]$cur.model; tokens = [long]$cur.tokens; tokensKnown = $true; labs = @('A:\ZomberaTemp\orch-lab-t25-codex'); runs = @(); bookings = @(); questions = @(); next = ''; waitingOn = '' }
    grandplan = [ordered]@{ branch = ''; labs = @(); runs = @(); bookings = @(); questions = @(); next = ''; waitingOn = '' }
}
$threads = [ordered]@{}
$threads[$row.name] = @($cur.messages)
$chat = [ordered]@{
    sidebar = @([ordered]@{ group = 'Grand Orchestrator'; rows = @($gp, $row) }); board = @($row)
    info = $info; threads = $threads; selected = $row.name; serverMode = $false; mode = 'claude'; chatsError = ''; codexError = ''
}
$section = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = $chat }) -IncludeData
$css = [string]$script:OrchUsagePageCss + [string]$script:OrchUsageChatsCss
$js = (Get-OrchUsageChatScript) + "`r`n" + (Get-OrchUsageChatTopicsScript)
$html = '<!doctype html><html lang="en"><head><meta charset="utf-8"><title>T25 chat layout preview</title><style>' + $css + '</style></head><body class="tab-chat"><div class="wrap"><main>' + $section + '</main></div><script>' + $js + '</script></body></html>'
$outDir = Join-Path $labRoot 'artifacts\preview'
$null = New-Item -ItemType Directory -Path $outDir -Force
$out = Join-Path $outDir 't25-codex-chat.html'
[IO.File]::WriteAllText($out, $html, (New-Object Text.UTF8Encoding($false)))
Write-Host "preview: $out ($($html.Length) chars)"
