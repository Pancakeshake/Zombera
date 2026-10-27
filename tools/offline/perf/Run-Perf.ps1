#requires -Version 5.1
# One-command perf run for the TrafficLaneGraph (no Unity, no editor).
#   powershell -ExecutionPolicy Bypass -File tools\offline\perf\Run-Perf.ps1
# Optional scales: ... \Run-Perf.ps1 -Scales 1,2,4   (default 1,2,4,8 = 335/670/1340/2680 roads;
# the brief's required trio is 1x/2x/4x, 8x is an extra scaling point)
param(
    [int[]] $Scales = @(1, 2, 4, 8)
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $here 'Zombera.OfflinePerf.csproj'

Write-Host "dotnet run -c Release --project $project -- $($Scales -join ',')"
& dotnet run -c Release --project $project -- ($Scales -join ',')
if ($LASTEXITCODE -ne 0) {
    throw "perf run failed with exit code $LASTEXITCODE"
}
