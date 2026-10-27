# One-command, re-runnable crosscheck. Windows PowerShell 5.1 (no pwsh, no &&).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline\crosscheck\run-crosscheck.ps1
#
# Builds tools\offline\crosscheck\Crosscheck.csproj (links the real builders from the worktree, no
# copies) and runs the differential corpus. Writes out\summary.txt, out\cases.csv and
# out\disagreements.txt next to this script.

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Crosscheck.csproj'
if (-not (Test-Path $project)) { throw "Missing project: $project" }
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet not on PATH' }

Write-Host "crosscheck: $project"
Push-Location $PSScriptRoot
try {
    & dotnet run -c Release --project $project
    if ($LASTEXITCODE -ne 0) { throw "crosscheck failed (dotnet exit $LASTEXITCODE)" }
}
finally {
    Pop-Location
}

Write-Host ''
Write-Host "artifacts: $(Join-Path $PSScriptRoot 'out')"
