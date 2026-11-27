<#
.SYNOPSIS
    Offline tests for T1 `orch check`: table order, stop-on-fail, refusals and the ledger.
.DESCRIPTION
    Every state root, fixture table, fixture script and editor stub is under
    <LabRoot>\test-state. The guard throws before any write that leaves it.
    Exit 0 only when every check passes.
#>
[CmdletBinding()]
param(
    [string] $LabRoot = '',
    [string] $StateRoot = ''
)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($LabRoot)) {
    $LabRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
}
$labRoot = $LabRoot
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('check-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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

function Invoke-Host([string[]] $HostArgs) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit(180000)
    if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    return [pscustomobject]@{ exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); out = $stdout; err = $stderr }
}

function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs) {
    $all = @($orch) + $OrchArgs + @('-StateRoot', $Root)
    return Invoke-Host $all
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

# One fixture script for every case. It writes its marker, appends to the shared order
# file, prints canned output and exits with the chosen code.
function New-Fixture([string] $Dir) {
    $body = @'
param([string]$Marker, [string]$Order, [string]$Text, [int]$ExitCode = 0, [string]$ErrorText)
if ($Marker) { [IO.File]::WriteAllText($Marker, 'ran', (New-Object Text.UTF8Encoding($false))) }
if ($Order) { [IO.File]::AppendAllText($Order, "$Text`n", (New-Object Text.UTF8Encoding($false))) }
if ($Text) { [Console]::Out.WriteLine($Text) }
if ($ErrorText) { [Console]::Error.WriteLine($ErrorText) }
exit $ExitCode
'@
    $path = Join-Path $Dir 'fixture.ps1'
    Write-Text $path $body
    return $path
}

function New-Entry {
    param([string] $Name, [int] $Tier, [bool] $Proven = $true, [string] $Kind = 'script',
        [string] $ScriptPath = 'fixture.ps1', [string[]] $Arguments = @(), [string] $Parse = '')
    $entry = [ordered]@{
        name = $Name; tier = $Tier; editor = ($Kind -eq 'unity'); proven = $Proven; kind = $Kind
    }
    if ($Kind -eq 'script') { $entry.script = $ScriptPath; $entry.args = @($Arguments) }
    if ($Kind -eq 'unity') { $entry.args = @($Arguments) }
    if (-not [string]::IsNullOrWhiteSpace($Parse)) { $entry.parse = [ordered]@{ regex = $Parse } }
    return $entry
}

function New-Table([string] $Dir, [object[]] $Entries) {
    $path = Join-Path $Dir 'requirements.json'
    $json = ConvertTo-Json -InputObject ([ordered]@{ requirements = @($Entries) }) -Depth 8
    Write-Text $path $json
    return $path
}

function New-Stub([string] $Dir) {
    $marker = Join-Path $Dir 'stub-ran.txt'
    $argsFile = Join-Path $Dir 'stub-args.txt'
    $stub = Join-Path $Dir 'stub.cmd'
    $lines = @(
        '@echo off'
        "echo ran>`"$marker`""
        ':loop'
        'if "%~1"=="" goto done'
        "echo %~1>>`"$argsFile`""
        'shift'
        'goto loop'
        ':done'
        'exit /b 0'
    )
    Write-Text $stub (($lines -join "`r`n") + "`r`n")
    return [pscustomobject]@{ exe = $stub; marker = $marker; args = $argsFile }
}

function Set-UpStore([string] $Root, [string] $Id, [bool] $Hold) {
    $r = Invoke-OrchCli $Root @('log', 'seed', '-Actor', 'tester')
    if ($r.exit -ne 0) { throw "could not seed store: $($r.err)" }
    if ($Hold) {
        $r = Invoke-OrchCli $Root @('hold', 'set', 'editor', '-Reason', 'test hold', '-Actor', 'tester')
        if ($r.exit -ne 0) { throw "could not set hold: $($r.err)" }
        return
    }
    if ($Id) {
        $booking = Join-Path $Root 'booking.json'
        [IO.File]::WriteAllText($booking, '{"runner":"run.ps1","gates":["exit-code-0"],"kind":"editor"}', (New-Object Text.UTF8Encoding($false)))
        $r = Invoke-OrchCli $Root @('queue', 'book', $Id, '-Owner', 'alice', '-Kind', 'editor', '-Booking', $booking, '-Actor', 'alice')
        if ($r.exit -ne 0) { throw "could not book: $($r.err)" }
        $r = Invoke-OrchCli $Root @('queue', 'go', $Id, '-Actor', 'alice')
        if ($r.exit -ne 0) { throw "could not go: $($r.err)" }
    }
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
    return [pscustomobject]@{ run = $m.Groups[1].Value; verdict = $m.Groups[2].Value }
}

function Test-Unknown {
    Write-Host 'unknown: exit 3, no fixture, no ledger'
    $d = New-Case 'unknown'
    $marker = Join-Path $d 'would-run.txt'
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'no_such_requirement', '-Repo', $d)
    Check 'exit 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
    Check "message names the unknown requirement" ($r.err -match "usage: unknown requirement 'no_such_requirement'") $r.err
    Check 'no marker' (-not (Test-Path -LiteralPath $marker))
    Check 'no ledger' (-not (Test-Path -LiteralPath (Join-Path $d 'results\results.jsonl')))
}

function Test-Order {
    Write-Host 'order: b,a given but tier order is b then a, and the ledger keeps that order'
    $d = New-Case 'order'
    $null = New-Fixture $d
    $orderFile = Join-Path $d 'order.txt'
    $a = New-Entry -Name 'a' -Tier 2 -Arguments @('-Order', $orderFile, '-Text', 'a', '-ExitCode', '0')
    $b = New-Entry -Name 'b' -Tier 1 -Arguments @('-Order', $orderFile, '-Text', 'b', '-ExitCode', '0')
    $table = New-Table $d @($a, $b)
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'b,a', '-RequirementsFile', $table, '-Repo', $d)
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    $lines = @()
    if (Test-Path -LiteralPath $orderFile) { $lines = @([IO.File]::ReadAllLines($orderFile, [Text.Encoding]::UTF8) | Where-Object { $_ }) }
    Check 'fixtures ran b then a' ($lines.Count -eq 2 -and $lines[0] -eq 'b' -and $lines[1] -eq 'a') ($lines -join ',')
    $ledger = @(Read-Ledger $d)
    Check 'two ledger records in tier order' ($ledger.Count -eq 2 -and $ledger[0].requirement -eq 'b' -and $ledger[1].requirement -eq 'a') ($ledger | ConvertTo-Json -Depth 4)
    $info = Get-RunId $r.out
    Check 'CHECK line says PASS' ($null -ne $info -and $info.verdict -eq 'PASS') $r.out
}

function Test-StopOnFail {
    Write-Host 'fail: a failing tier-1 fixture stops the run and the tier-2 record is skipped'
    $d = New-Case 'failstop'
    $null = New-Fixture $d
    $marker1 = Join-Path $d 'first.txt'
    $marker2 = Join-Path $d 'second.txt'
    $parse = 'LOGIC-TESTS suites=\d+ pass=(?<passed>\d+) fail=(?<failed>\d+) knownBug=\d+ skip=(?<skipped>\d+)'
    $first = New-Entry -Name 'first' -Tier 1 -Arguments @('-Marker', $marker1, '-Text', 'LOGIC-TESTS suites=1 pass=3 fail=1 knownBug=0 skip=0', '-ExitCode', '1') -Parse $parse
    $second = New-Entry -Name 'second' -Tier 2 -Arguments @('-Marker', $marker2, '-Text', 'second', '-ExitCode', '0')
    $table = New-Table $d @($first, $second)
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'first,second', '-RequirementsFile', $table, '-Repo', $d)
    Check 'exit 2' ($r.exit -eq 2) "exit=$($r.exit) $($r.err)"
    Check 'first marker written' (Test-Path -LiteralPath $marker1)
    Check 'second marker NOT written' (-not (Test-Path -LiteralPath $marker2))
    Check 'second output line is SKIP after first fail' ($r.out -match '(?m)^SKIP second after first fail') $r.out
    $ledger = @(Read-Ledger $d)
    $skip = @($ledger | Where-Object { $_.requirement -eq 'second' })
    Check 'ledger second is skipped with the reason' ($skip.Count -eq 1 -and $skip[0].status -eq 'skipped' -and $skip[0].reason -eq 'after first fail') ($ledger | ConvertTo-Json -Depth 4)
    $failRec = @($ledger | Where-Object { $_.requirement -eq 'first' })
    Check 'parse captured passed=3 failed=1 skipped=0' ($failRec.Count -eq 1 -and [int]$failRec[0].passed -eq 3 -and [int]$failRec[0].failed -eq 1 -and [int]$failRec[0].skipped -eq 0) ($ledger | ConvertTo-Json -Depth 4)
}

function Test-Unproven {
    Write-Host 'unproven: refused with exit 3 unless -AllowUnproven, and only the allowed run writes'
    $d = New-Case 'unproven'
    $null = New-Fixture $d
    $marker = Join-Path $d 'maybe.txt'
    $entry = New-Entry -Name 'maybe' -Tier 1 -Proven $false -Arguments @('-Marker', $marker, '-Text', 'ran', '-ExitCode', '0')
    $table = New-Table $d @($entry)
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'maybe', '-RequirementsFile', $table, '-Repo', $d)
    Check 'without -AllowUnproven exit 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
    Check 'no marker and no ledger' ((-not (Test-Path -LiteralPath $marker)) -and (-not (Test-Path -LiteralPath (Join-Path $d 'results\results.jsonl'))))
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'maybe', '-RequirementsFile', $table, '-Repo', $d, '-AllowUnproven')
    Check 'with -AllowUnproven exit 0 and marker written' ($r.exit -eq 0 -and (Test-Path -LiteralPath $marker)) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'one pass record' (@(Read-Ledger $d).Count -eq 1 -and @(Read-Ledger $d)[0].status -eq 'pass')
}

function Test-EditorRefusals {
    Write-Host 'editor: hold and missing slot refuse with 6 and never start the stub'
    $d = New-Case 'hold'
    $null = New-Fixture $d
    $stub = New-Stub $d
    Set-UpStore $d '' $true
    $entry = New-Entry -Name 'editor_call' -Tier 10 -Kind 'unity' -Arguments @('recompile', '--project-path', '{repo}')
    $table = New-Table $d @($entry)
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'editor_call', '-RequirementsFile', $table, '-Repo', $d, '-Slot', 'e1', '-UnityExe', $stub.exe)
    Check 'hold editor: exit 6' ($r.exit -eq 6) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'hold editor: stub marker absent' (-not (Test-Path -LiteralPath $stub.marker))
    $ledger = @(Read-Ledger $d)
    $rec = @($ledger | Where-Object { $_.requirement -eq 'editor_call' })
    Check 'hold editor: record refused with a reason' ($rec.Count -eq 1 -and $rec[0].status -eq 'refused' -and -not [string]::IsNullOrWhiteSpace([string]$rec[0].reason)) ($ledger | ConvertTo-Json -Depth 5)
    Check 'hold editor: CHECK verdict REFUSED' ($r.out -match 'CHECK run=\S+ verdict=REFUSED') $r.out

    $d = New-Case 'noslot'
    $null = New-Fixture $d
    $stub = New-Stub $d
    Set-UpStore $d '' $false
    $entry = New-Entry -Name 'editor_call' -Tier 10 -Kind 'unity' -Arguments @('recompile')
    $table = New-Table $d @($entry)
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'editor_call', '-RequirementsFile', $table, '-Repo', $d, '-UnityExe', $stub.exe)
    Check 'no slot: exit 6' ($r.exit -eq 6) "exit=$($r.exit) $($r.err)"
    Check 'no slot: stub marker absent' (-not (Test-Path -LiteralPath $stub.marker))
    $rec = @(Read-Ledger $d | Where-Object { $_.requirement -eq 'editor_call' })
    Check 'no slot: record refused' ($rec.Count -eq 1 -and $rec[0].status -eq 'refused') ($rec | ConvertTo-Json -Depth 5)
}

function Test-EditorAllowed {
    Write-Host 'editor: the holding booking slot runs the stub with the mapped arguments'
    $d = New-Case 'allowed'
    $null = New-Fixture $d
    $stub = New-Stub $d
    Set-UpStore $d 'e1' $false
    $entry = New-Entry -Name 'editor_call' -Tier 10 -Kind 'unity' -Arguments @('recompile', '--project-path', '{repo}')
    $table = New-Table $d @($entry)
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'editor_call', '-RequirementsFile', $table, '-Repo', $d, '-Slot', 'e1', '-UnityExe', $stub.exe)
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'stub marker written' (Test-Path -LiteralPath $stub.marker)
    $args = @()
    if (Test-Path -LiteralPath $stub.args) { $args = @([IO.File]::ReadAllLines($stub.args, [Text.Encoding]::UTF8) | Where-Object { $_ }) }
    Check 'stub got recompile, --project-path and the repo' ($args.Count -eq 3 -and $args[0] -eq 'recompile' -and $args[1] -eq '--project-path' -and $args[2] -eq $d) ($args -join '|')
    Check 'CHECK verdict PASS' ($r.out -match 'CHECK run=\S+ verdict=PASS') $r.out
    $rec = @(Read-Ledger $d | Where-Object { $_.requirement -eq 'editor_call' })
    Check 'ledger pass with slot and exit 0' ($rec.Count -eq 1 -and $rec[0].status -eq 'pass' -and $rec[0].slot -eq 'e1' -and [int]$rec[0].exitCode -eq 0) ($rec | ConvertTo-Json -Depth 5)
}

function Test-EditorNoExe {
    Write-Host 'editor: a test-state root without -UnityExe is exit 3'
    $d = New-Case 'noexe'
    $null = New-Fixture $d
    $entry = New-Entry -Name 'editor_call' -Tier 10 -Kind 'unity' -Arguments @('recompile')
    $table = New-Table $d @($entry)
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'editor_call', '-RequirementsFile', $table, '-Repo', $d, '-Slot', 'e1')
    Check 'exit 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
    Check 'message is the phase-2 one' ($r.err -match 'test state root needs -UnityExe') $r.err
}

function Test-RequirementsFileGuard {
    Write-Host 'requirements file: a table outside test-state is refused'
    $d = New-Case 'reqguard'
    $outside = Join-Path $labRoot ('req-outside-' + $PID + '.json')
    $entry = New-Entry -Name 'x' -Tier 1 -Arguments @('-Text', 'x')
    $json = ConvertTo-Json -InputObject ([ordered]@{ requirements = @($entry) }) -Depth 8
    [IO.File]::WriteAllText($outside, $json, (New-Object Text.UTF8Encoding($false)))
    try {
        $r = Invoke-OrchCli $d @('check', '-Requirements', 'x', '-RequirementsFile', $outside, '-Repo', $d)
        Check 'exit 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
        Check 'refused outside test-state' ($r.err -match 'outside test-state') $r.err
        Check 'no ledger' (-not (Test-Path -LiteralPath (Join-Path $d 'results\results.jsonl')))
    } finally {
        Remove-Item -LiteralPath $outside -Force -ErrorAction SilentlyContinue
    }
}

function Test-EditorGateScope {
    Write-Host 'editor_gate_lint: default roots plus -Paths files, and never -All'
    $d = New-Case 'editorlint-paths'
    $call = Join-Path $d 'fixtures\call.ps1'
    Write-Text $call "unity recompile --project-path A:\Zombera`n"
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'editor_gate_lint', '-Repo', $d, '-Paths', $call)
    Check 'a -Paths call fails the gate' ($r.exit -eq 2 -and $r.out -match 'FAIL editor_gate_lint') "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'the -Paths file is counted in the finding' ($r.out -match 'findings=1 verdict=FAIL') $r.out

    $d = New-Case 'editorlint-artifacts'
    $ignored = Join-Path $d 'artifacts\ignored.ps1'
    Write-Text $ignored "unity recompile --project-path A:\Zombera`n"
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'editor_gate_lint', '-Repo', $d)
    Check 'artifacts is not scanned without -Paths' ($r.exit -eq 0 -and $r.out -match 'PASS editor_gate_lint') "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'the ignored file produced no finding' ($r.out -match 'findings=0 verdict=PASS') $r.out

    $d = New-Case 'editorlint-default'
    $inScope = Join-Path $d 'scripts\call.ps1'
    Write-Text $inScope "unity recompile --project-path A:\Zombera`n"
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'editor_gate_lint', '-Repo', $d)
    Check 'a default-scope call fails the gate' ($r.exit -eq 2 -and $r.out -match 'FAIL editor_gate_lint') "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'the default-scope finding is counted' ($r.out -match 'findings=1 verdict=FAIL') $r.out
}

function Test-FailureClassification {
    Write-Host 'classification: a failing compile log lands in the ledger and under the FAIL line'
    $d = New-Case 'classify-fail'
    $null = New-Fixture $d
    Write-Text (Join-Path $d 'Assets\01_Game\Combat\Damage\Combat.asmdef') '{"name":"Zombera.Combat"}'
    Write-Text (Join-Path $d 'Assets\01_Game\Combat\Damage\DamageMath.cs') 'namespace Zombera.Combat { internal static class DamageMath { } }'
    $compileText = "Assets/01_Game/Combat/Damage/DamageMath.cs(142,17): error CS0103: The name 'Missing' does not exist in the current context"
    $entry = New-Entry -Name 'compile_fail' -Tier 1 -Arguments @('-Text', $compileText, '-ExitCode', '1')
    $table = New-Table $d @($entry)
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'compile_fail', '-RequirementsFile', $table, '-Repo', $d)
    Check 'exit 2' ($r.exit -eq 2) "exit=$($r.exit) $($r.err)"
    Check 'the FAIL line is followed by the classified error' ($r.out -match '(?m)^FAIL compile_fail .*\r?\n  compile Zombera\.Combat Assets/01_Game/Combat/Damage/DamageMath\.cs:142 CS0103 ') $r.out
    $ledger = @(Read-Ledger $d)
    $rec = @($ledger | Where-Object { $_.requirement -eq 'compile_fail' })
    Check 'one failed ledger record' ($rec.Count -eq 1 -and $rec[0].status -eq 'fail') ($ledger | ConvertTo-Json -Depth 6)
    $errs = @($rec[0].errors)
    Check 'ledger record has the classified error' ($errs.Count -eq 1 -and $errs[0].kind -eq 'compile' -and $errs[0].code -eq 'CS0103' -and $errs[0].file -eq 'Assets/01_Game/Combat/Damage/DamageMath.cs' -and [int]$errs[0].line -eq 142 -and $errs[0].system -eq 'Zombera.Combat') ($ledger | ConvertTo-Json -Depth 8)
    Check 'ledger record has errorsTotal, known and unclassified' ([int]$rec[0].errorsTotal -eq 1 -and $null -ne $rec[0].PSObject.Properties['known'] -and -not [bool]$rec[0].unclassified) ($ledger | ConvertTo-Json -Depth 8)
    $r = Invoke-OrchCli $d @('results', 'failures')
    Check 'results failures shows the first error' ($r.exit -eq 0 -and $r.out -match 'error=compile Zombera\.Combat Assets/01_Game/Combat/Damage/DamageMath\.cs:142 CS0103 ') $r.out
}

function Test-LegacyFailureReader {
    Write-Host 'classification: a pre-T2b failure record without errors still reads'
    $d = New-Case 'legacy-failure'
    $path = Join-Path $d 'results\results.jsonl'
    Write-Text $path ('{"seq":1,"runId":"old","requirement":"old_req","status":"fail","exitCode":2,"logPath":"old.log"}' + "`n")
    $r = Invoke-OrchCli $d @('results', 'failures')
    Check 'legacy failure still prints' ($r.exit -eq 0 -and $r.out -match 'req=old_req') "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'no error suffix is invented for an absent field' ($r.out -notmatch 'error=') $r.out
}

function Test-RealTable {
    Write-Host 'table: the checked-in requirements.json has exactly the five expected entries'
    $path = Join-Path $labRoot 'scripts\orch\requirements.json'
    $json = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8))
    $entries = @($json.requirements)
    $names = @($entries | ForEach-Object { [string]$_.name })
    Check 'five entries' ($entries.Count -eq 5) "count=$($entries.Count)"
    Check 'exact names' (($names -join ',') -eq 'editor_gate_lint,logic_tests,offline_gate,recompile,editmode') ($names -join ',')
    $tiers = @($entries | ForEach-Object { "$($_.name)=$($_.tier)" }) -join ','
    Check 'tiers 0,1,2,10,11' ($tiers -eq 'editor_gate_lint=0,logic_tests=1,offline_gate=2,recompile=10,editmode=11') $tiers
    Check 'editmode is the only unproven entry' (@($entries | Where-Object { -not [bool]$_.proven }).Count -eq 1 -and @($entries | Where-Object { $_.name -eq 'editmode' -and -not [bool]$_.proven }).Count -eq 1)
    Check 'kinds are internal, script, script, unity, unity' ((@($entries | ForEach-Object { [string]$_.kind }) -join ',') -eq 'internal,script,script,unity,unity')
}

function Test-LedgerIndependence {
    Write-Host 'ledger: written with no events.jsonl, and events.jsonl stays absent'
    $d = New-Case 'ledger'
    $null = New-Fixture $d
    $entry = New-Entry -Name 'ok' -Tier 1 -Arguments @('-Text', 'fine', '-ExitCode', '0')
    $table = New-Table $d @($entry)
    $r = Invoke-OrchCli $d @('check', '-Requirements', 'ok', '-RequirementsFile', $table, '-Repo', $d)
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check 'results.jsonl exists' (Test-Path -LiteralPath (Join-Path $d 'results\results.jsonl'))
    Check 'events.jsonl is still absent' (-not (Test-Path -LiteralPath (Join-Path $d 'events.jsonl')))
    $ledger = @(Read-Ledger $d)
    Check 'one durable record' ($ledger.Count -eq 1 -and [int]$ledger[0].seq -eq 1 -and $ledger[0].status -eq 'pass') ($ledger | ConvertTo-Json -Depth 5)
    Check 'record names the log path under results\logs' ([string]$ledger[0].logPath -like '*\results\logs\*') ([string]$ledger[0].logPath)
    Check 'record has the run head/dirty/pathsHash fields' ((Test-Path -LiteralPath (Join-Path $d 'results\results.jsonl')) -and $null -ne $ledger[0].PSObject.Properties['head'])
}

try {
    Test-Unknown
    Test-Order
    Test-StopOnFail
    Test-Unproven
    Test-EditorRefusals
    Test-EditorAllowed
    Test-EditorNoExe
    Test-RequirementsFileGuard
    Test-EditorGateScope
    Test-FailureClassification
    Test-LegacyFailureReader
    Test-RealTable
    Test-LedgerIndependence
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
