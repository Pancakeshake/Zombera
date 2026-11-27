# Test-WorkerAutoAssignment.ps1 - Auto ranking from cached allowance + comparable evidence.
[CmdletBinding()]
param([string] $LabRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($LabRoot)) { $LabRoot = $repo }
. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
$script:realAvailability = ${function:Get-OrchWorkerAvailability}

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
function Write-TestJson([string] $Path, $Value) { Write-TestText $Path ((ConvertTo-Json -InputObject $Value -Depth 10) + "`n") }
function New-Balance {
    param($Total, [string] $Utc = '', [string] $Currency = 'USD', $Ok = $true, $Available = $true)
    if ([string]::IsNullOrWhiteSpace($Utc)) { $Utc = [DateTime]::UtcNow.ToString('o') }
    return [ordered]@{ ok=$Ok; status='ok'; isAvailable=$Available; currency=$Currency; total=$Total
        granted=0; toppedUp=$Total; utc=$Utc; lastSuccessUtc=$Utc; lastAttemptUtc=$Utc; lastAttemptStatus='ok'; error='' }
}
function New-PolicyState {
    param([string] $Name, $Tasks, [string[]] $Rows, [string[]] $Workers = @('local','luna','deepseek'),
        [bool] $Auto = $true, $Balance = $null)
    $state = Join-Path $repo ('test-state\worker-auto-policy-' + $Name + '-' + [guid]::NewGuid().ToString('N'))
    $assignments = Join-Path $state 'assignments'
    $usage = Join-Path $state 'usage'
    $null = New-Item -ItemType Directory -Path $assignments -Force
    $null = New-Item -ItemType Directory -Path $usage -Force
    Write-TestJson (Join-Path $assignments 'assignments.json') @{ tasks = @($Tasks) }
    $text = ''
    if (@($Rows).Count -gt 0) { $text = (@($Rows) -join "`n") + "`n" }
    Write-TestText (Join-Path $assignments 'trials.jsonl') $text
    Write-TestJson (Join-Path $usage 'orchestrator-profiles.json') ([ordered]@{
        selectedProfile='gpt62-astra-high'; lowUsageThresholdPercent=15; workerAuto=$Auto; workers=@($Workers) })
    if ($null -ne $Balance) { Write-TestJson (Join-Path $usage 'deepseek-balance.json') $Balance }
    return $state
}
function New-TrialRow {
    param([string] $TaskId, [string] $Agent, [string] $Model, [string] $SampleId, $Score,
        [string] $Scorer = 'exact-normalized', $Ok = $true, [string] $Utc = '', [string] $Notes = '',
        [string] $TrialId = 'trial-1', $Cost = 0.1, $Wall = 100)
    if ([string]::IsNullOrWhiteSpace($Utc)) { $Utc = [DateTime]::UtcNow.ToString('o') }
    return (ConvertTo-Json -InputObject ([ordered]@{
        taskId=$TaskId; agent=$Agent; model=$Model; trialId=$TrialId; sampleId=$SampleId; utc=$Utc; ok=$Ok
        inputTokens=10; outputTokens=5; cacheReadTokens=0; costUsd=$Cost; wallMs=$Wall; score=$Score
        scorer=$Scorer; notes=$Notes }) -Compress -Depth 6)
}
function Invoke-Policy {
    param($State, [string] $Task, [string[]] $Workers, [bool] $Auto = $true, [string] $Selected = '', [bool] $HasImages = $false)
    return (Resolve-OrchWorkerRoutingPolicy -Root $State -Task $Task -WorkerAuto $Auto -Workers $Workers `
        -SelectedWorker $Selected -HasImages $HasImages -NowUtc ([DateTime]::UtcNow))
}

$script:availability = @{}
$script:codexQuota = [pscustomobject]@{ known=$true; leftPercent=80.0; reason=''; asOfUtc='' }
$script:modelCalls = 0
$script:availFlip = $false
$script:availCalls = 0
$script:hold = $false
$script:balanceFetchCalls = 0
$script:keyCalls = 0
function Invoke-OrchBalanceFetch { param([string] $Key) $script:balanceFetchCalls++; throw 'fetch must not be called' }
function Get-OrchDeepSeekKey { param([string] $CredentialsPath = '') $script:keyCalls++; throw 'key must not be read' }
function Set-Availability([bool] $Luna = $true, [bool] $DeepSeek = $true, [bool] $Local = $true) {
    $script:availability = @{
        luna = [pscustomobject]@{ available=$Luna; reason=$(if($Luna){''}else{'fresh Codex weekly quota is exhausted'}); provider='codex'; model='gpt-6.2-astra' }
        deepseek = [pscustomobject]@{ available=$DeepSeek; reason=$(if($DeepSeek){''}else{'headless profile does not verify provider deepseek-official with model deepseek-flash'}); provider='deepseek'; model='deepseek-flash' }
        local = [pscustomobject]@{ available=$Local; reason=$(if($Local){''}else{'no healthy 127.0.0.1:11434 RX 6600 backend lists the verified local model'}); provider='local'; model='qwen2.5-coder:7b' }
    }
}
Set-Availability
function Get-OrchWorkerAvailability {
    param([string] $Root, [string] $Id, [DateTime] $NowUtc = [DateTime]::UtcNow)
    if ($script:availFlip -and $Id -eq 'deepseek') {
        $script:availCalls++
        if ($script:availCalls -gt 1) {
            return [pscustomobject]@{ available=$false; reason='worker became unavailable before launch'; provider='deepseek'; model='deepseek-flash' }
        }
    }
    $row = $script:availability[$Id]
    if ($null -eq $row) { return [pscustomobject]@{ available=$false; reason='unknown worker ID'; provider=''; model='' } }
    return $row
}
function Get-OrchCodexModelMetadata {
    param([string] $Model)
    if ($Model -ceq 'gpt-6.2-astra') { return [pscustomobject]@{ slug=$Model; supported=$true; efforts=@('low','medium','high'); modalities=@('text','image') } }
    return $null
}
function Get-OrchProfileQuota {
    param([string] $Root, [string] $Provider, [DateTime] $NowUtc = [DateTime]::UtcNow)
    return $script:codexQuota
}
function Get-OrchReadState { param([string] $Root) return [pscustomobject]@{ State = [pscustomobject]@{ holds = @() } } }
function Test-OrchHoldSet { param($State, [string] $Name) return $script:hold }
function Invoke-OrchOllamaChat {
    param([string] $Model, $Messages, [int] $TimeoutSec, [string] $Root, [string] $Backend)
    $script:modelCalls++
    return [pscustomobject]@{ ok=$true; error=''; reply='local worker result'; model=$Model }
}
function Invoke-OrchThreadDeepSeek {
    param([string] $Root, [string] $Name, [string] $TaskFile, [string] $Lab, [int] $TimeoutSec,
        [string] $MessageId = '', [string] $SessionId = '')
    $script:modelCalls++
    return [pscustomobject]@{ ok=$true; pid=0; stdoutPath=''; stderrPath=''; startedUtc=[DateTime]::UtcNow.ToString('o'); runDir='' }
}
function Invoke-OrchThreadCodex {
    param([string] $Root,[string] $Name,[string] $TaskFile,[string] $Lab,[int] $TimeoutSec,
        [string] $MessageId,[string] $SessionId,[string] $Model,[string] $Effort,[string] $ProfileId,
        [string] $Role,[string] $Address,$Attachments)
    $script:modelCalls++
    return [pscustomobject]@{ ok=$true; pid=0; stdoutPath=''; stderrPath=''; startedUtc=[DateTime]::UtcNow.ToString('o'); runDir='' }
}

$reviewTask = [ordered]@{ id='cal-review'; routingTaskType='reasoning-review'; evidenceKind='measured'; minScore=0.8 }
$implTask = [ordered]@{ id='cal-impl'; routingTaskType='fully-specified-implementation'; evidenceKind='measured'; minScore=0.9 }
$reviewRows = @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 0.7),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 0.7),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 1.0),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 1.0)
)
$lunaRows = @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.7),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.7)
)

$base = New-PolicyState 'base' @() @() @('local','luna','deepseek') $true (New-Balance 5.0)
$basePolicy = Invoke-Policy $base 'Review this change' @('local','luna','deepseek')
Check 'no calibration consent falls back to the deterministic task policy' `
    ($basePolicy.ok -and $basePolicy.worker -eq 'luna' -and $basePolicy.basis -match 'task policy' -and
     $basePolicy.reason -match 'no comparable benchmark' -and $basePolicy.reason -match 'codex 80') $basePolicy.reason

$implLocal = New-PolicyState 'impl-local' @() @() @('local','luna') $true (New-Balance 5.0)
$implPolicy = Invoke-Policy $implLocal 'Implement the specified change' @('local','luna')
Check 'a free local worker is not auto-promoted for file-edit implementation' `
    ($implPolicy.ok -and $implPolicy.worker -eq 'luna' -and $implPolicy.reason -match 'text-only') $implPolicy.reason
$script:codexQuota = [pscustomobject]@{ known=$true; leftPercent=8.0; reason=''; asOfUtc='' }
$implLowPolicy = Invoke-Policy $implLocal 'Implement the specified change' @('local','luna')
Check 'low Codex allowance alone cannot hand implementation to local' `
    ($implLowPolicy.ok -and $implLowPolicy.worker -eq 'luna' -and $implLowPolicy.reason -match 'low codex allowance') $implLowPolicy.reason
$implLocalOnly = New-PolicyState 'impl-local-only' @() @() @('local') $true $null
$localOnlyAuto = Invoke-Policy $implLocalOnly 'Implement the specified change' @('local')
Check 'Auto refuses an implementation when only text-only Local remains' `
    (-not $localOnlyAuto.ok -and [string]$localOnlyAuto.worker -eq '' -and
     $localOnlyAuto.reason -match 'text-only' -and $localOnlyAuto.reason -match 'no eligible worker') $localOnlyAuto.reason
$localOnlyExplicit = Invoke-Policy $implLocalOnly 'Implement the specified change' @('local') $false 'local'
Check 'explicit manual Local selection keeps its existing supported behavior' `
    ($localOnlyExplicit.ok -and $localOnlyExplicit.worker -eq 'local' -and $localOnlyExplicit.basis -eq 'explicit') $localOnlyExplicit.reason
$mixedIntent = Invoke-Policy $implLocalOnly 'Implement the specified change and summarize your tests' @('local')
Check 'a mixed implement+summary brief stays implementation and cannot route to Local' `
    (-not $mixedIntent.ok -and $mixedIntent.taskType -eq 'fully-specified-implementation' -and
     $mixedIntent.reason -match 'text-only') $mixedIntent.reason

$script:codexQuota = [pscustomobject]@{ known=$true; leftPercent=8.0; reason=''; asOfUtc='' }
$conserve = New-PolicyState 'conserve' @() @() @('luna','deepseek','local') $true (New-Balance 5.0)
$conservePolicy = Invoke-Policy $conserve 'Review this change' @('luna','deepseek','local')
Check 'low Codex allowance is conserved when DeepSeek is eligible' `
    ($conservePolicy.ok -and $conservePolicy.worker -eq 'deepseek' -and $conservePolicy.reason -match 'conserved') $conservePolicy.reason

$script:codexQuota = [pscustomobject]@{ known=$true; leftPercent=80.0; reason=''; asOfUtc='' }
$zero = New-PolicyState 'zero' @() @() @('deepseek','luna') $true (New-Balance 0)
$zeroPolicy = Invoke-Policy $zero 'Implement the specified change' @('deepseek','luna')
Check 'a fresh zero DeepSeek balance excludes Auto and never acts as numeric 0 capacity' `
    ($zeroPolicy.ok -and $zeroPolicy.worker -eq 'luna' -and $zeroPolicy.reason -match 'exhausted' -and
     $zeroPolicy.reason -match '0.00') $zeroPolicy.reason

$stale = New-PolicyState 'stale' @() @() @('deepseek') $true (New-Balance 5.0 -Utc ([DateTime]::UtcNow.AddHours(-1).ToString('o')))
$stalePolicy = Invoke-Policy $stale 'Implement the specified change' @('deepseek')
Check 'a stale DeepSeek balance is UNKNOWN, not exhausted' `
    ($stalePolicy.ok -and $stalePolicy.worker -eq 'deepseek' -and $stalePolicy.reason -match 'deepseek balance unknown') $stalePolicy.reason
$currency = New-PolicyState 'currency' @() @() @('deepseek') $true (New-Balance 5.0 -Currency 'EUR')
$currencyPolicy = Invoke-Policy $currency 'Implement the specified change' @('deepseek')
Check 'a non-USD balance is UNKNOWN, not a numeric allowance' `
    ($currencyPolicy.ok -and $currencyPolicy.worker -eq 'deepseek' -and $currencyPolicy.reason -match 'unknown') $currencyPolicy.reason
$stringTotal = New-PolicyState 'string-total' @() @() @('deepseek') $true (New-Balance '5.00')
$stringPolicy = Invoke-Policy $stringTotal 'Implement the specified change' @('deepseek')
Check 'a string balance total is UNKNOWN, not parsed as money' `
    ($stringPolicy.ok -and $stringPolicy.worker -eq 'deepseek' -and $stringPolicy.reason -match 'unknown') $stringPolicy.reason
$blocked = New-PolicyState 'blocked' @() @() @('deepseek','luna') $true (New-Balance 5.0 -Available $false)
$blockedPolicy = Invoke-Policy $blocked 'Implement the specified change' @('deepseek','luna')
Check 'a positive balance marked unavailable keeps its amount and is never rewritten as $0.00' `
    ($blockedPolicy.ok -and $blockedPolicy.worker -eq 'luna' -and
     $blockedPolicy.reason.Contains('$5.00') -and $blockedPolicy.reason -match 'provider reports unavailable' -and
     -not $blockedPolicy.reason.Contains('$0.00')) $blockedPolicy.reason

$evidence = New-PolicyState 'evidence' @($reviewTask) $reviewRows @('local','luna','deepseek') $true (New-Balance 5.0)
$evidencePolicy = Invoke-Policy $evidence 'Review this change' @('local','luna','deepseek')
Check 'comparable fake evidence changes the Auto choice with no model call' `
    ($evidencePolicy.ok -and $evidencePolicy.worker -eq 'deepseek' -and $evidencePolicy.basis -match 'measured benchmark' -and
     $evidencePolicy.reason -match 'measured benchmark' -and $evidencePolicy.reason -match 'cal-review') $evidencePolicy.reason
$evidenceReverse = New-PolicyState 'evidence-reverse' @($reviewTask) $lunaRows @('local','luna','deepseek') $true (New-Balance 5.0)
$reversePolicy = Invoke-Policy $evidenceReverse 'Review this change' @('local','luna','deepseek')
Check 'a below-floor measured worker cannot displace the qualified policy-order worker' `
    ($reversePolicy.ok -and $reversePolicy.worker -eq 'luna') $reversePolicy.reason

$script:codexQuota = [pscustomobject]@{ known=$true; leftPercent=5.0; reason=''; asOfUtc='' }
$priorityRows = @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.95),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.95)
)
$priority = New-PolicyState 'priority' @($reviewTask) $priorityRows @('luna','deepseek') $true (New-Balance 5.0)
$priorityPolicy = Invoke-Policy $priority 'Review this change' @('luna','deepseek')
Check 'allowance conservation beats a slightly higher qualified score and names the criterion' `
    ($priorityPolicy.ok -and $priorityPolicy.worker -eq 'deepseek' -and $priorityPolicy.reason -match 'conserved' -and
     $priorityPolicy.reason -match 'ranking=allowance-conservation') $priorityPolicy.reason
$onlyLunaRows = @(
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's1' 1.0),
    (New-TrialRow 'cal-review' 'codex' 'gpt-6.2-astra' 's2' 1.0),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's1' 0.5),
    (New-TrialRow 'cal-review' 'deepseek' 'deepseek-flash' 's2' 0.5)
)
$onlyLuna = New-PolicyState 'only-luna' @($reviewTask) $onlyLunaRows @('luna','deepseek') $true (New-Balance 5.0)
$onlyLunaPolicy = Invoke-Policy $onlyLuna 'Review this change' @('luna','deepseek')
Check 'a qualified low-Codex Luna is still used when it is the only qualified worker' `
    ($onlyLunaPolicy.ok -and $onlyLunaPolicy.worker -eq 'luna' -and $onlyLunaPolicy.reason -match 'low codex allowance') $onlyLunaPolicy.reason
$script:codexQuota = [pscustomobject]@{ known=$true; leftPercent=80.0; reason=''; asOfUtc='' }

$explicit = Invoke-Policy $evidence 'Review this change' @('local','luna','deepseek') $true 'luna'
Check 'an explicit SelectedWorker stays explicit and is not sold as a benchmark decision' `
    ($explicit.ok -and $explicit.worker -eq 'luna' -and $explicit.basis -eq 'explicit' -and $explicit.reason -match 'not a benchmark decision') $explicit.reason
$manual = Invoke-Policy $evidence 'Review this change' @('local','luna','deepseek') $false 'luna'
Check 'workerAuto=false with an explicit worker keeps the existing manual choice' `
    ($manual.ok -and $manual.worker -eq 'luna' -and $manual.basis -eq 'explicit') $manual.reason
$manualEmpty = Invoke-Policy $evidence 'Review this change' @('local','luna','deepseek') $false ''
Check 'workerAuto=false with no worker still requires an orchestrator choice' `
    (-not $manualEmpty.ok -and @($manualEmpty.candidates).Count -eq 3) $manualEmpty.reason
$emptyPool = Invoke-Policy $evidence 'Review this change' @()
Check 'an empty pool is still refused and never expanded' (-not $emptyPool.ok -and @($emptyPool.candidates).Count -eq 0) $emptyPool.reason
$excludedPool = Invoke-Policy $base 'Review this change' @('luna')
Check 'checked-pool exclusions still bound Auto to the selected workers' `
    ($excludedPool.ok -and $excludedPool.worker -eq 'luna' -and [string]$excludedPool.reason -match 'pool=luna') $excludedPool.reason

$image = New-PolicyState 'image' @() @() @('local','luna','deepseek') $true (New-Balance 5.0)
$imagePolicy = Invoke-Policy $image 'Review this image' @('local','luna','deepseek') $true '' $true
Check 'an image request can auto-select only verified Luna' `
    ($imagePolicy.ok -and $imagePolicy.worker -eq 'luna' -and $imagePolicy.reason -match 'image') $imagePolicy.reason
$imageNone = Invoke-Policy $image 'Review this image' @('local','deepseek') $true '' $true
Check 'an image request with no Luna fails closed' (-not $imageNone.ok -and $imageNone.reason -match 'image') $imageNone.reason

Set-Availability -DeepSeek $false
$unavailable = Invoke-Policy $zero 'Implement the specified change' @('deepseek','luna')
Check 'unavailable workers are excluded with their reason in the explanation' `
    ($unavailable.ok -and $unavailable.worker -eq 'luna' -and $unavailable.reason -match 'deepseek \(') $unavailable.reason
Set-Availability

$script:codexQuota = [pscustomobject]@{ known=$true; leftPercent=0.0; reason=''; asOfUtc='' }
$quotaExhausted = & $script:realAvailability -Root $base -Id 'luna' -NowUtc ([DateTime]::UtcNow)
Check 'a fresh exhausted Codex quota makes Luna unavailable' `
    (-not [bool]$quotaExhausted.available -and [string]$quotaExhausted.reason -match 'exhausted') ([string]$quotaExhausted.reason)
$script:codexQuota = [pscustomobject]@{ known=$true; leftPercent=80.0; reason=''; asOfUtc='' }

$guardState = New-PolicyState 'local-guard' @() @() @('local') $true $null
Write-TestJson (Join-Path $guardState 'usage\ollama-status.json') ([ordered]@{
    ok=$true; checkedUtc=[DateTime]::UtcNow.ToString('o'); backends=@([ordered]@{
        name='rx6600'; baseUrl='http://127.0.0.1:11434'; gpu='RX 6800 XT'; ok=$true; models=@([ordered]@{ name='qwen2.5-coder:7b' }) }) })
$guard = Get-OrchLocalWorkerAvailability -Root $guardState -NowUtc ([DateTime]::UtcNow)
Check 'the exact RX 6600 local guard is retained' (-not [bool]$guard.available) ([string]$guard.reason)

$failRows = @(
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's1' 0.5),
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's2' 0.5),
    (New-TrialRow 'cal-impl' 'deepseek' 'deepseek-flash' 's1' 0.6),
    (New-TrialRow 'cal-impl' 'deepseek' 'deepseek-flash' 's2' 0.6)
)
$allFail = New-PolicyState 'all-fail' @($implTask) $failRows @('deepseek','luna') $true (New-Balance 5.0)
$allFailPolicy = Invoke-Policy $allFail 'Implement the specified change' @('deepseek','luna')
Check 'all measured candidates below the floors cause a clear no-qualified-worker refusal' `
    (-not $allFailPolicy.ok -and [string]$allFailPolicy.worker -eq '' -and
     $allFailPolicy.basis -eq 'no-qualified-benchmark' -and $allFailPolicy.reason -match 'no qualified benchmark candidate') $allFailPolicy.reason
$allFailSent = Start-OrchThreadWorkerTurn -Root $allFail -Name 'child-all-fail' -Text 'Implement the specified change' `
    -MessageId 'all-fail-msg' -WorkerAuto $true -Workers @('deepseek','luna')
$allFailPending = @(Get-OrchThreadPendingFiles -Root $allFail -Name 'child-all-fail')
$allFailMessages = @(Read-OrchThreadMessages -Root $allFail -Name 'child-all-fail')
Check 'an all-fail benchmark refuses before posting or launching a worker' `
    (-not $allFailSent.ok -and $allFailSent.status -eq 'refused' -and $allFailPending.Count -eq 0 -and
     $allFailMessages.Count -eq 0) ([string]$allFailSent.note)

$unmeasured = New-PolicyState 'unmeasured' @($implTask) @(
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's1' 0.5),
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's2' 0.5)
) @('deepseek','luna') $true (New-Balance 5.0)
$unmeasuredPolicy = Invoke-Policy $unmeasured 'Implement the specified change' @('deepseek','luna')
Check 'a fallback with an unmeasured worker excludes the known below-floor worker and says quality unverified' `
    ($unmeasuredPolicy.ok -and $unmeasuredPolicy.worker -eq 'deepseek' -and
     $unmeasuredPolicy.reason -match 'quality unverified' -and
     $unmeasuredPolicy.reason -match 'below measured quality floors') $unmeasuredPolicy.reason

$reviewTaskB = [ordered]@{ id='cal-review-b'; routingTaskType='reasoning-review'; evidenceKind='measured'; minScore=0.95 }
$multiRows = @($lunaRows) + @(
    (New-TrialRow 'cal-review-b' 'codex' 'gpt-6.2-astra' 's1' 0.80),
    (New-TrialRow 'cal-review-b' 'codex' 'gpt-6.2-astra' 's2' 0.70),
    (New-TrialRow 'cal-review-b' 'deepseek' 'deepseek-flash' 's1' 0.75),
    (New-TrialRow 'cal-review-b' 'deepseek' 'deepseek-flash' 's2' 0.70))
$multiConsent = New-PolicyState 'multi-consent' @($reviewTask,$reviewTaskB) $multiRows @('luna','deepseek') $true (New-Balance 5.0)
$multiPolicy = Invoke-Policy $multiConsent 'Review this change' @('luna','deepseek')
Check 'an unqualified consented task falls back to honest type-policy routing' `
    ($multiPolicy.ok -and $multiPolicy.reason -match 'quality unverified' -and
     $multiPolicy.reason -match 'task policy order' -and $multiPolicy.reason -notmatch 'mapped measured benchmark') $multiPolicy.reason

$beforeCalls = $script:modelCalls
$null = Invoke-Policy $evidence 'Review this change' @('local','luna','deepseek')
$null = Invoke-Policy $zero 'Implement the specified change' @('deepseek','luna')
Check 'Auto ranking performs no provider/model call or live balance/key read' `
    ($script:modelCalls -eq $beforeCalls -and $script:balanceFetchCalls -eq 0 -and $script:keyCalls -eq 0) `
    "calls=$($script:modelCalls) fetch=$($script:balanceFetchCalls) key=$($script:keyCalls)"

$flip = New-PolicyState 'flip' @() @() @('deepseek') $true (New-Balance 5.0)
$script:availFlip = $true; $script:availCalls = 0
$flipSent = Start-OrchThreadWorkerTurn -Root $flip -Name 'child-flip' -Text 'Implement the specified change' -MessageId 'flip-msg' `
    -WorkerAuto $true -Workers @('deepseek')
$flipPending = @(Get-OrchThreadPendingFiles -Root $flip -Name 'child-flip')
$flipMessages = @(Read-OrchThreadMessages -Root $flip -Name 'child-flip')
Check 'a pre-launch availability change refuses without starting or posting a worker turn' `
    (-not $flipSent.ok -and $flipSent.status -eq 'refused' -and $flipSent.note -match 'availability changed' -and
     $flipPending.Count -eq 0 -and $flipMessages.Count -eq 0) ([string]$flipSent.note)
$script:availFlip = $false

$persist = New-PolicyState 'persist' @($implTask) @(
    (New-TrialRow 'cal-impl' 'deepseek' 'deepseek-flash' 's1' 1.0),
    (New-TrialRow 'cal-impl' 'deepseek' 'deepseek-flash' 's2' 1.0),
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's1' 0.7),
    (New-TrialRow 'cal-impl' 'codex' 'gpt-6.2-astra' 's2' 0.7)
) @('deepseek','luna') $true (New-Balance 5.0)
$originalText = 'Implement this exact requested change and keep the original text.'
$persistSent = Start-OrchThreadWorkerTurn -Root $persist -Name 'child-persist' -Text $originalText -MessageId 'persist-msg' `
    -WorkerAuto $true -Workers @('deepseek','luna') -RoutingReason 'Grand Orchestrator thread-send action'
$persistPending = Read-OrchThreadPending (@(Get-OrchThreadPendingFiles -Root $persist -Name 'child-persist')[0])
$persistTask = [IO.File]::ReadAllText([string]$persistPending.taskFile, [Text.Encoding]::UTF8)
$persistPosted = @(Read-OrchThreadMessages -Root $persist -Name 'child-persist' | Where-Object { [string]$_.id -ceq 'persist-msg' })[0]
Check 'fake dispatch persists the computed reason into pending, task and posted metadata' `
    ($persistSent.ok -and [string]$persistPending.routingReason -ceq [string]$persistSent.routingReason -and
     [string]$persistPending.routingReason -match 'measured benchmark' -and [string]$persistPending.taskType -ceq 'fully-specified-implementation' -and
     [string]$persistPending.routingBasis -match 'measured benchmark' -and [string]$persistPosted.routingReason -ceq [string]$persistSent.routingReason) ''
Check 'the computed reason is appended without changing the original request text or pending job text' `
    ($persistTask.Contains("## User message`r`n" + $originalText) -and $persistTask.Contains('## Routing decision') -and
     $persistTask.Contains([string]$persistSent.routingReason) -and [string]$persistPending.text -ceq $originalText) ''
Check 'caller context is preserved separately and never mixed into the public Why' `
    ([string]$persistPending.routingContext -ceq 'Grand Orchestrator thread-send action' -and
     [string]$persistPosted.routingContext -ceq 'Grand Orchestrator thread-send action' -and
     [string]$persistSent.routingReason -notmatch 'thread-send action') ''

$localState = New-PolicyState 'local' @() @() @('local') $true $null
$localSent = Start-OrchThreadWorkerTurn -Root $localState -Name 'child-local' -Text 'Summarize the incident' -MessageId 'local-msg' `
    -WorkerAuto $true -Workers @('local')
$localReply = @(Read-OrchThreadMessages -Root $localState -Name 'child-local' | Where-Object { [string]$_.from -ceq 'worker' })[0]
$localTask = @(Get-ChildItem -LiteralPath (Get-OrchThreadDir $localState 'child-local') -Filter 'turn-*.md' | Sort-Object Name)[0]
Check 'the local reply and task carry the same computed reason' `
    ($localSent.ok -and [string]$localReply.routingReason -ceq [string]$localSent.routingReason -and
     [IO.File]::ReadAllText($localTask.FullName, [Text.Encoding]::UTF8).Contains('## Routing decision')) ''

$script:hold = $true
$held = Start-OrchThreadWorkerTurn -Root $persist -Name 'child-held' -Text 'Implement the specified change' -MessageId 'held-msg' `
    -WorkerAuto $true -Workers @('deepseek','luna')
$script:hold = $false
Check 'a held turn returns the computed Why instead of a bare hold label' `
    ($held.ok -and $held.status -eq 'held' -and [string]$held.note -match 'held: bridge-launch' -and
     [string]$held.note -match 'deepseek' -and [string]$held.note -match 'measured benchmark') ([string]$held.note)

$pinState = New-PolicyState 'pinned-replay' @() @() @('luna') $true (New-Balance 5.0)
$faultPoint = $env:ORCH_TEST_RELIABILITY_FAULT; $faultMode = $env:ORCH_TEST_RELIABILITY_FAULT_MODE
try {
    $env:ORCH_TEST_RELIABILITY_FAULT = 'after-intent'; $env:ORCH_TEST_RELIABILITY_FAULT_MODE = 'throw'
    $pinInterrupted = Start-OrchThreadWorkerTurn -Root $pinState -Name 'child-pin' -Text 'Review the exact pinned request' `
        -MessageId 'pin-msg' -WorkerAuto $true -Workers @('luna')
} finally {
    $env:ORCH_TEST_RELIABILITY_FAULT = $faultPoint; $env:ORCH_TEST_RELIABILITY_FAULT_MODE = $faultMode
}
$pinPendingPath = @(Get-OrchThreadPendingFiles -Root $pinState -Name 'child-pin')[0]
$pinPending = Read-OrchThreadPending $pinPendingPath
$pinWhy = [string]$pinPending.routingReason
Check 'prelaunch interruption leaves a prepared durable Luna assignment and Why' `
    ([string]$pinInterrupted.status -eq 'failed' -and [string](Get-OrchDispatchJobStatus -Root $pinState -JobId 'pin-msg').state -eq 'prepared' -and
     [string]$pinPending.workerId -eq 'luna' -and -not [string]::IsNullOrWhiteSpace($pinWhy)) $pinWhy
Write-TestJson (Join-Path $pinState 'assignments\assignments.json') @{ tasks=@($reviewTask,$reviewTaskB) }
Write-TestText (Join-Path $pinState 'assignments\trials.jsonl') ((@($multiRows) -join "`n") + "`n")
$pinnedReplay = Start-OrchThreadWorkerTurn -Root $pinState -Name 'child-pin' -Text 'Review the exact pinned request' `
    -MessageId 'pin-msg' -WorkerAuto $true -Workers @('deepseek')
Check 'accepted prepared replay pins the original worker and Why despite changed evidence and pool' `
    ($pinnedReplay.ok -and $pinnedReplay.worker -eq 'luna' -and [string]$pinnedReplay.routingReason -ceq $pinWhy -and
     [string](Get-OrchDispatchJobStatus -Root $pinState -JobId 'pin-msg').record.provider -eq 'codex') ([string]$pinnedReplay.routingReason)

$pinOrphan = New-PolicyState 'pinned-orphan' @() @() @('luna') $true (New-Balance 5.0)
$claimCore = (Get-Command Invoke-OrchThreadClaimedDispatch -ErrorAction Stop).ScriptBlock
function Invoke-OrchThreadClaimedDispatch { throw 'INJECTED_BEFORE_JOURNAL_CREATION' }
try {
    $orphanInterrupted = Start-OrchThreadWorkerTurn -Root $pinOrphan -Name 'child-orphan' -Text 'Recover this exact posted assignment' `
        -MessageId 'orphan-msg' -WorkerAuto $true -Workers @('luna')
} finally { Set-Item Function:Invoke-OrchThreadClaimedDispatch $claimCore }
$orphanVisible = @(Read-OrchThreadMessages -Root $pinOrphan -Name 'child-orphan' | Where-Object { [string]$_.id -ceq 'orphan-msg' })
Check 'worker post before journal interruption leaves only one visible accepted assignment' `
    ($orphanInterrupted.status -eq 'failed' -and $orphanVisible.Count -eq 1 -and
     (Get-OrchDispatchJobStatus -Root $pinOrphan -JobId 'orphan-msg').state -eq '') ([string]$orphanInterrupted.note)
Write-TestJson (Join-Path $pinOrphan 'assignments\assignments.json') @{ tasks=@($reviewTask,$reviewTaskB) }
Write-TestText (Join-Path $pinOrphan 'assignments\trials.jsonl') ((@($multiRows) -join "`n") + "`n")
$orphanReplay = Start-OrchThreadWorkerTurn -Root $pinOrphan -Name 'child-orphan' -Text 'Recover this exact posted assignment' `
    -MessageId 'orphan-msg' -WorkerAuto $true -Workers @('deepseek')
$orphanAfter = @(Read-OrchThreadMessages -Root $pinOrphan -Name 'child-orphan' | Where-Object { [string]$_.id -ceq 'orphan-msg' })
Check 'orphaned accepted assignment metadata pins worker and Why without duplicate post' `
    ($orphanReplay.ok -and $orphanReplay.worker -eq 'luna' -and
     [string]$orphanReplay.routingReason -ceq [string]$orphanVisible[0].routingReason -and
     $orphanAfter.Count -eq 1 -and (Get-OrchDispatchJobStatus -Root $pinOrphan -JobId 'orphan-msg').state -eq 'running') `
    ('ok=' + $orphanReplay.ok + ' worker=' + $orphanReplay.worker + ' status=' + $orphanReplay.status + ' note=' + $orphanReplay.note)

$preparedNoPending = New-PolicyState 'prepared-no-pending' @() @() @('luna') $true (New-Balance 5.0)
$pendingWriter = (Get-Command Write-OrchThreadPending -ErrorAction Stop).ScriptBlock
function Write-OrchThreadPending { throw 'INJECTED_AFTER_PREPARED_JOURNAL' }
try {
    $gapInterrupted = Start-OrchThreadWorkerTurn -Root $preparedNoPending -Name 'child-gap' -Text 'Recover prepared gap' `
        -MessageId 'gap-msg' -WorkerAuto $true -Workers @('luna')
} finally { Set-Item Function:Write-OrchThreadPending $pendingWriter }
$gapState = Get-OrchDispatchJobStatus -Root $preparedNoPending -JobId 'gap-msg'
$gapPending = @(Get-OrchThreadPendingFiles -Root $preparedNoPending -Name 'child-gap')
$gapPosted = @(Read-OrchThreadMessages -Root $preparedNoPending -Name 'child-gap' | Where-Object { [string]$_.id -ceq 'gap-msg' })
Check 'journal-to-pending interruption leaves a prepared journal and accepted worker metadata' `
    ($gapInterrupted.status -eq 'failed' -and $gapState.state -eq 'prepared' -and $gapPending.Count -eq 0 -and $gapPosted.Count -eq 1) ''
Write-TestJson (Join-Path $preparedNoPending 'assignments\assignments.json') @{ tasks=@($reviewTask,$reviewTaskB) }
Write-TestText (Join-Path $preparedNoPending 'assignments\trials.jsonl') ((@($multiRows) -join "`n") + "`n")
$gapReplay = Start-OrchThreadWorkerTurn -Root $preparedNoPending -Name 'child-gap' -Text 'Recover prepared gap' `
    -MessageId 'gap-msg' -WorkerAuto $true -Workers @('deepseek')
Check 'prepared journal without pending resumes its accepted worker and Why without duplicate post' `
    ($gapReplay.ok -and $gapReplay.worker -eq 'luna' -and
     [string]$gapReplay.routingReason -ceq [string]$gapPosted[0].routingReason -and
     @(Read-OrchThreadMessages -Root $preparedNoPending -Name 'child-gap' | Where-Object { [string]$_.id -ceq 'gap-msg' }).Count -eq 1) `
    ('worker=' + $gapReplay.worker + ' note=' + $gapReplay.note)

$pinUnavailable = New-PolicyState 'pinned-unavailable' @() @() @('luna') $true (New-Balance 5.0)
try {
    $env:ORCH_TEST_RELIABILITY_FAULT = 'after-intent'; $env:ORCH_TEST_RELIABILITY_FAULT_MODE = 'throw'
    $null = Start-OrchThreadWorkerTurn -Root $pinUnavailable -Name 'child-pin-unavailable' -Text 'Keep this assignment pinned' `
        -MessageId 'pin-unavailable' -WorkerAuto $true -Workers @('luna')
} finally {
    $env:ORCH_TEST_RELIABILITY_FAULT = $faultPoint; $env:ORCH_TEST_RELIABILITY_FAULT_MODE = $faultMode
}
$unavailableBeforePending = Read-OrchThreadPending (@(Get-OrchThreadPendingFiles -Root $pinUnavailable -Name 'child-pin-unavailable')[0])
$unavailableWhy = [string]$unavailableBeforePending.routingReason
$beforeUnavailableReplay = $script:modelCalls
Set-Availability -Luna $false -DeepSeek $true
$unavailableReplay = Start-OrchThreadWorkerTurn -Root $pinUnavailable -Name 'child-pin-unavailable' -Text 'Keep this assignment pinned' `
    -MessageId 'pin-unavailable' -WorkerAuto $true -Workers @('deepseek')
$unavailablePending = Read-OrchThreadPending (@(Get-OrchThreadPendingFiles -Root $pinUnavailable -Name 'child-pin-unavailable')[0])
Check 'unavailable pinned worker refuses without switching, launching or rewriting the prepared assignment' `
    (-not $unavailableReplay.ok -and $unavailableReplay.status -eq 'refused' -and $unavailableReplay.worker -eq 'luna' -and
     $script:modelCalls -eq $beforeUnavailableReplay -and $unavailablePending.workerId -eq 'luna' -and
     [string]$unavailablePending.routingReason -ceq $unavailableWhy -and
     (Get-OrchDispatchJobStatus -Root $pinUnavailable -JobId 'pin-unavailable').state -eq 'prepared') ([string]$unavailableReplay.note)
Set-Availability

$newNone = New-PolicyState 'new-none' @() @() @('deepseek') $true (New-Balance 5.0)
$newNoneSent = Start-OrchThreadWorkerTurn -Root $newNone -Name 'child-new-none' -Text 'Review a new request' `
    -MessageId 'new-none-msg' -WorkerAuto $true -Workers @('deepseek')
Check 'a new job with no accepted journal still evaluates current task policy' `
    ($newNoneSent.ok -and $newNoneSent.worker -eq 'deepseek' -and
     (Get-OrchDispatchJobStatus -Root $newNone -JobId 'new-none-msg').state -eq 'running') ([string]$newNoneSent.routingReason)

Write-Host "worker auto assignment: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
