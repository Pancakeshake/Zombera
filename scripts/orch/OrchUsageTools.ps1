# OrchUsageTools.ps1 - render local CLI and project MCP state from the Tools health cache.
# The cache is written by the bounded background checks in OrchToolsHealth.ps1; this file never probes.
. (Join-Path $PSScriptRoot 'OrchToolsHealth.ps1')

function Get-OrchUsageToolsCacheStale {
    param($Cache, [DateTimeOffset] $NowUtc)
    if ($null -eq $Cache) { return $false }
    $checked = ConvertTo-OrchToolsHealthUtc $Cache.checkedUtc
    if ($null -eq $checked) { return $false }
    return (($NowUtc - $checked).TotalMinutes -gt 15)
}

function Format-OrchToolsHealthStamp {
    param($Value, [DateTimeOffset] $NowLocal)
    $utc = ConvertTo-OrchToolsHealthUtc $Value
    if ($null -eq $utc) { return '' }
    $local = $utc.ToLocalTime()
    if ($local.Date -eq $NowLocal.Date) { return $local.ToString('HH:mm', [Globalization.CultureInfo]::InvariantCulture) }
    return $local.ToString('dd MMM HH:mm', [Globalization.CultureInfo]::InvariantCulture)
}

function Format-OrchToolsHealthAvailability {
    param($Row, [string] $CacheCheckedUtc, [bool] $CacheStale, [DateTimeOffset] $NowLocal)
    $state = [string]$Row.state
    if ($state -ne 'up' -and $state -ne 'down' -and $state -ne 'unknown') { $state = 'unknown' }
    $label = 'Unknown'
    if ($state -eq 'up') { $label = 'Up' }
    if ($state -eq 'down') { $label = 'Down' }
    $checkedText = Format-OrchToolsHealthStamp $Row.checkedUtc $NowLocal
    if ([string]::IsNullOrWhiteSpace($checkedText)) { $checkedText = Format-OrchToolsHealthStamp $CacheCheckedUtc $NowLocal }
    if ([string]::IsNullOrWhiteSpace($checkedText)) { $checkedText = 'unknown' }
    if (-not ([bool]$Row.stale -or $CacheStale)) { return ($label + ' ' + [char]0x00B7 + ' checked ' + $checkedText) }
    $text = $label + ' (stale) ' + [char]0x00B7 + ' last checked ' + $checkedText
    $lastUpText = Format-OrchToolsHealthStamp $Row.lastUpUtc $NowLocal
    if (-not [string]::IsNullOrWhiteSpace($lastUpText) -and $lastUpText -ne $checkedText) { $text += ' ' + [char]0x00B7 + ' last up ' + $lastUpText }
    return $text
}

function Get-OrchUsageToolsState {
    param($Cache, [string] $Id, [bool] $CacheStale)
    $row = $null
    if ($null -ne $Cache) {
        foreach ($candidate in @($Cache.rows)) {
            if ($null -ne $candidate -and [string]$candidate.id -ceq $Id) { $row = $candidate; break }
        }
    }
    if ($null -eq $row) { return [pscustomobject]@{ availability='Not checked yet'; detail=''; state='unknown'; stale=$false } }
    $state = [string]$row.state
    if ($state -ne 'up' -and $state -ne 'down' -and $state -ne 'unknown') { $state = 'unknown' }
    $availability = Format-OrchToolsHealthAvailability -Row $row -CacheCheckedUtc ([string]$Cache.checkedUtc) -CacheStale $CacheStale -NowLocal ([DateTimeOffset]::Now)
    return [pscustomobject]@{ availability=$availability; detail=[string]$row.detail; state=$state; stale=([bool]$row.stale -or $CacheStale) }
}

function Get-OrchUsageToolsSpanClass {
    param([string] $State, [bool] $Stale)
    $value = [string]$State
    if ($value -ne 'up' -and $value -ne 'down' -and $value -ne 'unknown') { $value = 'unknown' }
    $class = 'tools-state tools-' + $value
    if ($Stale) { $class += ' tools-stale' }
    return $class
}

function Get-OrchUsageToolsMcpNames {
    param([string] $RepositoryRoot)
    $config = Read-OrchToolsHealthMcpConfig -RepositoryRoot $RepositoryRoot
    $servers = @()
    foreach ($server in @($config.servers)) {
        $name = [string]$server.name
        $servers += [pscustomobject]@{ name=$name; label=(Get-OrchToolsHealthMcpLabel -Name $name); availability='Not checked yet'; provenance='.vscode/mcp.json' }
    }
    return [pscustomobject]@{ servers=@($servers); notice=[string]$config.notice }
}

function Get-OrchUsageToolsMetadata {
    [CmdletBinding()]
    param([string] $RepositoryRoot = (Join-Path $PSScriptRoot '..\..'))
    try { $root = [IO.Path]::GetFullPath($RepositoryRoot) }
    catch { $root = '' }
    $validRoot = -not [string]::IsNullOrWhiteSpace($root) -and [IO.Directory]::Exists($root) -and
        (Test-OrchUsageToolsSafePath -Root $root -Path $root)
    if (-not $validRoot) {
        return [pscustomobject]@{ ok=$false; tools=@(); mcpServers=@(); gatewayStatus='Not checked yet'; gatewayDetail='';
            gatewayState='unknown'; gatewayStale=$false;
            guidance='Use CLI tools first. Use MCP only when the CLI cannot perform the task or MCP offers a comparable measured quality gain within budget.';
            notice='Repository root is unavailable or unsafe.' }
    }
    $cache = Read-OrchToolsHealth -RepositoryRoot $root
    $cacheStale = Get-OrchUsageToolsCacheStale -Cache $cache -NowUtc ([DateTimeOffset]::UtcNow)
    $unity = Get-OrchUsageToolsState -Cache $cache -Id 'unity-cli' -CacheStale $cacheStale
    $blender = Get-OrchUsageToolsState -Cache $cache -Id 'blender-cli' -CacheStale $cacheStale
    $tools = @(
        [pscustomobject]@{ name='Unity CLI'; availability=$unity.availability; provenance='Command or standard install path'; detail=$unity.detail; state=$unity.state; stale=$unity.stale },
        [pscustomobject]@{ name='Blender CLI'; availability=$blender.availability; provenance='C:\Program Files\Blender Foundation\Blender 5.1\blender.exe'; detail=$blender.detail; state=$blender.state; stale=$blender.stale }
    )
    $mcp = Get-OrchUsageToolsMcpNames -RepositoryRoot $root
    $mcpServers = @()
    foreach ($server in @($mcp.servers)) {
        $state = Get-OrchUsageToolsState -Cache $cache -Id ('mcp:' + [string]$server.name) -CacheStale $cacheStale
        $mcpServers += [pscustomobject]@{ name=$server.name; label=$server.label; availability=$state.availability;
            provenance=$server.provenance; detail=$state.detail; state=$state.state; stale=$state.stale }
    }
    $gateway = Get-OrchUsageToolsState -Cache $cache -Id 'gateway' -CacheStale $cacheStale
    $notice = [string]$mcp.notice
    if ([string]::IsNullOrWhiteSpace($notice)) { $notice='Checked in the background every 5 minutes by orch serve, with short timeouts. Stdio MCP servers run only while a client uses them, so they are checked as installed, not connected.' }
    if ($null -eq $cache) { $notice = $notice + ' No check has run yet.' }
    return [pscustomobject]@{
        ok=$true; tools=$tools; mcpServers=@($mcpServers); gatewayStatus=$gateway.availability
        gatewayDetail=$gateway.detail; gatewayState=$gateway.state; gatewayStale=$gateway.stale
        guidance='Use CLI tools first. Use MCP only when the CLI cannot perform the task or MCP offers a comparable measured quality gain within budget.'
        notice=$notice
    }
}

function Get-OrchUsageToolsHtml {
    [CmdletBinding()]
    param([string] $RepositoryRoot = (Join-Path $PSScriptRoot '..\..'))
    $data = Get-OrchUsageToolsMetadata -RepositoryRoot $RepositoryRoot
    $encode = { param([string] $Value) [System.Net.WebUtility]::HtmlEncode([string]$Value) }
    $html = '<section class="tools-panel"><h2>Tools</h2><p class="tools-guidance">' + (& $encode $data.guidance) + '</p>'
    $html += '<h3>Local command line</h3><ul class="tools-list">'
    foreach ($tool in @($data.tools)) {
        $class = Get-OrchUsageToolsSpanClass -State $tool.state -Stale ([bool]$tool.stale)
        $html += '<li><strong>' + (& $encode $tool.name) + '</strong> <span class="' + $class + '">' + (& $encode $tool.availability) + '</span><small>' + (& $encode $tool.detail) + '</small></li>'
    }
    $html += '</ul><h3>Project MCP configuration</h3><ul class="tools-list">'
    if (@($data.mcpServers).Count -eq 0) { $html += '<li>No configured project MCP servers were found.</li>' }
    foreach ($server in @($data.mcpServers)) {
        $class = Get-OrchUsageToolsSpanClass -State $server.state -Stale ([bool]$server.stale)
        $html += '<li><strong>' + (& $encode $server.label) + '</strong> <span class="' + $class + '">' + (& $encode $server.availability) + '</span><small>' + (& $encode $server.detail) + '</small></li>'
    }
    $gatewayClass = Get-OrchUsageToolsSpanClass -State $data.gatewayState -Stale ([bool]$data.gatewayStale)
    $gwSep = if (-not [string]::IsNullOrWhiteSpace([string]$data.gatewayDetail)) { ' · ' } else { '' }
    $html += '</ul><p class="tools-gateway">Dynamic tool gateway: <span class="' + $gatewayClass + '">' + (& $encode $data.gatewayStatus) + '</span>' + $gwSep + '<small>' + (& $encode $data.gatewayDetail) + '</small></p>'
    $html += '<p class="tools-notice">' + (& $encode $data.notice) + '</p></section>'
    return $html
}
