<#
.SYNOPSIS
    Offline tests for `orch queue amend`. Runs orch.ps1 as child PowerShell 5.1 processes.
.DESCRIPTION
    Every state root is under A:\ZomberaTemp\orch-lab\test-state. A guard throws before any write
    if a root is outside the lab. Exit 0 only when all checks pass.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('amend-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
function Assert-OrchLabPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $lab = [IO.Path]::GetFullPath($labRoot).TrimEnd('\') + '\'
    if (-not $full.StartsWith($lab, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a state root outside the lab: $full"
    }
    return $full
}
$StateRoot = Assert-OrchLabPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$orch = Join-Path $PSScriptRoot '..\orch.ps1'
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

function Invoke-OrchCli {
    param([string] $Root, [string[]] $OrchArgs)
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $orch) + $OrchArgs + @('-StateRoot', $Root)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@($all | ForEach-Object { Quote-Arg $_ }) -join ' ')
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
    $exited = $p.WaitForExit(120000)
    if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    return [pscustomobject]@{
        exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); out = $stdout; err = $stderr
    }
}

function New-Case([string] $Name) {
    $dir = Assert-OrchLabPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}

function New-GatedBooking([string] $Root, [string] $Name) {
    $path = Assert-OrchLabPath (Join-Path $Root $Name)
    $json = ConvertTo-Json -InputObject ([ordered]@{ runner = 'run.ps1'; gates = @('exit-code-0'); kind = 'editor' }) -Compress
    [IO.File]::WriteAllText($path, $json + "`n", (New-Object System.Text.UTF8Encoding($false)))
    return $path
}

function Read-Events([string] $Root) {
    $path = Join-Path $Root 'events.jsonl'
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $out = @()
    foreach ($line in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
        if ($line.Length -gt 0) { $out += (ConvertFrom-Json -InputObject $line) }
    }
    return @($out)
}

function Read-State([string] $Root) {
    return ConvertFrom-Json -InputObject ([IO.File]::ReadAllText((Join-Path $Root 'state.json'), [Text.Encoding]::UTF8))
}

function Test-AmendBooked {
    Write-Host 'booked: booking and note replace, queue list and status show the new path'
    $c = New-Case 'booked'
    $slot = Join-Path $c 'artifacts\weapons\p3\slotA'
    $null = New-Item -ItemType Directory -Path $slot -Force
    $newPath = Join-Path $slot 'session.sh'
    $null = Invoke-OrchCli $c @('queue', 'book', 'b1', '-Owner', 'alice', '-Kind', 'editor', '-Booking', '?', '-Actor', 'alice')
    $r = Invoke-OrchCli $c @('queue', 'amend', 'b1', '-Booking', $newPath, '-Actor', 'alice')
    Check 'amend booking exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'list')
    Check 'queue list shows the new booking path' ($r.exit -eq 0 -and $r.out -match ([regex]::Escape($newPath))) "exit=$($r.exit) $($r.out) $($r.err)"
    $r = Invoke-OrchCli $c @('status')
    Check 'status shows booking=<new path>' ($r.exit -eq 0 -and $r.out -match ('booking=' + [regex]::Escape($newPath))) "exit=$($r.exit) $($r.out) $($r.err)"
    $events = @(Read-Events $c)
    $amends = @($events | Where-Object { [string]$_.cmd -ceq 'queue.amend' })
    Check 'one queue.amend event after one successful amend' ($amends.Count -eq 1) ($events | ConvertTo-Json -Depth 5)
    Check 'the event carries id and booking' ($amends.Count -eq 1 -and $amends[0].id -eq 'b1' -and $amends[0].booking -eq $newPath) ($amends | ConvertTo-Json -Depth 5)
    $state = Read-State $c
    Check 'state.json has the amended booking' (@($state.bookings | Where-Object { $_.id -eq 'b1' -and $_.booking -eq $newPath }).Count -eq 1) ($state | ConvertTo-Json -Depth 5)

    $r = Invoke-OrchCli $c @('queue', 'amend', 'b1', '-Note', 'path corrected', '-Actor', 'alice')
    Check 'note-only amend exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    $events = @(Read-Events $c)
    $amends = @($events | Where-Object { [string]$_.cmd -ceq 'queue.amend' })
    Check 'one queue.amend per successful call' ($amends.Count -eq 2) ($events | ConvertTo-Json -Depth 5)
    $state = Read-State $c
    $b = @($state.bookings | Where-Object { $_.id -eq 'b1' })
    Check 'note-only amend kept the booking and set the note' ($b.Count -eq 1 -and $b[0].booking -eq $newPath -and $b[0].note -eq 'path corrected') ($state | ConvertTo-Json -Depth 5)
}

function Test-AmendRefused {
    Write-Host 'refused: holding, released and cancelled bookings exit 2 with no event'
    $c = New-Case 'holding'
    $null = Invoke-OrchCli $c @('queue', 'book', 'h1', '-Owner', 'alice', '-Kind', 'editor', '-Booking', (New-GatedBooking $c 'h1.json'), '-Actor', 'alice')
    $null = Invoke-OrchCli $c @('queue', 'go', 'h1', '-Actor', 'alice')
    $r = Invoke-OrchCli $c @('queue', 'amend', 'h1', '-Booking', 'x', '-Actor', 'alice')
    Check 'holding amend exits 2 refused' ($r.exit -eq 2 -and $r.err -match 'refused') "exit=$($r.exit) $($r.err)"
    Check 'holding amend wrote no event' (@(Read-Events $c | Where-Object { [string]$_.cmd -ceq 'queue.amend' }).Count -eq 0)

    $c = New-Case 'released'
    $null = Invoke-OrchCli $c @('queue', 'book', 'r1', '-Owner', 'alice', '-Kind', 'editor', '-Booking', (New-GatedBooking $c 'r1.json'), '-Actor', 'alice')
    $null = Invoke-OrchCli $c @('queue', 'go', 'r1', '-Actor', 'alice')
    $null = Invoke-OrchCli $c @('queue', 'release', 'r1', '-Result', 'pass', '-Actor', 'alice')
    $r = Invoke-OrchCli $c @('queue', 'amend', 'r1', '-Booking', 'x', '-Actor', 'alice')
    Check 'released amend exits 2 refused' ($r.exit -eq 2 -and $r.err -match 'refused') "exit=$($r.exit) $($r.err)"

    $c = New-Case 'cancelled'
    $null = Invoke-OrchCli $c @('queue', 'book', 'c1', '-Owner', 'alice', '-Kind', 'editor', '-Booking', '?', '-Actor', 'alice')
    $null = Invoke-OrchCli $c @('queue', 'cancel', 'c1', '-Actor', 'alice')
    $r = Invoke-OrchCli $c @('queue', 'amend', 'c1', '-Note', 'late', '-Actor', 'alice')
    Check 'cancelled amend exits 2 refused' ($r.exit -eq 2 -and $r.err -match 'refused') "exit=$($r.exit) $($r.err)"
    Check 'cancelled amend wrote no event' (@(Read-Events $c | Where-Object { [string]$_.cmd -ceq 'queue.amend' }).Count -eq 0)
}

function Test-AmendUsage {
    Write-Host 'usage: neither -Booking nor -Note is exit 3, and a missing actor is exit 3'
    $c = New-Case 'usage'
    $null = Invoke-OrchCli $c @('queue', 'book', 'u1', '-Owner', 'alice', '-Kind', 'editor', '-Booking', '?', '-Actor', 'alice')
    $r = Invoke-OrchCli $c @('queue', 'amend', 'u1', '-Actor', 'alice')
    Check 'neither option exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
    Check 'neither option wrote no event' (@(Read-Events $c | Where-Object { [string]$_.cmd -ceq 'queue.amend' }).Count -eq 0)
    $r = Invoke-OrchCli $c @('queue', 'amend', 'u1', '-Booking', 'x')
    Check 'missing actor exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
}

try {
    Test-AmendBooked
    Test-AmendRefused
    Test-AmendUsage
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
