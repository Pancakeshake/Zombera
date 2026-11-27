# OrchOrchestratorProfiles.ps1 - explicit coordinator profiles and quota-aware fallback.
# Model IDs are catalog IDs, never fuzzy aliases. No profile is silently substituted.

if (-not (Test-Path function:Get-OrchWorkerPool)) { . (Join-Path $PSScriptRoot 'OrchWorkerRouting.ps1') }

function Get-OrchProfileConfigPath {
    param([string] $Root)
    return (Join-Path $Root 'usage\orchestrator-profiles.json')
}

function Get-OrchPromptPolicyRepoRoot {
    return [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
}

function Read-OrchProfileConfig {
    param([string] $Root)
    $path = Get-OrchProfileConfigPath $Root
    if (-not [IO.File]::Exists($path)) {
        return [pscustomobject]@{ selectedProfile = 'gpt62-astra-high'; lowUsageThresholdPercent = 15; workerAuto = $true; workers = @('local', 'luna', 'sol', 'deepseek', 'antigravity') }
    }
    try {
        $config = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $config.PSObject.Properties['selectedProfile']) { $config | Add-Member -NotePropertyName selectedProfile -NotePropertyValue 'gpt62-astra-high' }
        if ($null -eq $config.PSObject.Properties['lowUsageThresholdPercent']) { $config | Add-Member -NotePropertyName lowUsageThresholdPercent -NotePropertyValue 15 }
        if ($null -eq $config.PSObject.Properties['workerAuto']) { $config | Add-Member -NotePropertyName workerAuto -NotePropertyValue $true }
        if ($null -eq $config.PSObject.Properties['workers']) { $config | Add-Member -NotePropertyName workers -NotePropertyValue @('local', 'luna', 'sol', 'deepseek', 'antigravity') }
        # A stored 0 is a real threshold ("exhausted only"), never a missing value.
        $config.lowUsageThresholdPercent = ConvertTo-OrchProfileThreshold $config.lowUsageThresholdPercent
        return $config
    }
    catch { return [pscustomobject]@{ selectedProfile = 'gpt62-astra-high'; lowUsageThresholdPercent = 15; workerAuto = $true; workers = @('local', 'luna', 'sol', 'deepseek', 'antigravity'); configError = 'profile config is invalid' } }
}

function ConvertTo-OrchProfileThreshold {
    param($Value)
    $threshold = 15.0
    if ($null -eq $Value) { return $threshold }
    $parsed = 0.0
    if ([double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$parsed) -and $parsed -ge 0 -and $parsed -le 100) { return $parsed }
    return $threshold
}

function Get-OrchCodexModelMetadata {
    param([string] $Model)
    $base = [string]$env:CODEX_HOME
    if ([string]::IsNullOrWhiteSpace($base)) { $base = Join-Path $env:USERPROFILE '.codex' }
    $path = Join-Path $base 'models_cache.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { $cache = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
    catch { return $null }
    foreach ($entry in @($cache.models)) {
        if ([string]$entry.slug -ceq $Model) {
            return [pscustomobject]@{
                slug = [string]$entry.slug; supported = [bool]$entry.supported_in_api
                efforts = @($entry.supported_reasoning_levels | ForEach-Object { [string]$_.effort })
                modalities = @($entry.input_modalities | ForEach-Object { [string]$_ })
            }
        }
    }
    return $null
}

function Get-OrchProfileQuota {
    param([string] $Root, [string] $Provider, [DateTime] $NowUtc = [DateTime]::UtcNow)
    if (-not (Test-Path function:Get-OrchWeeklyLeft)) { . (Join-Path $PSScriptRoot 'OrchWeeklyLeft.ps1') }
    try { $view = Get-OrchWeeklyLeft -Root $Root -Provider $Provider -NowUtc $NowUtc }
    catch { return [pscustomobject]@{ known = $false; leftPercent = $null; reason = 'quota reading unavailable' } }
    $fresh = [bool]$view.available -and -not [bool]$view.unknown -and -not [bool]$view.stale -and $null -ne $view.leftPercent
    $reason = ''
    if (-not $fresh) { $reason = 'fresh ' + $Provider + ' weekly quota is unknown or stale' }
    return [pscustomobject]@{ known = $fresh; leftPercent = $(if ($fresh) { [double]$view.leftPercent } else { $null }); reason = $reason; asOfUtc = [string]$view.asOfUtc }
}

function Get-OrchProfileDefinitions {
    return @(
        [pscustomobject][ordered]@{ id='gpt62-astra-medium'; label='GPT6.2AstraMedium'; provider='codex'; model='gpt-6.2-astra'; effort='medium'; imageSupport=$true; catalogModel='gpt-6.2-astra' },
        [pscustomobject][ordered]@{ id='deepseek-flash'; label='DeepSeekFlash'; provider='deepseek'; model=''; effort=''; imageSupport=$false; catalogModel='' },
        [pscustomobject][ordered]@{ id='claude55-opus-high'; label='Claude5.5OpusHigh'; provider='claude'; model='claude-opus-5-5'; effort='high'; imageSupport=$true; catalogModel='claude-opus-5-5' },
        [pscustomobject][ordered]@{ id='gpt62-astra-high'; label='GPT6.2AstraHigh'; provider='codex'; model='gpt-6.2-astra'; effort='high'; imageSupport=$true; catalogModel='gpt-6.2-astra' },
        [pscustomobject][ordered]@{ id='antigravity-neon-xhigh'; label='AntigravityNeonXHigh'; provider='antigravity'; model='gemini-4-neon-xhigh'; effort='xhigh'; imageSupport=$true; catalogModel='gemini-4-neon-xhigh' },
        [pscustomobject][ordered]@{ id='antigravity-hydrogen-high'; label='AntigravityHydrogenHigh'; provider='antigravity'; model='gemini-4-hydrogen-high'; effort='high'; imageSupport=$true; catalogModel='gemini-4-hydrogen-high' },
        [pscustomobject][ordered]@{ id='antigravity-flash-medium'; label='AntigravityFlashMedium'; provider='antigravity'; model='gemini-3.8-flash-medium'; effort='medium'; imageSupport=$true; catalogModel='gemini-3.8-flash-medium' }
    )
}

function Get-OrchProfileAvailability {
    param([string] $Root, $Definition, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $available = $false; $reason = ''; $imageSupport = [bool]$Definition.imageSupport
    if ([string]$Definition.provider -eq 'codex') {
        $meta = Get-OrchCodexModelMetadata ([string]$Definition.catalogModel)
        if ($null -eq $meta -or -not $meta.supported) { $reason = 'model ID is absent from the installed Codex model catalog' }
        elseif ([string]$Definition.effort -and @($meta.efforts) -notcontains [string]$Definition.effort) { $reason = 'requested reasoning effort is unsupported by the installed Codex model catalog' }
        else {
            $imageSupport = @($meta.modalities) -contains 'image'
            $quota = Get-OrchProfileQuota $Root 'codex' $NowUtc
            if (-not $quota.known) { $reason = [string]$quota.reason }
            elseif ([double]$quota.leftPercent -le 0) { $reason = 'fresh Codex weekly quota is exhausted' }
            else { $available = $true }
        }
    } elseif ([string]$Definition.provider -eq 'claude') {
        $cmd = Get-Command claude -ErrorAction SilentlyContinue
        if ($null -eq $cmd) { $reason = 'Claude Code CLI is not installed' }
        else {
            $quota = Get-OrchProfileQuota $Root 'claude' $NowUtc
            if (-not $quota.known) { $reason = [string]$quota.reason }
            elseif ([double]$quota.leftPercent -le 0) { $reason = 'fresh Claude weekly quota is exhausted' }
            else { $available = $true }
        }
    } elseif ([string]$Definition.provider -eq 'deepseek') {
        $status = Get-OrchWorkerAvailability -Root $Root -Id 'deepseek' -NowUtc $NowUtc
        $available = [bool]$status.available
        $reason = [string]$status.reason
        $Definition.model = [string]$status.model
        $imageSupport = $false
    } elseif ([string]$Definition.provider -eq 'antigravity') {
        if (-not (Test-Path function:Get-OrchThreadAgyExe)) { . (Join-Path $PSScriptRoot 'OrchThreadsAgy.ps1') }
        $exe = Get-OrchThreadAgyExe -Root $Root
        if (-not [string]::IsNullOrWhiteSpace($exe) -and [IO.File]::Exists($exe)) {
            $available = $true; $imageSupport = $true
        } else {
            $reason = 'Antigravity CLI (agy.exe) is not installed'
        }
    }
    return [pscustomobject]@{ available = $available; reason = $reason; imageSupport = $imageSupport }
}

function Get-OrchOrchestratorCatalog {
    param([string] $Root, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $config = Read-OrchProfileConfig $Root
    $profiles = @()
    foreach ($definition in @(Get-OrchProfileDefinitions)) {
        $status = Get-OrchProfileAvailability $Root $definition $NowUtc
        $available = [bool]$status.available
        $reason = [string]$status.reason
        $nativeAvailable = [bool]$status.available
        if ([string]$definition.id -eq 'claude55-opus-high') {
            $claudeQuota = Get-OrchProfileQuota $Root 'claude' $NowUtc
            $threshold = [double]$config.lowUsageThresholdPercent
            $fallbackDefinition = $null
            foreach ($other in @(Get-OrchProfileDefinitions)) { if ([string]$other.id -eq 'gpt62-astra-high') { $fallbackDefinition = $other; break } }
            $fallbackReady = ($null -ne $fallbackDefinition -and [bool](Get-OrchProfileAvailability $Root $fallbackDefinition $NowUtc).available)
            if ($claudeQuota.known -and [double]$claudeQuota.leftPercent -le $threshold -and $fallbackReady) {
                $available = $true
                $reason = 'intent routes to GPT-6.2 Astra because Claude quota is at/below configured threshold'
            }
        }
        $profiles += [pscustomobject][ordered]@{
            id = [string]$definition.id; label = [string]$definition.label; provider = [string]$definition.provider
            model = [string]$definition.model; effort = [string]$definition.effort
            available = $available; nativeAvailable = $nativeAvailable; reason = $reason; imageSupport = [bool]$status.imageSupport
        }
    }
    $selected = [string]$config.selectedProfile
    if (@($profiles | ForEach-Object { [string]$_.id }) -notcontains $selected) { $selected = 'gpt62-astra-high' }
    $pool = Get-OrchWorkerPool -Root $Root -Config $config -NowUtc $NowUtc
    $usage = Get-OrchUsageRoutingPolicy -Root $Root -ThresholdPercent ([double]$config.lowUsageThresholdPercent) -NowUtc $NowUtc
    $workerConfig = Get-OrchWorkerPool -Root $Root -Config $config -NowUtc $NowUtc
    return [pscustomobject][ordered]@{
        profiles = @($profiles); selectedProfile = $selected; workerAuto = [bool]$workerConfig.auto
        workers = @($workerConfig.selected); workerAvailability = @($workerConfig.workers); usageRouting = $usage
    }
}

function Set-OrchOrchestratorSelection {
    param([string] $Root, [string] $ProfileId = '', [object] $WorkerAuto = $null,
        [string[]] $Workers = $null, [object] $LowUsageThresholdPercent = $null)
    $config = Read-OrchProfileConfig $Root
    if (-not [string]::IsNullOrWhiteSpace($ProfileId)) {
        if (@((Get-OrchProfileDefinitions) | ForEach-Object { [string]$_.id }) -notcontains $ProfileId) { throw 'chat: unknown orchestrator profile' }
        $config.selectedProfile = $ProfileId
    }
    if ($null -ne $WorkerAuto) { $config.workerAuto = [bool]$WorkerAuto }
    if ($null -ne $LowUsageThresholdPercent) { $config.lowUsageThresholdPercent = [double]$LowUsageThresholdPercent }
    if ($null -ne $Workers) {
        $selected = @()
        foreach ($worker in $Workers) {
            $id = ([string]$worker).ToLowerInvariant()
            if (@(Get-OrchWorkerIds) -notcontains $id) { throw ('chat: unknown worker ID: ' + $worker) }
            if ($selected -notcontains $id) { $selected += $id }
        }
        $config.workers = @($selected)
    }
    $dir = [IO.Path]::GetDirectoryName((Get-OrchProfileConfigPath $Root))
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $out = [ordered]@{
        selectedProfile = [string]$config.selectedProfile; lowUsageThresholdPercent = [double]$config.lowUsageThresholdPercent
        workerAuto = [bool]$config.workerAuto; workers = @($config.workers)
    }
    [IO.File]::WriteAllText((Get-OrchProfileConfigPath $Root), ((ConvertTo-Json -InputObject $out -Depth 5) + "`n"), (New-Object Text.UTF8Encoding($false)))
    return (Get-OrchOrchestratorCatalog -Root $Root)
}

function Set-OrchLowUsageThreshold {
    param([string] $Root, [double] $Percent)
    if ($Percent -lt 0 -or $Percent -gt 100) { throw 'chat: low usage threshold must be between 0 and 100 percent' }
    return (Set-OrchOrchestratorSelection -Root $Root -ProfileId '' -LowUsageThresholdPercent $Percent)
}

function Resolve-OrchEffectiveProfile {
    param([string] $Root, [string] $RequestedProfile, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $catalog = Get-OrchOrchestratorCatalog -Root $Root -NowUtc $NowUtc
    $requested = [string]$RequestedProfile
    if ([string]::IsNullOrWhiteSpace($requested)) { $requested = [string]$catalog.selectedProfile }
    $profile = $null
    foreach ($candidate in @($catalog.profiles)) { if ([string]$candidate.id -ceq $requested) { $profile = $candidate; break } }
    if ($null -eq $profile) { return [pscustomobject]@{ ok=$false; requestedProfile=$requested; effectiveProfile=''; reason='unknown orchestrator profile'; profile=$null } }
    if ([string]$profile.id -eq 'claude55-opus-high') {
        $claudeQuota = Get-OrchProfileQuota $Root 'claude' $NowUtc
        $threshold = [double]$catalog.usageRouting.lowUsageThresholdPercent
        $shouldShare = $false; $reason = ''
        if (-not $claudeQuota.known) { $reason = [string]$claudeQuota.reason }
        elseif ([double]$claudeQuota.leftPercent -le 0) { $shouldShare = $true; $reason = 'Claude weekly quota exhausted; GPT-6.2 Astra is orchestrating until Claude quota returns (Claude weekly quota is exhausted)' }
        elseif ([double]$claudeQuota.leftPercent -le $threshold) { $shouldShare = $true; $reason = ('Claude weekly quota is at or below configured ' + [string]$threshold + '% sharing threshold') }
        if ($shouldShare) {
            $fallback = $null
            foreach ($candidate in @($catalog.profiles)) { if ([string]$candidate.id -eq 'gpt62-astra-high') { $fallback = $candidate; break } }
            if ($null -ne $fallback -and [bool]$fallback.available) {
                return [pscustomobject]@{ ok=$true; requestedProfile=$requested; effectiveProfile=[string]$fallback.id; reason=$reason; profile=$fallback }
            }
            return [pscustomobject]@{ ok=$false; requestedProfile=$requested; effectiveProfile=''; reason=($reason + '; GPT-6.2 Astra fallback is unavailable: ' + [string]$fallback.reason); profile=$null }
        }
        if (-not [bool]$profile.available) { return [pscustomobject]@{ ok=$false; requestedProfile=$requested; effectiveProfile=''; reason=[string]$profile.reason; profile=$null } }
    } elseif (-not [bool]$profile.available) {
        return [pscustomobject]@{ ok=$false; requestedProfile=$requested; effectiveProfile=''; reason=[string]$profile.reason; profile=$null }
    }
    return [pscustomobject]@{ ok=$true; requestedProfile=$requested; effectiveProfile=$requested; reason='requested profile'; profile=$profile }
}

function Get-OrchUsageRoutingPolicy {
    param([string] $Root, [double] $ThresholdPercent = 15, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $ThresholdPercent = [double](ConvertTo-OrchProfileThreshold $ThresholdPercent)
    $codex = Get-OrchProfileQuota $Root 'codex' $NowUtc
    $claude = Get-OrchProfileQuota $Root 'claude' $NowUtc
    return [pscustomobject][ordered]@{
        lowUsageThresholdPercent = $ThresholdPercent; codex = $codex; claude = $claude
        claudeFallbackProfile = 'gpt62-astra-high'; fallbackRequiresFreshCodexQuota = $true
    }
}
