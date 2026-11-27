# ReliabilityCollectorController.ps1 - a fresh daemon-like collector process.
# It reads only retained state; the fake process table is supplied by the caller.
# Windows PowerShell 5.1 only.
param(
    [Parameter(Mandatory=$true)][string] $StateRoot,
    [Parameter(Mandatory=$true)][string] $ResultPath,
    [string] $Name = ''
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ReliabilityCommon.ps1')
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..\..')).TrimEnd('\')
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchDispatchJournal.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadsCollect.ps1')
try {
    $summary = if ([string]::IsNullOrWhiteSpace($Name)) { Collect-OrchThreadRuns -Root $StateRoot } else { Collect-OrchThreadRuns -Root $StateRoot -Name $Name }
    Write-ReliabilityJson -Path $ResultPath -Value ([ordered]@{
        collected=[int]$summary.collected; pending=[int]$summary.pending; failed=[int]$summary.failed
        unknown=[int]$summary.unknown; interrupted=[int]$summary.interrupted; notStarted=[int]$summary.notStarted
    })
} catch {
    Write-ReliabilityJson -Path $ResultPath -Value ([ordered]@{ error=$_.Exception.Message })
    exit 1
}
