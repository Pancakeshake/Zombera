# OrchFleetFinish.ps1 - finish a dead worker: ownership check, area file and digest mail.
# Windows PowerShell 5.1 only. The caller holds the OrchStore lock for the whole finish.

if (-not (Test-Path function:Set-OrchFleetJobField)) { . (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1') }
if (-not (Test-Path function:Get-OrchLabChangedPaths)) { . (Join-Path $PSScriptRoot 'OrchDigest.ps1') }
if (-not (Test-Path function:Find-OrchFleetRunDir)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
if (-not (Test-Path function:New-OrchFleetFallbackJob)) { . (Join-Path $PSScriptRoot 'OrchFleetFallback.ps1') }
if (-not (Test-Path function:Get-OrchJobOwnership)) { . (Join-Path $PSScriptRoot 'OrchOwners.ps1') }

function Complete-OrchFleetJob {
    param([string] $Root, $Job, $State = $null)
    if ($null -eq $Job) { return $null }
    if ((Test-Path function:Test-OrchUnderTestState) -and
        (Test-OrchUnderTestState $Root) -and $env:ORCH_TEST_FLEET_FINISH_FAIL_ID -eq [string]$Job.id) {
        throw "seam: finish failed for job $([string]$Job.id)"
    }
    $lab = [string]$Job.labRoot
    $runDir = Find-OrchFleetRunDir $Job
    $record = Get-OrchFleetBridgeRecord ([string]$Job.stdoutPath)
    if ($null -eq $record -and -not [string]::IsNullOrWhiteSpace([string]$Job.resultFile) -and [IO.File]::Exists([string]$Job.resultFile)) {
        try { $record = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText([string]$Job.resultFile)) -ErrorAction Stop } catch { $record = $null }
    }
    $exitCode = -1
    if ($null -ne $record -and $null -ne $record.PSObject.Properties['exitCode']) { $exitCode = [int]$record.exitCode }
    $firstError = ''
    if ($null -ne $record -and $null -ne $record.PSObject.Properties['error']) { $firstError = [string]$record.error }
    if ([string]::IsNullOrWhiteSpace($firstError) -and $exitCode -ne 0 -and
        -not [string]::IsNullOrWhiteSpace([string]$Job.stderrPath) -and [IO.File]::Exists([string]$Job.stderrPath)) {
        try {
            $errLines = @([IO.File]::ReadAllLines([string]$Job.stderrPath) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
            if ($errLines.Count -gt 0) { $firstError = [string]$errLines[$errLines.Count - 1] }
        } catch { }
    }
    if ([string]::IsNullOrWhiteSpace($firstError) -and $exitCode -ne 0) { $firstError = "exit code $exitCode" }
    $queueMs = $null; $overheadMs = $null; $evalRate = $null; $promptTokens = 0; $evalTokens = 0
    if ($null -ne $record) {
        if ($null -ne $record.PSObject.Properties['queueMs']) { $queueMs = $record.queueMs }
        if ($null -ne $record.PSObject.Properties['overheadMs']) { $overheadMs = $record.overheadMs }
        if ($null -ne $record.PSObject.Properties['promptEvalCount']) { $promptTokens = [long]$record.promptEvalCount }
        if ($null -ne $record.PSObject.Properties['evalCount']) { $evalTokens = [long]$record.evalCount }
        if ($null -ne $record.PSObject.Properties['timings'] -and $null -ne $record.timings) {
            if ($null -ne $record.timings.PSObject.Properties['evalTokensPerSec']) { $evalRate = $record.timings.evalTokensPerSec }
            if ($null -ne $record.timings.PSObject.Properties['promptEvalCount']) { $promptTokens = [long]$record.timings.promptEvalCount }
            if ($null -ne $record.timings.PSObject.Properties['evalCount']) { $evalTokens = [long]$record.timings.evalCount }
        }
    }
    $timedOut = $false; $startHung = $false; $emptyRun = $false
    if ($null -ne $record) {
        if ($null -ne $record.PSObject.Properties['timedOut']) { $timedOut = [bool]$record.timedOut }
        if ($null -ne $record.PSObject.Properties['startHung']) { $startHung = [bool]$record.startHung }
        if ($null -ne $record.PSObject.Properties['emptyRun']) { $emptyRun = [bool]$record.emptyRun }
    }
    $paths = @()
    if (-not [string]::IsNullOrWhiteSpace($lab) -and [IO.Directory]::Exists($lab)) { $paths = @(Get-OrchLabChangedPaths $lab) }
    $check = Get-OrchJobOwnership $Root $Job $paths
    $result = 'fail'
    if ([string]$Job.state -eq 'cancelled' -or [bool]$Job.cancelled) { $result = 'cancelled' }
    elseif (-not $check.ok) { $result = 'ownership-fail' }
    elseif ($exitCode -eq 0) { $result = 'pass' }
    $signatures = @()
    if (-not [string]::IsNullOrWhiteSpace($lab) -and [IO.Directory]::Exists($lab)) { $signatures = @(Get-OrchChangedSignatures $lab $paths) }
    $final = ''
    if ($null -ne $record -and $null -ne $record.PSObject.Properties['final']) { $final = [string]$record.final }

    # Idempotency marker: digestDone is saved before the digest write and the mail send, so a
    # retry after a crash skips both. areaFile and digestIds stay on the job for that retry.
    $digestDone = $false
    if ($null -ne $Job.PSObject.Properties['digestDone']) { $digestDone = [bool]$Job.digestDone }
    $messages = @()
    $areaFile = [string]$Job.areaFile
    if (-not $digestDone) {
        Set-OrchFleetJobField $Job 'digestDone' $true
        Set-OrchFleetJobField $Job 'digestError' ''
        if ($null -ne $State) { Write-OrchFleetState $Root $State }
        $areaFile = Write-OrchFleetAreaDigest -Root $Root -Area ([string]$Job.area) -Lab $lab -TaskFile ([string]$Job.taskFile) -Result $result -RunDir $runDir -Paths $paths -Signatures $signatures -FinalText $final
        try { $messages = @(Send-OrchFleetDigestMail -Root $Root -Area ([string]$Job.area) -Result $result -Paths $paths -Signatures $signatures -RunDir $runDir) }
        catch { Set-OrchFleetJobField $Job 'digestError' ([string]$_.Exception.Message) }
        Set-OrchFleetJobField $Job 'areaFile' $areaFile
        Set-OrchFleetJobField $Job 'digestIds' @($messages)
    } else {
        $messages = @($Job.digestIds)
        Set-OrchFleetJobField $Job 'digestError' ([string]$Job.digestError)
    }

    Set-OrchFleetJobField $Job 'state' 'finished'
    Set-OrchFleetJobField $Job 'finishedUtc' (Get-OrchUtc)
    Set-OrchFleetJobField $Job 'runDir' $runDir
    Set-OrchFleetJobField $Job 'result' $result
    Set-OrchFleetJobField $Job 'runStatus' $result
    Set-OrchFleetJobField $Job 'exitCode' $exitCode
    Set-OrchFleetJobField $Job 'timedOut' $timedOut
    Set-OrchFleetJobField $Job 'startHung' $startHung
    Set-OrchFleetJobField $Job 'emptyRun' $emptyRun
    Set-OrchFleetJobField $Job 'ownershipFail' (-not $check.ok)
    Set-OrchFleetJobField $Job 'offeredForLanding' ($result -eq 'pass')
    Set-OrchFleetJobField $Job 'filesChanged' @($paths)
    Set-OrchFleetJobField $Job 'signatures' @($signatures)
    Set-OrchFleetJobField $Job 'areaFile' $areaFile
    Set-OrchFleetJobField $Job 'digestIds' @($messages)
    Set-OrchFleetJobField $Job 'queueMs' $queueMs
    Set-OrchFleetJobField $Job 'overheadMs' $overheadMs
    Set-OrchFleetJobField $Job 'evalTokensPerSec' $evalRate
    Set-OrchFleetJobField $Job 'promptTokens' $promptTokens
    Set-OrchFleetJobField $Job 'evalTokens' $evalTokens
    Set-OrchFleetJobField $Job 'firstError' $firstError
    $viol = @($check.violations | ForEach-Object { "$($_.path): $($_.reason)" })
    Set-OrchFleetJobField $Job 'ownershipViolations' @($Job.ownershipViolations)
    if ($viol.Count -gt 0) { Set-OrchFleetJobField $Job 'ownershipViolations' @($viol) }

    # Every final field is on the job now; persist finished before the event and fallback work.
    if ($null -ne $State) { Write-OrchFleetState $Root $State }

    $fallback = $null
    if ($result -eq 'fail' -and -not [bool]$Job.cancelled) {
        try { $fallback = New-OrchFleetFallbackJob -Root $Root -State $State -Job $Job -ErrorText $firstError } catch { $fallback = $null }
    }
    $evt = Add-OrchFleetEventRaw $Root 'fleet.finished' ([ordered]@{
        id = [string]$Job.id; area = [string]$Job.area; result = $result; status = $result; runDir = $runDir
        exitCode = $exitCode; timedOut = $timedOut; startHung = $startHung; emptyRun = $emptyRun
        ownershipFail = (-not $check.ok); offeredForLanding = ($result -eq 'pass')
        changed = @($paths); signatures = @($signatures); violations = @($viol)
        error = $firstError; fallbackTo = [string]$Job.fallbackTo
        fallbackFrom = [string]$Job.fallbackFrom
    })
    $fallbackId = ''
    if ($null -ne $fallback) { $fallbackId = [string]$fallback.id }
    return [pscustomobject]@{ Result = $result; Paths = @($paths); Signatures = @($signatures); RunDir = $runDir; Event = $evt; DigestIds = @($messages); FallbackId = $fallbackId }
}
