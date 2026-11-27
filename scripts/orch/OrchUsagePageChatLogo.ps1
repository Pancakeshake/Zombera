# OrchUsagePageChatLogo.ps1 - the provider logo CSS/flags for the self-contained chat page.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchUsageLogoDataUri)) {
    . (Join-Path $PSScriptRoot 'OrchUsagePageLogo.ps1')
}

function Get-OrchUsageProviderLogoAvailable {
    param([string] $Name)
    $uri = Get-OrchUsageLogoDataUri $Name
    return (-not [string]::IsNullOrWhiteSpace($uri))
}

function Get-OrchUsageChatProviderCss {
    $css = '.provider-mark.provider-logo{background-size:contain;background-position:center;background-repeat:no-repeat;margin-right:0;vertical-align:middle}' + "`n"
    $orch = Get-OrchUsageLogoDataUri 'orch-icon-64'
    if (-not [string]::IsNullOrWhiteSpace($orch)) {
        $css += ':root{--provider-orch:url(' + $orch + ')}' + "`n"
        $css += '.provider-mark.provider-root{background-image:var(--provider-orch)}' + "`n"
    }
    $codex = Get-OrchUsageLogoDataUri 'codex-logo-64'
    if (-not [string]::IsNullOrWhiteSpace($codex)) {
        $css += ':root{--provider-codex:url(' + $codex + ')}' + "`n"
        $css += '.provider-mark.provider-codex{background-image:var(--provider-codex)}' + "`n"
    }
    return $css
}

function Get-OrchUsageProviderLogoFlagsJson {
    $flags = [ordered]@{
        claude = [bool](Get-OrchUsageProviderLogoAvailable 'claude-logo-64')
        deepseek = [bool](Get-OrchUsageProviderLogoAvailable 'deepseek-logo-64')
        codex = [bool](Get-OrchUsageProviderLogoAvailable 'codex-logo-64')
        orch = [bool](Get-OrchUsageProviderLogoAvailable 'orch-icon-64')
    }
    return ($flags | ConvertTo-Json -Compress)
}
