# Test-ChatConsoleV2.ps1 - Codex root route, mixed-provider feed, media and footer truth.
# Windows PowerShell 5.1 only. Every state/lab path is under this lab's test-state.
[CmdletBinding()]
param([string] $Only = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('v2-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0; $script:failures = 0; $script:case = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" } else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Write-V2Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Read-V2Text([string] $Path) { if ([IO.File]::Exists($Path)) { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) } return '' }
function Write-V2Json([string] $Path, $Object) { Write-V2Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12 -Compress) + "`n") }
function New-V2Case([string] $Name) {
    $script:case++
    $dir = Join-Path $root ('case-' + $script:case + '-' + $Name)
    $state = Join-Path $dir 'state'; $lab = Join-Path $dir 'lab'
    foreach ($p in @($state, $lab, (Join-Path $state 'handoff'), (Join-Path $state 'threads\grandplan'))) { $null = New-Item -ItemType Directory -Path $p -Force }
    Write-V2Text (Join-Path $state 'handoff\grandplan.md') ("## Labs and paths`r`n- lab: $lab`r`n")
    return [pscustomobject]@{ Dir = $dir; State = $state; Lab = $lab }
}
function Add-V2Thread([string] $State, [string] $Name, [string] $From, [string] $Text, [string] $Utc = '', $Extra = $null) {
    $line = [ordered]@{ id = [guid]::NewGuid().ToString(); utc = $(if ($Utc) { $Utc } else { [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ') }); from = $From; route = $From; text = $Text; runDir = ''; sessionId = ''; status = 'done'; ref = ''; sourceId = '' }
    if ($null -ne $Extra) { foreach ($k in $Extra.Keys) { $line[$k] = $Extra[$k] } }
    $path = Join-Path $State ('threads\' + $Name + '\thread.jsonl')
    $dir = [IO.Path]::GetDirectoryName($path); if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    Add-Content -LiteralPath $path -Value (ConvertTo-Json -InputObject $line -Compress -Depth 10) -Encoding UTF8
}
$pngB64 = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII='
function New-V2Png([string] $Path) {
    $dir = [IO.Path]::GetDirectoryName($Path); if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllBytes($Path, [Convert]::FromBase64String($pngB64))
}
function Set-V2Env([hashtable] $Vars) { foreach ($k in $Vars.Keys) { Set-Item -Path ('env:' + $k) -Value ([string]$Vars[$k]) } }
function Clear-V2Env([string[]] $Names) { foreach ($n in $Names) { Remove-Item -Path ('env:' + $n) -ErrorAction SilentlyContinue } }
$envNames = @('ORCH_TEST_THREAD_LAUNCHER', 'ORCH_TEST_THREAD_CLAUDE_LAUNCHER', 'ORCH_TEST_THREAD_CODEX_LAUNCHER', 'ORCH_THREAD_CODEX_BRIDGE_PATH', 'ORCH_TEST_CODEX_SESSIONS_ROOT', 'FAKE_CODEX_CALLS', 'FAKE_CODEX_THREAD_ID', 'FAKE_CODEX_REPLY', 'ORCH_TEST_CHAT_OPS_PROCESS_TABLE', 'ORCH_TEST_BLENDER_COUNT', 'ORCH_TEST_CHAT_MEDIA_REPARSE_PATH')
$saved = @{}; foreach ($n in $envNames) { $saved[$n] = [Environment]::GetEnvironmentVariable($n, 'Process') }
try {

# --- shared fakes -------------------------------------------------------------
$fakeCodex = Join-Path $root 'fake-codex-thread.ps1'
Write-V2Text $fakeCodex @'
param($TaskFile,$LabRoot,$WorkDir,$TimeoutSec,[switch]$ResultJson,$SessionId,[string]$Tier = 'mechanical')
if ($env:FAKE_CODEX_CALLS) { Add-Content -LiteralPath $env:FAKE_CODEX_CALLS -Value ('in=' + $SessionId) }
Start-Sleep -Milliseconds 1500
$runDir = Join-Path $LabRoot ('artifacts\agent-bridge\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runDir -Force
$newId = $env:FAKE_CODEX_THREAD_ID; if (-not $newId) { $newId = 'codex-default' }
$reply = $env:FAKE_CODEX_REPLY; if (-not $reply) { $reply = 'REPLY: fake codex reply' }
[IO.File]::WriteAllText((Join-Path $runDir 'final.txt'), $reply)
$rec = [ordered]@{ provider='codex'; ok=$true; exitCode=0; final=$reply; sessionId=$newId; threadId=$newId; runDir=$runDir; model='fake-model'; usage=@{ total=1 } }
[IO.File]::WriteAllText((Join-Path $runDir 'run.json'), (ConvertTo-Json -InputObject $rec -Compress))
Write-Output ((ConvertTo-Json -InputObject $rec -Compress))
'@
$fakeDs = Join-Path $root 'fake-ds.ps1'
Write-V2Text $fakeDs "param(`$TaskFile,`$LabRoot,`$WorkDir); Add-Content -LiteralPath '$($root)\DS_STARTED' -Value 'x'; exit 0"
$fakeClaude = Join-Path $root 'fake-claude.ps1'
Write-V2Text $fakeClaude "Add-Content -LiteralPath '$($root)\CLAUDE_STARTED' -Value 'x'; '{}'"
Set-V2Env @{ ORCH_TEST_THREAD_CODEX_LAUNCHER = $fakeCodex; ORCH_TEST_THREAD_LAUNCHER = $fakeDs; ORCH_TEST_THREAD_CLAUDE_LAUNCHER = $fakeClaude; FAKE_CODEX_CALLS = (Join-Path $root 'codex-calls.txt') }
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadGrandPlan.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadActions.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadState.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchCodexIndex.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchCodexRollout.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchCodexChat.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatCss.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeHttp.ps1')
function Wait-V2Collected([string] $State, [int] $Want = 1) {
    for ($i = 0; $i -lt 50; $i++) {
        $null = Collect-OrchThreadRuns -Root $State
        $n = @(Read-OrchThreadMessages -Root $State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' }).Count
        if ($n -ge $Want) { return $true }
        Start-Sleep -Milliseconds 150
    }
    return $false
}

if (-not $Only -or $Only -eq 'route') {
    Write-Host '[codex route]'
    $c = New-V2Case 'codex-route'
    Write-V2Text (Join-Path $c.State 'threads\brain.json') ((ConvertTo-Json -InputObject ([ordered]@{ brain='claude'; claudeSession='claude-keep'; codexSession='' }) -Compress))
    $auto = Resolve-OrchThreadRoute -Text '@codex inspect this' -Route 'auto'
    $explicit = Resolve-OrchThreadRoute -Text 'inspect this' -Route 'codex'
    Check 'auto parses @codex and an explicit Codex route stays Codex' ([string]$auto.Route -eq 'codex' -and [string]$explicit.Route -eq 'codex' -and [string]$explicit.Text -eq 'inspect this') "auto=$($auto.Route) explicit=$($explicit.Route)"
    $nonRoot = $null
    try { $null = Send-OrchThreadMessage -Root $c.State -Name 'sys' -Text 'hello' -Route 'codex' } catch { $nonRoot = $_.Exception.Message }
    Check 'a sub-chat cannot silently use the Codex root route' (-not [string]::IsNullOrWhiteSpace($nonRoot) -and $nonRoot -match 'codex route') "error=$nonRoot"
    $bridge = Get-OrchThreadCodexLaunchInfo -Root $c.State
    Check 'the exact fake Codex bridge is selected' ([string]$bridge.path -eq $fakeCodex -and [bool]$bridge.exists) "path=$($bridge.path)"
    $env:FAKE_CODEX_THREAD_ID = 'codex-A'
    $env:FAKE_CODEX_REPLY = 'REPLY: codex route answer one'
    $sent = Send-OrchThreadMessage -Root $c.State -Name 'grandplan' -Text 'codex route hello' -Route 'codex'
    $pending = @(Get-OrchThreadPendingFiles -Root $c.State -Name 'grandplan')
    $pend = $null; if ($pending.Count -eq 1) { $pend = Read-OrchThreadPending $pending[0] }
    Check 'the Codex turn launches through the bridge and records a provider-correct pending' ([bool]$sent.ok -and [string]$sent.provider -eq 'codex' -and $null -ne $pend -and [string]$pend.route -eq 'codex' -and [string]$pend.provider -eq 'codex' -and -not [string]::IsNullOrWhiteSpace([string]$pend.startedLowerBoundUtc) -and (-not [string]::IsNullOrWhiteSpace([string]$pend.processCreationUtc) -or -not [string]::IsNullOrWhiteSpace([string]$pend.processStartTicks)) -and [string]$pend.processMarker -eq 'fake-codex-thread.ps1' -and -not [string]::IsNullOrWhiteSpace([string]$pend.processExpectedPath)) "status=$($sent.status) route=$($pend.route) lower=$($pend.startedLowerBoundUtc) creation=$($pend.processCreationUtc) ticks=$($pend.processStartTicks)"
    Check 'the first turn carries no fabricated Codex session' ([string]$pend.sessionId -eq '') "session=$($pend.sessionId)"
    $rowInfo = New-OrchThreadRowInfo -Root $c.State -Name 'grandplan' -Row $null
    Check 'the pending row carries Codex without claiming an unproven process is running' ([string]$rowInfo.carrier -eq 'codex' -and [bool]$rowInfo.pending -and [string]$rowInfo.state -ne 'working') "carrier=$($rowInfo.carrier) state=$($rowInfo.state)"
    $got = Wait-V2Collected $c.State 1
    $msgs = @(Read-OrchThreadMessages -Root $c.State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' })
    $brain = Get-OrchThreadBrain -Root $c.State
    Check 'the collected reply is Codex, not DeepSeek/Claude' ($got -and $msgs.Count -eq 1 -and [string]$msgs[0].route -eq 'codex' -and [string]$msgs[0].sessionId -eq 'codex-A' -and [string]$msgs[0].text -eq 'codex route answer one' -and [int]$msgs[0].usage.total -eq 1 -and [string]$msgs[0].model -eq 'fake-model') "count=$($msgs.Count) route=$($msgs[0].route) session=$($msgs[0].sessionId)"
    Check 'Codex session is stored separately and Claude session is preserved' ([string]$brain.codexSession -eq 'codex-A' -and [string]$brain.claudeSession -eq 'claude-keep') "codex=$($brain.codexSession) claude=$($brain.claudeSession)"
    $env:FAKE_CODEX_THREAD_ID = 'codex-B'
    $sent2 = Send-OrchThreadMessage -Root $c.State -Name 'grandplan' -Text 'codex route hello again' -Route 'codex'
    $null = Wait-V2Collected $c.State 2
    $calls = @(); if ([IO.File]::Exists($env:FAKE_CODEX_CALLS)) { $calls = @([IO.File]::ReadAllLines($env:FAKE_CODEX_CALLS) | Where-Object { $_ }) }
    $brain2 = Get-OrchThreadBrain -Root $c.State
    Check 'the second Codex turn resumes the Codex session, not another provider session' ($calls.Count -ge 2 -and $calls[$calls.Count - 1] -eq 'in=codex-A' -and [string]$brain2.codexSession -eq 'codex-B') "calls=$($calls -join ',') codex=$($brain2.codexSession)"
    Check 'DeepSeek and Claude launchers were never started' (-not [IO.File]::Exists((Join-Path $root 'DS_STARTED')) -and -not [IO.File]::Exists((Join-Path $root 'CLAUDE_STARTED'))) ''
    Clear-Item -Path env:ORCH_TEST_THREAD_CODEX_LAUNCHER
    $defaultBridge = Get-OrchThreadCodexBridgePath -Root $c.State
    $liveBridge = Get-OrchThreadCodexBridgePath -Root 'A:\Zombera\artifacts\orch'
    Check 'a test-state root with no fake seam refuses the real Codex bridge' ([string]::IsNullOrWhiteSpace($defaultBridge) -and $liveBridge -match 'scripts\\agents\\Invoke-Codex\.ps1$') "test=$defaultBridge live=$liveBridge"
    $counter = Join-Path $root 'real-bridge-counter.txt'
    $realFake = Join-Path $root 'real-shaped-bridge.ps1'
    Write-V2Text $realFake ("param(`$TaskFile,`$LabRoot); Add-Content -LiteralPath '$counter' -Value 'started'")
    Set-V2Env @{ ORCH_THREAD_CODEX_BRIDGE_PATH = $realFake }
    $refused = $null
    try { $null = Invoke-OrchThreadCodex -Root $c.State -Name 'grandplan' -TaskFile (Join-Path $c.State 'threads\grandplan\turn-x.md') -Lab $c.Lab } catch { $refused = $_.Exception.Message }
    Clear-Item -Path env:ORCH_THREAD_CODEX_BRIDGE_PATH
    Check 'a missing test fake refuses before the real-shaped bridge can start' (-not [string]::IsNullOrWhiteSpace($refused) -and $refused -match 'no Codex launcher seam' -and -not [IO.File]::Exists($counter)) "error=$refused counter=$([IO.File]::Exists($counter))"
    Set-V2Env @{ ORCH_TEST_THREAD_CODEX_LAUNCHER = $fakeCodex }
    $held = New-V2Case 'codex-held'
    Write-V2Text (Join-Path $held.State 'events.jsonl') ((ConvertTo-Json -InputObject ([ordered]@{ seq=1; utc='2026-01-01T00:00:00.000Z'; actor='user'; cmd='hold.set'; name='bridge-launch'; reason='fixture hold' }) -Compress) + "`n")
    $callsBefore = @([IO.File]::ReadAllLines($env:FAKE_CODEX_CALLS)).Count
    $h = Send-OrchThreadMessage -Root $held.State -Name 'grandplan' -Text 'held codex' -Route 'codex'
    $callsAfter = @([IO.File]::ReadAllLines($env:FAKE_CODEX_CALLS)).Count
    Check 'a bridge-launch hold refuses Codex honestly and starts nothing' ([string]$h.status -eq 'held' -and $callsAfter -eq $callsBefore -and @(Get-OrchThreadPendingFiles -Root $held.State -Name 'grandplan').Count -eq 0) "status=$($h.status) calls=$callsBefore/$callsAfter"
}

if (-not $Only -or $Only -eq 'collector') {
    Write-Host '[collector result validation]'
    function New-V2Run($Case, [string] $Name, [string] $Json, [string] $FinalText, [string] $MessageId = '') {
        $runDir = Join-Path $Case.Lab ('artifacts\agent-bridge\' + $Name)
        $null = New-Item -ItemType Directory -Path $runDir -Force
        Write-V2Text (Join-Path $runDir 'run.json') $Json
        Write-V2Text (Join-Path $runDir 'final.txt') $FinalText
        $record = [ordered]@{
            messageId = $MessageId; name = 'grandplan'; text = 'collector fixture'; taskFile = (Join-Path $Case.State 'threads\grandplan\turn-collect.md')
            lab = $Case.Lab; pid = 0; stdoutPath = ''; stderrPath = ''; startedUtc = (Get-Date).ToUniversalTime().ToString('o')
            route = 'codex'; provider = 'codex'; runDir = $runDir; sessionId = ''
        }
        $null = Write-OrchThreadPending -Root $Case.State -Name 'grandplan' -Record $record
    }
    $bad = New-V2Case 'collector-bad'
    $actionText = 'REPLY: this failed turn must not run {"actions":[{"action":"thread-send","name":"sys","text":"ACTION_MUST_NOT_RUN"}]}'
    New-V2Run $bad 'bad-run' ((ConvertTo-Json -InputObject ([ordered]@{ provider='codex'; ok=$false; exitCode=1; final=$actionText; runDir=(Join-Path $bad.Lab 'artifacts\agent-bridge\bad-run') }) -Compress)) $actionText 'bad-1'
    $null = Collect-OrchThreadRuns -Root $bad.State
    $badGp = @(Read-OrchThreadMessages -Root $bad.State -Name 'grandplan')
    $badSys = @(); if (Test-Path (Join-Path $bad.State 'threads\sys\thread.jsonl')) { $badSys = @(Read-OrchThreadMessages -Root $bad.State -Name 'sys') }
    Check 'a failed Codex result with an action-looking final is not a reply or action' (@($badGp | Where-Object { [string]$_.from -eq 'codex' }).Count -eq 0 -and @($badGp | Where-Object { [string]$_.text -match 'failed' }).Count -ge 1 -and $badSys.Count -eq 0) "gp=$($badGp.Count) sys=$($badSys.Count)"
    $timeout = New-V2Case 'collector-timeout'
    New-V2Run $timeout 'timeout-run' ((ConvertTo-Json -InputObject ([ordered]@{ provider='codex'; ok=$true; exitCode=0; timedOut=$true; final='REPLY: timed out partial' }) -Compress)) 'REPLY: timed out partial' 'timeout-1'
    $null = Collect-OrchThreadRuns -Root $timeout.State
    Check 'a timed-out Codex result never becomes success' (@(Read-OrchThreadMessages -Root $timeout.State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' }).Count -eq 0 -and
        @(Read-OrchThreadMessages -Root $timeout.State -Name 'grandplan' | Where-Object { [string]$_.text -match 'timedOut' }).Count -ge 1) ''
    $guard = New-V2Case 'collector-guard'
    New-V2Run $guard 'guard-run' ((ConvertTo-Json -InputObject ([ordered]@{ provider='codex'; ok=$true; exitCode=0; slotGuard=[ordered]@{ tripped=$true }; final='REPLY: guard partial' }) -Compress -Depth 8)) 'REPLY: guard partial' 'guard-1'
    $null = Collect-OrchThreadRuns -Root $guard.State
    Check 'a guard-tripped Codex result never becomes success' (@(Read-OrchThreadMessages -Root $guard.State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' }).Count -eq 0) ''
    $noOk = New-V2Case 'collector-no-ok'
    New-V2Run $noOk 'no-ok-run' ((ConvertTo-Json -InputObject ([ordered]@{ provider='codex'; final='REPLY: missing ok {"actions":[{"action":"thread-send","name":"sys","text":"NO_OK_ACTION"}]}' }) -Compress)) 'REPLY: missing ok {"actions":[{"action":"thread-send","name":"sys","text":"NO_OK_ACTION"}]}' 'no-ok-1'
    $null = Collect-OrchThreadRuns -Root $noOk.State
    $noExit = New-V2Case 'collector-no-exit'
    New-V2Run $noExit 'no-exit-run' ((ConvertTo-Json -InputObject ([ordered]@{ provider='codex'; ok=$true; final='REPLY: missing exitCode {"actions":[{"action":"thread-send","name":"sys","text":"NO_EXIT_ACTION"}]}' }) -Compress)) 'REPLY: missing exitCode {"actions":[{"action":"thread-send","name":"sys","text":"NO_EXIT_ACTION"}]}' 'no-exit-1'
    $null = Collect-OrchThreadRuns -Root $noExit.State
    $noOkSys = @(); if (Test-Path (Join-Path $noOk.State 'threads\sys\thread.jsonl')) { $noOkSys = @(Read-OrchThreadMessages -Root $noOk.State -Name 'sys') }
    $noExitSys = @(); if (Test-Path (Join-Path $noExit.State 'threads\sys\thread.jsonl')) { $noExitSys = @(Read-OrchThreadMessages -Root $noExit.State -Name 'sys') }
    Check 'Codex requires explicit ok=true and exitCode=0, not just a final' (
        @(Read-OrchThreadMessages -Root $noOk.State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' }).Count -eq 0 -and
        @(Read-OrchThreadMessages -Root $noExit.State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' }).Count -eq 0 -and
        $noOkSys.Count -eq 0 -and $noExitSys.Count -eq 0) ''
    $good = New-V2Case 'collector-good'
    Write-V2Text (Join-Path $good.State 'orchestrator.json') ((ConvertTo-Json -InputObject ([ordered]@{ mode='deepseek'; since='2026-01-01T00:00:00.000Z'; by='test' }) -Compress))
    $goodShot = Join-Path $good.State 'artifacts\reply-shot.png'; New-V2Png $goodShot
    $longTail = 'LONG_FINAL_AFTER_600_' + ('x' * 700)
    $longFinal = 'REPLY: successful long answer ' + $longTail + ' ![reply shot](' + $goodShot + ') {"actions":[{"action":"thread-send","name":"sys","text":"ACTION_DID_RUN"}]}'
    New-V2Run $good 'good-run' ((ConvertTo-Json -InputObject ([ordered]@{ provider='codex'; ok=$true; exitCode=0; final='REPLY: preview only'; runDir=(Join-Path $good.Lab 'artifacts\agent-bridge\good-run'); sessionId='codex-good'; model='fake-model'; usage=[ordered]@{ total=9 } }) -Compress -Depth 8)) $longFinal 'good-1'
    $null = Collect-OrchThreadRuns -Root $good.State
    $goodGp = @(Read-OrchThreadMessages -Root $good.State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' })
    $goodSys = @(); if (Test-Path (Join-Path $good.State 'threads\sys\thread.jsonl')) { $goodSys = @(Read-OrchThreadMessages -Root $good.State -Name 'sys') }
    Check 'a successful Codex long final.txt is used past the 600-char record preview' ($goodGp.Count -eq 1 -and [string]$goodGp[0].text -match 'LONG_FINAL_AFTER_600' -and [string]$goodGp[0].sessionId -eq 'codex-good' -and [int]$goodGp[0].usage.total -eq 9) "gp=$($goodGp.Count) len=$(([string]$goodGp[0].text).Length)"
    Check 'the full action block beyond 600 chars still runs once' ($goodSys.Count -eq 1 -and [string]$goodSys[0].text -match 'ACTION_DID_RUN') "sys=$($goodSys.Count)"
    $goodMedia = @($goodGp[0].media)
    Check 'a visible DeepSeek reply artifact link is staged through the same media pipeline' ($goodMedia.Count -ge 1 -and [string]$goodMedia[0].id -match '^[a-f0-9]{64}$' -and [string]$goodMedia[0].sourceKind -eq 'assistant-artifact') "media=$($goodMedia.Count)"
    # A live unverified turn is not a terminal failure: keep it pending until a terminal
    # bridge record arrives, then collect exactly once.
    $live = New-V2Case 'collector-live-no-identity'
    $liveRun = Join-Path $live.Lab 'artifacts\agent-bridge\live-no-id'; $null = New-Item -ItemType Directory -Path $liveRun -Force
    $sleeper = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList '-NoProfile -Command "Start-Sleep -Seconds 5"' -PassThru -WindowStyle Hidden
    $livePending = [ordered]@{ messageId='live-no-id'; name='grandplan'; text='live unverified'; lab=$live.Lab; pid=$sleeper.Id; stdoutPath=''; stderrPath=''; startedUtc=(Get-Date).ToUniversalTime().ToString('o'); route='codex'; provider='codex'; runDir=$liveRun }
    $null = Write-OrchThreadPending -Root $live.State -Name 'grandplan' -Record $livePending
    $null = Collect-OrchThreadRuns -Root $live.State
    $liveGp1 = @(Read-OrchThreadMessages -Root $live.State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' })
    $livePendingCount = @(Get-OrchThreadPendingFiles -Root $live.State -Name 'grandplan').Count
    Check 'a live turn without creation proof stays pending, not failed or replied' ($liveGp1.Count -eq 0 -and $livePendingCount -eq 1) "replies=$($liveGp1.Count) pending=$livePendingCount"
    Write-V2Text (Join-Path $liveRun 'run.json') ((ConvertTo-Json -InputObject ([ordered]@{ provider='codex'; ok=$true; exitCode=0; final='REPLY: terminal now'; runDir=$liveRun; sessionId='live-terminal' }) -Compress))
    Write-V2Text (Join-Path $liveRun 'final.txt') 'REPLY: terminal now'
    $null = Collect-OrchThreadRuns -Root $live.State
    $liveGp2 = @(Read-OrchThreadMessages -Root $live.State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' })
    Check 'the terminal successful record is then collected once' ($liveGp2.Count -eq 1 -and [string]$liveGp2[0].text -eq 'terminal now' -and @(Get-OrchThreadPendingFiles -Root $live.State -Name 'grandplan').Count -eq 0) "replies=$($liveGp2.Count)"
    # A previous successful run in the same lab must never be attached to a current
    # pending with no explicit runDir/terminal record.
    $twoRun = New-V2Case 'collector-two-runs'
    $prevRun = Join-Path $twoRun.Lab 'artifacts\agent-bridge\previous-success'; $null = New-Item -ItemType Directory -Path $prevRun -Force
    Write-V2Text (Join-Path $prevRun 'run.json') ((ConvertTo-Json -InputObject ([ordered]@{ provider='codex'; ok=$true; exitCode=0; final='REPLY: previous success {"actions":[{"action":"thread-send","name":"sys","text":"PREV_ACTION"}]}'; runDir=$prevRun; sessionId='prev' }) -Compress))
    Write-V2Text (Join-Path $prevRun 'final.txt') 'REPLY: previous success {"actions":[{"action":"thread-send","name":"sys","text":"PREV_ACTION"}]}'
    $curRun = Join-Path $twoRun.Lab 'artifacts\agent-bridge\current-no-result'; $null = New-Item -ItemType Directory -Path $curRun -Force
    $twoPending = [ordered]@{ messageId='current-dead'; name='grandplan'; text='current dead'; lab=$twoRun.Lab; pid=0; stdoutPath=''; stderrPath=''; startedUtc=(Get-Date).ToUniversalTime().ToString('o'); route='codex'; provider='codex'; runDir='' }
    $null = Write-OrchThreadPending -Root $twoRun.State -Name 'grandplan' -Record $twoPending
    $null = Collect-OrchThreadRuns -Root $twoRun.State
    $twoGp = @(Read-OrchThreadMessages -Root $twoRun.State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' })
    $twoSys = @(); if (Test-Path (Join-Path $twoRun.State 'threads\sys\thread.jsonl')) { $twoSys = @(Read-OrchThreadMessages -Root $twoRun.State -Name 'sys') }
    Check 'a previous successful run is not attached to a current dead pending' ($twoGp.Count -eq 0 -and $twoSys.Count -eq 0) "replies=$($twoGp.Count) sys=$($twoSys.Count)"
    # Codex summary-only terminal evidence is not native strict success.
    $sumRun = New-V2Case 'collector-codex-summary'
    $sumDir = Join-Path $sumRun.Lab 'artifacts\agent-bridge\summary-only'; $null = New-Item -ItemType Directory -Path $sumDir -Force
    Write-V2Text (Join-Path $sumDir 'summary.txt') 'exit: 0'
    Write-V2Text (Join-Path $sumDir 'final.txt') 'REPLY: summary only {"actions":[{"action":"thread-send","name":"sys","text":"SUMMARY_ACTION"}]}'
    $sumPending = [ordered]@{ messageId='summary-only'; name='grandplan'; text='summary only'; lab=$sumRun.Lab; pid=0; stdoutPath=''; stderrPath=''; startedUtc=(Get-Date).ToUniversalTime().ToString('o'); route='codex'; provider='codex'; runDir=$sumDir }
    $null = Write-OrchThreadPending -Root $sumRun.State -Name 'grandplan' -Record $sumPending
    $null = Collect-OrchThreadRuns -Root $sumRun.State
    $sumGp = @(Read-OrchThreadMessages -Root $sumRun.State -Name 'grandplan' | Where-Object { [string]$_.from -eq 'codex' })
    $sumSys = @(); if (Test-Path (Join-Path $sumRun.State 'threads\sys\thread.jsonl')) { $sumSys = @(Read-OrchThreadMessages -Root $sumRun.State -Name 'sys') }
    Check 'Codex summary-only evidence is not accepted without native ok/exitCode' ($sumGp.Count -eq 0 -and $sumSys.Count -eq 0) "replies=$($sumGp.Count) sys=$($sumSys.Count)"
}

if (-not $Only -or $Only -eq 'feed') {
    Write-Host '[mixed-provider feed]'
    $f = New-V2Case 'feed'
    New-V2Png (Join-Path $f.State 'artifacts\shot.png')
    $media = @([ordered]@{ id = ('a' * 64); kind='image'; placeholder=$false; mime='image/png'; bytes=68; alt='fixture shot'; caption='fixture shot'; source='codex-desktop'; sourceKind='assistant-artifact' })
    Add-V2Thread $f.State 'deep-chat' 'deepseek' 'DEEPSEEK_VISIBLE_UPDATE'
    Add-V2Thread $f.State 'claude-chat' 'claude' 'CLAUDE_VISIBLE_UPDATE'
    Add-V2Thread $f.State 'codex-chat' 'codex' 'ANALYSIS_CANARY' '' @{ channel='analysis'; recipient=''; final=$false }
    Add-V2Thread $f.State 'codex-chat' 'codex' 'TOOL_RECIPIENT_CANARY' '' @{ channel='public'; recipient='tool'; final=$false }
    Add-V2Thread $f.State 'codex-chat' 'codex' 'CODEX_PUBLIC_UPDATE' '' @{ channel='commentary'; recipient='user'; final=$false; media=$media }
    Add-V2Thread $f.State 'codex-chat' 'codex' '' '' @{ channel='public'; recipient='user'; final=$false; media=$media }
    Add-V2Thread $f.State 'codex-chat' 'codex' 'CODEX_FINAL_UPDATE' '' @{ channel=''; recipient=''; final=$true }
    $one = Update-OrchGrandPlanThread -Root $f.State
    $gp = @(Read-OrchThreadMessages -Root $f.State -Name 'grandplan')
    $feed = @($gp | Where-Object { [string]$_.kind -eq 'feed' })
    $providers = @($feed | ForEach-Object { [string]$_.provider } | Sort-Object -Unique)
    $text = ($feed | ForEach-Object { [string]$_.text }) -join "`n"
    $mediaHits = @($feed | ForEach-Object { @($_.media) } | Where-Object { $_ })
    Check 'DeepSeek, Claude and Codex visible updates reach the root feed' ($feed.Count -eq 5 -and ($providers -join ',') -eq 'claude,codex,deepseek' -and $text -match 'DEEPSEEK_VISIBLE_UPDATE' -and $text -match 'CLAUDE_VISIBLE_UPDATE' -and $text -match 'CODEX_PUBLIC_UPDATE' -and $text -match 'CODEX_FINAL_UPDATE') "feed=$($feed.Count) providers=$($providers -join ',')"
    Check 'an image-only public Codex update reaches the feed before and after refresh' (@($feed | Where-Object { [string]$_.provider -eq 'codex' -and @($_.media).Count -gt 0 -and [string]$_.text -notmatch 'CODEX_PUBLIC_UPDATE' }).Count -ge 1) ''
    Check 'analysis, tool-recipient and private canaries never reach the feed' ($text -notmatch 'ANALYSIS_CANARY' -and $text -notmatch 'TOOL_RECIPIENT_CANARY') ''
    Check 'feed messages carry provider, source chat and real UTC' (@($feed | Where-Object { [string]$_.provider -and [string]$_.sourceChat -and [string]$_.sourceUtc }).Count -eq 5) ''
    Check 'the public Codex image metadata is carried into the feed' ($mediaHits.Count -ge 1 -and [string]$mediaHits[0].id -eq ('a' * 64) -and [string]$mediaHits[0].alt -eq 'fixture shot') "media=$($mediaHits.Count)"
    $events = @(); if ([IO.File]::Exists((Join-Path $f.State 'events.jsonl'))) { $events = @(Get-Content (Join-Path $f.State 'events.jsonl') | ForEach-Object { $_ | ConvertFrom-Json }) }
    Check 'the feed does not turn agent text or images into user.say/approval' (@($events | Where-Object { [string]$_.cmd -eq 'user.say' }).Count -eq 0 -and @($gp | Where-Object { [string]$_.from -eq 'user' }).Count -eq 0) ''
    $two = Update-OrchGrandPlanThread -Root $f.State
    Check 'a second feed pass posts nothing and keeps stable sourceId dedupe' ([int]$two.feed -eq 0 -and @(Read-OrchThreadMessages -Root $f.State -Name 'grandplan').Count -eq $gp.Count) "feed=$($two.feed)"
    # Actual desktop adapter -> owner hook: real row.messages, no local Codex thread.
    $df = New-V2Case 'desktop-owner'
    $desktopRow = [pscustomobject]@{
        name='codex-desktop-feed'; title='Desktop Codex'; carrier='codex'; sessionId='desk-sess-1'
        cwd='A:\Zombera'; isArchived=$false
        messages=@([ordered]@{ id='dm1'; from='codex'; text='DESKTOP_OWNER_UPDATE'; utc='2026-11-07T06:00:00Z'; channel='commentary'; recipient='user'; final=$false; media=$media })
    }
    $script:desktopRows = @($desktopRow)
    function Get-OrchThreadRows { param([string] $Root) return @($script:desktopRows) }
    $dOne = Update-OrchGrandPlanThread -Root $df.State
    $dGp = @(Read-OrchThreadMessages -Root $df.State -Name 'grandplan' | Where-Object { [string]$_.sourceId -like 'desktop:*' })
    $dTwo = Update-OrchGrandPlanThread -Root $df.State
    $dCursor = Read-OrchGrandPlanCursor $df.State
    Check 'the desktop adapter appends one actual owner-hook update with provenance' ([int]$dOne.desktopFeed -eq 1 -and $dGp.Count -eq 1 -and [string]$dGp[0].text -match 'DESKTOP_OWNER_UPDATE' -and [string]$dGp[0].provider -eq 'codex' -and [string]$dGp[0].sourceChat -eq 'codex-desktop-feed' -and @($dGp[0].media).Count -ge 1) "feed=$($dOne.desktopFeed) rows=$($dGp.Count)"
    Check 'the desktop cursor is persisted after Add and a second pass posts nothing' ([int]$dTwo.desktopFeed -eq 0 -and $null -ne $dCursor.feed.PSObject.Properties['desktop:desk-sess-1']) ''
    # Adapter failure must preserve the existing desktop/local cursor namespace and not
    # persist a reset. A subsequent successful pass still appends once.
    $dfFail = New-V2Case 'desktop-owner-fail'
    Write-V2Json (Join-Path $dfFail.State 'threads\grandplan\cursor.json') ([ordered]@{ lastEventSeq=0; feed=[ordered]@{ 'local-chat'='m1'; 'desktop:old'='dm-old' } })
    $origDesktop = (Get-Item Function:\Get-OrchGrandPlanDesktopFeedCandidates).ScriptBlock
    function Get-OrchGrandPlanDesktopFeedCandidates { param($Root,$Rows,$Cursor) throw 'fixture adapter failure' }
    $fOne = Update-OrchGrandPlanThread -Root $dfFail.State
    $failCursor = Read-OrchGrandPlanCursor $dfFail.State
    Check 'an adapter failure preserves local and desktop cursor keys' ($null -ne $fOne.desktopFeedError -and $null -ne $failCursor.feed.PSObject.Properties['local-chat'] -and $null -ne $failCursor.feed.PSObject.Properties['desktop:old']) ''
    Set-Item Function:\Get-OrchGrandPlanDesktopFeedCandidates -Value $origDesktop
    $fTwo = Update-OrchGrandPlanThread -Root $dfFail.State
    $okCursor = Read-OrchGrandPlanCursor $dfFail.State
    $dfFailPosts = @(Read-OrchThreadMessages -Root $dfFail.State -Name 'grandplan' | Where-Object { [string]$_.sourceId -like 'desktop:desk-sess-1:*' })
    Check 'the next successful desktop pass appends once and keeps both namespaces' ([int]$fTwo.desktopFeed -eq 1 -and $dfFailPosts.Count -eq 1 -and $null -ne $okCursor.feed.PSObject.Properties['local-chat'] -and $null -ne $okCursor.feed.PSObject.Properties['desktop:old'] -and $null -ne $okCursor.feed.PSObject.Properties['desktop:desk-sess-1']) ''
    Remove-Item Function:\Get-OrchThreadRows -ErrorAction SilentlyContinue
}

if (-not $Only -or $Only -eq 'media') {
    Write-Host '[media reader/cache/render]'
    $m = New-V2Case 'media'
    $shot = Join-Path $m.State 'artifacts\final-shot.png'
    New-V2Png $shot
    $rollout = Join-Path $m.Dir 'rollout.jsonl'
    $userText = 'please look at this'
    $assistantText = 'Here is the final shot ![final shot](' + $shot + ')'
    $lines = @(
        (ConvertTo-Json -InputObject ([ordered]@{ timestamp='2026-01-01T00:00:00.000Z'; type='session_meta'; payload=[ordered]@{ id='roll-1'; cwd='A:\Zombera' } }) -Compress -Depth 8),
        (ConvertTo-Json -InputObject ([ordered]@{ timestamp='2026-01-01T00:00:01.000Z'; type='response_item'; payload=[ordered]@{ type='message'; id='u1'; role='user'; content=@([ordered]@{ type='input_text'; text=$userText }, [ordered]@{ type='input_image'; image_url=('data:image/png;base64,' + $pngB64) }) } }) -Compress -Depth 12),
        (ConvertTo-Json -InputObject ([ordered]@{ timestamp='2026-01-01T00:00:02.000Z'; type='response_item'; payload=[ordered]@{ type='message'; id='a1'; role='assistant'; channel='commentary'; content=@([ordered]@{ type='output_text'; text=$assistantText }) } }) -Compress -Depth 12),
        (ConvertTo-Json -InputObject ([ordered]@{ timestamp='2026-01-01T00:00:03.000Z'; type='event_msg'; payload=[ordered]@{ type='task_complete'; last_agent_message=$assistantText } }) -Compress -Depth 8)
    )
    Write-V2Text $rollout (($lines -join "`n") + "`n")
    $read = Read-OrchCodexRollout -Path $rollout -RepoPrefix 'A:\Zombera' -MediaRoot $m.State
    $allMedia = @($read.record.messages | ForEach-Object { @($_.media) } | Where-Object { $_ })
    $metaFiles = @(Get-ChildItem -LiteralPath (Join-Path $m.State 'media\chat\meta') -File -ErrorAction SilentlyContinue)
    $cacheJson = ConvertTo-Json -InputObject $read.record -Depth 12 -Compress
    $uniqueIds = @($allMedia | ForEach-Object { [string]$_.id } | Sort-Object -Unique)
    Check 'in-project Codex user attachments and final artifact links become staged media' ($read.ok -and $allMedia.Count -eq 2 -and $uniqueIds.Count -ge 1 -and $metaFiles.Count -eq $uniqueIds.Count) "media=$($allMedia.Count) meta=$($metaFiles.Count)"
    Check 'media provenance, alt and caption survive with no base64 in the cache record' ($cacheJson -notmatch 'data:image' -and @($allMedia | Where-Object { [string]$_.sourceKind }).Count -eq 2 -and @($allMedia | Where-Object { [string]$_.alt -eq 'final shot' }).Count -ge 1) ''
    $id = [string]$allMedia[0].id
    $blob = Read-OrchChatMediaBlob -Root $m.State -Id $id
    Check 'a staged image is served from its opaque content hash' ([bool]$blob.ok -and [string]$blob.mime -eq 'image/png' -and [long]$blob.length -gt 0) "ok=$($blob.ok) mime=$($blob.mime)"
    $blobPath = Join-Path $m.State ('media\chat\blobs\' + $id + '.' + [string](ConvertFrom-Json (Read-V2Text (Join-Path $m.State ('media\chat\meta\' + $id + '.json')))).ext)
    $env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH = $blobPath
    $linkedRead = Read-OrchChatMediaBlob -Root $m.State -Id $id
    $env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH = $shot
    $linkedImport = Save-OrchChatMediaPath -Root $m.State -Path $shot -UserAttachment
    Remove-Item -Path env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH -ErrorAction SilentlyContinue
    Check 'a leaf reparse/symlink image is rejected on both import and read' (-not [bool]$linkedRead.ok -and $null -eq $linkedImport) "read=$($linkedRead.ok) import=$($null -ne $linkedImport)"
    $env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH = (Join-Path $m.State 'media')
    $junctionRead = Read-OrchChatMediaBlob -Root $m.State -Id $id
    Remove-Item -Path env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH -ErrorAction SilentlyContinue
    Check 'an ancestor junction under the state media root is rejected on read' (-not [bool]$junctionRead.ok) "ok=$($junctionRead.ok)"
    # Real directory junction fixture (no symlink privilege needed): import and GET must
    # both refuse a <StateRoot>\media junction, and staging must not write through it.
    $j = New-V2Case 'media-junction'
    $outside = Join-Path $j.Dir 'outside'; $outsideChat = Join-Path $outside 'chat'
    $null = New-Item -ItemType Directory -Path (Join-Path $outsideChat 'blobs') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $outsideChat 'meta') -Force
    $link = Join-Path $j.State 'media'
    $mk = & cmd.exe /c mklink /J $link $outside 2>&1
    $junctionOk = ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $link))
    if ($junctionOk) {
        $jBytes = [Convert]::FromBase64String($pngB64)
        $sha = [Security.Cryptography.SHA256]::Create(); try { $jId = ([BitConverter]::ToString($sha.ComputeHash($jBytes))).Replace('-', '').ToLowerInvariant() } finally { $sha.Dispose() }
        [IO.File]::WriteAllBytes((Join-Path $outsideChat ('blobs\' + $jId + '.png')), $jBytes)
        Write-V2Json (Join-Path $outsideChat ('meta\' + $jId + '.json')) ([ordered]@{ id=$jId; mime='image/png'; ext='png'; bytes=[long]$jBytes.Length; alt='j'; caption=''; source='j'; sourceKind='j' })
        New-V2Png (Join-Path $j.State 'media\chat\import.png')
        $jImport = Save-OrchChatMediaPath -Root $j.State -Path (Join-Path $j.State 'media\chat\import.png') -UserAttachment
        $jRead = Read-OrchChatMediaBlob -Root $j.State -Id $jId
        $outsideBefore = @(Get-ChildItem -LiteralPath (Join-Path $outsideChat 'blobs') -File -ErrorAction SilentlyContinue).Count
        $jStage = Save-OrchChatMediaBytes -Root $j.State -Bytes $jBytes -Alt 'junction stage'
        $outsideAfter = @(Get-ChildItem -LiteralPath (Join-Path $outsideChat 'blobs') -File -ErrorAction SilentlyContinue).Count
        Check 'a real <StateRoot>\media junction is refused on import, GET and staging' ($null -eq $jImport -and -not [bool]$jRead.ok -and $jStage.placeholder -eq $true -and $jStage.reason -eq 'stage-blocked' -and $outsideAfter -eq $outsideBefore) "import=$($null -ne $jImport) read=$($jRead.ok) stage=$($jStage.reason) blobs=$outsideBefore/$outsideAfter"
    } else {
        $env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH = $link
        $jImport = Save-OrchChatMediaPath -Root $j.State -Path (Join-Path $j.State 'media\chat\import.png') -UserAttachment
        $jStage = Save-OrchChatMediaBytes -Root $j.State -Bytes ([Convert]::FromBase64String($pngB64)) -Alt 'junction seam'
        Remove-Item -Path env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH -ErrorAction SilentlyContinue
        Check 'a controlled media-directory junction seam is refused on import and staging' ($null -eq $jImport -and $jStage.placeholder -eq $true -and $jStage.reason -eq 'stage-blocked') "import=$($null -ne $jImport) stage=$($jStage.reason)"
    }
    # Bound the count before decoding/importing: six parts may stage at most four.
    $over = New-V2Case 'media-over'
    $basePng = [Convert]::FromBase64String($pngB64)
    $overContent = @()
    for ($i = 0; $i -lt 6; $i++) {
        $bytes = New-Object byte[] ($basePng.Length + 1)
        [Array]::Copy($basePng, $bytes, $basePng.Length)
        $bytes[$basePng.Length] = [byte](40 + $i)
        $overContent += [ordered]@{ type = 'input_image'; image_url = ('data:image/png;base64,' + [Convert]::ToBase64String($bytes)); alt = ('over ' + $i) }
    }
    $overPath = Join-Path $over.Dir 'over.jsonl'
    Write-V2Text $overPath (((ConvertTo-Json -InputObject ([ordered]@{ timestamp='2026-01-01T00:00:00.000Z'; type='session_meta'; payload=[ordered]@{ cwd='A:\Zombera' } }) -Compress -Depth 8)) + "`n" + ((ConvertTo-Json -InputObject ([ordered]@{ timestamp='2026-01-01T00:00:01.000Z'; type='response_item'; payload=[ordered]@{ type='message'; id='u-over'; role='user'; content=$overContent } }) -Compress -Depth 12)) + "`n")
    $overRead = Read-OrchCodexRollout -Path $overPath -RepoPrefix 'A:\Zombera' -MediaRoot $over.State
    $overMedia = @($overRead.record.messages | ForEach-Object { @($_.media) } | Where-Object { $_ })
    $overMeta = @(Get-ChildItem -LiteralPath (Join-Path $over.State 'media\chat\meta') -File -ErrorAction SilentlyContinue)
    $unused = 0
    for ($i = 4; $i -lt 6; $i++) {
        $bytes = New-Object byte[] ($basePng.Length + 1); [Array]::Copy($basePng, $bytes, $basePng.Length); $bytes[$basePng.Length] = [byte](40 + $i)
        $sha = [Security.Cryptography.SHA256]::Create(); try { $h = ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant() } finally { $sha.Dispose() }
        if (-not (Test-Path -LiteralPath (Join-Path $over.State ('media\chat\meta\' + $h + '.json')))) { $unused++ }
    }
    Check 'the four-image cap is enforced before staging, leaving the over-limit parts unused' ($overMedia.Count -eq 4 -and $overMeta.Count -eq 4 -and $unused -eq 2) "media=$($overMedia.Count) meta=$($overMeta.Count) unused=$unused"
    # A present but unmatched user provenance row fails closed instead of accepting the image.
    $prov = New-V2Case 'media-provenance'
    $provPath = Join-Path $prov.Dir 'prov.jsonl'
    $provMeta = [ordered]@{ content_item_metadata = @([ordered]@{ provenance = [ordered]@{ type = 'user' } }) }
    $provContent = @(
        [ordered]@{ type = 'input_text'; text = 'human text' },
        [ordered]@{ type = 'input_image'; image_url = ('data:image/png;base64,' + $pngB64); alt = 'must fail closed' }
    )
    Write-V2Text $provPath (((ConvertTo-Json -InputObject ([ordered]@{ timestamp='2026-01-01T00:00:00.000Z'; type='session_meta'; payload=[ordered]@{ cwd='A:\Zombera' } }) -Compress -Depth 8)) + "`n" + ((ConvertTo-Json -InputObject ([ordered]@{ timestamp='2026-01-01T00:00:01.000Z'; type='response_item'; payload=[ordered]@{ type='message'; id='u-prov'; role='user'; content=$provContent; internal_chat_message_metadata_passthrough=$provMeta } }) -Compress -Depth 12)) + "`n")
    $provRead = Read-OrchCodexRollout -Path $provPath -RepoPrefix 'A:\Zombera' -MediaRoot $prov.State
    $provMedia = @($provRead.record.messages | ForEach-Object { @($_.media) } | Where-Object { $_ })
    Check 'unmatched user image metadata fails closed, not accepted by default' ($provMedia.Count -eq 0) "media=$($provMedia.Count)"
    $off = Join-Path $m.Dir 'off-project.jsonl'
    Write-V2Text $off ((([ordered]@{ timestamp='2026-01-01T00:00:00.000Z'; type='session_meta'; payload=[ordered]@{ cwd='A:\ZomberaOther' } } | ConvertTo-Json -Compress -Depth 8)) + "`n" + (([ordered]@{ timestamp='2026-01-01T00:00:01.000Z'; type='response_item'; payload=[ordered]@{ type='message'; id='u9'; role='user'; content=@([ordered]@{ type='input_image'; image_url=('data:image/png;base64,' + $pngB64) }) } } | ConvertTo-Json -Compress -Depth 12)) + "`n")
    $before = @(Get-ChildItem -LiteralPath (Join-Path $m.State 'media\chat\meta') -File -ErrorAction SilentlyContinue).Count
    $offRead = Read-OrchCodexRollout -Path $off -RepoPrefix 'A:\Zombera' -MediaRoot $m.State
    $after = @(Get-ChildItem -LiteralPath (Join-Path $m.State 'media\chat\meta') -File -ErrorAction SilentlyContinue).Count
    Check 'off-project media is filtered before any staging or cache write' ($after -eq $before -and @($offRead.record.messages | ForEach-Object { @($_.media) }).Count -eq 0) "before=$before after=$after"
    $authPath = Join-Path $m.State 'auth.json'; New-V2Png $authPath
    $authMedia = Save-OrchChatMediaPath -Root $m.State -Path $authPath -UserAttachment
    $outMedia = Save-OrchChatMediaPath -Root $m.State -Path 'C:\Windows\not-a-chat-image.png' -UserAttachment
    $oversize = Save-OrchChatMediaBytes -Root $m.State -Bytes (New-Object byte[] (5 * 1024 * 1024)) -Alt 'too big'
    $svg = Save-OrchChatMediaDataUrl -Root $m.State -Url 'data:image/svg+xml;base64,PHN2Zz48L3N2Zz4=' -Alt 'svg'
    Check 'auth/config names, paths outside approved roots, oversize and SVG stay unexposed placeholders' ($null -eq $authMedia -and $null -eq $outMedia -and $oversize.placeholder -eq $true -and $oversize.reason -eq 'oversize' -and $svg.placeholder -eq $true -and $svg.reason -eq 'unsupported') "auth=$($null -ne $authMedia) out=$($null -ne $outMedia) big=$($oversize.reason) svg=$($svg.reason)"
    $chatData = [ordered]@{ chat = [ordered]@{ serverMode=$true; selected='grandplan'; sidebar=@([ordered]@{ group='Grand Orchestrator'; rows=@([ordered]@{ name='grandplan'; title='Grand Orchestrator'; state='idle'; carrier='claude' }) }); threads=[ordered]@{ grandplan=@([ordered]@{ id='m1'; from='codex'; text='image'; utc='2026-01-01T00:00:00Z'; provider='codex'; sourceChat='codex-chat'; sourceTitle='Codex chat'; media=$allMedia }) }; info=@{}; orch=[ordered]@{ ops=$null }; mode='claude' } }
    $serverHtml = Get-OrchUsageChatTabHtml -Data $chatData -IncludeData
    $chatData.chat.serverMode = $false
    $staticHtml = Get-OrchUsageChatTabHtml -Data $chatData -IncludeData
    Check 'server HTML uses the fixed /media/<id> route with alt, lazy loading and a full-image link' ($serverHtml -match ('/media/' + $id) -and $serverHtml -match '<img[^>]+loading="lazy"' -and $serverHtml -match 'alt="final shot"' -and $serverHtml -match 'target="_blank"' -and $serverHtml -match 'chat-feed-provider codex') ''
    Check 'static HTML stays honest and never embeds /media URLs' ($staticHtml -notmatch '/media/' -and $staticHtml -match 'available when served') ''
    $js = Get-OrchUsageChatScript
    Check 'browser redraw has its own /media route and static placeholder path' ($js -match 'function chatMediaNode' -and $js -match '"/media/"\+encodeURIComponent' -and $js -match 'available when served') ''
    # Endpoint negatives through the real request dispatcher with a synthetic context.
    $script:OrchServeToken = 'test-token'
    function New-V2Http([string] $Path, [string] $Origin = '') {
        $req = [pscustomobject]@{ HttpMethod='GET'; Headers=@{ Host='127.0.0.1:12345'; Origin=$Origin }; Url=[uri]('http://127.0.0.1:12345' + $Path); QueryString=[Collections.Specialized.NameValueCollection]::new(); ContentLength64=0 }
        $ms = New-Object IO.MemoryStream
        $res = [pscustomobject]@{ Headers=@{}; OutputStream=$ms; StatusCode=0; ContentType=''; ContentLength64=[long]0 }
        return [pscustomobject]@{ Request=$req; Response=$res; Stream=$ms }
    }
    function Send-V2Http([string] $Path, [string] $Origin = '') {
        $ctx = New-V2Http $Path $Origin
        Invoke-OrchServeRequest -Context $ctx -Root $m.State -Port 12345
        return [pscustomobject]@{ Code=[int]$ctx.Response.StatusCode; Type=[string]$ctx.Response.ContentType; Bytes=$ctx.Stream.ToArray(); Headers=$ctx.Response.Headers }
    }
    $okHttp = Send-V2Http ('/media/' + $id)
    Check 'the media endpoint serves a known id with the staged MIME and nosniff' ($okHttp.Code -eq 200 -and $okHttp.Type -eq 'image/png' -and $okHttp.Bytes.Length -gt 0 -and [string]$okHttp.Headers['X-Content-Type-Options'] -eq 'nosniff') "code=$($okHttp.Code) type=$($okHttp.Type)"
    $unknown = Send-V2Http ('/media/' + ('b' * 64))
    $traversal = Send-V2Http ('/media/' + $id + '/../../auth.json')
    $foreign = Send-V2Http ('/media/' + $id) 'http://evil.example'
    Check 'unknown id, traversal/extra path and foreign Origin are refused' ($unknown.Code -eq 404 -and $traversal.Code -eq 404 -and $foreign.Code -eq 403) "unknown=$($unknown.Code) traversal=$($traversal.Code) origin=$($foreign.Code)"
    $metaPath = Join-Path $m.State ('media\chat\meta\' + $id + '.json')
    $meta = ConvertFrom-Json (Read-V2Text $metaPath)
    $blobPath = Join-Path $m.State ('media\chat\blobs\' + $id + '.' + [string]$meta.ext)
    Write-V2Text $blobPath '<html>not an image</html>'
    $badMagic = Send-V2Http ('/media/' + $id)
    $meta.bytes = 99999999
    Write-V2Text $metaPath (ConvertTo-Json $meta -Compress)
    New-V2Png $blobPath
    $oversize = Send-V2Http ('/media/' + $id)
    Check 'a magic mismatch and an oversize metadata row are refused' ($badMagic.Code -eq 415 -and $oversize.Code -eq 415) "magic=$($badMagic.Code) size=$($oversize.Code)"
    # Footer: the served initial HTML and the browser refresh agree with Send.
    $pageDir = Join-Path $m.State 'usage'; $null = New-Item -ItemType Directory -Path $pageDir -Force
    Write-V2Text (Join-Path $pageDir 'index.html') ('<!doctype html><html><head></head><body>' + $staticHtml + '</body></html>')
    $served = Get-OrchServePageHtml -Root $m.State -Token 'test-token' -Port 12345
    $staticOnDisk = Read-V2Text (Join-Path $pageDir 'index.html')
    Check 'served initial HTML says Send, not Copy command, from the same server/controller state' ($served -match 'data-chat-mode="server" id="chat-send">Send<' -and $served -notmatch 'data-chat-mode="static" id="chat-send">Copy command' -and $served -match 'data-chat-server="true"' -and $served -match 'Enter sends') ''
    Check 'the static file keeps Copy command and does not claim a live server' ($staticOnDisk -match 'Copy command' -and $staticOnDisk -match 'data-chat-server="false"') ''
    Check 'browser refresh re-applies the mode from serverMode and the token, not footer text' ($js -match 'function applyMode' -and $js -match 'sendBtn.disabled=\(server&&!ready\)' -and $js -match 'applyMode\(\);') ''
}

} finally {
    foreach ($n in $envNames) { if ($null -eq $saved[$n]) { Remove-Item -Path ('env:' + $n) -ErrorAction SilentlyContinue } else { Set-Item -Path ('env:' + $n) -Value $saved[$n] } }
}
"chat console v2: passes=$($script:passes) failures=$($script:failures). Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
