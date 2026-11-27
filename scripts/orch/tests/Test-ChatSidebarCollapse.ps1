[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$outRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-sidebar-collapse-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $outRoot -Force
. (Join-Path $PSScriptRoot 'ChatViewFixture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatCss.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
$data = New-OrchChatViewFixture -ServerMode
$jsPath = Join-Path $outRoot 'generated-chat.js'; $dataPath = Join-Path $outRoot 'chat-data.json'; $cssPath = Join-Path $outRoot 'chat.css'
$utf8 = New-Object Text.UTF8Encoding($false)
[IO.File]::WriteAllText($jsPath,(Get-OrchUsageChatScript),$utf8)
[IO.File]::WriteAllText($dataPath,(ConvertTo-Json -InputObject $data -Depth 40 -Compress),$utf8)
[IO.File]::WriteAllText($cssPath,(Get-OrchUsageChatCss),$utf8)
$nodeOut = @(& node (Join-Path $PSScriptRoot 'ChatSidebarCollapse.fixture.js') $jsPath $dataPath $cssPath 2>&1)
$code = $LASTEXITCODE; $text = $nodeOut -join "`n"; Write-Output $text
if ($code -ne 0) { throw "generated Chat sidebar collapse fixture failed (exit $code)" }
