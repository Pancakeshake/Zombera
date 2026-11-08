<#
.SYNOPSIS
    Offline tests for `orch mcp`: named sets, the slot gate, desired/state writes and the release hook.

.DESCRIPTION
    Every state root, stub and marker is under <lab>\test-state; the guard throws before any write
    if a path leaves it. Every editor call passes -UnityExe pointing at a stub .cmd under test-state,
    so this suite never contacts an editor. The stub records its argv and prints the real unity table,
    or exits 1 / prints MCP_BLOCKED / echoes a bare line when told to by a marker file.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('mcp-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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

function Book-And-Go([string] $Root, [string] $Id, [string] $Kind, [string] $Owner) {
    $booking = Join-Path $Root 'booking.json'
    [IO.File]::WriteAllText($booking, '{"runner":"run.ps1","gates":["exit-code-0"],"kind":"editor"}', (New-Object Text.UTF8Encoding($false)))
    $r = Invoke-OrchCli $Root @('queue', 'book', $Id, '-Owner', $Owner, '-Kind', $Kind, '-Booking', $booking, '-Actor', $Owner)
    if ($r.exit -ne 0) { throw "book $Id failed: $($r.err)" }
    $r = Invoke-OrchCli $Root @('queue', 'go', $Id, '-Actor', $Owner)
    if ($r.exit -ne 0) { throw "go $Id failed: $($r.err)" }
}

# A stub .cmd under test-state. It records argv, then prints a canned table or obeys a marker.
function New-Stub([string] $Dir) {
    $argsPath = Join-Path $Dir 'args.txt'
    $stubOut = Join-Path $Dir 'stub-out.txt'
    $stub = Join-Path $Dir 'stub.cmd'
    $header = 'Command' + "`t" + 'Success' + "`t" + 'Result' + "`t" + 'Parameters'
    $row = 'run_script' + "`t" + 'true' + "`t" + '{"diagnostics":[],"success":true,"result":"MCP_OK total=40 enabled=8 enabledTokens=100 allTokens=900","message":"Executed"}' + "`t" + '{}'
    [IO.File]::WriteAllText($stubOut, ($header + "`r`n" + $row + "`r`n"), (New-Object Text.UTF8Encoding($false)))
    $body = @"
@echo off
>>"$argsPath" echo %*
if exist "$Dir\fail.marker" exit /b 1
if exist "$Dir\blocked.marker" (
  echo MCP_BLOCKED reason=stub-blocked
  exit /b 0
)
if exist "$Dir\bare.marker" (
  echo MCP_OK total=40 enabled=8 enabledTokens=100 allTokens=900
  exit /b 0
)
type "$stubOut"
exit /b 0
"@
    [IO.File]::WriteAllText($stub, ($body -replace "`n", "`r`n"), (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]@{ exe = $stub; args = $argsPath; dir = $Dir }
}

function Set-StubOutput($Stub, [string] $Row) {
    $header = 'Command' + "`t" + 'Success' + "`t" + 'Result' + "`t" + 'Parameters'
    $text = $header + "`r`n" + $Row + "`r`n"
    [IO.File]::WriteAllText((Join-Path $Stub.dir 'stub-out.txt'), $text, (New-Object Text.UTF8Encoding($false)))
}

function Clear-Args($Stub) {
    Remove-Item -LiteralPath $Stub.args -Force -ErrorAction SilentlyContinue
}

function Set-StubMode($Stub, [string] $Mode) {
    foreach ($name in @('fail.marker', 'blocked.marker', 'bare.marker')) {
        Remove-Item -LiteralPath (Join-Path $Stub.dir $name) -Force -ErrorAction SilentlyContinue
    }
    if ($Mode -eq 'fail') { [IO.File]::WriteAllText((Join-Path $Stub.dir 'fail.marker'), 'x') }
    if ($Mode -eq 'blocked') { [IO.File]::WriteAllText((Join-Path $Stub.dir 'blocked.marker'), 'x') }
    if ($Mode -eq 'bare') { [IO.File]::WriteAllText((Join-Path $Stub.dir 'bare.marker'), 'x') }
}

function Get-ArgsText($Stub) {
    if (-not (Test-Path -LiteralPath $Stub.args)) { return '' }
    return [IO.File]::ReadAllText($Stub.args, [Text.Encoding]::UTF8)
}

function Read-JsonFile([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)))
}

function Get-StateJson([string] $Root) {
    return (Read-JsonFile (Join-Path $Root 'mcp\state.json'))
}

function Get-DesiredJson([string] $Root) {
    return (Read-JsonFile (Join-Path $Root 'mcp\desired.json'))
}

# --- 1. argument guards -------------------------------------------------------------
function Test-Arguments {
    Write-Host '1: unknown sets and a missing -Slot are usage errors before any editor call'
    $d = New-Store 'arg-unknown'
    $s = New-Stub $d
    $r = Invoke-OrchCli $d @('mcp', 'enable', 'probuilder', '-Slot', 'e1', '-UnityExe', $s.exe)
    Check 'unknown set: exit 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
    Check 'unknown set: names the known sets' ($r.err -match 'known sets:' -and $r.err -match 'animation') $r.err
    Check 'unknown set: the stub never ran' (-not (Test-Path -LiteralPath $s.args))

    $d = New-Store 'arg-noslot'
    $s = New-Stub $d
    $r = Invoke-OrchCli $d @('mcp', 'enable', 'terrain', '-UnityExe', $s.exe)
    Check 'missing -Slot: exit 3' ($r.exit -eq 3 -and $r.err -match '-Slot is required') "exit=$($r.exit) $($r.err)"
    Check 'missing -Slot: the stub never ran' (-not (Test-Path -LiteralPath $s.args))

    $r = Invoke-OrchCli $d @('mcp', 'sets')
    Check 'sets: animation is listed' ($r.exit -eq 0 -and $r.out -match 'animation') "exit=$($r.exit) $($r.out)"
    Check 'sets: probuilder is not a set' ($r.out -notmatch '(?m)^probuilder\b') $r.out
    Check 'sets: no editor call' (-not (Test-Path -LiteralPath $s.args))
}

# --- 2. the slot gate ---------------------------------------------------------------
function Test-Gate {
    Write-Host '2: enable on a slot that is not holding is refused with 6 and writes no state'
    $d = New-Store 'gate-wrongslot'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchCli $d @('mcp', 'enable', 'terrain', '-Slot', 'nope', '-UnityExe', $s.exe)
    Check 'wrong slot: exit 6' ($r.exit -eq 6 -and $r.err -match 'not the current editor holder') "exit=$($r.exit) $($r.err)"
    Check 'wrong slot: no state.json' (-not (Test-Path -LiteralPath (Join-Path $d 'mcp\state.json')))
    Check 'wrong slot: the stub never ran' (-not (Test-Path -LiteralPath $s.args))
}

# --- 3. happy enable and offline status --------------------------------------------
function Test-Enable {
    Write-Host '3: enable terrain,animation writes the union and status reads it without an editor'
    $d = New-Store 'enable'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchCli $d @('mcp', 'enable', 'terrain,animation', '-Slot', 'e1', '-UnityExe', $s.exe)
    Check 'enable: exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"

    $argsText = Get-ArgsText $s
    $argsFlat = $argsText.Replace('\\', '\')
    $desiredPath = Join-Path $d 'mcp\desired.json'
    Check 'enable: the stub got McpToolState.Apply' ($argsText -match 'McpToolState\.Apply') $argsText
    Check 'enable: the stub got the desired path' ($argsFlat.Contains($desiredPath)) $argsText

    $desired = Get-DesiredJson $d
    $ids = @($desired.enable)
    $expected = @('unity-tool-list', 'tool-set-enabled-state',
        'rql-query', 'rql-mutate', 'rql-schema',
        'animation-create', 'animation-get-data', 'animation-modify',
        'animator-create', 'animator-get-data', 'animator-modify')
    $missing = @($expected | Where-Object { $ids -notcontains $_ })
    Check 'enable: desired mode is only' ([string]$desired.mode -eq 'only') ([string]$desired.mode)
    Check 'enable: desired is the minimal+rql+animation union' ($ids.Count -eq $expected.Count -and $missing.Count -eq 0) ($ids -join ',')
    Check 'enable: desired has no screenshot/tests/scripts tools' (-not ($ids -contains 'screenshot-camera') -and -not ($ids -contains 'tests-run') -and -not ($ids -contains 'script-execute')) ($ids -join ',')
    Check 'enable: desired records the requested sets' (((@($desired.sets) -join ',')) -eq 'terrain,animation') (@($desired.sets) -join ',')

    $state = Get-StateJson $d
    Check 'enable: state slot is e1' ([string]$state.slot -eq 'e1') ([string]$state.slot)
    Check 'enable: state sets are terrain,animation' (((@($state.sets) -join ',')) -eq 'terrain,animation') (@($state.sets) -join ',')
    Check 'enable: state pendingReset is false' ($state.pendingReset -eq $false) ([string]$state.pendingReset)

    Clear-Args $s
    $r = Invoke-OrchCli $d @('mcp', 'status')
    Check 'status: exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check 'status: shows the sets' ($r.out -match 'sets: terrain,animation') $r.out
    Check 'status: an editor was never called' (-not (Test-Path -LiteralPath $s.args))

    $live = [ordered]@{ utc = '2026-11-08T00:00:00.000Z'; total = 4; enabled = 2; enabledTokens = 11; allTokens = 22; tools = @() }
    [IO.File]::WriteAllText((Join-Path $d 'mcp\live.json'), (ConvertTo-Json -InputObject $live -Compress), (New-Object Text.UTF8Encoding($false)))
    $r = Invoke-OrchCli $d @('mcp', 'status')
    Check 'status: prints the live enabled/total and token sums' ($r.out -match 'enabled 2 / total 4' -and $r.out -match 'enabledTokens=11' -and $r.out -match 'allTokens=22') $r.out

    $r = Invoke-OrchCli $d @('mcp', 'status', '-Json')
    $doc = $null
    try { $doc = ConvertFrom-Json -InputObject $r.out } catch { }
    Check 'status -Json: returns the sets data' ($null -ne $doc -and (@($doc.sets) -join ',') -eq 'terrain,animation') $r.out
}

# --- 4. a blocked result is not a success -------------------------------------------
function Test-BlockedResult {
    Write-Host '4: an MCP_BLOCKED result exits 1 and leaves state.json unchanged'
    $d = New-Store 'blocked'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchCli $d @('mcp', 'enable', 'terrain', '-Slot', 'e1', '-UnityExe', $s.exe)
    if ($r.exit -ne 0) { throw "seed enable failed: $($r.err)" }
    $statePath = Join-Path $d 'mcp\state.json'
    $before = [IO.File]::ReadAllText($statePath, [Text.Encoding]::UTF8)
    Set-StubMode $s 'blocked'
    Clear-Args $s
    $r = Invoke-OrchCli $d @('mcp', 'enable', 'screenshots', '-Slot', 'e1', '-UnityExe', $s.exe)
    Check 'blocked: exit 1' ($r.exit -eq 1) "exit=$($r.exit) $($r.err)"
    $after = [IO.File]::ReadAllText($statePath, [Text.Encoding]::UTF8)
    Check 'blocked: state.json is unchanged' ($after -eq $before) $after
    Check 'blocked: the stub did run' (Test-Path -LiteralPath $s.args)
}

# --- 5. release with sets ------------------------------------------------------------
function Test-ReleaseWithSets {
    Write-Host '5: release resets to minimal before the booking is released'
    $d = New-Store 'release-sets'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchCli $d @('mcp', 'enable', 'terrain,animation', '-Slot', 'e1', '-UnityExe', $s.exe)
    if ($r.exit -ne 0) { throw "enable failed: $($r.err)" }
    Clear-Args $s
    $r = Invoke-OrchCli $d @('queue', 'release', 'e1', '-Result', 'pass', '-Actor', 'alice', '-UnityExe', $s.exe)
    Check 'release: exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $argsText = Get-ArgsText $s
    Check 'release: the stub got McpToolState.Apply' ($argsText -match 'McpToolState\.Apply') $argsText
    $desired = Get-DesiredJson $d
    $ids = @($desired.enable)
    $minimal = @('unity-tool-list', 'tool-set-enabled-state')
    Check 'release: desired is minimal only' ($ids.Count -eq 2 -and (@($minimal | Where-Object { $ids -notcontains $_ }).Count -eq 0)) ($ids -join ',')
    Check 'release: desired sets are empty' (@($desired.sets).Count -eq 0) (@($desired.sets) -join ',')
    $state = Get-StateJson $d
    Check 'release: state sets are empty' (@($state.sets).Count -eq 0) (@($state.sets) -join ',')
    Check 'release: the note is in the output' ($r.out -match 'mcp reset to minimal') $r.out
}

# --- 6. a failed reset must not fail the release -----------------------------------
function Test-ReleaseFailure {
    Write-Host '6: a failed reset keeps the release at exit 0 and sets pendingReset'
    $d = New-Store 'release-fail'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchCli $d @('mcp', 'enable', 'terrain', '-Slot', 'e1', '-UnityExe', $s.exe)
    if ($r.exit -ne 0) { throw "enable failed: $($r.err)" }
    Set-StubMode $s 'fail'
    Clear-Args $s
    $r = Invoke-OrchCli $d @('queue', 'release', 'e1', '-Result', 'pass', '-Actor', 'alice', '-UnityExe', $s.exe)
    Check 'release fail: exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'release fail: the note is in the output' ($r.out -match 'mcp reset FAILED for e1') $r.out
    Check 'release fail: the stub did run' (Test-Path -LiteralPath $s.args)
    $state = Get-StateJson $d
    Check 'release fail: pendingReset is true' ($state.pendingReset -eq $true) ([string]$state.pendingReset)
    Check 'release fail: the sets are preserved' (((@($state.sets) -join ',')) -eq 'terrain') (@($state.sets) -join ',')
    $released = @(Read-Events $d | Where-Object { [string]$_.cmd -eq 'queue.release' })
    Check 'release fail: the release event was still recorded' ($released.Count -eq 1) ($released | ConvertTo-Json -Depth 4)
}

# --- 7. nothing to reset ------------------------------------------------------------
function Test-ReleaseNoSets {
    Write-Host '7: release with an empty set does not call the editor'
    $d = New-Store 'release-none'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchCli $d @('mcp', 'reset', '-Slot', 'e1', '-UnityExe', $s.exe)
    if ($r.exit -ne 0) { throw "reset failed: $($r.err)" }
    Clear-Args $s
    $r = Invoke-OrchCli $d @('queue', 'release', 'e1', '-Result', 'pass', '-Actor', 'alice', '-UnityExe', $s.exe)
    Check 'release no sets: exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check 'release no sets: the stub was not called' (-not (Test-Path -LiteralPath $s.args))
}

# --- 8. the real table, table failures, a blocked result and the bare line -------------------
function Test-CliShapes {
    Write-Host '8: the default stub is the real unity table; failures and the bare line still work'
    $d = New-Store 'cli-table'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchCli $d @('mcp', 'dump', '-Slot', 'e1', '-UnityExe', $s.exe)
    Check 'table dump: exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check 'table dump: prints the MCP_OK line' ($r.out -match 'MCP_OK total=40') $r.out

    $d = New-Store 'cli-table-failure'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    Set-StubOutput $s ('run_script' + "`t" + 'false' + "`t" + '{"diagnostics":[],"success":false,"result":null,"message":"Executed"}' + "`t" + '{}')
    $r = Invoke-OrchCli $d @('mcp', 'dump', '-Slot', 'e1', '-UnityExe', $s.exe)
    Check 'table failure: exit 1' ($r.exit -eq 1) "exit=$($r.exit) $($r.err)"
    Check 'table failure: says no MCP_OK result line' ($r.err -match 'no MCP_OK result line') $r.err

    $d = New-Store 'cli-table-blocked'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    Set-StubOutput $s ('run_script' + "`t" + 'true' + "`t" + '{"diagnostics":[],"success":true,"result":"MCP_BLOCKED reason=no-plugin","message":"Executed"}' + "`t" + '{}')
    $r = Invoke-OrchCli $d @('mcp', 'dump', '-Slot', 'e1', '-UnityExe', $s.exe)
    Check 'table blocked: exit 1' ($r.exit -eq 1) "exit=$($r.exit) $($r.err)"
    Check 'table blocked: names no-plugin' ($r.err -match 'no-plugin') $r.err

    $d = New-Store 'cli-bare'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    Set-StubMode $s 'bare'
    $r = Invoke-OrchCli $d @('mcp', 'dump', '-Slot', 'e1', '-UnityExe', $s.exe)
    Check 'bare line: exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check 'bare line: prints the MCP_OK line' ($r.out -match 'MCP_OK total=40') $r.out

    $d = New-Store 'cli-minimal'
    $s = New-Stub $d
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-OrchCli $d @('mcp', 'reset', '-Slot', 'e1', '-UnityExe', $s.exe)
    if ($r.exit -ne 0) { throw "minimal reset failed: $($r.err)" }
    $ids = @((Get-DesiredJson $d).enable)
    Check 'minimal set: exactly 2 tools' ($ids.Count -eq 2) ($ids -join ',')
    Check 'minimal set: no ping' (-not ($ids -contains 'ping')) ($ids -join ',')
}

try {
    Test-Arguments
    Test-Gate
    Test-Enable
    Test-BlockedResult
    Test-ReleaseWithSets
    Test-ReleaseFailure
    Test-ReleaseNoSets
    Test-CliShapes
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
