[CmdletBinding()]
param([string] $SourceRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($SourceRoot)) { $SourceRoot = $labRoot }
$SourceRoot = [IO.Path]::GetFullPath($SourceRoot).TrimEnd('\')
if ($SourceRoot -ne $labRoot) { throw "SourceRoot must be this lab: $SourceRoot" }
$state = Join-Path $labRoot ('test-state\refresh-tabs-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $state -Force
. (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageScript.ps1')
. (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageHtml.ps1')
$files = @{
    page = Join-Path $state 'page.js'
    live = Join-Path $state 'live.js'
    html = Join-Path $state 'html-template.ps1'
    rail = Join-Path $state 'chat-rail-template.ps1'
}
$encoding = New-Object Text.UTF8Encoding($false)
[IO.File]::WriteAllText($files.page, $script:OrchUsagePageJs, $encoding)
[IO.File]::WriteAllText($files.live, (Get-OrchUsageLiveScript), $encoding)
[IO.File]::WriteAllText($files.html, (Get-Content (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageHtml.ps1') -Raw), $encoding)
[IO.File]::WriteAllText($files.rail, (Get-Content (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageChatRailScript.ps1') -Raw) + "`n" + (Get-Content (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageChatRail.ps1') -Raw), $encoding)
$output = @(& node (Join-Path $PSScriptRoot 'RefreshTabs.fixture.js') $files.page $files.live $files.html $files.rail 2>&1)
$nodeExit = $LASTEXITCODE
[IO.File]::WriteAllText((Join-Path $state 'result.json'), ($output -join [Environment]::NewLine), $encoding)
if ($nodeExit -ne 0) { throw ('Refresh tabs checks failed: ' + ($output -join [Environment]::NewLine)) }
$jsonLine = @($output | Where-Object { $_ -match '^\{"ok":true,"checks":\d+\}$' } | Select-Object -Last 1)
if ($jsonLine.Count -eq 0) { throw 'Refresh tabs fixture did not return its check count.' }
$runtime = ConvertFrom-Json $jsonLine[0]
$output | Where-Object { $_ -like 'ok *' }
Write-Output "runtimeChecks: $($runtime.checks) passed"
Write-Output ('Evidence: ' + $state)
