# Test-FleetFinish.ps1 - T22e: finish a job record written before later fields existed.
# Windows PowerShell 5.1 only. Every fixture is under the lab test-state; the worker
# launch is the fake dsh seam. Exit 0 means all passed.

[CmdletBinding()]
param()

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$ErrorActionPreference = 'Stop'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = [IO.Path]::GetFullPath((Join-Path $testBase ('fleet-finish-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)))
if (-not $root.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a root outside test-state: $root" }
$null = [IO.Directory]::CreateDirectory($root)
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$fakeDsh = Join-Path $labRoot 'scripts\agents\tests\fake-dsh.js'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0
$script:baseVars = @{
    ORCH_FLEET_DSH_ENTRY = $fakeDsh
    ORCH_MAIL_DSH_ENTRY = $fakeDsh
    FAKE_DSH_MODE = 'quiet-long'
    FAKE_DSH_QUIET_MS = '120000'
    ORCH_FLEET_ROOT = (Join-Path $root 'fleet-root')
    ORCH_TEST_FLEET_FREE_GB = '64'
    ORCH_TEST_FLEET_CPU_PCT = '1'
}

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
    if (-not $exited) { Stop-OrchProcessTree -RootId $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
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

function New-FakeSource {
    $src = Join-Path $root 'source'
    if ([IO.Directory]::Exists($src)) { return $src }
    $null = [IO.Directory]::CreateDirectory((Join-Path $src 'src'))
    $null = Invoke-Git $src @('init', '-q')
    $null = Invoke-Git $src @('config', 'user.email', 'fleet-finish@example.invalid')
    $null = Invoke-Git $src @('config', 'user.name', 'Fleet Finish Test')
    Write-Text (Join-Path $src 'src\a.txt') "a0`n"
    $null = Invoke-Git $src @('add', '-A')
    $null = Invoke-Git $src @('commit', '-q', '-m', 'base')
    return $src
}

function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $fleet = Join-Path $dir 'fleet'
    $state = Join-Path $dir 'state'
    $null = [IO.Directory]::CreateDirectory($fleet)
    $null = [IO.Directory]::CreateDirectory($state)
    return [pscustomobject]@{ Root = $dir; Fleet = $fleet; State = $state }
}

function New-LabArea([string] $CaseState, [string] $CaseFleet, [string] $Area, [string] $Source) {
    $r = Invoke-Orch $CaseState @('lab', 'new', '-Area', $Area, '-Source', $Source, '-Paths', 'src', '-FleetRoot', $CaseFleet)
    if ($r.exit -ne 0) { throw "lab new failed for ${Area}: exit=$($r.exit) $($r.out) $($r.err)" }
    $null = Invoke-Orch $CaseState @('owners', 'set', '-Area', $Area, '-Globs', 'src/**', '-FleetRoot', $CaseFleet)
    return (Join-Path $CaseFleet $Area)
}

function New-Brief([string] $CaseRoot, [string] $Name) {
    $path = Join-Path $CaseRoot $Name
    Write-Text $path "# fixture brief`n`nT22e finish test.`n"
    return $path
}

function New-Utc() {
    return [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

# The old record predates timedOut, startHung, emptyRun, queueMs, overheadMs,
# digestError and offeredForLanding. Those names are deliberately absent.
function New-FleetJob {
    param($Case, [string] $Id, [string] $Area, [string] $Lab, [string] $Task, [string] $JobState, [bool] $OldShape)
    $now = New-Utc
    $job = [ordered]@{
        id = $Id; area = $Area; taskFile = $Task; priority = 10; needs = @()
        kind = 'deepseek'; model = 'fixture'; promptFile = ''; resultFile = ''; backend = ''
        taskType = 'default'; routeProvider = 'deepseek'; routeReason = 'fixture'
        fallbackFrom = ''; fallbackError = ''; fallbackTo = ''; firstError = ''; maxQueueMs = 0
        fleetRoot = $Case.Fleet; state = $JobState; created = $now; pid = 0; labRoot = $Lab; runDir = ''
        headerPath = ''; stdoutPath = ''; stderrPath = ''; startedUtc = $now; finishedUtc = ''
        result = ''; runStatus = ''; exitCode = $null; ownershipFail = $false
        filesChanged = @(); signatures = @(); areaFile = ''; digestIds = @(); ownershipViolations = @()
        lastRefusedReason = ''; refusedUtc = ''; bookingId = ''; cancelled = $false
        startToken = ''; startRequestedUtc = ''
    }
    if (-not $OldShape) {
        $job['timedOut'] = $false
        $job['startHung'] = $false
        $job['emptyRun'] = $false
        $job['queueMs'] = $null
        $job['overheadMs'] = $null
        $job['evalTokensPerSec'] = $null
        $job['promptTokens'] = 0
        $job['evalTokens'] = 0
        $job['digestError'] = ''
        $job['offeredForLanding'] = $false
    }
    return $job
}

function Write-FleetState($Case, $Jobs, [int] $NextId) {
    Write-Json (Join-Path $Case.State 'fleet\state.json') ([ordered]@{ version = 1; nextId = $NextId; jobs = @($Jobs) })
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

function Get-Events([string] $State) {
    $path = Join-Path $State 'events.jsonl'
    if (-not [IO.File]::Exists($path)) { return @() }
    $list = @()
    foreach ($line in @([IO.File]::ReadLines($path))) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $list += (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { }
    }
    return @($list)
}

function Get-MailCount([string] $State, [string] $To) {
    $dir = Join-Path $State ("mail\$To\inbox")
    if (-not [IO.Directory]::Exists($dir)) { return 0 }
    return @(Get-ChildItem -LiteralPath $dir -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
}

function Test-Prop($Object, [string] $Name) {
    return ($null -ne $Object -and $null -ne $Object.PSObject.Properties[$Name])
}

function Test-OldShapeFinish {
    $src = New-FakeSource
    $c = New-Case 'old-shape'
    $area = 'old-area'
    $lab = New-LabArea $c.State $c.Fleet $area $src
    $brief = New-Brief $c.Root 'old-shape.md'
    $job = New-FleetJob $c 'job-0001' $area $lab $brief 'running' $true
    Write-FleetState $c @($job) 2
    Write-Json (Join-Path $c.State 'deps.json') ([ordered]@{ 'dependent-area' = [ordered]@{ areas = @($area) } })

    $tick = Invoke-Orch $c.State @('fleet', 'tick') $script:baseVars
    $stored = @(Get-Jobs $c.State)
    $first = $null
    if ($stored.Count -eq 1) { $first = $stored[0] }
    $text = ([string]$tick.out + "`n" + [string]$tick.err)
    $oldException = ($text -match "The property 'timedOut' cannot be found")
    Check 'one tick finishes an old-shape running job' ($tick.exit -eq 0 -and $null -ne $first -and [string]$first.state -eq 'finished') "exit=$($tick.exit) job=$($first | ConvertTo-Json -Compress) out=$($tick.out) err=$($tick.err)"
    MustDetect 'the old timedOut property exception is gone' ($tick.exit -eq 0 -and -not $oldException) "exit=$($tick.exit) err=$($tick.err)"
    $required = @('timedOut', 'startHung', 'emptyRun', 'queueMs', 'overheadMs', 'digestError', 'offeredForLanding')
    $missing = @($required | Where-Object { -not (Test-Prop $first $_) })
    Check 'the finished old record has every later field' ($missing.Count -eq 0) "missing=$($missing -join ',') job=$($first | ConvertTo-Json -Compress)"

    $digestPath = Join-Path $c.State 'areas\old-area.md'
    $digestOne = ''
    $stampOne = ''
    if ([IO.File]::Exists($digestPath)) {
        $digestOne = [IO.File]::ReadAllText($digestPath)
        $stampOne = ([IO.FileInfo]$digestPath).LastWriteTimeUtc.Ticks
    }
    $mailOne = Get-MailCount $c.State 'dependent-area'
    Start-Sleep -Milliseconds 1100
    $tickTwo = Invoke-Orch $c.State @('fleet', 'tick') $script:baseVars
    $digestTwo = ''
    $stampTwo = ''
    if ([IO.File]::Exists($digestPath)) {
        $digestTwo = [IO.File]::ReadAllText($digestPath)
        $stampTwo = ([IO.FileInfo]$digestPath).LastWriteTimeUtc.Ticks
    }
    $mailTwo = Get-MailCount $c.State 'dependent-area'
    MustDetect 'a second tick rewrites no digest and sends no second mail' ($tickTwo.exit -eq 0 -and $mailOne -eq 1 -and $mailTwo -eq 1 -and $digestTwo -ceq $digestOne -and $stampTwo -eq $stampOne) "exit=$($tickTwo.exit) mail=$mailOne/$mailTwo stamp=$stampOne/$stampTwo digestLen=$($digestOne.Length)/$($digestTwo.Length)"
}

function Test-FinishErrorContinues {
    $src = New-FakeSource
    $c = New-Case 'finish-error'
    $failArea = 'fail-area'
    $nextArea = 'next-area'
    $failLab = New-LabArea $c.State $c.Fleet $failArea $src
    $nextLab = New-LabArea $c.State $c.Fleet $nextArea $src
    $brief = New-Brief $c.Root 'finish-error.md'
    $jobOne = New-FleetJob $c 'job-0001' $failArea $failLab $brief 'running' $true
    $jobTwo = New-FleetJob $c 'job-0002' $nextArea $nextLab $brief 'queued' $false
    Write-FleetState $c @($jobOne, $jobTwo) 3
    Write-Json (Join-Path $c.State 'deps.json') ([ordered]@{ 'dependent-area' = [ordered]@{ areas = @($failArea) } })

    $seam = @{}
    foreach ($k in $script:baseVars.Keys) { $seam[$k] = $script:baseVars[$k] }
    $seam['ORCH_TEST_FLEET_FINISH_FAIL_ID'] = 'job-0001'
    $tick = Invoke-Orch $c.State @('fleet', 'tick') $seam
    $jobs = @(Get-Jobs $c.State)
    $events = @(Get-Events $c.State)
    $finishErrors = @($events | Where-Object { [string]$_.cmd -eq 'fleet.finish-error' -and [string]$_.id -eq 'job-0001' })
    $started = @($events | Where-Object { [string]$_.cmd -eq 'fleet.started' -and [string]$_.id -eq 'job-0002' })
    $first = $null
    $second = $null
    foreach ($j in $jobs) {
        if ([string]$j.id -eq 'job-0001') { $first = $j }
        if ([string]$j.id -eq 'job-0002') { $second = $j }
    }
    $logged = ($finishErrors.Count -eq 1 -and -not [string]::IsNullOrWhiteSpace([string]$finishErrors[0].message))
    MustDetect 'a finish failure is logged and the next queued job still starts' ($tick.exit -eq 0 -and $logged -and $null -ne $second -and [string]$second.state -eq 'running' -and $started.Count -eq 1) "exit=$($tick.exit) errors=$($finishErrors.Count) second=$(($second | ConvertTo-Json -Compress)) started=$($started.Count) out=$($tick.out) err=$($tick.err)"
    $pidCreated = ''
    if ($null -ne $second -and $null -ne $second.PSObject.Properties['pidCreated']) { $pidCreated = [string]$second.pidCreated }
    Check 'a started job records pidCreated for a later tree stop' ($null -ne $second -and -not [string]::IsNullOrWhiteSpace($pidCreated)) "second=$(($second | ConvertTo-Json -Compress))"
    Check 'the failed finish leaves its job for the next tick' ($null -ne $first -and [string]$first.state -eq 'running') "job=$(($first | ConvertTo-Json -Compress))"

    $tickTwo = Invoke-Orch $c.State @('fleet', 'tick') $script:baseVars
    $jobsTwo = @(Get-Jobs $c.State)
    $firstTwo = $null
    foreach ($j in $jobsTwo) { if ([string]$j.id -eq 'job-0001') { $firstTwo = $j } }
    $mailCount = Get-MailCount $c.State 'dependent-area'
    MustDetect 'the retry finishes the failed job once' ($tickTwo.exit -eq 0 -and $null -ne $firstTwo -and [string]$firstTwo.state -eq 'finished' -and $mailCount -eq 1) "exit=$($tickTwo.exit) job=$(($firstTwo | ConvertTo-Json -Compress)) mail=$mailCount err=$($tickTwo.err)"
    $null = Invoke-Orch $c.State @('fleet', 'cancel', '-Area', $nextArea) $script:baseVars
}

Write-Host "`n[old-shape-finish]"
try { Test-OldShapeFinish } catch { Check 'old-shape-finish completed without an exception' $false $_.Exception.Message }
Write-Host "`n[finish-error-continues]"
try { Test-FinishErrorContinues } catch { Check 'finish-error-continues completed without an exception' $false $_.Exception.Message }
Write-Host "`nfleet-finish: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
if ($script:failures -gt 0) { exit 1 }
exit 0
