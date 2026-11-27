# Test-FleetStop.ps1 - T22e-r2: fleet tree stop must verify root age and never sweep a reused PID.
# Windows PowerShell 5.1 only. Every fixture is under the lab test-state; the process table
# is a fake JSON seam, so no real process is ever addressed by a fake PID. Exit 0 means all passed.

[CmdletBinding()]
param()

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$ErrorActionPreference = 'Stop'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = [IO.Path]::GetFullPath((Join-Path $testBase ('fleet-stop-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)))
if (-not $root.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a root outside test-state: $root" }
$null = [IO.Directory]::CreateDirectory($root)
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0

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

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 60) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-OrchProcessTree -RootId $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
}

function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

function Write-Json([string] $Path, $Object) {
    Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 8) + "`n")
}

function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $state = Join-Path $dir 'state'
    $null = [IO.Directory]::CreateDirectory($state)
    return [pscustomobject]@{ Root = $dir; State = $state; Table = (Join-Path $dir 'processes.json'); Probe = (Join-Path $dir 'probe.ps1') }
}

function Write-Probe($Case) {
    $text = @(
        'param([string] $LabRoot, [string] $State, [string] $JobPath, [string] $OutPath, [string] $TablePath = '''', [string] $ProtectRoot = '''')',
        '$ErrorActionPreference = ''Stop''',
        '. (Join-Path $LabRoot ''scripts\orch\OrchFleet.ps1'')',
        '$parentKey = ''Parent'' + ''ProcessId''',
        'if (-not [string]::IsNullOrWhiteSpace($ProtectRoot) -and [IO.File]::Exists($TablePath)) {',
        '    $rows = @(ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($TablePath)))',
        '    $rootRow = @($rows | Where-Object { [int]$_.ProcessId -eq [int]$ProtectRoot } | Select-Object -First 1)',
        '    if ($rootRow.Count -eq 1) {',
        '        $created = [string]$rootRow[0].CreationDate',
        '        $middle = [ordered]@{ ProcessId = 70000; CreationDate = $created }',
        '        $middle[$parentKey] = [int]$ProtectRoot',
        '        $mine = [ordered]@{ ProcessId = [int]$PID; CreationDate = $created }',
        '        $mine[$parentKey] = 70000',
        '        $rows = @($rows) + [pscustomobject]$middle + [pscustomobject]$mine',
        '        [IO.File]::WriteAllText($TablePath, ((ConvertTo-Json -InputObject @($rows) -Depth 8) + "`n"), (New-Object Text.UTF8Encoding($false)))',
        '    }',
        '}',
        '$job = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($JobPath))',
        '$stopped = @(Stop-OrchFleetProcessTree -Root $State -Job $job)',
        '$events = @()',
        '$eventPath = Join-Path $State ''events.jsonl''',
        'if ([IO.File]::Exists($eventPath)) {',
        '    foreach ($line in @([IO.File]::ReadLines($eventPath))) {',
        '        if ([string]::IsNullOrWhiteSpace($line)) { continue }',
        '        try { $events += (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { }',
        '    }',
        '}',
        '$data = [ordered]@{ pid = [int]$PID; stopped = @($stopped | ForEach-Object { [int]$_ }); events = @($events) }',
        '[IO.File]::WriteAllText($OutPath, ((ConvertTo-Json -InputObject $data -Depth 8) + "`n"), (New-Object Text.UTF8Encoding($false)))'
    ) -join "`r`n"
    Write-Text $Case.Probe $text
}

function Invoke-Probe($Case, $Job, $Rows, [string] $ProtectRoot = '') {
    Write-Json $Case.Table @($Rows)
    $jobPath = Join-Path $Case.Root 'job.json'
    Write-Json $jobPath $Job
    $outPath = Join-Path $Case.Root 'result.json'
    if ([IO.File]::Exists($outPath)) { [IO.File]::Delete($outPath) }
    $v = @{ ORCH_TEST_FLEET_PROCESS_TABLE = $Case.Table }
    $r = Invoke-Host @($Case.Probe, $labRoot, $Case.State, $jobPath, $outPath, $Case.Table, $ProtectRoot) $v
    $data = $null
    if ([IO.File]::Exists($outPath)) {
        try { $data = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($outPath)) -ErrorAction Stop } catch { $data = $null }
    }
    return [pscustomobject]@{ exit = $r.exit; out = $r.out; err = $r.err; data = $data }
}

function New-Job([int] $ProcId, [string] $PidCreated) {
    $job = [ordered]@{ id = 'job-0001'; area = 'tree-area'; pid = $ProcId; pidCreated = $PidCreated }
    return [pscustomobject]$job
}

function Get-Stopped($Result) {
    if ($null -eq $Result.data) { return @() }
    return @($Result.data.stopped | ForEach-Object { [int]$_ })
}

function Get-StopUnverified($Result) {
    if ($null -eq $Result.data) { return @() }
    return @($Result.data.events | Where-Object { [string]$_.cmd -eq 'fleet.stop-unverified' })
}

function New-Row([int] $ProcId, [int] $ParentId, [string] $Created) {
    $parentKey = 'Parent' + 'ProcessId'
    $row = [ordered]@{ ProcessId = $ProcId; Name = 'fake.exe'; CreationDate = $Created }
    $row[$parentKey] = $ParentId
    return $row
}

function Test-TreeRules {
    $c = New-Case 'tree-rules'
    Write-Probe $c
    $rows = @(
        (New-Row 900010 1 '2026-11-07T01:00:00.000Z'),
        (New-Row 900011 900010 '2026-11-06T23:00:00.000Z'),
        (New-Row 900012 900010 '2026-11-07T01:00:01.000Z'),
        (New-Row 900013 900012 '2026-11-07T01:00:02.000Z')
    )
    $job = New-Job 900010 '2026-11-07T01:00:00.000Z'
    $r = Invoke-Probe $c $job $rows
    $stopped = @(Get-Stopped $r)
    $hasRoot = @($stopped | Where-Object { $_ -eq 900010 }).Count -eq 1
    $hasChild = @($stopped | Where-Object { $_ -eq 900012 }).Count -eq 1
    $hasGrand = @($stopped | Where-Object { $_ -eq 900013 }).Count -eq 1
    $hasOrphan = @($stopped | Where-Object { $_ -eq 900011 }).Count -gt 0
    Check 'a verified root and its real children are stopped' ($r.exit -eq 0 -and $hasRoot -and $hasChild -and $hasGrand) "exit=$($r.exit) stopped=$($stopped -join ',') out=$($r.out) err=$($r.err)"
    MustDetect 'an orphan created before the root is not stopped' ($r.exit -eq 0 -and -not $hasOrphan) "stopped=$($stopped -join ',') err=$($r.err)"
}

function Test-ProtectedPid {
    $c = New-Case 'protected-pid'
    Write-Probe $c
    $rows = @((New-Row 900040 1 '2026-11-07T01:00:00.000Z'))
    $job = New-Job 900040 '2026-11-07T01:00:00.000Z'
    $r = Invoke-Probe $c $job $rows '900040'
    $stopped = @(Get-Stopped $r)
    $hostPid = 0
    if ($null -ne $r.data -and $null -ne $r.data.PSObject.Properties['pid']) { $hostPid = [int]$r.data.pid }
    $hasHost = @($stopped | Where-Object { $_ -eq $hostPid }).Count -gt 0
    $hasRoot = @($stopped | Where-Object { $_ -eq 900040 }).Count -gt 0
    $hasMiddle = @($stopped | Where-Object { $_ -eq 70000 }).Count -gt 0
    MustDetect 'PID and its ancestors are never in the stop list' ($r.exit -eq 0 -and $hostPid -gt 0 -and -not $hasHost -and -not $hasRoot -and -not $hasMiddle) "exit=$($r.exit) host=$hostPid stopped=$($stopped -join ',') out=$($r.out) err=$($r.err)"
}

function Test-ReusedRoot {
    $c = New-Case 'reused-root'
    Write-Probe $c
    $rows = @(
        (New-Row 900020 1 '2026-11-07T01:00:10.000Z'),
        (New-Row 900021 900020 '2026-11-07T01:00:11.000Z')
    )
    $job = New-Job 900020 '2026-11-07T01:00:00.000Z'
    $r = Invoke-Probe $c $job $rows
    $stopped = @(Get-Stopped $r)
    $logged = @(Get-StopUnverified $r)
    MustDetect 'a reused root stops nothing and logs fleet.stop-unverified' ($r.exit -eq 0 -and $stopped.Count -eq 0 -and $logged.Count -eq 1 -and [string]$logged[0].id -eq 'job-0001' -and [int]$logged[0].pid -eq 900020) "exit=$($r.exit) stopped=$($stopped -join ',') events=$($logged.Count) out=$($r.out) err=$($r.err)"
}

function Test-OldRecord {
    $c = New-Case 'old-record'
    Write-Probe $c
    $rows = @(
        (New-Row 900030 1 '2026-11-07T01:00:00.000Z'),
        (New-Row 900031 900030 '2026-11-07T01:00:01.000Z')
    )
    $job = New-Job 900030 ''
    $r = Invoke-Probe $c $job $rows
    $stopped = @(Get-Stopped $r)
    $logged = @(Get-StopUnverified $r)
    MustDetect 'an old record without pidCreated stops nothing and logs it' ($r.exit -eq 0 -and $stopped.Count -eq 0 -and $logged.Count -eq 1 -and [int]$logged[0].pid -eq 900030) "exit=$($r.exit) stopped=$($stopped -join ',') events=$($logged.Count) out=$($r.out) err=$($r.err)"
}

foreach ($name in @('tree-rules', 'protected-pid', 'reused-root', 'old-record')) {
    Write-Host "`n[$name]"
    try {
        if ($name -eq 'tree-rules') { Test-TreeRules }
        elseif ($name -eq 'protected-pid') { Test-ProtectedPid }
        elseif ($name -eq 'reused-root') { Test-ReusedRoot }
        else { Test-OldRecord }
    } catch { Check "$name completed without an exception" $false $_.Exception.Message }
}
Write-Host "`nfleet-stop: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
if ($script:failures -gt 0) { exit 1 }
exit 0
