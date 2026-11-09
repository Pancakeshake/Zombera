#requires -Version 5.1
<#
    Runs the offline power tests through the NUnitLite console host (never `dotnet test`:
    VSTest's testhost is denied by the sandbox). Writes results\results.xml and exits 0 only
    when every test passed. One build node only: the machine is shared with a live editor.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'tests\Zombera.OfflinePower.Tests.csproj'
$results = Join-Path $root 'results'
$xml = Join-Path $results 'results.xml'

if (Test-Path $results) { Remove-Item -Recurse -Force $results }
New-Item -ItemType Directory -Force -Path $results | Out-Null

Write-Host "=== Zombera.OfflinePower.Tests ===" -ForegroundColor Cyan
# `dotnet run` forwards unknown switches to the test program, so cap MSBuild nodes in the build step
# and then run the already-built assembly with --no-build. One node, no node reuse: the box is shared.
$env:MSBUILDDISABLENODEREUSE = '1'
& dotnet build $project -c Debug -m:1
if ($LASTEXITCODE -ne 0) {
    Write-Host "FAIL: build failed (exit $LASTEXITCODE)." -ForegroundColor Red
    exit 1
}

& dotnet run --project $project -c Debug --no-build -- "--result=$xml;format=nunit3" --labels=Off
$runnerExit = $LASTEXITCODE

if (-not (Test-Path $xml)) {
    Write-Host "FAIL: no NUnit result XML produced (runner exit $runnerExit)." -ForegroundColor Red
    exit 1
}

$doc = [xml](Get-Content -Path $xml -Raw)
$nodes = $doc.SelectNodes("//*[local-name()='test-case']")
$passed = 0
$failed = 0
$skipped = 0
$failures = @()
foreach ($node in $nodes) {
    $result = [string]$node.result
    if ($result -eq 'Passed') { $passed++ }
    elseif ($result -eq 'Failed') {
        $failed++
        $messageNode = $node.SelectSingleNode(".//*[local-name()='message']")
        $message = ''
        if ($null -ne $messageNode) { $message = $messageNode.InnerText.Trim() }
        if ($message.Length -gt 400) { $message = $message.Substring(0, 400) + ' ...' }
        $failures += [pscustomobject]@{ Name = [string]$node.name; Message = $message }
    }
    else { $skipped++ }
}

foreach ($failure in $failures) {
    Write-Host ("FAIL {0}`n     {1}" -f $failure.Name, ($failure.Message -replace "`r?`n", ' ')) -ForegroundColor Yellow
}

Write-Host ''
Write-Host ("RESULT: {0} passed, {1} failed, {2} skipped (results: {3})" -f $passed, $failed, $skipped, $xml)
if ($failed -eq 0 -and $passed -gt 0) {
    exit 0
}

exit 1
