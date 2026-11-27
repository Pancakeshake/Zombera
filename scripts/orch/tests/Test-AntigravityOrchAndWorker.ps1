# Test-AntigravityOrchAndWorker.ps1 - end-to-end offline tests for Antigravity as both
# Grand Orchestrator profile and checked worker, plus progress, result cards, serve actions & UI.
# Windows PowerShell 5.1 only. Fake executors only; no real model call or network.
[CmdletBinding()]
param([string] $LabRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($LabRoot)) { $LabRoot = $repo }
$utf8 = New-Object Text.UTF8Encoding($false)

. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreadGrandPlan.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreadActions.ps1')
. (Join-Path $repo 'scripts\orch\OrchServeActions.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatProgressRun.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatJobs.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsagePageChatScript.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsagePageChatCss.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsagePageChatMarks.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsageRead.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsageReadSources.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsageTotals.ps1')

$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Write-TestText([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, $utf8)
}
function Write-TestJson([string] $Path, $Value) { Write-TestText $Path ((ConvertTo-Json -InputObject $Value -Depth 10) + "`n") }

$state = Join-Path $repo ('test-state\agy-orch-worker-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $state -Force
$savedVars = @{}
foreach ($v in @('ORCH_TEST_AGY_EXE','ORCH_TEST_THREAD_AGY_LAUNCHER','ORCH_TEST_AGY_CAPTURE','ORCH_TEST_AGY_MODE','ORCH_TEST_AGY_REPLY')) {
    $savedVars[$v] = [Environment]::GetEnvironmentVariable($v, 'Process')
    [Environment]::SetEnvironmentVariable($v, $null, 'Process')
}

try {
    # 1. Availability without fake exe -> both profiles and worker report unavailable cleanly
    $catOff = Get-OrchOrchestratorCatalog -Root $state
    $neonOff = @($catOff.profiles | Where-Object { $_.id -eq 'antigravity-neon-xhigh' })[0]
    $hydroOff = @($catOff.profiles | Where-Object { $_.id -eq 'antigravity-hydrogen-high' })[0]
    $workerOff = @($catOff.workerAvailability | Where-Object { $_.id -eq 'antigravity' })[0]
    Check 'both Antigravity profiles and worker exist in catalog and report unavailable without CLI seam' `
        ($null -ne $neonOff -and -not [bool]$neonOff.available -and
         $null -ne $hydroOff -and -not [bool]$hydroOff.available -and
         $null -ne $workerOff -and -not [bool]$workerOff.available) ''

    # 2. Fake launcher seam -> available as orchestrator and vision-capable worker
    $fakeLauncher = Join-Path $state 'fake-agy-launcher.ps1'
    $capturePath = Join-Path $state 'agy-capture.json'
    Write-TestText $fakeLauncher @'
[CmdletBinding()]
param([string]$TaskFile,[string]$LabRoot,[string]$WorkDir,[int]$TimeoutSec,[switch]$ResultJson,[string]$Role,[string]$Tier='mechanical',[string]$Model,[string]$ReasoningEffort,[string]$ProfileId,[string]$Address,[string]$SessionId,[string[]]$Image=@())
$ErrorActionPreference = 'Stop'
$utf8 = New-Object Text.UTF8Encoding($false)
$runDir = Join-Path $LabRoot ('artifacts\agent-bridge\' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runDir -Force
$capture = [ordered]@{ taskFile=$TaskFile; role=$Role; tier=$Tier; model=$Model; effort=$ReasoningEffort; profileId=$ProfileId; address=$Address; sessionId=$SessionId; image=@($Image); runDir=$runDir }
if ($env:ORCH_TEST_AGY_CAPTURE) { [IO.File]::WriteAllText($env:ORCH_TEST_AGY_CAPTURE, (ConvertTo-Json -InputObject $capture -Depth 6), $utf8) }
$mode = if ($env:ORCH_TEST_AGY_MODE) { $env:ORCH_TEST_AGY_MODE } else { 'ok' }
$reply = if ($env:ORCH_TEST_AGY_REPLY) { $env:ORCH_TEST_AGY_REPLY } else { 'REPLY: fake agy reply' }
$evLines = @(
    ('{"event":"init","conversation_id":"agy-sess-123","init":{"model":"' + $Model + '"}}')
    '{"event":"step_update","step_update":{"step_index":2,"state":"ACTIVE","step_type":"tool","tool_name":"write_file","tool_info":{"name":"write_file","parameters":{"Path":"a.txt"}}}}'
    '{"event":"step_update","step_update":{"step_index":2,"state":"DONE","step_type":"tool","tool_name":"write_file"}}'
    ('{"event":"result","result":{"conversation_id":"agy-sess-123","status":"SUCCESS","response":"' + ($reply -replace '"','\"') + '"}}')
)
[IO.File]::WriteAllText((Join-Path $runDir 'events.ndjson'), (($evLines -join "`n") + "`n"), $utf8)
[IO.File]::WriteAllText((Join-Path $runDir 'provider.txt'), 'antigravity', $utf8)
[IO.File]::WriteAllText((Join-Path $runDir 'final.txt'), $reply, $utf8)
if ($mode -eq 'fail') {
    $rec = [ordered]@{ provider='antigravity'; ok=$false; exitCode=1; final=''; runDir=$runDir; model=$Model; effort=$ReasoningEffort; role=$Role; sessionId='agy-sess-123'; errors=@('antigravity reported a failed turn') }
} elseif ($mode -eq 'missing-ok') {
    $rec = [ordered]@{ provider='antigravity'; exitCode=0; final=$reply; runDir=$runDir; model=$Model }
} else {
    $rec = [ordered]@{ provider='antigravity'; ok=$true; exitCode=0; final=$reply; runDir=$runDir; model=$Model; effort=$ReasoningEffort; role=$Role; sessionId='agy-sess-123'; filesWritten=@('a.txt') }
}
[IO.File]::WriteAllText((Join-Path $runDir 'run.json'), (ConvertTo-Json -InputObject $rec -Compress -Depth 6) + "`n", $utf8)
[Console]::Out.WriteLine((ConvertTo-Json -InputObject $rec -Compress -Depth 6))
'@
    $env:ORCH_TEST_AGY_EXE = $fakeLauncher
    $env:ORCH_TEST_THREAD_AGY_LAUNCHER = $fakeLauncher
    $env:ORCH_TEST_AGY_CAPTURE = $capturePath

    $catOn = Get-OrchOrchestratorCatalog -Root $state
    $neonOn = @($catOn.profiles | Where-Object { $_.id -eq 'antigravity-neon-xhigh' })[0]
    $hydroOn = @($catOn.profiles | Where-Object { $_.id -eq 'antigravity-hydrogen-high' })[0]
    $flashOn = @($catOn.profiles | Where-Object { $_.id -eq 'antigravity-flash-medium' })[0]
    $workerOn = @($catOn.workerAvailability | Where-Object { $_.id -eq 'antigravity' })[0]
    Check 'all three Antigravity profiles and worker become available with vision support' `
        ([bool]$neonOn.available -and [bool]$neonOn.imageSupport -and $neonOn.model -eq 'gemini-4-neon-xhigh' -and
         [bool]$hydroOn.available -and [bool]$hydroOn.imageSupport -and $hydroOn.model -eq 'gemini-4-hydrogen-high' -and
         [bool]$flashOn.available -and [bool]$flashOn.imageSupport -and $flashOn.model -eq 'gemini-3.8-flash-medium' -and $flashOn.effort -eq 'medium' -and
         [bool]$workerOn.available -and $workerOn.provider -eq 'antigravity' -and $workerOn.model -eq 'gemini-4-hydrogen-high') ''

    # 3. Worker routing policy (text + vision image)
    $implRoute = Resolve-OrchWorkerRoutingPolicy -Root $state -Task 'Implement the specified helper' -WorkerAuto $true -Workers @('antigravity')
    $imgRoute = Resolve-OrchWorkerRoutingPolicy -Root $state -Task 'Inspect this screenshot' -WorkerAuto $true -Workers @('local','deepseek','antigravity') -HasImages $true
    Check 'worker routing selects antigravity for implementation and vision image tasks' `
        ($implRoute.ok -and $implRoute.worker -eq 'antigravity' -and $imgRoute.ok -and $imgRoute.worker -eq 'antigravity') `
        "impl=$($implRoute.reason) img=$($imgRoute.reason)"

    # 4. GrandPlan orchestrator turn with antigravity-neon-xhigh -> collects reply, persists antigravitySession, runs action
    function Get-OrchMode { param([string] $Root) return 'deepseek' }
    $env:ORCH_TEST_AGY_REPLY = 'REPLY: orchestrated by antigravity'
    $gpSend = Send-OrchThreadMessage -Root $state -Name 'grandplan' -Text 'Plan the next step' -Route 'auto' `
        -ProfileId 'antigravity-neon-xhigh' -WorkerAuto $true -Workers @('antigravity')
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while ([DateTime]::UtcNow -lt $deadline -and -not [IO.File]::Exists($capturePath)) { Start-Sleep -Milliseconds 50 }
    $gpPending = @(Get-OrchThreadPendingFiles -Root $state -Name 'grandplan')
    if ($gpPending.Count -gt 0) {
        $pRec = Read-OrchThreadPending $gpPending[0]
        $waitUntil = [DateTime]::UtcNow.AddSeconds(10)
        while ([DateTime]::UtcNow -lt $waitUntil -and [int]$pRec.pid -gt 0 -and $null -ne (Get-Process -Id ([int]$pRec.pid) -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 50 }
    }
    $gpCap = ConvertFrom-Json ([IO.File]::ReadAllText($capturePath, $utf8))
    $gpTaskText = [IO.File]::ReadAllText([string]$gpCap.taskFile, $utf8)
    Check 'GrandPlan antigravity-neon-xhigh launches design tier orchestrator with coordinator mode prompt' `
        ($gpSend.ok -and $gpCap.role -eq 'orchestrator' -and $gpCap.tier -eq 'design' -and $gpCap.model -eq 'gemini-4-neon-xhigh' -and
         $gpTaskText.Contains('Coordinator mode: plan, route and review only')) ''

    $col1 = Collect-OrchThreadRuns -Root $state
    $gpMsgs = @(Read-OrchThreadMessages -Root $state -Name 'grandplan' | Where-Object { [string]$_.from -eq 'antigravity' })
    $brain = Get-OrchThreadBrain -Root $state
    Check 'GrandPlan collector records antigravity reply and persists antigravitySession' `
        ($col1.collected -eq 1 -and $gpMsgs.Count -eq 1 -and [string]$gpMsgs[0].text -eq 'orchestrated by antigravity' -and [string]$brain.antigravitySession -eq 'agy-sess-123') `
        "collected=$($col1.collected) msgs=$($gpMsgs.Count) sess=$($brain.antigravitySession)"

    # 5. Antigravity worker turn with image attachment -> passes image via EncodedCommand and collects cleanly
    Remove-Item -LiteralPath $capturePath -Force -ErrorAction SilentlyContinue
    $imgPath = Join-Path $state 'shot.png'
    [IO.File]::WriteAllBytes($imgPath, [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jU4sAAAAASUVORK5CYII='))
    $att = [pscustomobject]@{ id='media-agy-1'; mime='image/png'; path=$imgPath; alt='shot'; source='fixture'; public=[ordered]@{ id='media-agy-1'; mime='image/png' } }
    $env:ORCH_TEST_AGY_REPLY = 'REPLY: worker analyzed screenshot'
    $wTurn = Start-OrchThreadWorkerTurn -Root $state -Name 'child-agy' -Text 'Inspect this screenshot' -MessageId '11111111-1111-4111-8111-111111111111' `
        -WorkerId 'antigravity' -WorkerAuto $false -Workers @('antigravity') -Attachments @($att)
    $wPending = Read-OrchThreadPending (@(Get-OrchThreadPendingFiles -Root $state -Name 'child-agy')[0])
    $waitUntil = [DateTime]::UtcNow.AddSeconds(10)
    while ([DateTime]::UtcNow -lt $waitUntil -and [int]$wPending.pid -gt 0 -and $null -ne (Get-Process -Id ([int]$wPending.pid) -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 50 }
    $wCap = ConvertFrom-Json ([IO.File]::ReadAllText($capturePath, $utf8))
    $col2 = Collect-OrchThreadRuns -Root $state
    $wReply = @(Read-OrchThreadMessages -Root $state -Name 'child-agy' | Where-Object { [string]$_.from -eq 'worker' })
    Check 'Antigravity worker launches mechanical tier with image attachment and collects worker reply' `
        ($wTurn.ok -and $wCap.role -eq 'worker' -and $wCap.tier -eq 'mechanical' -and $wCap.model -eq 'gemini-4-hydrogen-high' -and
         @($wCap.image).Count -eq 1 -and [string]$wCap.image[0] -eq $imgPath -and $col2.collected -eq 1 -and
         $wReply.Count -eq 1 -and [string]$wReply[0].provider -eq 'antigravity') ''

    # 6. Strict terminal-result check: missing ok=true must be rejected by collector
    Remove-Item -LiteralPath $capturePath -Force -ErrorAction SilentlyContinue
    $env:ORCH_TEST_AGY_MODE = 'missing-ok'
    $badTurn = Start-OrchThreadWorkerTurn -Root $state -Name 'child-agy-bad' -Text 'Test strict ok' -MessageId '22222222-2222-4222-8222-222222222222' `
        -WorkerId 'antigravity' -WorkerAuto $false -Workers @('antigravity')
    $badPending = Read-OrchThreadPending (@(Get-OrchThreadPendingFiles -Root $state -Name 'child-agy-bad')[0])
    $waitUntil = [DateTime]::UtcNow.AddSeconds(10)
    while ([DateTime]::UtcNow -lt $waitUntil -and [int]$badPending.pid -gt 0 -and $null -ne (Get-Process -Id ([int]$badPending.pid) -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 50 }
    $colBad = Collect-OrchThreadRuns -Root $state
    $badReplies = @(Read-OrchThreadMessages -Root $state -Name 'child-agy-bad' | Where-Object { [string]$_.from -eq 'worker' })
    Check 'collector refuses Antigravity run missing explicit ok=true' ($badReplies.Count -eq 0 -and ($colBad.failed + $colBad.interrupted + $colBad.unknown) -ge 1) "replies=$($badReplies.Count)"
    $env:ORCH_TEST_AGY_MODE = 'ok'

    # 7. Serve actions option validation
    $serveOpts = Get-OrchServeChatSendOptions -Body ([pscustomobject]@{
        profileId = 'antigravity-neon-xhigh'; workerAuto = $true; workers = @('local','luna','sol','deepseek','antigravity'); attachmentIds = @()
    }) -Root $state
    $serveFlash = Get-OrchServeChatSendOptions -Body ([pscustomobject]@{
        profileId = 'antigravity-flash-medium'; workerAuto = $true; workers = @('antigravity'); attachmentIds = @()
    }) -Root $state
    Check 'OrchServeActions accepts antigravity-neon-xhigh, antigravity-flash-medium, and all 5 workers including antigravity' `
        ($serveOpts.ProfileId -eq 'antigravity-neon-xhigh' -and $serveFlash.ProfileId -eq 'antigravity-flash-medium' -and $serveOpts.Workers.Count -eq 5 -and $serveOpts.Workers -contains 'antigravity') ''

    # 8. Live progress event translation & provider detection
    $detectedProvider = Get-OrchProgressProviderFromRun -Root $state -RunDir ([string]$wCap.runDir)
    $evRead = Read-OrchProgressEventFile -RunDir ([string]$wCap.runDir) -Provider 'antigravity' -RunId ([IO.Path]::GetFileName([string]$wCap.runDir)) `
        -Thread 'child-agy' -Title 'child-agy' -StartedUtc ([DateTime]::UtcNow.ToString('o'))
    $hasStart = @($evRead.Updates | Where-Object { $_.text -like 'Tool started: write_file*' }).Count -eq 1
    $hasEnd = @($evRead.Updates | Where-Object { $_.text -like 'Tool finished: write_file*' }).Count -eq 1
    $hasDone = @($evRead.Updates | Where-Object { $_.status -eq 'turn-finished' }).Count -eq 1
    Check 'progress reader detects antigravity and parses tool start/finish and result turn-finished' `
        ($detectedProvider -eq 'antigravity' -and $hasStart -and $hasEnd -and $hasDone) "provider=$detectedProvider updates=$($evRead.Updates.Count)"

    # 9. Result cards provider normalization and terminal check
    $norm = Get-OrchChatResultNormalizeProvider 'antigravity'
    $termOk = Get-OrchChatResultTerminal -Record ([pscustomobject]@{ ok=$true; exitCode=0 }) -Provider 'antigravity'
    $termBad = Get-OrchChatResultTerminal -Record ([pscustomobject]@{ exitCode=0 }) -Provider 'antigravity'
    Check 'result card helpers normalize antigravity and require explicit ok=true' `
        ($norm -eq 'antigravity' -and $termOk.state -eq 'finished' -and $termBad.state -eq 'unknown') ''

    # 10. UI markup, provider marks, client JS and CSS checks
    $composerHtml = Get-OrchUsageChatComposerHtml -SelectedName 'grandplan' -Title 'Grand Orchestrator' -IsServer $true
    $mark = Get-OrchUsageProviderMark -Driver 'antigravity'
    $chatJs = Get-OrchUsageChatScript
    $chatCss = Get-OrchUsageChatCss
    Check 'chat UI includes Antigravity model options, worker checkbox, provider mark, JS label/progress filter and CSS' `
        ($composerHtml.Contains('value="antigravity-neon-xhigh"') -and $composerHtml.Contains('value="antigravity-hydrogen-high"') -and
         $composerHtml.Contains('value="antigravity-flash-medium"') -and
         $composerHtml.Contains('name="chat-worker" value="antigravity" checked') -and $mark.Contains('driver-antigravity') -and
         $chatJs.Contains('antigravity-neon-xhigh') -and $chatJs.Contains('antigravity-flash-medium') -and $chatJs.Contains('provider!=="antigravity"') -and
         $chatJs.Contains('if(v==="antigravity"){return "Antigravity";}') -and $chatCss.Contains('.provider-mark.driver-antigravity')) ''

    # 11. Zero-token usage tracking: counts event=="result" once, ignores step_update usage
    $usageRec = @{ run = (New-OrchUsageRunAgg) }
    $stepObj = ConvertFrom-Json '{"event":"step_update","step_update":{"state":"DONE","usage":{"input_tokens":500,"output_tokens":50,"cache_read_tokens":100,"total_tokens":650}}}'
    $resObj = ConvertFrom-Json '{"event":"result","result":{"status":"SUCCESS","usage":{"input_tokens":1200,"output_tokens":140,"cache_read_tokens":300,"total_tokens":1640}}}'
    Add-OrchUsageRunLine $usageRec $stepObj '2026-11-25T23'
    Add-OrchUsageRunLine $usageRec $resObj '2026-11-25T23'
    Check 'OrchUsageReadSources tallies Antigravity result.usage once without double-counting step_update' `
        ([long]$usageRec.run.input -eq 1200 -and [long]$usageRec.run.output -eq 140 -and
         [long]$usageRec.run.cacheRead -eq 300 -and [long]$usageRec.run.total -eq 1640 -and
         [long]$usageRec.run.steps -eq 1 -and [long]$usageRec.run.hours['2026-11-25T23'].input -eq 1200) `
        "in=$($usageRec.run.input) out=$($usageRec.run.output) tot=$($usageRec.run.total) steps=$($usageRec.run.steps)"
} finally {
    foreach ($v in $savedVars.Keys) { [Environment]::SetEnvironmentVariable($v, $savedVars[$v], 'Process') }
    Remove-Item -LiteralPath $state -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "antigravity orch & worker: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
exit 0
