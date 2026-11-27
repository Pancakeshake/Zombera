# Test-ChatConsoleRailV2.ps1 - weekly remaining, balance and the operational Info rail.
# Windows PowerShell 5.1 only. Every path is under this lab's test-state; no network/payment.
[CmdletBinding()]
param([string] $Only = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('v2rail-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0; $script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" } else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Write-V2Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-V2Json([string] $Path, $Object) { Write-V2Text $Path ((ConvertTo-Json -InputObject $Object -Depth 12) + "`n") }
$envNames = @('ORCH_TEST_CODEX_SESSIONS_ROOT', 'ORCH_TEST_CHAT_OPS_PROCESS_TABLE', 'ORCH_TEST_BLENDER_COUNT')
$saved = @{}; foreach ($n in $envNames) { $saved[$n] = [Environment]::GetEnvironmentVariable($n, 'Process') }
try {
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadState.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchWeeklyLeft.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatOps.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatCss.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageUx.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatOps.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')

if (-not $Only -or $Only -eq 'weekly') {
    Write-Host '[weekly left]'
    $w = Join-Path $root 'weekly'; $usage = Join-Path $w 'usage'; $null = New-Item -ItemType Directory -Path $usage -Force
    $now = [DateTime]::UtcNow
    $old = $now.AddDays(-2).ToString('yyyy-MM-ddTHH:mm:ssZ')
    Write-V2Json (Join-Path $usage 'claude-plan.json') ([ordered]@{
        source='ccd get_usage'; asOfUtc=$old; plan='Pro'; extraUsage=[ordered]@{ enabled=$false; currency='USD' }
        windows=@(
            [ordered]@{ label='Weekly · all models'; percentUsed=99; resetsAt='11/07/2026 22:00:00' },
            [ordered]@{ label='Weekly · Fable'; percentUsed=0; resetsAt='11/07/2026 22:00:00' },
            [ordered]@{ label='5-hour'; percentUsed=12; resetsAt='' }
        )
    })
    $claude = Get-OrchWeeklyLeft -Root $w -Provider claude -NowUtc $now
    Check 'Claude selects the weekly all-models window, not Fable or 5-hour' ([string]$claude.windowSlot -eq 'Weekly · all models' -and [double]$claude.usedPercent -eq 99 -and [double]$claude.leftPercent -eq 1 -and [bool]$claude.stale) "slot=$($claude.windowSlot) used=$($claude.usedPercent) left=$($claude.leftPercent) stale=$($claude.stale)"
    Write-V2Json (Join-Path $usage 'weekly-left-manual.json') ([ordered]@{ version=1; readings=@(
        [ordered]@{ provider='claude'; windowMinutes=10080; usedPercent=100; observedUtc=$now.ToString('yyyy-MM-ddTHH:mm:ssZ'); source='user-manual'; note='seq895' },
        [ordered]@{ provider='codex'; windowMinutes=10080; usedPercent=4; observedUtc=$now.ToString('yyyy-MM-ddTHH:mm:ssZ'); source='user-manual'; note='seq' }
    ) })
    $claude2 = Get-OrchWeeklyLeft -Root $w -Provider claude -NowUtc $now
    Check 'a newer manual Claude 100% used reading yields exactly 0% left' ([double]$claude2.leftPercent -eq 0 -and [double]$claude2.usedPercent -eq 100 -and [string]$claude2.freshness -eq 'manual' -and -not [bool]$claude2.stale -and [string]$claude2.source -eq 'user-manual') "left=$($claude2.leftPercent) freshness=$($claude2.freshness)"
    Check 'the manual reading preserves the cached Claude reading as provenance' ($null -ne $claude2.measurement -and [double]$claude2.measurement.usedPercent -eq 99) ''
    # Manual/observation expiry: reset first, then age. No rollover to 100% left.
    try { Remove-Item -LiteralPath (Join-Path $usage 'weekly-left-manual.json') -ErrorAction SilentlyContinue } catch { }
    Write-V2Json (Join-Path $usage 'weekly-observations.json') ([ordered]@{ version=1; observations=@(
        [ordered]@{ provider='claude'; windowDurationMins=10080; usedPercent=100; asOfUtc=$now.AddHours(-1).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); source='user.say 895' }
    ) })
    $obsFresh = Get-OrchWeeklyLeft -Root $w -Provider claude -NowUtc $now
    Check 'a time-valid observation with no reset is fresh and gives 0% left' ([double]$obsFresh.leftPercent -eq 0 -and [string]$obsFresh.freshness -eq 'manual' -and -not [bool]$obsFresh.stale) "left=$($obsFresh.leftPercent) freshness=$($obsFresh.freshness)"
    Write-V2Json (Join-Path $usage 'weekly-observations.json') ([ordered]@{ version=1; observations=@(
        [ordered]@{ provider='claude'; windowDurationMins=10080; usedPercent=100; asOfUtc=$now.AddHours(-7).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); source='user.say 895' }
    ) })
    $obsOld = Get-OrchWeeklyLeft -Root $w -Provider claude -NowUtc $now
    Check 'an age-expired manual reading stays last-known 0% left but is stale' ([double]$obsOld.leftPercent -eq 0 -and [bool]$obsOld.stale -and [string]$obsOld.freshness -eq 'stale') "left=$($obsOld.leftPercent) freshness=$($obsOld.freshness)"
    Write-V2Json (Join-Path $usage 'weekly-observations.json') ([ordered]@{ version=1; observations=@(
        [ordered]@{ provider='claude'; windowDurationMins=10080; usedPercent=100; asOfUtc=$now.AddHours(-1).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); resetsAt=$now.AddMinutes(-30).ToString('yyyy-MM-ddTHH:mm:ssZ'); source='user.say 895' }
    ) })
    $obsReset = Get-OrchWeeklyLeft -Root $w -Provider claude -NowUtc $now
    Check 'a reset-passed manual reading is stale, not fresh' ([double]$obsReset.leftPercent -eq 0 -and [bool]$obsReset.stale -and [bool]$obsReset.resetPassed -and [string]$obsReset.freshness -eq 'stale') "left=$($obsReset.leftPercent) stale=$($obsReset.stale) reset=$($obsReset.resetPassed)"
    Write-V2Json (Join-Path $usage 'claude-plan.json') ([ordered]@{ asOfUtc=$now.ToString('yyyy-MM-ddTHH:mm:ssZ'); windows=@([ordered]@{ label='Weekly · all models'; percentUsed=50; resetsAt=$now.AddMinutes(-10).ToString('yyyy-MM-ddTHH:mm:ssZ') }) })
    try { Remove-Item -LiteralPath (Join-Path $usage 'weekly-observations.json') -ErrorAction SilentlyContinue } catch { }
    $measuredReset = Get-OrchWeeklyLeft -Root $w -Provider claude -NowUtc $now
    Check 'a cached measurement past its reset is stale even with a fresh asOf' ([bool]$measuredReset.stale -and [bool]$measuredReset.resetPassed) "stale=$($measuredReset.stale) reset=$($measuredReset.resetPassed)"
    foreach ($case in @(
        @{ Used=0; Left=100; Name='0% used is 100% left' },
        @{ Used=100; Left=0; Name='100% used is 0% left' },
        @{ Used=12.5; Left=87.5; Name='fractional used clamps into range' })) {
        Write-V2Json (Join-Path $usage 'claude-plan.json') ([ordered]@{ asOfUtc=$now.ToString('yyyy-MM-ddTHH:mm:ssZ'); windows=@([ordered]@{ label='Weekly · all models'; percentUsed=$case.Used; resetsAt='' }) })
        try { Remove-Item -LiteralPath (Join-Path $usage 'weekly-left-manual.json') -ErrorAction SilentlyContinue } catch { }
        $v = Get-OrchWeeklyLeft -Root $w -Provider claude -NowUtc $now
        Check $case.Name ([double]$v.leftPercent -eq [double]$case.Left) "left=$($v.leftPercent)"
    }
    Write-V2Json (Join-Path $usage 'claude-plan.json') ([ordered]@{ asOfUtc=$now.ToString('yyyy-MM-ddTHH:mm:ssZ'); windows=@([ordered]@{ label='Weekly · all models'; resetsAt='' }) })
    $missing = Get-OrchWeeklyLeft -Root $w -Provider claude -NowUtc $now
    Check 'a missing used_percent stays unknown, not 0 or 100' ($null -eq $missing.leftPercent -and [bool]$missing.unknown -and -not [bool]$missing.available) "left=$($missing.leftPercent) unknown=$($missing.unknown)"
    Write-V2Json (Join-Path $usage 'claude-plan.json') ([ordered]@{ asOfUtc=$now.ToString('yyyy-MM-ddTHH:mm:ssZ'); windows=@([ordered]@{ label='5-hour'; percentUsed=50; resetsAt='' }) })
    $five = Get-OrchWeeklyLeft -Root $w -Provider claude -NowUtc $now
    Check 'a 5-hour-only plan is not labelled weekly' ($null -eq $five.leftPercent -and [bool]$five.unknown) "left=$($five.leftPercent)"
    # Codex local rate_limits fixture.
    $sessions = Join-Path $root 'codex-sessions'; $day = $now.ToLocalTime().Date
    $dayDir = Join-Path (Join-Path (Join-Path $sessions $day.ToString('yyyy')) $day.ToString('MM')) $day.ToString('dd')
    $null = New-Item -ItemType Directory -Path $dayDir -Force
    $env:ORCH_TEST_CODEX_SESSIONS_ROOT = $sessions
    Write-V2Text (Join-Path $dayDir 'rollout-fixture.jsonl') ((ConvertTo-Json -InputObject ([ordered]@{ timestamp=$now.ToString('yyyy-MM-ddTHH:mm:ssZ'); type='event_msg'; payload=[ordered]@{ type='token_count'; rate_limits=[ordered]@{ primary=[ordered]@{ used_percent=4.0; window_minutes=10080; resets_at=1794610963 }; secondary=$null } } }) -Compress -Depth 8) + "`n")
    $codex = Get-OrchWeeklyLeft -Root $w -Provider codex -NowUtc $now
    Check 'Codex weekly left comes from a local 10080-minute rate_limits reading' ([double]$codex.leftPercent -eq 96 -and [double]$codex.usedPercent -eq 4 -and [string]$codex.source -eq 'codex-rollout' -and [string]$codex.windowSlot -eq 'primary') "left=$($codex.leftPercent) source=$($codex.source) slot=$($codex.windowSlot)"
    Write-V2Text (Join-Path $dayDir 'rollout-fixture.jsonl') ((ConvertTo-Json -InputObject ([ordered]@{ timestamp=$now.ToString('yyyy-MM-ddTHH:mm:ssZ'); type='event_msg'; payload=[ordered]@{ rate_limits=[ordered]@{ primary=[ordered]@{ used_percent='bad'; window_minutes=10080 } } } }) -Compress -Depth 8) + "`n")
    $bad = Get-OrchWeeklyLeft -Root $w -Provider codex -NowUtc $now
    Check 'a bad Codex used_percent stays unknown' ($null -eq $bad.leftPercent -and [bool]$bad.unknown) "left=$($bad.leftPercent)"
    Write-V2Text (Join-Path $dayDir 'rollout-fixture.jsonl') ((ConvertTo-Json -InputObject ([ordered]@{ timestamp=$now.ToString('yyyy-MM-ddTHH:mm:ssZ'); type='event_msg'; payload=[ordered]@{ rate_limits=[ordered]@{ primary=[ordered]@{ used_percent=4; window_minutes=300 } } } }) -Compress -Depth 8) + "`n")
    $fiveOnly = Get-OrchWeeklyLeft -Root $w -Provider codex -NowUtc $now
    Check 'a Codex 5-hour-only reading is not weekly' ($null -eq $fiveOnly.leftPercent -and [bool]$fiveOnly.unknown) "left=$($fiveOnly.leftPercent)"
}

if (-not $Only -or $Only -eq 'rail') {
    Write-Host '[operational rail]'
    $r = Join-Path $root 'rail'; $usage = Join-Path $r 'usage'; $threads = Join-Path $r 'threads'
    foreach ($p in @($usage, (Join-Path $threads 'live-chat'), (Join-Path $threads 'stale-chat'))) { $null = New-Item -ItemType Directory -Path $p -Force }
    $now = [DateTime]::UtcNow
    Write-V2Json (Join-Path $usage 'deepseek-balance.json') ([ordered]@{ utc=$now.AddHours(-3).ToString('yyyy-MM-ddTHH:mm:ssZ'); ok=$true; status='ok'; isAvailable=$true; currency='USD'; total=34.86; granted=0; toppedUp=34.86; error='' })
    Write-V2Json (Join-Path $usage 'claude-plan.json') ([ordered]@{ asOfUtc=$now.ToString('yyyy-MM-ddTHH:mm:ssZ'); windows=@([ordered]@{ label='Weekly · all models'; percentUsed=100; resetsAt='' }) })
    Write-V2Json (Join-Path $usage 'weekly-left-manual.json') ([ordered]@{ version=1; readings=@(
        [ordered]@{ provider='claude'; windowMinutes=10080; usedPercent=100; observedUtc=$now.ToString('yyyy-MM-ddTHH:mm:ssZ') },
        [ordered]@{ provider='codex'; windowMinutes=10080; usedPercent=4; observedUtc=$now.ToString('yyyy-MM-ddTHH:mm:ssZ') }
    ) })
    $stamp6 = 'yyyy-MM-ddTHH:mm:ss.fffZ'
    $liveCreation = $now.AddSeconds(-20).ToString($stamp6)
    $staleCreation = $now.AddHours(-1).ToString($stamp6)
    $wrongCreation = $now.AddSeconds(-15).ToString($stamp6)
    $liveTask = 'A:\ZomberaTemp\lab\live-task.md'
    $staleTask = 'A:\ZomberaTemp\lab\stale-task.md'
    $wrongTask = 'A:\ZomberaTemp\lab\wrong-task.md'
    Write-V2Json (Join-Path $threads 'live-chat\.pending-live.json') ([ordered]@{ messageId='live'; name='live-chat'; text='LIVE-CODEX-TASK'; startedUtc=$now.AddSeconds(-20).ToString('o'); startedLowerBoundUtc=$now.AddSeconds(-30).ToString('o'); processCreationUtc=$liveCreation; processExpectedPath=$liveTask; route='codex'; provider='codex'; pid=4242; processMarker='fake-codex-thread.ps1'; stdoutPath=''; stderrPath=''; lab=$r })
    Write-V2Json (Join-Path $threads 'stale-chat\.pending-stale.json') ([ordered]@{ messageId='stale'; name='stale-chat'; text='STALE-CODEX-TASK'; startedUtc=$now.AddHours(-2).ToString('o'); startedLowerBoundUtc=$now.AddHours(-2).ToString('o'); processCreationUtc=$staleCreation; processExpectedPath=$staleTask; route='deepseek'; provider='deepseek'; pid=9999; processMarker='Invoke-DeepSeek.ps1'; stdoutPath=''; stderrPath=''; lab=$r })
    $null = New-Item -ItemType Directory -Path (Join-Path $threads 'wrong-chat') -Force
    Write-V2Json (Join-Path $threads 'wrong-chat\.pending-wrong.json') ([ordered]@{ messageId='wrong'; name='wrong-chat'; text='WRONG-COMMAND-TASK'; startedUtc=$now.AddSeconds(-15).ToString('o'); startedLowerBoundUtc=$now.AddSeconds(-25).ToString('o'); processCreationUtc=$wrongCreation; processExpectedPath=$wrongTask; route='codex'; provider='codex'; pid=5353; processMarker='fake-codex-thread.ps1'; stdoutPath=''; stderrPath=''; lab=$r })
    $null = New-Item -ItemType Directory -Path (Join-Path $threads 'legacy-chat') -Force
    Write-V2Json (Join-Path $threads 'legacy-chat\.pending-legacy.json') ([ordered]@{ messageId='legacy'; name='legacy-chat'; text='LEGACY-TASK'; startedUtc=$now.AddMinutes(-5).ToString('o'); startedLowerBoundUtc=$now.AddMinutes(-6).ToString('o'); route='codex'; provider='codex'; pid=6363; processMarker='Invoke-Codex.ps1'; stdoutPath=''; stderrPath=''; lab=$r })
    $runOpen = Join-Path $r 'artifacts\agent-bridge\open-run'; $runDone = Join-Path $r 'artifacts\agent-bridge\done-run'
    $null = New-Item -ItemType Directory -Path $runOpen -Force; $null = New-Item -ItemType Directory -Path $runDone -Force
    Write-V2Text (Join-Path $runDone 'summary.txt') 'exit: 0'
    $tablePath = Join-Path $root 'process-table.json'
    Write-V2Json $tablePath @(
        [ordered]@{ ProcessId=4242; ParentProcessId=1; CreationDate=$now.AddSeconds(-20); Name='powershell.exe'; CommandLine=('powershell -File A:\ZomberaTemp\lab\fake-codex-thread.ps1 -TaskFile ' + $liveTask) },
        [ordered]@{ ProcessId=9999; ParentProcessId=1; CreationDate=$now.AddSeconds(-30); Name='powershell.exe'; CommandLine=('powershell -File A:\Zombera\scripts\agents\Invoke-DeepSeek.ps1 -TaskFile ' + $staleTask) },
        [ordered]@{ ProcessId=5353; ParentProcessId=1; CreationDate=$now.AddSeconds(-15); Name='powershell.exe'; CommandLine='powershell -File A:\ZomberaTemp\lab\fake-codex-thread.ps1 -TaskFile A:\ZomberaTemp\lab\other-task.md' },
        [ordered]@{ ProcessId=6363; ParentProcessId=1; CreationDate=$now.AddMinutes(-5); Name='powershell.exe'; CommandLine='powershell -File A:\Zombera\scripts\agents\Invoke-Codex.ps1' }
    )
    $env:ORCH_TEST_CHAT_OPS_PROCESS_TABLE = $tablePath
    $env:ORCH_TEST_BLENDER_COUNT = '2'
    $state = [pscustomobject]@{
        holder='unity-agent'; holderBooking='b1'
        bookings=@(
            [pscustomobject]@{ id='b1'; owner='unity-agent'; state='holding'; kind='unity'; booking='slot-a'; goUtc=$now.AddMinutes(-3).ToString('o') },
            [pscustomobject]@{ id='b2'; owner='deepseek-agent'; state='booked'; kind='deepseek'; booking='' }
        )
    }
    $rows = @(
        [pscustomobject]@{ name='grandplan'; title='Grand Orchestrator'; state='idle'; carrier='claude'; parent=''; lastActivityUtc=$now.ToString('o') },
        [pscustomobject]@{ name='lab-live'; title='Live lab'; state='working'; carrier='codex'; kind='lab'; parent='grandplan'; lastActivityUtc=$now.ToString('o') },
        [pscustomobject]@{ name='live-chat'; title='Live codex'; state='working'; carrier='codex'; kind='lab-run'; parent='lab-live'; run=$runOpen; lastActivityUtc=$now.ToString('o') },
        [pscustomobject]@{ name='stale-chat'; title='Stale codex'; state='working'; carrier='deepseek'; kind='lab-run'; parent='grandplan'; run=$runOpen; lastActivityUtc=$now.ToString('o') },
        [pscustomobject]@{ name='wrong-chat'; title='Wrong command'; state='working'; carrier='codex'; kind='lab-run'; parent='grandplan'; run=$runOpen; lastActivityUtc=$now.ToString('o') },
        [pscustomobject]@{ name='legacy-chat'; title='Legacy pending'; state='working'; carrier='codex'; kind='lab-run'; parent='grandplan'; run=$runOpen; lastActivityUtc=$now.ToString('o') },
        [pscustomobject]@{ name='codex-desktop'; title='Desktop Codex'; state='working'; carrier='codex'; parent='grandplan'; lastActivityUtc=$now.ToString('o') },
        [pscustomobject]@{ name='lab-combat'; title='Combat lab'; state='working'; carrier='deepseek'; kind='lab'; parent='grandplan'; lastActivityUtc=$now.ToString('o') },
        [pscustomobject]@{ name='lab-combat-run-1'; title='Combat open'; state='working'; carrier='deepseek'; kind='lab-run'; parent='lab-combat'; run=$runOpen; lastActivityUtc=$now.ToString('o') },
        [pscustomobject]@{ name='lab-combat-run-2'; title='Combat done'; state='working'; carrier='deepseek'; kind='lab-run'; parent='lab-combat'; run=$runDone; lastActivityUtc=$now.AddMinutes(-5).ToString('o') },
        [pscustomobject]@{ name='old-chat'; title='Old activity'; state='working'; carrier='claude'; parent='grandplan'; lastActivityUtc=$now.AddHours(-2).ToString('o') }
    )
    $ops = Get-OrchChatOps -Root $r -Mode 'claude' -State $state -Rows $rows -NowUtc $now
    $live = @($ops.agents | Where-Object { [string]$_.name -eq 'live-chat' })[0]
    $stale = @($ops.agents | Where-Object { [string]$_.name -eq 'stale-chat' })[0]
    $wrong = @($ops.agents | Where-Object { [string]$_.name -eq 'wrong-chat' })[0]
    $legacy = @($ops.agents | Where-Object { [string]$_.name -eq 'legacy-chat' })[0]
    $activity = @($ops.agents | Where-Object { [string]$_.name -eq 'codex-desktop' })[0]
    Check 'a recorded live bridge identity is verified running' ($null -ne $live -and [bool]$live.verified -and [string]$live.status -eq 'running' -and [string]$live.provider -eq 'codex') "status=$($live.status) verified=$($live.verified)"
    Check 'a reused PID created later with the same generic provider marker is not running' ($null -ne $stale -and -not [bool]$stale.verified -and [string]$stale.status -notmatch '^running$') "status=$($stale.status) verified=$($stale.verified)"
    Check 'a matching PID/creation with a different run/task command is not running' ($null -ne $wrong -and -not [bool]$wrong.verified -and [string]$wrong.status -notmatch '^running$') "status=$($wrong.status) verified=$($wrong.verified)"
    Check 'a legacy pending without exact creation/path proof is not running' ($null -ne $legacy -and -not [bool]$legacy.verified -and [string]$legacy.status -notmatch '^running$') "status=$($legacy.status) verified=$($legacy.verified)"
    Check 'desktop work is explicit activity, not a verified bridge identity' ($null -ne $activity -and [string]$activity.kind -eq 'activity' -and [string]$activity.status -match 'activity') "kind=$($activity.kind) status=$($activity.status)"
    Check 'the slot is current holder then the first booked item in queue order' ([string]$ops.unity.holder.owner -eq 'unity-agent' -and [string]$ops.unity.next.owner -eq 'deepseek-agent' -and [string]$ops.unity.holder.kind -eq 'unity') ''
    Check 'Blender count and the stale DeepSeek paid balance are read, not paid again' ([int]$ops.blender.count -eq 2 -and [double]$ops.balance.toppedUp -eq 34.86 -and [bool]$ops.balance.stale -and [string]$ops.balance.currency -eq 'USD') "blender=$($ops.blender.count) paid=$($ops.balance.toppedUp)"
    $chatState = Get-OrchChatState -Root $r -Rows $rows -ServerMode -NowUtc $now
    $byName = @{}
    foreach ($row in @($chatState.sidebar[0].rows)) { $byName[[string]$row.name] = $row }
    Check 'left rows use the same verified status: live running, others activity/idle' (
        [string]$byName['live-chat'].stateWord -eq 'running' -and
        [string]$byName['stale-chat'].stateWord -eq 'activity' -and
        [string]$byName['wrong-chat'].stateWord -eq 'activity' -and
        [string]$byName['legacy-chat'].stateWord -eq 'activity' -and
        [string]$byName['old-chat'].stateWord -eq 'idle') "live=$($byName['live-chat'].stateWord) stale=$($byName['stale-chat'].stateWord) old=$($byName['old-chat'].stateWord)"
    Check 'group running counts are recomputed from verified children, not cached flags' (
        [int]$byName['lab-live'].runningChildCount -eq 1 -and [string]$byName['lab-live'].stateWord -eq 'running' -and
        [string]$byName['lab-combat'].stateWord -eq 'activity' -and [int]$byName['lab-combat'].runningChildCount -eq 0 -and
        @($byName.Values | Where-Object { [string]$_.stateWord -eq 'running' }).Count -eq 2) "labLive=$($byName['lab-live'].runningChildCount) combat=$($byName['lab-combat'].stateWord) running=$(@($byName.Values | Where-Object { [string]$_.stateWord -eq 'running' }).Count)"
    $ctx1 = Get-OrchChatStatusContext -Root $r -NowUtc $now
    $pass1 = @(Resolve-OrchChatRows -Root $r -Rows $rows -Context $ctx1)
    $pass2 = @(Resolve-OrchChatRows -Root $r -Rows $pass1 -Context $ctx1)
    $by2 = @{}; foreach ($row in $pass2) { $by2[[string]$row.name] = $row }
    Check 'the resolver is idempotent: recent activity and verified running survive a second pass' (
        [string]$by2['live-chat'].state -eq 'running' -and [string]$by2['stale-chat'].state -eq 'activity' -and
        [string]$by2['wrong-chat'].state -eq 'activity' -and [string]$by2['legacy-chat'].state -eq 'activity' -and
        [string]$by2['old-chat'].state -eq 'idle' -and [string]$by2['lab-live'].state -eq 'running') ''
    $ctxFuture = Get-OrchChatStatusContext -Root $r -NowUtc $now.AddHours(2)
    $pass3 = @(Resolve-OrchChatRows -Root $r -Rows $pass2 -Context $ctxFuture)
    $by3 = @{}; foreach ($row in $pass3) { $by3[[string]$row.name] = $row }
    Check 'advancing the clock expires unverified activity but keeps verified running' (
        [string]$by3['stale-chat'].state -eq 'idle' -and [string]$by3['legacy-chat'].state -eq 'idle' -and
        [string]$by3['lab-combat'].state -eq 'idle' -and [string]$by3['live-chat'].state -eq 'running') "stale=$($by3['stale-chat'].state) live=$($by3['live-chat'].state)"
    # Full pipeline: a recent provider activity timestamp must survive an old local message.
    $null = New-Item -ItemType Directory -Path (Join-Path $r 'threads\codex-desktop') -Force
    $oldLocal = [ordered]@{ id='old-local'; utc='2026-01-01T00:00:00.000Z'; from='system'; route='none'; text='old history'; status='done' }
    Add-Content -LiteralPath (Join-Path $r 'threads\codex-desktop\thread.jsonl') -Value (ConvertTo-Json $oldLocal -Compress) -Encoding UTF8
    $chatActivity = Get-OrchChatState -Root $r -Rows $rows -ServerMode -NowUtc $now
    $activityRow = @($chatActivity.sidebar[0].rows | Where-Object { [string]$_.name -eq 'codex-desktop' })[0]
    Check 'recent provider activity survives the full snapshot pipeline despite old local history' ($null -ne $activityRow -and [string]$activityRow.stateWord -eq 'activity' -and [string]$activityRow.lastActivityUtc -ne '') "state=$($activityRow.stateWord) last=$($activityRow.lastActivityUtc) source=$($activityRow.statusSource)"
    $chatExpired = Get-OrchChatState -Root $r -Rows $rows -ServerMode -NowUtc $now.AddHours(2)
    $expiredRow = @($chatExpired.sidebar[0].rows | Where-Object { [string]$_.name -eq 'codex-desktop' })[0]
    Check 'that same provider activity expires after the activity window' ($null -ne $expiredRow -and [string]$expiredRow.stateWord -eq 'idle') "state=$($expiredRow.stateWord)"
    # Multiple pending records for one chat: a live verified record must beat a stale one
    # regardless of directory enumeration order.
    $mpTask = 'A:\ZomberaTemp\lab\multi-task.md'
    $mpCreation = $now.AddSeconds(-5).ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
    $mpTable = Join-Path $root 'multi-process-table.json'
    Write-V2Json $mpTable @(
        [ordered]@{ ProcessId=7777; ParentProcessId=1; CreationDate=$now.AddSeconds(-5); Name='powershell.exe'; CommandLine=('powershell -File A:\ZomberaTemp\lab\fake-codex-thread.ps1 -TaskFile ' + $mpTask) },
        [ordered]@{ ProcessId=8888; ParentProcessId=1; CreationDate=$now.AddSeconds(-10); Name='powershell.exe'; CommandLine='powershell -File A:\ZomberaTemp\lab\fake-codex-thread.ps1' }
    )
    $env:ORCH_TEST_CHAT_OPS_PROCESS_TABLE = $mpTable
    $verifiedPending = [ordered]@{ messageId='live-p'; name='same-chat'; text='verified'; startedUtc=$now.AddSeconds(-5).ToString('o'); processCreationUtc=$mpCreation; processExpectedPath=$mpTask; route='codex'; provider='codex'; pid=7777; processMarker='fake-codex-thread.ps1'; stdoutPath=''; stderrPath=''; lab=$r }
    $legacyPending = [ordered]@{ messageId='stale-p'; name='same-chat'; text='legacy'; startedUtc=$now.AddSeconds(-9).ToString('o'); route='deepseek'; provider='deepseek'; pid=8888; processMarker='Invoke-DeepSeek.ps1'; stdoutPath=''; stderrPath=''; lab=$r }
    $mp1 = [pscustomobject]@{ State = (Join-Path $root 'multi-pending-1\state') }
    $mp2 = [pscustomobject]@{ State = (Join-Path $root 'multi-pending-2\state') }
    $null = New-Item -ItemType Directory -Path $mp1.State -Force
    $null = New-Item -ItemType Directory -Path $mp2.State -Force
    foreach ($pair in @(
        @{ Case=$mp1; Records=@($verifiedPending, $legacyPending) },
        @{ Case=$mp2; Records=@($legacyPending, $verifiedPending) })) {
        $dir = Join-Path $pair.Case.State 'threads\same-chat'; $null = New-Item -ItemType Directory -Path $dir -Force
        Write-V2Json (Join-Path $dir '.pending-a.json') $pair.Records[0]
        Write-V2Json (Join-Path $dir '.pending-b.json') $pair.Records[1]
    }
    $ctxMp1 = Get-OrchChatStatusContext -Root $mp1.State -NowUtc $now
    $ctxMp2 = Get-OrchChatStatusContext -Root $mp2.State -NowUtc $now
    Check 'verified pending wins over a stale same-chat record in both enumeration orders' (
        [bool]$ctxMp1.ByName['same-chat'].Verified -and [bool]$ctxMp2.ByName['same-chat'].Verified -and
        [int]$ctxMp1.ByName['same-chat'].ProcessId -eq 7777 -and [int]$ctxMp2.ByName['same-chat'].ProcessId -eq 7777) "one=$($ctxMp1.ByName['same-chat'].ProcessId)/$($ctxMp1.ByName['same-chat'].Verified) two=$($ctxMp2.ByName['same-chat'].ProcessId)/$($ctxMp2.ByName['same-chat'].Verified)"
    $mpRows = @([pscustomobject]@{ name='same-chat'; title='Same chat'; state='working'; carrier='claude'; lastActivityUtc=$now.ToString('o') })
    $mpBadge = 0
    foreach ($mpCase in @($mp1, $mp2)) {
        $mpState = Get-OrchChatState -Root $mpCase.State -Rows $mpRows -ServerMode -NowUtc $now
        $mpRow = @($mpState.sidebar[0].rows | Where-Object { [string]$_.name -eq 'same-chat' })[0]
        $mpAgent = @($mpState.orch.ops.agents | Where-Object { [string]$_.name -eq 'same-chat' })[0]
        if ($null -ne $mpRow -and [string]$mpRow.stateWord -eq 'running' -and [string]$mpRow.carrier -eq 'codex' -and $null -ne $mpAgent -and [string]$mpAgent.provider -eq 'codex') { $mpBadge++ }
    }
    Check 'the snapshot provider/icon/list use the verified winner, not the stale first file' ($mpBadge -eq 2) "matches=$mpBadge"
    $chat = [ordered]@{ serverMode=$false; selected='grandplan'; sidebar=@([ordered]@{ group='Grand Orchestrator'; rows=@([ordered]@{ name='grandplan'; title='Grand Orchestrator'; state='idle'; carrier='claude' }) }); threads=@{}; info=@{}; mode='claude'; orch=[ordered]@{ ops=$ops; holds=@(); queue=@(); decisions=@(); delegations=@(); fleet=@(); budget='mode=claude' } }
    $html = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat=$chat }) -IncludeData
    $chips = Get-OrchUsageTopChipsHtml $ops
    $chipCount = ([regex]::Matches($chips, 'class="top-chip"')).Count
    $unityPos = $chips.IndexOf('data-op="unity"'); $unityNextPos = $chips.IndexOf('data-op="unity-next"'); $blenderPos = $chips.IndexOf('data-op="blender"'); $balancePos = $chips.IndexOf('data-op="balance"'); $codexPos = $chips.IndexOf('data-weekly="codex"'); $claudePos = $chips.IndexOf('data-weekly="claude"'); $agyPos = $chips.IndexOf('data-op="antigravity"')
    Check 'the top bar holds the eight operational chips (incl. Antigravity) and no right rail' ($chipCount -eq 8 -and $agyPos -ge 0 -and -not $html.Contains('class="chat-rail"') -and -not $html.Contains('id="chat-rail-body"')) "chips=$chipCount agy=$agyPos"
    Check 'chip order: Unity slot, Unity next, Blender, DeepSeek paid, Codex weekly, Claude weekly' ($unityPos -ge 0 -and $unityPos -lt $unityNextPos -and $unityNextPos -lt $blenderPos -and $blenderPos -lt $balancePos -and $balancePos -lt $codexPos -and $codexPos -lt $claudePos) "u=$unityPos un=$unityNextPos b=$blenderPos bal=$balancePos c=$codexPos cl=$claudePos"
    Check 'the chips show only remaining percentages, 0% left for Claude and 96% for Codex' ($chips -match '0% left \(manual\)' -and $chips -match '96% left' -and $chips -notmatch '\d+% used' -and $chips -notmatch '5-hour') ''
    Check 'the operational chips name the paid balance and Blender activity' ($chips -match '\$34\.86 USD' -and $chips -match '2 running') ''
    Check 'server-rendered chips carry matching Unity, Blender, DeepSeek, Codex and Claude marks' ($chips -match '(?s)data-op="unity".*?ico-unity' -and $chips -match '(?s)data-op="blender".*?ico-blender' -and $chips -match '(?s)data-op="balance".*?ico-deepseek' -and $chips -match '(?s)data-weekly="codex".*?provider-codex' -and $chips -match '(?s)data-weekly="claude".*?ico-claude') ''
    $css = (Get-OrchUsageChatCss) + "`n" + (Get-OrchUsageUxCss)
    Check 'chip CSS wraps inside the bar and never scrolls sideways' ($css -match '\.top-chips\{[^}]*flex-wrap:wrap' -and $css -match '\.top-chip\{[^}]*max-width:100%' -and -not ($css -match '\.tabs-bar \.tabs\{[^}]*overflow-x:auto')) ''
    try { Remove-Item -LiteralPath (Join-Path $usage 'weekly-left-manual.json') -ErrorAction SilentlyContinue } catch { }
    Write-V2Json (Join-Path $usage 'claude-plan.json') ([ordered]@{ asOfUtc=$now.AddHours(-8).ToString('yyyy-MM-ddTHH:mm:ssZ'); windows=@([ordered]@{ label='Weekly · all models'; percentUsed=99; resetsAt='' }) })
    Write-V2Json (Join-Path $usage 'weekly-observations.json') ([ordered]@{ version=1; observations=@(
        [ordered]@{ provider='claude'; windowDurationMins=10080; usedPercent=100; asOfUtc=$now.AddHours(-7).ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); source='user.say 895' }
    ) })
    $opsStale = Get-OrchChatOps -Root $r -Mode 'claude' -State $state -Rows $rows -NowUtc $now
    $chatStale = [ordered]@{ serverMode=$false; selected='grandplan'; sidebar=@([ordered]@{ group='Grand Orchestrator'; rows=@([ordered]@{ name='grandplan'; title='Grand Orchestrator'; state='idle'; carrier='claude' }) }); threads=@{}; info=@{}; mode='claude'; orch=[ordered]@{ ops=$opsStale; holds=@(); queue=@(); decisions=@(); delegations=@(); fleet=@(); budget='mode=claude' } }
    $htmlStale = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat=$chatStale }) -IncludeData
    $chipsStale = Get-OrchUsageTopChipsHtml $opsStale
    Check 'an expired manual Claude reading is shown as stale 0% in the actual chips' ($chipsStale -match '0% left \(stale\)' -and [bool]$opsStale.weekly.claude.stale) ''
    $js = Get-OrchUsageChatScript
    Check 'browser redraw updates the seven chips in place from the state poll' ($js.Contains('function renderTopChips') -and $js.Contains('function topChipSet') -and $js.Contains('renderTopChips()') -and $js -notmatch 'function railOrch|function railOps') ''
    Check 'browser chip updates keep the same ops order and safe text' ($js.Contains('"unity-next"') -and $js.Contains('"weekly-"+p') -and $js.Contains('textContent=value')) ''
    $null = Add-OrchThreadMessage -Root $r -Name 'grandplan' -From 'system' -Text 'ROOT-FEED-VISIBLE' -SourceId 'probe:feed'
    $chatState = Get-OrchChatState -Root $r -Rows $rows -ServerMode
    $gpThread = @($chatState.threads['grandplan'])
    Check 'the background chat snapshot carries ops into chat.orch' ($null -ne $chatState.orch.ops -and $null -ne $chatState.orch.ops.weekly -and @($chatState.orch.ops.agents).Count -ge 1) ''
    Check 'the pinned root feed is embedded in chat.threads, not only fetched over HTTP' ($gpThread.Count -ge 1 -and [string]$gpThread[0].text -eq 'ROOT-FEED-VISIBLE') "count=$($gpThread.Count)"
}

} finally {
    foreach ($n in $envNames) { if ($null -eq $saved[$n]) { Remove-Item -Path ('env:' + $n) -ErrorAction SilentlyContinue } else { Set-Item -Path ('env:' + $n) -Value $saved[$n] } }
}
"chat console rail v2: passes=$($script:passes) failures=$($script:failures). Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
