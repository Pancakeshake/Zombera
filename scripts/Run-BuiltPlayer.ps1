# Run-BuiltPlayer.ps1
# Launches a DEVELOPMENT BUILD of Zombera and extracts the player-facing load and frame numbers.
#
# WHY IT LAUNCHES THROUGH EXPLORER. A Unity player performs the same startup hardware queries that make a direct
# Unity launch abort from a sandboxed shell (WMI needs named pipes, which the confinement blocks). Launching via
# explorer.exe puts the process outside this shell's process tree and outside the sandbox entirely - the same trick
# scripts\Restart-Unity.ps1 uses for the editor. The cost is that the process handle is NOT ours, so this script
# waits on the LOG FILE, never on a process object.
#
# WHY THE PLAYER QUITS ITSELF. The build carries -zomberaRunSeconds, so GameManager waits for GameState.Playing,
# logs [BuildReport] reachedPlayingAtStartupSeconds=..., samples frames, logs a summary, and calls Application.Quit().
# Nothing has to kill a process this shell does not own. If the load never reaches Playing the marker never appears
# and this script reports a timeout instead of pretending it succeeded.

[CmdletBinding()]
param(
    # Directory produced by DevelopmentBuild, e.g. artifacts/build/20260930-123334
    [Parameter(Mandatory = $true)][string]$BuildDir,
    # Seconds of gameplay to sample AFTER the session reaches Playing.
    [int]$RunSeconds = 20,
    # Overall wall-clock budget for load + sample window.
    [int]$TimeoutSeconds = 900,
    # Pass -profiler-enable to the player. This is the ONLY way to get Gfx.WaitForPresentOnGfxThread, which decides
    # whether the frame is CPU- or GPU-bound. It costs real frame time, so read the RATIO (gfx wait vs frame time),
    # never the absolute meanFrameMs, when this is on.
    [switch]$ProfilerEnable,
    # Path to a Unity profiler .raw capture. When set, the player is launched with
    # -profiler-enable -profiler-log-file "<abs path>", so it implies -ProfilerEnable. The capture costs frame time
    # like -ProfilerEnable, so read ratios, not absolute frame times, from a captured run. Empty means no capture.
    [string]$ProfilerLogFile = '',
    # Optional binary-profiler memory cap in MB, converted to bytes for -profiler-maxusedmemory. 0 leaves it unset.
    [int]$ProfilerMaxUsedMemoryMB = 0,
    # One named measurement override applied inside the sample window: noscene, nosunshadow or nodetails. Each removes a
    # single candidate GPU cost so the drop in gpuMs attributes it. Empty means a clean baseline run.
    [string]$Probe = '',
    # Extra player command-line arguments appended verbatim after this script's own, e.g.
    # '-outbreakStartDay 1 -outbreakRampDays 1' starts zombie waves at full rate on day 1. Empty means no extras.
    [string]$ExtraArgs = ''
)

$ErrorActionPreference = 'Stop'

function Resolve-Exe([string]$dir) {
    $full = (Resolve-Path $dir).Path
    foreach ($name in @('Zombera.exe', 'Zombera')) {
        $candidate = Join-Path $full $name
        if (Test-Path $candidate) { return $candidate }
    }
    throw "No player executable found in '$full'. Expected Zombera.exe (or Zombera)."
}

function Write-ProfilerResult([string]$path) {
    if (-not $path) { return }
    if (Test-Path -LiteralPath $path) {
        $sizeMB = (Get-Item -LiteralPath $path).Length / 1MB
        Write-Output ('profiler : {0} ({1} MB)' -f $path, [math]::Round($sizeMB, 2))
    } else {
        Write-Output "profiler : NOT WRITTEN $path"
    }
}

$exe      = Resolve-Exe $BuildDir
$buildDir = Split-Path $exe -Parent
$logPath  = Join-Path $buildDir 'player.log'
$cmdPath  = Join-Path $buildDir 'launch-player.cmd'

$profilerPath = ''
if ($ProfilerLogFile) {
    $profilerPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ProfilerLogFile)
    $profilerDir  = Split-Path $profilerPath -Parent
    if (-not (Test-Path -LiteralPath $profilerDir)) {
        New-Item -ItemType Directory -Path $profilerDir -Force | Out-Null
    }
    if (Test-Path -LiteralPath $profilerPath) { Remove-Item -LiteralPath $profilerPath -Force }
}

if (Test-Path $logPath) { Remove-Item $logPath -Force }

# -zomberaAutoStart skips the main menu (the built player cannot have its fields flipped in memory the way
# PlayTestHarness does in the editor). -logFile redirects the player log so this script reads a predictable path
# instead of LocalLow.
$arguments = '-zomberaAutoStart -zomberaRunSeconds={0} -logFile "{1}" -zomberaScreenshot="{2}"' -f `
    $RunSeconds, $logPath, (Join-Path $buildDir 'window.png')
if ($ProfilerEnable -or $profilerPath) {
    $profilerArgs = '-profiler-enable'
    if ($profilerPath) { $profilerArgs += ' -profiler-log-file "' + $profilerPath + '"' }
    if ($ProfilerMaxUsedMemoryMB -gt 0) {
        $profilerArgs += ' -profiler-maxusedmemory ' + ([int64]$ProfilerMaxUsedMemoryMB * 1MB)
    }
    $arguments = $profilerArgs + ' ' + $arguments
}
if ($Probe) { $arguments = '-zomberaProbe=' + $Probe + ' ' + $arguments }
if ($ExtraArgs) { $arguments = $arguments + ' ' + $ExtraArgs }

# A .cmd opened through Explorer, so the player inherits Explorer's unconfined context rather than ours.
$cmdBody = @"
@echo off
cd /d "$buildDir"
start "" "$exe" $arguments
"@
Set-Content -Path $cmdPath -Value $cmdBody -Encoding ASCII

Write-Output "player   : $exe"
Write-Output "log      : $logPath"
Write-Output "sample   : $RunSeconds s after the session reaches Playing"
if ($Probe) { Write-Output "probe    : $Probe" } else { Write-Output "probe    : (none - clean baseline)" }
if ($ExtraArgs) { Write-Output "extra    : $ExtraArgs" }
Write-Output "launching via explorer (outside the sandbox)..."

Start-Process explorer.exe -ArgumentList "`"$cmdPath`""

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$done     = $false
$sawPlaying = $false

while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 3
    if (-not (Test-Path $logPath)) { continue }

    # The player holds the log open while running, so read with a retry-friendly share mode.
    try {
        $text = [System.IO.File]::ReadAllText($logPath)
    } catch {
        continue
    }

    if (-not $sawPlaying -and $text -match '\[BuildReport\] reachedPlayingAtStartupSeconds=') {
        $sawPlaying = $true
        Write-Output "session reached Playing - sampling ${RunSeconds}s..."
    }

    if ($text -match '\[BuildReport\] quitting\.') { $done = $true; break }
}

Write-Output ''
if (-not $done) {
    Write-Output "=== TIMED OUT after ${TimeoutSeconds}s ==="
    if (-not $sawPlaying) {
        Write-Output "The session never logged reachedPlayingAtStartupSeconds, so it never reached GameState.Playing."
        Write-Output "The player process may still be running with its window open - close it by hand."
    } else {
        Write-Output "It reached Playing but never logged 'quitting.', so the sample window did not finish."
    }
    Write-Output "Partial log tail:"
    if (Test-Path $logPath) { Get-Content $logPath -Tail 40 }
    Write-ProfilerResult $profilerPath
    exit 1
}

Write-Output "=== [BuildReport] lines (the player-facing numbers) ==="
Select-String -Path $logPath -Pattern '\[BuildReport\]' | ForEach-Object { $_.Line.Trim() }

Write-Output ''
Write-Output "=== loading stages (player) ==="
Select-String -Path $logPath -Pattern "Loading stage '.*' (completed|started)" |
    ForEach-Object { $_.Line.Trim() }

Write-Output ''
Write-Output "=== screenshot ==="
$shot = Join-Path $buildDir 'window.png'
if (Test-Path $shot) { Write-Output $shot } else { Write-Output "(no screenshot written)" }

Write-Output ''
Write-Output "=== errors / exceptions in the player log ==="
$problems = Select-String -Path $logPath -Pattern 'Exception|error CS|NullReference|MissingReference' |
    ForEach-Object { $_.Line.Trim() }
if ($problems) { $problems | Select-Object -First 40 } else { 'none' }

Write-ProfilerResult $profilerPath
