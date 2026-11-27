<#
.SYNOPSIS
    Proves the shared orch lab guard.
.DESCRIPTION
    A copy of a real suite plus TestLabGuard.ps1 is placed under the system temp
    folder (a non-lab path) and must exit 9 with the exact refusal line before it
    writes anything or touches ORCH_ROOT / ORCH_TEST_DEFAULT_ROOT. The same copy
    under test-state, and a tiny probe suite, must be allowed.
    The test drives its own copies, so it does not depend on guard calls already
    being present in the checked-in suites.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('labguard-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
function Assert-OrchLabTestRoot([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $prefix = [IO.Path]::GetFullPath($labRoot).TrimEnd('\') + '\'
    if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a test root outside the lab: $full"
    }
    return $full
}
$StateRoot = Assert-OrchLabTestRoot $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force

$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

$nonLabRoot = $null
$hold = $null

function Invoke-OrchGuardChild {
    param([string] $FilePath, [string] $WorkingDirectory, [hashtable] $Environment = @{})
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $PSHOME 'powershell.exe'
    $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + ($FilePath -replace '"', '\"') + '"'
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($key in @($Environment.Keys)) {
        $psi.EnvironmentVariables[[string]$key] = [string]$Environment[$key]
    }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit(120000)
    if (-not $exited) {
        try { $p.Kill() } catch { }
        $null = $p.WaitForExit(5000)
    }
    $stdout = ''
    $stderr = ''
    try { if ($outTask.Wait(10000)) { $stdout = $outTask.Result } } catch { }
    try { if ($errTask.Wait(10000)) { $stderr = $errTask.Result } } catch { }
    return [pscustomobject]@{
        exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 })
        out = $stdout
        err = $stderr
    }
}

function Get-OrchGuardSnapshot {
    param([string] $Root)
    $files = New-Object System.Collections.Generic.List[object]
    $dirs = New-Object System.Collections.Generic.List[string]
    if (Test-Path -LiteralPath $Root) {
        foreach ($d in @(Get-ChildItem -LiteralPath $Root -Recurse -Directory -Force | Sort-Object FullName)) {
            $dirs.Add($d.FullName.Substring($Root.Length).TrimStart('\'))
        }
        foreach ($f in @(Get-ChildItem -LiteralPath $Root -Recurse -File -Force | Sort-Object FullName)) {
            $rel = $f.FullName.Substring($Root.Length).TrimStart('\')
            $sha = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash
            $files.Add([pscustomobject]@{
                Rel = $rel; Length = $f.Length; Sha = $sha; Ticks = $f.LastWriteTimeUtc.Ticks
            })
        }
    }
    $manifest = (@(@($dirs | ForEach-Object { 'D|' + $_ }) + @($files | ForEach-Object { 'F|' + $_.Rel + '|' + $_.Length + '|' + $_.Sha })) -join "`n")
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        $hash = [BitConverter]::ToString($sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($manifest))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
    }
    return [pscustomobject]@{ Hash = $hash; Files = $files.ToArray(); Dirs = $dirs.ToArray() }
}

function Format-OrchGuardSnapshot {
    param($Snapshot)
    $parts = @()
    foreach ($f in @($Snapshot.Files)) {
        $parts += ($f.Rel + ' ' + $f.Length + ' ' + $f.Sha + ' ' + $f.Ticks)
    }
    return ($parts -join '; ')
}

function Test-OrchGuardSnapshotSame {
    param($Before, $After, [switch] $IgnoreTimes)
    if ($Before.Hash -ne $After.Hash) { return $false }
    if ($Before.Files.Count -ne $After.Files.Count) { return $false }
    if ($Before.Dirs.Count -ne $After.Dirs.Count) { return $false }
    for ($i = 0; $i -lt $Before.Files.Count; $i++) {
        $a = $Before.Files[$i]
        $b = $After.Files[$i]
        if ($a.Rel -cne $b.Rel -or $a.Length -ne $b.Length -or $a.Sha -cne $b.Sha) { return $false }
        if (-not $IgnoreTimes -and $a.Ticks -ne $b.Ticks) { return $false }
    }
    for ($i = 0; $i -lt $Before.Dirs.Count; $i++) {
        if ($Before.Dirs[$i] -cne $After.Dirs[$i]) { return $false }
    }
    return $true
}

function Copy-OrchGuardSuiteCopy {
    param([string] $DestinationDir, [string] $SuiteName = 'Test-Amend.ps1')
    $null = New-Item -ItemType Directory -Path $DestinationDir -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'TestLabGuard.ps1') -Destination $DestinationDir -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $SuiteName) -Destination $DestinationDir -Force
    return (Join-Path $DestinationDir $SuiteName)
}

function Add-OrchGuardCallToSuiteCopy {
    param([string] $SuitePath)
    $text = [IO.File]::ReadAllText($SuitePath)
    $needle = "`$ErrorActionPreference = 'Stop'"
    $at = $text.IndexOf($needle, [StringComparison]::Ordinal)
    if ($at -lt 0) { throw "fixture suite has no ErrorActionPreference line: $SuitePath" }
    $at = $at + $needle.Length
    $inject = "`r`n. (Join-Path `$PSScriptRoot 'TestLabGuard.ps1')`r`nAssert-OrchLabSuite"
    $text = $text.Substring(0, $at) + $inject + $text.Substring($at)
    [IO.File]::WriteAllText($SuitePath, $text, (New-Object System.Text.UTF8Encoding($false)))
}

try {
    Write-Host 'path: Test-OrchLabSuitePath accepts only the suite folder under a lab root'
    $labSuite = Join-Path $labRoot 'scripts\orch\tests'
    $otherLabSuite = 'A:\ZomberaTemp\orch-lab-t19a\test-state\x\scripts\orch\tests'
    $tempSuite = Join-Path ([IO.Path]::GetTempPath()) 'orch-guard-not-a-lab\scripts\orch\tests'
    Check 'the real suite folder is allowed' (Test-OrchLabSuitePath -SuiteRoot $labSuite) $labSuite
    Check 'another suite folder under this lab is allowed' (Test-OrchLabSuitePath -SuiteRoot $otherLabSuite) $otherLabSuite
    Check 'a system-temp folder is refused' (-not (Test-OrchLabSuitePath -SuiteRoot $tempSuite)) $tempSuite
    Check 'another A:\ZomberaTemp folder is refused' (-not (Test-OrchLabSuitePath -SuiteRoot 'A:\ZomberaTemp\orch-guard\scripts\orch\tests'))
    Check 'a C: checkout with a lab-like name is refused' (-not (Test-OrchLabSuitePath -SuiteRoot 'C:\orch-lab-t19a\scripts\orch\tests'))
    Check 'a path with the lab name but a different root is refused' (-not (Test-OrchLabSuitePath -SuiteRoot 'A:\ZomberaTemp2\orch-lab-t19a\scripts\orch\tests'))

    Write-Host 'non-lab: a real suite copy exits 9 before writing or reading a store'
    $tempPrefix = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    $nonLabRoot = Join-Path $tempPrefix ('orch-guard-nonlab-' + [guid]::NewGuid().ToString('N'))
    $nonLabTests = Join-Path $nonLabRoot 'scripts\orch\tests'
    $nonLabSuite = Copy-OrchGuardSuiteCopy -DestinationDir $nonLabTests -SuiteName 'Test-Amend.ps1'
    Add-OrchGuardCallToSuiteCopy -SuitePath $nonLabSuite
    Check 'the temp fixture really is outside the lab' (-not (Test-OrchLabSuitePath -SuiteRoot $nonLabTests)) $nonLabTests

    $sentinel = Join-Path $StateRoot 'sentinel'
    $sentinelEvents = Join-Path $sentinel 'events.jsonl'
    $null = New-Item -ItemType Directory -Path (Join-Path $sentinel 'nested') -Force
    [IO.File]::WriteAllText($sentinelEvents, '{"seq":1,"type":"sentinel","secret":"guard-never-reads-this"}' + "`n", (New-Object System.Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $sentinel 'state.json'), '{"seq":1,"bookings":[]}' + "`n", (New-Object System.Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $sentinel 'nested\keep.txt'), 'sentinel keep' + "`n", (New-Object System.Text.UTF8Encoding($false)))
    $stamp = Get-Date -Year 2020 -Month 1 -Day 2 -Hour 3 -Minute 4 -Second 5 -Millisecond 0
    foreach ($f in @(Get-ChildItem -LiteralPath $sentinel -Recurse -File -Force)) {
        [IO.File]::SetLastWriteTimeUtc($f.FullName, $stamp.ToUniversalTime())
        [IO.File]::SetLastAccessTimeUtc($f.FullName, $stamp.ToUniversalTime())
    }
    $sentinelBefore = Get-OrchGuardSnapshot -Root $sentinel
    $nonLabBefore = Get-OrchGuardSnapshot -Root $nonLabRoot

    $shareLocked = $false
    try {
        $hold = [IO.File]::Open($sentinelEvents, [IO.FileMode]::Open, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
        try {
            $probeStream = [IO.File]::Open($sentinelEvents, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            $probeStream.Close()
        }
        catch [System.IO.IOException] {
            $shareLocked = $true
        }
        $r = Invoke-OrchGuardChild -FilePath $nonLabSuite -WorkingDirectory $nonLabRoot -Environment @{
            ORCH_ROOT = $sentinel
            ORCH_TEST_DEFAULT_ROOT = $sentinel
        }
    }
    finally {
        if ($hold) { $hold.Dispose(); $hold = $null }
    }
    $nonLabAfter = Get-OrchGuardSnapshot -Root $nonLabRoot
    $sentinelAfter = Get-OrchGuardSnapshot -Root $sentinel

    $expectedRefusal = 'refused: orch suites run only in a lab (A:\ZomberaTemp\orch-lab*); this checkout is ' + $nonLabTests
    $errLines = @($r.err -split "`r?`n" | Where-Object { $_.Length -gt 0 })
    $combined = [string]$r.out + [string]$r.err
    Check 'non-lab suite exits 9' ($r.exit -eq 9) "exit=$($r.exit)"
    Check 'stderr is exactly the refusal line' ($errLines.Count -eq 1 -and $errLines[0] -ceq $expectedRefusal) ('err=' + $r.err)
    Check 'stdout is empty (nothing else ran)' ([string]::IsNullOrEmpty($r.out)) ('out=' + $r.out)
    Check 'non-lab folder is byte-identical after the run (nothing written)' (Test-OrchGuardSnapshotSame -Before $nonLabBefore -After $nonLabAfter) (Format-OrchGuardSnapshot $nonLabAfter)
    Check 'the sentinel file set, hashes and write times are unchanged' (Test-OrchGuardSnapshotSame -Before $sentinelBefore -After $sentinelAfter) (Format-OrchGuardSnapshot $sentinelAfter)
    Check 'the sentinel events file was locked with FileShare.None during the run' $shareLocked
    Check 'the child never mentions the ORCH_ROOT sentinel' (-not ($combined -match [regex]::Escape($sentinel))) $combined

    Write-Host 'lab: the same real suite copy is not refused'
    $labRealRoot = Join-Path $StateRoot 'lab-real'
    $labRealTests = Join-Path $labRealRoot 'scripts\orch\tests'
    $labRealSuite = Copy-OrchGuardSuiteCopy -DestinationDir $labRealTests -SuiteName 'Test-Amend.ps1'
    Add-OrchGuardCallToSuiteCopy -SuitePath $labRealSuite
    Check 'the copied lab suite folder passes Test-OrchLabSuitePath' (Test-OrchLabSuitePath -SuiteRoot $labRealTests) $labRealTests
    $r = Invoke-OrchGuardChild -FilePath $labRealSuite -WorkingDirectory $labRealRoot -Environment @{
        ORCH_ROOT = $sentinel
        ORCH_TEST_DEFAULT_ROOT = $sentinel
    }
    $combined = [string]$r.out + [string]$r.err
    $labState = Join-Path $labRealRoot 'test-state'
    Check 'the lab suite copy is not refused with exit 9' ($r.exit -ne 9) "exit=$($r.exit)"
    Check 'the lab run prints no refusal text' (-not ($combined -match '(?i)refused: orch suites run only in a lab')) $combined
    Check 'the lab suite got past the guard and created its test-state' (Test-Path -LiteralPath $labState) $labState

    Write-Host 'lab: a tiny probe suite runs and writes its marker'
    $labProbeRoot = Join-Path $StateRoot 'lab-probe'
    $labProbeTests = Join-Path $labProbeRoot 'scripts\orch\tests'
    $null = New-Item -ItemType Directory -Path $labProbeTests -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'TestLabGuard.ps1') -Destination $labProbeTests -Force
    $probePath = Join-Path $labProbeTests 'Probe-LabGuard.ps1'
    $probeBody = @'
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite
$marker = Join-Path $PSScriptRoot 'guard-allowed.marker'
[IO.File]::WriteAllText($marker, 'allowed', (New-Object System.Text.UTF8Encoding($false)))
exit 0
'@
    [IO.File]::WriteAllText($probePath, $probeBody.Replace("`r`n", "`n").Replace("`n", "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
    $markerPath = Join-Path $labProbeTests 'guard-allowed.marker'
    $r = Invoke-OrchGuardChild -FilePath $probePath -WorkingDirectory $labProbeRoot -Environment @{
        ORCH_ROOT = $sentinel
        ORCH_TEST_DEFAULT_ROOT = $sentinel
    }
    $combined = [string]$r.out + [string]$r.err
    Check 'the lab probe suite exits 0' ($r.exit -eq 0) "exit=$($r.exit) $combined"
    Check 'the lab probe suite prints no refusal text' (-not ($combined -match '(?i)refused: orch suites run only in a lab')) $combined
    Check 'the lab probe suite wrote its marker' ((Test-Path -LiteralPath $markerPath) -and ([IO.File]::ReadAllText($markerPath) -ceq 'allowed')) $markerPath
}
finally {
    if ($hold) { $hold.Dispose() }
    if ($nonLabRoot) {
        $fullNonLab = [IO.Path]::GetFullPath($nonLabRoot)
        $tempPrefix = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
        if ($fullNonLab.StartsWith($tempPrefix, [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $fullNonLab)) {
            Remove-Item -LiteralPath $fullNonLab -Recurse -Force
        }
    }
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
