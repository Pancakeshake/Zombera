# Run-DeepSeekReviewer.ps1 - run the DeepSeek reviewer manager.
# Windows PowerShell 5.1 only. The fixed verifier runs before the reviewer session.

[CmdletBinding()]
param(
    [switch] $Once,
    [int] $IntervalSec = 60,
    [string] $StateRoot,
    [string] $DshEntry = ''
)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
. (Join-Path $here 'OrchStore.ps1')
. (Join-Path $here 'OrchCommands.ps1')
. (Join-Path $here 'OrchFleetCommon.ps1')
. (Join-Path $here 'OrchRouter.ps1')
. (Join-Path $here 'OrchOwners.ps1')
. (Join-Path $here 'OrchLab.ps1')
. (Join-Path $here 'OrchFleetStore.ps1')
. (Join-Path $here 'OrchDigest.ps1')
. (Join-Path $here 'OrchFleetStart.ps1')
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
. (Join-Path $here 'OrchReviewSuites.ps1')
. (Join-Path $here 'OrchReviewer.ps1')
$info = Resolve-OrchRootInfo -StateRoot $StateRoot
$root = $info.Root
if (-not [IO.Directory]::Exists($root)) { $null = [IO.Directory]::CreateDirectory($root) }
Invoke-OrchReviewerLoop -Root $root -IntervalSec $IntervalSec -Once:$Once -DshEntry $DshEntry
