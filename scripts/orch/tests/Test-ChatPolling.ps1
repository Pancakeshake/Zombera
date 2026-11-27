# Full generated-Chat lifecycle checks with fake DOM/fetch; no browser or live state.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$outRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-polling-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $outRoot -Force
. (Join-Path $PSScriptRoot 'ChatViewFixture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
$data = New-OrchChatViewFixture -ServerMode
$jsPath = Join-Path $outRoot 'generated-chat.js'
$dataPath = Join-Path $outRoot 'chat-data.json'
[IO.File]::WriteAllText($jsPath, (Get-OrchUsageChatScript), (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText($dataPath, (ConvertTo-Json -InputObject $data -Depth 40 -Compress), (New-Object Text.UTF8Encoding($false)))
$nodeOut = @(& node (Join-Path $PSScriptRoot 'ChatPollingGenerated.fixture.js') $jsPath $dataPath 2>&1)
$code = $LASTEXITCODE
$text = $nodeOut -join "`n"
[IO.File]::WriteAllText((Join-Path $outRoot 'node-output.txt'), $text, (New-Object Text.UTF8Encoding($false)))
Write-Output $text
if ($code -ne 0) { throw "generated Chat polling fixture failed (exit $code)" }
