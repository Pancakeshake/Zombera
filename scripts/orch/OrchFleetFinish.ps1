# OrchFleetFinish.ps1 - finish a dead worker: ownership check, area file and digest mail.
# Windows PowerShell 5.1 only. The caller holds the OrchStore lock for the whole finish.

if (-not (Get-Command Get-OrchLabChangedPaths -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchDigest.ps1') }
if (-not (Get-Command Find-OrchFleetRunDir -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }

function Complete-OrchFleetJob {
    param([string] $Root, $Job)
    if ($null -eq $Job) { return $null }
    $lab = [string]$Job.labRoot
    $runDir = Find-OrchFleetRunDir $Job
    $record = Get-OrchFleetBridgeRecord ([string]$Job.stdoutPath)
    $exitCode = -1
    if ($null -ne $record -and $null -ne $record.PSObject.Properties['exitCode']) { $exitCode = [int]$record.exitCode }
    $paths = @()
    if (-not [string]::IsNullOrWhiteSpace($lab) -and [IO.Directory]::Exists($lab)) { $paths = @(Get-OrchLabChangedPaths $lab) }
    $check = Test-OrchOwnership $Root ([string]$Job.area) $paths
    $result = 'fail'
    if ([string]$Job.state -eq 'cancelled' -or [bool]$Job.cancelled) { $result = 'cancelled' }
    elseif (-not $check.ok) { $result = 'ownership-fail' }
    elseif ($exitCode -eq 0) { $result = 'pass' }
    $signatures = @()
    if (-not [string]::IsNullOrWhiteSpace($lab) -and [IO.Directory]::Exists($lab)) { $signatures = @(Get-OrchChangedSignatures $lab $paths) }
    $final = ''
    if ($null -ne $record -and $null -ne $record.PSObject.Properties['final']) { $final = [string]$record.final }
    $areaFile = Write-OrchFleetAreaDigest -Root $Root -Area ([string]$Job.area) -Lab $lab -TaskFile ([string]$Job.taskFile) -Result $result -RunDir $runDir -Paths $paths -Signatures $signatures -FinalText $final
    $messages = @()
    if ($null -eq $Job.PSObject.Properties['digestError']) { $Job | Add-Member -NotePropertyName digestError -NotePropertyValue '' -Force }
    try { $messages = @(Send-OrchFleetDigestMail -Root $Root -Area ([string]$Job.area) -Result $result -Paths $paths -Signatures $signatures -RunDir $runDir) }
    catch { $Job.digestError = $_.Exception.Message }
    $Job.state = 'finished'
    $Job.finishedUtc = (Get-OrchUtc)
    $Job.runDir = $runDir
    $Job.result = $result
    $Job.runStatus = $result
    $Job.exitCode = $exitCode
    $Job.ownershipFail = (-not $check.ok)
    $Job.offeredForLanding = ($result -eq 'pass')
    $Job.filesChanged = @($paths)
    $Job.signatures = @($signatures)
    $Job.areaFile = $areaFile
    $Job.digestIds = @($messages)
    $viol = @($check.violations | ForEach-Object { "$($_.path): $($_.reason)" })
    if ($null -eq $Job.PSObject.Properties['ownershipViolations']) { $Job | Add-Member -NotePropertyName ownershipViolations -NotePropertyValue @() -Force }
    if ($viol.Count -gt 0) { $Job.ownershipViolations = @($viol) }
    $evt = Add-OrchFleetEventRaw $Root 'fleet.finished' ([ordered]@{
        id = [string]$Job.id; area = [string]$Job.area; result = $result; status = $result; runDir = $runDir
        ownershipFail = (-not $check.ok); offeredForLanding = ($result -eq 'pass')
        changed = @($paths); signatures = @($signatures); violations = @($viol)
    })
    return [pscustomobject]@{ Result = $result; Paths = @($paths); Signatures = @($signatures); RunDir = $runDir; Event = $evt; DigestIds = @($messages) }
}
