# CodexTiers.ps1 - the bridge's one table of Codex model/effort defaults per run tier.
# The model IDs and efforts are the ones already named by the orch profile catalog
# (scripts\orch\OrchOrchestratorProfiles.ps1: gpt6-luna/medium, gpt61-sol-high/high)
# and the Sol worker launch (scripts\orch\OrchWorkerRouting.ps1). This file is the
# bridge's single source; Test-CodexTiers guards it against drift.
# Windows PowerShell 5.1 only. Nothing here starts a model.

$script:CodexTierNames = @('mechanical', 'design')
$script:CodexTierDefaults = @{
    mechanical = [pscustomobject]@{ Model = 'gpt-6-luna'; ReasoningEffort = 'medium' }
    design     = [pscustomobject]@{ Model = 'gpt-6.1-sol'; ReasoningEffort = 'high' }
}

function Get-CodexTierNames {
    return @($script:CodexTierNames)
}

function Get-CodexTierDefault {
    param([string] $Tier = 'mechanical')
    $key = if ([string]::IsNullOrWhiteSpace($Tier)) { 'mechanical' } else { $Tier.ToLowerInvariant() }
    if (-not $script:CodexTierDefaults.ContainsKey($key)) { throw "unknown Codex tier: $Tier" }
    return $script:CodexTierDefaults[$key]
}

# An explicit model or effort always wins; the tier only fills what the caller left out.
function Get-CodexTierLaunch {
    param([string] $Tier = 'mechanical', [string] $Model = '', [string] $ReasoningEffort = '')
    $defaults = Get-CodexTierDefault $Tier
    $key = if ([string]::IsNullOrWhiteSpace($Tier)) { 'mechanical' } else { $Tier.ToLowerInvariant() }
    return [pscustomobject][ordered]@{
        Tier = $key
        Model = $(if ([string]::IsNullOrWhiteSpace($Model)) { [string]$defaults.Model } else { $Model })
        ReasoningEffort = $(if ([string]::IsNullOrWhiteSpace($ReasoningEffort)) { [string]$defaults.ReasoningEffort } else { $ReasoningEffort })
    }
}
