# Run-DeepSeekOrchestrator.ps1 - run the DeepSeek router manager.
# Windows PowerShell 5.1 only. -Once is for tests; the default loop ticks every IntervalSec
# or as soon as a fleet run or the editor job finishes.

[CmdletBinding()]
param(
    [switch] $Once,
    [int] $IntervalSec = 600,
    [string] $StateRoot,
    [string] $DshEntry = '',
    [string] $HandoffRoot = ''
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
. (Join-Path $here 'OrchStore.ps1')
. (Join-Path $here 'OrchCommands.ps1')
. (Join-Path $here 'OrchUserCommands.ps1')
. (Join-Path $here 'OrchFleetCommon.ps1')
. (Join-Path $here 'OrchRouter.ps1')
. (Join-Path $here 'OrchOwners.ps1')
. (Join-Path $here 'OrchLab.ps1')
. (Join-Path $here 'OrchFleetStore.ps1')
. (Join-Path $here 'OrchDigest.ps1')
. (Join-Path $here 'OrchFleetStart.ps1')
. (Join-Path $here 'OrchFleetFallback.ps1')
. (Join-Path $here 'OrchFleetFinish.ps1')
. (Join-Path $here 'OrchFleet.ps1')
. (Join-Path $here 'OrchMailbox.ps1')
. (Join-Path $here 'OrchMailCommand.ps1')
. (Join-Path $here 'OrchGateCommands.ps1')
. (Join-Path $here 'OrchPreflight.ps1')
. (Join-Path $here 'OrchMode.ps1')
. (Join-Path $here 'OrchManagerBudget.ps1')
. (Join-Path $here 'OrchManagerPacketChats.ps1')
. (Join-Path $here 'OrchManagerPacket.ps1')
. (Join-Path $here 'OrchManagerActions.ps1')
. (Join-Path $here 'OrchManager.ps1')
$info = Resolve-OrchRootInfo -StateRoot $StateRoot
$root = $info.Root
if (-not [IO.Directory]::Exists($root)) { $null = [IO.Directory]::CreateDirectory($root) }
$rules = Join-Path $PSScriptRoot 'ORCHESTRATOR-RULES.md'
if (-not [IO.File]::Exists($rules)) { throw "rules file missing: $rules" }
Invoke-OrchManagerLoop -Root $root -RulesPath $rules -IntervalSec $IntervalSec -Once:$Once -DshEntry $DshEntry -HandoffRoot $HandoffRoot
