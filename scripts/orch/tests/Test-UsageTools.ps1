# Test-UsageTools.ps1 - cached tool state, bound probes and escaped HTML.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$lab = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$base = Join-Path $lab 'test-state'
$root = Join-Path $base ('usage-tools-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path (Join-Path $root '.vscode') -Force
. (Join-Path $lab 'scripts\orch\OrchUsageTools.ps1')
$dot = [string][char]0x00B7
$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail='') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name $Detail" }
}
function Write-Config([string] $Text) {
    [IO.File]::WriteAllText((Join-Path $root '.vscode\mcp.json'), $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Codex([string] $Text) {
    $dir = Join-Path $root '.codex'
    if (-not [IO.Directory]::Exists($dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
    [IO.File]::WriteAllText((Join-Path $dir 'config.toml'), $Text, (New-Object Text.UTF8Encoding($false)))
}
$cachePath = Join-Path $root 'artifacts\orch\usage\tools-health.json'
function Get-CacheRow([string] $Id) {
    $cache = Read-OrchToolsHealth -RepositoryRoot $root
    if ($null -eq $cache) { return $null }
    foreach ($row in @($cache.rows)) { if ([string]$row.id -ceq $Id) { return $row } }
    return $null
}
$script:tcpPorts = @{}
$script:tcpPortsSeen = @()
$script:gatewayCount = 0
$script:probeCalls = 0
function Test-OrchToolsHealthTcp {
    param([int] $Port, [int] $TimeoutMs = 1000)
    $script:probeCalls++
    $script:tcpPortsSeen += [int]$Port
    $value = $false
    if ($script:tcpPorts.ContainsKey([int]$Port)) { $value = $script:tcpPorts[[int]$Port] }
    if ('throw' -eq $value) { throw 'fake tcp probe failure' }
    return [bool]$value
}
function Get-OrchToolsHealthGatewayCount {
    $script:probeCalls++
    return [int]$script:gatewayCount
}

# 1. No cache yet: the card must say so and rendering must never probe.
if ([IO.File]::Exists($cachePath)) { [IO.File]::Delete($cachePath) }
Write-Config '{"servers":{"ai-game-developer":{"command":"private.exe","args":["sk-secret"],"env":{"TOKEN":"private-token"}},"blender":{"url":"https://private.invalid"},"sigmap":{}}}'
$calls = $script:probeCalls
$data = Get-OrchUsageToolsMetadata -RepositoryRoot $root
$html = Get-OrchUsageToolsHtml -RepositoryRoot $root
$noCacheOk = ([string]$data.gatewayStatus -eq 'Not checked yet')
foreach ($server in @($data.mcpServers)) { if ([string]$server.availability -ne 'Not checked yet') { $noCacheOk = $false } }
Check 'no cache: MCP rows and gateway render Not checked yet' ($noCacheOk -and $data.mcpServers.Count -eq 3) ''
Check 'no cache: notice says No check has run yet' ($data.notice.Contains('No check has run yet')) $data.notice
Check 'no cache: rendering made no probe calls' ($script:probeCalls -eq $calls) "calls=$($script:probeCalls)"
Check 'lists configured MCP names with honest not-checked availability' ($data.ok -and $data.mcpServers.Count -eq 3 -and $data.mcpServers[0].availability -eq 'Not checked yet') ''
Check 'friendly configured server labels exist' (@($data.mcpServers | Where-Object { $_.label -eq 'IvanMurzak Unity' -or $_.label -eq 'Blender MCP' -or $_.label -eq 'SigMap' }).Count -eq 3) ''
Check 'secret config values and endpoints never render' (-not $html.Contains('sk-secret') -and -not $html.Contains('private-token') -and -not $html.Contains('private.invalid') -and -not $html.Contains('private.exe')) ''
Check 'CLI-first guidance and unchecked gateway state are explicit' ($html.Contains('Use CLI tools first') -and $html.Contains('Not checked yet') -and $html.Contains('measured quality gain')) ''
Check 'MCP configuration is described as background-checked, not connected' ($html.Contains('Checked in the background every 5 minutes') -and $html.Contains('checked as installed, not connected')) ''
Write-Config '{not json'
$bad = Get-OrchUsageToolsMetadata -RepositoryRoot $root
Check 'malformed config fails quietly with no servers' ($bad.ok -and $bad.mcpServers.Count -eq 0 -and $bad.notice.Contains('could not be read or parsed')) $bad.notice
Write-Config (' ' * 131073)
$big = Get-OrchUsageToolsMetadata -RepositoryRoot $root
Check 'oversized config is refused' ($big.ok -and $big.mcpServers.Count -eq 0 -and $big.notice.Contains('exceeds the read limit')) $big.notice
$null = Remove-Item -LiteralPath (Join-Path $root '.vscode\mcp.json') -Force
$missing = Get-OrchUsageToolsMetadata -RepositoryRoot $root
Check 'missing config reports no configured servers' ($missing.ok -and $missing.mcpServers.Count -eq 0 -and $missing.notice.Contains('not found')) $missing.notice
$empty = Join-Path $base ('usage-tools-empty-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $empty -Force
$emptyData = Get-OrchUsageToolsMetadata -RepositoryRoot $empty
Check 'repository root remains valid without a project MCP file' ($emptyData.ok -and $emptyData.mcpServers.Count -eq 0 -and $emptyData.notice.Contains('not found')) $emptyData.notice
$link = Join-Path $base ('usage-tools-link-' + [guid]::NewGuid().ToString('N'))
$null = cmd.exe /c ('mklink /J "' + $link + '" "' + $root + '"') 2>&1
if ($LASTEXITCODE -eq 0) {
    $linked = Get-OrchUsageToolsMetadata -RepositoryRoot $link
    Check 'reparse repository root is refused' (-not $linked.ok -and $linked.notice.Contains('unsafe')) $linked.notice
} else { Write-Host '  skip  reparse repository root (junction unavailable)' }

# 2. A real check run fills the cache and the card renders up/down.
$sigmapPath = Join-Path $root 'sigmap-gen.js'
[IO.File]::WriteAllText($sigmapPath, 'x', (New-Object Text.UTF8Encoding($false)))
$config = [ordered]@{ servers = [ordered]@{
    'ai-game-developer' = [ordered]@{ url='http://localhost:24566/p/x' }
    'blender' = [ordered]@{ command='cmd'; args=@('/c','uvx','blender-mcp') }
    'sigmap' = [ordered]@{ command='node'; args=@($sigmapPath,'--mcp') }
} }
Write-Config (ConvertTo-Json -InputObject $config -Depth 8)
Write-Codex "[mcp_servers.orch-tools]`ncommand = 'node'`nargs = ['server.mjs']`n"
$script:tcpPorts = @{ 24566 = $true; 9876 = $false }
$script:tcpPortsSeen = @()
$script:gatewayCount = 2
$null = Update-OrchToolsHealth -RepositoryRoot $root -Force
$data2 = Get-OrchUsageToolsMetadata -RepositoryRoot $root
$ivan = @($data2.mcpServers | Where-Object { [string]$_.name -eq 'ai-game-developer' })[0]
$blenderRow = @($data2.mcpServers | Where-Object { [string]$_.name -eq 'blender' })[0]
$sigmapRow = @($data2.mcpServers | Where-Object { [string]$_.name -eq 'sigmap' })[0]
$html2 = Get-OrchUsageToolsHtml -RepositoryRoot $root
Check 'loopback MCP is up and blender is down from real checks' ([string]$ivan.state -eq 'up' -and [string]$blenderRow.state -eq 'down') "ivan=$($ivan.state) blender=$($blenderRow.state)"
Check 'a stdio MCP with an existing rooted launch target is up' ([string]$sigmapRow.state -eq 'up') "sigmap=$($sigmapRow.state) $($sigmapRow.detail)"
Check 'gateway is up with the observed process count' ([string]$data2.gatewayStatus -like 'Up*' -and [string]$data2.gatewayDetail -like '*2 gateway process*') "gateway=$($data2.gatewayStatus) detail=$($data2.gatewayDetail)"
$upHtml = [System.Net.WebUtility]::HtmlEncode('Up ' + $dot + ' checked')
$downHtml = [System.Net.WebUtility]::HtmlEncode('Down ' + $dot + ' checked')
Check 'rendered HTML shows checked up and down states' ($html2.Contains($upHtml) -and $html2.Contains($downHtml)) ''
Check 'rendered HTML carries state classes' ($html2.Contains('tools-state tools-up') -and $html2.Contains('tools-state tools-down')) ''

# 3. TTL: a second update without -Force performs no probes.
$calls = $script:probeCalls
$null = Update-OrchToolsHealth -RepositoryRoot $root
Check 'a second update inside the TTL performs no probes' ($script:probeCalls -eq $calls) "before=$calls after=$($script:probeCalls)"

# 4. A throwing probe keeps the previous up row as stale and keeps last-up.
$before = Get-CacheRow 'mcp:ai-game-developer'
$script:tcpPorts[24566] = 'throw'
$null = Update-OrchToolsHealth -RepositoryRoot $root -Force
$after = Get-CacheRow 'mcp:ai-game-developer'
$html4 = Get-OrchUsageToolsHtml -RepositoryRoot $root
Check 'a throwing probe keeps the previous row stale and last-up' ($null -ne $before -and [string]$after.state -eq 'up' -and [bool]$after.stale -and [string]$after.lastUpUtc -eq [string]$before.lastUpUtc) "state=$($after.state) stale=$($after.stale) lastUp=$($after.lastUpUtc)"
Check 'a stale row renders (stale)' ($html4.Contains('(stale)')) ''

# 5. A real down result is not stale.
$script:tcpPorts[24566] = $false
$null = Update-OrchToolsHealth -RepositoryRoot $root -Force
$down = Get-CacheRow 'mcp:ai-game-developer'
Check 'a real down result is reported down and not stale' ([string]$down.state -eq 'down' -and -not [bool]$down.stale) "state=$($down.state) stale=$($down.stale)"

# 6. Remote URLs are not probed and secrets never reach the HTML or cache.
$config6 = [ordered]@{ servers = [ordered]@{
    'ai-game-developer' = [ordered]@{ url='http://localhost:24566/p/x'; env=[ordered]@{ KEY='sk-secret' } }
    'private' = [ordered]@{ url='https://private.invalid/x'; env=[ordered]@{ TOKEN='private-token' } }
    'blender' = [ordered]@{ command='private.exe'; args=@('private.exe') }
    'sigmap' = [ordered]@{ command='node'; args=@($sigmapPath,'--mcp') }
} }
Write-Config (ConvertTo-Json -InputObject $config6 -Depth 8)
$script:tcpPorts = @{ 24566 = $true; 9876 = $false }
$script:tcpPortsSeen = @()
$null = Update-OrchToolsHealth -RepositoryRoot $root -Force
$data6 = Get-OrchUsageToolsMetadata -RepositoryRoot $root
$privateRow = @($data6.mcpServers | Where-Object { [string]$_.name -eq 'private' })[0]
$html6 = Get-OrchUsageToolsHtml -RepositoryRoot $root
$cacheText = [IO.File]::ReadAllText($cachePath, [Text.Encoding]::UTF8)
$privateProbed = ($script:tcpPortsSeen -contains 443)
Check 'a remote MCP URL is unknown and is never probed' ([string]$privateRow.state -eq 'unknown' -and [string]$privateRow.detail -eq 'remote endpoint not probed' -and -not $privateProbed) "state=$($privateRow.state) detail=$($privateRow.detail) probed=$privateProbed"
$leaks = @('private.invalid', 'sk-secret', 'private-token', 'private.exe')
$clean = $true
foreach ($secret in $leaks) { if ($html6.Contains($secret) -or $cacheText.Contains($secret)) { $clean = $false } }
Check 'secrets, commands and remote URLs never render or reach the cache' $clean ''

# 7. The whole cache older than fifteen minutes makes every row stale.
$raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($cachePath, [Text.Encoding]::UTF8)) -ErrorAction Stop
$raw.checkedUtc = [DateTime]::UtcNow.AddHours(-1).ToString('o', [Globalization.CultureInfo]::InvariantCulture)
[IO.File]::WriteAllText($cachePath, (ConvertTo-Json -InputObject $raw -Depth 6 -Compress), (New-Object Text.UTF8Encoding($false)))
$data7 = Get-OrchUsageToolsMetadata -RepositoryRoot $root
$allStale = ([string]$data7.gatewayStatus).Contains('(stale)')
foreach ($tool in @($data7.tools)) { if (-not ([string]$tool.availability).Contains('(stale)')) { $allStale = $false } }
foreach ($server in @($data7.mcpServers)) { if (-not ([string]$server.availability).Contains('(stale)')) { $allStale = $false } }
Check 'a cache older than fifteen minutes renders every row stale' $allStale "gateway=$($data7.gatewayStatus)"

# 8. A fresh lock blocks probes even when -Force is supplied.
$lockPath = Join-Path ([IO.Path]::GetDirectoryName($cachePath)) 'tools-health.lock'
[IO.File]::WriteAllText($lockPath, '', (New-Object Text.UTF8Encoding($false)))
$calls = $script:probeCalls
$null = Update-OrchToolsHealth -RepositoryRoot $root -Force
$held = ($script:probeCalls -eq $calls)
if ([IO.File]::Exists($lockPath)) { [IO.File]::Delete($lockPath) }
Check 'a fresh lock blocks probes even with -Force' $held "before=$calls after=$($script:probeCalls)"

# 9. Garbage in the cache is treated as no cache and never throws.
[IO.File]::WriteAllText($cachePath, 'not json at all', (New-Object Text.UTF8Encoding($false)))
$calls = $script:probeCalls
$garbageOk = $true
try {
    $data9 = Get-OrchUsageToolsMetadata -RepositoryRoot $root
    $html9 = Get-OrchUsageToolsHtml -RepositoryRoot $root
} catch { $garbageOk = $false; $data9 = $null }
$garbageRows = $true
if ($null -eq $data9) { $garbageRows = $false }
else {
    if ([string]$data9.gatewayStatus -ne 'Not checked yet') { $garbageRows = $false }
    foreach ($server in @($data9.mcpServers)) { if ([string]$server.availability -ne 'Not checked yet') { $garbageRows = $false } }
}
Check 'garbage cache renders Not checked yet without throwing' ($garbageOk -and $garbageRows -and $data9.notice.Contains('No check has run yet')) ''
Check 'garbage cache rendering made no probe calls' ($script:probeCalls -eq $calls) "calls=$($script:probeCalls)"

# 10. Rendering never probes.
$calls = $script:probeCalls
$null = Get-OrchUsageToolsMetadata -RepositoryRoot $root
$null = Get-OrchUsageToolsHtml -RepositoryRoot $root
Check 'rendering after every case never increases the probe count' ($script:probeCalls -eq $calls) "before=$calls after=$($script:probeCalls)"

Write-Host "Usage tools: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
