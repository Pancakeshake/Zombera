# OrchRecipeGate.ps1 - strict run gate. It reuses the existing store replay and the existing
# Unity decision, then closes the two legacy exemptions: no store is never allowed, and a
# read-only-looking Unity command still needs the current editor holder and its slot.

function New-OrchRecipeBlocked {
    param([string] $Rule, [string] $Reason, $Gate)
    return [pscustomobject]@{ Ok = $false; Rule = $Rule; Reason = $Reason; Gate = $Gate }
}

function Get-OrchRecipeGateDecision {
    param($Recipe, [string] $StateRoot, [string] $Slot)
    if ([string]::IsNullOrWhiteSpace($StateRoot)) { throw 'StateRoot is required for Run' }
    if ([string]$Recipe.kind -eq 'unity') {
        # Read presence first so a missing store is a recipe refusal, not the legacy
        # "not enforcing" notice. Then reuse the shared editor decision for hold/slot/kind.
        $gate = Get-OrchGate -StateRoot $StateRoot
        if ($null -eq $gate -or -not [bool]$gate.present) {
            return (New-OrchRecipeBlocked 'store' 'orch store is missing' $gate)
        }
        if ([string]$gate.health -ne 'ok') {
            return (New-OrchRecipeBlocked 'store' 'orch store is unhealthy' $gate)
        }
        # bridge-launch is the global user halt. The shared editor decision does not check it.
        if ($gate.holds.ContainsKey('bridge-launch')) {
            return (New-OrchRecipeBlocked 'bridge-launch' 'bridge-launch hold is active' $gate)
        }
        # The shared decision supplies the editor-hold / slot / kind rules. We deliberately
        # pass a non-read-only token so its status/list exemption cannot apply.
        $decision = Get-OrchUnityGateDecision -UnityArgs @('recipe') -Slot $Slot -Root $StateRoot -Explicit $true
        $gate = $decision.Gate
        if ([string]$decision.Rule) {
            return (New-OrchRecipeBlocked 'editor' 'editor hold or slot mismatch' $gate)
        }
        return [pscustomobject]@{ Ok = $true; Rule = ''; Reason = ''; Gate = $gate }
    }

    $gate = Get-OrchGate -StateRoot $StateRoot
    if ($null -eq $gate -or -not [bool]$gate.present) {
        return (New-OrchRecipeBlocked 'store' 'orch store is missing' $gate)
    }
    if ([string]$gate.health -ne 'ok') {
        return (New-OrchRecipeBlocked 'store' 'orch store is unhealthy' $gate)
    }
    foreach ($hold in @('bridge-launch', 'blender')) {
        if ($gate.holds.ContainsKey($hold)) {
            return (New-OrchRecipeBlocked $hold "$hold hold is active" $gate)
        }
    }
    if ([string]::IsNullOrWhiteSpace($Slot)) {
        return (New-OrchRecipeBlocked 'blender' 'blender hold or slot mismatch' $gate)
    }
    if ($null -eq $gate.holder -or [string]$gate.holder.id -cne $Slot) {
        return (New-OrchRecipeBlocked 'blender' 'blender hold or slot mismatch' $gate)
    }
    if ([string]$gate.holder.kind -ne 'blender') {
        return (New-OrchRecipeBlocked 'blender' 'blender hold or slot mismatch' $gate)
    }
    return [pscustomobject]@{ Ok = $true; Rule = ''; Reason = ''; Gate = $gate }
}
