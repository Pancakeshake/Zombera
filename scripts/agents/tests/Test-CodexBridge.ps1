<#
.SYNOPSIS
    Offline contract tests for Invoke-Codex.ps1 and fake-codex.ps1.
.DESCRIPTION
    No real Codex model, no network, no Unity. Every process stopped is one this run started.
    New suite: refuses outside A:\ZomberaTemp\orch-lab* before any fixture write.
#>
[CmdletBinding()]
param([string] $Only)
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\..\orch\OrchProcessTree.ps1')

$agents = Split-Path $PSScriptRoot
$bridge = Join-Path $agents 'Invoke-Codex.ps1'
$batch = Join-Path $agents 'Invoke-DeepSeekBatch.ps1'
$fake = Join-Path $PSScriptRoot 'fake-codex.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$stateRoot = Join-Path $labRoot 'test-state'
$root = Join-Path $stateRoot ('codex-bridge-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
# T29b: the bridge queries SigMap by default now. Keep this suite offline and
# deterministic with a lab fake instead of the installed sigmap.
$sigmapStub = Join-Path $root 'fake-sigmap.ps1'
[IO.File]::WriteAllText($sigmapStub, @'
$query = ''
for ($i = 0; $i -lt $args.Count; $i++) {
    if ($args[$i] -eq '--query' -and $i + 1 -lt $args.Count) { $query = [string]$args[$i]; $i++ }
}
Write-Output ('{"query":"' + $query + '","results":[{"rank":1,"file":"scripts/agents/Invoke-Codex.ps1","score":9,"sigs":[]}]}')
'@)
$script:prevSigmap = $env:ORCH_TEST_SIGMAP
$env:ORCH_TEST_SIGMAP = $sigmapStub
$script:defaultRoot = Join-Path $root 'orch-state'
$null = New-Item -ItemType Directory -Path $script:defaultRoot -Force
$script:prevDefault = $env:ORCH_TEST_DEFAULT_ROOT
$env:ORCH_TEST_DEFAULT_ROOT = $script:defaultRoot
$script:failures = 0
$script:passes = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Test-Alive([int] $Id) { return [bool](Get-Process -Id $Id -ErrorAction SilentlyContinue) }
function Stop-TestTree([int] $Id, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $Id -StartedAfter $StartedAfter)
}
function Get-Record([string] $Text) {
    $line = $Text -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1
    if (-not $line) { return $null }
    try { return ($line | ConvertFrom-Json) } catch { return $null }
}
function Invoke-BridgeHost([string[]] $HostArgs, [hashtable] $Env = @{}, [int] $LimitSec = 90) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.EnvironmentVariables['ORCH_TEST_DEFAULT_ROOT'] = $script:defaultRoot
    foreach ($k in $Env.Keys) { $psi.EnvironmentVariables[$k] = $Env[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $started = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { $null = Stop-TestTree $p.Id $started }
    $stdout = ''; $stderr = ''
    try { if ($outTask.Wait(5000)) { $stdout = $outTask.Result } } catch { }
    try { if ($errTask.Wait(5000)) { $stderr = $errTask.Result } } catch { }
    $exit = if ($p.HasExited) { $p.ExitCode } else { -999 }
    return [pscustomobject]@{ exited = $exited; exit = $exit; stdout = $stdout; stderr = $stderr; record = (Get-Record $stdout) }
}
function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    [IO.File]::WriteAllText((Join-Path $dir 'brief.md'), '# fake brief', (New-Object Text.UTF8Encoding($false)))
    return $dir
}
function Invoke-CodexCase([string] $Name, [string] $Mode, [string[]] $Extra = @(), [hashtable] $Env = @{}, [switch] $NoResultJson) {
    $dir = New-Case $Name
    $lab = Join-Path $dir 'lab'
    $null = New-Item -ItemType Directory -Path $lab -Force
    $vars = @{ FAKE_CODEX_MODE = $Mode; FAKE_CODEX_CHILD_PID = (Join-Path $dir 'child.pid') }
    foreach ($k in $Env.Keys) { $vars[$k] = $Env[$k] }
    $hostArgs = @($bridge, '-TaskFile', (Join-Path $dir 'brief.md'), '-WorkDir', $lab, '-LabRoot', $lab, '-CodexEntry', $fake)
    if (-not $NoResultJson) { $hostArgs += '-ResultJson' }
    $hostArgs += $Extra
    $r = Invoke-BridgeHost $hostArgs -Env $vars
    $r | Add-Member -NotePropertyName dir -NotePropertyValue $dir
    $r | Add-Member -NotePropertyName lab -NotePropertyValue $lab
    return $r
}
function Get-RunDir($Case) { return [string]$Case.record.runDir }
function Test-ChildGone([string] $PidFile) {
    if (-not (Test-Path $PidFile)) { return $false }
    Start-Sleep -Milliseconds 600
    return -not (Test-Alive ([int](Get-Content $PidFile -Raw)))
}
function Test-Only([string] $Name) { return ([string]::IsNullOrWhiteSpace($Only) -or $Only -eq $Name) }

Write-Host 'codex bridge: fake-only contract tests'

if (Test-Only 'missing') {
    $r = Invoke-BridgeHost @($bridge, '-Task', 'x', '-WorkDir', $root, '-CodexEntry', $fake)
    Check 'a run with neither -LabRoot nor -Live is refused (3)' ($r.exit -eq 3) "exit=$($r.exit) $($r.stderr)"
    $r2 = Invoke-BridgeHost @($bridge, '-Task', 'x', '-WorkDir', $root, '-LabRoot', $root, '-CodexEntry', (Join-Path $root 'no-such-codex.exe'))
    Check 'a missing Codex entry is a config error (3)' ($r2.exit -eq 3) "exit=$($r2.exit) $($r2.stderr)"
}

if (Test-Only 'address') {
    $dir = New-Case 'address'
    $lab = Join-Path $dir 'lab'; $null = New-Item -ItemType Directory -Path $lab -Force
    $mailState = Join-Path $dir 'mail-state'; $null = New-Item -ItemType Directory -Path $mailState -Force
    $r = Invoke-BridgeHost @($bridge, '-TaskFile', (Join-Path $dir 'brief.md'), '-WorkDir', $lab, '-LabRoot', $lab, '-CodexEntry', $fake, '-Address', 'codex-orch', '-StateRoot', $mailState, '-ResultJson')
    $run = Get-RunDir $r
    $addressPath = Join-Path $run 'address.txt'
    $sessionPath = Join-Path $mailState 'mail\codex-orch\session.json'
    Check 'a real bridge launch accepts -Address codex-orch' ($r.exit -eq 0 -and (Test-Path $addressPath) -and (([IO.File]::ReadAllText($addressPath)).Trim() -eq 'codex-orch')) "exit=$($r.exit) $($r.stderr)"
    $delivered = @(Get-ChildItem -LiteralPath (Join-Path $mailState 'mail\codex-orch\delivered') -File -Filter '*.json' -ErrorAction SilentlyContinue)
    Check 'the bridge mailbox run delivers no mail' ($delivered.Count -eq 0) "delivered=$($delivered.Count)"
    $mailSessionText = ''
    if (Test-Path $sessionPath) { $mailSessionText = [IO.File]::ReadAllText($sessionPath) }
    Check 'a Codex thread id is never written as the DeepSeek resume session' (-not $mailSessionText.Contains('fake-thread-1')) "session=$mailSessionText"
}

if (Test-Only 'healthy') {
    $r = Invoke-CodexCase 'healthy' 'healthy'
    Check 'healthy run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'record identifies provider=codex' ($null -ne $r.record -and [string]$r.record.provider -eq 'codex') "record=$($r.stdout)"
    Check 'record carries the fake thread id' ($null -ne $r.record -and [string]$r.record.sessionId -eq 'fake-thread-1')
    Check 'record counts command/file-change items' ($null -ne $r.record -and [int]$r.record.toolCalls -ge 2) "toolCalls=$($r.record.toolCalls)"
    Check 'record carries the final answer' ($null -ne $r.record -and [string]$r.record.final -eq 'fake codex answer')
    Check 'record carries actual usage' ($null -ne $r.record -and [int]$r.record.usage.input -eq 100 -and [int]$r.record.usage.output -eq 20)
    Check 'record lists the file-change path' ($null -ne $r.record -and (@($r.record.filesWritten) -contains 'lab/out.txt')) "files=$(@($r.record.filesWritten) -join ',')"
    $run = Get-RunDir $r
    Check 'run dir holds task/events/final/summary/provider/run.json' ($run -and (Test-Path (Join-Path $run 'task.txt')) -and (Test-Path (Join-Path $run 'events.ndjson')) -and (Test-Path (Join-Path $run 'final.txt')) -and (Test-Path (Join-Path $run 'summary.txt')) -and (Test-Path (Join-Path $run 'provider.txt')) -and (Test-Path (Join-Path $run 'run.json'))) "run=$run"
    $provider = ''
    if ($run -and (Test-Path (Join-Path $run 'provider.txt'))) { $provider = ([IO.File]::ReadAllText((Join-Path $run 'provider.txt'))).Trim() }
    Check 'provider.txt is exactly codex' ($provider -eq 'codex') "provider=$provider"
    $summary = ''
    if ($run) { $summary = [IO.File]::ReadAllText((Join-Path $run 'summary.txt')) }
    Check 'summary.txt records provider: codex' ($summary -match '(?m)^provider: codex\r?$')
    $events = @(if ($run) { [IO.File]::ReadAllLines((Join-Path $run 'events.ndjson')) } else { @() })
    Check 'raw events are preserved as one JSON line each' ($events.Count -ge 6 -and @($events | Where-Object { $_.Trim().StartsWith('{') }).Count -eq $events.Count) "lines=$($events.Count)"
    Check 'stdout is exactly one JSON record' ((@($r.stdout -split "`r?`n" | Where-Object { $_.Trim() }).Count) -eq 1) "stdout=$($r.stdout)"
}

if (Test-Only 'final') {
    $r = Invoke-CodexCase 'final' 'healthy' -NoResultJson
    Check 'without -ResultJson stdout is the final answer only' ($r.exit -eq 0 -and $r.stdout.Trim() -eq 'fake codex answer') "exit=$($r.exit) stdout=$($r.stdout)"
}

if (Test-Only 'empty') {
    $r = Invoke-CodexCase 'empty' 'empty'
    Check 'exit 0 with no final answer is an empty run (5)' ($r.exit -eq 5 -and $r.record.emptyRun) "exit=$($r.exit) $($r.stderr)"
}

if (Test-Only 'malformed') {
    $r = Invoke-CodexCase 'malformed' 'malformed'
    Check 'non-agent stdout cannot become a success' ($r.exit -eq 5 -and $r.record.emptyRun) "exit=$($r.exit) $($r.stderr)"
}

if (Test-Only 'timeout') {
    $r = Invoke-CodexCase 'timeout' 'hang' @('-TimeoutSec', '2')
    Check 'timeout exits 2' ($r.exit -eq 2 -and $r.record.timedOut) "exit=$($r.exit) $($r.stderr)"
    Check 'timeout stops the child this run started' (Test-ChildGone (Join-Path $r.dir 'child.pid'))
}

if (Test-Only 'deadstart') {
    $r = Invoke-CodexCase 'deadstart' 'noevent' @('-StartCapSec', '2', '-StartRetries', '0')
    Check 'a start that never emits is exit 2 and startHung' ($r.exit -eq 2 -and $r.record.startHung) "exit=$($r.exit) $($r.stderr)"
}

if (Test-Only 'guard') {
    $fakeLive = Join-Path $root 'fake-live'
    $protected = Join-Path $fakeLive 'scripts'
    $null = New-Item -ItemType Directory -Path $protected -Force
    $plant = Join-Path $protected 'planted.txt'
    $r = Invoke-CodexCase 'guard' 'guard-write' @('-ProtectedRoot', $protected) @{ FAKE_CODEX_PLANT = $plant }
    Check 'a write under the protected root trips the live guard (4)' ($r.exit -eq 4 -and $null -ne $r.record -and [bool]$r.record.liveGuard.tripped) "exit=$($r.exit) guard=$($r.record.liveGuard | ConvertTo-Json -Compress)"
    Check 'the fake write landed only in the fake protected root' (Test-Path $plant)
}

if (Test-Only 'slot') {
    $r = Invoke-CodexCase 'slot' 'slot-unity'
    Check 'a Unity command without -AllowUnity trips the slot guard (4)' ($r.exit -eq 4 -and $null -ne $r.record -and [bool]$r.record.slotGuard.tripped) "exit=$($r.exit) slot=$($r.record.slotGuard | ConvertTo-Json -Compress)"
    $r2 = Invoke-CodexCase 'mcp-unity' 'mcp-unity'
    Check 'a Unity MCP tool without -AllowUnity trips the slot guard (4)' ($r2.exit -eq 4 -and [bool]$r2.record.slotGuard.tripped) "exit=$($r2.exit) slot=$($r2.record.slotGuard | ConvertTo-Json -Compress)"
    $r3 = Invoke-CodexCase 'mcp-installed' 'mcp-unity-installed'
    Check 'the installed ai_game_developer Unity MCP namespace is normalized to Unity (4)' ($r3.exit -eq 4 -and [bool]$r3.record.slotGuard.tripped) "exit=$($r3.exit) slot=$($r3.record.slotGuard | ConvertTo-Json -Compress)"
    $r4 = Invoke-CodexCase 'mcp-qualified' 'mcp-unity-qualified'
    Check 'a qualified mcp__ai_game_developer__ tool is normalized to Unity (4)' ($r4.exit -eq 4 -and [bool]$r4.record.slotGuard.tripped) "exit=$($r4.exit) slot=$($r4.record.slotGuard | ConvertTo-Json -Compress)"
    $r5 = Invoke-CodexCase 'mcp-blender' 'mcp-blender'
    Check 'a Blender MCP alias is normalized to Blender (4)' ($r5.exit -eq 4 -and [bool]$r5.record.slotGuard.tripped) "exit=$($r5.exit) slot=$($r5.record.slotGuard | ConvertTo-Json -Compress)"
    $r6 = Invoke-CodexCase 'mcp-docs' 'mcp-docs'
    Check 'an ordinary docs MCP tool remains allowed' ($r6.exit -eq 0) "exit=$($r6.exit) $($r6.stderr)"
    $r7 = Invoke-CodexCase 'response-mcp-unity' 'response-mcp-unity'
    Check 'a response_item qualified Unity MCP call trips the slot guard (4)' ($r7.exit -eq 4 -and [bool]$r7.record.slotGuard.tripped) "exit=$($r7.exit) slot=$($r7.record.slotGuard | ConvertTo-Json -Compress)"
    $r8 = Invoke-CodexCase 'response-mcp-blender' 'response-mcp-blender'
    Check 'a response_item qualified Blender MCP call trips the slot guard (4)' ($r8.exit -eq 4 -and [bool]$r8.record.slotGuard.tripped) "exit=$($r8.exit) slot=$($r8.record.slotGuard | ConvertTo-Json -Compress)"
    $r9 = Invoke-CodexCase 'response-mcp-docs' 'response-mcp-docs'
    Check 'an ordinary response_item docs tool remains allowed' ($r9.exit -eq 0) "exit=$($r9.exit) $($r9.stderr)"
}

if (Test-Only 'turn') {
    $r = Invoke-CodexCase 'failed-turn' 'failed-turn'
    Check 'a turn.failed with earlier text and exit 0 is a failure (1)' ($r.exit -eq 1 -and $r.record.ok -eq $false) "exit=$($r.exit) $($r.stderr)"
    $r2 = Invoke-CodexCase 'disconnect' 'disconnect'
    Check 'a turn with no terminal event is incomplete (1)' ($r2.exit -eq 1 -and $r2.record.ok -eq $false) "exit=$($r2.exit) $($r2.stderr)"
    $r3 = Invoke-CodexCase 'noise-hang' 'noise-hang' @('-StartCapSec', '2', '-StartRetries', '0')
    Check 'malformed noise does not satisfy the start cap (2)' ($r3.exit -eq 2 -and $r3.record.startHung) "exit=$($r3.exit) $($r3.stderr)"
    $r4 = Invoke-CodexCase 'two-turn-open' 'two-turn-open'
    Check 'a completed turn followed by an open second turn is incomplete (1)' ($r4.exit -eq 1 -and $r4.record.ok -eq $false) "exit=$($r4.exit) $($r4.stderr)"
    $r5 = Invoke-CodexCase 'json-noise-hang' 'json-noise-hang' @('-StartCapSec', '2', '-StartRetries', '0')
    Check 'valid but unrelated JSON does not satisfy the start cap (2)' ($r5.exit -eq 2 -and $r5.record.startHung) "exit=$($r5.exit) $($r5.stderr)"
    $r6 = Invoke-CodexCase 'json-noise-text' 'json-noise-text'
    Check 'unrelated JSON text alone is not a Codex answer (5)' ($r6.exit -eq 5 -and $r6.record.emptyRun) "exit=$($r6.exit) $($r6.stderr)"
}

if (Test-Only 'marker') {
    $dir = New-Case 'marker'
    $lab = Join-Path $dir 'lab'; $null = New-Item -ItemType Directory -Path $lab -Force
    $recordPath = Join-Path $dir 'invocation.json'
    $r = Invoke-BridgeHost @($bridge, '-TaskFile', (Join-Path $dir 'brief.md'), '-WorkDir', $lab, '-LabRoot', $lab, '-CodexEntry', $fake, '-ResultJson') @{ FAKE_CODEX_RECORD = $recordPath }
    $inv = $null
    if (Test-Path $recordPath) { try { $inv = ConvertFrom-Json ([IO.File]::ReadAllText($recordPath)) } catch { } }
    Check 'every Codex child inherits ORCH_BRIDGE_PROCESS=1' ($r.exit -eq 0 -and $null -ne $inv -and [string]$inv.bridgeProcess -eq '1') "exit=$($r.exit)"
}

if (Test-Only 'nojob') {
    $dir = New-Case 'nojob'
    $lab = Join-Path $dir 'lab'; $null = New-Item -ItemType Directory -Path $lab -Force
    $sentinelPsi = New-Object System.Diagnostics.ProcessStartInfo
    $sentinelPsi.FileName = $psExe
    $sentinelPsi.Arguments = '-NoProfile -Command "Start-Sleep -Seconds 120"'
    $sentinelPsi.UseShellExecute = $false
    $sentinelPsi.CreateNoWindow = $true
    $sentinel = New-Object System.Diagnostics.Process
    $sentinel.StartInfo = $sentinelPsi
    $sentinelStarted = Get-Date
    $null = $sentinel.Start()
    try {
        $r = Invoke-BridgeHost @($bridge, '-TaskFile', (Join-Path $dir 'brief.md'), '-WorkDir', $lab, '-LabRoot', $lab, '-CodexEntry', $fake, '-TimeoutSec', '2', '-ResultJson') @{ FAKE_CODEX_MODE = 'hang'; FAKE_CODEX_CHILD_PID = (Join-Path $dir 'child.pid'); ORCH_TEST_CODEX_NO_JOB = '1' }
        Check 'a timeout without a Job Object still exits 2' ($r.exit -eq 2 -and $r.record.timedOut) "exit=$($r.exit) $($r.stderr)"
        Check 'the no-job fallback stopped its own child' (Test-ChildGone (Join-Path $dir 'child.pid'))
        Check 'the unrelated sentinel survived the no-job fallback' (-not $sentinel.HasExited)
    } finally {
        if (-not $sentinel.HasExited) { $null = Stop-TestTree $sentinel.Id $sentinelStarted }
    }
}

if (Test-Only 'resume') {
    $dir = New-Case 'resume'
    $lab = Join-Path $dir 'lab'; $null = New-Item -ItemType Directory -Path $lab -Force
    $r1 = Invoke-BridgeHost @($bridge, '-TaskFile', (Join-Path $dir 'brief.md'), '-WorkDir', $lab, '-LabRoot', $lab, '-CodexEntry', $fake, '-ResultJson') @{ FAKE_CODEX_RECORD = (Join-Path $dir 'first.json') }
    $r2 = Invoke-BridgeHost @($bridge, '-TaskFile', (Join-Path $dir 'brief.md'), '-WorkDir', $lab, '-LabRoot', $lab, '-CodexEntry', $fake, '-Continue', '-ResultJson') @{ FAKE_CODEX_RECORD = (Join-Path $dir 'second.json') }
    $cursor = Join-Path $lab 'artifacts\agent-bridge\last-codex-session.txt'
    Check 'first run writes the Codex-specific Continue cursor' ((Test-Path $cursor) -and (([IO.File]::ReadAllText($cursor)).Trim() -eq 'fake-thread-1'))
    Check '-Continue resumes the recorded Codex thread' ($r2.exit -eq 0) "exit=$($r2.exit) $($r2.stderr)"
    $inv = $null
    if (Test-Path (Join-Path $dir 'second.json')) { try { $inv = ConvertFrom-Json ([IO.File]::ReadAllText((Join-Path $dir 'second.json'))) } catch { } }
    if ($null -ne $inv) {
        Check 'resume invocation uses "exec resume <id>"' ((@($inv.args) -contains 'resume') -and (@($inv.args) -contains 'fake-thread-1')) "args=$(@($inv.args) -join ' ')"
    }
    # The shared DeepSeek cursor must never be resumed by the Codex bridge.
    $r3dir = New-Case 'resume-shared'
    $lab3 = Join-Path $r3dir 'lab'; $null = New-Item -ItemType Directory -Path $lab3 -Force
    $bridgeRoot = Join-Path $lab3 'artifacts\agent-bridge'; $null = New-Item -ItemType Directory -Path $bridgeRoot -Force
    [IO.File]::WriteAllText((Join-Path $bridgeRoot 'last-session.txt'), 'deepseek-session', (New-Object Text.UTF8Encoding($false)))
    $r3 = Invoke-BridgeHost @($bridge, '-TaskFile', (Join-Path $r3dir 'brief.md'), '-WorkDir', $lab3, '-LabRoot', $lab3, '-CodexEntry', $fake, '-Continue', '-ResultJson')
    Check 'a DeepSeek shared cursor is not resumed as Codex (3)' ($r3.exit -eq 3) "exit=$($r3.exit) $($r3.stderr)"
}

if (Test-Only 'batch') {
    $dir = New-Case 'batch'
    $lab = Join-Path $dir 'lab'; $null = New-Item -ItemType Directory -Path $lab -Force
    $tasks = Join-Path $dir 'tasks.json'
    $json = ConvertTo-Json -InputObject @(
        [ordered]@{ id = 'a'; brief = 'first fake task'; labRoot = $lab },
        [ordered]@{ id = 'b'; brief = 'second fake task'; labRoot = $lab }
    ) -Depth 5
    [IO.File]::WriteAllText($tasks, $json, (New-Object Text.UTF8Encoding($false)))
    $r = Invoke-BridgeHost @($batch, '-TasksFile', $tasks, '-WorkDir', $lab, '-BridgeScript', $bridge, '-MaxParallel', '2', '-HostCapSec', '30') @{ ORCH_CODEX_ENTRY = $fake; FAKE_CODEX_MODE = 'healthy' } 60
    $records = @()
    if ($r.stdout.Trim()) { foreach ($line in @($r.stdout -split "`r?`n" | Where-Object { $_.Trim() })) { try { $records += ($line | ConvertFrom-Json) } catch { } } }
    Check 'batch exits 0 and returns two records' ($r.exit -eq 0 -and $records.Count -eq 2) "exit=$($r.exit) count=$($records.Count) $($r.stderr)"
    Check 'batch records identify provider=codex' (@($records | Where-Object { [string]$_.provider -ne 'codex' }).Count -eq 0) "records=$($r.stdout)"
}

if (Test-Only 'safety') {
    $text = ''
    if (Test-Path $bridge) { $text = [IO.File]::ReadAllText($bridge) }
    $eventsText = ''
    $eventsPath = Join-Path $agents 'CodexEvents.ps1'
    if (Test-Path $eventsPath) { $eventsText = [IO.File]::ReadAllText($eventsPath) }
    Check 'the bridge reuses the shared process-tree helper' ($text.Contains('Stop-RunTree') -and $text.Contains('BridgeProcess.ps1'))
    $parentWalk = 'Parent' + 'ProcessId'
    Check 'the bridge never stops by name or walks parent ids' (-not $text.Contains('Stop-Process -Name') -and -not $text.Contains($parentWalk) -and -not $eventsText.Contains($parentWalk))
    Check 'the bridge/events modules never call Get-Process or Stop-Process directly' (-not $text.Contains('Get-Process') -and -not $eventsText.Contains('Get-Process') -and -not $text.Contains('Stop-Process') -and -not $eventsText.Contains('Stop-Process'))
    Check 'the bridge never reads auth.json' (-not ($text -match '(?i)(readalltext|get-content|\[io\.file\]::open)[^\r\n]*auth\.json'))
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Fixtures: $root"
if ($null -ne $script:prevDefault) { $env:ORCH_TEST_DEFAULT_ROOT = $script:prevDefault } else { Remove-Item Env:\ORCH_TEST_DEFAULT_ROOT -ErrorAction SilentlyContinue }
if ($null -ne $script:prevSigmap) { $env:ORCH_TEST_SIGMAP = $script:prevSigmap } else { Remove-Item Env:\ORCH_TEST_SIGMAP -ErrorAction SilentlyContinue }
if ($script:failures -gt 0) { exit 1 }
exit 0
