<#
.SYNOPSIS
    Unified Stryker Mutation Gate Runner for Zombera Orch pure-logic suites.
    Runs combat, worldsim, orch-core, and/or js-oracles mutation testing, writes
    per-suite reports and A:\Zombera\artifacts\orch-mutation\latest-summary.json,
    and exits 0 iff every requested suite meets -MinScore (default 85%).
#>
[CmdletBinding()]
param(
    [ValidateSet('all', 'combat', 'worldsim', 'orch-core', 'js-oracles')]
    [string]$Suite = 'all',
    [double]$MinScore = 85.0
)

$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$repo = (Resolve-Path (Join-Path $here '..\..')).Path
$artRoot = Join-Path $repo 'artifacts\orch-mutation'
$tempRoot = 'A:\ZomberaTemp\ps-temp'
New-Item -ItemType Directory -Force -Path $artRoot, $tempRoot | Out-Null
$env:TEMP = $tempRoot
$env:TMP = $tempRoot

function Resolve-StrykerNetDll {
    $candidates = @(
        (Join-Path $env:USERPROFILE '.nuget\packages\dotnet-stryker\5.0.0\tools\net10.0\any\Stryker.CLI.dll')
    )
    if ($env:NUGET_PACKAGES) {
        $candidates += (Join-Path $env:NUGET_PACKAGES 'dotnet-stryker\5.0.0\tools\net10.0\any\Stryker.CLI.dll')
    }
    foreach ($c in $candidates) {
        if ($c -and (Test-Path $c)) { return $c }
    }
    $found = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\dotnet-stryker') -Recurse -Filter 'Stryker.CLI.dll' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { return $found.FullName }
    throw 'Stryker.CLI.dll not found in NuGet package cache. Restore tools/orch-mutation/dotnet-tools.json first.'
}

function Parse-MutationReport {
    param([string]$ReportPath, [string]$SuiteName, [double]$ElapsedSec, [double]$Threshold)
    if (-not (Test-Path $ReportPath)) {
        return [ordered]@{
            suite         = $SuiteName
            reportPath    = $ReportPath
            mutationScore = 0.0
            killed        = 0
            survived      = 0
            timeout       = 0
            noCoverage    = 0
            compileError  = 0
            ignored       = 0
            totalScored   = 0
            passed        = $false
            elapsedSec    = [math]::Round($ElapsedSec, 2)
            files         = @()
        }
    }

    $report = Get-Content -Path $ReportPath -Raw | ConvertFrom-Json
    $totK = 0; $totS = 0; $totT = 0; $totNC = 0; $totCE = 0; $totIG = 0
    $fileRows = New-Object System.Collections.Generic.List[object]

    foreach ($prop in $report.files.PSObject.Properties) {
        $mutants = @($prop.Value.mutants)
        $k = @($mutants | Where-Object { $_.status -eq 'Killed' }).Count
        $s = @($mutants | Where-Object { $_.status -eq 'Survived' }).Count
        $t = @($mutants | Where-Object { $_.status -eq 'Timeout' }).Count
        $nc = @($mutants | Where-Object { $_.status -eq 'NoCoverage' }).Count
        $ce = @($mutants | Where-Object { $_.status -eq 'CompileError' }).Count
        $ig = @($mutants | Where-Object { $_.status -eq 'Ignored' }).Count

        $totK += $k; $totS += $s; $totT += $t; $totNC += $nc; $totCE += $ce; $totIG += $ig
        $den = $k + $t + $s + $nc
        if ($den -gt 0) {
            $fileRows.Add([ordered]@{
                file          = (Split-Path $prop.Name -Leaf)
                mutationScore = [math]::Round(100.0 * ($k + $t) / $den, 2)
                killed        = $k
                survived      = $s
                timeout       = $t
                noCoverage    = $nc
            })
        }
    }

    $totDen = $totK + $totT + $totS + $totNC
    $score = if ($totDen -gt 0) { [math]::Round(100.0 * ($totK + $totT) / $totDen, 2) } else { 0.0 }

    return [ordered]@{
        suite         = $SuiteName
        reportPath    = $ReportPath
        mutationScore = $score
        killed        = $totK
        survived      = $totS
        timeout       = $totT
        noCoverage    = $totNC
        compileError  = $totCE
        ignored       = $totIG
        totalScored   = $totDen
        passed        = ($totDen -gt 0 -and $score -ge $Threshold)
        elapsedSec    = [math]::Round($ElapsedSec, 2)
        files         = $fileRows
    }
}

function Invoke-DotNetStrykerSuite {
    param([string]$SuiteName, [string]$TestCsprojRel, [string]$StrykerDll, [double]$Threshold)
    $suiteDir = Join-Path $here $SuiteName
    $outDir = Join-Path $artRoot $SuiteName
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    Write-Host "`n=== [STRYKER GATE] Running .NET suite: $SuiteName ===" -ForegroundColor Cyan
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Push-Location $suiteDir
    try {
        & dotnet build $TestCsprojRel -c Debug --no-incremental --nologo -v quiet | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "Baseline build failed for $SuiteName (exit $LASTEXITCODE)"
        }
        & dotnet test $TestCsprojRel -c Debug --no-build --nologo | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "Baseline tests failed for $SuiteName (exit $LASTEXITCODE)"
        }
        & dotnet $StrykerDll -O $outDir | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "Stryker.NET failed for $SuiteName (exit $LASTEXITCODE)"
        }
    }
    finally {
        Pop-Location
        $sw.Stop()
    }

    $reportPath = Join-Path $outDir 'reports\mutation-report.json'
    return Parse-MutationReport -ReportPath $reportPath -SuiteName $SuiteName -ElapsedSec $sw.Elapsed.TotalSeconds -Threshold $Threshold
}

function Invoke-JsStrykerSuite {
    param([double]$Threshold)
    $suiteDir = Join-Path $here 'js-oracles'
    $outDir = Join-Path $artRoot 'js-oracles\reports'
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    Write-Host "`n=== [STRYKER GATE] Running JS suite: js-oracles ===" -ForegroundColor Cyan
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    Push-Location $suiteDir
    try {
        & npm test | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "Baseline Vitest failed for js-oracles (exit $LASTEXITCODE)"
        }
        & npm run mutate | Out-Host
        if ($LASTEXITCODE -ne 0) {
            throw "StrykerJS failed for js-oracles (exit $LASTEXITCODE)"
        }
    }
    finally {
        Pop-Location
        $sw.Stop()
    }

    $reportPath = Join-Path $outDir 'mutation-report.json'
    return Parse-MutationReport -ReportPath $reportPath -SuiteName 'js-oracles' -ElapsedSec $sw.Elapsed.TotalSeconds -Threshold $Threshold
}

$requested = if ($Suite -eq 'all') { @('combat', 'worldsim', 'orch-core', 'js-oracles') } else { @($Suite) }
$needsDotNet = @($requested | Where-Object { $_ -ne 'js-oracles' }).Count -gt 0
$strykerDll = if ($needsDotNet) { Resolve-StrykerNetDll } else { $null }

$results = New-Object System.Collections.Generic.List[object]
foreach ($s in $requested) {
    switch ($s) {
        'combat'     { $results.Add((Invoke-DotNetStrykerSuite -SuiteName 'combat' -TestCsprojRel 'tests\OrchMutation.Combat.Tests.csproj' -StrykerDll $strykerDll -Threshold $MinScore)) }
        'worldsim'   { $results.Add((Invoke-DotNetStrykerSuite -SuiteName 'worldsim' -TestCsprojRel 'tests\OrchMutation.WorldSim.Tests.csproj' -StrykerDll $strykerDll -Threshold $MinScore)) }
        'orch-core'  { $results.Add((Invoke-DotNetStrykerSuite -SuiteName 'orch-core' -TestCsprojRel 'tests\OrchMutation.OrchCore.Tests.csproj' -StrykerDll $strykerDll -Threshold $MinScore)) }
        'js-oracles' { $results.Add((Invoke-JsStrykerSuite -Threshold $MinScore)) }
    }
}

$summaryPath = Join-Path $artRoot 'latest-summary.json'
$allPassed = (@($results | Where-Object { -not $_.passed }).Count -eq 0)

# Merge with any prior summary suites when running a single suite so latest-summary.json stays comprehensive
$suiteMap = [ordered]@{}
if ($Suite -ne 'all' -and (Test-Path $summaryPath)) {
    try {
        $prev = Get-Content -Path $summaryPath -Raw | ConvertFrom-Json
        if ($prev.suites) {
            foreach ($p in $prev.suites.PSObject.Properties) { $suiteMap[$p.Name] = $p.Value }
        }
    } catch { }
}
foreach ($r in $results) { $suiteMap[$r.suite] = $r }

$summary = [ordered]@{
    generatedUtc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
    minScore     = $MinScore
    requested    = $requested
    allPassed    = $allPassed
    suites       = $suiteMap
}
$summary | ConvertTo-Json -Depth 6 | Set-Content -Path $summaryPath -Encoding UTF8

Write-Host "`n================ STRYKER MUTATION GATE SUMMARY ================" -ForegroundColor Yellow
foreach ($r in $results) {
    $tag = if ($r.passed) { 'PASS' } else { 'FAIL' }
    $color = if ($r.passed) { 'Green' } else { 'Red' }
    Write-Host ("[{0}] {1,-12} Score={2,6:F2}% (min {3}%) | K={4} T={5} S={6} NC={7} | {8}s" -f `
        $tag, $r.suite, $r.mutationScore, $MinScore, $r.killed, $r.timeout, $r.survived, $r.noCoverage, $r.elapsedSec) -ForegroundColor $color
}
Write-Host "Summary written: $summaryPath"

if (-not $allPassed) { exit 1 }
exit 0
