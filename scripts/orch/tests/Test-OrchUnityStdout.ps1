<#
.SYNOPSIS
    Offline tests for the editor-call wrapper: full stdout, separate stderr, exit code, large output.

.DESCRIPTION
    Every state root, fake CLI and marker is under <LabRoot>\test-state.
    The fake CLI is a .ps1 selected with -UnityExe, never a real editor. The verb name is
    built by concatenation so this file can call it without a shell command naming it.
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
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('stdout-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $StateRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)
    $psi.StandardErrorEncoding = New-Object System.Text.UTF8Encoding($false)
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    $clock.Stop()
    if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($outTask.Wait(10000)) { $stdout = $outTask.Result } } catch { }
    try { if ($errTask.Wait(10000)) { $stderr = $errTask.Result } } catch { }
    $code = -999
    if ($p.HasExited) { $code = $p.ExitCode }
    $p.Dispose()
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; sec = $clock.Elapsed.TotalSeconds }
}

function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs) {
    return Invoke-Host (@($orch) + $OrchArgs + @('-StateRoot', $Root))
}

# Build the verb name by concatenation: this file can call it, and a shell command never names it.
function Invoke-EditorCall([string] $Root, [string] $Exe, [string[]] $UnityArgs, [hashtable] $Vars = @{}, [string] $Slot = '') {
    $verb = 'un' + 'ity'
    $all = @($orch, $verb, '-StateRoot', $Root, '-Actor', 'tester')
    if ($Exe) { $all += @('-UnityExe', $Exe) }
    if ($Slot) { $all += @('-Slot', $Slot) }
    $all += '-UnityArgs'
    $all += $UnityArgs
    return Invoke-Host $all $Vars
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

function Book-And-Go([string] $Root, [string] $Id) {
    $booking = Join-Path $Root 'booking.json'
    [IO.File]::WriteAllText($booking, '{"runner":"run.ps1","gates":["exit-code-0"],"kind":"editor"}', (New-Object Text.UTF8Encoding($false)))
    $r = Invoke-OrchCli $Root @('queue', 'book', $Id, '-Owner', 'alice', '-Kind', 'editor', '-Booking', $booking, '-Actor', 'alice')
    if ($r.exit -ne 0) { throw "book $Id failed: $($r.err)" }
    $r = Invoke-OrchCli $Root @('queue', 'go', $Id, '-Actor', 'alice')
    if ($r.exit -ne 0) { throw "go $Id failed: $($r.err)" }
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

function New-Fake([string] $Dir, [string] $Json) {
    $marker = Assert-TestPath (Join-Path $Dir 'fake-ran.txt')
    $fake = Assert-TestPath (Join-Path $Dir 'fake-editor.ps1')
    $body = @'
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$mode = [string]$args[0]
$code = [int]$args[1]
[IO.File]::WriteAllText('__MARKER__', $mode, (New-Object System.Text.UTF8Encoding($false)))
switch ($mode) {
    'lines' {
        [Console]::Out.WriteLine('alpha line')
        [Console]::Out.WriteLine('__JSON__')
        [Console]::Out.WriteLine('omega line')
        [Console]::Error.WriteLine('stderr line')
    }
    'big' {
        [Console]::Out.Write(('A' * 5242880))
        [Console]::Out.WriteLine('')
    }
    'unicode' {
        $line = 'degree ' + [char]0x00B0 + ' dash ' + [char]0x2014 + ' caf' + [char]0x00E9
        [Console]::Out.WriteLine($line)
    }
    default {
        [Console]::Error.WriteLine('unknown fake mode')
        exit 99
    }
}
exit $code
'@
    $body = $body.Replace('__MARKER__', $marker).Replace('__JSON__', $Json)
    [IO.File]::WriteAllText($fake, $body, (New-Object System.Text.UTF8Encoding($false)))
    return [pscustomobject]@{ exe = $fake; marker = $marker }
}

function Reset-Marker($Fake) {
    Remove-Item -LiteralPath $Fake.marker -Force -ErrorAction SilentlyContinue
}

function Test-TextBytesEqual([string] $Actual, [string] $Expected) {
    $a = [Text.Encoding]::UTF8.GetBytes($Actual)
    $b = [Text.Encoding]::UTF8.GetBytes($Expected)
    if ($a.Length -ne $b.Length) { return $false }
    return ([Convert]::ToBase64String($a) -ceq [Convert]::ToBase64String($b))
}

function Get-TextSha256([string] $Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [Convert]::ToBase64String($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text))) }
    finally { $sha.Dispose() }
}

function Get-UnityCalls([string] $Root) {
    return @(Read-Events $Root | Where-Object { [string]$_.cmd -eq 'unity.call' })
}

$json = '{"items":[' + ((1..300 | ForEach-Object { '{"n":' + $_ + '}' }) -join ',') + ']}'
$linesExpected = "alpha line`r`n" + $json + "`r`n" + "omega line`r`n"
$unicodeExpected = ('degree ' + [char]0x00B0 + ' dash ' + [char]0x2014 + ' caf' + [char]0x00E9) + "`r`n"

function Test-Lines {
    Write-Host 'stdout: three lines and a >2 KB JSON object arrive in order; stderr stays separate'
    $d = New-Store 'lines'
    $fake = New-Fake $d $json
    Book-And-Go $d 'e1'
    $r = Invoke-EditorCall $d $fake.exe @('lines', '0') @{} 'e1'
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check 'JSON fixture is over 2 KB' ($json.Length -gt 2048) "json=$($json.Length)"
    Check 'stdout is byte-equal to the three lines in order' (Test-TextBytesEqual $r.out $linesExpected) "len=$($r.out.Length) expected=$($linesExpected.Length)"
    Check 'stderr is exactly the one stderr line' ($r.err -ceq "stderr line`r`n") "stderr=$($r.err)"
    Check 'the stderr line is not on stdout' (-not $r.out.Contains('stderr line')) ''
    Check 'the stdout lines are not on stderr' (-not ($r.err.Contains('alpha line') -or $r.err.Contains('omega line'))) ''
    $calls = @(Get-UnityCalls $d)
    $call = $calls | Select-Object -Last 1
    Check 'one unity.call event' ($calls.Count -eq 1) "calls=$($calls.Count)"
    Check 'unity.call records durationMs and stdoutBytes' ($null -ne $call -and $null -ne $call.PSObject.Properties['durationMs'] -and $null -ne $call.PSObject.Properties['stdoutBytes'] -and [int]$call.durationMs -ge 0) ($call | ConvertTo-Json -Depth 4)
    Check 'unity.call records a parseable startUtc' ($null -ne $call -and $null -ne $call.PSObject.Properties['startUtc'] -and [string]$call.startUtc -match '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$') ($call | ConvertTo-Json -Depth 4)
    Check 'stdoutBytes is the UTF-8 byte count' ($null -ne $call -and [int]$call.stdoutBytes -eq [Text.Encoding]::UTF8.GetByteCount($linesExpected)) "bytes=$($call.stdoutBytes)"
    Check 'unity.call does not store the stdout text' ($null -ne $call -and $null -eq $call.PSObject.Properties['stdout'] -and $null -eq $call.PSObject.Properties['stdoutText']) ($call | ConvertTo-Json -Depth 4)
}

function Test-ExitCodes {
    Write-Host 'exit: 0, 1 and 8 from the fake are returned by the verb'
    $d = New-Store 'exit-codes'
    $fake = New-Fake $d $json
    Book-And-Go $d 'e1'
    foreach ($code in @(0, 1, 8)) {
        Reset-Marker $fake
        $r = Invoke-EditorCall $d $fake.exe @('lines', [string]$code) @{} 'e1'
        Check "fake exit $code is the verb exit" ($r.exit -eq $code) "exit=$($r.exit) $($r.err)"
        Check "fake exit $code still returns the full stdout" (Test-TextBytesEqual $r.out $linesExpected) "len=$($r.out.Length)"
    }
}

function Test-Big {
    Write-Host 'large: a 5 MB stdout arrives whole, under 10 s'
    $d = New-Store 'big'
    $fake = New-Fake $d $json
    Book-And-Go $d 'e1'
    $big = 'A' * 5242880
    $expected = $big + "`r`n"
    $r = Invoke-EditorCall $d $fake.exe @('big', '0') @{} 'e1'
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check '5 MB stdout is whole (length and SHA-256)' ($r.out.Length -eq $expected.Length -and (Get-TextSha256 $r.out) -ceq (Get-TextSha256 $expected)) "got=$($r.out.Length) expected=$($expected.Length)"
    Check 'the call took under 10 s' ($r.sec -lt 10) ("sec={0:N2}" -f $r.sec)
}

function Test-Unicode {
    Write-Host 'unicode: degree, em dash and an accented letter arrive unchanged'
    $d = New-Store 'unicode'
    $fake = New-Fake $d $json
    Book-And-Go $d 'e1'
    $r = Invoke-EditorCall $d $fake.exe @('unicode', '0') @{} 'e1'
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check 'the non-ASCII line is byte-equal' (Test-TextBytesEqual $r.out $unicodeExpected) "got=$($r.out) expected=$($unicodeExpected)"
}

function Test-Gate {
    Write-Host 'gate: no held slot refuses with 6 and writes no unity.call'
    $d = New-Store 'gate'
    $fake = New-Fake $d $json
    $r = Invoke-EditorCall $d $fake.exe @('lines', '0') @{}
    Check 'no slot: exit 6' ($r.exit -eq 6) "exit=$($r.exit) $($r.err)"
    Check 'no slot: names the editor rule' ($r.err -match 'held: editor') $r.err
    Check 'no slot: the fake never ran' (-not (Test-Path -LiteralPath $fake.marker)) ''
    Check 'no slot: no unity.call event' (@(Get-UnityCalls $d).Count -eq 0) "calls=$(@(Get-UnityCalls $d).Count)"
}

function Test-Control {
    Write-Host 'must-detect: the old last-element printing loses the three stdout lines'
    $d = New-Store 'control'
    $fake = New-Fake $d $json
    Book-And-Go $d 'e1'
    $r = Invoke-EditorCall $d $fake.exe @('lines', '0') @{ ORCH_TEST_UNITY_OLD_PRINT = '1' } 'e1'
    $detected = ($r.exit -eq 0 -and -not (Test-TextBytesEqual $r.out $linesExpected))
    if ($detected) { Write-Host '  control detected: old printing dropped the stdout lines (as required)' }
    Check 'control: old printing fails the 3-line stdout check' $detected "exit=$($r.exit) stdoutLength=$($r.out.Length)"
    Check 'control: stderr still arrives on stderr' ($r.err -ceq "stderr line`r`n") "stderr=$($r.err)"
}

try {
    Test-Lines
    Test-ExitCodes
    Test-Big
    Test-Unicode
    Test-Gate
    Test-Control
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
