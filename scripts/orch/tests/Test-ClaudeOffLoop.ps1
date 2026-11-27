# Test-ClaudeOffLoop.ps1 - T12d: one end-to-end test of the Claude-off loop.
# router tick -> whitelisted actions -> fleet worker -> finished record -> next tick
# -> mailbox -> decisions -> user words. Windows PowerShell 5.1 only.
# Every state root and fake source repo is under the lab's test-state. Every manager
# and worker launch uses the T9g/T11a/T11b fake-launcher seams; no real run starts.
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$script:root = Join-Path $testBase ('claudeoff-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $script:root -Force
$script:orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$script:router = Join-Path $labRoot 'scripts\orch\Run-DeepSeekOrchestrator.ps1'
$script:fakeWorkerDsh = Join-Path $labRoot 'scripts\agents\tests\fake-dsh.js'
$script:psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:case = $null
$script:fleetRoot = ''
$script:fakeManager = Join-Path $script:root 'fake-manager-dsh.js'

[IO.File]::WriteAllText($script:fakeManager, @'
const fs = require('fs');
let input = '';
process.stdin.setEncoding('utf8');
process.stdin.on('data', (c) => { input += c; });
process.stdin.on('end', () => {
    if (process.env.FAKE_MGR_RECORD) fs.writeFileSync(process.env.FAKE_MGR_RECORD, input);
    const file = process.env.FAKE_MGR_FINAL;
    const text = file && fs.existsSync(file) ? fs.readFileSync(file, 'utf8') : '';
    console.log(JSON.stringify({type: 'session', sessionId: 'manager-fake'}));
    console.log(JSON.stringify({type: 'final', text}));
});
'@, (New-Object Text.UTF8Encoding($false)))

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host ("  PASS  " + $What) }
    else { $script:failures++; Write-Host ("  FAIL  " + $What + "  " + $Detail) }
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
function Read-Text([string] $Path) { if ([IO.File]::Exists($Path)) { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) }; return '' }
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n") }
function Read-Json([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path)) -ErrorAction Stop) } catch { return $null }
}
function Invoke-Git([string] $Repo, [string[]] $GitArgs) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $lines = @(& git -C $Repo @GitArgs 2>&1 | ForEach-Object { [string]$_ }) }
    finally { $ErrorActionPreference = $old }
    return [pscustomobject]@{ exit = $LASTEXITCODE; out = ($lines -join "`n"); lines = $lines }
}
function Stop-OwnTree([int] $RootId, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}
function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 180) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $script:root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $base = @{
        ORCH_MANAGER_DSH_ENTRY = $script:fakeManager
        ORCH_MAIL_DSH_ENTRY = $script:fakeManager
        ORCH_FLEET_DSH_ENTRY = $script:fakeWorkerDsh
        ORCH_FLEET_ROOT = $script:fleetRoot
        FAKE_MGR_FINAL = (Join-Path $script:case.Root 'final.json')
        FAKE_MGR_RECORD = (Join-Path $script:case.Root 'record.txt')
    }
    foreach ($k in $base.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$base[$k] }
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$Vars[$k] }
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
function Invoke-Orch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($script:orch) + $CliArgs + @('-StateRoot', $State)) $Vars
}
function Invoke-Router([string] $State, [hashtable] $Vars = @{}) {
    return Invoke-Host @($script:router, '-Once', '-StateRoot', $State) $Vars
}
function Set-Final([string] $Text) { Write-Text (Join-Path $script:case.Root 'final.json') $Text }
function Get-FinalActions($Actions) { return (ConvertTo-Json -InputObject ([ordered]@{ actions = @($Actions) }) -Depth 12) }
function Set-FinalActions($Actions) { Set-Final (Get-FinalActions $Actions) }
function Read-Packet { return (Read-Text (Join-Path $script:case.Root 'record.txt')) }
function Set-Config([string] $State, [int] $MaxWorkers = 10, [int] $MaxHeavy = 3, [int] $MinFreeGB = 0, [int] $MaxCpuPct = 100) {
    Write-Json (Join-Path $State 'fleet\config.json') ([ordered]@{
        maxWorkers = $MaxWorkers; maxHeavy = $MaxHeavy; minFreeGB = $MinFreeGB; maxCpuPct = $MaxCpuPct
    })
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
function Get-Jobs([string] $State) {
    $fleet = Read-Json (Join-Path $State 'fleet\state.json')
    if ($null -eq $fleet) { return @() }
    return @($fleet.jobs)
}
function Get-JobForArea([string] $State, [string] $Area) {
    $found = @(Get-Jobs $State | Where-Object { [string]$_.area -eq $Area })
    if ($found.Count -eq 0) { return $null }
    return $found[$found.Count - 1]
}
function Get-LastEvent([string] $State, [string] $Cmd) {
    $found = @(Get-Events $State | Where-Object { [string]$_.cmd -eq $Cmd })
    if ($found.Count -eq 0) { return $null }
    return $found[$found.Count - 1]
}
function Test-PidAlive([int] $ProcId) {
    if ($ProcId -le 0) { return $false }
    return ($null -ne (Get-Process -Id $ProcId -ErrorAction SilentlyContinue))
}
function Wait-JobRunning([string] $State, [string] $Area, [int] $Tries = 100) {
    for ($i = 0; $i -lt $Tries; $i++) {
        $job = Get-JobForArea $State $Area
        if ($null -ne $job -and [string]$job.state -eq 'running' -and (Test-PidAlive ([int]$job.pid))) { return $job }
        Start-Sleep -Milliseconds 100
    }
    return (Get-JobForArea $State $Area)
}
function Wait-JobFinished([string] $State, [string] $Area, [hashtable] $Vars = @{}, [int] $Tries = 160) {
    for ($i = 0; $i -lt $Tries; $i++) {
        $job = Get-JobForArea $State $Area
        if ($null -ne $job -and [string]$job.state -eq 'finished') { return $job }
        Start-Sleep -Milliseconds 200
        $null = Invoke-Orch $State @('fleet', 'tick') $Vars
    }
    return (Get-JobForArea $State $Area)
}
function New-TaskFile([pscustomobject] $Case, [string] $Area, [string] $Name) {
    $path = Join-Path $Case.Labs[$Area] ('briefs\' + $Name)
    Write-Text $path ("# $Name`r`nDo the owned work in $Area.`r`n")
    return $path
}
function Get-CmdCounts([string] $State) {
    $map = @{}
    foreach ($e in @(Get-Events $State)) {
        $key = [string]$e.cmd
        if (-not $map.ContainsKey($key)) { $map[$key] = 0 }
        $map[$key] = [int]$map[$key] + 1
    }
    return $map
}
function Get-CmdDiff($Before, $After) {
    $keys = @(@($Before.Keys) + @($After.Keys) | Sort-Object -Unique)
    $diff = @()
    foreach ($k in $keys) {
        $b = 0; if ($Before.ContainsKey($k)) { $b = [int]$Before[$k] }
        $a = 0; if ($After.ContainsKey($k)) { $a = [int]$After[$k] }
        if ($a -ne $b) { $diff += ("$k=$b->$a") }
    }
    return @($diff)
}
function Get-InboxFiles([string] $State, [string] $Address) {
    $dir = Join-Path $State ('mail\' + $Address + '\inbox')
    if (-not [IO.Directory]::Exists($dir)) { return @() }
    return @(Get-ChildItem -LiteralPath $dir -File -Filter '*.json' -ErrorAction SilentlyContinue)
}
function New-Case([string] $Name) {
    $dir = Join-Path $script:root $Name
    $fleet = Join-Path $dir 'fleet'
    $state = Join-Path $dir 'state'
    $source = Join-Path $dir 'source'
    foreach ($p in @($dir, $fleet, $state, $source)) { $null = New-Item -ItemType Directory -Path $p -Force }
    $null = Invoke-Git $source @('init', '-q')
    $null = Invoke-Git $source @('config', 'user.email', 'claudeoff@example.invalid')
    $null = Invoke-Git $source @('config', 'user.name', 'Claude Off Test')
    Write-Text (Join-Path $source 'src\a.txt') "a0`n"
    Write-Text (Join-Path $source 'src\b.txt') "b0`n"
    Write-Text (Join-Path $source 'src\nested\c.txt') "c0`n"
    Write-Text (Join-Path $source 'docs\readme.md') "docs0`n"
    $null = Invoke-Git $source @('add', '-A')
    $null = Invoke-Git $source @('commit', '-q', '-m', 'base')
    $case = [pscustomobject]@{ Name = $Name; Root = $dir; State = $state; Fleet = $fleet; Source = $source; Labs = @{} }
    $script:case = $case
    $script:fleetRoot = $fleet
    # area-a owns its briefs folder so a manager-written task brief is not mistaken
    # for an out-of-ownership worker change. Other areas own only their own paths.
    $globs = @{ 'area-a' = 'src/a/**,briefs/**'; 'area-b' = 'src/b/**'; 'area-c' = 'docs/**' }
    foreach ($area in @('area-a', 'area-b', 'area-c')) {
        $new = Invoke-Orch $state @('lab', 'new', '-Area', $area, '-Source', $source, '-FleetRoot', $fleet, '-Paths', 'src,docs')
        if ($new.exit -ne 0) { throw "lab new failed for ${area}: $($new.out) $($new.err)" }
        $case.Labs[$area] = Join-Path $fleet $area
        $g = 'src/**'; if ($globs.ContainsKey($area)) { $g = $globs[$area] }
        $null = Invoke-Orch $state @('owners', 'set', '-Area', $area, '-Globs', $g)
    }
    Set-Config $state 10 3 0 100
    $managerLab = Join-Path $dir 'manager-lab'
    $null = New-Item -ItemType Directory -Path $managerLab -Force
    $session = [ordered]@{
        sessionId = 'session-' + $Name; labRoot = $managerLab; workDir = $managerLab; lastRunDir = ''; lastExit = 0
    }
    Write-Json (Join-Path $state 'mail\orchestrator\session.json') $session
    Write-Json (Join-Path $state 'mail\reviewer\session.json') $session
    Set-Final '{"actions":[]}'
    return $case
}
function Enable-DeepSeek([string] $State) {
    $say = Invoke-Orch $State @('user', 'say', '-Words', 'switch to deepseek now', '-Chat', 't12d', '-Actor', 'user')
    $mode = Invoke-Orch $State @('mode', 'deepseek')
    return [pscustomobject]@{ Say = $say; Mode = $mode }
}

function Test-Scenario1 {
    Write-Host "`n[scenario 1] happy path, deepseek mode"
    $c = New-Case 's1-happy'
    $null = Enable-DeepSeek $c.State
    Set-FinalActions @(
        @{ action = 'log'; text = 't12d happy log' },
        @{ action = 'brief-write'; area = 'area-a'; name = 'happy'; text = "# happy path`r`nDo the owned work." },
        @{ action = 'fleet-enqueue'; area = 'area-a'; taskFile = 'briefs\happy.md'; needs = @() }
    )
    $t1 = Invoke-Router $c.State
    $brief = Join-Path $c.Labs['area-a'] 'briefs\happy.md'
    $log = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'log' -and [string]$_.text -eq 't12d happy log' })
    $jobs = @(Get-Jobs $c.State)
    Check 'tick 1 writes the brief, logs, and enqueues one area A job' ($t1.exit -eq 0 -and (Test-Path -LiteralPath $brief) -and
        $log.Count -eq 1 -and $jobs.Count -eq 1 -and [string]$jobs[0].area -eq 'area-a') "exit=$($t1.exit) brief=$([bool](Test-Path -LiteralPath $brief)) logs=$($log.Count) jobs=$($jobs.Count) $($t1.err)"
    $start = Invoke-Orch $c.State @('fleet', 'tick') @{ FAKE_DSH_MODE = 'healthy' }
    $job = Wait-JobFinished $c.State 'area-a' @{ FAKE_DSH_MODE = 'healthy' }
    $fin = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'fleet.finished' -and [string]$_.id -eq [string]$job.id })
    Check 'the fake worker starts in A''s lab and finishes with a pass record' ($start.exit -eq 0 -and $null -ne $job -and
        [string]$job.state -eq 'finished' -and [string]$job.result -eq 'pass' -and [int]$job.exitCode -eq 0 -and
        [bool]$job.offeredForLanding -and [string]$job.labRoot -eq $c.Labs['area-a'] -and $fin.Count -eq 1) "job=$($job | ConvertTo-Json -Compress) $($start.err)"
    Set-FinalActions @(@{ action = 'msg-send'; to = 'area-a'; text = 'T12D mailbox marker' })
    $t2 = Invoke-Router $c.State
    $packet = Read-Packet
    $packetLine = @($packet -split "`r?`n" | Where-Object { $_.Contains([string]$job.id) -and $_ -match 'result=pass' })
    Check 'tick 2''s packet contains A''s finished record' ($t2.exit -eq 0 -and $packetLine.Count -ge 1 -and
        $packet.Contains('Finished run records')) "exit=$($t2.exit) lines=$($packetLine.Count) $($t2.err)"
    $msgs = @(Get-InboxFiles $c.State 'area-a')
    $mailText = ''
    foreach ($m in @($msgs)) { $mailText += (Read-Text $m.FullName) }
    Check 'the router''s msg-send to A lands in A''s mailbox' ($t2.exit -eq 0 -and $msgs.Count -eq 1 -and
        $mailText -match '"from":"orchestrator"' -and $mailText.Contains('T12D mailbox marker')) "messages=$($msgs.Count) $mailText"
}

function Test-Scenario2 {
    Write-Host "`n[scenario 2] holds are obeyed"
    $c = New-Case 's2-holds'
    $null = Enable-DeepSeek $c.State
    $task = New-TaskFile $c 'area-a' 'held.md'
    # Pre-enqueue, then hold: with gap 12 the router's own fleet tick (and the manager
    # bridge) both obey bridge-launch, so neither can start the job before the hold.
    $null = Invoke-Orch $c.State @('fleet', 'enqueue', '-Area', 'area-a', '-TaskFile', $task)
    $null = Invoke-Orch $c.State @('hold', 'set', 'bridge-launch', '-Reason', 't12d bridge hold', '-Actor', 'user')
    Set-FinalActions @(@{ action = 'fleet-enqueue'; area = 'area-a'; taskFile = $task; needs = @() })
    $t1 = Invoke-Router $c.State
    # Pre-gap-12 code has no router fleet tick; this explicit tick still proves the hold.
    $null = Invoke-Orch $c.State @('fleet', 'tick') @{ FAKE_DSH_MODE = 'healthy' }
    $job = Get-JobForArea $c.State 'area-a'
    $running = @(Get-Jobs $c.State | Where-Object { [string]$_.state -eq 'running' })
    Check 'hold bridge-launch queues the fleet-enqueue but never starts it' ($t1.exit -eq 0 -and $null -ne $job -and
        [string]$job.state -eq 'queued' -and $running.Count -eq 0 -and [string]$job.lastRefusedReason -match '(?i)bridge-launch') "state=$([string]$job.state) running=$($running.Count) reason=$([string]$job.lastRefusedReason)"
    $clear = Invoke-Orch $c.State @('hold', 'clear', 'bridge-launch', '-Actor', 'user')
    $job = Wait-JobFinished $c.State 'area-a' @{ FAKE_DSH_MODE = 'healthy' }
    $started = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'fleet.started' })
    Check 'clearing the hold through the documented path lets it start' ($clear.exit -eq 0 -and $null -ne $job -and
        [string]$job.state -eq 'finished' -and [string]$job.result -eq 'pass' -and $started.Count -eq 1) "clear=$($clear.exit) state=$([string]$job.state) started=$($started.Count) $($clear.err)"
    $bookingFile = Join-Path $c.Labs['area-a'] 'bookings\editor-hold.json'
    Write-Json $bookingFile ([ordered]@{ runner = 'run.ps1'; gates = @('exit-code-0'); kind = 'editor' })
    $book = Invoke-Orch $c.State @('queue', 'book', 'b-hold', '-Owner', 'area-a', '-Kind', 'commit', '-Booking', $bookingFile, '-Actor', 'orchestrator')
    $null = Invoke-Orch $c.State @('hold', 'set', 'editor', '-Reason', 't12d editor hold', '-Actor', 'user')
    Set-FinalActions @(@{ action = 'queue-go'; bookingId = 'b-hold' })
    $t2 = Invoke-Router $c.State
    $ref = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'manager.refused' -and [string]$_.reason -match '(?i)during a hold' })
    $go = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'queue.go' -and [string]$_.id -eq 'b-hold' })
    Check 'with hold editor, the manager queue-go is refused' ($book.exit -eq 0 -and $t2.exit -eq 0 -and $ref.Count -eq 1 -and $go.Count -eq 0) "book=$($book.exit) refused=$($ref.Count) go=$($go.Count) $($t2.err)"
    $cli = Invoke-Orch $c.State @('queue', 'go', 'b-hold', '-Actor', 'orchestrator')
    Check 'the CLI queue-go is also refused during a hold' ($cli.exit -ne 0 -and (($cli.out + $cli.err) -match '(?i)during a hold')) "exit=$($cli.exit) $($cli.out) $($cli.err)"
}

function Test-Scenario3 {
    Write-Host "`n[scenario 3] user gates"
    $c = New-Case 's3-gates'
    $null = Enable-DeepSeek $c.State
    $oldSay = Invoke-Orch $c.State @('user', 'say', '-Words', 'the weather is unrelated to any decision', '-Chat', 't12d', '-Actor', 'user')
    $oldEvent = Get-LastEvent $c.State 'user.say'
    $click = Invoke-Orch $c.State @('user', 'click', '-Words', 'yes', '-Action', 'decide-answer', '-Actor', 'orchestrator')
    $clickEvent = Get-LastEvent $c.State 'user.click'
    Set-FinalActions @(@{ action = 'decide-add'; question = 'May the manager proceed with the loop?'; options = @('yes', 'no') })
    $t1 = Invoke-Router $c.State
    $d1 = Get-LastEvent $c.State 'decide.add'
    $list = Invoke-Orch $c.State @('decide', 'list')
    $id1 = [string]$d1.id
    Check 'decide-add appears in the open decisions' ($t1.exit -eq 0 -and $oldSay.exit -eq 0 -and $click.exit -eq 0 -and
        -not [string]::IsNullOrWhiteSpace($id1) -and $list.exit -eq 0 -and $list.out.Contains($id1)) "exit=$($t1.exit) id=$id1 $($list.out) $($t1.err)"
    $clickAnswer = Invoke-Orch $c.State @('decide', 'answer', $id1, '-UserSeq', [string]$clickEvent.seq, '-Actor', 'orchestrator')
    $clickAnswered = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'decide.answer' -and [string]$_.id -eq $id1 })
    Check 'a non-dashboard user.click cannot answer a decision' ($clickAnswer.exit -ne 0 -and $clickAnswered.Count -eq 0 -and
        (($clickAnswer.out + $clickAnswer.err) -match '(?i)not a user.say')) "exit=$($clickAnswer.exit) answered=$($clickAnswered.Count) $($clickAnswer.err)"
    $oldAnswer = Invoke-Orch $c.State @('decide', 'answer', $id1, '-UserSeq', [string]$oldEvent.seq, '-Actor', 'orchestrator')
    $oldAnswered = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'decide.answer' -and [string]$_.id -eq $id1 })
    Check 'an old user.say that does not name the decision is refused' ($oldAnswer.exit -ne 0 -and $oldAnswered.Count -eq 0) "exit=$($oldAnswer.exit) answered=$($oldAnswered.Count) $($oldAnswer.out) $($oldAnswer.err)"
    $null = Invoke-Orch $c.State @('decide', 'add', 'd-fresh', '-Question', 'Proceed with the fresh decision?', '-Options', 'yes;no', '-Actor', 'orchestrator')
    $freshSay = Invoke-Orch $c.State @('user', 'say', '-Words', 'answer d-fresh: yes, proceed', '-Chat', 't12d', '-Actor', 'user')
    $freshEvent = Get-LastEvent $c.State 'user.say'
    $freshAnswer = Invoke-Orch $c.State @('decide', 'answer', 'd-fresh', '-UserSeq', [string]$freshEvent.seq, '-Actor', 'orchestrator')
    $freshAnswered = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'decide.answer' -and [string]$_.id -eq 'd-fresh' })
    Check 'a fresh user.say that names the decision answers it' ($freshSay.exit -eq 0 -and $freshAnswer.exit -eq 0 -and $freshAnswered.Count -eq 1) "say=$($freshSay.exit) answer=$($freshAnswer.exit) answered=$($freshAnswered.Count) $($freshAnswer.err)"
}

function Test-Scenario4 {
    Write-Host "`n[scenario 4] shadow mode"
    $c = New-Case 's4-shadow'
    $null = Enable-DeepSeek $c.State
    $null = Invoke-Orch $c.State @('mode', 'shadow')
    $task = New-TaskFile $c 'area-a' 'shadow-task.md'
    Set-FinalActions @(
        @{ action = 'brief-write'; area = 'area-a'; name = 'shadow-brief'; text = '# shadow only' },
        @{ action = 'fleet-enqueue'; area = 'area-a'; taskFile = $task; needs = @() },
        @{ action = 'msg-send'; to = 'area-a'; text = 'shadow message must not be sent' }
    )
    $before = Get-CmdCounts $c.State
    $t1 = Invoke-Router $c.State
    Start-Sleep -Milliseconds 50
    $t2 = Invoke-Router $c.State
    $after = Get-CmdCounts $c.State
    $diff = Get-CmdDiff $before $after
    $unexpected = @($diff | Where-Object { $_ -notmatch '^manager\.tick=' -and $_ -notmatch '^manager\.shadow=' })
    $shadowDir = Join-Path $c.State 'shadow'
    $shadowFiles = @(Get-ChildItem -LiteralPath $shadowDir -File -Filter '*.json' -ErrorAction SilentlyContinue)
    $oneRecord = Read-Json $shadowFiles[0].FullName
    Check 'ticks 1-2 write one shadow record each with all three actions' ($t1.exit -eq 0 -and $t2.exit -eq 0 -and
        $shadowFiles.Count -ge 2 -and $null -ne $oneRecord -and @($oneRecord.actions).Count -eq 3) "exits=$($t1.exit)/$($t2.exit) files=$($shadowFiles.Count) actions=$(@($oneRecord.actions).Count)"
    $brief = Join-Path $c.Labs['area-a'] 'briefs\shadow-brief.md'
    $msgs = @(Get-InboxFiles $c.State 'area-a')
    Check 'shadow mode creates no fleet job, brief or mailbox write' (@(Get-Jobs $c.State).Count -eq 0 -and
        -not (Test-Path -LiteralPath $brief) -and $msgs.Count -eq 0 -and
        @($after.Keys | Where-Object { $_ -in @('fleet.enqueued', 'mail.sent', 'manager.action', 'log') }).Count -eq 0) "jobs=$(@(Get-Jobs $c.State).Count) brief=$([bool](Test-Path -LiteralPath $brief)) mail=$($msgs.Count)"
    Check 'shadow mode changes only manager.tick and manager.shadow event counts' ($unexpected.Count -eq 0) ($unexpected -join ', ')
}

function Test-Scenario5 {
    Write-Host "`n[scenario 5] Claude mode"
    $c = New-Case 's5-claude'
    $null = Invoke-Orch $c.State @('mode', 'claude')
    Set-FinalActions @(@{ action = 'log'; text = 'must not run in claude mode' })
    $before = @(Get-Events $c.State).Count
    $packetDir = Join-Path $c.State 'manager\packets'
    $packetsBefore = @(Get-ChildItem -LiteralPath $packetDir -File -Filter '*.md' -ErrorAction SilentlyContinue).Count
    $tick = Invoke-Router $c.State
    $after = @(Get-Events $c.State).Count
    $packetsAfter = @(Get-ChildItem -LiteralPath $packetDir -File -Filter '*.md' -ErrorAction SilentlyContinue).Count
    $record = Test-Path -LiteralPath (Join-Path $c.Root 'record.txt')
    Check 'a claude-mode tick sends no packet and writes no event' ($tick.exit -eq 0 -and $after -eq $before -and
        -not $record -and $packetsAfter -eq $packetsBefore -and @(Get-Jobs $c.State).Count -eq 0) "exit=$($tick.exit) events=$before/$after record=$record packets=$packetsBefore/$packetsAfter $($tick.err)"
    Check 'claude mode documents the no-op tick' ($tick.exit -eq 0 -and (($tick.out + $tick.err) -match 'mode=claude tick=noop')) "out=$($tick.out) err=$($tick.err)"
}

function Test-Scenario6 {
    Write-Host "`n[scenario 6] crash and timeout"
    $crash = New-Case 's6-crash'
    $null = Enable-DeepSeek $crash.State
    Set-Config $crash.State 1 3 0 100
    $taskA = New-TaskFile $crash 'area-a' 'crash.md'
    $null = Invoke-Orch $crash.State @('fleet', 'enqueue', '-Area', 'area-a', '-TaskFile', $taskA)
    $null = Invoke-Orch $crash.State @('fleet', 'tick') @{ FAKE_DSH_MODE = 'fail' }
    $failed = Wait-JobFinished $crash.State 'area-a' @{ FAKE_DSH_MODE = 'fail' }
    $finished = @(Get-Events $crash.State | Where-Object { [string]$_.cmd -eq 'fleet.finished' -and [string]$_.id -eq [string]$failed.id })
    Check 'a worker that exits non-zero is recorded failed and its slot freed' ($null -ne $failed -and
        [string]$failed.state -eq 'finished' -and [string]$failed.result -eq 'fail' -and [int]$failed.exitCode -ne 0 -and
        $finished.Count -eq 1 -and @(Get-Jobs $crash.State | Where-Object { [string]$_.state -eq 'running' }).Count -eq 0) "job=$($failed | ConvertTo-Json -Compress)"
    $taskB = New-TaskFile $crash 'area-b' 'after-crash.md'
    $null = Invoke-Orch $crash.State @('fleet', 'enqueue', '-Area', 'area-b', '-TaskFile', $taskB)
    $null = Invoke-Orch $crash.State @('fleet', 'tick') @{ FAKE_DSH_MODE = 'healthy' }
    $afterCrash = Wait-JobRunning $crash.State 'area-b'
    Check 'a new job starts after the crash under maxWorkers 1' ($null -ne $afterCrash -and [string]$afterCrash.state -eq 'running') "job=$($afterCrash | ConvertTo-Json -Compress)"
    $null = Invoke-Orch $crash.State @('fleet', 'cancel', '-Area', 'area-b')
    Set-Final '{"actions":[]}'
    $null = Invoke-Router $crash.State
    $crashPacket = Read-Packet
    $crashLine = @($crashPacket -split "`r?`n" | Where-Object { $_.Contains([string]$failed.id) -and $_ -match 'result=fail' })
    Check 'the next tick''s packet reports the crash failure' ($crashLine.Count -ge 1) "lines=$($crashLine.Count)"

    $timeout = New-Case 's6-timeout'
    $null = Enable-DeepSeek $timeout.State
    Set-Config $timeout.State 1 3 0 100
    $taskT = New-TaskFile $timeout 'area-a' 'timeout.md'
    $null = Invoke-Orch $timeout.State @('fleet', 'enqueue', '-Area', 'area-a', '-TaskFile', $taskT)
    $null = Invoke-Orch $timeout.State @('fleet', 'tick') @{ FAKE_DSH_MODE = 'overrun' }
    $hanging = Wait-JobRunning $timeout.State 'area-a'
    Check 'the hanging worker is running before its deadline' ($null -ne $hanging -and [string]$hanging.state -eq 'running') "job=$($hanging | ConvertTo-Json -Compress)"
    Start-Sleep -Seconds 2
    # The fleet passes no per-job timeout to the bridge, so the test enforces its own
    # deadline on the run's recorded pid tree. Never a kill by process name.
    # startedUtc is written just after Start-Process; the child existed a moment earlier.
    Stop-OwnTree ([int]$hanging.pid) -StartedAfter (([datetime]$hanging.startedUtc).AddSeconds(-2))
    $hung = Wait-JobFinished $timeout.State 'area-a'
    $hungFinished = @(Get-Events $timeout.State | Where-Object { [string]$_.cmd -eq 'fleet.finished' -and [string]$_.id -eq [string]$hung.id })
    Check 'a worker that hangs past the deadline is recorded failed and its slot freed' ($null -ne $hung -and
        [string]$hung.state -eq 'finished' -and [string]$hung.result -eq 'fail' -and $hungFinished.Count -eq 1 -and
        @(Get-Jobs $timeout.State | Where-Object { [string]$_.state -eq 'running' }).Count -eq 0) "job=$($hung | ConvertTo-Json -Compress)"
    $taskU = New-TaskFile $timeout 'area-b' 'after-timeout.md'
    $null = Invoke-Orch $timeout.State @('fleet', 'enqueue', '-Area', 'area-b', '-TaskFile', $taskU)
    $null = Invoke-Orch $timeout.State @('fleet', 'tick') @{ FAKE_DSH_MODE = 'healthy' }
    $afterTimeout = Wait-JobRunning $timeout.State 'area-b'
    Check 'a new job starts after the timeout under maxWorkers 1' ($null -ne $afterTimeout -and [string]$afterTimeout.state -eq 'running') "job=$($afterTimeout | ConvertTo-Json -Compress)"
    $null = Invoke-Orch $timeout.State @('fleet', 'cancel', '-Area', 'area-b')
    Set-Final '{"actions":[]}'
    $null = Invoke-Router $timeout.State
    $timeoutPacket = Read-Packet
    $timeoutLine = @($timeoutPacket -split "`r?`n" | Where-Object { $_.Contains([string]$hung.id) -and $_ -match 'result=fail' })
    Check 'the next tick''s packet reports the timeout failure' ($timeoutLine.Count -ge 1) "lines=$($timeoutLine.Count)"
}

function Test-Scenario7 {
    Write-Host "`n[scenario 7] budget"
    $c = New-Case 's7-budget'
    $null = Enable-DeepSeek $c.State
    Write-Json (Join-Path $c.State 'manager-budget.json') ([ordered]@{
        maxManagerTicksPerHour = 0; maxWorkerStartsPerHour = 20; maxResumesPerAreaPerDay = 20
    })
    Set-FinalActions @(@{ action = 'log'; text = 'must not run when the budget is out' })
    $packetDir = Join-Path $c.State 'manager\packets'
    $packetsBefore = @(Get-ChildItem -LiteralPath $packetDir -File -Filter '*.md' -ErrorAction SilentlyContinue).Count
    $tick = Invoke-Router $c.State
    $refused = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'manager.refused' -and [string]$_.reason -match '(?i)manager budget' })
    $ticks = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'manager.tick' })
    $decision = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'decide.add' -and [string]$_.id -eq 'budget-ticks' })
    $packetsAfter = @(Get-ChildItem -LiteralPath $packetDir -File -Filter '*.md' -ErrorAction SilentlyContinue).Count
    Check 'an exhausted manager budget sends no packet and records why' ($tick.exit -eq 0 -and $refused.Count -eq 1 -and
        $ticks.Count -eq 0 -and -not (Test-Path -LiteralPath (Join-Path $c.Root 'record.txt')) -and
        $packetsAfter -eq $packetsBefore) "exit=$($tick.exit) refused=$($refused.Count) ticks=$($ticks.Count) packets=$packetsBefore/$packetsAfter"
    Check 'the budget refusal says the reason in the tick output' ($tick.exit -eq 0 -and (($tick.out + $tick.err) -match '(?i)manager budget')) "out=$($tick.out) err=$($tick.err)"
    Check 'the budget refusal adds the budget decision exactly once' ($decision.Count -eq 1) "decisions=$($decision.Count)"
}

function Test-Scenario8 {
    Write-Host "`n[scenario 8] idempotence"
    $c = New-Case 's8-idempotent'
    $null = Enable-DeepSeek $c.State
    $task = New-TaskFile $c 'area-a' 'retry.md'
    Set-FinalActions @(@{ action = 'fleet-enqueue'; area = 'area-a'; taskFile = $task; needs = @() })
    $t1 = Invoke-Router $c.State
    $t2 = Invoke-Router $c.State
    $jobs = @(Get-Jobs $c.State)
    $enqueued = @(Get-Events $c.State | Where-Object { [string]$_.cmd -eq 'fleet.enqueued' })
    Check 'the same router reply delivered twice enqueues one job, not two' ($t1.exit -eq 0 -and $t2.exit -eq 0 -and
        $jobs.Count -eq 1 -and $enqueued.Count -eq 1) "exits=$($t1.exit)/$($t2.exit) jobs=$($jobs.Count) enqueued=$($enqueued.Count)"
}

$tests = [ordered]@{
    'happy' = 'Test-Scenario1'
    'holds' = 'Test-Scenario2'
    'gates' = 'Test-Scenario3'
    'shadow' = 'Test-Scenario4'
    'claude' = 'Test-Scenario5'
    'crash-timeout' = 'Test-Scenario6'
    'budget' = 'Test-Scenario7'
    'idempotence' = 'Test-Scenario8'
}
foreach ($name in $tests.Keys) {
    if (-not [string]::IsNullOrWhiteSpace($Only) -and $Only -ne $name) { continue }
    try { & $tests[$name] } catch { Check "$name completed without an exception" $false $_.Exception.Message }
}
Write-Host "`nclaude-off loop: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
exit 0
