#requires -Version 5.1
<#
    One-command rerun for the offline combat harness.

      .\Run-Tests.ps1 [-Variant Baseline|Current|F7|Hits|React|All]   (default All)

    Baseline = the 9 Stage-1 files as of git HEAD (the pre-fix reproduction).
    Current  = the live Assets files (Stage 1 + F7 applied; F7 tests now pass).
    F7       = tools\offline-combat\f7\src (the F7 copy; same outcome as Current).
    Hits     = Current + tools\offline-combat\hits\src (Brief 16 hit frames / Combo).
    React    = Hits + tools\offline-combat\react\src (Brief 18 restart-never-queue reactions).

    Variant expectation:
      Baseline : >=1 Oracle failure, >=1 F7 failure, no Control/Smoke/Scheduler/Report/Other failure.
      Current  : no failure in any category (the applied tree now includes F7).
      F7       : no failure in any category.
      Hits     : no failure in any category; Oracle/Hits cover the three-hit Combo.
      React    : no failure in any category; React covers restart-not-queue, per-hit weighting and fallback.
    Exit 0 IFF every requested variant meets its expectation.
#>
[CmdletBinding()]
param(
    [ValidateSet('Baseline', 'Current', 'F7', 'Hits', 'React', 'All')]
    [string]$Variant = 'All'
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $root '..\..')).Path
$project = Join-Path $root 'tests\Zombera.OfflineCombat.Tests.csproj'
$resultsRoot = Join-Path $root 'results'

$variants = @()
switch ($Variant) {
    'Baseline' { $variants = @('Baseline') }
    'Current' { $variants = @('Current') }
    'F7' { $variants = @('F7') }
    'Hits' { $variants = @('Hits') }
    'React' { $variants = @('React') }
    default { $variants = @('Baseline', 'Current', 'F7', 'Hits', 'React') }
}

$categories = @('Oracle', 'Control', 'Smoke', 'Scheduler', 'Report', 'Wiring', 'FixProof', 'F7', 'Hits', 'React', 'Bow',
    'Other')

function Get-TestCategory([string]$name) {
    if ($name -match 'React_') { return 'React' }
    if ($name -match 'Hits_') { return 'Hits' }
    if ($name -match 'Bow_') { return 'Bow' }
    if ($name -match 'F7_') { return 'F7' }
    if ($name -match 'Oracle_O[1-8]') { return 'Oracle' }
    if ($name -match 'Control_') { return 'Control' }
    if ($name -match 'Smoke_') { return 'Smoke' }
    if ($name -match 'Scheduler_') { return 'Scheduler' }
    if ($name -match 'Report_') { return 'Report' }
    if ($name -match 'Wiring_') { return 'Wiring' }
    if ($name -match 'FixProof_') { return 'FixProof' }
    return 'Other'
}

function Test-BaseHashes {
    $repoRoot = (Resolve-Path (Join-Path $root '..\..')).Path
    foreach ($baseName in @('fixed\BASE.sha256', 'f7\BASE.sha256')) {
        $basePath = Join-Path $root $baseName
        if (-not (Test-Path $basePath)) {
            Write-Warning "$baseName is missing; cannot tell whether its Assets originals moved."
            continue
        }

        foreach ($line in Get-Content $basePath) {
            if ($line -notmatch '^([0-9a-fA-F]{64})\s+(.+)$') { continue }
            $expected = $Matches[1].ToLowerInvariant()
            $relative = $Matches[2].Trim()
            $original = Join-Path $repoRoot $relative
            if (-not (Test-Path $original)) {
                Write-Warning "$baseName`: $relative no longer exists; the copy needs rebasing."
                continue
            }

            $actual = (Get-FileHash -Algorithm SHA256 -Path $original).Hash.ToLowerInvariant()
            if ($actual -ne $expected) {
                Write-Warning "$baseName`: $relative changed since the copy was taken; the copy needs rebasing."
            }
        }
    }
}

function Invoke-Variant([string]$name) {
    $out = Join-Path $resultsRoot $name
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $env:OFFLINE_COMBAT_RESULTS = $out

    Write-Host ''
    Write-Host "=== Variant $name ===" -ForegroundColor Cyan
    & dotnet run --project $project -c Debug --property:CombatVariant=$name -- `
        "--result=$out\results.xml;format=nunit3" --labels=Off 2>&1 | Out-Null
    $dotnetExit = $LASTEXITCODE

    $resultXml = Join-Path $out 'results.xml'
    if (-not (Test-Path $resultXml)) {
        Write-Host "FAIL: no NUnit result XML produced for $name (runner exit $dotnetExit). Run 'dotnet run --project $project' manually." -ForegroundColor Red
        return $null
    }

    # The prefab-target test writes its report under $out; mirror it into artifacts/, which a sandboxed test
    # host may not be allowed to write directly.
    $prefabReport = Join-Path $out 'f7-prefab-targets.txt'
    if (Test-Path $prefabReport) {
        $artifactDir = Join-Path $repoRoot 'artifacts\offline-combat'
        New-Item -ItemType Directory -Force -Path $artifactDir | Out-Null
        Copy-Item -Force $prefabReport (Join-Path $artifactDir 'f7-prefab-targets.txt')
    }

    $doc = [xml](Get-Content -Path $resultXml -Raw)
    $nodes = $doc.SelectNodes("//*[local-name()='test-case']")
    $rows = @()
    foreach ($node in $nodes) {
        $message = ''
        $messageNode = $node.SelectSingleNode(".//*[local-name()='message']")
        if ($null -ne $messageNode) { $message = $messageNode.InnerText.Trim() }
        $rows += [pscustomobject]@{
            Name     = [string]$node.name
            Outcome  = [string]$node.result
            Category = Get-TestCategory ([string]$node.name)
            Message  = $message
        }
    }

    Write-Host ('{0,-10} {1,7} {2,7} {3,8}' -f 'Category', 'Passed', 'Failed', 'Skipped')
    $totals = @{ Passed = 0; Failed = 0; Skipped = 0 }
    $byCategory = @{}
    foreach ($category in $categories) {
        $subset = @($rows | Where-Object { $_.Category -eq $category })
        $passed = @($subset | Where-Object { $_.Outcome -eq 'Passed' }).Count
        $failed = @($subset | Where-Object { $_.Outcome -eq 'Failed' }).Count
        $skipped = @($subset | Where-Object { $_.Outcome -eq 'Skipped' -or $_.Outcome -eq 'Inconclusive' }).Count
        $totals.Passed += $passed
        $totals.Failed += $failed
        $totals.Skipped += $skipped
        $byCategory[$category] = @{ Passed = $passed; Failed = $failed }
        if ($subset.Count -gt 0) {
            Write-Host ('{0,-10} {1,7} {2,7} {3,8}' -f $category, $passed, $failed, $skipped)
        }
    }

    $failures = @($rows | Where-Object { $_.Outcome -eq 'Failed' })
    if ($failures.Count -gt 0) {
        Write-Host 'First failure message per failing test:' -ForegroundColor Yellow
        foreach ($failure in $failures) {
            $text = $failure.Message
            if ($text.Length -gt 1600) { $text = $text.Substring(0, 1600) + ' ...' }
            Write-Host ("  [{0}] {1}" -f $failure.Category, $failure.Name) -ForegroundColor Yellow
            Write-Host ("    {0}" -f ($text -replace "`r?`n", ' ')) -ForegroundColor Yellow
        }
    }

    return [pscustomobject]@{
        Name       = $name
        Totals     = $totals
        Categories = $byCategory
        Rows       = $rows
        DotnetExit = $dotnetExit
    }
}

function Get-FailedCount($Summary, [string]$Category) {
    return $Summary.Categories[$Category].Failed
}

function Test-VariantExpectation($Summary) {
    switch ($Summary.Name) {
        'Baseline' {
            $cleanCore = 0
            foreach ($category in @('Control', 'Smoke', 'Scheduler', 'Report', 'Bow', 'Other')) {
                $cleanCore += Get-FailedCount $Summary $category
            }
            return ((Get-FailedCount $Summary 'Oracle') -ge 1) -and $cleanCore -eq 0 -and
                   ((Get-FailedCount $Summary 'F7') -ge 1)
        }
        'Current' {
            $failed = 0
            foreach ($category in $categories) { $failed += Get-FailedCount $Summary $category }
            return $failed -eq 0
        }
        'F7' {
            $failed = 0
            foreach ($category in $categories) { $failed += Get-FailedCount $Summary $category }
            return $failed -eq 0
        }
        'Hits' {
            $failed = 0
            foreach ($category in $categories) { $failed += Get-FailedCount $Summary $category }
            return $failed -eq 0 -and $Summary.Categories['Hits'].Passed -gt 0
        }
        'React' {
            $failed = 0
            foreach ($category in $categories) { $failed += Get-FailedCount $Summary $category }
            return $failed -eq 0 -and $Summary.Categories['React'].Passed -gt 0
        }
    }
    return $false
}

Test-BaseHashes

$summaries = @()
foreach ($name in $variants) {
    $summary = Invoke-Variant $name
    if ($null -eq $summary) { exit 1 }
    $summaries += $summary
}

$parts = @()
foreach ($summary in $summaries) {
    $parts += ("{0}: Oracle {1} passed/{2} failed, Control {3}/{4}, Smoke {5}/{6}, Scheduler {7}/{8}, Report {9}/{10}, Wiring {11}/{12}, FixProof {13}/{14}, F7 {15}/{16}, Hits {17}/{18}, React {19}/{20}, Bow {21}/{22}" -f `
        $summary.Name,
        $summary.Categories['Oracle'].Passed, $summary.Categories['Oracle'].Failed,
        $summary.Categories['Control'].Passed, $summary.Categories['Control'].Failed,
        $summary.Categories['Smoke'].Passed, $summary.Categories['Smoke'].Failed,
        $summary.Categories['Scheduler'].Passed, $summary.Categories['Scheduler'].Failed,
        $summary.Categories['Report'].Passed, $summary.Categories['Report'].Failed,
        $summary.Categories['Wiring'].Passed, $summary.Categories['Wiring'].Failed,
        $summary.Categories['FixProof'].Passed, $summary.Categories['FixProof'].Failed,
        $summary.Categories['F7'].Passed, $summary.Categories['F7'].Failed,
        $summary.Categories['Hits'].Passed, $summary.Categories['Hits'].Failed,
        $summary.Categories['React'].Passed, $summary.Categories['React'].Failed,
        $summary.Categories['Bow'].Passed, $summary.Categories['Bow'].Failed)
}

Write-Host ''
Write-Host ('SUMMARY ' + ($parts -join ' | ')) -ForegroundColor Cyan

$allOk = $true
foreach ($summary in $summaries) {
    if (Test-VariantExpectation $summary) {
        Write-Host ("RESULT: {0} meets its expectation." -f $summary.Name) -ForegroundColor Green
    }
    else {
        $allOk = $false
        Write-Host ("RESULT: {0} does NOT meet its expectation." -f $summary.Name) -ForegroundColor Red
    }
}

if ($allOk) { exit 0 }
exit 1
