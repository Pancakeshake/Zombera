# Generated-Chat ask-card checks. Fake DOM/fetch only; no browser, network or live state.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$outRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-ask-page-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $outRoot -Force
. (Join-Path $PSScriptRoot 'ChatViewFixture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
$data = New-OrchChatViewFixture -ServerMode
$ask = [ordered]@{ id = 'ask-1'; question = 'Ship the release?'; context = 'release gate'; options = @('Yes', 'No'); gated = $false; from = 'claude' }
$askMessage = [ordered]@{
    id = 'gp-ask-1'; utc = '2030-01-01T00:00:00Z'; from = 'claude'; route = 'ask'; text = $ask.question
    runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = 'ask:ask-1'; ask = $ask
}
$data.chat.threads.grandplan = @($data.chat.threads.grandplan) + @($askMessage)
$jsPath = Join-Path $outRoot 'generated-chat.js'
$dataPath = Join-Path $outRoot 'chat-data.json'
[IO.File]::WriteAllText($jsPath, (Get-OrchUsageChatScript), (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText($dataPath, (ConvertTo-Json -InputObject $data -Depth 40 -Compress), (New-Object Text.UTF8Encoding($false)))

# Negative control: the HEAD Chat script and its unchanged siblings, beside a temp copy.
$baselineDir = Join-Path $outRoot 'baseline'
$null = New-Item -ItemType Directory -Path $baselineDir -Force
$dependencies = @(
    'OrchUsagePageChatSidebarScript.ps1',
    'OrchUsagePageChatLogosScript.ps1',
    'OrchUsagePageChatRailScript.ps1',
    'OrchUsagePageChatMediaScript.ps1',
    'OrchUsagePageChatComposerScript.ps1',
    'OrchUsagePageChatProgressScript.ps1',
    'OrchUsagePageChatDate.ps1',
    'OrchUsagePageChatResultCardsScript.ps1',
    'OrchUsagePageChatSearchScript.ps1'
)
foreach ($dependency in $dependencies) {
    Copy-Item -LiteralPath (Join-Path $labRoot ('scripts\orch\' + $dependency)) -Destination $baselineDir
}
$baselineFile = Join-Path $baselineDir 'OrchUsagePageChatScript.ps1'
$baselineText = (& git -C $labRoot show 'HEAD:scripts/orch/OrchUsagePageChatScript.ps1') -join "`r`n"
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($baselineText)) { throw 'could not read the baseline Chat script from git' }
[IO.File]::WriteAllText($baselineFile, $baselineText + "`r`n", (New-Object Text.UTF8Encoding($false)))
$baselineJs = Join-Path $outRoot 'baseline-generated-chat.js'
$baselineLoader = Join-Path $baselineDir 'Load-Baseline.ps1'
$loaderText = @'
$ErrorActionPreference = 'Stop'
# The baseline copy deliberately omits the ask sibling; HEAD's Chat script still carries
# its placeholder, so declare the ask-free baseline instead of failing the loader.
function Get-OrchUsageChatAskScript {{ return '' }}
. '{0}'
[IO.File]::WriteAllText('{1}', (Get-OrchUsageChatScript), (New-Object Text.UTF8Encoding($false)))
'@ -f $baselineFile, $baselineJs
[IO.File]::WriteAllText($baselineLoader, $loaderText, (New-Object Text.UTF8Encoding($false)))
& powershell -NoProfile -ExecutionPolicy Bypass -File $baselineLoader
if ($LASTEXITCODE -ne 0 -or -not [IO.File]::Exists($baselineJs)) { throw "baseline Chat script generation failed (exit $LASTEXITCODE)" }

$nodeOut = @(& node (Join-Path $PSScriptRoot 'ChatAsk.fixture.js') $jsPath $dataPath $baselineJs 2>&1)
$code = $LASTEXITCODE
$text = $nodeOut -join "`n"
[IO.File]::WriteAllText((Join-Path $outRoot 'node-output.txt'), $text, (New-Object Text.UTF8Encoding($false)))
Write-Output $text
if ($code -ne 0) { throw "Chat ask page fixture failed (exit $code)" }
if ($text -notmatch 'negative control: baseline card=False') { throw 'the baseline rendered an ask card' }
if ($text -notmatch 'chat ask page: (\d+) passed, 0 failed') { throw 'the fixture did not report zero failures' }
Write-Host ''
Write-Host ('chat ask page: ' + $Matches[1] + ' passed, 0 failed. Evidence: ' + $outRoot)
