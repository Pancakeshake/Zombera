# Test-Fleet.ps1 - lab trees, ownership, fleet scheduler, digests and hub.
# Windows PowerShell 5.1 only. Every state root is under the lab test-state and every
# worker launch uses tests\fake-dsh.js through ORCH_FLEET_DSH_ENTRY. Exit 0 means all passed.
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('fleet-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$fakeDsh = Join-Path $labRoot 'scripts\agents\tests\fake-dsh.js'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0
$script:baseVars = @{ ORCH_FLEET_DSH_ENTRY = $fakeDsh; ORCH_MAIL_DSH_ENTRY = $fakeDsh }

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}

function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $script:baseVars.Keys) { $psi.EnvironmentVariables[$k] = [string]$script:baseVars[$k] }
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-OwnTree $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
}

function Stop-OwnTree([int] $RootId, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}

function Invoke-Orch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($orch) + $CliArgs + @('-StateRoot', $State)) $Vars
}

function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

function Write-Json([string] $Path, $Object) {
    Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n")
}

function Invoke-Git([string] $Repo, [string[]] $GitArgs) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $text = @(& git -C $Repo @GitArgs 2>&1 | ForEach-Object { [string]$_ }) }
    finally { $ErrorActionPreference = $old }
    return [pscustomobject]@{ exit = $LASTEXITCODE; out = ($text -join "`n"); lines = $text }
}

function New-FakeSource([string] $Name = 'source') {
    $src = Join-Path $root $Name
    $null = New-Item -ItemType Directory -Path $src -Force
    $null = Invoke-Git $src @('init', '-q')
    $null = Invoke-Git $src @('config', 'user.email', 'fleet-test@example.invalid')
    $null = Invoke-Git $src @('config', 'user.name', 'Fleet Test')
    Write-Text (Join-Path $src 'src\a.txt') 'a0'
    Write-Text (Join-Path $src 'src\b.txt') 'b0'
    Write-Text (Join-Path $src 'src\nested\c.txt') 'c0'
    Write-Text (Join-Path $src 'docs\readme.md') 'docs0'
    $null = Invoke-Git $src @('add', '-A')
    $null = Invoke-Git $src @('commit', '-q', '-m', 'base')
    return $src
}

function New-Case([string] $Name) {
    $d = Join-Path $root $Name
    $fleet = Join-Path $d 'fleet'
    $state = Join-Path $d 'state'
    $null = New-Item -ItemType Directory -Path $fleet -Force
    $null = New-Item -ItemType Directory -Path $state -Force
    return [pscustomobject]@{ Root = $d; Fleet = $fleet; State = $state }
}

function Get-FleetState([string] $State) {
    $path = Join-Path $State 'fleet\state.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop) } catch { return $null }
}

function Get-Jobs([string] $State) {
    $s = Get-FleetState $State
    if ($null -eq $s) { return @() }
    return @($s.jobs)
}

function Get-RunningJobs([string] $State) {
    return @(Get-Jobs $State | Where-Object { [string]$_.state -eq 'running' })
}

function Get-EventLines([string] $State) {
    $path = Join-Path $State 'events.jsonl'
    if (-not [IO.File]::Exists($path)) { return @() }
    $list = @()
    foreach ($line in @([IO.File]::ReadLines($path))) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $list += (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { }
    }
    return @($list)
}

function New-Lab([string] $State, [string] $Fleet, [string] $Area, [string] $Source, [string] $Paths = 'src') {
    $a = @('lab', 'new', '-Area', $Area, '-Source', $Source, '-FleetRoot', $Fleet)
    if (-not [string]::IsNullOrWhiteSpace($Paths)) { $a += @('-Paths', $Paths) }
    return Invoke-Orch $State $a
}

function Set-Owners([string] $State, [string] $Area, [string] $Globs) {
    return Invoke-Orch $State @('owners', 'set', '-Area', $Area, '-Globs', $Globs)
}

function Set-Config([string] $State, [int] $MaxWorkers = 10, [int] $MaxHeavy = 3, [int] $MinFreeGB = 0, [int] $MaxCpuPct = 100) {
    Write-Json (Join-Path $State 'fleet\config.json') ([ordered]@{
        maxWorkers = $MaxWorkers; maxHeavy = $MaxHeavy; minFreeGB = $MinFreeGB; maxCpuPct = $MaxCpuPct
    })
}

function Enqueue([string] $State, [string] $Area, [string] $TaskFile, [int] $Priority = 0, [string] $Needs = '') {
    $a = @('fleet', 'enqueue', '-Area', $Area, '-TaskFile', $TaskFile, '-Priority', [string]$Priority)
    if (-not [string]::IsNullOrWhiteSpace($Needs)) { $a += @('-Needs', $Needs) }
    return Invoke-Orch $State $a
}

function New-Brief([string] $CaseRoot, [string] $Name = 'brief.md', [string] $Text = '# fake brief') {
    $p = Join-Path $CaseRoot $Name
    Write-Text $p $Text
    return $p
}

function Test-NoReparse([string] $Path) {
    $bad = @()
    function Walk([string] $Dir) {
        foreach ($e in @([IO.Directory]::EnumerateFileSystemEntries($Dir))) {
            $attr = [IO.File]::GetAttributes($e)
            if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { $script:reparseHits += $e; continue }
            if (($attr -band [IO.FileAttributes]::Directory) -ne 0) { Walk $e }
        }
    }
    $script:reparseHits = @()
    Walk $Path
    return (@($script:reparseHits).Count -eq 0)
}

function Get-Page([string] $State, [hashtable] $Vars = @{}) {
    $r = Invoke-Orch $State @('usage', '-Html') $Vars
    $path = Join-Path $State 'usage\index.html'
    $text = ''
    if ([IO.File]::Exists($path)) { $text = [IO.File]::ReadAllText($path) }
    $data = $null
    $m = [regex]::Match($text, '<script type="application/json" id="usage-data">(.*?)</script>')
    if ($m.Success) { try { $data = ConvertFrom-Json -InputObject $m.Groups[1].Value -ErrorAction Stop } catch { } }
    return [pscustomobject]@{ exit = $r.exit; out = $r.out; err = $r.err; text = $text; data = $data }
}

. (Join-Path $PSScriptRoot 'Test-FleetLabs.ps1')
. (Join-Path $PSScriptRoot 'Test-FleetScheduler.ps1')

$tests = [ordered]@{
    'lab-new' = 'Test-LabNew'
    'refresh' = 'Test-Refresh'
    'remove' = 'Test-Remove'
    'owners' = 'Test-Owners'
    'ownership-fail' = 'Test-OwnershipFail'
    'scheduler' = 'Test-Scheduler'
    'fleet-root-config' = 'Test-FleetRootConfig'
    'editor-under-hold' = 'Test-EditorBookingUnderHold'
    'editor-booking-refused' = 'Test-EditorBookingRefused'
    'editor-booking-notified' = 'Test-EditorBookingNotified'
    'editor-booking-unaddressed' = 'Test-EditorBookingUnaddressed'
    'job-timeout' = 'Test-JobTimeout'
    'bridge-record-share' = 'Test-BridgeRecordShare'
    'concurrent-tick' = 'Test-ConcurrentTick'
    'digest' = 'Test-Digest'
    'header' = 'Test-Header'
    'hub' = 'Test-Hub'
}
foreach ($name in $tests.Keys) {
    if (-not [string]::IsNullOrWhiteSpace($Only) -and $Only -ne $name) { continue }
    Write-Host "`n[$name]"
    try { & $tests[$name] } catch { Check "$name completed without an exception" $false $_.Exception.Message }
}
Write-Host "`nfleet: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
if ($script:failures -gt 0) { exit 1 }
exit 0
