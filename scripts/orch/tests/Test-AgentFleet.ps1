# Test-AgentFleet.ps1 - T23a: agent stop flag/hold, fleet gate, Claude mail never woken,
# Claude-actor mail resuming an agent, the worker header and path redirects.
# Windows PowerShell 5.1 only. Every state root is under the lab test-state; every launch
# uses a test-owned PID or the fake dsh below. Exit 0 means all checks passed.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$ErrorActionPreference = 'Stop'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if (-not (Test-Path function:Get-OrchProcessTree)) {
    . (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
}
if (-not (Test-Path function:Get-OrchMailProcessCreationIdentity)) {
    . (Join-Path $labRoot 'scripts\orch\OrchMailIdentity.ps1')
}
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$stamp = (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID
$script:baseRoot = Join-Path $testBase ('agent-fleet-' + $stamp)
$null = New-Item -ItemType Directory -Path $script:baseRoot -Force
$script:orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$script:oldOrch = Join-Path $labRoot 'test-state\before-t23a\scripts\orch\orch.ps1'
$script:psExe = Join-Path $PSHOME 'powershell.exe'
$script:fakeDsh = Join-Path $script:baseRoot 'fake-dsh.js'
$script:fakeBin = Join-Path $script:baseRoot 'fake-bin'
$script:fakePathDsh = Join-Path $script:baseRoot '@deepseek-ai\dsh\lib\bin.js'
$script:fakeGuard = Join-Path $script:baseRoot 'guard'
$script:ownedPids = @()
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0

foreach ($p in @('Assets', 'ProjectSettings', 'Packages', 'scripts', 'tools', 'artifacts')) {
    $null = New-Item -ItemType Directory -Path (Join-Path $script:fakeGuard $p) -Force
}
$fakeScript = @'
const fs = require('fs');
const marker = process.env.FAKE_DSH_MARKER;
if (marker) { try { fs.writeFileSync(marker, '{{KIND}}'); } catch (e) { } }
let input = '';
process.stdin.setEncoding('utf8');
process.stdin.on('data', (c) => { input += c; });
process.stdin.on('end', () => {
    console.log(JSON.stringify({ type: 'session', sessionId: 'fake-claude-session' }));
    console.log(JSON.stringify({ type: 'final', text: 'fake dsh answer' }));
});
'@
[IO.File]::WriteAllText($script:fakeDsh, $fakeScript.Replace('{{KIND}}', 'env'), (New-Object Text.UTF8Encoding($false)))
# Safety net: if a caller forgets -DshEntry/ORCH_MAIL_DSH_ENTRY, dsh resolution must still
# find a fake on PATH, never the real bridge.
$null = [IO.Directory]::CreateDirectory(([IO.Path]::GetDirectoryName($script:fakePathDsh)))
$null = [IO.Directory]::CreateDirectory($script:fakeBin)
[IO.File]::WriteAllText($script:fakePathDsh, $fakeScript.Replace('{{KIND}}', 'path'), (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path $script:fakeBin 'dsh.cmd'), "@echo off`r`nexit /b 0`r`n", (New-Object Text.UTF8Encoding($false)))

$script:baseVars = @{
    ORCH_MAIL_DSH_ENTRY = $script:fakeDsh; ORCH_FLEET_DSH_ENTRY = $script:fakeDsh
    ORCH_REPO_ROOT = $script:baseRoot; ORCH_LIVE_REPO_ROOT = $script:fakeGuard
    ORCH_BRIDGE_ROOT = (Join-Path $script:baseRoot 'bridge')
    ORCH_WORKTREES_ROOT = (Join-Path $script:baseRoot 'worktrees')
    ORCH_JOBS_ROOT = (Join-Path $script:baseRoot 'jobs')
    ORCH_HANDOFF_ROOT = (Join-Path $script:baseRoot 'handoff')
    ORCH_USAGE_BRIDGE_ROOTS = (Join-Path $script:baseRoot 'usage-bridge')
    ORCH_FLEET_ROOT = (Join-Path $script:baseRoot 'fleet-default')
    ORCH_MANAGER_SEED_ROOT = (Join-Path $script:baseRoot 'manager-seed')
    ORCH_ROOT = ''; ORCH_AGENT_ADDRESS = ''
    PATH = ($script:fakeBin + ';' + $env:PATH)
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
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n") }
function Read-Json([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path)) -ErrorAction Stop) } catch { return $null }
}
function Get-Events([string] $State) {
    $path = Join-Path $State 'events.jsonl'
    if (-not [IO.File]::Exists($path)) { return @() }
    $list = @()
    foreach ($line in [IO.File]::ReadLines($path)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $list += (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { }
    }
    return @($list)
}
function Get-InboxFiles([string] $State, [string] $Address) {
    $dir = Join-Path $State ('mail\' + $Address + '\inbox')
    if (-not [IO.Directory]::Exists($dir)) { return @() }
    return @(Get-ChildItem -LiteralPath $dir -File -Filter '*.json' -ErrorAction SilentlyContinue)
}
function Stop-OwnTree([int] $RootId) {
    if (-not (Test-Path function:Stop-OrchTestTree)) { . (Join-Path $PSScriptRoot 'TestLabGuard.ps1') }
    $null = Stop-OrchTestTree $RootId
}
function Wait-PidGone([int] $ProcId) {
    for ($i = 0; $i -lt 50; $i++) {
        if ($null -eq (Get-Process -Id $ProcId -ErrorAction SilentlyContinue)) { return $true }
        Start-Sleep -Milliseconds 100
    }
    return $false
}
function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg ([string]$_) }) -join ' '
    $psi.WorkingDirectory = $script:baseRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $script:baseVars.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$script:baseVars[$k] }
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    try { $p.PriorityClass = [Diagnostics.ProcessPriorityClass]::AboveNormal } catch { }
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-OwnTree $p.Id }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
}
function Invoke-Orch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($script:orch) + $CliArgs + @('-StateRoot', $State)) $Vars
}
function Invoke-OldOrch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($script:oldOrch) + $CliArgs + @('-StateRoot', $State)) $Vars
}
function New-Case([string] $Name) {
    $dir = Join-Path $script:baseRoot $Name
    $state = Join-Path $dir 'state'
    $lab = Join-Path $dir 'lab'
    foreach ($p in @($dir, $state, $lab)) { $null = New-Item -ItemType Directory -Path $p -Force }
    return [pscustomobject]@{ Root = $dir; State = $state; Lab = $lab }
}
function Write-Roster([string] $State, [string] $Thread, [object[]] $Agents = @(), [object[]] $Claude = @()) {
    Write-Json (Join-Path $State 'agents\roster.json') ([ordered]@{
        version = 1; thread = $Thread; agents = @($Agents); claude = @($Claude)
    })
}
function New-Session([string] $State, [string] $Address, [string] $Lab, [string] $RunDir = '', [bool] $Finished = $true) {
    $session = [ordered]@{
        sessionId = 'sess-' + $Address; labRoot = $Lab; workDir = $Lab
        lastRunDir = $RunDir; lastExit = $null
    }
    if ($Finished) { $session.lastExit = 0 }
    Write-Json (Join-Path $State ('mail\' + $Address + '\session.json')) $session
}
function Set-Active([string] $State, [string] $Address, [int] $ProcId, [string] $RunDir) {
    $dir = Join-Path $State ('mail\' + $Address)
    if (-not [IO.Directory]::Exists($dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
    $record = [ordered]@{
        pid = $ProcId; runDir = $RunDir; utc = (Get-Date).ToUniversalTime().ToString('o'); resuming = $true
    }
    $created = Get-OrchMailProcessCreationIdentity -Root $State -ProcessId $ProcId
    if (-not [string]::IsNullOrWhiteSpace($created)) { $record.pidCreated = $created }
    Write-Json (Join-Path $dir 'active.json') $record
}
function Start-Sleeper {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:psExe
    $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -Command "Start-Sleep -Seconds 120"'
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    try { $p.PriorityClass = [Diagnostics.ProcessPriorityClass]::BelowNormal } catch { }
    $script:ownedPids += [int]$p.Id
    return [int]$p.Id
}
function New-Agent([string] $Address, [string] $Role, [string] $Lab) {
    return [ordered]@{ address = $Address; role = $Role; kind = 'agent'; lab = $Lab }
}
function New-Claude([string] $Address, [string] $Role) {
    return [ordered]@{ address = $Address; role = $Role; kind = 'claude'; lab = '' }
}
function New-RunDir([pscustomobject] $Case, [string] $Name, [int] $ProcId) {
    $dir = Join-Path $Case.Root ('runs\' + $Name + '-' + $ProcId)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
function New-PendingMail([string] $State, [string] $To, [string] $From, [string] $Text, [string] $Thread = 't1') {
    $id = 'msg-' + [guid]::NewGuid().ToString('N').Substring(0, 12)
    Write-Json (Join-Path $State ('mail\' + $To + '\inbox\' + $id + '.json')) ([ordered]@{
        id = $id; utc = (Get-Date).ToUniversalTime().ToString('o'); from = $From; to = $To
        text = $Text; urgent = $false; status = 'pending'; thread = $Thread; turn = 1; tokens = 1; senderKind = 'other'
    })
    return $id
}

function Test-StopFlag {
    Write-Host "`n[stop-flag]"
    $c = New-Case 'stop-flag'
    $agent = New-Agent 'coder-a' 'writes half the utility' $c.Lab
    Write-Roster $c.State 't1' @($agent) @()
    New-Session $c.State 'coder-a' $c.Lab
    $sleepPid = Start-Sleeper
    $runDir = New-RunDir $c 'live' $sleepPid
    Set-Active $c.State 'coder-a' $sleepPid $runDir
    $stop = Invoke-Orch $c.State @('agents', 'stop', '-Reason', 'test stop')
    $before = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'mail.delivered' }).Count
    $r = Invoke-Orch $c.State @('agents', 'tick')
    $after = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'mail.delivered' }).Count
    $text = $r.out + $r.err
    $flagPath = Join-Path $c.State 'agents\stop.flag'
    Check 'agents stop writes the stop flag' ($stop.exit -eq 0 -and [IO.File]::Exists($flagPath) -and
        ([IO.File]::ReadAllText($flagPath) -match 'test stop')) "exit=$($stop.exit) $($stop.err)"
    Check 'a tick with the flag stops the live run in one call' ($r.exit -eq 0 -and (Wait-PidGone $sleepPid) -and
        $text -match '(?i)stopped' -and $text -match 'resumes=0') "exit=$($r.exit) alive=$([bool](Get-Process -Id $sleepPid -ErrorAction SilentlyContinue)) out=$text"
    Check 'the stopped tick delivers no mail' ($after -eq $before) "delivered=$before->$after"
    $old = Invoke-OldOrch $c.State @('agents', 'tick')
    MustDetect 'old copy has no agents tick (exit 3)' ($old.exit -eq 3) "exit=$($old.exit) $($old.err)"
}

function Test-Hold {
    Write-Host "`n[bridge-launch-hold]"
    $c = New-Case 'hold'
    $agent = New-Agent 'coder-a' 'writes half the utility' $c.Lab
    Write-Roster $c.State 't1' @($agent) @()
    New-Session $c.State 'coder-a' $c.Lab
    $start = Invoke-Orch $c.State @('agents', 'start')
    $sleepPid = Start-Sleeper
    $runDir = New-RunDir $c 'held' $sleepPid
    Set-Active $c.State 'coder-a' $sleepPid $runDir
    $hold = Invoke-Orch $c.State @('hold', 'set', 'bridge-launch', '-Reason', 'test hold', '-Actor', 'user')
    $r = Invoke-Orch $c.State @('agents', 'tick')
    $text = $r.out + $r.err
    Check 'agents start clears the stop flag' ($start.exit -eq 0 -and -not [IO.File]::Exists((Join-Path $c.State 'agents\stop.flag'))) "exit=$($start.exit)"
    Check 'a tick under bridge-launch stops the live run' ($hold.exit -eq 0 -and $r.exit -eq 0 -and (Wait-PidGone $sleepPid) -and
        $text -match '(?i)stopped' -and $text -match 'resumes=0') "hold=$($hold.exit) tick=$($r.exit) out=$text $($hold.err)"
}

function Test-FleetGate {
    Write-Host "`n[fleet-stop-gate]"
    $c = New-Case 'fleet-stop'
    Write-Roster $c.State 't1' @((New-Agent 'area-a' 'queued work' $c.Lab)) @()
    Write-Text (Join-Path $c.State 'agents\stop.flag') 'test stop'
    $task = Join-Path $c.Root 'task.md'
    Write-Text $task "# fake task`r`n"
    Write-Json (Join-Path $c.State 'fleet\state.json') ([ordered]@{
        version = 1; nextId = 2
        jobs = @([ordered]@{
            id = 'job-0001'; area = 'area-a'; state = 'queued'; priority = 0
            taskFile = $task; kind = 'deepseek'; created = (Get-Date).ToUniversalTime().ToString('o')
            needs = @(); pid = 0; labRoot = $c.Lab; lastRefusedReason = ''; refusedUtc = ''
        })
    })
    $r = Invoke-Orch $c.State @('fleet', 'tick')
    $state = Read-Json (Join-Path $c.State 'fleet\state.json')
    $job = @($state.jobs)[0]
    $started = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'fleet.started' }).Count
    $refused = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'fleet.refused' -and [string]$_.reason -match 'agents stopped' }).Count
    Check 'fleet tick under the flag starts nothing' ($r.exit -eq 0 -and $r.out -match 'started=0') "exit=$($r.exit) out=$($r.out) $($r.err)"
    Check 'the queued job records a refusal naming agents stopped' ($null -ne $job -and [string]$job.lastRefusedReason -match 'agents stopped' -and $refused -ge 1) "reason=$([string]$job.lastRefusedReason) refused=$refused"
    Check 'no fleet.started event is written' ($started -eq 0) "started=$started"
}

function Test-ClaudeNotWoken {
    Write-Host "`n[claude-not-woken]"
    $c = New-Case 'claude-no-wake'
    $claude = New-Claude 'orch-chatbar' 'Claude chat, never auto-woken'
    Write-Roster $c.State 't1' @() @($claude)
    $claudeLab = Join-Path $c.Root 'claude-lab'
    $claudeRun = Join-Path $claudeLab 'last-run'
    $null = New-Item -ItemType Directory -Path $claudeRun -Force
    New-Session $c.State 'orch-chatbar' $claudeLab $claudeRun
    $null = New-PendingMail $c.State 'orch-chatbar' 'user' 'please look at this'
    $marker = Join-Path $c.Root 'dsh-marker.txt'
    $bridgeDir = Join-Path $claudeLab 'artifacts\agent-bridge'
    $beforeDirs = @(Get-ChildItem -LiteralPath $bridgeDir -Directory -ErrorAction SilentlyContinue).Count
    $r = Invoke-Orch $c.State @('agents', 'tick') @{ FAKE_DSH_MARKER = $marker }
    $afterDirs = @(Get-ChildItem -LiteralPath $bridgeDir -Directory -ErrorAction SilentlyContinue).Count
    $pending = @(Get-InboxFiles $c.State 'orch-chatbar').Count
    $delivered = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'mail.delivered' -and [string]$_.to -eq 'orch-chatbar' }).Count
    Check 'the Claude inbox still holds the pending message after the tick' ($pending -eq 1) "pending=$pending"
    Check 'agents tick never wakes the Claude session' ($r.exit -eq 0 -and $pending -eq 1 -and $afterDirs -eq $beforeDirs -and
        $delivered -eq 0 -and -not [IO.File]::Exists($marker)) "exit=$($r.exit) pending=$pending dirs=$beforeDirs->$afterDirs delivered=$delivered marker=$([bool](Test-Path $marker)) out=$($r.out)"
    # The old copy resumes without a Claude check. Its bridge only takes -LabRoot; use the
    # -Live form so the old hardcoded protected-root default is never touched.
    $oldCase = New-Case 'claude-old'
    Write-Roster $oldCase.State 't1' @() @($claude)
    # No labRoot: old Start-OrchMailBridge then uses -Live and never touches its hardcoded
    # protected-root default. WorkDir stays under this test-state case.
    Write-Json (Join-Path $oldCase.State 'mail\orch-chatbar\session.json') ([ordered]@{
        sessionId = 'sess-orch-chatbar'; labRoot = ''; workDir = $oldCase.Lab
        lastRunDir = ''; lastExit = $null
    })
    $oldMarker = Join-Path $oldCase.Root 'dsh-marker.txt'
    $old = $null; $oldPending = 1; $oldDelivered = 0; $oldKind = ''
    for ($i = 0; $i -lt 3; $i++) {
        if ([IO.File]::Exists($oldMarker)) { [IO.File]::Delete($oldMarker) }
        $null = New-PendingMail $oldCase.State 'orch-chatbar' 'user' 'please look at this'
        $old = Invoke-OldOrch $oldCase.State @('msg', 'deliver', '-To', 'orch-chatbar') @{ FAKE_DSH_MARKER = $oldMarker }
        $oldPending = @(Get-InboxFiles $oldCase.State 'orch-chatbar').Count
        $oldDelivered = @(Get-Events $oldCase.State | Where-Object { [string]$_.cmd -eq 'mail.delivered' -and [string]$_.to -eq 'orch-chatbar' }).Count
        if ([IO.File]::Exists($oldMarker)) { $oldKind = ([IO.File]::ReadAllText($oldMarker)).Trim() }
        if ($oldKind -eq 'env' -and $oldPending -eq 0 -and $oldDelivered -ge 1) { break }
    }
    MustDetect 'old copy resumes the Claude session and marks the message delivered' ($null -ne $old -and
        $old.exit -eq 0 -and $oldKind -eq 'env' -and $oldPending -eq 0 -and $oldDelivered -ge 1) "exit=$($old.exit) marker=$oldKind pending=$oldPending delivered=$oldDelivered $($old.err)"
}

function Test-ClaudeActorResumesAgent {
    Write-Host "`n[claude-actor-resumes-agent]"
    $c = New-Case 'claude-actor'
    $agent = New-Agent 'coder-a' 'writes half the utility' $c.Lab
    $claude = New-Claude 'orch-chatbar' 'Claude chat, never auto-woken'
    Write-Roster $c.State 't1' @($agent) @($claude)
    New-Session $c.State 'coder-a' $c.Lab
    $marker = Join-Path $c.Root 'dsh-marker.txt'
    $send = $null; $r = $null; $delivered = 0; $pending = 1; $deliveredFiles = 0; $kind = ''
    # The bridge's stdout read has a 5 s cap inside Start-OrchMailBridge; on a heavily
    # loaded lab that cap can expire after a good run. Retry with a fresh message.
    for ($i = 0; $i -lt 3; $i++) {
        if ([IO.File]::Exists($marker)) { [IO.File]::Delete($marker) }
        $send = Invoke-Orch $c.State @('msg', 'send', 'coder-a', '--thread', 't1', '-Words', 'please fix the slug', '-Actor', 'orch-chatbar')
        $r = Invoke-Orch $c.State @('agents', 'tick') @{ FAKE_DSH_MARKER = $marker }
        $delivered = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'mail.delivered' -and [string]$_.to -eq 'coder-a' }).Count
        $pending = @(Get-InboxFiles $c.State 'coder-a').Count
        $deliveredFiles = @(Get-ChildItem -LiteralPath (Join-Path $c.State 'mail\coder-a\delivered') -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
        if ([IO.File]::Exists($marker)) { $kind = ([IO.File]::ReadAllText($marker)).Trim() }
        if ($null -ne $send -and $send.exit -eq 0 -and $delivered -ge 1 -and $pending -eq 0 -and
            $deliveredFiles -ge 1 -and $kind -eq 'env') { break }
    }
    Check 'a Claude-actor message is delivered to the agent on the next tick' ($null -ne $send -and $send.exit -eq 0 -and
        $null -ne $r -and $r.exit -eq 0 -and $delivered -ge 1 -and $pending -eq 0 -and $deliveredFiles -ge 1) "send=$($send.exit) tick=$($r.exit) delivered=$delivered pending=$pending files=$deliveredFiles out=$($r.out) $($r.err)"
    Check 'the agent resume used the ORCH_MAIL_DSH_ENTRY fake' ($kind -eq 'env') "marker=$kind"
    Check 'the tick reports the agent resume' ($r.out -match 'resumes=1') "out=$($r.out)"
}

function Test-Header {
    Write-Host "`n[worker-header]"
    $c = New-Case 'header'
    $agent = New-Agent 'coder-a' 'writes half the utility' $c.Lab
    $claude = New-Claude 'orch-chatbar' 'Claude chat, never auto-woken'
    Write-Roster $c.State 't-header' @($agent) @($claude)
    $task = Join-Path $c.Root 'task.md'
    Write-Text $task "# task`r`nDo the work.`r`n"
    $header = ''
    try {
        . (Join-Path $labRoot 'scripts\orch\OrchFleetStart.ps1')
        $header = [string](Get-OrchFleetWorkerHeader -Root $c.State -Area 'coder-a' -Lab $c.Lab -TaskFile $task)
    } catch { Check 'header loads' $false $_.Exception.Message }
    $other = ''
    try { $other = [string](Get-OrchFleetWorkerHeader -Root $c.State -Area 'area-z' -Lab $c.Lab -TaskFile $task) } catch { }
    Check 'a roster area header carries the address book and send rule' ($header.Contains('# Agent address book') -and
        $header.Contains('coder-a') -and $header.Contains('orch msg send') -and $header.Contains('--thread') -and
        $header.Contains('t-header')) "header=$header"
    Check 'a non-roster area header has no address book' (-not $other.Contains('# Agent address book')) "other=$other"
}

function Test-PathRedirects {
    Write-Host "`n[path-redirects]"
    . (Join-Path $labRoot 'scripts\orch\OrchLabPaths.ps1')
    $c = New-Case 'paths'
    $redirect = Join-Path $c.Root 'redirect'
    $roots = [ordered]@{
        ORCH_REPO_ROOT = (Join-Path $redirect 'repo')
        ORCH_BRIDGE_ROOT = (Join-Path $redirect 'bridge')
        ORCH_WORKTREES_ROOT = (Join-Path $redirect 'worktrees')
        ORCH_JOBS_ROOT = (Join-Path $redirect 'jobs')
        ORCH_HANDOFF_ROOT = (Join-Path $redirect 'handoff')
        ORCH_USAGE_BRIDGE_ROOTS = ((Join-Path $redirect 'u1') + ';' + (Join-Path $redirect 'u2'))
    }
    $saved = @{}
    try {
        foreach ($k in $roots.Keys) {
            $saved[$k] = [Environment]::GetEnvironmentVariable($k, 'Process')
            [Environment]::SetEnvironmentVariable($k, [string]$roots[$k], 'Process')
        }
        $norm = { param([string] $p) return [IO.Path]::GetFullPath($p).TrimEnd('\') }
        Check 'live repo root follows ORCH_REPO_ROOT' ((Get-OrchLiveRepoRoot) -eq (& $norm $roots.ORCH_REPO_ROOT)) (Get-OrchLiveRepoRoot)
        Check 'bridge root follows ORCH_BRIDGE_ROOT' ((Get-OrchBridgeRootPath) -eq (& $norm $roots.ORCH_BRIDGE_ROOT)) (Get-OrchBridgeRootPath)
        Check 'worktrees root follows ORCH_WORKTREES_ROOT' ((Get-OrchWorktreesRootPath) -eq (& $norm $roots.ORCH_WORKTREES_ROOT)) (Get-OrchWorktreesRootPath)
        Check 'jobs root follows ORCH_JOBS_ROOT' ((Get-OrchJobsRootPath) -eq (& $norm $roots.ORCH_JOBS_ROOT)) (Get-OrchJobsRootPath)
        Check 'handoff root follows ORCH_HANDOFF_ROOT' ((Get-OrchHandoffRootPath) -eq (& $norm $roots.ORCH_HANDOFF_ROOT)) (Get-OrchHandoffRootPath)
        $usage = @(Get-OrchUsageBridgeRootsOverride)
        Check 'usage bridge roots follow ORCH_USAGE_BRIDGE_ROOTS' ($usage.Count -eq 2 -and $usage[0] -eq (& $norm (Join-Path $redirect 'u1')) -and
            $usage[1] -eq (& $norm (Join-Path $redirect 'u2'))) ($usage -join ',')
    } finally {
        foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k], 'Process') }
    }
    $savedBridge = $env:ORCH_BRIDGE_ROOT
    try {
        $env:ORCH_BRIDGE_ROOT = $null
        $expected = Join-Path $c.State 'bridge'
        Check 'a test-state root gets its own bridge folder' ((Get-OrchBridgeRootPath $c.State) -eq $expected) (Get-OrchBridgeRootPath $c.State)
    } finally { $env:ORCH_BRIDGE_ROOT = $savedBridge }
}

$tests = [ordered]@{
    'stop-flag' = 'Test-StopFlag'
    'hold' = 'Test-Hold'
    'fleet-gate' = 'Test-FleetGate'
    'claude-not-woken' = 'Test-ClaudeNotWoken'
    'claude-actor-resumes-agent' = 'Test-ClaudeActorResumesAgent'
    'header' = 'Test-Header'
    'path-redirects' = 'Test-PathRedirects'
}
foreach ($name in $tests.Keys) {
    try { & $tests[$name] } catch { Check "$name completed without an exception" $false $_.Exception.Message }
}
foreach ($p in @($script:ownedPids | Sort-Object -Unique)) {
    if ($null -ne (Get-Process -Id $p -ErrorAction SilentlyContinue)) { Stop-OwnTree $p }
}
Write-Host "`nagent-fleet: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
if ($script:failures -gt 0) { exit 1 }
exit 0
