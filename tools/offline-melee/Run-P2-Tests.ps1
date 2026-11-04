#requires -Version 5.1
<#
    Builds and runs the P2 real-combat lab (NUnitLite), writes results-p2\results.xml and prints
    the exact pass/fail counts. Nothing outside tools\offline-melee and artifacts\melee\p2 is written.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$labRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $labRoot 'combat-lab\Zombera.MeleeCombatLab.Tests.csproj'
$projectDir = Split-Path $project -Parent
$resultsDir = Join-Path $labRoot 'results-p2'
New-Item -ItemType Directory -Force -Path $resultsDir | Out-Null
$resultPath = Join-Path $resultsDir 'results.xml'

& dotnet build $project -nologo -v:m -p:Configuration=Debug
if ($LASTEXITCODE -ne 0) { throw "combat-lab build failed ($LASTEXITCODE)" }

Push-Location $projectDir
try {
    & dotnet run --no-build --project $project -- "--result=$resultPath;format=nunit3"
    $testExit = $LASTEXITCODE
}
finally {
    Pop-Location
}

if (-not (Test-Path $resultPath)) { throw "no NUnit result XML at $resultPath" }
[xml]$xml = Get-Content $resultPath -Raw
$run = $xml.'test-run'
Write-Host ("P2 combat-lab: total={0} passed={1} failed={2} skipped={3}" -f $run.total, $run.passed, $run.failed, $run.skipped)
exit $testExit
