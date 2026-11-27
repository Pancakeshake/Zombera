# Test-ChatPostGenMs.ps1 - generated Chat genMs line: number only, comma grouped, after the figure.
# Windows PowerShell 5.1 only. Fake DOM only; no browser or live state.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$outRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-post-genms-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $outRoot -Force
. (Join-Path $PSScriptRoot 'ChatViewFixture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatCss.ps1')
$data = New-OrchChatViewFixture -ServerMode
$jsPath = Join-Path $outRoot 'generated-chat.js'
$dataPath = Join-Path $outRoot 'chat-data.json'
[IO.File]::WriteAllText($jsPath, (Get-OrchUsageChatScript), (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText($dataPath, (ConvertTo-Json -InputObject $data -Depth 40 -Compress), (New-Object Text.UTF8Encoding($false)))

# Negative control: regenerate the Chat JS from HEAD. The media script and the
# fingerprint both move in this change, so both are restored to HEAD.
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
    'OrchUsagePageChatSearchScript.ps1',
    'OrchUsagePageChatAskScript.ps1'
)
foreach ($dependency in $dependencies) {
    Copy-Item -LiteralPath (Join-Path $labRoot ('scripts\orch\' + $dependency)) -Destination $baselineDir
}
foreach ($name in @('OrchUsagePageChatScript.ps1', 'OrchUsagePageChatMediaScript.ps1')) {
    $baselineText = (& git -C $labRoot show ('HEAD:scripts/orch/' + $name)) -join "`r`n"
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($baselineText)) { throw ('could not read the baseline ' + $name + ' from git') }
    [IO.File]::WriteAllText((Join-Path $baselineDir $name), $baselineText + "`r`n", (New-Object Text.UTF8Encoding($false)))
}
$baselineJs = Join-Path $outRoot 'baseline-generated-chat.js'
$baselineLoader = Join-Path $baselineDir 'Load-Baseline.ps1'
$loaderText = @'
$ErrorActionPreference = 'Stop'
. '{0}'
[IO.File]::WriteAllText('{1}', (Get-OrchUsageChatScript), (New-Object Text.UTF8Encoding($false)))
'@ -f (Join-Path $baselineDir 'OrchUsagePageChatScript.ps1'), $baselineJs
[IO.File]::WriteAllText($baselineLoader, $loaderText, (New-Object Text.UTF8Encoding($false)))
& powershell -NoProfile -ExecutionPolicy Bypass -File $baselineLoader
if ($LASTEXITCODE -ne 0 -or -not [IO.File]::Exists($baselineJs)) { throw "baseline Chat script generation failed (exit $LASTEXITCODE)" }

$nodeOut = @(& node (Join-Path $PSScriptRoot 'ChatPostGenMs.fixture.js') $jsPath $dataPath $baselineJs 2>&1)
$code = $LASTEXITCODE
$text = $nodeOut -join "`n"
[IO.File]::WriteAllText((Join-Path $outRoot 'node-output.txt'), $text, (New-Object Text.UTF8Encoding($false)))
Write-Output $text
if ($code -ne 0) { throw "Chat genMs fixture failed (exit $code)" }
if ($text -notmatch '"status":"PASS"') { throw 'the genMs fixture did not report PASS' }
if ($text -notmatch 'negative control: baseline gen-line=False') { throw 'negative control did not show the baseline without a gen line' }

$css = Get-OrchUsageChatCss
$cssRule = '.chat-media-gen{color:var(--green);font-size:11px;margin-top:3px;overflow-wrap:anywhere}'
if (-not $css.Contains($cssRule)) { throw 'generated CSS has no .chat-media-gen with var(--green)' }
$style = [IO.File]::ReadAllText((Join-Path $labRoot 'scripts\orch\OrchUsagePageStyle.ps1'))
if ([regex]::Matches($style, '--green:').Count -lt 2) { throw '--green is not defined for both themes' }
Write-Host "chat post genms: PASS. Evidence: $outRoot"
