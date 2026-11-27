[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$state = Join-Path $labRoot ('test-state\usage-ux-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $state -Force
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageUx.ps1')
$uxAt = $script:OrchUsagePageJs.IndexOf('document.body.setAttribute("data-orch-ux","ready")', [StringComparison]::Ordinal)
$mainInitAt = $script:OrchUsagePageJs.IndexOf('initTheme();initTabs();', [StringComparison]::Ordinal)
$mainEndAt = -1
if ($mainInitAt -ge 0) { $mainEndAt = $script:OrchUsagePageJs.IndexOf('})();', $mainInitAt, [StringComparison]::Ordinal) }
$pageHtml = Get-Content (Join-Path $labRoot 'scripts\orch\OrchUsagePageHtml.ps1') -Raw
$pageStyle = Get-Content (Join-Path $labRoot 'scripts\orch\OrchUsagePageStyle.ps1') -Raw
if ($uxAt -le $mainEndAt -or $mainEndAt -lt $mainInitAt) { throw 'UX script is missing or not placed after initial page-data render.' }
if (-not $pageHtml.Contains('id="page-snapshot-age"') -or -not $pageStyle.Contains('(Get-OrchUsageUxCss)')) {
    throw 'Snapshot label or UX stylesheet integration is missing.'
}
$encoding = New-Object Text.UTF8Encoding($false)
$pagePath = Join-Path $state 'page.js'
$uxPath = Join-Path $state 'ux.js'
$cssPath = Join-Path $state 'ux.css'
[IO.File]::WriteAllText($pagePath, $script:OrchUsagePageJs, $encoding)
[IO.File]::WriteAllText($uxPath, (Get-OrchUsageUxScript), $encoding)
[IO.File]::WriteAllText($cssPath, (Get-OrchUsageUxCss), $encoding)
$output = @(& node (Join-Path $PSScriptRoot 'UsageUx.fixture.js') $pagePath $uxPath $cssPath 2>&1)
$nodeExit = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $state 'result.json'), ($output -join [Environment]::NewLine), $encoding)
if ($nodeExit -ne 0) { throw ('UX checks failed: ' + ($output -join [Environment]::NewLine)) }
$output
Write-Output ('Evidence: ' + $state)
Write-Output 'integrationChecks: 2 passed'
