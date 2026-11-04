# OrchGate.ps1 - bridge-side enforcement of the orch holds and the editor slot.
# Dot-sourced by Invoke-DeepSeek.ps1; the store replay itself stays in scripts\orch.

. (Join-Path (Split-Path $PSScriptRoot -Parent) 'orch\OrchStore.ps1')

# $null means no store: every caller then behaves exactly as it did before orch existed.
function Resolve-BridgeOrchGate {
    param([string] $StateRoot, [string] $OrchRoot)
    $info = Resolve-OrchRootInfo -StateRoot $StateRoot -OrchRoot $OrchRoot
    $gate = Get-OrchGate -StateRoot $info.Root
    if (-not $gate.present) {
        Write-OrchNoStoreNotice $gate.root $info.Explicit
        return $null
    }
    return $gate
}

function Exit-OrchHeld {
    param([string] $Rule, [string] $Reason)
    [Console]::Error.WriteLine("held: $Rule ($Reason)")
    exit 6
}

function Assert-BridgeOrchAllow {
    param($Gate, [bool] $AllowUnity, [bool] $AllowBlender, [string] $Slot)
    if ($null -eq $Gate) { return }
    if ($Gate.health -ne 'ok') { Exit-OrchHeld 'store' "store=$($Gate.health)" }
    if ($Gate.holds.ContainsKey('bridge-launch')) { Exit-OrchHeld 'bridge-launch' ([string]$Gate.holds['bridge-launch']) }
    if ($AllowBlender -and $Gate.holds.ContainsKey('blender')) { Exit-OrchHeld 'blender' ([string]$Gate.holds['blender']) }
    if (-not $AllowUnity) { return }
    if ($Gate.holds.ContainsKey('editor')) { Exit-OrchHeld 'editor' ([string]$Gate.holds['editor']) }
    if ([string]::IsNullOrWhiteSpace($Slot)) { Exit-OrchHeld 'editor' '-Slot is required and must name the current editor holder' }
    if ($null -eq $Gate.holder -or [string]$Gate.holder.id -cne $Slot) { Exit-OrchHeld 'editor' "-Slot '$Slot' is not the current editor holder" }
    if ([string]$Gate.holder.kind -ne 'editor') { Exit-OrchHeld 'editor' "-Slot '$Slot' is kind $($Gate.holder.kind), not editor" }
}
