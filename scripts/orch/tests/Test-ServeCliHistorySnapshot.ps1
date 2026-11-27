# Test-ServeCliHistorySnapshot.ps1 - refresh child publishes sanitized CLI cache after collectors.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$lab = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path (Join-Path $lab 'test-state') ('serve-cli-cache-' + [guid]::NewGuid().ToString('N'))
$usage = Join-Path $root 'usage'; $null = New-Item -ItemType Directory -Path $usage -Force
$store = Join-Path $usage 'cli.json'; $utf8 = New-Object Text.UTF8Encoding($false)
$script:events = New-Object 'System.Collections.Generic.List[string]'
$script:realHistoryUpdate = $null
$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail='') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name $Detail" }
}
. (Join-Path $lab 'scripts\orch\OrchServe.ps1')
$script:realHistoryUpdate = (Get-Command Update-OrchCliHistorySnapshot).ScriptBlock
function Update-OrchServeLocalWorkerHealth([string] $Root) { return $false }
function Update-OrchServePage([string] $Root) {
    $script:events.Add('page')
    [IO.File]::WriteAllText($script:store, (ConvertTo-Json -InputObject ([ordered]@{version=1;records=@()}) -Depth 5 -Compress), $script:utf8)
    return [pscustomobject]@{Bytes=1}
}
function Enter-OrchServeActionLock([string] $Root, [int] $TimeoutMs) { return [pscustomobject]@{ok=$true} }
function Exit-OrchServeActionLock($Mutex) { }
function Add-OrchUsageLog([string] $Root, [string] $Message) { }
function Collect-OrchThreadRuns([string] $Root) {
    $script:events.Add('collector')
    $record = [ordered]@{source='orch';sourceId='after-collector';file='fixture';tool='git';command='git diff -- C:\synthetic\private.cs';startUtc='2026-11-07T12:00:00Z';seenUtc='2026-11-07T12:00:01Z';durationMs=5;timed=$true;exit=0}
    [IO.File]::WriteAllText($script:store, (ConvertTo-Json -InputObject ([ordered]@{version=1;records=@($record)}) -Depth 5 -Compress), $script:utf8)
}
function Update-OrchGrandPlanThread([string] $Root) { $script:events.Add('grandplan') }
function Get-OrchServeState([string] $Root, [switch] $Fresh) { return [pscustomobject]@{chat=[pscustomobject]@{name='grandplan'}} }
function Write-OrchServeStateSnapshot([string] $Root, $State) { return 'test-state-snapshot.json' }
function Update-OrchCliHistorySnapshot([string] $Root) {
    $script:events.Add('history-snapshot')
    return (& $script:realHistoryUpdate -Root $Root)
}
$script:store = $store; $script:utf8 = $utf8
$refresh = Invoke-OrchServeRefreshOnce -Root $root
$result = Get-OrchCliHistoryCached -Root $root -Offset 0 -Limit 10
Check 'existing refresh pass prepares sanitized CLI snapshot after usage and collectors' ($result.ok -and $result.total -eq 1 -and $result.rows[0].command -eq 'git diff' -and $script:events.Count -eq 4 -and ($script:events -join ',') -eq 'page,collector,grandplan,history-snapshot') "events=$($script:events -join ',') total=$($result.total)"
$cacheText = [IO.File]::ReadAllText((Join-Path $usage 'cli-history-cache.json'), [Text.Encoding]::UTF8)
Check 'refresh snapshot omits raw command path and keeps only projected command' (-not $cacheText.Contains('synthetic') -and $cacheText.Contains('git diff')) ''
Write-Host ("serve CLI cache refresh: passes={0} failures={1}" -f $script:passes,$script:failures)
if ($script:failures -gt 0) { exit 1 }
