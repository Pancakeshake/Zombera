#requires -Version 5.1
<#
    Sandbox marathon S1 sweep: runs every building-lab test project (each with its own obj/out,
    per the README), then the offline power suite. One MSBuild node, no node reuse (shared box).
    Writes a one-line RESULT per project to the summary file given by -Summary.
#>
[CmdletBinding()]
param([string]$Summary = '')

$ErrorActionPreference = 'Continue'
$env:MSBUILDDISABLENODEREUSE = '1'
$lab = Split-Path -Parent $MyInvocation.MyCommand.Path
$repo = Resolve-Path (Join-Path $lab '..\..\..')
$projects = @('tests', 'tests-data', 'tests-placement', 'tests-structures', 'tests-raids', 'tests-fire','labtests')
$lines = @()
foreach ($p in $projects) {
    $dir = Join-Path $lab $p
    $proj = Get-ChildItem $dir -Filter *.csproj | Select-Object -First 1
    if ($null -eq $proj) { continue }
    # No BaseIntermediateOutputPath override: it is the default anyway, and as a global property it
    # flows into labtests' ProjectReference, whose restore then overwrites labtests' NUnit assets.
    $out = & dotnet test $proj.FullName -c Release -m:1 -o "$dir\obj\out" 2>&1
    $tail = ($out | Select-String -Pattern '(Passed!|Failed!|error CS|Total tests|Failed )' | Select-Object -Last 8 | ForEach-Object { $_.Line.Trim() }) -join ' | '
    $lines += ('{0} exit={1} :: {2}' -f $p, $LASTEXITCODE, $tail)
}
$powerOut = & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'tools\offline-power\Run-Tests.ps1') 2>&1
$lines += ('power exit={0} :: {1}' -f $LASTEXITCODE, (($powerOut | Select-String -Pattern '(RESULT:|FAIL|error CS)' | Select-Object -Last 8 | ForEach-Object { $_.Line.Trim() }) -join ' | '))
$lines | ForEach-Object { Write-Host $_ }
if ($Summary) { $lines | Set-Content -Path $Summary -Encoding UTF8 }
