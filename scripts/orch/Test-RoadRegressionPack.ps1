# Test-RoadRegressionPack.ps1 — Fixed-camera CLI road QA scorecard + before/after diff pack.
# Runs zero Unity Editor calls; talks only to the running Grand Orchestrator Hub (127.0.0.1:8790).

[CmdletBinding()]
param(
    [string]$Seed = 'seed-1',
    [string]$HubUrl = 'http://127.0.0.1:8790',
    [string]$OutDir = '',
    [string]$BaselineDir = '',
    [int]$Ticks = 2400
)

$ErrorActionPreference = 'Stop'
$env:TEMP = $env:TMP = 'A:\ZomberaTemp\ps-temp'
if (-not (Test-Path $env:TEMP)) { New-Item -ItemType Directory -Force -Path $env:TEMP | Out-Null }

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if (-not $OutDir) {
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    $OutDir = Join-Path $repoRoot "artifacts\orch\road-regression\$Seed-$stamp"
}
$baselineFile = ''
if ($BaselineDir) {
    $baselineFile = if (Test-Path $BaselineDir -PathType Leaf) { $BaselineDir } else { Join-Path $BaselineDir 'scorecard.json' }
}

$scriptPath = Join-Path $PSScriptRoot 'capture-road-regression.mjs'
$nodeArgs = @($scriptPath, '--hub', $HubUrl, '--seed', $Seed, '--out', $OutDir, '--ticks', "$Ticks")
if ($baselineFile) { $nodeArgs += @('--baseline', $baselineFile) }

Write-Host "[RoadRegression] Capturing $Seed -> $OutDir ..." -ForegroundColor Cyan
$raw = & node @nodeArgs
if ($LASTEXITCODE -ne 0) { throw "capture-road-regression.mjs failed (exit $LASTEXITCODE)" }

$scPath = Join-Path $OutDir 'scorecard.json'
$sc = Get-Content $scPath -Raw | ConvertFrom-Json

Write-Host ""
Write-Host "=== ROAD QA SCORECARD ($Seed) ===" -ForegroundColor Green
Write-Host ("  Health Score      : {0}/100  (audit {1} ms)" -f $sc.audit.healthScore, $sc.audit.computeMs)
Write-Host ("  Buried / Floating : {0} (-{1}m) / {2} (+{3}m)" -f $sc.audit.buriedSegments, $sc.audit.worstBuriedM, $sc.audit.floatingSegments, $sc.audit.worstFloatM)
Write-Host ("  Grade / Bldg Clip : {0} (max {1}%) / {2}" -f $sc.audit.gradeSpikes, $sc.audit.maxGradePct, $sc.audit.buildingOverlaps)
Write-Host ("  Lanes / Orphans   : {0} lanes, {1} orphans, {2} dead-ends, {3} SCCs" -f $sc.audit.totalLanes, $sc.audit.orphanLanes, $sc.audit.strandedLanes, $sc.audit.stronglyConnectedComponents)
Write-Host ("  Unity Road Mesh   : {0} roads, {1} junctions, {2} tris ({3} KB ZRM1)" -f $sc.mesh.roads, $sc.mesh.junctions, $sc.mesh.tris, [math]::Round($sc.mesh.bytes / 1024, 1))
Write-Host ("  Drivability Probe : {0}/100  ({1}s sim in {2} ms)" -f $sc.probe.drivabilityScore, $sc.probe.simSeconds, $sc.probe.elapsedMs)
Write-Host ("  Traffic Flow      : {0}/{1} cars, {2}% lane cov, {3} m/s mean, {4} stuck>5s, {5} honks, {6} U-turns" -f $sc.probe.peakActiveCars, $sc.probe.targetCars, $sc.probe.laneCoveragePct, $sc.probe.meanSpeedMps, $sc.probe.stuckCarsOver5s, $sc.probe.honkTotal, $sc.probe.uTurnTotal)
Write-Host ("  Browser Telemetry : {0} console warn/err, {1} page exceptions, {2} HTTP>=400" -f $sc.telemetry.consoleErrors.Count, $sc.telemetry.pageErrors.Count, $sc.telemetry.failedRequests.Count)
Write-Host ("  Output Directory  : {0}" -f $OutDir)

if ($sc.deltaVsBaseline) {
    Write-Host ""
    Write-Host "=== DELTA VS BASELINE ===" -ForegroundColor Yellow
    $d = $sc.deltaVsBaseline
    Write-Host ("  Health: {0:+#;-#;0} | Drivability: {1:+#;-#;0} | Buried: {2:+#;-#;0} | Float: {3:+#;-#;0} | Grade: {4:+#;-#;0} | Orphans: {5:+#;-#;0} | Clips: {6:+#;-#;0} | Stuck>5s: {7:+#;-#;0}" -f $d.healthScore, $d.drivabilityScore, $d.buriedSegments, $d.floatingSegments, $d.gradeSpikes, $d.orphanLanes, $d.buildingOverlaps, $d.stuckCarsOver5s)
}
