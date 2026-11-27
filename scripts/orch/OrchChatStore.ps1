if (-not (Test-Path function:Get-OrchBridgeRootPath) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
# OrchChatStore.ps1 - chat store helpers split out of OrchChats.ps1 / OrchStore.ps1.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Write-OrchTextAtomic)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }

# Default live roots. USERPROFILE/APPDATA keep the fixture sentinel honest; the literals
# remain the fallback when those variables are absent.
function Get-OrchChatDefaultRoots {
    $profileHome = $env:USERPROFILE
    if ([string]::IsNullOrWhiteSpace($profileHome)) { $profileHome = 'C:\Users\codyc' }
    $appData = $env:APPDATA
    if ([string]::IsNullOrWhiteSpace($appData)) { $appData = (Join-Path $profileHome 'AppData\Roaming') }
    return [pscustomobject]@{
        Sessions = (Join-Path $appData 'Claude\claude-code-sessions')
        Projects = (Join-Path $profileHome '.claude\projects')
        Notes = (Join-Path $appData 'Claude\side-session-notes')
        Bridge = (Get-OrchBridgeRootPath '')
    }
}

# Chat hold names: the fixed holds plus one per chat (chat:<slug>).
function Test-OrchChatHoldName {
    param([string] $Name)
    return ([string]$Name -match '^chat:[a-z0-9][a-z0-9-]{0,39}$')
}

# This helper lets write failures reach Get-OrchChatRows; that caller logs the cache warning
# but keeps the rows it already read, while source-read failures remain visible as unavailable.
function Save-OrchChatRowsCache {
    param([string] $Path, $Cache, [long] $BytesRead)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $Cache.lastTranscriptBytesRead = [long]$BytesRead
    $Cache.updatedUtc = (Get-OrchUtc)
    Write-OrchTextAtomic -Path $Path -Text ((ConvertTo-Json -InputObject $Cache -Depth 14) + "`n")
}
