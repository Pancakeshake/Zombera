# Test-Managers.ps1 - T11b: mode, router packet/whitelist/shadow, verifier/reviewer,
# decisions page, handback and manager budgets. Windows PowerShell 5.1 only.
# Every state root is under the lab test-state; every manager launch uses a fake dsh.
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$script:root = Join-Path $testBase ('managers-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $script:root -Force
$script:orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$script:router = Join-Path $labRoot 'scripts\orch\Run-DeepSeekOrchestrator.ps1'
$script:reviewer = Join-Path $labRoot 'scripts\orch\Run-DeepSeekReviewer.ps1'
$script:fakeWorkerDsh = Join-Path $labRoot 'scripts\agents\tests\fake-dsh.js'
$script:psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0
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
function Stop-OwnTree([int] $RootId, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}
function Invoke-Orch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($script:orch) + $CliArgs + @('-StateRoot', $State)) $Vars
}
function Invoke-Router([string] $State, [hashtable] $Vars = @{}) {
    return Invoke-Host @($script:router, '-Once', '-StateRoot', $State) $Vars
}
function Invoke-Reviewer([string] $State, [hashtable] $Vars = @{}) {
    return Invoke-Host @($script:reviewer, '-Once', '-StateRoot', $State) $Vars
}
function Set-Final([string] $Text) { Write-Text (Join-Path $script:case.Root 'final.json') $Text }
function New-Case([string] $Name) {
    $dir = Join-Path $script:root $Name
    $fleet = Join-Path $dir 'fleet'
    $state = Join-Path $dir 'state'
    $source = Join-Path $dir 'source'
    $null = New-Item -ItemType Directory -Path $fleet -Force
    $null = New-Item -ItemType Directory -Path $state -Force
    $null = New-Item -ItemType Directory -Path $source -Force
    $null = Invoke-Git $source @('init', '-q')
    $null = Invoke-Git $source @('config', 'user.email', 'managers@example.invalid')
    $null = Invoke-Git $source @('config', 'user.name', 'Managers Test')
    Write-Text (Join-Path $source 'src\a.txt') "one`ntwo`nthree`n"
    Write-Text (Join-Path $source 'src\b.txt') "bee`n"
    Write-Text (Join-Path $source 'other\x.txt') "other`n"
    $null = Invoke-Git $source @('add', '-A')
    $null = Invoke-Git $source @('commit', '-q', '-m', 'base')
    $case = [pscustomobject]@{ Name = $Name; Root = $dir; State = $state; Fleet = $fleet; Source = $source; Lab = '' }
    $script:case = $case
    $script:fleetRoot = $fleet
    $new = Invoke-Orch $state @('lab', 'new', '-Area', 'area-one', '-Source', $source, '-FleetRoot', $fleet, '-Paths', 'src,other')
    if ($new.exit -ne 0) { throw "lab new failed: $($new.err)" }
    $case.Lab = Join-Path $fleet 'area-one'
    $null = Invoke-Orch $state @('owners', 'set', '-Area', 'area-one', '-Globs', 'src/*')
    $null = New-Item -ItemType Directory -Path (Join-Path $case.Root 'manager-lab') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $state 'mail\orchestrator') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $state 'mail\reviewer') -Force
    $session = [ordered]@{
        sessionId = 'session-' + $Name; labRoot = (Join-Path $case.Root 'manager-lab')
        workDir = (Join-Path $case.Root 'manager-lab'); lastRunDir = ''; lastExit = 0
    }
    Write-Json (Join-Path $state 'mail\orchestrator\session.json') $session
    Write-Json (Join-Path $state 'mail\reviewer\session.json') $session
    Write-Text (Join-Path $case.Root 'final.json') '{"actions":[]}'
    return $case
}
function Add-UserWords([string] $State, [string] $Words) {
    return Invoke-Orch $State @('user', 'say', '-Words', $Words, '-Chat', 'managers-test', '-Actor', 'user')
}
function Enable-DeepSeek([string] $State) {
    $say = Add-UserWords $State 'switch to deepseek now'
    $mode = Invoke-Orch $State @('mode', 'deepseek')
    return [pscustomobject]@{ Say = $say; Mode = $mode }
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
    $fleetState = Read-Json (Join-Path $State 'fleet\state.json')
    if ($null -eq $fleetState) { return @() }
    return @($fleetState.jobs)
}
function Set-ReviewJob([string] $State, [string] $Lab, [string] $RunDir, [string[]] $Paths, [string] $Id = 'job-0001') {
    $run = Join-Path $State ('fleet\runs\' + $Id)
    if (-not [IO.Directory]::Exists($run)) { $null = [IO.Directory]::CreateDirectory($run) }
    $job = [ordered]@{
        id = $Id; area = 'area-one'; labRoot = $Lab; runDir = $run; taskFile = ''
        state = 'finished'; result = 'pass'; ownershipFail = $false; filesChanged = @($Paths)
    }
    Write-Json (Join-Path $State 'fleet\state.json') ([ordered]@{ version = 1; nextId = 2; jobs = @($job) })
    return $run
}
function Get-Verify([string] $RunDir) { return Read-Json (Join-Path $RunDir 'verify.json') }
function Get-Check($Verify, [string] $Name) {
    if ($null -eq $Verify) { return $null }
    foreach ($c in @($Verify.checks)) { if ([string]$c.name -eq $Name) { return $c } }
    return $null
}
function Wait-Until([scriptblock] $Test, [int] $Tries = 40) {
    for ($i = 0; $i -lt $Tries; $i++) { if (& $Test) { return $true }; Start-Sleep -Milliseconds 250 }
    return $false
}

. (Join-Path $PSScriptRoot 'Test-ManagersRouter.ps1')
. (Join-Path $PSScriptRoot 'Test-ManagersChats.ps1')
. (Join-Path $PSScriptRoot 'Test-ManagersVerify.ps1')
. (Join-Path $PSScriptRoot 'Test-ManagersServe.ps1')
. (Join-Path $PSScriptRoot 'Test-GoliveGaps.ps1')

$tests = [ordered]@{
    'mode' = 'Test-ManagerMode'
    'packet' = 'Test-ManagerPacket'
    'chats' = 'Test-ManagerPacketChats'
    'events' = 'Test-ManagerPacketEvents'
    'queue' = 'Test-ManagerPacketQueue'
    'seed' = 'Test-ManagerSeed'
    'whitelist' = 'Test-ManagerWhitelist'
    'carry' = 'Test-ManagerChatCarry'
    'carry-shadow' = 'Test-ManagerChatCarryShadow'
    'carry-claude' = 'Test-ManagerChatCarryClaude'
    'malformed' = 'Test-ManagerMalformed'
    'session-safety' = 'Test-ManagerSessionSafety'
    'shadow' = 'Test-ManagerShadow'
    'verifier' = 'Test-ManagerVerifier'
    'reviewer' = 'Test-ManagerReviewer'
    'decisions' = 'Test-ManagerDecisions'
    'handback' = 'Test-ManagerHandback'
    'budget' = 'Test-ManagerBudget'
    'gap8-queue-go' = 'Test-Gap8QueueGo'
    'gap10-start-recovery' = 'Test-Gap10StartRecovery'
    'gap12-router-fleet' = 'Test-Gap12RouterFleet'
    'gap13-ownership-default' = 'Test-Gap13OwnershipDefault'
}
foreach ($name in $tests.Keys) {
    if (-not [string]::IsNullOrWhiteSpace($Only) -and $Only -ne $name) { continue }
    Write-Host "`n[$name]"
    try { & $tests[$name] } catch { Check "$name completed without an exception" $false $_.Exception.Message }
}
Write-Host "`nmanagers: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
if ($script:failures -gt 0) { exit 1 }
exit 0
