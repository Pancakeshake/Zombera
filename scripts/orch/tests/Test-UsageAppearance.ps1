[CmdletBinding()]
param([string] $SourceRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($SourceRoot)) { $SourceRoot = $labRoot }
$SourceRoot = [IO.Path]::GetFullPath($SourceRoot).TrimEnd('\')
if ($SourceRoot -ne $labRoot) { throw "SourceRoot must be this lab: $SourceRoot" }
$state = Join-Path $labRoot ('test-state\appearance-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $state -Force
. (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageScript.ps1')
. (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageHtml.ps1')
$pageScript = $script:OrchUsagePageJs
$bootstrapTag = Get-OrchUsageThemeBootstrap
$bootstrap = $bootstrapTag.Substring(8, $bootstrapTag.Length - 17)
$scriptPath = Join-Path $state 'usage-page.js'
$bootstrapPath = Join-Path $state 'theme-bootstrap.js'
[IO.File]::WriteAllText($scriptPath, $pageScript, (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText($bootstrapPath, $bootstrap, (New-Object Text.UTF8Encoding($false)))

$htmlSource = Get-Content (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageHtml.ps1') -Raw
$hdrThemeAt = $htmlSource.IndexOf('id="theme-header-btn"')
$noSettingsTab = ($htmlSource.IndexOf('id="panel-settings"') -lt 0)
$headDefault = $htmlSource.IndexOf('data-theme="dark"')
$bootAt = $htmlSource.IndexOf('(Get-OrchUsageThemeBootstrap)')
$styleAt = $htmlSource.IndexOf("'<style>'")
$checks = @(
    ($headDefault -ge 0 -and $bootAt -gt $headDefault -and $styleAt -gt $bootAt),
    ($hdrThemeAt -ge 0 -and $noSettingsTab),
    ($htmlSource.Contains('id="theme-header-btn" aria-label="Toggle color theme"')),
    ($htmlSource.Contains('id="theme" aria-label="Toggle color theme"'))
)
if (@($checks | Where-Object { -not $_ }).Count -gt 0) { throw 'Appearance HTML checks failed.' }

$fixture = Join-Path $SourceRoot 'scripts\orch\tests\Appearance.fixture.js'
$output = @(& node $fixture $bootstrapPath $scriptPath 2>&1)
$nodeExit = $LASTEXITCODE
if ($nodeExit -ne 0) { throw ('Appearance Node VM failed: ' + ($output -join [Environment]::NewLine)) }
$jsonLine = @($output | Where-Object { $_ -match '^\{"checks":\d+\}$' } | Select-Object -Last 1)
if ($jsonLine.Count -eq 0) { throw 'Appearance fixture did not return its check count.' }
$runtime = ConvertFrom-Json $jsonLine[0]
if ([int]$runtime.checks -ne 7) { throw "Expected 7 runtime checks, got $($runtime.checks)." }
$output | Where-Object { $_ -like 'ok *' }
Write-Output "htmlChecks: 4 passed"
Write-Output "runtimeChecks: $($runtime.checks) passed"
Write-Output "totalChecks: $($checks.Count + $runtime.checks)"
