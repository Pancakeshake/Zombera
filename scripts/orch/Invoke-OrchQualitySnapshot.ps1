# Invoke-OrchQualitySnapshot.ps1 - read-only speed and code-quality snapshot + trend history.
# Reads files, read-only git commands and bridge run dirs. Writes only
# <StateRoot>\usage\quality-snapshot.json (atomic rename) and appends one line to
# <StateRoot>\usage\quality-history.jsonl (last 365 lines kept).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File Invoke-OrchQualitySnapshot.ps1 `
#       -RepoRoot A:\Zombera -StateRoot A:\Zombera\artifacts\orch
#
# -Since is a git revision (default: the last commit before 30 days ago).
# -BudgetSec bounds the scan; running out writes partial=true rather than failing.

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $RepoRoot,
    [Parameter(Mandatory = $true)]
    [string] $StateRoot,
    [string] $Since = '',
    [int] $BudgetSec = 120,
    [switch] $RunTests
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'OrchQualityCode.ps1')
. (Join-Path $PSScriptRoot 'OrchQualityComplexity.ps1')
. (Join-Path $PSScriptRoot 'OrchQualityChurn.ps1')
. (Join-Path $PSScriptRoot 'OrchQualityAgents.ps1')
. (Join-Path $PSScriptRoot 'OrchQualityTests.ps1')

function Test-OrchQualityPathUnder {
    param([string] $Root, [string] $Path)
    $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $pathFull = [IO.Path]::GetFullPath($Path)
    if ($pathFull.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    return $pathFull.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase)
}

function Write-OrchQualityTextAtomic {
    param([string] $Path, [string] $Text)
    $tmp = $Path + '.tmp-' + [guid]::NewGuid().ToString('N')
    [IO.File]::WriteAllText($tmp, $Text, (New-Object Text.UTF8Encoding($false)))
    if ([IO.File]::Exists($Path)) { [IO.File]::Replace($tmp, $Path, [NullString]::Value) }
    else { [IO.File]::Move($tmp, $Path) }
}

function New-OrchQualityMetric {
    param(
        [string] $Id, $Value, [string] $Unit, [string] $Direction,
        [string] $Measured, [bool] $Approx = $false, [bool] $Partial = $false
    )
    return [ordered]@{
        id = $Id; value = $Value; unit = $Unit; direction = $Direction
        measured = $Measured; approx = $Approx; partial = $Partial
    }
}

function Get-OrchQualityTopOffenders {
    param($Offenders)
    $sorted = @($Offenders | Sort-Object -Property `
        @{ Expression = { $_.score }; Descending = $true },
        @{ Expression = { $_.file }; Descending = $false },
        @{ Expression = { $_.line }; Descending = $false })
    $top = @()
    foreach ($offender in @($sorted | Select-Object -First 10)) {
        $top += [ordered]@{ file = $offender.file; line = $offender.line; method = $offender.method; score = $offender.score }
    }
    return $top
}

function Add-OrchQualityHistory {
    param([string] $HistoryPath, [string] $Line)
    [IO.File]::AppendAllText($HistoryPath, $Line + "`n", (New-Object Text.UTF8Encoding($false)))
    $lines = [IO.File]::ReadAllLines($HistoryPath)
    if ($lines.Count -le 365) { return }
    $keep = @($lines[($lines.Count - 365)..($lines.Count - 1)])
    Write-OrchQualityTextAtomic $HistoryPath (($keep -join "`n") + "`n")
}

$clock = [Diagnostics.Stopwatch]::StartNew()
$RepoRoot = [IO.Path]::GetFullPath($RepoRoot)
if (-not [IO.Directory]::Exists($RepoRoot)) { throw "RepoRoot does not exist: $RepoRoot" }
$StateRoot = [IO.Path]::GetFullPath($StateRoot)
if ([IO.File]::Exists($StateRoot)) { throw "StateRoot is a file: $StateRoot" }
if ($BudgetSec -lt 0) { $BudgetSec = 0 }
$budget = [pscustomobject]@{ DeadlineUtc = [DateTime]::UtcNow.AddSeconds($BudgetSec); Exhausted = $false }

$baseRev = Resolve-OrchQualitySince $RepoRoot $Since
if (-not [string]::IsNullOrWhiteSpace($Since) -and [string]::IsNullOrWhiteSpace($baseRev)) {
    throw "Since revision not found: $Since"
}
$sinceUtc = $null
if (-not [string]::IsNullOrWhiteSpace($baseRev)) { $sinceUtc = Get-OrchQualityCommitTime $RepoRoot $baseRev }
if ($null -eq $sinceUtc) { $sinceUtc = [DateTimeOffset]::UtcNow.AddDays(-30) }

# Headline file counts and fast history/metadata first; the expensive complexity
# scan runs last so running out of budget never hides the other metrics.
$code = Get-OrchQualityCodeScan -RepoRoot $RepoRoot -BaseRev $baseRev -Budget $budget
$churn = Get-OrchQualityChurnScan -RepoRoot $RepoRoot -BaseRev $baseRev -Budget $budget
$agents = Get-OrchQualityAgentScan -RepoRoot $RepoRoot -SinceUtc $sinceUtc -Budget $budget
$complexity = Get-OrchQualityComplexityScan -CsFiles $code.cs -RepoRoot $RepoRoot -BaseRev $baseRev -Budget $budget
$tests = Get-OrchQualityTestScan -RepoRoot $RepoRoot -StateRoot $StateRoot -RunTests:$RunTests.IsPresent -Budget $budget

$partial = [bool]($code.partial -or $complexity.partial -or $churn.partial -or $agents.partial -or $tests.partial)
$metrics = @()
$metrics += New-OrchQualityMetric 'cs.files-over-500' $code.csOver 'files' 'lower-better' `
    'Every *.cs under Assets\01_Game, Assets\Editor and Assets\Tests; files with more than 500 lines.' $false $code.partial
$metrics += New-OrchQualityMetric 'cs.new-over-500' $code.csNewOver 'files' 'lower-better' `
    'Files over 500 lines that were absent or at most 500 lines at the -Since baseline.' $false $code.partial
$metrics += New-OrchQualityMetric 'ps.files-over-500' $code.psOver 'files' 'lower-better' `
    'Every *.ps1 under scripts; files with more than 500 lines.' $false $code.partial
$metrics += New-OrchQualityMetric 'ps.new-over-500' $code.psNewOver 'files' 'lower-better' `
    'PowerShell files over 500 lines that were absent or at most 500 lines at the -Since baseline.' $false $code.partial
$metrics += New-OrchQualityMetric 'cs.methods-cc-over-15' $complexity.over15 'methods' 'lower-better' `
    'Approximate cognitive complexity above 15: +1 per branch/loop/catch/?:/goto, +nesting, +1 per &&/|| sequence; comments and strings stripped.' $true $complexity.partial
$metrics += New-OrchQualityMetric 'cs.new-methods-cc-over-15' $complexity.newOver15 'methods' 'lower-better' `
    'Approximate methods above 15 that were absent or at most 15 at the -Since baseline.' $true $complexity.partial
$metrics += New-OrchQualityMetric 'cs.todo-hack' $code.todoHack 'matches' 'lower-better' `
    'Case-insensitive TODO or HACK occurrences in the scanned C# files.' $false $code.partial
$metrics += New-OrchQualityMetric 'ps.missing-header' $code.psMissingHeader 'files' 'lower-better' `
    'Scanned *.ps1 whose first non-blank line is not a # comment.' $false $code.partial
$metrics += New-OrchQualityMetric 'rework-rate' $churn.reworkRate 'percent' 'lower-better' `
    'Share of changed lines in files that a later commit changed again within 48 hours; git log --numstat since -Since.' $false $churn.partial
$metrics += New-OrchQualityMetric 'revert-commits' $churn.revertCommits 'commits' 'lower-better' `
    'Commits since -Since whose subject contains "revert" (case-insensitive).' $false $churn.partial
$metrics += New-OrchQualityMetric 'deepseek.task-wall-p50' $agents.wallP50 'seconds' 'lower-better' `
    'Median elapsed seconds from summary.txt of bridge run dirs since the baseline (nearest-rank).' $false $agents.partial
$metrics += New-OrchQualityMetric 'deepseek.task-wall-p95' $agents.wallP95 'seconds' 'lower-better' `
    '95th percentile elapsed seconds from summary.txt of bridge run dirs since the baseline (nearest-rank).' $false $agents.partial
$metrics += New-OrchQualityMetric 'deepseek.success-rate' $agents.successRate 'percent' 'higher-better' `
    'Share of bridge runs with exit 0; empty-run and dead-start failures count as failures.' $false $agents.partial
$metrics += New-OrchQualityMetric 'deepseek.cache-read-share' $agents.cacheReadShare 'percent' 'higher-better' `
    'cacheReadTokens divided by totalTokens, summed from events.ndjson usage records.' $false $agents.partial
$metrics += New-OrchQualityMetric 'deepseek.cost-per-task' $agents.costPerTask 'usd' 'lower-better' `
    'Mean recorded cost per bridge run; null when the run record has no cost field.' $false $agents.partial
$testMeasured = 'One scripts\orch\tests\Test-*.ps1 per child powershell, exit 0 = pass, 60 s per-file timeout; only with -RunTests.'
$metrics += New-OrchQualityMetric 'orch-tests.pass' $tests.pass 'tests' 'higher-better' $testMeasured $false $tests.partial
$metrics += New-OrchQualityMetric 'orch-tests.fail' $tests.fail 'tests' 'lower-better' $testMeasured $false $tests.partial
$metrics += New-OrchQualityMetric 'orch-tests.wall-seconds' $tests.wallSeconds 'seconds' 'lower-better' $testMeasured $false $tests.partial

$topOffenders = Get-OrchQualityTopOffenders $complexity.offenders
$generated = [DateTimeOffset]::UtcNow
$sinceRevText = ''
if (-not [string]::IsNullOrWhiteSpace($baseRev)) { $sinceRevText = $baseRev }
$snapshot = [ordered]@{
    version = 'orch-quality-snapshot-v1'
    generatedUtc = $generated.ToString('o')
    repoRoot = $RepoRoot
    sinceRev = $sinceRevText
    sinceUtc = $sinceUtc.ToUniversalTime().ToString('o')
    partial = $partial
    metrics = @($metrics)
    topOffenders = @($topOffenders)
    skippedTests = @($tests.skipped)
}

$usageDir = [IO.Path]::GetFullPath((Join-Path $StateRoot 'usage'))
if (-not (Test-OrchQualityPathUnder $StateRoot $usageDir)) { throw 'usage directory escapes StateRoot' }
if (-not [IO.Directory]::Exists($usageDir)) { $null = [IO.Directory]::CreateDirectory($usageDir) }
$snapshotPath = Join-Path $usageDir 'quality-snapshot.json'
$historyPath = Join-Path $usageDir 'quality-history.jsonl'
if (-not (Test-OrchQualityPathUnder $usageDir $snapshotPath) -or -not (Test-OrchQualityPathUnder $usageDir $historyPath)) {
    throw 'snapshot paths escape the usage directory'
}
Write-OrchQualityTextAtomic $snapshotPath (ConvertTo-Json -InputObject $snapshot -Depth 8)

$values = [ordered]@{}
foreach ($metric in $metrics) { $values[$metric.id] = $metric.value }
$historyEntry = [ordered]@{
    version = 'orch-quality-history-v1'
    generatedUtc = $generated.ToString('o')
    partial = $partial
    values = $values
}
Add-OrchQualityHistory $historyPath (ConvertTo-Json -InputObject $historyEntry -Depth 6 -Compress)
$clock.Stop()

return [pscustomobject]@{
    SnapshotPath = $snapshotPath
    HistoryPath = $historyPath
    WallSeconds = [math]::Round($clock.Elapsed.TotalSeconds, 2)
    Partial = $partial
    Metrics = @($metrics)
    TopOffenders = @($topOffenders)
    Headline = [ordered]@{
        csFilesOver500 = $code.csOver
        csNewOver500 = $code.csNewOver
        psFilesOver500 = $code.psOver
        psNewOver500 = $code.psNewOver
        methodsOver15 = $complexity.over15
        newMethodsOver15 = $complexity.newOver15
        reworkRate = $churn.reworkRate
        revertCommits = $churn.revertCommits
        wallP50 = $agents.wallP50
        wallP95 = $agents.wallP95
        successRate = $agents.successRate
        cacheReadShare = $agents.cacheReadShare
    }
}
