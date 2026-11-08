# OrchToolsHealth.ps1 - bounded connection checks and their cache for the Tools card.
# The render path only reads the cache; probes run from the orch serve refresh pass.
# shortcut: cache keyed by repository root, not ORCH_ROOT; move to the state root if the page gets $Root
function Test-OrchUsageToolsSafePath {
    param([string] $Root, [string] $Path)
    if ([string]::IsNullOrWhiteSpace($Root) -or [string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\')
        $full = [IO.Path]::GetFullPath($Path)
        if (-not ($full.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase) -or
            $full.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase))) { return $false }
        $cursor = [IO.Path]::GetPathRoot($rootFull)
        if ([string]::IsNullOrWhiteSpace($cursor)) { return $false }
        $parts = @($rootFull.Substring($cursor.Length).TrimStart('\').Split('\') | Where-Object { $_ })
        $suffix = $full.Substring($rootFull.Length).TrimStart('\')
        if ($suffix) { $parts += $suffix.Split('\') }
        $cursor = $cursor.TrimEnd('\') + '\'
        foreach ($part in $parts) {
            $cursor = Join-Path $cursor $part
            if (-not [IO.File]::Exists($cursor) -and -not [IO.Directory]::Exists($cursor)) { return $false }
            if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
        }
        return $true
    } catch { return $false }
}
function Get-OrchToolsHealthCachePath {
    param([string] $RepositoryRoot)
    return (Join-Path (Join-Path (Join-Path (Join-Path $RepositoryRoot 'artifacts') 'orch') 'usage') 'tools-health.json')
}
function ConvertTo-OrchToolsHealthUtc {
    param($Value)
    if ($null -eq $Value) { return $null }
    if ($Value -is [DateTimeOffset]) { return $Value.ToUniversalTime() }
    if ($Value -is [DateTime]) {
        $date = [DateTime]$Value
        if ($date.Kind -eq [DateTimeKind]::Unspecified) { $date = [DateTime]::SpecifyKind($date, [DateTimeKind]::Utc) }
        return ([DateTimeOffset]$date).ToUniversalTime()
    }
    $text = [string]$Value
    if ([string]::IsNullOrWhiteSpace($text)) { return $null }
    $parsed = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse($text, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$parsed)) { return $null }
    return $parsed.ToUniversalTime()
}
function Test-OrchToolsHealthTcp {
    param([int] $Port, [int] $TimeoutMs = 1000)
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $connect = $client.BeginConnect('127.0.0.1', $Port, $null, $null)
        if (-not $connect.AsyncWaitHandle.WaitOne($TimeoutMs, $false)) { return $false }
        $client.EndConnect($connect)
        return $true
    } catch { return $false }
    finally { try { $client.Close() } catch { } }
}
function Get-OrchToolsHealthGatewayCount {
    try {
        $count = 0
        foreach ($process in @(Get-CimInstance -ClassName Win32_Process -Filter "Name = 'node.exe'" -ErrorAction Stop)) {
            $line = [string]$process.CommandLine
            if ($line.IndexOf('\scripts\orch\tools\server.mjs', [StringComparison]::OrdinalIgnoreCase) -ge 0) { $count++ }
        }
        return $count
    } catch { return 0 }
}
function Read-OrchToolsHealthMcpConfig {
    param([string] $RepositoryRoot)
    $configPath = Join-Path (Join-Path $RepositoryRoot '.vscode') 'mcp.json'
    if (-not [IO.File]::Exists($configPath)) { return [pscustomobject]@{ servers=@(); notice='Project MCP configuration was not found.' } }
    if (-not (Test-OrchUsageToolsSafePath -Root $RepositoryRoot -Path $configPath)) { return [pscustomobject]@{ servers=@(); notice='Project MCP configuration is unavailable or unsafe.' } }
    try {
        $file = [IO.File]::Open($configPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        try {
            if ($file.Length -gt 131072) { return [pscustomobject]@{ servers=@(); notice='Project MCP configuration exceeds the read limit.' } }
            $reader = New-Object IO.StreamReader($file, [Text.Encoding]::UTF8, $true)
            try { $config = ConvertFrom-Json -InputObject $reader.ReadToEnd() -ErrorAction Stop } finally { $reader.Dispose() }
        } finally { $file.Dispose() }
        $serverMap = $config.servers
        if ($null -eq $serverMap) { $serverMap = $config.mcpServers }
        if ($null -eq $serverMap) { return [pscustomobject]@{ servers=@(); notice='Project MCP configuration has no server map.' } }
        $servers = @()
        foreach ($property in @($serverMap.PSObject.Properties)) {
            $name = [string]$property.Name
            if ($name -notmatch '^[a-zA-Z0-9_.-]{1,64}$') { continue }
            $servers += [pscustomobject]@{ name=$name; spec=$property.Value }
        }
        return [pscustomobject]@{ servers=@($servers | Sort-Object name); notice='' }
    } catch { return [pscustomobject]@{ servers=@(); notice='Project MCP configuration could not be read or parsed.' } }
}
function Get-OrchToolsHealthMcpLabel {
    param([string] $Name)
    if ($Name -eq 'ai-game-developer') { return 'IvanMurzak Unity' }
    if ($Name -eq 'blender') { return 'Blender MCP' }
    if ($Name -eq 'sigmap') { return 'SigMap' }
    return $Name
}
function Get-OrchToolsHealthSigmapSuffix {
    param([string] $RepositoryRoot)
    try {
        $path = Join-Path (Join-Path $RepositoryRoot '.sigmap') 'context.md'
        if (-not [IO.File]::Exists($path)) { return (' ' + [char]0x00B7 + ' no index') }
        $hours = ([DateTime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($path)).TotalHours
        if ($hours -lt 0) { $hours = 0 }
        return (' ' + [char]0x00B7 + ' index ' + $hours.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + ' h old')
    } catch { return (' ' + [char]0x00B7 + ' no index') }
}
function Get-OrchToolsHealthStdioCheck {
    param($Spec)
    $rooted = @()
    foreach ($arg in @($Spec.args)) {
        if ([string]::IsNullOrWhiteSpace([string]$arg)) { continue }
        if ([IO.Path]::IsPathRooted([string]$arg)) { $rooted += [string]$arg }
    }
    if ($rooted.Count -eq 0) { return @{ state='unknown'; detail='stdio; starts with its client' } }
    foreach ($path in $rooted) { if (-not [IO.File]::Exists($path)) { return @{ state='down'; detail='launch target missing' } } }
    return @{ state='up'; detail='installed; starts with its client' }
}
function Get-OrchToolsHealthUrlCheck {
    param([string] $Url)
    $uri = $null
    $loopback = $false
    if ([Uri]::TryCreate($Url, [UriKind]::Absolute, [ref]$uri)) {
        $hostName = $uri.Host.Trim([char[]]@('[', ']')).ToLowerInvariant()
        $loopback = ($hostName -eq 'localhost' -or $hostName -eq '127.0.0.1' -or $hostName -eq '::1')
    }
    if (-not $loopback) { return @{ state='unknown'; detail='remote endpoint not probed' } }
    if (Test-OrchToolsHealthTcp -Port $uri.Port -TimeoutMs 1000) { return @{ state='up'; detail='port answering' } }
    return @{ state='down'; detail='port not answering' }
}
function Get-OrchToolsHealthMcpCheck {
    param($Context)
    $name = [string]$Context.name; $spec = $Context.spec
    $result = @{ state='unknown'; detail='stdio; starts with its client' }
    if ($name -eq 'blender') {
        if (Test-OrchToolsHealthTcp -Port 9876 -TimeoutMs 1000) { $result = @{ state='up'; detail='addon socket answering' } }
        else { $result = @{ state='down'; detail='Blender GUI with the MCP addon is not running' } }
    } elseif ($null -ne $spec -and -not [string]::IsNullOrWhiteSpace([string]$spec.url)) { $result = Get-OrchToolsHealthUrlCheck -Url ([string]$spec.url) }
    elseif ($null -ne $spec -and -not [string]::IsNullOrWhiteSpace([string]$spec.command)) { $result = Get-OrchToolsHealthStdioCheck -Spec $spec }
    if ($name -eq 'sigmap') { $result = @{ state=$result.state; detail=([string]$result.detail + (Get-OrchToolsHealthSigmapSuffix -RepositoryRoot ([string]$Context.root))) } }
    return $result
}
function Test-OrchToolsHealthGatewayRegistered {
    param([string] $RepositoryRoot)
    $path = Join-Path (Join-Path $RepositoryRoot '.codex') 'config.toml'
    if (-not [IO.File]::Exists($path)) { return $false }
    $text = ''; $stream = $null
    try {
        $stream = New-Object IO.FileStream($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        if ($stream.Length -gt 262144) { return $false }
        $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8, $true)
        try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
    } catch { return $false } finally { if ($null -ne $stream) { $stream.Dispose() } }
    foreach ($line in ($text -split "`r?`n")) { if ($line -match '^\s*\[mcp_servers\.orch-tools\]') { return $true } }
    return $false
}
function Get-OrchToolsHealthGatewayCheck {
    param([string] $RepositoryRoot)
    if (-not (Test-OrchToolsHealthGatewayRegistered -RepositoryRoot $RepositoryRoot)) { return @{ state='unknown'; detail='not registered with a client' } }
    $count = [int](Get-OrchToolsHealthGatewayCount)
    if ($count -lt 1) { return @{ state='down'; detail='registered for Codex; not running' } }
    return @{ state='up'; detail=([string]$count + ' gateway process(es) running') }
}
function Get-OrchToolsHealthPreviousRow {
    param($Rows, [string] $Id)
    foreach ($row in @($Rows)) { if ($null -ne $row -and [string]$row.id -ceq $Id) { return $row } }
    return $null
}
function New-OrchToolsHealthRow {
    param([string] $Id, [string] $Label, [string] $Kind, [scriptblock] $Check, $CheckArg, $Previous, [string] $NowUtc)
    $probe = $null; $failed = $false
    try { $probe = & $Check $CheckArg } catch { $failed = $true }
    if ($failed -or $null -eq $probe) {
        if ($null -ne $Previous) { return [pscustomobject]@{ id=$Id; label=$Label; kind=$Kind; state=[string]$Previous.state; detail=[string]$Previous.detail; checkedUtc=[string]$Previous.checkedUtc; lastUpUtc=[string]$Previous.lastUpUtc; stale=$true } }
        return [pscustomobject]@{ id=$Id; label=$Label; kind=$Kind; state='unknown'; detail='check failed'; checkedUtc=$NowUtc; lastUpUtc=''; stale=$false }
    }
    $state = [string]$probe.state
    if ($state -ne 'up' -and $state -ne 'down' -and $state -ne 'unknown') { $state = 'unknown' }
    $lastUp = ''
    if ($null -ne $Previous) { $lastUp = [string]$Previous.lastUpUtc }
    if ($state -eq 'up') { $lastUp = $NowUtc }
    return [pscustomobject]@{ id=$Id; label=$Label; kind=$Kind; state=$state; detail=[string]$probe.detail; checkedUtc=$NowUtc; lastUpUtc=$lastUp; stale=$false }
}
function Enter-OrchToolsHealthLock {
    param([string] $Path)
    try { return (New-Object IO.FileStream($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)) }
    catch [IO.IOException] {
        $age = 999999.0
        try { $age = ([DateTime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($Path)).TotalSeconds } catch { }
        if ($age -lt 60) { return $null }
        try { [IO.File]::Delete($Path) } catch { return $null }
        try { return (New-Object IO.FileStream($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)) } catch { return $null }
    }
}
function Write-OrchToolsHealthCache {
    param([string] $RepositoryRoot, $Cache)
    $path = Get-OrchToolsHealthCachePath -RepositoryRoot $RepositoryRoot
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $temp = Join-Path $dir ('.tools-health-' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        $json = ConvertTo-Json -InputObject $Cache -Depth 5 -Compress
        [IO.File]::WriteAllText($temp, $json, (New-Object Text.UTF8Encoding($false)))
        if ([IO.File]::Exists($path)) { [IO.File]::Replace($temp, $path, [NullString]::Value) } else { [IO.File]::Move($temp, $path) }
    } catch {
        try { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } } catch { }
        throw
    }
}
function Read-OrchToolsHealth {
    param([string] $RepositoryRoot)
    try {
        if ([string]::IsNullOrWhiteSpace($RepositoryRoot)) { return $null }
        $path = Get-OrchToolsHealthCachePath -RepositoryRoot ([IO.Path]::GetFullPath($RepositoryRoot))
        if (-not [IO.File]::Exists($path)) { return $null }
        $stream = New-Object IO.FileStream($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        try {
            if ($stream.Length -gt 65536) { return $null }
            $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8, $true)
            try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
        $raw = ConvertFrom-Json -InputObject $text -ErrorAction Stop
        if ($null -eq $raw -or $null -eq $raw.PSObject.Properties['rows'] -or $null -eq $raw.PSObject.Properties['checkedUtc']) { return $null }
        if ($null -eq (ConvertTo-OrchToolsHealthUtc $raw.checkedUtc)) { return $null }
        return [pscustomobject]@{ checkedUtc=$raw.checkedUtc; rows=@($raw.rows) }
    } catch { return $null }
}
function Update-OrchToolsHealth {
    [CmdletBinding()]
    param(
        [string] $RepositoryRoot = (Join-Path $PSScriptRoot '..\..'),
        [int] $TtlSeconds = 300,
        [switch] $Force
    )
    $root = [IO.Path]::GetFullPath($RepositoryRoot)
    $existing = Read-OrchToolsHealth -RepositoryRoot $root
    if (-not $Force -and $null -ne $existing) {
        $checked = ConvertTo-OrchToolsHealthUtc $existing.checkedUtc
        if ($null -ne $checked -and ([DateTimeOffset]::UtcNow - $checked).TotalSeconds -lt $TtlSeconds) { return $existing }
    }
    $cacheDir = [IO.Path]::GetDirectoryName((Get-OrchToolsHealthCachePath -RepositoryRoot $root))
    if (-not [IO.Directory]::Exists($cacheDir)) { $null = [IO.Directory]::CreateDirectory($cacheDir) }
    $lockPath = Join-Path $cacheDir 'tools-health.lock'
    $lock = $null
    try {
        $lock = Enter-OrchToolsHealthLock -Path $lockPath
        if ($null -eq $lock) { return (Read-OrchToolsHealth -RepositoryRoot $root) }
        $nowUtc = [DateTime]::UtcNow.ToString('o', [Globalization.CultureInfo]::InvariantCulture)
        $previousRows = @(); if ($null -ne $existing) { $previousRows = @($existing.rows) }
        $unityCheck = {
            param($Arg)
            $found = $false
            if (-not [string]::IsNullOrWhiteSpace([string]$env:LOCALAPPDATA)) {
                if ([IO.File]::Exists((Join-Path $env:LOCALAPPDATA 'Unity\bin\unity.exe'))) { $found = $true }
            }
            if (-not $found -and -not [string]::IsNullOrWhiteSpace([string]$env:PATH)) {
                foreach ($entry in ([string]$env:PATH).Split(';')) {
                    if ([string]::IsNullOrWhiteSpace($entry)) { continue }
                    try { if ([IO.File]::Exists((Join-Path $entry 'unity.exe'))) { $found = $true; break } } catch { }
                }
            }
            if ($found) { return @{ state='up'; detail='unity.exe found' } }
            return @{ state='down'; detail='unity.exe not found' }
        }
        $blenderCheck = {
            param($Arg)
            if ([IO.File]::Exists('C:\Program Files\Blender Foundation\Blender 5.1\blender.exe')) { return @{ state='up'; detail='Blender 5.1 found' } }
            return @{ state='down'; detail='Blender 5.1 not found' }
        }
        $rows = @()
        $rows += New-OrchToolsHealthRow -Id 'unity-cli' -Label 'Unity CLI' -Kind 'cli' -Check $unityCheck -CheckArg $null -Previous (Get-OrchToolsHealthPreviousRow $previousRows 'unity-cli') -NowUtc $nowUtc
        $rows += New-OrchToolsHealthRow -Id 'blender-cli' -Label 'Blender CLI' -Kind 'cli' -Check $blenderCheck -CheckArg $null -Previous (Get-OrchToolsHealthPreviousRow $previousRows 'blender-cli') -NowUtc $nowUtc
        $config = Read-OrchToolsHealthMcpConfig -RepositoryRoot $root
        foreach ($server in @($config.servers)) {
            $id = 'mcp:' + [string]$server.name
            $context = [pscustomobject]@{ name=[string]$server.name; spec=$server.spec; root=$root }
            $rows += New-OrchToolsHealthRow -Id $id -Label (Get-OrchToolsHealthMcpLabel -Name ([string]$server.name)) -Kind 'mcp' -Check { param($ctx) Get-OrchToolsHealthMcpCheck -Context $ctx } -CheckArg $context -Previous (Get-OrchToolsHealthPreviousRow $previousRows $id) -NowUtc $nowUtc
        }
        $rows += New-OrchToolsHealthRow -Id 'gateway' -Label 'Dynamic tool gateway' -Kind 'gateway' -Check { param($r) Get-OrchToolsHealthGatewayCheck -RepositoryRoot ([string]$r) } -CheckArg $root -Previous (Get-OrchToolsHealthPreviousRow $previousRows 'gateway') -NowUtc $nowUtc
        $cache = [pscustomobject]@{ checkedUtc=$nowUtc; rows=@($rows) }
        Write-OrchToolsHealthCache -RepositoryRoot $root -Cache $cache
        return $cache
    } finally {
        if ($null -ne $lock) {
            $lock.Dispose()
            try { [IO.File]::Delete($lockPath) } catch { }
        }
    }
}
