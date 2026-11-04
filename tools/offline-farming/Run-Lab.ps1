#requires -Version 5.1
<#
    Builds and runs the offline farming balance lab.
    dotnet is started at Idle priority (CPU rule: Unity play slots are running, one build at a time).
    Writes artifacts\farming-cooking\lab\report.md and exits 0 only when every expectation holds.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$project = Join-Path $root 'lab\Zombera.OfflineFarming.Lab.csproj'

if (-not (Test-Path -LiteralPath $project)) {
    Write-Host "FAIL: lab project not found: $project" -ForegroundColor Red
    exit 2
}

Write-Host '=== Zombera.OfflineFarming.Lab ===' -ForegroundColor Cyan

$dotnet = Get-Command dotnet -ErrorAction Stop

# ProcessStartInfo, not Start-Process: in Windows PowerShell 5.1 a -PassThru process reports an
# empty ExitCode even after WaitForExit, and this script must exit non-zero when a scenario fails.
$startInfo = New-Object System.Diagnostics.ProcessStartInfo
$startInfo.FileName = $dotnet.Source
$startInfo.Arguments = 'run --project "' + $project + '" -c Release --nologo'
$startInfo.UseShellExecute = $false
$startInfo.CreateNoWindow = $true
$startInfo.RedirectStandardOutput = $true
$startInfo.RedirectStandardError = $true

$labProcess = [System.Diagnostics.Process]::Start($startInfo)
try {
    $labProcess.PriorityClass = [System.Diagnostics.ProcessPriorityClass]::Idle
}
catch {
    Write-Host ("WARN: could not set Idle priority: {0}" -f $_.Exception.Message) -ForegroundColor Yellow
}

$stdoutTask = $labProcess.StandardOutput.ReadToEndAsync()
$stderrTask = $labProcess.StandardError.ReadToEndAsync()
$labProcess.WaitForExit()

$stdout = $stdoutTask.Result
$stderr = $stderrTask.Result
if ($stdout) { Write-Host $stdout.TrimEnd() }
if ($stderr) { Write-Host $stderr.TrimEnd() -ForegroundColor Red }

$labExit = $labProcess.ExitCode
Write-Host ("Lab exit code: {0}" -f $labExit)
exit $labExit
