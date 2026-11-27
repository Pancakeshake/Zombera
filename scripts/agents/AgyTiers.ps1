# AgyTiers.ps1 - the bridge's one table of Antigravity model/effort defaults per run tier.
# Mechanical (worker default) uses Gemini 4 Hydrogen (High); design (orchestrator/review)
# uses Gemini 4 Neon (XHigh). Explicit -Model or -ReasoningEffort always wins.
# Windows PowerShell 5.1 only. Nothing here starts a model.

$script:AgyTierNames = @('mechanical', 'design')
$script:AgyTierDefaults = @{
    mechanical = [pscustomobject]@{ Model = 'gemini-4-hydrogen-high'; ReasoningEffort = 'high' }
    design     = [pscustomobject]@{ Model = 'gemini-4-neon-xhigh'; ReasoningEffort = 'xhigh' }
}

function Get-AgyTierNames {
    return @($script:AgyTierNames)
}

function Get-AgyTierDefault {
    param([string] $Tier = 'mechanical')
    $key = if ([string]::IsNullOrWhiteSpace($Tier)) { 'mechanical' } else { $Tier.ToLowerInvariant() }
    if (-not $script:AgyTierDefaults.ContainsKey($key)) { throw "unknown Antigravity tier: $Tier" }
    return $script:AgyTierDefaults[$key]
}

# An explicit model or effort always wins; the tier only fills what the caller left out.
function Get-AgyTierLaunch {
    param([string] $Tier = 'mechanical', [string] $Model = '', [string] $ReasoningEffort = '')
    $defaults = Get-AgyTierDefault $Tier
    $key = if ([string]::IsNullOrWhiteSpace($Tier)) { 'mechanical' } else { $Tier.ToLowerInvariant() }
    return [pscustomobject][ordered]@{
        Tier = $key
        Model = $(if ([string]::IsNullOrWhiteSpace($Model)) { [string]$defaults.Model } else { $Model })
        ReasoningEffort = $(if ([string]::IsNullOrWhiteSpace($ReasoningEffort)) { [string]$defaults.ReasoningEffort } else { $ReasoningEffort })
    }
}
