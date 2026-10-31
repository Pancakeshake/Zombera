#requires -Version 5.1
<#
    One-command rerun for the offline contact-frame analysis.

      .\Run-Contact.ps1

    1. Builds tools\offline-combat\contact\ContactFrames.csproj and the NUnitLite test project.
    2. Runs the tests. Exit 0 requires every test to pass.
    3. If artifacts\offline-combat\contact\samples.csv exists, runs the analysis and prints the table.
       Otherwise prints "samples.csv absent - run MeasureContactFrames in Unity first" and still exits 0.

    The Unity job that produces samples.csv is NOT run here and is never invoked from this script.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$analysisProject = Join-Path $root 'ContactFrames.csproj'
$testProject = Join-Path $root 'Tests\ContactFrames.Tests.csproj'
$resultsDirectory = Join-Path $root 'TestResults'
$resultXml = Join-Path $resultsDirectory 'results.xml'
$repoRoot = (Resolve-Path (Join-Path $root '..\..\..')).Path
$samplesCsv = Join-Path $repoRoot 'artifacts\offline-combat\contact\samples.csv'

New-Item -ItemType Directory -Force -Path $resultsDirectory | Out-Null
if (Test-Path $resultXml) { Remove-Item -Force $resultXml }

Write-Host '=== Build ===' -ForegroundColor Cyan
& dotnet build $testProject -c Release -v minimal
if ($LASTEXITCODE -ne 0) {
    Write-Host "Build failed (exit $LASTEXITCODE)." -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host ''
Write-Host '=== Tests ===' -ForegroundColor Cyan
& dotnet run --project $testProject -c Release --no-build -- "--result=$resultXml;format=nunit3" --labels=Off
$testExit = $LASTEXITCODE

if (-not (Test-Path $resultXml)) {
    Write-Host "No NUnit result XML was produced (runner exit $testExit)." -ForegroundColor Red
    exit 1
}

$document = [xml](Get-Content -Path $resultXml -Raw)
$cases = @($document.SelectNodes("//*[local-name()='test-case']"))
$passed = @($cases | Where-Object { $_.result -eq 'Passed' }).Count
$failed = @($cases | Where-Object { $_.result -eq 'Failed' }).Count
$skipped = @($cases | Where-Object { $_.result -eq 'Skipped' -or $_.result -eq 'Inconclusive' }).Count
$total = $cases.Count

Write-Host ''
Write-Host ("Tests: {0} passed, {1} failed, {2} skipped (total {3})" -f $passed, $failed, $skipped, $total)

if ($failed -gt 0 -or $testExit -ne 0) {
    foreach ($case in @($cases | Where-Object { $_.result -eq 'Failed' } | Select-Object -First 5)) {
        $message = $case.SelectSingleNode(".//*[local-name()='message']")
        $text = if ($null -ne $message) { $message.InnerText.Trim() } else { '' }
        Write-Host ("  [{0}] {1}" -f $case.name, ($text -replace "`r?`n", ' ')) -ForegroundColor Yellow
    }
    Write-Host "RESULT: tests failed (runner exit $testExit)." -ForegroundColor Red
    exit 1
}

Write-Host ''
if (Test-Path $samplesCsv) {
    Write-Host '=== Analysis ===' -ForegroundColor Cyan
    & dotnet run --project $analysisProject -c Release --no-build -- $samplesCsv
    exit $LASTEXITCODE
}

Write-Host 'samples.csv absent — run MeasureContactFrames in Unity first'
exit 0
