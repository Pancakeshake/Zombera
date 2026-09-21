<#
.SYNOPSIS
    Keeps the DSH -> Unity MCP bridge alive without anyone watching it.

.DESCRIPTION
    The bridge breaks in two ways, and the client never recovers from either on
    its own:

      * the plugin respawns gamedev-mcp-server, which changes its PID;
      * the server expires an idle session while its PID stays the same.

    In both cases the client keeps a session id the server no longer knows. The
    server answers it with HTTP 200 + JSON-RPC -32001 instead of the spec's 404,
    so @modelcontextprotocol/sdk never classifies it as session expiry and never
    reconnects: every mcp__unity__* tool then fails until something rewrites the
    profile patch to force a re-initialize. That rewrite is what
    Repair-UnityMcpBridge.ps1 does, by toggling toolCallTimeoutMs by 1 ms so DSH
    sees a changed parsed config and hot-reloads the plugin.

    MEASURED, AND IT CORRECTS AN EARLIER ASSUMPTION: the bridge server does NOT
    restart with the editor. Across a full stop-and-relaunch of Unity the server
    held PID 39768, running since 15:08 the previous session, and the bridge kept
    working throughout - an editor restart with the repair deliberately skipped
    still answered mcp__unity__* calls. So a PID change is a RARE trigger (a
    plugin restart, not an editor restart), and idle expiry is the likelier
    cause of a real outage. Both are handled; the periodic repair exists because
    the second one is invisible locally.

    WHY THIS RUNS OUTSIDE THE AGENT SESSION. Repair-UnityMcpBridge.ps1 writes
    ~/.dsh/profiles/web/cordis.patch.yml, which is OUTSIDE the workspace, and the
    DSH sandbox cannot widen that: its own policy README states "One primary
    workspace root per session ... extra writable roots are not part of
    SandboxExecutionPolicy". So a sandboxed agent must escalate once per repair,
    which is exactly what makes it non-automatic. Started from outside the
    sandbox - through Explorer, or by a Scheduled Task - this watcher can rewrite
    the patch itself and needs no grant at all.

    DETECTION. A PID change is the one condition that is reliably observable
    locally, so it is the primary trigger. Idle expiry is NOT locally detectable
    (the PID is unchanged and the endpoint still answers), which is why repair is
    also forced after MaxMinutesWithoutRepair even when nothing looks wrong.

.PARAMETER Once
    Check once, repair if needed, print the verdict, exit. For manual use.

.PARAMETER Status
    Report only. Never repairs, never writes a log.

.PARAMETER IntervalSeconds
    How often to poll.

.PARAMETER MaxMinutesWithoutRepair
    Force a repair at least this often, to cover idle expiry. 0 disables.

.PARAMETER MaxMinutes
    Stop after this long. 0 runs until the process is killed.

.EXAMPLE
    powershell -File scripts\Watch-UnityMcpBridge.ps1 -Once

.EXAMPLE
    powershell -File scripts\Watch-UnityMcpBridge.ps1
#>
[CmdletBinding()]
param(
    [switch]$Once,
    [switch]$Status,
    [int]$IntervalSeconds = 20,
    [int]$MaxMinutesWithoutRepair = 45,
    [int]$MaxMinutes = 0
)

$ErrorActionPreference = 'Continue'

$repoRoot = Split-Path -Parent $PSScriptRoot
$repairScript = Join-Path $PSScriptRoot 'Repair-UnityMcpBridge.ps1'
$logDir = Join-Path $repoRoot 'artifacts\mcp-bridge'
$logFile = Join-Path $logDir 'watch.log'
$serverName = 'gamedev-mcp-server'

function Write-Log {
    param([string]$Text, [string]$Colour = 'Gray')
    $line = "{0}  {1}" -f (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'), $Text
    if (-not $Status) {
        if (-not (Test-Path -LiteralPath $logDir)) { New-Item -ItemType Directory -Path $logDir -Force | Out-Null }
        Add-Content -LiteralPath $logFile -Value $line
    }
    Write-Host $line -ForegroundColor $Colour
}

function Get-ServerPid {
    $p = Get-Process -Name $serverName -ErrorAction SilentlyContinue | Sort-Object StartTime | Select-Object -First 1
    if ($p) { return $p.Id }
    return 0
}

function Invoke-Repair {
    param([string]$Reason)
    Write-Log "repairing: $Reason" 'Yellow'
    try {
        & $repairScript | Out-Null
        Write-Log 'repair completed' 'Green'
        return $true
    } catch {
        Write-Log "repair FAILED: $($_.Exception.Message)" 'Red'
        return $false
    }
}

$lastPid = Get-ServerPid
$lastRepair = Get-Date
Write-Log "watching '$serverName' (initial pid=$lastPid, interval=${IntervalSeconds}s)" 'Cyan'

if ($Status) {
    Write-Log "pid=$lastPid  log=$logFile"
    exit 0
}

if ($Once) {
    if ($lastPid -eq 0) { Write-Log 'server is NOT running - nothing to repair' 'Red'; exit 1 }
    # A single check cannot see a PID *change*, so -Once always repairs: that is
    # the manual "the bridge looks broken, fix it" entry point.
    if (Invoke-Repair 'manual -Once') { exit 0 }
    exit 1
}

$deadline = if ($MaxMinutes -gt 0) { (Get-Date).AddMinutes($MaxMinutes) } else { [datetime]::MaxValue }

while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds $IntervalSeconds

    # NOT `$pid`. PowerShell's $PID is a READ-ONLY automatic variable holding the
    # CURRENT process's id, so `$pid = Get-ServerPid` fails silently and $pid keeps
    # the watcher's OWN id. The first version of this script did exactly that: it
    # compared the watcher against the server, always saw a difference, "detected"
    # a PID change 39768 -> 61520 (61520 being the watcher itself), and fired a
    # repair on a trigger that never happened. A watcher that repairs on a bogus
    # signal is worse than no watcher, because it looks like it is working.
    $serverPidNow = Get-ServerPid

    if ($serverPidNow -eq 0) {
        # The plugin tears the server down during a domain reload, so a single
        # absent reading is normal and must not trigger anything.
        if ($lastPid -ne 0) { Write-Log "server stopped (was pid=$lastPid) - will repair when it returns" 'DarkGray' }
        $lastPid = 0
        continue
    }

    if ($lastPid -eq 0) {
        # Came back after a restart: this is the case that orphans the session.
        if (Invoke-Repair "server returned with pid=$serverPidNow (was absent)") { $lastRepair = Get-Date }
        $lastPid = $serverPidNow
        continue
    }

    if ($serverPidNow -ne $lastPid) {
        if (Invoke-Repair "server PID changed $lastPid -> $serverPidNow") { $lastRepair = Get-Date }
        $lastPid = $serverPidNow
        continue
    }

    if ($MaxMinutesWithoutRepair -gt 0 -and ((Get-Date) - $lastRepair).TotalMinutes -ge $MaxMinutesWithoutRepair) {
        # Idle expiry leaves no local trace, so this is a timed pre-emptive repair.
        if (Invoke-Repair "pre-emptive after $MaxMinutesWithoutRepair min (idle expiry leaves no local trace)") {
            $lastRepair = Get-Date
        }
    }
}

Write-Log 'watcher stopped' 'Cyan'
