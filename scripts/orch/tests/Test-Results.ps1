<#
.SYNOPSIS
    Offline tests for T2 `orch results`: compare, readers, truncated tails and the must-detect control.
.DESCRIPTION
    Every state root, fixture, mode file and ledger is under A:\ZomberaTemp\orch-lab\test-state.
    The guard throws before any write that leaves it. Exit 0 only when every check passes.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('results-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = $Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit(120000)
    if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    return [pscustomobject]@{ exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); out = $stdout; err = $stderr }
}

function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs, [hashtable] $Vars = @{}) {
    $all = @($orch) + $OrchArgs + @('-StateRoot', $Root)
    return Invoke-Host $all $Vars
}

function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}

function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    $null = New-Item -ItemType Directory -Path $dir -Force
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}

# One fixture for every run. It reads its numbers from the mode file, prints one summary
# line, and exits with the chosen code.
function New-Fixture([string] $Dir) {
    $body = @'
param([string]$ModeFile)
$map = @{}
if ($ModeFile -and (Test-Path -LiteralPath $ModeFile)) {
    foreach ($line in [IO.File]::ReadAllLines($ModeFile)) {
        $at = $line.IndexOf('=')
        if ($at -gt 0) { $map[$line.Substring(0, $at)] = $line.Substring($at + 1) }
    }
}
$passed = 0; $failed = 0; $skipped = 0; $exit = 0
if ($map.ContainsKey('passed')) { $passed = [int]$map['passed'] }
if ($map.ContainsKey('failed')) { $failed = [int]$map['failed'] }
if ($map.ContainsKey('skipped')) { $skipped = [int]$map['skipped'] }
if ($map.ContainsKey('exit')) { $exit = [int]$map['exit'] }
$text = "RESULT pass=$passed fail=$failed skip=$skipped"
if ($map.ContainsKey('settle') -and $map['settle']) { $text += " settle=$($map['settle'])" }
[Console]::Out.WriteLine($text)
exit $exit
'@
    $path = Join-Path $Dir 'fixture.ps1'
    Write-Text $path $body
    return $path
}

function Write-Mode([string] $Path, [int] $Passed, [int] $Failed, [int] $Skipped, [string] $Settle, [int] $ExitCode) {
    $lines = @("passed=$Passed", "failed=$Failed", "skipped=$Skipped", "settle=$Settle", "exit=$ExitCode")
    Write-Text $Path ($lines -join "`n")
}

function New-CaseTable([string] $Dir, [string] $ModeFile) {
    $entry = [ordered]@{
        name = 'logic'; tier = 1; editor = $false; proven = $true; kind = 'script'
        script = 'fixture.ps1'; args = @('-ModeFile', $ModeFile)
        parse = [ordered]@{ regex = 'RESULT pass=(?<passed>\d+) fail=(?<failed>\d+) skip=(?<skipped>\d+)( settle=(?<settle>\d+))?' }
    }
    $path = Join-Path $Dir 'requirements.json'
    $json = ConvertTo-Json -InputObject ([ordered]@{ requirements = @($entry) }) -Depth 8
    Write-Text $path $json
    return $path
}

function Read-Ledger([string] $Root) {
    $path = Join-Path $Root 'results\results.jsonl'
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $out = @()
    foreach ($line in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
        if ($line.Length -gt 0) {
            try { $out += (ConvertFrom-Json -InputObject $line) } catch { }
        }
    }
    return @($out)
}

function Get-RunId([string] $Text) {
    $m = [regex]::Match($Text, 'CHECK run=(\S+) verdict=(\S+)')
    if (-not $m.Success) { return $null }
    return [string]$m.Groups[1].Value
}

function Invoke-CheckRun([string] $Root, [string] $Table, [string] $Repo, [string] $Paths, [hashtable] $Vars = @{}) {
    $args = @('check', '-Requirements', 'logic', '-RequirementsFile', $Table, '-Repo', $Repo, '-Agent', 'tester')
    if (-not [string]::IsNullOrWhiteSpace($Paths)) { $args += @('-Paths', $Paths) }
    return Invoke-OrchCli $Root $args $Vars
}

function Test-Same {
    Write-Host 'same: two identical runs have equal head/pathsHash and compare SAME'
    $d = New-Case 'same'
    $null = New-Fixture $d
    $mode = Join-Path $d 'mode.txt'
    $table = New-CaseTable $d $mode
    $data = Join-Path $d 'data.txt'
    Write-Text $data "unchanged`n"
    Write-Mode $mode 5 0 0 '' 0
    $a = Invoke-CheckRun $d $table $d 'data.txt'
    $b = Invoke-CheckRun $d $table $d 'data.txt'
    Check 'both checks pass' ($a.exit -eq 0 -and $b.exit -eq 0) "a=$($a.exit) b=$($b.exit) $($a.err) $($b.err)"
    $runA = Get-RunId $a.out; $runB = Get-RunId $b.out
    Check 'two run ids' ((-not [string]::IsNullOrWhiteSpace($runA)) -and (-not [string]::IsNullOrWhiteSpace($runB)) -and $runA -ne $runB) "$runA / $runB"
    $ledger = @(Read-Ledger $d)
    Check 'two ledger records with equal head and pathsHash' ($ledger.Count -eq 2 -and [string]$ledger[0].head -eq [string]$ledger[1].head -and [string]$ledger[0].pathsHash -eq [string]$ledger[1].pathsHash -and -not [string]::IsNullOrWhiteSpace([string]$ledger[0].pathsHash)) ($ledger | ConvertTo-Json -Depth 5)
    $r = Invoke-OrchCli $d @('results', 'compare', $runA, $runB)
    Check 'compare exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'compare says SAME' ($r.out -match 'SAME logic') $r.out
    Check 'compare shows head and pathsHash for both runs' ($r.out -match 'runA=\S+ head=\S+ pathsHash=\S+' -and $r.out -match 'runB=\S+ head=\S+ pathsHash=\S+') $r.out
    $ma = [regex]::Match($r.out, 'runA=\S+ head=(\S*) pathsHash=(\S*)')
    $mb = [regex]::Match($r.out, 'runB=\S+ head=(\S*) pathsHash=(\S*)')
    Check 'the displayed head and pathsHash are equal' ($ma.Success -and $mb.Success -and $ma.Groups[1].Value -eq $mb.Groups[1].Value -and $ma.Groups[2].Value -eq $mb.Groups[2].Value) $r.out
}

function Test-CountDrop {
    Write-Host 'count drop: 5 -> 4 passed is REGRESSION and the broken switch is detected'
    $d = New-Case 'countdrop'
    $null = New-Fixture $d
    $mode = Join-Path $d 'mode.txt'
    $table = New-CaseTable $d $mode
    Write-Mode $mode 5 0 0 '' 0
    $a = Invoke-CheckRun $d $table $d ''
    Write-Mode $mode 4 0 0 '' 0
    $b = Invoke-CheckRun $d $table $d ''
    $runA = Get-RunId $a.out; $runB = Get-RunId $b.out
    $r = Invoke-OrchCli $d @('results', 'compare', $runA, $runB)
    Check 'count drop exits 2' ($r.exit -eq 2) "exit=$($r.exit) $($r.out)"
    Check 'count drop is REGRESSION' ($r.out -match 'REGRESSION logic') $r.out
    # Must-detect control: with count comparison deliberately disabled the same pair is SAME.
    $control = Invoke-OrchCli $d @('results', 'compare', $runA, $runB) @{ ORCH_TEST_RESULTS_IGNORE_COUNTS = '1' }
    $detected = ($control.exit -eq 0 -and $control.out -match 'SAME logic' -and $r.out -match 'REGRESSION logic')
    Check 'must-detect control: ignoring counts turns the count drop into SAME (detected)' $detected "controlExit=$($control.exit) $($control.out)"
    if ($detected) { Write-Host '  must-detect: the control was detected, so the count comparison is doing the work' }
}

function Test-PassToFail {
    Write-Host 'pass->fail: REGRESSION, failures reads it, agents counts the failed run'
    $d = New-Case 'passtofail'
    $null = New-Fixture $d
    $mode = Join-Path $d 'mode.txt'
    $table = New-CaseTable $d $mode
    Write-Mode $mode 5 0 0 '' 0
    $a = Invoke-CheckRun $d $table $d ''
    Write-Mode $mode 5 1 0 '' 1
    $b = Invoke-CheckRun $d $table $d ''
    $runA = Get-RunId $a.out; $runB = Get-RunId $b.out
    $r = Invoke-OrchCli $d @('results', 'compare', $runA, $runB)
    Check 'pass->fail exits 2' ($r.exit -eq 2) "exit=$($r.exit) $($r.out)"
    Check 'pass->fail is REGRESSION' ($r.out -match 'REGRESSION logic status=pass->fail') $r.out
    $f = Invoke-OrchCli $d @('results', 'failures')
    Check 'failures shows the failed record' ($f.exit -eq 0 -and $f.out -match 'status=fail') "exit=$($f.exit) $($f.out)"
    $ag = Invoke-OrchCli $d @('results', 'agents')
    Check 'agents: 2 runs, 1 first failure, 0.50 pass rate' ($ag.exit -eq 0 -and $ag.out -match 'agent=tester runs=2 firstFailures=1 passRate=0\.50') "exit=$($ag.exit) $($ag.out)"
}

function Test-Settle {
    Write-Host 'settle: 25 vs 5 prints metrics not comparable'
    $d = New-Case 'settle'
    $null = New-Fixture $d
    $mode = Join-Path $d 'mode.txt'
    $table = New-CaseTable $d $mode
    Write-Mode $mode 5 0 0 '25' 0
    $a = Invoke-CheckRun $d $table $d ''
    Write-Mode $mode 5 0 0 '5' 0
    $b = Invoke-CheckRun $d $table $d ''
    $runA = Get-RunId $a.out; $runB = Get-RunId $b.out
    $ledger = @(Read-Ledger $d)
    Check 'settleSeconds is captured as a metric' ($ledger.Count -eq 2 -and $null -ne $ledger[0].metrics -and [double]$ledger[0].metrics.settleSeconds -eq 25) ($ledger | ConvertTo-Json -Depth 5)
    $r = Invoke-OrchCli $d @('results', 'compare', $runA, $runB)
    Check 'comparison is not refused' ($r.exit -eq 0) "exit=$($r.exit) $($r.out)"
    Check 'prints metrics not comparable: settleSeconds 25 vs 5' ($r.out -match 'metrics not comparable: settleSeconds 25 vs 5') $r.out
}

function Test-Truncated {
    Write-Host 'truncated: readers report badLines=1 and the next append starts a new line'
    $d = New-Case 'truncated'
    $null = New-Fixture $d
    $mode = Join-Path $d 'mode.txt'
    $table = New-CaseTable $d $mode
    Write-Mode $mode 5 0 0 '' 0
    $a = Invoke-CheckRun $d $table $d ''
    Check 'first run passes' ($a.exit -eq 0) "exit=$($a.exit) $($a.err)"
    $path = Join-Path $d 'results\results.jsonl'
    $text = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
    $cut = $text.TrimEnd("`r", "`n")
    if ($cut.Length -gt 8) { $cut = $cut.Substring(0, $cut.Length - 8) }
    [IO.File]::WriteAllText($path, $cut, (New-Object Text.UTF8Encoding($false)))
    $last = Invoke-OrchCli $d @('results', 'last')
    Check 'last reader exits 0' ($last.exit -eq 0) "exit=$($last.exit) $($last.err)"
    Check 'last reports badLines=1' ($last.out -match 'badLines=1') $last.out
    $b = Invoke-CheckRun $d $table $d ''
    Check 'append run passes' ($b.exit -eq 0) "exit=$($b.exit) $($b.err)"
    $lines = @([IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8))
    Check 'the truncated line was not merged into the new record' ($lines.Count -eq 2) "lines=$($lines.Count)"
    $good = $null
    try { $good = ConvertFrom-Json -InputObject ([string]$lines[1]) } catch { }
    Check 'the new second line is a complete record' ($null -ne $good -and $good.requirement -eq 'logic' -and $good.status -eq 'pass') ([string]$lines[1])
    $last2 = Invoke-OrchCli $d @('results', 'last')
    Check 'reader still reports badLines=1 and finds the new record' ($last2.exit -eq 0 -and $last2.out -match 'badLines=1' -and $last2.out -match 'req=logic') $last2.out
}

function Test-ReadOnly {
    Write-Host 'read-only: last/failures/agents do not change one byte of the ledger'
    $d = New-Case 'readonly'
    $null = New-Fixture $d
    $mode = Join-Path $d 'mode.txt'
    $table = New-CaseTable $d $mode
    Write-Mode $mode 5 0 0 '' 0
    $null = Invoke-CheckRun $d $table $d ''
    $path = Join-Path $d 'results\results.jsonl'
    $before = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    $null = Invoke-OrchCli $d @('results', 'last')
    $null = Invoke-OrchCli $d @('results', 'failures')
    $null = Invoke-OrchCli $d @('results', 'agents')
    $after = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    Check 'ledger bytes are unchanged' ($before -eq $after) "before=$before after=$after"
    $r = Invoke-OrchCli $d @('results', 'last', '-Requirement', 'logic', '-Count', '1')
    Check 'last filters by requirement and count' ($r.exit -eq 0 -and @($r.out -split "`r?`n" | Where-Object { $_ -match 'req=' }).Count -eq 1) $r.out
}

try {
    Test-Same
    Test-CountDrop
    Test-PassToFail
    Test-Settle
    Test-Truncated
    Test-ReadOnly
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
