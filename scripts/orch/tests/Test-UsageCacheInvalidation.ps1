# Test-UsageCacheInvalidation.ps1 - a changed run file must always be reread.
# Every fixture and write stays under this lab's test-state.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('usage-cache-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside the lab test-state: $full" }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$usage = Join-Path $StateRoot 'usage'
$bridge = Join-Path $StateRoot 'bridge'
$run = Join-Path $bridge '20261122-120000-1234'
$null = New-Item -ItemType Directory -Path $usage -Force
$null = New-Item -ItemType Directory -Path $run -Force
$utf8 = New-Object Text.UTF8Encoding($false)
[IO.File]::WriteAllText((Join-Path $run 'task.txt'), "# First title`n", $utf8)
[IO.File]::WriteAllText((Join-Path $run 'summary.txt'), "elapsed: 1s`nexit: 0`n", $utf8)
$env:ORCH_TEST_USAGE_BRIDGE_ROOTS = $bridge
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageRead.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageNow.ps1')
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
$first = Get-OrchUsageRunMetaPersisted -Folder $run -Root $StateRoot
Check 'a first run folder is parsed' ([string]$first.Brief -eq 'First title' -and $first.HasSummary) ("brief=$($first.Brief)")
Save-OrchUsageRunMetaCache -Root $StateRoot
$cachePath = Join-Path $usage 'run-meta-cache.json'
Check 'the parsed run folder is cached atomically' ([IO.File]::Exists($cachePath) -and @([IO.Directory]::GetFiles($usage, '*.tmp-*')).Count -eq 0) ''
$script:OrchUsageRunMetaCacheLoaded = $false
$script:OrchUsageRunMetaCacheRoot = ''
$cached = Get-OrchUsageRunMetaPersisted -Folder $run -Root $StateRoot
Check 'an unchanged run folder is served from the persisted cache' ([string]$cached.Brief -eq 'First title') ''
[IO.File]::WriteAllText((Join-Path $run 'task.txt'), "# Second title`n", $utf8)
[IO.File]::SetLastWriteTimeUtc((Join-Path $run 'task.txt'), [DateTime]::UtcNow.AddSeconds(2))
$changed = Get-OrchUsageRunMetaPersisted -Folder $run -Root $StateRoot
Check 'a changed task file invalidates the cache and is reread' ([string]$changed.Brief -eq 'Second title') ("brief=$($changed.Brief)")
$run2 = Join-Path $bridge '20261122-120100-2345'
$null = New-Item -ItemType Directory -Path $run2 -Force
[IO.File]::WriteAllText((Join-Path $run2 'task.txt'), "# Third title`n", $utf8)
$newRun = Get-OrchUsageRunMetaPersisted -Folder $run2 -Root $StateRoot
Check 'a new run folder is read on its first refresh' ([string]$newRun.Brief -eq 'Third title') ("brief=$($newRun.Brief)")
Write-Host ("usage cache invalidation: {0} passed, {1} failed" -f $script:passes, $script:failures)
if ($script:failures -gt 0) { exit 1 }
