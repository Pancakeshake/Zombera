# One-command entry point for the mutation task.
#   powershell -NoProfile -ExecutionPolicy Bypass -File .\Run-Mutation.ps1
# Installs/restores the local Stryker tool, mutates the linked Traffic + OutbreakGate sources against the
# linked NUnit suite, writes stryker-output/reports/mutation-report.{json,html}, then summarises it.
# Stryker mutates in memory; the script snapshots `git status --short Assets` before and after and reports
# any difference rather than silently restoring anything.

[CmdletBinding()]
param(
    [switch]$NoSummary
)

$ErrorActionPreference = 'Stop'
$here = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$repo = (Resolve-Path (Join-Path $here '..\..\..')).Path
Set-Location $here

git -C $repo status --short Assets | Set-Content -Path (Join-Path $here 'git-status-before.txt') -Encoding UTF8

dotnet tool restore
if ($LASTEXITCODE -ne 0) { throw "dotnet tool restore failed ($LASTEXITCODE)" }

dotnet stryker --verbosity info -O stryker-output --log-to-file
$strykerExit = $LASTEXITCODE

git -C $repo status --short Assets | Set-Content -Path (Join-Path $here 'git-status-after.txt') -Encoding UTF8
$before = @(Get-Content -Path (Join-Path $here 'git-status-before.txt') -ErrorAction SilentlyContinue)
$after = @(Get-Content -Path (Join-Path $here 'git-status-after.txt') -ErrorAction SilentlyContinue)
$diff = @(Compare-Object -ReferenceObject $before -DifferenceObject $after)
if ($diff.Count -eq 0) {
    Write-Host 'SOURCE INTEGRITY: git status --short Assets is identical before and after the run (Stryker mutated in memory).'
} else {
    Write-Warning "SOURCE INTEGRITY: Assets status changed during the run ($($diff.Count) line(s)); inspect git-status-before/after.txt."
    $diff | Format-Table -AutoSize | Out-String | Write-Host
}

if (-not $NoSummary) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $here 'Summarize-Mutation.ps1')
}

exit $strykerExit
