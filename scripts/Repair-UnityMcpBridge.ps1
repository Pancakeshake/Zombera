<#
.SYNOPSIS
    Repairs the DSH -> Unity (ai-game-developer) MCP bridge after a server restart.

.DESCRIPTION
    The Unity plugin hosts "gamedev-mcp-server", which restarts whenever the Editor
    or the plugin restarts. Each restart invalidates the streamable-http session id
    that DSH cached at connect time. The server answers that stale session with
    HTTP 200 + JSON-RPC -32001 instead of the spec's 404, so @modelcontextprotocol/sdk
    never treats it as session expiry and never reconnects: every mcp__unity__* tool
    then fails with "Session not found" until the client is re-initialized.

    DSH hot-reloads its profile patch layer on long-lived surfaces, and the MCP client
    HMR-swaps by disposing and recreating the plugin instance (which performs a fresh
    initialize). So rewriting the patch file with a changed "session-stamp" comment is
    enough to force a new session.

    This script detects that the server instance is newer than the last known good
    stamp and re-stamps the patch file. It is a no-op when nothing changed.

.PARAMETER Force
    Re-stamp unconditionally. Use when mcp__unity__* tools fail but -Status reports
    the server as reachable (i.e. a stale session with no server restart detected).

.PARAMETER Status
    Report only; never writes. Exits 0 when the bridge endpoint answers, 1 when not.

.PARAMETER PatchPath
    The DSH profile patch that declares the unity MCP client.

.PARAMETER WaitSeconds
    Wait up to this long for the server to answer before repairing, for use right
    after a Unity restart.

.EXAMPLE
    pwsh -File scripts\Repair-UnityMcpBridge.ps1 -Status

.EXAMPLE
    pwsh -File scripts\Repair-UnityMcpBridge.ps1
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [switch]$Status,
    [string]$PatchPath = (Join-Path $env:USERPROFILE '.dsh\profiles\web\cordis.patch.yml'),
    [int]$WaitSeconds = 0
)

$ErrorActionPreference = 'Stop'
$serverName = 'gamedev-mcp-server'
$statePath = Join-Path (Split-Path -Parent $PatchPath) '.unity-mcp-bridge.state.json'
$stampPattern = '^#\s*session-stamp:'

function Get-BridgeServer {
    Get-Process -Name $serverName -ErrorAction SilentlyContinue |
        Sort-Object StartTime |
        Select-Object -First 1
}

function Get-BridgeUrl([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }

    $match = Select-String -LiteralPath $Path -Pattern '^\s*url:\s*(\S+)' | Select-Object -First 1
    if (-not $match) { return $null }

    return $match.Matches[0].Groups[1].Value.Trim()
}

function Test-BridgeEndpoint([string]$Url) {
    if (-not $Url) { return $false }

    $headers = @{
        'Accept'       = 'application/json, text/event-stream'
        'Content-Type' = 'application/json'
    }
    $initBody = '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"repair-unity-mcp-bridge","version":"1"}}}'

    try {
        $response = Invoke-WebRequest -Uri $Url -Method Post -Headers $headers -Body $initBody -UseBasicParsing -TimeoutSec 8
        return $response.StatusCode -eq 200
    }
    catch {
        return $false
    }
}

function Wait-BridgeEndpoint([string]$Url, [int]$Seconds) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (Test-BridgeEndpoint $Url) { return $true }
        Start-Sleep -Seconds 2
    }

    return (Test-BridgeEndpoint $Url)
}

function Update-BridgeStamp([string]$Path) {
    $kept = [System.IO.File]::ReadAllLines($Path) | Where-Object { $_ -notmatch $stampPattern }
    $stamp = (Get-Date).ToString('o')
    $written = @($kept) + @("# session-stamp: $stamp")
    [System.IO.File]::WriteAllLines($Path, $written, (New-Object System.Text.UTF8Encoding($false)))

    return $stamp
}

function Read-BridgeState {
    if (-not (Test-Path -LiteralPath $statePath)) { return $null }

    try { return Get-Content -LiteralPath $statePath -Raw | ConvertFrom-Json }
    catch { return $null }
}

function Write-BridgeState([object]$Server, [string]$Url, [string]$Stamp) {
    $serverPid = $null
    $start = $null
    if ($Server) {
        $serverPid = $Server.Id
        $start = $Server.StartTime.ToString('o')
    }

    $state = [ordered]@{
        serverName      = $serverName
        lastServerPid   = $serverPid
        lastServerStart = $start
        lastUrl         = $Url
        lastStamp       = $Stamp
        lastStampLocal  = (Get-Date).ToString('s')
    }
    $json = $state | ConvertTo-Json
    [System.IO.File]::WriteAllText($statePath, $json, (New-Object System.Text.UTF8Encoding($false)))
}

if (-not (Test-Path -LiteralPath $PatchPath)) {
    Write-Error "Patch file not found: $PatchPath"
    exit 2
}

$url = Get-BridgeUrl $PatchPath
$server = Get-BridgeServer
$state = Read-BridgeState
$reachable = Test-BridgeEndpoint $url

if ($WaitSeconds -gt 0 -and -not $reachable) {
    Write-Host "Waiting up to ${WaitSeconds}s for $url ..."
    $reachable = Wait-BridgeEndpoint $url $WaitSeconds
    $server = Get-BridgeServer
}

Write-Host "Endpoint      : $url"
Write-Host "Reachable     : $reachable"
Write-Host "Server PID    : $(if ($server) { $server.Id } else { '<not running>' })"
Write-Host "Server started: $(if ($server) { $server.StartTime.ToString('s') } else { '-' })"
Write-Host "Last stamp    : $(if ($state) { $state.lastStampLocal } else { '<never>' })"

if ($Status) {
    if ($reachable) {
        Write-Host ''
        Write-Host 'Bridge endpoint is healthy. If mcp__unity__* tools still fail, the session is' -ForegroundColor Yellow
        Write-Host 'stale without a server restart - re-run this script with -Force.' -ForegroundColor Yellow
        exit 0
    }

    Write-Host ''
    Write-Host 'Bridge endpoint is NOT reachable. Start Unity (or the AI Game Developer plugin' -ForegroundColor Red
    Write-Host 'window) so the server can host the project endpoint.' -ForegroundColor Red
    exit 1
}

if (-not $reachable) {
    Write-Error "Bridge endpoint $url is not reachable; not re-stamping. Start Unity and retry."
    exit 1
}

$serverChanged = $state -and (
    $state.lastServerPid -ne $(if ($server) { $server.Id } else { $null }) -or
    $state.lastServerStart -ne $(if ($server) { $server.StartTime.ToString('o') } else { $null })
)
$neverStamped = -not $state

if (-not $Force -and -not $serverChanged -and -not $neverStamped) {
    Write-Host ''
    Write-Host 'No server restart detected since the last stamp - nothing to do.'
    Write-Host 'If tools still fail, re-run with -Force to re-initialize DSH anyway.'
    exit 0
}

$reason = if ($Force) { 'forced' } elseif ($neverStamped) { 'first run' } else { 'server restarted' }
$stamp = Update-BridgeStamp $PatchPath
Write-BridgeState $server $url $stamp

Write-Host ''
Write-Host "Re-stamped DSH profile patch ($reason)." -ForegroundColor Green
Write-Host "Stamp: $stamp"
Write-Host 'DSH hot-reloads this file, disposes the old MCP client and initializes a fresh'
Write-Host 'session. Verify with any mcp__unity__* tool (e.g. editor-application-get-state).'
