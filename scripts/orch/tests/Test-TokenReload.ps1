# Token-reload checks. Generated JS runs in node with a fake DOM/window; no browser or live state.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$outRoot = Join-Path (Join-Path $labRoot 'test-state') ('token-reload-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $outRoot -Force

if (-not (Test-Path function:Get-OrchUsageTokenReloadScript)) {
    . (Join-Path $labRoot 'scripts\orch\OrchUsagePageTokenReload.ps1')
}
$moduleJs = Join-Path $outRoot 'token-reload.js'
[IO.File]::WriteAllText($moduleJs, (Get-OrchUsageTokenReloadScript), (New-Object Text.UTF8Encoding($false)))

if (-not (Test-Path function:Get-OrchUsageChatScript)) {
    . (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
}
$chatJs = Join-Path $outRoot 'generated-chat.js'
[IO.File]::WriteAllText($chatJs, (Get-OrchUsageChatScript), (New-Object Text.UTF8Encoding($false)))

# Negative control: the HEAD page JS, which has no token-reload include or module. Its
# sibling modules are unchanged, so copy them beside the temp scripts and emit the page JS
# from a child Windows PowerShell.
$baselineDir = Join-Path $outRoot 'baseline'
$null = New-Item -ItemType Directory -Path $baselineDir -Force
Copy-Item -Path (Join-Path $labRoot 'scripts\orch\*.ps1') -Destination $baselineDir
$baselineChat = Join-Path $baselineDir 'OrchUsagePageChatScript.ps1'
$baselinePage = Join-Path $baselineDir 'OrchUsagePageScript.ps1'
$baselineComposer = Join-Path $baselineDir 'OrchUsagePageChatComposerScript.ps1'
$baselineFiles = @(
    @('scripts/orch/OrchUsagePageChatScript.ps1', $baselineChat),
    @('scripts/orch/OrchUsagePageScript.ps1', $baselinePage),
    @('scripts/orch/OrchUsagePageChatComposerScript.ps1', $baselineComposer)
)
foreach ($pair in $baselineFiles) {
    $baselineText = (& git -C $labRoot show ('HEAD:' + $pair[0])) -join "`r`n"
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($baselineText)) { throw ('could not read ' + $pair[0] + ' from git') }
    [IO.File]::WriteAllText($pair[1], $baselineText + "`r`n", (New-Object Text.UTF8Encoding($false)))
}
$baselineJs = Join-Path $outRoot 'baseline-page.js'
$baselineLoader = Join-Path $baselineDir 'Load-Baseline.ps1'
$loaderText = @'
$ErrorActionPreference = 'Stop'
. '{0}'
. '{1}'
[IO.File]::WriteAllText('{2}', $script:OrchUsagePageJs, (New-Object Text.UTF8Encoding($false)))
'@ -f $baselineChat, $baselinePage, $baselineJs
[IO.File]::WriteAllText($baselineLoader, $loaderText, (New-Object Text.UTF8Encoding($false)))
& powershell -NoProfile -ExecutionPolicy Bypass -File $baselineLoader
if ($LASTEXITCODE -ne 0 -or -not [IO.File]::Exists($baselineJs)) { throw "baseline page generation failed (exit $LASTEXITCODE)" }

$nodeOut = @(& node (Join-Path $PSScriptRoot 'TokenReload.fixture.js') $moduleJs $baselineJs $chatJs 2>&1)
$code = $LASTEXITCODE
$text = $nodeOut -join "`n"
[IO.File]::WriteAllText((Join-Path $outRoot 'node-output.txt'), $text, (New-Object Text.UTF8Encoding($false)))
Write-Output $text
if ($code -ne 0) { throw "Token reload fixture failed (exit $code)" }
if ($text -notmatch 'negative control: baseline reloads=False') {
    throw 'negative control did not show the baseline page not reloading'
}
