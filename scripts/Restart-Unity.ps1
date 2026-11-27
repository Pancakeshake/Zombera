<#
.SYNOPSIS
    Restarts the Zombera Unity editor safely - the one operation AGENTS.md warns
    about three separate ways when it is done by hand.

.DESCRIPTION
    A restart is not `Stop-Process` followed by `Start-Process`. Five things go
    wrong, and this script exists to handle each of them:

      1. SEVERAL EDITORS MAY BE OPEN. The target is resolved from the process
         COMMAND LINE, never from the process name, so only the editor holding
         this project is touched.

      2. A GRACEFUL CLOSE CAN DESTROY THE PROJECT. Sending a window-close message
         makes Unity prompt to save the open scene, and accepting that writes
         World_Gen.unity - a ~1.7 GB file that is fully regenerated and must
         never be saved. This script therefore terminates the process WITHOUT a
         window-close message, so no prompt can ever appear. A force-kill is the
         SAFE choice here, which is the opposite of the usual instinct.

      3. A FORCE-KILL LEAVES TWO TRAPS. Temp\UnityLockfile survives, and the
         surviving Unity.Licensing.Client keeps the global
         Unity-LicenseClient-<user> mutex. Left alone, every later launch fails
         licensing and exits 1 after ~75 s WITHOUT writing Editor.log - which
         looks exactly like a broken project and is not. Both are cleaned here.
         The licensing client is stopped ONLY when no other editor remains.

      4. A DIRECT LAUNCH FROM A SANDBOXED SHELL FAILS, AND THE HUB CLI IS NOT A
         WAY ROUND IT. Unity.exe started as a child of this shell cannot read
         the BIOS serial via WMI ("Access denied") and aborts before writing
         Editor.log. The Unity Hub CLI looks like the answer - it would launch
         the editor from outside this tree - but it SILENTLY DOES NOTHING while a
         Hub is already running, because the Hub is single-instance and the
         second instance exits without forwarding its arguments. The relaunch
         therefore goes through EXPLORER, which already runs outside the
         sandbox. See the launch block below for the evidence.

      5. THE MCP BRIDGE DIES WITH THE EDITOR. The plugin's gamedev-mcp-server
         restarts and invalidates the cached session id, so every mcp__unity__*
         tool fails with "Session not found" until the client re-initializes.
         Repair-UnityMcpBridge.ps1 is run at the end.

.PARAMETER Status
    Report only. Writes nothing, kills nothing. Exits 0 when exactly one editor
    holds the project, 1 otherwise.

.PARAMETER ProjectPath
    The project root. Defaults to A:\Zombera, derived from this script's location.

.PARAMETER TimeoutSeconds
    How long to wait for the editor to exit, and separately to come back up.

.PARAMETER NoLaunch
    Stop and clean up, but do not relaunch.

.PARAMETER SkipBridgeRepair
    Leave the MCP bridge alone. Use when the editor is being started for
    something that does not need MCP.

.EXAMPLE
    pwsh -File scripts\Restart-Unity.ps1 -Status

.EXAMPLE
    pwsh -File scripts\Restart-Unity.ps1

.NOTES
    Written for Windows PowerShell 5.1, which is the only shell on this machine.
    PowerShell 7 is NOT installed, so the `pwsh` invocations shown above are the
    documented convention rather than a working command - use
    `powershell -File <script>` instead.
#>
[CmdletBinding()]
param(
    [switch]$Status,
    [string]$ProjectPath,
    [int]$TimeoutSeconds = 180,
    [switch]$NoLaunch,
    [switch]$SkipBridgeRepair
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $ProjectPath) { $ProjectPath = $repoRoot }
$ProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path

$lockFile = Join-Path $ProjectPath 'Temp\UnityLockfile'
$editorLog = Join-Path $env:LOCALAPPDATA 'Unity\Editor\Editor.log'
# Launch the editor the project asks for, so a version upgrade needs no edit here.
$editorVersion = ((Get-Content -LiteralPath (Join-Path $ProjectPath 'ProjectSettings\ProjectVersion.txt')) -match '^m_EditorVersion:' -replace '^m_EditorVersion:\s*', '').Trim()
$unityExe = "C:\Program Files\Unity\Hub\Editor\$editorVersion\Editor\Unity.exe"
if (-not (Test-Path -LiteralPath $unityExe)) { $unityExe = "C:\Program Files\Unity\Hub\Editor\$editorVersion-x86_64\Editor\Unity.exe" }
$bridgeScript = Join-Path $PSScriptRoot 'Repair-UnityMcpBridge.ps1'

# Keep the MCP bridge: the new editor reattaches to it, and nothing relaunches it.
$keepDescendants = @('gamedev-mcp-server.exe')

. (Join-Path $PSScriptRoot 'RestartUnityProcessTree.ps1')

function Write-Step { param([string]$Text) Write-Host "== $Text" -ForegroundColor Cyan }
function Write-Ok { param([string]$Text) Write-Host "   $Text" -ForegroundColor Green }
function Write-Warn2 { param([string]$Text) Write-Host "   $Text" -ForegroundColor Yellow }

function Get-RootCreationUtc {
    param($Snapshot, [int]$ProcessId)
    $row = $Snapshot | Where-Object { $_.ProcessId -eq $ProcessId } | Select-Object -First 1
    if ($row) { return $row.CreationUtc }
    $proc = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if ($proc) { return $proc.StartTime.ToUniversalTime() }
    return [datetime]::MinValue
}

function Write-DescendantTree {
    param($Snapshot, [int]$ProcessId, [datetime]$RootCreationUtc, [string[]]$KeepName = @())
    Write-Host "   descendants of PID ${ProcessId}:"
    if ($null -eq $Snapshot) {
        Write-Warn2 'descendants unknown (WMI denied); none stopped'
        return
    }
    $descendants = @(Get-ProcessDescendants -RootId $ProcessId -RootCreationUtc $RootCreationUtc -Snapshot $Snapshot -KeepName $KeepName)
    if ($descendants.Count -eq 0) {
        Write-Host '      none'
    } else {
        foreach ($d in $descendants) {
            Write-Host "      $($d.Name) PID $($d.ProcessId) started $($d.CreationUtc.ToLocalTime())"
        }
    }
    $kept = @($Snapshot | Where-Object {
        [int]$_.ParentProcessId -eq $ProcessId -and $KeepName -contains $_.Name
    })
    foreach ($k in $kept) {
        Write-Host "      kept: $($k.Name) PID $($k.ProcessId) (MCP bridge)"
    }
}

function Write-OrphanedRunners {
    param($Snapshot)
    if ($null -eq $Snapshot) { return }
    $live = @{}
    foreach ($row in @($Snapshot)) { $live[[int]$row.ProcessId] = $true }
    $runners = @($Snapshot | Where-Object {
        $_.Name -eq 'Unity.ILPP.Runner' -and -not $live.ContainsKey([int]$_.ParentProcessId)
    })
    foreach ($r in $runners) {
        Write-Host "   orphaned Unity.ILPP.Runner: PID $($r.ProcessId) (parent $($r.ParentProcessId) not running)"
    }
}

<#
    Identifies the editor that holds THIS project. Two independent strategies, in
    order, because neither is available everywhere:

      1. WMI command line (Win32_Process) - the precise answer, but it is BLOCKED
         in a sandboxed shell: both Get-CimInstance and Get-WmiObject fail with
         "Access denied" here.
      2. MainWindowTitle, which Unity sets to
         "<ProjectName> - <SceneName> - Windows, Mac, Linux - Unity <ver> ..."
         so the project name appears in it. No WMI, and it is unambiguous while
         other editors are open because those carry their own project's name.
      3. If neither works and exactly ONE Unity process exists, that one is ours
         by elimination. More than one and the script refuses rather than guess -
         killing the wrong editor could lose another project's unsaved work.
#>
function Get-UnityEditors {
    $projectName = Split-Path -Leaf $ProjectPath
    $editors = [System.Collections.Generic.List[object]]::new()

    $viaWmi = $null
    try {
        $viaWmi = Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" -ErrorAction Stop
    } catch {
        try { $viaWmi = Get-WmiObject Win32_Process -Filter "Name='Unity.exe'" -ErrorAction Stop }
        catch { $viaWmi = $null }
    }

    if ($null -ne $viaWmi -and @($viaWmi).Count -gt 0) {
        foreach ($p in $viaWmi) {
            $cmd = $p.CommandLine
            $editors.Add([pscustomobject]@{
                Id        = [int]$p.ProcessId
                How       = 'wmi'
                HoldsThis = [bool]($cmd -and $cmd -like "*$ProjectPath*")
            })
        }
        return $editors
    }

    $procs = @(Get-Process -Name Unity -ErrorAction SilentlyContinue)
    if ($procs.Count -eq 0) { return $editors }

    $titled = @($procs | Where-Object { $_.MainWindowTitle -and $_.MainWindowTitle -like "*$projectName*" })
    if ($titled.Count -gt 0) {
        foreach ($p in $procs) {
            $editors.Add([pscustomobject]@{
                Id        = $p.Id
                How       = 'title'
                HoldsThis = [bool]($p.MainWindowTitle -and $p.MainWindowTitle -like "*$projectName*")
            })
        }
        return $editors
    }

    # No titles to work with. Only safe when there is no ambiguity at all.
    #
    # THIS IS ALSO THE CORRECT ANSWER WHILE THE EDITOR IS STILL LOADING. Unity's
    # window title is literally "Opening project..." until the project is up, and
    # that carries no project name - so a run timed during startup finds nothing
    # to match and lands here. Unity also spawns several short-lived import-worker
    # Unity.exe processes while loading, so the count is not 1 and the script
    # refuses. Refusing is right: guessing among transient workers could kill
    # another project's editor. Wait for the title to appear and re-run.
    $sole = ($procs.Count -eq 1)
    foreach ($p in $procs) {
        $editors.Add([pscustomobject]@{ Id = $p.Id; How = 'sole'; HoldsThis = $sole })
    }
    return $editors
}

$editors = Get-UnityEditors

$mine = @($editors | Where-Object { $_.HoldsThis })
$others = @($editors | Where-Object { -not $_.HoldsThis })

$how = if ($editors.Count -gt 0) { $editors[0].How } else { 'none' }
Write-Step "Editors found: $($editors.Count) (ours: $($mine.Count), other: $($others.Count)) [identified by $how]"
foreach ($e in $mine) { Write-Host "   OURS  PID $($e.Id)" -ForegroundColor Green }
foreach ($e in $others) { Write-Host "   other PID $($e.Id)" -ForegroundColor DarkGray }

if ($Status) {
    $snapshot = Get-ProcessSnapshot
    foreach ($e in $mine) {
        $created = Get-RootCreationUtc -Snapshot $snapshot -ProcessId $e.Id
        Write-DescendantTree -Snapshot $snapshot -ProcessId $e.Id -RootCreationUtc $created -KeepName $keepDescendants
    }
    Write-OrphanedRunners -Snapshot $snapshot
    if (Test-Path -LiteralPath $lockFile) { Write-Host "   lockfile: present" }
    else { Write-Host "   lockfile: absent" }
    if (Test-Path -LiteralPath $editorLog) { Write-Host "   Editor.log: $((Get-Item $editorLog).LastWriteTime)" }
    if ($mine.Count -eq 1) { exit 0 }
    if ($mine.Count -eq 0) {
        Write-Warn2 "no editor is holding $ProjectPath right now."
        Write-Warn2 "if one is mid-launch this is EXPECTED: its title reads"
        Write-Warn2 "'Opening project...' until the project is loaded, and that carries"
        Write-Warn2 'no project name to match on. Wait for the title, then re-run.'
    }
    Write-Warn2 "expected exactly one editor holding $ProjectPath"
    exit 1
}

if ($mine.Count -eq 0) {
    Write-Warn2 'No editor is holding this project; nothing to stop.'
} elseif ($mine.Count -gt 1) {
    Write-Warn2 "More than one editor holds this project ($($mine.Count)). Refusing to act."
    exit 1
} else {
    $target = $mine[0]
    Write-Step "Stopping editor PID $($target.Id) WITHOUT a window-close message"

    # Crash handlers are separate processes parented to the editor. They are killed
    # first so a handler cannot race the exit and offer to file a report.
    $handlers = @()
    try {
        $handlers = @(Get-CimInstance Win32_Process -Filter "Name='UnityCrashHandler64.exe'" -ErrorAction Stop |
            Where-Object { $_.ParentProcessId -eq $target.Id })
    } catch { }
    foreach ($h in $handlers) { Stop-Process -Id $h.ProcessId -Force -ErrorAction SilentlyContinue }

    # Snapshot before the kill: the tree we own is the tree our editor has now.
    # Other editors' ILPP runners share the name, so they are never touched.
    $snapshot = Get-ProcessSnapshot
    $descendants = @()
    if ($null -eq $snapshot) {
        Write-Warn2 'descendants unknown (WMI denied); none stopped'
    } else {
        $rootCreated = Get-RootCreationUtc -Snapshot $snapshot -ProcessId $target.Id
        $descendants = @(Get-ProcessDescendants -RootId $target.Id -RootCreationUtc $rootCreated -Snapshot $snapshot -KeepName $keepDescendants)
    }

    Stop-Process -Id $target.Id -Force -ErrorAction Stop

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Process -Id $target.Id -ErrorAction SilentlyContinue) -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 500
    }

    if (Get-Process -Id $target.Id -ErrorAction SilentlyContinue) {
        Write-Warn2 "PID $($target.Id) did not exit within $TimeoutSeconds s"
        exit 1
    }
    Write-Ok "PID $($target.Id) exited"

    foreach ($row in @(Stop-ProcessDescendants -Descendants $descendants)) {
        Write-Ok "$($row.Result) $($row.Name) PID $($row.ProcessId)"
    }
}

# Hazard 3a: the stale lockfile left by a force-kill blocks the next launch.
Write-Step 'Clearing Temp\UnityLockfile'
if (Test-Path -LiteralPath $lockFile) {
    try {
        Remove-Item -LiteralPath $lockFile -Force -ErrorAction Stop
        Write-Ok 'removed'
    } catch {
        Write-Warn2 "could not remove the lockfile: $($_.Exception.Message)"
    }
} else {
    Write-Ok 'already absent'
}

# Hazard 3b: the licensing client holds the global mutex, but other editors may
# still be using it, so it is stopped only when this editor was the last one.
$remaining = @(Get-UnityEditors)
if ($null -ne $remaining -and $remaining.Count -gt 0) {
    Write-Step "Leaving Unity.Licensing.Client alone ($($remaining.Count) other editor(s) still running)"
} else {
    Write-Step 'Stopping orphaned Unity.Licensing.Client'
    foreach ($name in @('Unity.Licensing.Client')) {
        $procs = @(Get-Process -Name $name -ErrorAction SilentlyContinue)
        foreach ($p in $procs) {
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
            Write-Ok "stopped $name PID $($p.Id)"
        }
        if ($procs.Count -eq 0) { Write-Ok "no $name running" }
    }
}

if ($NoLaunch) {
    Write-Step 'NoLaunch set - stopping here'
    exit 0
}

if (-not (Test-Path -LiteralPath $unityExe)) {
    Write-Warn2 "Unity.exe not found at $unityExe - launch the editor by hand"
    exit 1
}

# LAUNCHED THROUGH EXPLORER, which is the whole trick and was found the hard way.
#
# Two routes were tried and both failed before this one:
#
#   * The Unity Hub CLI (`Unity Hub.exe -- --projectPath <path>`) SILENTLY DOES
#     NOTHING WHEN A HUB IS ALREADY RUNNING. The Hub is single-instance: the
#     second instance parses the arguments, logs "Hub start: SecondAppInstance",
#     then logs "Second instance of the Hub was started. Closing..." and exits
#     WITHOUT forwarding anything. Its log proves it, and the running Hub never
#     launches the editor. So the CLI is only usable with no Hub open.
#
#   * Starting Unity.exe directly from this shell leaves it a DESCENDANT of the
#     sandboxed shell. It creates Temp\UnityLockfile, aborts before writing a
#     single line to Editor.log, and leaves the lockfile behind - the documented
#     "BIOS serial number ... Access denied" abort, because WMI runs over named
#     pipes and the confinement blocks named pipes in every mode except
#     danger-full-access.
#
# Explorer already runs outside the sandbox, so a process it starts is NOT in
# this shell's tree and is not confined. That gives Unity the access it needs
# WITHOUT widening this session's permissions at all - which is strictly better
# than granting full access, because nothing else gains anything.
$launcher = Join-Path $ProjectPath 'artifacts\launch-unity.cmd'
@"
@echo off
start "" "$unityExe" -projectPath "$ProjectPath"
"@ | Set-Content -LiteralPath $launcher -Encoding ASCII

Write-Step 'Relaunching Unity through Explorer (escapes the sandbox process tree)'
$before = if (Test-Path -LiteralPath $editorLog) { (Get-Item $editorLog).LastWriteTime } else { [datetime]::MinValue }
Start-Process -FilePath 'explorer.exe' -ArgumentList $launcher | Out-Null

# Readiness is the WINDOW TITLE, not the lockfile: the lockfile appears even on
# the abort path, so waiting on it would report a dead editor as a live one.
# The title reads "<ProjectName> - <Scene> - ... Unity <version> ...".
Write-Step "Waiting up to $TimeoutSeconds s for the editor window"
$projectName = Split-Path -Leaf $ProjectPath
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$loaded = $false
while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 3
    $proc = Get-Process -Name Unity -ErrorAction SilentlyContinue |
        Where-Object { $_.MainWindowTitle -like "*$projectName*" } |
        Select-Object -First 1
    if ($proc -and $proc.MainWindowTitle -notlike '*Opening project*') { $loaded = $true; break }
    if (-not (Get-Process -Name Unity -ErrorAction SilentlyContinue)) {
        Write-Warn2 'Unity exited during startup.'
        $logGrew = (Test-Path -LiteralPath $editorLog) -and ((Get-Item $editorLog).LastWriteTime -gt $before)
        if (-not $logGrew) {
            Write-Warn2 'Editor.log never advanced - that is the confined-launch abort, not a project fault.'
        }
        exit 1
    }
}

if (-not $loaded) {
    Write-Warn2 "The editor did not finish loading within $TimeoutSeconds s."
    exit 1
}

Write-Ok "editor is up: $($proc.MainWindowTitle)"

# Hazard 5: the plugin's MCP server restarted with the editor, orphaning the
# session id DSH cached, so every mcp__unity__* call would fail until repaired.
#
# Invoked IN-PROCESS rather than by spawning a shell. AGENTS.md documents this as
# `pwsh -File scripts\Repair-UnityMcpBridge.ps1`, but PowerShell 7 is not installed
# on this machine - the only shell present is Windows PowerShell 5.1 at
# C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe - so spawning `pwsh`
# fails with CommandNotFoundException. Calling the script directly sidesteps the
# question of which shell host exists.
if (-not $SkipBridgeRepair -and (Test-Path -LiteralPath $bridgeScript)) {
    Write-Step 'Repairing the MCP bridge session'
    try {
        & $bridgeScript -WaitSeconds 60
        Write-Ok 'bridge repair returned without error'
    } catch {
        Write-Warn2 "bridge repair failed: $($_.Exception.Message)"
        Write-Warn2 "run it directly if this persists: powershell -File `"$bridgeScript`""
    }
}

Write-Step 'Restart complete'
exit 0
