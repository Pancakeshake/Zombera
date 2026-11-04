# E1 money lab: build, run, write artifacts/money/e1, verify the gates and cross-process determinism.
# Exits non-zero if any gate fails, the lab errors, or the two summary.json files differ.
$ErrorActionPreference = "Stop"

$here = $PSScriptRoot
$root = (Resolve-Path (Join-Path $here "..\..\..")).Path
$project = Join-Path $here "Lab\Zombera.MoneyLab.csproj"
$outDir = Join-Path $root "artifacts\money\e1"
New-Item -ItemType Directory -Force $outDir | Out-Null

Write-Host "building $project"
& dotnet build $project -c Release
if ($LASTEXITCODE -ne 0) {
    Write-Host "BUILD FAILED ($LASTEXITCODE)"
    exit $LASTEXITCODE
}

Write-Host "running the lab (first pass)"
& dotnet run --project $project -c Release --no-build
$firstExit = $LASTEXITCODE
if ($firstExit -ne 0) {
    Write-Host "GATES FAILED or lab error (exit $firstExit); see $outDir\report.md"
    exit $firstExit
}

$summaryPath = Join-Path $outDir "summary.json"
$reportPath = Join-Path $outDir "report.md"
$firstHash = (Get-FileHash $summaryPath -Algorithm SHA256).Hash

Write-Host "running the lab (determinism pass)"
& dotnet run --project $project -c Release --no-build
if ($LASTEXITCODE -ne 0) {
    Write-Host "SECOND RUN FAILED ($LASTEXITCODE)"
    exit $LASTEXITCODE
}

$secondHash = (Get-FileHash $summaryPath -Algorithm SHA256).Hash
if ($firstHash -ne $secondHash) {
    Write-Host "DETERMINISM FAILED: $firstHash != $secondHash"
    exit 1
}

# The generated report is capped at 120 lines. A later "## E1b" append is a signed report block,
# not generator output, so it is excluded from the length check.
$content = Get-Content $reportPath
$e1b = $content | Select-String -SimpleMatch "## E1b" | Select-Object -First 1
$lines = if ($null -ne $e1b) { $e1b.LineNumber - 1 } else { $content.Count }
if ($lines -gt 120) {
    Write-Host "REPORT TOO LONG: $lines lines (max 120)"
    exit 1
}

$charts = @("price_vs_skill.png", "cash_worth.png", "trader_cash.png", "strategy_income.png", "stock.png")
foreach ($chart in $charts) {
    $path = Join-Path $outDir $chart
    if (-not (Test-Path $path)) {
        Write-Host "MISSING CHART: $path"
        exit 1
    }
}

Write-Host "PASS: all gates, determinism $firstHash, report $lines lines, 5 charts in $outDir"
exit 0
