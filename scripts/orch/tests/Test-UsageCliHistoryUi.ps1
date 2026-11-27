[CmdletBinding()]
param([string] $SourceRoot = 'A:\ZomberaTemp\orch-lab-live-progress')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$SourceRoot = [IO.Path]::GetFullPath($SourceRoot).TrimEnd('\')
if ($SourceRoot -ne 'A:\ZomberaTemp\orch-lab-live-progress') { throw "SourceRoot not allowlisted: $SourceRoot" }
$state = Join-Path $labRoot ('test-state\cli-history-ui-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $state -Force
. (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageScript.ps1')
. (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageHtml.ps1')
$client = [string]$script:OrchUsagePageJs
$historyHtml = Get-OrchUsageCliHistoryHtml
$htmlSource = Get-Content (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageHtml.ps1') -Raw
$styleSource = Get-Content (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageStyle.ps1') -Raw
$historyCss = Get-OrchUsageCliHistoryCss
$checks = @(
    ($client.Contains('var card=document.getElementById("cli-history-card")') -and $client.Contains('fetch(endpoint+"?"+params.toString()')),
    ($historyHtml.Contains('id="cli-history-query"') -and $historyHtml.Contains('id="cli-history-tool"') -and $historyHtml.Contains('id="cli-history-prev"')),
    ($historyHtml.Contains('id="cli-history-frequent"') -and $historyHtml.Contains('aria-live="polite"') -and $historyHtml.Contains('read-only')),
    ($htmlSource.Contains('Get-OrchUsageCliHistoryHtml') -and $htmlSource.Contains('Get-OrchUsageToolsHtml') -and $htmlSource.Contains('id="panel-tools"')),
    ($styleSource.Contains('Get-OrchUsageCliHistoryCss') -and $styleSource.Contains('.tools-panel') -and $historyCss.Contains('.cli-history-controls'))
)
if (@($checks | Where-Object { -not $_ }).Count -gt 0) { throw 'CLI history UI HTML/CSS/source integration checks failed.' }
$clientPath = Join-Path $state 'usage-page.js'
[IO.File]::WriteAllText($clientPath, $client, (New-Object Text.UTF8Encoding($false)))
$fixture = Join-Path $SourceRoot 'scripts\orch\tests\CliHistoryUi.fixture.js'
$prior = $ErrorActionPreference
try { $ErrorActionPreference = 'Continue'; $output = @(& node $fixture $clientPath 2>&1); $nodeExit = $LASTEXITCODE }
finally { $ErrorActionPreference = $prior }
if ($nodeExit -ne 0) { throw ('CLI history Node VM failed: ' + ($output -join [Environment]::NewLine)) }
$jsonLine = @($output | Where-Object { $_ -match '^\{"checks":\d+\}$' } | Select-Object -Last 1)
if ($jsonLine.Count -eq 0) { throw 'CLI history fixture did not return its check count.' }
$runtime = ConvertFrom-Json $jsonLine[0]
if ([int]$runtime.checks -ne 7) { throw "Expected 7 runtime checks, got $($runtime.checks)." }
$output | Where-Object { $_ -like 'ok *' }
Write-Output "integrationChecks: $($checks.Count) passed"
Write-Output "runtimeChecks: $($runtime.checks) passed"
Write-Output "totalChecks: $($checks.Count + $runtime.checks)"
