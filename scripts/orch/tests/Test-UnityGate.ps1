<#
.SYNOPSIS
    Offline tests for the Unity gates: the job runner's -OrchCheckOnly/refusal path and orch unity.

.DESCRIPTION
    Every state root, stub and marker is under A:\ZomberaTemp\orch-lab\test-state; the guard throws
    before any write if a path leaves it. Every call that could reach an editor passes -UnityExe
    pointing at a stub .cmd under test-state. The one deliberate exception is the
    "test state root needs -UnityExe" refusal, which proves the default PATH editor is unreachable.

    The bridge/enforcement suite and this file are separate so the enforcement suite never names
    the runner.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('unity-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$runner = Join-Path $labRoot 'scripts\Run-UnityJob.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$null = New-Item -ItemType Directory -Path $StateRoot -Force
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

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 60) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $StateRoot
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
    if (-not $p.WaitForExit($LimitSec * 1000)) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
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

function New-Store([string] $Name) {
    $dir = New-Case $Name
    $r = Invoke-OrchCli $dir @('log', 'seed', '-Actor', 'tester')
    if ($r.exit -ne 0) { throw "could not seed store $dir : $($r.err)" }
    return $dir
}

function Read-Events([string] $Root) {
    $path = Join-Path $Root 'events.jsonl'
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $out = @()
    foreach ($line in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
        if ($line.Length -gt 0) { $out += (ConvertFrom-Json -InputObject $line) }
    }
    return $out
}

function Set-Hold([string] $Root, [string] $Name) {
    $r = Invoke-OrchCli $Root @('hold', 'set', $Name, '-Reason', 'test hold', '-Actor', 'tester')
    if ($r.exit -ne 0) { throw "could not set hold $Name : $($r.err)" }
}

function Book-And-Go([string] $Root, [string] $Id, [string] $Kind, [string] $Owner) {
    $booking = Join-Path $Root 'booking.json'
    [IO.File]::WriteAllText($booking, '{"runner":"run.ps1","gates":["exit-code-0"],"kind":"editor"}', (New-Object Text.UTF8Encoding($false)))
    $r = Invoke-OrchCli $Root @('queue', 'book', $Id, '-Owner', $Owner, '-Kind', $Kind, '-Booking', $booking, '-Actor', $Owner)
    if ($r.exit -ne 0) { throw "book $Id failed: $($r.err)" }
    $r = Invoke-OrchCli $Root @('queue', 'go', $Id, '-Actor', $Owner)
    if ($r.exit -ne 0) { throw "go $Id failed: $($r.err)" }
}

# A stub .cmd under test-state: writes its marker and exits 7. Never an editor.
function New-Stub([string] $Dir) {
    $marker = Join-Path $Dir 'ran.txt'
    $stub = Join-Path $Dir 'stub.cmd'
    $body = "@echo off`r`necho ran>`"$marker`"`r`nexit /b 7`r`n"
    [IO.File]::WriteAllText($stub, $body, (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]@{ exe = $stub; marker = $marker }
}

function Reset-Marker($Stub) {
    Remove-Item -LiteralPath $Stub.marker -Force -ErrorAction SilentlyContinue
}

function Invoke-RunnerCheck([string] $Root, [string] $StubExe, [string[]] $Extra = @()) {
    $all = @($runner, '-OrchCheckOnly', '-StateRoot', $Root, '-UnityExe', $StubExe) + $Extra
    return Invoke-Host $all
}

# The deliberate no -UnityExe variant, to prove a test-state root cannot reach the PATH editor.
function Invoke-RunnerCheckNoExe([string] $Root) {
    return Invoke-Host @($runner, '-OrchCheckOnly', '-StateRoot', $Root)
}

function Invoke-RunnerWouldRun([string] $Root, [string] $StubExe, [string] $ProjectPath, [string[]] $Extra = @()) {
    $all = @($runner, '-Eval', 'return 1;', '-ProjectPath', $ProjectPath, '-StateRoot', $Root, '-UnityExe', $StubExe) + $Extra
    return Invoke-Host $all
}

function Invoke-OrchUnity([string] $Root, [string[]] $UnityArgs, [string] $StubExe) {
    $all = @($orch, 'unity', '-StateRoot', $Root, '-Actor', 'tester')
    if (-not [string]::IsNullOrWhiteSpace($StubExe)) { $all += @('-UnityExe', $StubExe) }
    $all += '-UnityArgs'
    $all += $UnityArgs
    return Invoke-Host $all @{ ORCH_ROOT = $Root }
}

# --- 1. no store, job-runner part ---------------------------------------------------
function Test-NoStoreRunner {
    Write-Host '1: a default root with no store is silent; an explicit empty root prints the notice'

    # Must-pass: the built-in default (pointed at a test folder) must add no stderr line at all.
    $d = New-Case 'run-nostore-default'
    $defaultRoot = Join-Path $d 'root'
    $null = New-Item -ItemType Directory -Path $defaultRoot -Force
    $s = New-Stub $d
    $r = Invoke-Host @($runner, '-OrchCheckOnly', '-UnityExe', $s.exe) @{ ORCH_ROOT = ''; ORCH_TEST_DEFAULT_ROOT = $defaultRoot }
    Check 'default root: -OrchCheckOnly exits 0' ($r.exit -eq 0 -and $r.out -match 'orch: allowed') "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'default root: stderr has no orch: line' ($r.err -notmatch '(?im)^\s*orch:') $r.err
    Check 'default root: the stub was never run' (-not (Test-Path -LiteralPath $s.marker))

    # Must-trip: a named root with no store is a configuration mistake and still reports it.
    $d = New-Case 'run-nostore'
    $explicitRoot = Join-Path $d 'root'
    $null = New-Item -ItemType Directory -Path $explicitRoot -Force
    $s = New-Stub $d
    $r = Invoke-RunnerCheck $explicitRoot $s.exe
    Check 'explicit empty root: -OrchCheckOnly exits 0' ($r.exit -eq 0 -and $r.out -match 'orch: allowed') "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'explicit empty root: the notice is printed' ($r.err -match 'orch: no store at') $r.err
    Check 'explicit empty root: the stub was never run' (-not (Test-Path -LiteralPath $s.marker))
}

# --- 5. job-runner gate and the marker ---------------------------------------------
function Test-RunnerGate {
    Write-Host '5: -OrchCheckOnly refuses each reason; a refused normal run never starts the stub'
    $d = New-Store 'run-hold'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    Set-Hold $d 'editor'
    $r = Invoke-RunnerCheck $d $s.exe @('-Slot', 'e1')
    Check 'hold editor: exit 6' ($r.exit -eq 6 -and $r.err -match 'held: editor') "exit=$($r.exit) $($r.err)"

    $d = New-Store 'run-noslot'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-RunnerCheck $d $s.exe
    Check 'no slot: exit 6' ($r.exit -eq 6 -and $r.err -match '-Slot is required') "exit=$($r.exit) $($r.err)"

    $d = New-Store 'run-wrongslot'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-RunnerCheck $d $s.exe @('-Slot', 'nope')
    Check 'wrong slot: exit 6' ($r.exit -eq 6 -and $r.err -match 'not the current editor holder') "exit=$($r.exit) $($r.err)"

    $d = New-Store 'run-blenderslot'
    $s = New-Stub $d
    Book-And-Go $d 'b1' 'blender' 'bob'
    $r = Invoke-RunnerCheck $d $s.exe @('-Slot', 'b1')
    Check 'slot of kind blender: exit 6' ($r.exit -eq 6 -and $r.err -match 'not editor') "exit=$($r.exit) $($r.err)"

    $d = New-Store 'run-holder'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-RunnerCheck $d $s.exe @('-Slot', 'e1')
    Check 'the editor holder: exit 0' ($r.exit -eq 0 -and $r.out -match 'orch: allowed') "exit=$($r.exit) $($r.out) $($r.err)"

    # Every refused normal run must stop before the stub. Markers are created by the stub only.
    $cases = @(
        @('marker-hold', 'editor', 'e1'),
        @('marker-noslot', '', ''),
        @('marker-wrongslot', '', 'nope'),
        @('marker-blenderslot', '', 'b1')
    )
    foreach ($c in $cases) {
        $d = New-Store $c[0]
        $s = New-Stub $d
        if ($c[1] -eq 'editor') { Book-And-Go $d 'e1' 'editor' 'alice'; Set-Hold $d 'editor' }
        elseif ($c[0] -eq 'marker-blenderslot') { Book-And-Go $d 'b1' 'blender' 'bob' }
        else { Book-And-Go $d 'e1' 'editor' 'alice' }
        $extra = @()
        if ($c[2]) { $extra = @('-Slot', $c[2]) }
        $r = Invoke-RunnerWouldRun $d $s.exe $d $extra
        Check "$($c[0]): refused with 6 and no marker" ($r.exit -eq 6 -and -not (Test-Path -LiteralPath $s.marker)) "exit=$($r.exit) marker=$(Test-Path -LiteralPath $s.marker) $($r.err)"
    }

    $d = New-Store 'run-noexe'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-RunnerCheckNoExe $d
    Check 'test state root without -UnityExe: exit 3' ($r.exit -eq 3 -and $r.err -match 'test state root needs -UnityExe') "exit=$($r.exit) $($r.err)"
    Check 'the no-exe refusal ran no stub' (-not (Test-Path -LiteralPath $s.marker))
}

# --- 6. orch unity ------------------------------------------------------------------
function Test-OrchUnity {
    Write-Host '6: orch unity runs the stub only after the gate, and logs calls and refusals'
    $d = New-Store 'unity-status'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchUnity $d @('status') $s.exe
    $calls = @(Read-Events $d | Where-Object { [string]$_.cmd -eq 'unity.call' })
    Check 'status needs no slot: the stub runs and its exit 7 is returned' ($r.exit -eq 7 -and (Test-Path -LiteralPath $s.marker)) "exit=$($r.exit) $($r.err)"
    Check 'status logs unity.call with exit 7' ($calls.Count -eq 1 -and [int]$calls[0].exit -eq 7) "calls=$($calls | ConvertTo-Json -Depth 4)"

    $d = New-Store 'unity-hold'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    Set-Hold $d 'editor'
    $r = Invoke-OrchUnity $d @('status') $s.exe
    $refused = @(Read-Events $d | Where-Object { [string]$_.cmd -eq 'unity.refused' })
    Check 'status under hold editor: exit 6' ($r.exit -eq 6 -and $r.err -match 'held: editor') "exit=$($r.exit) $($r.err)"
    Check 'status under hold editor: no stub run, unity.refused logged' ((-not (Test-Path -LiteralPath $s.marker)) -and $refused.Count -eq 1) "refused=$($refused | ConvertTo-Json -Depth 4)"

    $d = New-Store 'unity-editor-status'
    $s = New-Stub $d
    $r = Invoke-OrchUnity $d @('command', 'editor_status') $s.exe
    Check 'command editor_status with no booking: the stub runs and its exit 7 is returned' ($r.exit -eq 7 -and (Test-Path -LiteralPath $s.marker)) "exit=$($r.exit) $($r.err)"

    $d = New-Store 'unity-editor-status-hold'
    $s = New-Stub $d
    Set-Hold $d 'editor'
    $r = Invoke-OrchUnity $d @('command', 'editor_status') $s.exe
    Check 'command editor_status under hold editor: exit 6' ($r.exit -eq 6 -and $r.err -match 'held: editor') "exit=$($r.exit) $($r.err)"
    Check 'command editor_status under hold editor: the stub was never run' (-not (Test-Path -LiteralPath $s.marker)) "exit=$($r.exit) marker=$(Test-Path -LiteralPath $s.marker) $($r.err)"

    $d = New-Store 'unity-editor-state'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchUnity $d @('command', 'editor_state') $s.exe
    Check 'command editor_state with no slot: exit 6, no stub' ($r.exit -eq 6 -and -not (Test-Path -LiteralPath $s.marker)) "exit=$($r.exit) $($r.err)"

    $d = New-Store 'unity-noslot'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchUnity $d @('recompile') $s.exe
    $refused = @(Read-Events $d | Where-Object { [string]$_.cmd -eq 'unity.refused' })
    Check 'no slot for a real call: exit 6, no stub, refused logged' ($r.exit -eq 6 -and -not (Test-Path -LiteralPath $s.marker) -and $refused.Count -eq 1) "exit=$($r.exit) $($r.err)"

    $d = New-Store 'unity-wrongslot'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-Host @($orch, 'unity', '-StateRoot', $d, '-Actor', 'tester', '-UnityExe', $s.exe, '-Slot', 'nope', '-UnityArgs', 'recompile') @{ ORCH_ROOT = $d }
    Check 'wrong slot: exit 6, no stub' ($r.exit -eq 6 -and -not (Test-Path -LiteralPath $s.marker)) "exit=$($r.exit) $($r.err)"

    $d = New-Store 'unity-allowed'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-Host @($orch, 'unity', '-StateRoot', $d, '-Actor', 'tester', '-UnityExe', $s.exe, '-Slot', 'e1', '-UnityArgs', 'recompile') @{ ORCH_ROOT = $d }
    $calls = @(Read-Events $d | Where-Object { [string]$_.cmd -eq 'unity.call' })
    Check 'the editor holder: the stub exit is returned and logged' ($r.exit -eq 7 -and (Test-Path -LiteralPath $s.marker) -and $calls.Count -eq 1 -and [int]$calls[0].exit -eq 7) "exit=$($r.exit) calls=$($calls | ConvertTo-Json -Depth 4)"

    $d = New-Store 'unity-noexe'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchUnity $d @('status') $null
    Check 'test state root without -UnityExe: exit 3' ($r.exit -eq 3 -and $r.err -match 'test state root needs -UnityExe') "exit=$($r.exit) $($r.err)"
    Check 'the no-exe refusal ran no stub' (-not (Test-Path -LiteralPath $s.marker))
}

# --- 9. must-detect control, Unity side --------------------------------------------
function Test-MustDetectUnity {
    Write-Host '9: allow-all makes the runner hold and slot checks fail'
    $d = New-Store 'unity-control'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    Set-Hold $d 'editor'
    $v = @{ ORCH_TEST_GATE_ALLOW = '1' }
    $all = @($runner, '-OrchCheckOnly', '-StateRoot', $d, '-UnityExe', $s.exe, '-Slot', 'e1')
    $r = Invoke-Host $all $v
    Check 'control: hold editor would be allowed under allow-all' ($r.exit -ne 6) "exit=$($r.exit) $($r.err)"

    $d = New-Store 'unity-control-slot'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $all = @($runner, '-OrchCheckOnly', '-StateRoot', $d, '-UnityExe', $s.exe, '-Slot', 'wrong')
    $r = Invoke-Host $all $v
    Check 'control: wrong slot would be allowed under allow-all' ($r.exit -ne 6) "exit=$($r.exit) $($r.err)"
}

try {
    Test-NoStoreRunner
    Test-RunnerGate
    Test-OrchUnity
    Test-MustDetectUnity
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
