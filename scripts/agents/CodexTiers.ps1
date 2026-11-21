# CodexTiers.ps1 - the bridge's one table of Codex model/effort defaults per run tier.
# Both tiers use GPT 6.2 Astra since 2026-11-21 (user seq 6037); only the effort differs.
# This file is the bridge's single source; Test-CodexTiers guards it.
# Windows PowerShell 5.1 only. Nothing here starts a model.

$script:CodexTierNames = @('mechanical', 'design')
$script:CodexTierDefaults = @{
    mechanical = [pscustomobject]@{ Model = 'gpt-6.2-astra'; ReasoningEffort = 'medium' }
    design     = [pscustomobject]@{ Model = 'gpt-6.2-astra'; ReasoningEffort = 'high' }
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
