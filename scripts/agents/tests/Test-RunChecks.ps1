<#
.SYNOPSIS
    Tests Run-Checks.ps1's one-line-per-script report.

.DESCRIPTION
    Runs the real Run-Checks.ps1 against temp scripts under this lab's test-state: a pass,
    a fail, a missing path and a timeout, plus a temp git repo for -StatusRepo. No dsh,
    no network. Exit 0 means all passed.
#>
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$agents = Split-Path $PSScriptRoot
$runChecks = Join-Path $agents 'Run-Checks.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = Join-Path $labRoot 'test-state'
$root = Join-Path $testState ('run-checks-test-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:failures = 0
$script:passes = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Quote-Arg([string] $Value) {
    if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }
    return $Value
}

# Run Run-Checks.ps1 in a child so its exit code cannot end this suite.
function Invoke-RunChecks([string[]] $CliArgs, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $runChecks) + $CliArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { $null = Stop-OrchTestTree -RootId $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    return [pscustomobject]@{
        exited = $exited
        exit   = $(if ($p.HasExited) { $p.ExitCode } else { -999 })
        stdout = $stdout
        stderr = $stderr
        lines  = @($stdout -split "`r?`n" | Where-Object { $_.Trim().Length -gt 0 })
    }
}

function Write-Fixture([string] $Name, [string] $Body) {
    $path = Join-Path $root $Name
    [IO.File]::WriteAllText($path, $Body, $utf8)
    return $path
}

$passPath = Write-Fixture 'pass.ps1' "Write-Output '3 passed, 0 failed'`r`nexit 0`r`n"
$failPath = Write-Fixture 'fail.ps1' "Write-Output '0 failed'`r`nWrite-Output 'FAIL: x'`r`nexit 3`r`n"
$missingPath = Join-Path $root 'missing.ps1'
$timeoutPidFile = Join-Path $root 'timeout.pid'
$timeoutBody = "Set-Content -LiteralPath '__PIDFILE__' -Value `$PID`r`nStart-Sleep -Seconds 30`r`n"
$timeoutPath = Write-Fixture 'timeout.ps1' $timeoutBody.Replace('__PIDFILE__', $timeoutPidFile.Replace("'", "''"))

function Test-AllScripts {
    Write-Host 'four scripts: order, exit codes, FAIL counting, logs and final checks line'
    $logs = Join-Path $root 'logs-all'
    $list = $passPath + ',' + $failPath + ',' + $missingPath + ',' + $timeoutPath
    $r = Invoke-RunChecks @('-Script', $list, '-LogDir', $logs, '-TimeoutSeconds', '2')
    Check 'exit code is 1 when a script failed' ($r.exit -eq 1) "exit=$($r.exit) $($r.stderr)"
    Check 'one line per script, then logs and checks' ($r.lines.Count -eq 6) ($r.lines -join ' | ')
    Check 'pass line' ($r.lines[0] -match '^pass exit 0, \d+\.\d s, FAIL lines 0, last: 3 passed, 0 failed$') $r.lines[0]
    Check 'fail line counts only the uppercase FAIL' ($r.lines[1] -match '^fail exit 3, \d+\.\d s, FAIL lines 1, last: FAIL: x$') $r.lines[1]
    Check 'missing line' ($r.lines[2] -eq 'missing missing') $r.lines[2]
    Check 'timeout line' ($r.lines[3] -eq 'timeout timeout after 2 s') $r.lines[3]
    Check 'logs line' ($r.lines[4] -eq ('logs: ' + $logs)) $r.lines[4]
    Check 'final checks line' ($r.lines[5] -eq 'checks: 4 scripts, 3 failed') $r.lines[5]

    foreach ($name in 'pass', 'fail', 'timeout') {
        Check "$name log exists" (Test-Path (Join-Path $logs ($name + '.log'))) ''
    }
    Check 'missing script made no log' (-not (Test-Path (Join-Path $logs 'missing.log'))) ''
    $failLog = Get-Content (Join-Path $logs 'fail.log') -Raw
    Check 'fail log keeps all its lines' ($failLog -match '0 failed' -and $failLog -match 'FAIL: x') ''

    $timeoutPid = 0
    if (Test-Path $timeoutPidFile) { $timeoutPid = [int]((Get-Content $timeoutPidFile -Raw).Trim()) }
    Check 'the timeout script started and wrote its pid' ($timeoutPid -gt 0) "pid=$timeoutPid"
    Check 'the timed-out child is gone afterwards' ($timeoutPid -gt 0 -and -not (Get-Process -Id $timeoutPid -ErrorAction SilentlyContinue)) "pid=$timeoutPid"
}

function Test-PassOnly {
    Write-Host 'a clean run exits 0'
    $r = Invoke-RunChecks @('-Script', $passPath, '-LogDir', (Join-Path $root 'logs-pass'))
    Check 'exit code is 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'final checks line says no failure' ($r.lines[$r.lines.Count - 1] -eq 'checks: 1 scripts, 0 failed') ($r.lines -join ' | ')
}

function Test-NoScript {
    Write-Host 'no -Script exits 2 with a usage line'
    $r = Invoke-RunChecks @()
    Check 'exit code is 2' ($r.exit -eq 2) "exit=$($r.exit) $($r.stderr)"
    Check 'usage line' ($r.lines.Count -ge 1 -and $r.lines[0].StartsWith('usage: Run-Checks.ps1')) $r.stdout
}

function Test-StatusRepo {
    Write-Host '-StatusRepo reports the line count and md5 of git status --short'
    $repo = Join-Path $root 'status-repo'
    $null = New-Item -ItemType Directory -Path $repo -Force
    $null = & git -C $repo init -q 2>&1
    [IO.File]::WriteAllText((Join-Path $repo 'changed.txt'), "one`n", $utf8)
    $logs = Join-Path $root 'logs-status'
    $r = Invoke-RunChecks @('-Script', $passPath, '-LogDir', $logs, '-StatusRepo', $repo)
    Check 'exit code is 0 with one clean script' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    $statusLines = @($r.lines | Where-Object { $_.StartsWith('status ') })
    Check 'one status line' ($statusLines.Count -eq 1) ($r.lines -join ' | ')

    $gitLines = @(& git -C $repo status --short)
    $gitText = ($gitLines -join "`n") + "`n"
    $md5 = [Security.Cryptography.MD5]::Create()
    try { $expectedHash = [BitConverter]::ToString($md5.ComputeHash($utf8.GetBytes($gitText))).Replace('-', '').ToLowerInvariant() } finally { $md5.Dispose() }
    $expected = 'status {0}: 1 lines, md5 {1}' -f $repo, $expectedHash
    Check 'status line has the line count and md5 of the output' ($statusLines.Count -eq 1 -and $statusLines[0] -eq $expected) "want=$expected got=$($statusLines -join ' | ')"
    Check 'checks line comes last' ($r.lines[$r.lines.Count - 1] -eq 'checks: 1 scripts, 0 failed') ($r.lines -join ' | ')
}

# --- run ------------------------------------------------------------------------
$cases = 'Test-AllScripts', 'Test-PassOnly', 'Test-NoScript', 'Test-StatusRepo'
try {
    foreach ($c in $cases) {
        if ($Only -and $c -notlike "*$Only*") { continue }
        & $c
    }
}
finally {
    if ($script:failures -gt 0) { Write-Host "`nEvidence kept in $root" }
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed."
if ($script:failures -gt 0) { exit 1 }
Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
exit 0
