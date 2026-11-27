# Run-AgentFleetLive.ps1 - the T23a live test runner: setup, real fleet ticks, budgets, report.
# Windows PowerShell 5.1 only. Real DeepSeek runs only with -Live, through the lab bridge.
[CmdletBinding()]
param(
    [string] $LabRoot = 'A:\ZomberaTemp\orch-lab-t23a',
    [string] $StateRoot = 'A:\ZomberaTemp\orch-lab-t23a\state',
    [string] $FleetRoot = 'A:\ZomberaTemp\orch-lab-t23a\fleet',
    [string] $AgentsRoot = 'A:\ZomberaTemp\orch-lab-t23a\agents',
    [switch] $Live,
    [switch] $SetupOnly,
    [int] $MaxResumes = 40,
    [int] $MaxTokens = 3000000,
    [int] $MaxWallMinutes = 60,
    [int] $PollSeconds = 10
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$LabRoot = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\')
$StateRoot = [IO.Path]::GetFullPath($StateRoot).TrimEnd('\')
$FleetRoot = [IO.Path]::GetFullPath($FleetRoot).TrimEnd('\')
$AgentsRoot = [IO.Path]::GetFullPath($AgentsRoot).TrimEnd('\')
$ThreadId = 't23a-job'
$Orch = Join-Path $LabRoot 'scripts\orch\orch.ps1'
$PsExe = Join-Path $PSHOME 'powershell.exe'
$LogPath = Join-Path $StateRoot 'live-run.log'
$ReportPath = Join-Path $StateRoot 'run-report.json'

function Add-Log([string] $Text) {
    $line = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ') + ' ' + $Text
    Write-Host $line
    [IO.File]::AppendAllText($LogPath, $line + "`r`n", (New-Object Text.UTF8Encoding($false)))
}
function Read-SharedLines([string] $Path) {
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return @() }
    $fs = $null; $sr = $null
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $sr = New-Object IO.StreamReader($fs)
        $lines = @()
        while ($null -ne ($line = $sr.ReadLine())) { $lines += $line }
        return @($lines)
    } catch { return @() }
    finally {
        if ($null -ne $sr) { try { $sr.Dispose() } catch { } }
        if ($null -ne $fs) { try { $fs.Dispose() } catch { } }
    }
}
function Invoke-OrchChild([string[]] $CliArgs) {
    $all = & $PsExe -NoProfile -ExecutionPolicy Bypass -File $Orch @CliArgs 2>&1
    return ((@($all | ForEach-Object { [string]$_ })) -join "`r`n")
}
function Read-Events {
    $path = Join-Path $StateRoot 'events.jsonl'
    if (-not [IO.File]::Exists($path)) { return @() }
    $list = @()
    foreach ($line in @(Read-SharedLines $path)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $list += (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { }
    }
    return @($list)
}
function Get-TokenUsage {
    $input = [long]0; $output = [long]0; $total = [long]0; $runs = 0
    foreach ($lab in @(Get-ChildItem -LiteralPath $AgentsRoot -Directory -ErrorAction SilentlyContinue)) {
        $bridge = Join-Path $lab.FullName 'artifacts\agent-bridge'
        if (-not [IO.Directory]::Exists($bridge)) { continue }
        foreach ($run in @(Get-ChildItem -LiteralPath $bridge -Directory -ErrorAction SilentlyContinue)) {
            $ev = Join-Path $run.FullName 'events.ndjson'
            if (-not [IO.File]::Exists($ev)) { continue }
            $runs++
            foreach ($line in @(Read-SharedLines $ev)) {
                if ([string]::IsNullOrWhiteSpace($line)) { continue }
                try { $e = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { continue }
                if ([string]$e.type -ne 'status' -or [string]$e.phase -ne 'step_end') { continue }
                if ($null -eq $e.PSObject.Properties['usage'] -or $null -eq $e.usage) { continue }
                $u = $e.usage
                $in = 0; $out = 0; $tt = 0
                if ($null -ne $u.PSObject.Properties['inputTokens']) { $in = [long]$u.inputTokens }
                if ($null -ne $u.PSObject.Properties['outputTokens']) { $out = [long]$u.outputTokens }
                if ($null -ne $u.PSObject.Properties['totalTokens']) { $tt = [long]$u.totalTokens }
                elseif ($in + $out -gt 0) { $tt = $in + $out }
                $input += $in; $output += $out; $total += $tt
            }
        }
    }
    return [pscustomobject]@{ runs = $runs; input = $input; output = $output; total = $total }
}
function Get-RunStats {
    $perAgent = [ordered]@{}
    $resumes = [ordered]@{}
    $total = 0
    foreach ($lab in @(Get-ChildItem -LiteralPath $AgentsRoot -Directory -ErrorAction SilentlyContinue)) {
        $bridge = Join-Path $lab.FullName 'artifacts\agent-bridge'
        if (-not [IO.Directory]::Exists($bridge)) { continue }
        $runs = @(Get-ChildItem -LiteralPath $bridge -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match '^\d{8}-\d{6}-\d+$' -and [IO.File]::Exists((Join-Path $_.FullName 'events.ndjson')) })
        $n = $runs.Count
        $perAgent[[string]$lab.Name] = $n
        $r = 0
        if ($n -gt 1) { $r = $n - 1 }
        $resumes[[string]$lab.Name] = $r
        $total += $r
    }
    return [pscustomobject]@{ runsPerAgent = $perAgent; resumesPerAgent = $resumes; resumes = $total }
}
function Get-MailStats {
    $events = @(Read-Events)
    $sent = @($events | Where-Object { [string]$_.cmd -eq 'mail.sent' })
    $delivered = @($events | Where-Object { [string]$_.cmd -eq 'mail.delivered' })
    $pairs = [ordered]@{}
    foreach ($e in $sent) {
        $a = [string]$e.from; $b = [string]$e.to
        if ($a -gt $b) { $tmp = $a; $a = $b; $b = $tmp }
        $key = $a + ' <-> ' + $b
        if (-not $pairs.Contains($key)) { $pairs[$key] = 0 }
        $pairs[$key] = [int]$pairs[$key] + 1
    }
    $resumes = [ordered]@{}
    foreach ($e in $delivered) {
        $to = [string]$e.to
        if (-not $resumes.Contains($to)) { $resumes[$to] = 0 }
        $resumes[$to] = [int]$resumes[$to] + 1
    }
    return [pscustomobject]@{ sent = $sent.Count; delivered = $delivered.Count; pairs = $pairs; resumes = $resumes }
}
function Get-ThreadState {
    $path = Join-Path $StateRoot ('threads\' + $ThreadId + '.json')
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8))) } catch { return $null }
}
function Get-GuardSummary {
    $jobs = @()
    $statePath = Join-Path $StateRoot 'fleet\state.json'
    if ([IO.File]::Exists($statePath)) {
        try { $jobs = @((ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($statePath))).jobs) } catch { $jobs = @() }
    }
    $runs = 0; $tripped = 0; $writes = 0; $details = @()
    foreach ($j in $jobs) {
        $p = [string]$j.stdoutPath
        if ([string]::IsNullOrWhiteSpace($p) -or -not [IO.File]::Exists($p)) { continue }
        $last = ''
        foreach ($line in @(Read-SharedLines $p)) { if ($line.Trim().StartsWith('{')) { $last = $line } }
        if ([string]::IsNullOrWhiteSpace($last)) { continue }
        try { $rec = ConvertFrom-Json -InputObject $last -ErrorAction Stop } catch { continue }
        if ($null -eq $rec.PSObject.Properties['liveGuard']) { continue }
        $runs++
        $g = $rec.liveGuard
        if ([bool]$g.tripped) { $tripped++ }
        $wc = 0
        if ($null -ne $g.PSObject.Properties['writes']) { $wc = @($g.writes).Count }
        $writes += $wc
        $details += [ordered]@{ job = [string]$j.id; area = [string]$j.area; tripped = [bool]$g.tripped; writes = $wc }
    }
    return [pscustomobject]@{ runs = $runs; tripped = $tripped; writes = $writes; details = @($details) }
}
function Stop-Agents([string] $Reason) {
    $null = Invoke-OrchChild @('agents', 'stop', '-Reason', $Reason, '-StateRoot', $StateRoot)
    $null = Invoke-OrchChild @('agents', 'tick', '-StateRoot', $StateRoot)
}

$env:ORCH_FLEET_ROOT = $FleetRoot
$env:ORCH_STATE_ROOT = $StateRoot
$env:ORCH_REPO_ROOT = $LabRoot
$env:ORCH_LIVE_REPO_ROOT = (Join-Path $LabRoot 'live-guard')
$env:ORCH_AGENT_TEMP = (Join-Path $LabRoot 'temp')
$env:ORCH_MAIL_TIMEOUT_SEC = '900'
$env:ORCH_BRIDGE_ROOT = (Join-Path $LabRoot 'bridge')
$env:PATH = (Join-Path $StateRoot 'bin') + ';' + $env:PATH

if (-not (Test-Path (Join-Path $StateRoot 'agents\roster.json'))) {
    $init = Join-Path $PSScriptRoot 'Initialize-T23aFleet.ps1'
    & $PsExe -NoProfile -ExecutionPolicy Bypass -File $init -LabRoot $LabRoot -StateRoot $StateRoot -FleetRoot $FleetRoot -AgentsRoot $AgentsRoot
    if ($LASTEXITCODE -ne 0) { throw "initialize failed: exit $LASTEXITCODE" }
}
if ($SetupOnly -or -not $Live) {
    Write-Host "setup ready; pass -Live to start real DeepSeek runs"
    Write-Host "state=$StateRoot fleet=$FleetRoot agents=$AgentsRoot thread=$ThreadId"
    exit 0
}

$start = Get-Date
$deadline = $start.AddMinutes($MaxWallMinutes)
$stopReason = ''
$done = $false
$capTripped = ''
Add-Log "live resume budgetResumes=$MaxResumes budgetTokens=$MaxTokens wallMin=$MaxWallMinutes (existing runs counted)"

while ((Get-Date) -lt $deadline) {
    try {
        $tick = Invoke-OrchChild @('agents', 'tick', '-StateRoot', $StateRoot)
        Add-Log ('tick: ' + (($tick -split "`r?`n" | Where-Object { $_.Trim() }) -join ' | '))
    } catch { Add-Log ('tick failed: ' + $_.Exception.Message) }
    $usage = [pscustomobject]@{ runs = 0; input = [long]0; output = [long]0; total = [long]0 }
    try { $usage = Get-TokenUsage } catch { Add-Log ('usage read failed: ' + $_.Exception.Message) }
    $mail = [pscustomobject]@{ sent = 0; delivered = 0; pairs = [ordered]@{}; resumes = [ordered]@{} }
    try { $mail = Get-MailStats } catch { Add-Log ('mail read failed: ' + $_.Exception.Message) }
    $runStats = [pscustomobject]@{ runsPerAgent = [ordered]@{}; resumesPerAgent = [ordered]@{}; resumes = 0 }
    try { $runStats = Get-RunStats } catch { Add-Log ('run read failed: ' + $_.Exception.Message) }
    $threadState = Get-ThreadState
    Add-Log ("usage runs=$($usage.runs) tokens=$($usage.total) resumes=$($runStats.resumes) delivered=$($mail.delivered)")
    if ($usage.total -ge $MaxTokens) { $stopReason = "token budget $($usage.total) >= $MaxTokens"; break }
    if ($runStats.resumes -ge $MaxResumes) { $stopReason = "resume budget $($runStats.resumes) >= $MaxResumes"; break }
    if ($null -ne $threadState -and [bool]$threadState.closed) {
        $capTripped = [string]$threadState.closedReason
        $stopReason = "thread cap tripped: $capTripped"
        break
    }
    if ([IO.File]::Exists((Join-Path $AgentsRoot 'planner\DONE.md'))) { $done = $true; $stopReason = 'planner declared done'; break }
    Start-Sleep -Seconds $PollSeconds
}
if ([string]::IsNullOrWhiteSpace($stopReason)) { $stopReason = 'wall time reached' }
Add-Log "stopping: $stopReason"
Stop-Agents $stopReason

$usage = [pscustomobject]@{ runs = 0; input = [long]0; output = [long]0; total = [long]0 }
try { $usage = Get-TokenUsage } catch { }
$mail = [pscustomobject]@{ sent = 0; delivered = 0; pairs = [ordered]@{}; resumes = [ordered]@{} }
try { $mail = Get-MailStats } catch { }
$runStats = [pscustomobject]@{ runsPerAgent = [ordered]@{}; resumesPerAgent = [ordered]@{}; resumes = 0 }
try { $runStats = Get-RunStats } catch { }
$threadState = Get-ThreadState
$guard = Get-GuardSummary
$cost = $null
$pricePath = Join-Path $StateRoot 'usage\prices.json'
if ([IO.File]::Exists($pricePath)) {
    try {
        $p = (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($pricePath, [Text.Encoding]::UTF8))).deepseek
        $cost = [math]::Round(($usage.input / 1000000.0 * [double]$p.input) + ($usage.output / 1000000.0 * [double]$p.output), 6)
    } catch { }
}
$jobs = @()
$statePath = Join-Path $StateRoot 'fleet\state.json'
if ([IO.File]::Exists($statePath)) { try { $jobs = @((ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($statePath))).jobs) } catch { } }
$jobStates = [ordered]@{}
foreach ($j in $jobs) { $jobStates[[string]$j.area] = [string]$j.state }
$userSays = @(Read-Events | Where-Object { [string]$_.cmd -eq 'user.say' -and [string]$_.actor -notin @('user','user-dashboard') })
$report = [ordered]@{
    utc = (Get-Date).ToUniversalTime().ToString('o')
    thread = $ThreadId
    done = $done
    stopReason = $stopReason
    capTripped = $capTripped
    wallSec = [math]::Round(((Get-Date) - $start).TotalSeconds, 1)
    jobs = $jobStates
    messagePairs = $mail.pairs
    messagesSent = $mail.sent
    deliveries = $mail.delivered
    deliveriesPerAgent = $mail.resumes
    runsPerAgent = $runStats.runsPerAgent
    resumesTotal = $runStats.resumes
    resumesPerAgent = $runStats.resumesPerAgent
    tokensInput = $usage.input
    tokensOutput = $usage.output
    tokensTotal = $usage.total
    runsWithUsage = $usage.runs
    costUsd = $cost
    threadState = $threadState
    liveGuard = $guard
    agentUserSays = @($userSays | ForEach-Object { [ordered]@{ seq = [int]$_.seq; actor = [string]$_.actor } })
    budgets = [ordered]@{ maxResumes = $MaxResumes; maxTokens = $MaxTokens; maxWallMinutes = $MaxWallMinutes }
}
[IO.File]::WriteAllText($ReportPath, ((ConvertTo-Json -InputObject $report -Depth 10) + "`n"), (New-Object Text.UTF8Encoding($false)))
Add-Log "report: $ReportPath"
Write-Host "resumes=$($runStats.resumes) deliveries=$($mail.delivered) tokens=$($usage.total) costUsd=$cost done=$done cap=$capTripped guardRuns=$($guard.runs) guardTripped=$($guard.tripped) guardWrites=$($guard.writes)"
exit $(if ($done -or $null -ne $threadState) { 0 } else { 1 })
