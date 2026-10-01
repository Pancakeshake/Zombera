<#
.SYNOPSIS
    Waits for one play-test run to finish and prints its artifacts.

.DESCRIPTION
    This is the SAFE way to block on a play-test run. Unity must never be polled: any mcp__unity__* call that
    outlives the client timeout is re-queued and re-executed about ten times (AGENTS.md section 9), so a loop
    that "checks whether the run is done yet" through MCP is a loop that runs the load repeatedly. This script
    polls the FILESYSTEM instead, which Unity is not involved in, and the agent runs it as a background job
    and collects it with job_output instead of sleeping.

    It gates on complete.txt, not run.json, and the difference matters. run.json is written from inside the play
    session, before EditorApplication.ExitPlaymode(). complete.txt is written in the NEW script domain after
    the exit reload, and it is the file that says the run's test flags were put back and the scene dirty flags
    were cleared. Waiting on run.json would hand back a run whose cleanup had not happened yet, so a loop
    driving straight into the next arm would find the previous run still "pending".

    ready.txt is accepted as well, because a run armed with leaveInPlayMode deliberately does NOT exit play
    mode: its artifacts are complete and ready.txt says so, but complete.txt cannot appear until play mode is
    finally ended (PlayTestHarness.Abort(), or the Play button). Such a run is reported as READY, not COMPLETE,
    and its flags are still flipped - the next arm will be refused until play mode is exited.

.PARAMETER RunId
    The run to wait for. When omitted, the id is read from artifacts/jobs/last-job.txt, which is where the arm
    job records it.

.PARAMETER TimeoutSeconds
    Give up after this long. The recorder's own ceiling is 180 s of play, plus a domain reload on each end, so
    the default leaves room for a slow load.

.PARAMETER PollMilliseconds
    Filesystem poll interval. There is no cost to polling often other than a little CPU.

.PARAMETER TailLines
    How many lines of stages.txt to print.

.EXAMPLE
    powershell -File scripts\Wait-PlayTestRun.ps1 -RunId 20260929-190000-baseline

.EXAMPLE
    powershell -File scripts\Wait-PlayTestRun.ps1 -TimeoutSeconds 420
#>
[CmdletBinding()]
param(
    [string] $RunId = '',
    [int] $TimeoutSeconds = 300,
    [int] $PollMilliseconds = 500,
    [int] $TailLines = 40
)

$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$playTestRoot = Join-Path $repoRoot 'artifacts\playtest'
$jobStatusPath = Join-Path $repoRoot 'artifacts\jobs\last-job.txt'

if ($PollMilliseconds -lt 100) { $PollMilliseconds = 100 }

function Get-RunIdFromJobStatus {
    if (-not (Test-Path -LiteralPath $jobStatusPath)) { return '' }

    # last-job.txt carries the arm job's details block, which is where runId= is written.
    $match = Select-String -LiteralPath $jobStatusPath -Pattern 'runId=(\S+)' -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $match) { return '' }
    return $match.Matches[0].Groups[1].Value
}

function Show-File {
    param([string] $Path, [string] $Title, [int] $MaxLines = 0)

    if (-not (Test-Path -LiteralPath $Path)) {
        Write-Host "--- ${Title}: MISSING ($Path) ---"
        return
    }

    Write-Host "--- $Title ---"
    if ($MaxLines -gt 0) {
        Get-Content -LiteralPath $Path -TotalCount $MaxLines | ForEach-Object { Write-Host $_ }
    }
    else {
        Get-Content -LiteralPath $Path | ForEach-Object { Write-Host $_ }
    }
    Write-Host ''
}

if ([string]::IsNullOrWhiteSpace($RunId)) {
    $RunId = Get-RunIdFromJobStatus
}

if ([string]::IsNullOrWhiteSpace($RunId)) {
    Write-Host 'No -RunId given and no runId= could be read from artifacts/jobs/last-job.txt.'
    Write-Host 'Arm a run first, or pass -RunId explicitly.'
    Show-File -Path (Join-Path $playTestRoot 'latest.txt') -Title 'artifacts\playtest\latest.txt'
    exit 1
}

$runDirectory = Join-Path $playTestRoot $RunId
$completePath = Join-Path $runDirectory 'complete.txt'
$readyPath = Join-Path $runDirectory 'ready.txt'
$runJsonPath = Join-Path $runDirectory 'run.json'

Write-Host "waiting for run '$RunId' (timeout ${TimeoutSeconds}s, poll ${PollMilliseconds}ms)"
Write-Host "  run dir : $runDirectory"

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$lastHeartbeat = Get-Date
$sawPlayMode = $false

while ((Get-Date) -lt $deadline) {
    $isComplete = Test-Path -LiteralPath $completePath
    $isReady = -not $isComplete -and (Test-Path -LiteralPath $readyPath)

    if ($isComplete -or $isReady) {
        Write-Host ''
        if ($isComplete) {
            Write-Host "run '$RunId' complete."
            Write-Host ''
            Show-File -Path $completePath -Title 'complete.txt (post-reload facts)'
        }
        else {
            Write-Host "run '$RunId' READY - artifacts complete, editor deliberately LEFT IN PLAY MODE."
            Write-Host "The test flags are still flipped and the scene dirty flags are still set; call"
            Write-Host "PlayTestHarness.Abort() (or press Play twice) to exit and let cleanup run."
            Write-Host ''
            Show-File -Path $readyPath -Title 'ready.txt'
        }

        Show-File -Path $runJsonPath -Title 'run.json'
        Show-File -Path (Join-Path $runDirectory 'stages.txt') -Title 'stages.txt'
        Show-File -Path (Join-Path $runDirectory 'perf-scopes.txt') -Title 'perf-scopes.txt'
        Show-File -Path (Join-Path $runDirectory 'frames.txt') -Title "frames.txt (first $TailLines lines)" -MaxLines $TailLines
        exit 0
    }

    # A heartbeat makes a background job's log readable without making it huge.
    $now = Get-Date
    if (($now - $lastHeartbeat).TotalSeconds -ge 15) {
        $lastHeartbeat = $now
        $elapsed = [int]($now - ($deadline.AddSeconds(-$TimeoutSeconds))).TotalSeconds
        $haveManifest = Test-Path -LiteralPath (Join-Path $runDirectory 'manifest.txt')
        $haveRunJson = Test-Path -LiteralPath $runJsonPath
        Write-Host ("  t={0}s manifest={1} runJson={2}" -f $elapsed, $haveManifest, $haveRunJson)
    }

    # Diagnostic only: play mode being entered at least once proves the arm job ran.
    $unityEditorLog = Join-Path $env:LOCALAPPDATA 'Unity\Editor\Editor.log'
    if (-not $sawPlayMode -and (Test-Path -LiteralPath $unityEditorLog)) {
        $recent = Select-String -LiteralPath $unityEditorLog -Pattern 'EnterPlayMode|ExitingPlayMode' -ErrorAction SilentlyContinue |
            Select-Object -Last 1
        if ($null -ne $recent) { $sawPlayMode = $true }
    }

    Start-Sleep -Milliseconds $PollMilliseconds
}

Write-Host ''
Write-Host "TIMED OUT after ${TimeoutSeconds}s waiting for $completePath"
Write-Host ''
Write-Host "play mode observed in Editor.log: $sawPlayMode"
Write-Host 'A run that timed out usually means: the load never joined (check for a run.json anyway), the editor was'
Write-Host 'left in play mode, or the arm job was refused because Unity was compiling.'
Write-Host ''
Show-File -Path (Join-Path $runDirectory 'manifest.txt') -Title 'manifest.txt'
Show-File -Path $runJsonPath -Title 'run.json (may be absent if the session never finished)'
Show-File -Path (Join-Path $playTestRoot 'latest.txt') -Title 'artifacts\playtest\latest.txt'
exit 1
