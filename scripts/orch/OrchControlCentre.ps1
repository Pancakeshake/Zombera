# OrchControlCentre.ps1 - unified zero-token aggregator for all 4 Control Centre pillars
# (World & 2D/3D Seeds, Offline Simulations, Command Diagnostics, Multi-Agent Context Bus).
# Keeps OrchUsagePage.ps1 under 500 lines. Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchControlWorldData)) { . (Join-Path $PSScriptRoot 'OrchControlSeeds.ps1') }
if (-not (Test-Path function:Get-OrchControlSimsData)) { . (Join-Path $PSScriptRoot 'OrchControlSims.ps1') }
if (-not (Test-Path function:Get-OrchControlDiagData)) { . (Join-Path $PSScriptRoot 'OrchControlDiag.ps1') }
if (-not (Test-Path function:Read-OrchControlDigestHistory)) { . (Join-Path $PSScriptRoot 'OrchControlDigest.ps1') }
if (-not (Test-Path function:Get-OrchPlaygroundData)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundData.ps1') }

function Get-OrchControlCentreData {
    param([string] $Root, [string] $ProjectRoot = '')
    return [ordered]@{
        world      = (Get-OrchControlWorldData -Root $Root -ProjectRoot $ProjectRoot)
        sims       = (Get-OrchControlSimsData -Root $Root -ProjectRoot $ProjectRoot)
        diag       = (Get-OrchControlDiagData -Root $Root)
        digests    = @(Read-OrchControlDigestHistory -Root $Root -Limit 20)
        playground = (Get-OrchPlaygroundData -Root $Root)
    }
}
