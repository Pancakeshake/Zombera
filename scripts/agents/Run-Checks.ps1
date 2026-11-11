# Run-Checks.ps1 - run check scripts one at a time and print one line per script.
# Windows PowerShell 5.1 only. It creates -LogDir and writes one log per script;
# it never edits, retries or deletes anything.
#
# Usage:
#   Run-Checks.ps1 -Script <path>[,<path>...] [-LogDir <dir>] [-TimeoutSeconds 1200]
#                  [-StatusRepo <repo dir> [-StatusPath <path>[,<path>...]]]
#
# Exit 0 when no script failed, 1 when one did, 2 with no -Script.
[CmdletBinding()]
param(
    [string[]] $Script,
    [string] $LogDir,
    [int] $TimeoutSeconds = 1200,
    [string] $StatusRepo,
    [string[]] $StatusPath
)

$ErrorActionPreference = 'Stop'
# -File passes "<a>,<b>" as one string, so split the lists here as well as when bound as arrays.
$Script = @($Script | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
$StatusPath = @($StatusPath | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if (-not $Script -or $Script.Count -eq 0) {
    Write-Output 'usage: Run-Checks.ps1 -Script <path>[,<path>...] [-LogDir <dir>] [-TimeoutSeconds 1200] [-StatusRepo <repo dir> [-StatusPath <path>[,<path>...]]]'
    exit 2
}
if ($TimeoutSeconds -lt 1) { $TimeoutSeconds = 1 }

if ([string]::IsNullOrWhiteSpace($LogDir)) {
    $LogDir = Join-Path ([IO.Path]::GetTempPath()) ('run-checks-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID)
}
$null = New-Item -ItemType Directory -Path $LogDir -Force
$cwd = (Get-Location).Path
$utf8 = New-Object System.Text.UTF8Encoding($false)
$failed = 0

foreach ($path in $Script) {
    $name = [IO.Path]::GetFileNameWithoutExtension($path)
    $full = $path
    try { $full = [IO.Path]::GetFullPath((Join-Path $cwd $path)) } catch { }
    if (-not [IO.File]::Exists($full)) {
        Write-Output "$name missing"
        $failed++
        continue
    }

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'powershell.exe'
    $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $full + '"'
    $psi.WorkingDirectory = $cwd
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $started = Get-Date
    $null = $proc.Start()
    $outRead = $proc.StandardOutput.ReadToEndAsync()
    $errRead = $proc.StandardError.ReadToEndAsync()
    $exited = $proc.WaitForExit($TimeoutSeconds * 1000)
    $seconds = ((Get-Date) - $started).TotalSeconds

    if (-not $exited) {
        if (-not (Get-Command Stop-OrchProcessTree -ErrorAction SilentlyContinue)) {
            . (Join-Path (Split-Path $PSScriptRoot -Parent) 'orch\OrchProcessTree.ps1')
        }
        $null = Stop-OrchProcessTree -RootId $proc.Id -StartedAfter $started
        $null = $proc.WaitForExit(5000)
    }

    $stdout = ''; $stderr = ''
    try { if ($outRead.Wait(5000)) { $stdout = $outRead.Result } } catch { }
    try { if ($errRead.Wait(5000)) { $stderr = $errRead.Result } } catch { }
    $text = $stdout + $stderr
    [IO.File]::WriteAllText((Join-Path $LogDir ($name + '.log')), $text, $utf8)

    if (-not $exited) {
        Write-Output ("{0} timeout after {1} s" -f $name, $TimeoutSeconds)
        $failed++
        continue
    }

    $lines = @($text -split "`r?`n" | Where-Object { $_.Trim().Length -gt 0 })
    $failLines = 0
    foreach ($line in $lines) { if ($line.Contains('FAIL')) { $failLines++ } }
    $last = if ($lines.Count -gt 0) { $lines[$lines.Count - 1] } else { '' }
    if ($last.Length -gt 200) { $last = $last.Substring(0, 200) }
    $secs = [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0:0.0}', $seconds)
    Write-Output ("{0} exit {1}, {2} s, FAIL lines {3}, last: {4}" -f $name, $proc.ExitCode, $secs, $failLines, $last)
    if ($proc.ExitCode -ne 0) { $failed++ }
}

if ($StatusRepo) {
    $statusArgs = @('-C', $StatusRepo, 'status', '--short')
    if ($StatusPath -and $StatusPath.Count -gt 0) { $statusArgs += '--'; $statusArgs += $StatusPath }
    $statusLines = @()
    try { $statusLines = @(& git @statusArgs 2>&1 | ForEach-Object { [string]$_ }) } catch { }
    $statusText = if ($statusLines.Count -gt 0) { ($statusLines -join "`n") + "`n" } else { '' }
    $md5 = [Security.Cryptography.MD5]::Create()
    try { $hash = [BitConverter]::ToString($md5.ComputeHash($utf8.GetBytes($statusText))).Replace('-', '').ToLowerInvariant() } finally { $md5.Dispose() }
    Write-Output ("status {0}: {1} lines, md5 {2}" -f $StatusRepo, $statusLines.Count, $hash)
}

Write-Output "logs: $LogDir"
Write-Output ("checks: {0} scripts, {1} failed" -f $Script.Count, $failed)
if ($failed -eq 0) { exit 0 }
exit 1
