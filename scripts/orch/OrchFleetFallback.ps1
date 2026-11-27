# OrchFleetFallback.ps1 - re-enqueue one failed local text job as a DeepSeek job (T15).
# Windows PowerShell 5.1 only. The fallback is queued; the normal tick applies every hold.

if (-not (Test-Path function:Set-OrchFleetJobField)) { . (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1') }
if (-not (Test-Path function:Read-OrchFleetState)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
if (-not (Test-Path function:Test-OrchInferenceFallbackAllowed)) { . (Join-Path $PSScriptRoot 'OrchRouter.ps1') }

function New-OrchFleetFallbackJob {
    param([string] $Root, $State, $Job, [string] $ErrorText)
    if ($null -eq $Job) { return $null }
    if ([string]$Job.kind -ne 'ollama') { return $null }
    if (-not [string]::IsNullOrWhiteSpace([string]$Job.fallbackFrom)) { return $null }
    if (-not [string]::IsNullOrWhiteSpace([string]$Job.fallbackTo)) { return $null }
    $taskType = [string]$Job.taskType
    if ([string]::IsNullOrWhiteSpace($taskType)) { return $null }
    if (-not (Test-OrchInferenceFallbackAllowed -Root $Root -TaskType $taskType -Needs @($Job.needs))) { return $null }
    $ownsState = $false
    if ($null -eq $State) { $State = Read-OrchFleetState $Root; $ownsState = $true }
    if ([string]::IsNullOrWhiteSpace($ErrorText)) { $ErrorText = 'local job failed' }
    $table = Read-OrchInferenceRouteTable $Root
    $number = [int]$State.nextId
    if ($number -lt 1) { $number = 1 }
    foreach ($j in @($State.jobs)) {
        if ([string]$j.fallbackFrom -eq [string]$Job.id) {
            Set-OrchFleetJobField $Job 'fallbackTo' ([string]$j.id)
            if ([string]::IsNullOrWhiteSpace([string]$Job.firstError)) { Set-OrchFleetJobField $Job 'firstError' $ErrorText }
            if ($ownsState) { Write-OrchFleetState $Root $State }
            return $j
        }
    }
    $State.nextId = $number + 1
    $id = 'job-{0:d4}' -f $number
    $fallback = [ordered]@{
        id = $id; area = [string]$Job.area; taskFile = [string]$Job.taskFile; priority = [int]$Job.priority; needs = @($Job.needs)
        kind = 'deepseek'; model = [string]$table.deepseek.model; promptFile = ''; resultFile = ''; backend = ''
        taskType = $taskType; routeProvider = 'deepseek'
        routeReason = "fallback from $($Job.id) after local failure"
        fallbackFrom = [string]$Job.id; fallbackError = $ErrorText; fallbackTo = ''; firstError = $ErrorText
        maxQueueMs = 0
        fleetRoot = [string]$Job.fleetRoot; state = 'queued'; created = (Get-OrchUtc); pid = 0; labRoot = ''; runDir = ''
        headerPath = ''; stdoutPath = ''; stderrPath = ''; startedUtc = ''; finishedUtc = ''
        result = ''; runStatus = ''; exitCode = $null; ownershipFail = $false; offeredForLanding = $false
        timedOut = $false; startHung = $false; emptyRun = $false
        filesChanged = @(); signatures = @(); areaFile = ''; digestIds = @(); digestError = ''; ownershipViolations = @()
        lastRefusedReason = ''; refusedUtc = ''; bookingId = ''; cancelled = $false
        startToken = ''; startRequestedUtc = ''
        queueMs = $null; overheadMs = $null; evalTokensPerSec = $null; promptTokens = 0; evalTokens = 0
    }
    $State.jobs = @($State.jobs) + $fallback
    Set-OrchFleetJobField $Job 'fallbackTo' $id
    Set-OrchFleetJobField $Job 'firstError' $ErrorText
    $null = Add-OrchFleetEventRaw $Root 'fleet.fallback' ([ordered]@{
        id = [string]$Job.id; fallbackId = $id; area = [string]$Job.area; taskType = $taskType
        reason = "local text job failed: $ErrorText"
    })
    if ($ownsState) {
        Write-OrchFleetState $Root $State
        Sync-OrchFleetDerived $Root
    }
    return $fallback
}
