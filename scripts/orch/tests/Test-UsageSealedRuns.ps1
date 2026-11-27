# Test-UsageSealedRuns.ps1 - a finished run is never reopened; a new run in an old
# bridge root is still discovered. Every fixture and write stays in this lab's test-state.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('usage-sealed-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside the lab test-state: $full" }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$bridge = Assert-TestPath (Join-Path $StateRoot 'bridge')
$claude = Assert-TestPath (Join-Path $StateRoot 'claude')
$codex = Assert-TestPath (Join-Path $StateRoot 'codex')
$null = New-Item -ItemType Directory -Path $bridge, $claude, $codex -Force
$env:ORCH_TEST_USAGE_BRIDGE_ROOTS = $bridge
$env:ORCH_TEST_USAGE_CLAUDE_ROOTS = $claude
$env:ORCH_TEST_CODEX_SESSIONS_ROOT = $codex
$env:ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $StateRoot 'last-job.txt')
$env:ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
foreach ($line in [IO.File]::ReadAllLines($orch)) {
    if ($line -match "^\. \(Join-Path \`$PSScriptRoot '([^']+)'\)") { . (Join-Path (Split-Path $orch -Parent) $Matches[1]) }
}
$utf8 = New-Object Text.UTF8Encoding($false)
function New-UsageRun([string] $Folder, [int] $InputTokens) {
    $null = New-Item -ItemType Directory -Path $Folder -Force
    [IO.File]::WriteAllText((Join-Path $Folder 'task.txt'), "# $([IO.Path]::GetFileName($Folder))`n", $utf8)
    $line = ConvertTo-Json -InputObject ([ordered]@{ type = 'step'; usage = [ordered]@{
        inputTokens = $InputTokens; outputTokens = 10; cacheReadTokens = 0; cacheWriteTokens = 0; totalTokens = ($InputTokens + 10) } }) -Compress -Depth 5
    [IO.File]::WriteAllText((Join-Path $Folder 'events.ndjson'), $line + "`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $Folder 'summary.txt'), "elapsed: 1s`nexit: 0`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $Folder 'final.txt'), "done`n", $utf8)
}
function Get-RunTotal($Totals, [string] $Name) {
    $row = @($Totals.runs | Where-Object { [string]$_.folder -eq $Name })
    if ($row.Count -ne 1) { return -1 }
    return [long]$row[0].input
}
$script:passes = 0; $script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
$first = Join-Path $bridge '20261101-120000-1111'
New-UsageRun $first 100
$totals1 = Update-OrchUsage $StateRoot
Check 'a finished run contributes its totals' ((Get-RunTotal $totals1 '20261101-120000-1111') -eq 100) "total=$(Get-RunTotal $totals1 '20261101-120000-1111')"
$cursor = Read-OrchUsageCursor $StateRoot
$rec = $cursor.files[(Join-Path $first 'events.ndjson')]
Check 'the finished run is sealed in the cursor' ($null -ne $rec -and [bool]$rec.sealed -and $null -ne $rec.sealedMeta) ''
[IO.File]::AppendAllText((Join-Path $first 'events.ndjson'), ((ConvertTo-Json -InputObject ([ordered]@{ type = 'step'; usage = [ordered]@{
    inputTokens = 999; outputTokens = 0; cacheReadTokens = 0; cacheWriteTokens = 0; totalTokens = 999 } }) -Compress -Depth 5) + "`n"), $utf8)
$totals2 = Update-OrchUsage $StateRoot
Check 'a sealed run is not reopened after its events grow' ((Get-RunTotal $totals2 '20261101-120000-1111') -eq 100) "total=$(Get-RunTotal $totals2 '20261101-120000-1111')"
$new = Join-Path $bridge '20261101-130000-2222'
New-UsageRun $new 50
$totals3 = Update-OrchUsage $StateRoot
Check 'a new run in the old bridge root is still found' ((Get-RunTotal $totals3 '20261101-130000-2222') -eq 50) "total=$(Get-RunTotal $totals3 '20261101-130000-2222')"
$cursor3 = Read-OrchUsageCursor $StateRoot
$rec3 = $cursor3.files[(Join-Path $new 'events.ndjson')]
Check 'the new run is sealed after its final report' ($null -ne $rec3 -and [bool]$rec3.sealed) ''
$readA = Read-OrchUsageCursor $StateRoot
$readB = Read-OrchUsageCursor $StateRoot
Check 'a warm worker reuses the cursor object instead of re-parsing the file' ([object]::ReferenceEquals($readA, $readB)) ''
(Get-Item (Join-Path $StateRoot 'usage\cursor.json')).LastWriteTimeUtc = [DateTime]::UtcNow.AddSeconds(5)
$readC = Read-OrchUsageCursor $StateRoot
Check 'a cursor file written by another process is read again' (-not [object]::ReferenceEquals($readB, $readC)) ''
Write-Host ("usage sealed runs: {0} passed, {1} failed" -f $script:passes, $script:failures)
if ($script:failures -gt 0) { exit 1 }
