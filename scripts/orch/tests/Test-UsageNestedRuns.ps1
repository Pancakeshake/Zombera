<#
.SYNOPSIS
    Focused, offline integration test for nested agent-bridge discovery.
.DESCRIPTION
    Exercises Update-OrchUsage and the fast run-folder path using only synthetic files.
    All mutable paths are under the top-level lab's test-state; live roots are disabled.
#>
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$stateRootBase = Join-Path $labRoot 'test-state'
$stateRoot = Join-Path $stateRootBase ('nested-runs-' + [Guid]::NewGuid().ToString('N'))
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchResults.ps1')
if (-not (Test-OrchUnderTestState $stateRoot)) { throw 'StateRoot is not guarded test-state; refusing before fixture writes.' }
. (Join-Path $labRoot 'scripts\orch\OrchUsagePage.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsage.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageRead.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageReadSources.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageReadCursor.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageTotals.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePrices.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageCli.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsageNow.ps1')

$script:checks = 0
$script:failures = 0
function Check([string] $Name, [bool] $Passed, [string] $Detail = '') {
    $script:checks++
    if ($Passed) { Write-Host "ok    $Name" }
    else { $script:failures++; Write-Host "FAIL  $Name $Detail" }
}
function Write-TestJsonLines([string] $Path, [object[]] $Objects) {
    $body = (@($Objects | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress -Depth 8 }) -join "`n") + "`n"
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $body, (New-Object Text.UTF8Encoding($false)))
}
function New-TestDirectory([string] $Path) { $null = [IO.Directory]::CreateDirectory($Path); return $Path }

$envNames = @(
    'ORCH_TEST_USAGE_NESTED_TEMP_ROOT', 'ORCH_TEST_USAGE_BRIDGE_ROOTS', 'ORCH_USAGE_BRIDGE_ROOTS',
    'ORCH_TEST_USAGE_CLAUDE_ROOTS', 'ORCH_TEST_USAGE_EDITOR_JOB', 'ORCH_TEST_USAGE_BUDGET_KB',
    'ORCH_TEST_USAGE_HIDE_NVIDIA_SMI', 'ORCH_TEST_USAGE_ALLOW_REAL_ROOTS',
    'ORCH_TEST_CODEX_SESSIONS_ROOT'
)
$oldEnv = @{}
foreach ($name in $envNames) { $oldEnv[$name] = [Environment]::GetEnvironmentVariable($name, 'Process') }
try {
    $null = New-TestDirectory $stateRoot
    $tempRoot = New-TestDirectory (Join-Path $stateRoot 'nested-temp')
    $goodRoot = Join-Path $tempRoot 'lab-road\task-layout\artifacts\agent-bridge'
    $badLeafRoot = Join-Path $tempRoot 'lab-road\task-wrong\artifacts\not-agent-bridge'
    $tooDeepRoot = Join-Path $tempRoot 'lab-road\task-deep\child\artifacts\agent-bridge'
    $good = New-TestDirectory $goodRoot
    $null = New-TestDirectory $badLeafRoot
    $null = New-TestDirectory $tooDeepRoot

    # A junction outside the candidate shape must never be traversed as a lab directory.
    $targetRoot = Join-Path $stateRoot 'junction-target\task\artifacts\agent-bridge'
    $null = New-TestDirectory $targetRoot
    $junctionPath = Join-Path $tempRoot 'lab-reparse'
    $junctionCreated = $false
    try {
        $null = New-Item -ItemType Junction -Path $junctionPath -Target (Join-Path $stateRoot 'junction-target') -ErrorAction Stop
        $junctionCreated = $true
    } catch { }
    Check 'reparse fixture junction created' $junctionCreated

    $runStart = (Get-Date).Date.AddDays(-1).AddHours(23).AddMinutes(50)
    $runFolder = $runStart.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture) + '-9876543'
    $runPath = New-TestDirectory (Join-Path $good $runFolder)
    $eventLocal1 = (Get-Date).Date.AddMinutes(5)
    $eventLocal2 = $eventLocal1.AddMinutes(1)
    $steps = @(
        [ordered]@{ type = 'status'; phase = 'step_end'; turn = 1; step = 1; utc = $eventLocal1.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); usage = [ordered]@{ inputTokens = 101; outputTokens = 4; cacheReadTokens = 11; cacheWriteTokens = 1; totalTokens = 117 } },
        [ordered]@{ type = 'status'; phase = 'step_end'; turn = 1; step = 2; utc = $eventLocal2.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); usage = [ordered]@{ inputTokens = 202; outputTokens = 5; cacheReadTokens = 22; cacheWriteTokens = 2; totalTokens = 231 } }
    )
    Write-TestJsonLines (Join-Path $runPath 'events.ndjson') $steps
    [IO.File]::WriteAllText((Join-Path $runPath 'summary.txt'), "elapsed: 12.3s`nexit: 0`n", (New-Object Text.UTF8Encoding($false)))

    $claudeRoot = New-TestDirectory (Join-Path $stateRoot 'claude-empty')
    $codexRoot = New-TestDirectory (Join-Path $stateRoot 'codex-empty')
    $env:ORCH_TEST_USAGE_NESTED_TEMP_ROOT = $tempRoot
    $env:ORCH_TEST_USAGE_BRIDGE_ROOTS = ''
    $env:ORCH_USAGE_BRIDGE_ROOTS = ''
    $env:ORCH_TEST_USAGE_CLAUDE_ROOTS = $claudeRoot
    $env:ORCH_TEST_USAGE_EDITOR_JOB = Join-Path $stateRoot 'missing-job.txt'
    $env:ORCH_TEST_USAGE_BUDGET_KB = '4096'
    $env:ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
    $env:ORCH_TEST_USAGE_ALLOW_REAL_ROOTS = ''
    $env:ORCH_TEST_CODEX_SESSIONS_ROOT = $codexRoot

    # Guard assertions are repeated with every root override set, before collector entry.
    Check 'StateRoot is recognized as guarded test-state' (Test-OrchUnderTestState $stateRoot)
    $claudeRoots = @(Get-OrchUsageClaudeRoots $stateRoot)
    $codexRoots = @(Get-OrchCodexUsageSessionRoots $stateRoot)
    Check 'normal Claude roots remain inside empty fixture' ($claudeRoots.Count -eq 1 -and [string]$claudeRoots[0] -eq $claudeRoot)
    Check 'Codex session root is the empty fixture' ($codexRoots.Count -eq 1 -and [string]$codexRoots[0] -eq $codexRoot)
    Check 'no production bridge override is active' (@(Get-OrchUsageBridgeRootsOverride).Count -eq 0)

    $fastRuns = @(Get-OrchUsageRunFoldersFast $stateRoot)
    Check 'fast run-folder discovery returns the nested valid run only' ($fastRuns.Count -eq 1 -and [string]$fastRuns[0] -eq [IO.Path]::GetFullPath($runPath)) "count=$($fastRuns.Count)"
    $bridgeRoots = @(Get-OrchUsageBridgeRootsFast $stateRoot)
    Check 'fast bridge discovery rejects wrong leaf, extra depth, and junction traversal' ($bridgeRoots.Count -eq 1 -and [string]$bridgeRoots[0] -eq [IO.Path]::GetFullPath($goodRoot)) "count=$($bridgeRoots.Count)"
    if ($junctionCreated) {
        $junctionCandidate = Join-Path $junctionPath 'task\artifacts\agent-bridge'
        Check 'reparse ancestor is rejected by cache-path validator' (-not (Test-OrchUsageNestedBridgePath $tempRoot $junctionCandidate))
    }

    # Actual incremental collector call; all permitted roots above are fixture-only.
    $totals = Update-OrchUsage -Root $stateRoot
    $runRow = @($totals.runs | Where-Object { [string]$_.folder -eq $runFolder })
    Check 'collector returns the nested run with two summed step records' ($runRow.Count -eq 1 -and [long]$runRow[0].steps -eq 2 -and [long]$runRow[0].input -eq 303 -and [long]$runRow[0].output -eq 9 -and [long]$runRow[0].cacheRead -eq 33 -and [long]$runRow[0].cacheWrite -eq 3) "rows=$($runRow.Count)"
    $expectedStartDay = $runStart.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $expectedStartHour = $runStart.ToString('yyyy-MM-ddTHH', [Globalization.CultureInfo]::InvariantCulture)
    $dayRow = @($totals.days | Where-Object { $_.provider -eq 'deepseek' -and $_.date -eq $expectedStartDay })
    $hourRow = @($totals.hours | Where-Object { $_.hour -eq $expectedStartHour })
    Check 'legacy midnight attribution remains under run-start day/hour despite per-step utc fields' ($dayRow.Count -eq 1 -and $hourRow.Count -eq 1 -and [long]$hourRow[0].deepseek -eq 2)
    Write-Host ("legacy-bucket: two steps utc={0} and {1}; assigned to run-start hour {2}" -f $steps[0].utc, $steps[1].utc, $expectedStartHour)

    $cachePath = Join-Path $stateRoot 'usage\nested-bridge-roots.v1.json'
    $cache = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($cachePath, [Text.Encoding]::UTF8)) -ErrorAction Stop
    Check 'shared nested discovery cache is schema 1 and contains only the fixture root' ([int]$cache.schema -eq 1 -and @($cache.roots).Count -eq 1 -and [string]$cache.roots[0] -eq [IO.Path]::GetFullPath($goodRoot))

    # An invalid cached shape must be rejected and rebuilt from this fixture root.
    $invalidState = Join-Path $stateRootBase ('nested-cache-invalid-' + [Guid]::NewGuid().ToString('N'))
    $null = New-TestDirectory (Join-Path $invalidState 'usage')
    $badCache = Join-Path $invalidState 'usage\nested-bridge-roots.v1.json'
    $badCacheData = [pscustomobject]@{ schema = 1; cachedAtUtc = [DateTime]::UtcNow.ToString('o'); tempRoot = [IO.Path]::GetFullPath($tempRoot).TrimEnd('\'); roots = @((Join-Path $stateRoot 'outside\task\artifacts\agent-bridge')); incomplete = $false }
    [IO.File]::WriteAllText($badCache, (ConvertTo-Json $badCacheData -Depth 4), (New-Object Text.UTF8Encoding($false)))
    $rebuilt = @(Get-OrchUsageNestedBridgeRoots -Root $invalidState)
    $rebuiltCache = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($badCache, [Text.Encoding]::UTF8)) -ErrorAction Stop
    Check 'invalid cached path is rejected and rebuilt' ($rebuilt.Count -eq 1 -and [string]$rebuilt[0] -eq [IO.Path]::GetFullPath($goodRoot) -and [string]$rebuiltCache.roots[0] -eq [IO.Path]::GetFullPath($goodRoot))
} finally {
    foreach ($name in $envNames) {
        $value = $oldEnv[$name]
        if ($null -eq $value) { Remove-Item ("Env:\" + $name) -ErrorAction SilentlyContinue }
        else { [Environment]::SetEnvironmentVariable($name, [string]$value, 'Process') }
    }
}
Write-Host "checks=$script:checks failures=$script:failures"
if ($script:failures -gt 0) { exit 1 }
exit 0
