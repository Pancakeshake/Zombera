#requires -Version 5.1
<#
    Builds and runs the offline crafting lab (`all`: validate | golden | xp | quality | salvage |
    export | items | stations), then prints the summary the lab wrote. `items` is check-only, so run
    `items --write` first after editing data/material-items.json.
    Exits with the lab's exit code: 0 only when every command passes.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'lab\Zombera.OfflineCrafting.Lab.csproj'
$repo = Split-Path -Parent (Split-Path -Parent $root)
$summary = Join-Path $repo 'artifacts\crafting\lab\summary.txt'

if (-not (Test-Path $project)) {
    Write-Host "FAIL: lab project not found: $project" -ForegroundColor Red
    exit 1
}

Write-Host "=== Zombera.OfflineCrafting.Lab ===" -ForegroundColor Cyan
& dotnet run --project $project -c Release -- all
$labExit = $LASTEXITCODE

Write-Host ''
if (Test-Path $summary) {
    Write-Host "--- artifacts\crafting\lab\summary.txt ---" -ForegroundColor Cyan
    Get-Content -Path $summary
} else {
    Write-Host "FAIL: the lab did not write summary.txt (runner exit $labExit)." -ForegroundColor Red
}

exit $labExit
