# OrchUsagePageLogo.ps1 - data URIs for the page's self-contained logo images.
# The PNG is read and base64-encoded once per process; a missing asset returns nothing.
# Windows PowerShell 5.1 only.
if ($null -eq $script:OrchUsageLogoRoot) { $script:OrchUsageLogoRoot = $PSScriptRoot }
if ($null -eq $script:OrchUsageLogoCache) { $script:OrchUsageLogoCache = @{} }

function Get-OrchUsageLogoDataUri {
    param([string] $Name)
    if ([string]::IsNullOrWhiteSpace($Name)) { return $null }
    if ($script:OrchUsageLogoCache.ContainsKey($Name)) { return $script:OrchUsageLogoCache[$Name] }
    $uri = $null
    $path = Join-Path (Join-Path $script:OrchUsageLogoRoot 'assets') ($Name + '.png')
    try {
        if ([IO.File]::Exists($path)) {
            $uri = 'data:image/png;base64,' + [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))
        }
    } catch { $uri = $null }
    $script:OrchUsageLogoCache[$Name] = $uri
    return $uri
}
