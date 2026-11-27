# Runs the focused on-demand tool tests: real gate verdict first, then the real
# MCP stdio protocol tests with a fake gate and fake Unity adapter. No editor call.

$ErrorActionPreference = 'Stop'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$gateTest = Join-Path $PSScriptRoot 'Test-OrchToolGate.ps1'
$nodeTest = Join-Path $labRoot 'scripts\orch\tools\test\orch-tools.test.mjs'

& powershell.exe -NoProfile -NonInteractive -File $gateTest
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$node = (Get-Command node -ErrorAction Stop).Source
& $node --test $nodeTest
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$smokeTest = Join-Path $labRoot 'scripts\orch\tools\test\smoke-real-gate.mjs'
& $node $smokeTest
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Output 'orch-tools suite passed'
exit 0
