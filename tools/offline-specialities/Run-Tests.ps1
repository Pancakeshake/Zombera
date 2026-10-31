#requires -Version 5.1
<#
    Runs the offline specialities tests through the NUnitLite console host (never `dotnet test`:
    VSTest's testhost is denied here). Prints `tests=N failed=M` and exits non-zero on failure.
    Build output stays under tools\offline-specialities\ (bin/ and obj/).
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'Zombera.Specialities.Tests.csproj'
$xml = Join-Path $root 'obj\results.xml'

if (Test-Path $xml) { Remove-Item -Force $xml }
New-Item -ItemType Directory -Force -Path (Split-Path -Parent $xml) | Out-Null

Write-Host '=== Zombera.Specialities.Tests ===' -ForegroundColor Cyan
& dotnet run --project $project -c Debug -- "--result=$xml;format=nunit3" --labels=Off
$runnerExit = $LASTEXITCODE

if (-not (Test-Path $xml)) {
    Write-Host "FAIL: no NUnit result XML produced (runner exit $runnerExit)." -ForegroundColor Red
    Write-Host 'tests=0 failed=1'
    exit 1
}

$doc = [xml](Get-Content -Path $xml -Raw)
$nodes = $doc.SelectNodes("//*[local-name()='test-case']")
$passed = 0
$failed = 0
foreach ($node in $nodes) {
    $result = [string]$node.result
    if ($result -eq 'Passed') {
        $passed++
    }
    elseif ($result -eq 'Failed') {
        $failed++
        $messageNode = $node.SelectSingleNode(".//*[local-name()='message']")
        $message = ''
        if ($null -ne $messageNode) { $message = $messageNode.InnerText.Trim() }
        if ($message.Length -gt 400) { $message = $message.Substring(0, 400) + ' ...' }
        Write-Host ("FAIL {0}`n     {1}" -f [string]$node.name, ($message -replace "`r?`n", ' ')) -ForegroundColor Yellow
    }
}

$total = $passed + $failed
Write-Host ''
Write-Host ("tests={0} failed={1}" -f $total, $failed)
if ($failed -eq 0 -and $passed -gt 0) {
    exit 0
}

exit 1
