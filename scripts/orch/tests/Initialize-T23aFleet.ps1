# Initialize-T23aFleet.ps1 - prepare the five-agent live test inside this lab only.
# Windows PowerShell 5.1 only. No real DeepSeek launch happens here; step 4 starts those.
[CmdletBinding()]
param(
    [string] $LabRoot = 'A:\ZomberaTemp\orch-lab-t23a',
    [string] $StateRoot = 'A:\ZomberaTemp\orch-lab-t23a\state',
    [string] $FleetRoot = 'A:\ZomberaTemp\orch-lab-t23a\fleet',
    [string] $AgentsRoot = 'A:\ZomberaTemp\orch-lab-t23a\agents',
    [string] $SourceRepo = 'A:\ZomberaTemp\orch-lab-t23a\source',
    [int] $TurnCap = 24,
    [int] $TokenCap = 500000
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$LabRoot = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\')
$StateRoot = [IO.Path]::GetFullPath($StateRoot).TrimEnd('\')
$FleetRoot = [IO.Path]::GetFullPath($FleetRoot).TrimEnd('\')
$AgentsRoot = [IO.Path]::GetFullPath($AgentsRoot).TrimEnd('\')
$SourceRepo = [IO.Path]::GetFullPath($SourceRepo).TrimEnd('\')
$LiveGuardRoot = Join-Path $LabRoot 'live-guard'
$Orch = Join-Path $LabRoot 'scripts\orch\orch.ps1'
$PsExe = Join-Path $PSHOME 'powershell.exe'
$Thread = 't23a-job'

function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) {
    Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n")
}
function Invoke-Orch([string[]] $CliArgs) {
    $out = Join-Path $StateRoot 'setup-last.out.txt'
    $err = Join-Path $StateRoot 'setup-last.err.txt'
    $p = Start-Process -FilePath $PsExe -ArgumentList (@('-NoProfile','-ExecutionPolicy','Bypass','-File',$Orch) + $CliArgs + @('-StateRoot',$StateRoot)) `
        -WorkingDirectory $LabRoot -PassThru -WindowStyle Hidden -RedirectStandardOutput $out -RedirectStandardError $err
    $waited = $p.WaitForExit(120000)
    if (-not $waited) { try { Stop-Process -Id $p.Id -Force } catch { } }
    try { $p.Refresh() } catch { }
    $code = -1
    try { if ($p.HasExited) { $code = [int]$p.ExitCode } } catch { }
    $o = ''; $e = ''
    try { if ([IO.File]::Exists($out)) { $o = [IO.File]::ReadAllText($out, [Text.Encoding]::UTF8) } } catch { }
    try { if ([IO.File]::Exists($err)) { $e = [IO.File]::ReadAllText($err, [Text.Encoding]::UTF8) } } catch { }
    return [pscustomobject]@{ exit = $code; out = $o; err = $e }
}
function Invoke-Git([string] $Repo, [string[]] $GitArgs) {
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $raw = @(& git -C $Repo @GitArgs 2>&1) } finally { $ErrorActionPreference = $old }
    return [pscustomobject]@{ exit = $LASTEXITCODE; text = (@($raw | ForEach-Object { [string]$_ }) -join "`n") }
}

foreach ($d in @($StateRoot, $FleetRoot, $AgentsRoot, (Join-Path $StateRoot 'agents'), (Join-Path $StateRoot 'bin'),
        (Join-Path $StateRoot 'tasks'), (Join-Path $StateRoot 'usage'), (Join-Path $FleetRoot 'tasks'), $LiveGuardRoot)) {
    if (-not [IO.Directory]::Exists($d)) { $null = [IO.Directory]::CreateDirectory($d) }
}
foreach ($p in @('Assets', 'ProjectSettings', 'Packages', 'scripts', 'tools', 'artifacts')) {
    $d = Join-Path $LiveGuardRoot $p
    if (-not [IO.Directory]::Exists($d)) { $null = [IO.Directory]::CreateDirectory($d) }
}

# A tiny source repo for `orch lab new`; every agent lab is a separate git repo.
if (-not [IO.Directory]::Exists((Join-Path $SourceRepo '.git'))) {
    if (-not [IO.Directory]::Exists($SourceRepo)) { $null = [IO.Directory]::CreateDirectory($SourceRepo) }
    $null = Invoke-Git $SourceRepo @('init', '-q')
    $null = Invoke-Git $SourceRepo @('config', 'user.email', 't23a@example.invalid')
    $null = Invoke-Git $SourceRepo @('config', 'user.name', 't23a')
    Write-Text (Join-Path $SourceRepo 'README.md') "# T23a starter`r`nThis lab starts empty for the agent.`r`n"
    $null = Invoke-Git $SourceRepo @('add', '-A', '-f')
    $null = Invoke-Git $SourceRepo @('commit', '-q', '-m', 'T23a starter')
}
if (-not [IO.Directory]::Exists((Join-Path $SourceRepo '.git'))) {
    throw "source repo was not initialized: $SourceRepo"
}
$sourceHead = (Invoke-Git $SourceRepo @('rev-parse', 'HEAD')).text.Trim()
if ([string]::IsNullOrWhiteSpace($sourceHead)) { throw "source repo has no HEAD: $SourceRepo" }

$Roster = [ordered]@{
    version = 1; thread = $Thread
    agents = @(
        [ordered]@{ address = 'planner'; role = 'splits the job and declares done'; kind = 'agent'; lab = (Join-Path $AgentsRoot 'planner') },
        [ordered]@{ address = 'coder-a'; role = 'writes ConvertTo-Slug.ps1'; kind = 'agent'; lab = (Join-Path $AgentsRoot 'coder-a') },
        [ordered]@{ address = 'coder-b'; role = 'writes Get-WordStats.ps1'; kind = 'agent'; lab = (Join-Path $AgentsRoot 'coder-b') },
        [ordered]@{ address = 'reviewer'; role = 'reviews both files and messages fixes'; kind = 'agent'; lab = (Join-Path $AgentsRoot 'reviewer') },
        [ordered]@{ address = 'tester'; role = 'runs the tests and reports to planner'; kind = 'agent'; lab = (Join-Path $AgentsRoot 'tester') }
    )
    claude = @(
        [ordered]@{ address = 'orch-chatbar'; role = 'Claude chat reachable by mail; never auto-woken'; kind = 'claude'; lab = '' }
    )
}
Write-Json (Join-Path $StateRoot 'agents\roster.json') $Roster
Write-Json (Join-Path $StateRoot 'threads.json') ([ordered]@{ turnCap = $TurnCap; tokenCap = $TokenCap })
Write-Json (Join-Path $StateRoot 'fleet\config.json') ([ordered]@{
    maxWorkers = 5; maxHeavy = 2; minFreeGB = 0; maxCpuPct = 100; jobTimeoutSec = 1200; queueChat = ''
})
Write-Json (Join-Path $StateRoot 'manager-budget.json') ([ordered]@{
    maxManagerTicksPerHour = 200; maxWorkerStartsPerHour = 40; maxResumesPerAreaPerDay = 40
})
Write-Json (Join-Path $StateRoot 'agents\config.json') ([ordered]@{ maxResumes = 20 })
Write-Json (Join-Path $StateRoot 'usage\prices.json') ([ordered]@{
    deepseek = [ordered]@{ input = 0.27; cacheRead = 0.07; cacheWrite = 0.27; output = 1.10 }
})

# `orch` wrapper: binds the shared state root and the bridge-provided agent address.
$cmd = @(
    '@echo off',
    'setlocal',
    ('set "ORCH_LAB=' + $LabRoot + '"'),
    ('set "ORCH_STATE=' + $StateRoot + '"'),
    'set "ACT="',
    'if not "%ORCH_AGENT_ADDRESS%"=="" set "ACT=-Actor %ORCH_AGENT_ADDRESS%"',
    '"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%ORCH_LAB%\scripts\orch\orch.ps1" -StateRoot "%ORCH_STATE%" %ACT% %*'
) -join "`r`n"
Write-Text (Join-Path $StateRoot 'bin\orch.cmd') ($cmd + "`r`n")

$env:ORCH_FLEET_ROOT = $FleetRoot
$env:ORCH_REPO_ROOT = $LabRoot
$env:ORCH_LIVE_REPO_ROOT = $LiveGuardRoot
$env:ORCH_BRIDGE_ROOT = (Join-Path $LabRoot 'bridge')
$env:ORCH_USAGE_BRIDGE_ROOTS = (@(
    (Join-Path $AgentsRoot 'planner\artifacts\agent-bridge'),
    (Join-Path $AgentsRoot 'coder-a\artifacts\agent-bridge'),
    (Join-Path $AgentsRoot 'coder-b\artifacts\agent-bridge'),
    (Join-Path $AgentsRoot 'reviewer\artifacts\agent-bridge'),
    (Join-Path $AgentsRoot 'tester\artifacts\agent-bridge')
) -join ';')

$common = @'
# T23a live test - {{ADDR}}
You are {{ADDR}} ({{ROLE}}) in a five-agent DeepSeek test. Your lab is {{LAB}}.
Write only inside your lab. The shared state root is {{STATE}}.
Shared conversation thread: t23a-job.

The job is a tiny PowerShell utility with two functions:
- ConvertTo-Slug: lowercase the text, turn runs of non-alphanumeric characters into one hyphen, trim hyphens.
- Get-WordStats: return an object with Words, Chars and Lines for a string.
The test file lives in tester's lab and dot-sources both function files.

Talk only with this command. It is on PATH and already bound to you:
  orch msg send <address> --thread t23a-job -Words "<one short message>"
Never use user say. Never answer a decision. Never write outside your lab. Never push.
One turn: do the next step, send at most 2 messages, then finish. Do not repeat a message
you already sent; append what you learned to a notes file in your lab if you need memory.

Roster:
- planner: splits the job and declares done
- coder-a: writes ConvertTo-Slug.ps1
- coder-b: writes Get-WordStats.ps1
- reviewer: reviews both files and messages fixes
- tester: runs the tests and reports to planner
- orch-chatbar: Claude chat reachable by mail; never auto-woken

Your instructions:
{{JOB}}
'@
$jobs = [ordered]@{
    'planner' = @'
First turn: write PLAN.md with the split. Send one assignment message to each of coder-a,
coder-b, reviewer and tester, naming the exact file paths. Then finish.
Later turns: append every message to REPORTS.md. If tester has reported a pass and reviewer
has reported a pass, write DONE.md and send orchestrator "T23A-DONE <one line summary>".
Otherwise send nothing unless an assignment is wrong; then correct it with one message.
'@
    'coder-a' = @'
First turn: send planner "coder-a ready" and finish. Do not write the function yet.
Later turns: when planner assigns your file, write {{LAB}}\ConvertTo-Slug.ps1 containing a
working ConvertTo-Slug function. Run a quick inline check. Send reviewer "coder-a done
{{LAB}}\ConvertTo-Slug.ps1" and planner "coder-a done". If reviewer messages a fix, apply it,
re-check, and send reviewer and planner "coder-a fixed".
'@
    'coder-b' = @'
First turn: send planner "coder-b ready" and finish. Do not write the function yet.
Later turns: when planner assigns your file, write {{LAB}}\Get-WordStats.ps1 containing a
working Get-WordStats function (Words, Chars, Lines). Run a quick inline check. Send reviewer
"coder-b done {{LAB}}\Get-WordStats.ps1" and planner "coder-b done". If reviewer messages a
fix, apply it, re-check, and send reviewer and planner "coder-b fixed".
'@
    'reviewer' = @'
First turn: send planner "reviewer ready" and finish.
Later turns: when a coder reports done or fixed, read that file at the absolute path, check
syntax and behaviour, and if it is wrong send that coder one precise fix message. When both
functions have been read and look right, send tester "paths {{CODERA}} {{CODERB}}" and send
planner "reviewer pass". If a file is still wrong, send planner "reviewer fail: <reason>".
'@
    'tester' = @'
First turn: send planner "tester ready" and finish.
Later turns: when reviewer sends both paths, write {{LAB}}\Test-SlugWordStats.ps1, dot-source
both files, run at least five assertions for ConvertTo-Slug and Get-WordStats, run it with
powershell -NoProfile -File, and send planner "tester pass: <n>/<n>" or "tester fail: <reason>".
'@
}
foreach ($addr in @('planner', 'coder-a', 'coder-b', 'reviewer', 'tester')) {
    $lab = Join-Path $AgentsRoot $addr
    if (-not [IO.Directory]::Exists((Join-Path $lab 'lab.json'))) {
        $r = Invoke-Orch @('lab', 'new', '-Area', $addr, '-Source', $SourceRepo, '-FleetRoot', $AgentsRoot)
        if ($r.exit -ne 0) { throw "lab new $addr failed: $($r.out) $($r.err)" }
    }
    $entry = @($Roster.agents | Where-Object { $_.address -eq $addr })[0]
    $text = $common.Replace('{{ADDR}}', $addr).Replace('{{ROLE}}', [string]$entry.role)
    $text = $text.Replace('{{LAB}}', [string]$entry.lab).Replace('{{STATE}}', $StateRoot)
    $text = $text.Replace('{{JOB}}', [string]$jobs[$addr])
    $text = $text.Replace('{{CODERA}}', (Join-Path $AgentsRoot 'coder-a\ConvertTo-Slug.ps1'))
    $text = $text.Replace('{{CODERB}}', (Join-Path $AgentsRoot 'coder-b\Get-WordStats.ps1'))
    Write-Text (Join-Path $FleetRoot ('tasks\' + $addr + '.md')) $text
}

# Enqueue one job per agent only when the store has no job for that area.
$stateFile = Join-Path $StateRoot 'fleet\state.json'
$existing = @()
if ([IO.File]::Exists($stateFile)) {
    try { $s = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($stateFile)); $existing = @($s.jobs) } catch { $existing = @() }
}
foreach ($addr in @('planner', 'coder-a', 'coder-b', 'reviewer', 'tester')) {
    $hit = @($existing | Where-Object { [string]$_.area -eq $addr })
    if ($hit.Count -gt 0) { continue }
    $r = Invoke-Orch @('fleet', 'enqueue', '-Area', $addr, '-TaskFile', (Join-Path $FleetRoot ('tasks\' + $addr + '.md')), '-Needs', 'agent')
    if ($r.exit -ne 0) { throw "enqueue $addr failed: $($r.out) $($r.err)" }
}

Write-Host "initialized T23a fleet"
Write-Host "state=$StateRoot"
Write-Host "fleet=$FleetRoot"
Write-Host "agents=$AgentsRoot"
Write-Host "thread=$Thread turnCap=$TurnCap tokenCap=$TokenCap"
$labList = Invoke-Orch @('lab', 'list', '-FleetRoot', $AgentsRoot)
Write-Host $labList.out
