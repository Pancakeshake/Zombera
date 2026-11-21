# Test-CoordinatorSolWorker.ps1 - Sol worker registration, review routing and Claude->Sol fallback.
# Offline only: fake Codex launcher, fixture quota cache and temp state roots. No provider calls.
[CmdletBinding()]
param([string] $LabRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($LabRoot)) { $LabRoot = $repo }
$state = Join-Path $LabRoot ('test-state\coordinator-sol-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $state -Force
. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
. (Join-Path $repo 'scripts\orch\OrchOrchestratorProfiles.ps1')
. (Join-Path $repo 'scripts\orch\OrchPromptPolicies.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreadGrandPlanProfiles.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsagePageChatComposerHtml.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsagePageChatComposerScript.ps1')

$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name $Detail" }
}
function Write-TestText([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function New-Quota([double] $Left, [bool] $Stale = $false) {
    return [pscustomobject]@{ available=$true; unknown=$false; stale=$Stale; leftPercent=$Left; asOfUtc='2026-11-07T07:40:06Z' }
}
function Write-Config {
    param([double] $Threshold = 15, [string] $Selected = 'claude55-opus-high', [string[]] $Workers = @('sol','luna'))
    $config = [ordered]@{ selectedProfile=$Selected; lowUsageThresholdPercent=$Threshold; workerAuto=$true; workers=@($Workers) }
    Write-TestText (Join-Path $state 'usage\orchestrator-profiles.json') ((ConvertTo-Json -InputObject $config -Depth 5) + "`n")
}

# Fixture seams: quota, Codex model catalog and non-Codex worker availability stay offline.
$script:quota = @{
    codex = (New-Quota 80)
    claude = (New-Quota 0)
}
function Get-OrchWeeklyLeft { param([string] $Root, [string] $Provider, [DateTime] $NowUtc) return $script:quota[$Provider] }
function Get-OrchCodexModelMetadata {
    param([string] $Model)
    if ($Model -in @('gpt-6.2-astra','gpt-6.2-astra')) {
        return [pscustomobject]@{ slug=$Model; supported=$true; efforts=@('low','medium','high','xhigh'); modalities=@('text','image') }
    }
    return $null
}
$script:realAvailability = ${function:Get-OrchWorkerAvailability}
function Get-OrchWorkerAvailability {
    param([string] $Root, [string] $Id, [DateTime] $NowUtc = [DateTime]::UtcNow)
    if ($Id -in @('luna','sol')) { return (& $script:realAvailability -Root $Root -Id $Id -NowUtc $NowUtc) }
    $provider = 'local'; $model = 'qwen2.5-coder:7b'
    if ($Id -eq 'deepseek') { $provider = 'deepseek'; $model = 'deepseek-flash' }
    return [pscustomobject]@{ available=$true; reason=''; provider=$provider; model=$model }
}

# Threshold 0 is a real value ("exhausted only"), not a missing value replaced by 15.
Write-Config -Threshold 0
$config = Read-OrchProfileConfig $state
$catalog = Get-OrchOrchestratorCatalog -Root $state
Check 'threshold 0 is stored and surfaced as 0, never as the default 15' `
    ([double]$config.lowUsageThresholdPercent -eq 0 -and [double]$catalog.usageRouting.lowUsageThresholdPercent -eq 0) `
    ('config=' + [string]$config.lowUsageThresholdPercent + ' routing=' + [string]$catalog.usageRouting.lowUsageThresholdPercent)

$pool = @((Get-OrchWorkerPool -Root $state).workers)
$sol = @($pool | Where-Object { [string]$_.id -eq 'sol' })
Check 'the worker catalog publishes Sol as a selected Codex gpt-6.2-astra worker' `
    ($sol.Count -eq 1 -and [bool]$sol[0].selected -and [bool]$sol[0].available -and
     [string]$sol[0].provider -eq 'codex' -and [string]$sol[0].model -eq 'gpt-6.2-astra') `
    (($sol | ConvertTo-Json -Compress -Depth 4))

$review = Resolve-OrchWorkerRoutingPolicy -Root $state -Task 'Review this change for correctness risks' `
    -WorkerAuto $true -Workers @('sol','luna')
Check 'Auto review prefers Sol over Luna' `
    ($review.ok -and [string]$review.worker -eq 'sol' -and [string]$review.taskType -eq 'reasoning-review') ([string]$review.reason)

$implementation = Resolve-OrchWorkerRoutingPolicy -Root $state -Task 'Implement the specified feature' `
    -WorkerAuto $false -Workers @('sol','luna') -SelectedWorker 'luna'
Check 'Sol does not replace the explicit implementation worker choice' `
    ($implementation.ok -and [string]$implementation.worker -eq 'luna') ([string]$implementation.reason)

$disabled = Resolve-OrchWorkerRoutingPolicy -Root $state -Task 'Review this change' `
    -WorkerAuto $false -Workers @('luna') -SelectedWorker 'sol'
Check 'a disabled Sol worker is refused outside the checked pool' `
    (-not $disabled.ok -and [string]$disabled.reason -match 'excluded from the checked pool') ([string]$disabled.reason)
Write-Config -Threshold 0 -Workers @('luna')
$disabledSol = @((Get-OrchWorkerPool -Root $state).workers | Where-Object { [string]$_.id -eq 'sol' })[0]
Check 'Sol is disabled when the configured worker pool omits it' (-not [bool]$disabledSol.selected) ''
Write-Config -Threshold 0 -Workers @('sol','luna')
$refusedLaunch = Start-OrchThreadWorkerTurn -Root $state -Name 'child-sol-off' -Text 'Review this change' `
    -MessageId 'sol-off-msg' -WorkerId 'sol' -WorkerAuto $false -Workers @('luna')
$refusedPending = @(Get-OrchThreadPendingFiles -Root $state -Name 'child-sol-off')
Check 'a disabled Sol worker never posts or starts a turn' `
    (-not $refusedLaunch.ok -and [string]$refusedLaunch.status -eq 'refused' -and $refusedPending.Count -eq 0) ([string]$refusedLaunch.note)

# A fake Codex launcher proves the Sol launch identity and the collection path.
$capture = Join-Path $state 'sol-codex-capture.json'
$fake = Join-Path $state 'fake-sol-codex.ps1'
Write-TestText $fake @'
[CmdletBinding()]
param([string]$TaskFile,[string]$LabRoot,[string]$WorkDir,[int]$TimeoutSec,[switch]$ResultJson,[string]$Role,[string]$Model,[string]$ReasoningEffort,[string]$ProfileId,[string]$Address,[string[]]$Image,[string]$Tier = 'mechanical')
$capture = [ordered]@{ taskFile=$TaskFile; role=$Role; model=$Model; effort=$ReasoningEffort; profileId=$ProfileId; address=$Address; image=@($Image) }
[IO.File]::WriteAllText($env:ORCH_TEST_WORKER_CAPTURE, (ConvertTo-Json -InputObject $capture -Depth 6 -Compress))
$record = [ordered]@{ provider='codex'; ok=$true; exitCode=0; final='REPLY: sol worker result'; runDir=''; model=$Model; effort=$ReasoningEffort; role=$Role; sessionId='fake-sol-session' }
[Console]::Out.WriteLine(($record | ConvertTo-Json -Compress -Depth 6))
'@
$env:ORCH_TEST_THREAD_CODEX_LAUNCHER = $fake
$env:ORCH_TEST_WORKER_CAPTURE = $capture
Write-Config -Threshold 0 -Workers @('sol')
$launched = Start-OrchThreadWorkerTurn -Root $state -Name 'child-sol' -Text 'Review this change for correctness risks' `
    -MessageId 'sol-msg' -WorkerAuto $true -Workers @('sol')
$pendingPath = $null
$deadline = [DateTime]::UtcNow.AddSeconds(10)
while ([DateTime]::UtcNow -lt $deadline -and $null -eq $pendingPath) {
    $pendingFiles = @(Get-OrchThreadPendingFiles -Root $state -Name 'child-sol')
    if ($pendingFiles.Count -gt 0) { $pendingPath = [string]$pendingFiles[0] } else { Start-Sleep -Milliseconds 50 }
}
$pending = if ($null -ne $pendingPath) { Read-OrchThreadPending $pendingPath } else { $null }
$deadline = [DateTime]::UtcNow.AddSeconds(10)
while ([DateTime]::UtcNow -lt $deadline -and -not [IO.File]::Exists($capture)) { Start-Sleep -Milliseconds 50 }
$captured = $null
if ([IO.File]::Exists($capture)) { $captured = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($capture, [Text.Encoding]::UTF8)) }
Check 'Sol launches through the Codex path as gpt-6.2-astra/high worker' `
    ($launched.ok -and $null -ne $captured -and [string]$captured.model -eq 'gpt-6.2-astra' -and
     [string]$captured.effort -eq 'high' -and [string]$captured.profileId -eq 'gpt62-astra-high' -and
     [string]$captured.role -eq 'worker' -and [string]$captured.address -eq 'child-sol' -and
     $null -ne $pending -and [string]$pending.provider -eq 'codex' -and [string]$pending.model -eq 'gpt-6.2-astra' -and
     [string]$pending.workerId -eq 'sol') `
    ('launch=' + [string]$launched.note + ' captured=' + (($captured | ConvertTo-Json -Compress -Depth 4)))
if ($null -ne $pending -and [int]$pending.pid -gt 0) {
    $deadline = [DateTime]::UtcNow.AddSeconds(10)
    while ([DateTime]::UtcNow -lt $deadline -and $null -ne (Get-Process -Id ([int]$pending.pid) -ErrorAction SilentlyContinue)) { Start-Sleep -Milliseconds 50 }
}
$null = Collect-OrchThreadRuns -Root $state
$solReply = @(Read-OrchThreadMessages -Root $state -Name 'child-sol' | Where-Object { [string]$_.from -eq 'worker' })
Check 'collection records the Sol worker reply with its Codex identity' `
    ($solReply.Count -eq 1 -and [string]$solReply[0].workerId -eq 'sol' -and
     [string]$solReply[0].provider -eq 'codex' -and [string]$solReply[0].model -eq 'gpt-6.2-astra') `
    ('replies=' + [string]$solReply.Count)
Remove-Item Env:ORCH_TEST_THREAD_CODEX_LAUNCHER,Env:ORCH_TEST_WORKER_CAPTURE -ErrorAction SilentlyContinue

# Measured Sol evidence is recognized for the Codex/gpt-6.2-astra identity.
$evidence = Join-Path $state 'evidence'
$null = New-Item -ItemType Directory -Path (Join-Path $evidence 'assignments') -Force
$evidenceTask = [ordered]@{ id='cal-sol-review'; routingTaskType='reasoning-review'; evidenceKind='measured'; minScore=0.8 }
Write-TestText (Join-Path $evidence 'assignments\assignments.json') ((ConvertTo-Json -InputObject @{ tasks=@($evidenceTask) } -Depth 6) + "`n")
function New-SolTrialRow {
    param([string] $Agent, [string] $Model, [string] $SampleId, [double] $Score, [string] $Effort)
    $row = [ordered]@{
        taskId='cal-sol-review'; agent=$Agent; model=$Model; trialId='trial-sol'; sampleId=$SampleId
        utc=[DateTime]::UtcNow.ToString('o'); ok=$true; inputTokens=10; outputTokens=5; cacheReadTokens=0
        costUsd=0.1; wallMs=100; score=$Score; scorer='exact-normalized'; notes=''
        sourceCommit='fixture'; catalogSha='fixture'; promptWrapperVersion='fixture'; profile='fixture'; effort=$Effort
    }
    return (ConvertTo-Json -InputObject $row -Compress -Depth 6)
}
$rows = @(
    (New-SolTrialRow 'codex' 'gpt-6.2-astra' 's1' 1.0 'high'),
    (New-SolTrialRow 'codex' 'gpt-6.2-astra' 's2' 1.0 'high'),
    (New-SolTrialRow 'codex' 'gpt-6.2-astra' 's1' 0.8 'medium'),
    (New-SolTrialRow 'codex' 'gpt-6.2-astra' 's2' 0.8 'medium')
)
Write-TestText (Join-Path $evidence 'assignments\trials.jsonl') ((@($rows) -join "`n") + "`n")
$solCandidate = [pscustomobject]@{ id='sol'; provider='codex'; model='gpt-6.2-astra' }
$lunaCandidate = [pscustomobject]@{ id='luna'; provider='codex'; model='gpt-6.2-astra' }
$tierZero = [pscustomobject]@{ tier=0; low=$false; exhausted=$false }
$bench = Get-OrchWorkerAutoBenchmark -Root $evidence -TaskType 'reasoning-review' `
    -Candidates @($solCandidate,$lunaCandidate) -Order @('sol','luna') `
    -Allowance @{ sol=$tierZero; luna=$tierZero } -NowUtc ([DateTime]::UtcNow)
Check 'measured Sol evidence qualifies as the review winner' `
    ($bench.state -eq 'qualified' -and [string]$bench.winner -eq 'sol' -and
     $null -ne $bench.stats['sol'] -and [int]$bench.stats['sol'].runs -eq 2) ([string]$bench.reason)

# Threshold 0 switches only on exhaustion; a stale reading never switches; a fresh >0 switches back.
Write-Config -Threshold 0
$script:quota.claude = (New-Quota 5)
$fiveLeft = Resolve-OrchEffectiveProfile -Root $state -RequestedProfile 'claude55-opus-high'
Check 'threshold 0 keeps Claude at 5% left' `
    ($fiveLeft.ok -and [string]$fiveLeft.effectiveProfile -eq 'claude55-opus-high') ([string]$fiveLeft.reason)
$script:quota.claude = (New-Quota 0)
$exhausted = Resolve-OrchEffectiveProfile -Root $state -RequestedProfile 'claude55-opus-high'
Check 'threshold 0 switches to Sol at 0% left with the fallback reason' `
    ($exhausted.ok -and [string]$exhausted.effectiveProfile -eq 'gpt62-astra-high' -and
     [string]$exhausted.reason -match 'Claude weekly quota exhausted' -and
     [string]$exhausted.reason -match 'GPT-6.2 Astra is orchestrating until Claude quota returns') ([string]$exhausted.reason)
$script:quota.claude = (New-Quota 40)
$returned = Resolve-OrchEffectiveProfile -Root $state -RequestedProfile 'claude55-opus-high'
Check 'a fresh >0% Claude reading switches back to Claude' `
    ($returned.ok -and [string]$returned.effectiveProfile -eq 'claude55-opus-high') ([string]$returned.reason)
$script:quota.claude = (New-Quota 0 -Stale $true)
$stale = Resolve-OrchEffectiveProfile -Root $state -RequestedProfile 'claude55-opus-high'
Check 'a stale Claude reading never switches to Sol' `
    ([string]$stale.effectiveProfile -ne 'gpt62-astra-high' -and [string]$stale.reason -match 'stale') ([string]$stale.reason)
$script:quota.claude = (New-Quota 12)
Write-Config -Threshold 15
$threshold15 = Resolve-OrchEffectiveProfile -Root $state -RequestedProfile 'claude55-opus-high'
Check 'a configured 15% threshold still shares at 12% left' `
    ($threshold15.ok -and [string]$threshold15.effectiveProfile -eq 'gpt62-astra-high') ([string]$threshold15.reason)

# The coordinator instruction is conditional on Claude/Sol and names the enabled workers.
Write-Config -Threshold 0 -Workers @('sol','luna')
$catalog = Get-OrchOrchestratorCatalog -Root $state
$claudeProfile = @($catalog.profiles | Where-Object { [string]$_.id -eq 'claude55-opus-high' })[0]
$solProfile = @($catalog.profiles | Where-Object { [string]$_.id -eq 'gpt62-astra-high' })[0]
$lunaProfile = @($catalog.profiles | Where-Object { [string]$_.id -eq 'gpt62-astra-medium' })[0]
$taskPath = Join-Path $state 'coordinator-task.md'
$task = [pscustomobject]@{ Path=$taskPath; Text=("## User message`r`n" + 'Review this change.') }
$null = Add-OrchGrandPlanProfileTaskContext -Root $state -Task $task -Profile $claudeProfile `
    -RequestedProfile 'claude55-opus-high' -RoutingReason 'fixture' -WorkerAuto $true -Workers @('sol','luna')
$claudeText = [IO.File]::ReadAllText($taskPath, [Text.Encoding]::UTF8)
$coordinatorLines = @($claudeText -split "`r?`n" | Where-Object { $_ -match 'Coordinator mode|Keep your own token use low|Select only a checked' })
Check 'Claude coordinator text plans/routes/reviews and delegates to the enabled workers' `
    ($claudeText.Contains('Coordinator mode: plan, route and review only') -and
     $claudeText.Contains('delegate implementation and file edits to the enabled workers: sol, luna') -and
     $claudeText.Contains('Keep your own token use low')) ''
Check 'the coordinator instruction stays at eight lines or fewer' ($coordinatorLines.Count -le 8) ([string]$coordinatorLines.Count)
$solTaskPath = Join-Path $state 'sol-coordinator-task.md'
$solTask = [pscustomobject]@{ Path=$solTaskPath; Text=("## User message`r`n" + 'Review this change.') }
$null = Add-OrchGrandPlanProfileTaskContext -Root $state -Task $solTask -Profile $solProfile `
    -RequestedProfile 'claude55-opus-high' -RoutingReason 'fallback' -WorkerAuto $true -Workers @('sol','luna')
$solText = [IO.File]::ReadAllText($solTaskPath, [Text.Encoding]::UTF8)
Check 'the Sol fallback coordinator receives the same delegation instruction' `
    ($solText.Contains('effectiveProfile: gpt62-astra-high') -and $solText.Contains('Coordinator mode: plan, route and review only')) ''
$lunaTaskPath = Join-Path $state 'luna-coordinator-task.md'
$lunaTask = [pscustomobject]@{ Path=$lunaTaskPath; Text=("## User message`r`n" + 'Review this change.') }
$null = Add-OrchGrandPlanProfileTaskContext -Root $state -Task $lunaTask -Profile $lunaProfile `
    -RequestedProfile 'gpt62-astra-medium' -RoutingReason 'fixture' -WorkerAuto $true -Workers @('sol','luna')
$lunaText = [IO.File]::ReadAllText($lunaTaskPath, [Text.Encoding]::UTF8)
Check 'the non-coordinator profile does not receive the delegation block' (-not $lunaText.Contains('Coordinator mode: plan, route and review only')) ''

# The composer offers Sol next to Luna in the same checked worker-chip style.
function ConvertTo-OrchUsageChatText { param([string] $Text) return [string]$Text }
$composerHtml = Get-OrchUsageChatComposerHtml -SelectedName 'grandplan' -Title 'Grand Orchestrator' -IsServer $true
Check 'the composer HTML offers a checked GPT-6.2 Astra High worker chip next to Luna' `
    ($composerHtml.Contains('value="sol" checked') -and $composerHtml.Contains('> Sol (Astra high)</label>') -and
     $composerHtml.IndexOf('value="luna"') -lt $composerHtml.IndexOf('value="sol"')) ''
$composerScript = Get-OrchUsageChatComposerScript
Check 'the composer worker catalog includes the Sol label' `
    ($composerScript.Contains('{id:"sol",label:"Sol (Astra high)"}')) ''

Write-Host "coordinator sol worker: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
