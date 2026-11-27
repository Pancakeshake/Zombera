# Test-ServeRefreshCooldown.ps1 - deterministic long-build refresh throttling.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchServeActions.ps1')

$script:clock = [DateTime]::SpecifyKind([DateTime]::Parse('2026-11-07T10:00:00'), [DateTimeKind]::Local)
$script:starts = 0
function Get-Date { return $script:clock }
function Start-OrchServeRefreshWorker([string] $Root) {
    if ($null -ne $script:OrchServeRefreshWorker -and -not $script:OrchServeRefreshWorker.Process.HasExited) { return $false }
    $script:starts++
    $script:OrchServeRefreshWorker = @{ Process=[pscustomobject]@{ HasExited=$false } }
    return $true
}
function Check([string] $Name, [bool] $Ok, [string] $Detail='') {
    if ($Ok) { Write-Host "  ok    $Name" } else { Write-Host "  FAIL  $Name $Detail"; $script:failed++ }
}
$script:failed = 0
$script:OrchServeLastRefresh = [DateTime]::MinValue
$script:OrchServeRefreshWorker = $null
$first = Invoke-OrchServeRefresh -Root 'fixture'
$second = Invoke-OrchServeRefresh -Root 'fixture'
Check 'refresh queues once and immediate repeat is throttled without a synchronous build' ($first.result -eq 'queued' -and $second.result -eq 'throttled' -and $script:starts -eq 1) "first=$($first.result) second=$($second.result) starts=$script:starts"
$script:clock = $script:clock.AddSeconds(5)
$stillRunning = Invoke-OrchServeRefresh -Root 'fixture'
Check 'a live owned refresh worker is never duplicated' ($stillRunning.result -eq 'already-running' -and $script:starts -eq 1) "result=$($stillRunning.result) starts=$script:starts"
$script:OrchServeRefreshWorker.Process.HasExited = $true
$third = Invoke-OrchServeRefresh -Root 'fixture'
Check 'refresh queues again after the prior worker exits and cooldown passes' ($third.result -eq 'queued' -and $script:starts -eq 2) "third=$($third.result) starts=$script:starts"
if ($script:failed -gt 0) { exit 1 }
Write-Host 'Serve refresh cooldown: 3 passed, 0 failed'
