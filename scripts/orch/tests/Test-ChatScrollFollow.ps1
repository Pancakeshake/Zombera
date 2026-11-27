# Generated-Chat scroll-follow checks. Fake DOM/fetch only; no browser or live state.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$outRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-scroll-follow-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $outRoot -Force
. (Join-Path $PSScriptRoot 'ChatViewFixture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
$data = New-OrchChatViewFixture -ServerMode
$jsPath = Join-Path $outRoot 'generated-chat.js'
$dataPath = Join-Path $outRoot 'chat-data.json'
[IO.File]::WriteAllText($jsPath, (Get-OrchUsageChatScript), (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText($dataPath, (ConvertTo-Json -InputObject $data -Depth 40 -Compress), (New-Object Text.UTF8Encoding($false)))

# Negative control: the HEAD version of the Chat script. Its sibling modules are
# unchanged, so copy them beside the temp script and let a child Windows PowerShell
# dot-source it and emit the generated JS.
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
. '{0}'
[IO.File]::WriteAllText('{1}', (Get-OrchUsageChatScript), (New-Object Text.UTF8Encoding($false)))
'@ -f $baselineFile, $baselineJs
[IO.File]::WriteAllText($baselineLoader, $loaderText, (New-Object Text.UTF8Encoding($false)))
& powershell -NoProfile -ExecutionPolicy Bypass -File $baselineLoader
if ($LASTEXITCODE -ne 0 -or -not [IO.File]::Exists($baselineJs)) { throw "baseline Chat script generation failed (exit $LASTEXITCODE)" }

$nodeOut = @(& node (Join-Path $PSScriptRoot 'ChatScrollFollow.fixture.js') $jsPath $dataPath $baselineJs 2>&1)
$code = $LASTEXITCODE
$text = $nodeOut -join "`n"
[IO.File]::WriteAllText((Join-Path $outRoot 'node-output.txt'), $text, (New-Object Text.UTF8Encoding($false)))
Write-Output $text
if ($code -ne 0) { throw "Chat scroll-follow fixture failed (exit $code)" }
if ($text -notmatch 'negative control: baseline fails late-image=True idle-rebuild=True') {
    throw 'negative control did not show the baseline failing both checks'
}
