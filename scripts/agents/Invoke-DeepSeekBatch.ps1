<#
.SYNOPSIS
    Fan out many implementation tasks across parallel DeepSeek Harness agents.

.DESCRIPTION
    The cheap-orchestration layer above Invoke-DeepSeek.ps1. Claude writes one
    tasks file, makes ONE call, and gets back one NDJSON line per task — so the
    orchestrator pays for N results, not N transcripts.

    Input (-TasksFile) is a JSON array. Each entry is either a string (the brief)
    or an object:

        [
          { "id": "guard",  "brief": "Add a null guard ...", "files": ["Assets/.../PlayerSpawner.cs"] },
          { "id": "docs",   "brief": "Document the spawn flow ..." }
        ]

    `files` is optional and acts as a write fence: it is appended to the brief as
    an explicit "only modify these" instruction, and is used for the overlap
    report so two agents are not silently editing the same file.

    Each task runs in its own session, in its own run directory, in parallel up
    to -MaxParallel. stdout carries the NDJSON records; stderr carries the human
    digest and warnings.

    Evidence: <OutDir>/tasks/<id>/brief.md and results.ndjson,
              <OutDir>/changes.txt (working-tree delta this batch produced).

.EXAMPLE
    .\Invoke-DeepSeekBatch.ps1 -TasksFile artifacts\agent-bridge\tasks.json -MaxParallel 4
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $TasksFile,

    [string] $WorkDir = (Get-Location).Path,

    [int] $MaxParallel = 3,

    [int] $TimeoutSec = 1200,

    [int] $MaxFinalChars = 500,

    [string] $OutDir,

    [string] $BridgeScript
)

$ErrorActionPreference = 'Stop'

function Write-Trace([string] $Message) { [Console]::Error.WriteLine($Message) }

function Quote-Arg([string] $Value) {
    if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }
    return $Value
}

if (-not (Test-Path $WorkDir)) { throw "work directory does not exist: $WorkDir" }
$WorkDir = (Resolve-Path $WorkDir).Path
if (-not (Test-Path $TasksFile)) { throw "tasks file does not exist: $TasksFile" }

if (-not $BridgeScript) { $BridgeScript = Join-Path $PSScriptRoot 'Invoke-DeepSeek.ps1' }
if (-not (Test-Path $BridgeScript)) { throw "bridge script not found: $BridgeScript" }
$BridgeScript = (Resolve-Path $BridgeScript).Path

# powershell.exe (5.1) hosts each task; a task is its own process so one failure
# cannot take the orchestrator or its siblings down.
$psExe = 'powershell'
$candidate = Join-Path $PSHOME 'powershell.exe'
if (Test-Path $candidate) { $psExe = $candidate }

if (-not $OutDir) { $OutDir = Join-Path $WorkDir ('artifacts\agent-bridge\batch-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
$null = New-Item -ItemType Directory -Path (Join-Path $OutDir 'tasks') -Force

# --- load and normalize tasks ---------------------------------------------------
$raw = Get-Content $TasksFile -Raw | ConvertFrom-Json
if ($raw -isnot [System.Array]) { $raw = @($raw) }

$tasks = @()
$index = 0
foreach ($entry in $raw) {
    $index++
    if ($entry -is [string]) {
        $id = "t$index"; $brief = $entry; $scope = @()
    }
    else {
        $id = if ($entry.id) { [string]$entry.id } else { "t$index" }
        $brief = [string]$entry.brief
        $scope = @($entry.files)
    }
    if (-not $brief.Trim()) { throw "task '$id' has an empty brief" }
    if ($scope.Count -gt 0) {
        $brief = $brief.TrimEnd() + "`n`nOnly modify these files; do not touch anything else:`n" +
                  (($scope | ForEach-Object { "- $_" }) -join "`n")
    }
    $tasks += [pscustomobject]@{ id = $id; brief = $brief; scope = $scope }
}

if ($tasks.Count -eq 0) { throw 'tasks file contains no tasks' }
$dupes = $tasks | Group-Object id | Where-Object { $_.Count -gt 1 }
if ($dupes) { throw ("duplicate task ids: " + (($dupes | ForEach-Object { $_.Name }) -join ', ')) }

$utf8 = New-Object System.Text.UTF8Encoding($false)
foreach ($t in $tasks) {
    $dir = Join-Path (Join-Path $OutDir 'tasks') $t.id
    $null = New-Item -ItemType Directory -Path $dir -Force
    [System.IO.File]::WriteAllText((Join-Path $dir 'brief.md'), $t.brief, $utf8)
}

function Get-TreeState {
    Push-Location $WorkDir
    try { return @(git status --porcelain 2>$null) } finally { Pop-Location }
}

$before = Get-TreeState
Write-Trace "[batch] $($tasks.Count) task(s), max $MaxParallel in parallel, $OutDir"

# --- launch ---------------------------------------------------------------------
function Start-Task($task, $exe, $bridge, $workdir, $timeout, $maxFinal) {
    $briefPath = Join-Path (Join-Path (Join-Path $OutDir 'tasks') $task.id) 'brief.md'
    $args = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $bridge,
              '-TaskFile', $briefPath, '-WorkDir', $workdir, '-ResultJson',
              '-TimeoutSec', "$timeout", '-MaxFinalChars', "$maxFinal")
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.Arguments = (($args | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.WorkingDirectory = $workdir
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $null = $proc.Start()
    return [pscustomobject]@{
        id = $task.id
        proc = $proc
        outTask = $proc.StandardOutput.ReadToEndAsync()
        errTask = $proc.StandardError.ReadToEndAsync()
        started = Get-Date
        killed = $false
    }
}

function Complete-Task($run) {
    $stdout = ''; $stderrText = ''
    try { $stdout = $run.outTask.GetAwaiter().GetResult() } catch { }
    try { $stderrText = $run.errTask.GetAwaiter().GetResult() } catch { }
    $run.proc.WaitForExit(3000) | Out-Null
    $procExit = $run.proc.ExitCode
    $run.proc.Dispose()

    $jsonLine = $stdout -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1
    $rec = $null
    if ($jsonLine) { try { $rec = $jsonLine | ConvertFrom-Json } catch { } }

    if (-not $rec) {
        return [ordered]@{
            id = $run.id; ok = $false; exitCode = $procExit; elapsedSec = 0; toolCalls = 0
            filesWritten = @(); final = ''
            errors = @("bridge produced no JSON record: " + $stderrText.Trim())
            sessionId = $null; runDir = $null
        }
    }

    return [ordered]@{
        id           = $run.id
        ok           = [bool]$rec.ok
        exitCode     = $rec.exitCode
        elapsedSec   = $rec.elapsedSec
        toolCalls    = $rec.toolCalls
        filesWritten = @($rec.filesWritten)
        final        = [string]$rec.final
        sessionId    = $rec.sessionId
        errors       = @($rec.errors)
        runDir       = $rec.runDir
    }
}

$pending = @($tasks)
$running = New-Object System.Collections.ArrayList
$results = New-Object System.Collections.ArrayList

while ($pending.Count -gt 0 -or $running.Count -gt 0) {
    while ($running.Count -lt $MaxParallel -and $pending.Count -gt 0) {
        $task = $pending[0]
        $pending = @($pending | Select-Object -Skip 1)
        Write-Trace "[batch] -> $($task.id)"
        [void]$running.Add((Start-Task $task $psExe $BridgeScript $WorkDir $TimeoutSec $MaxFinalChars))
    }

    Start-Sleep -Milliseconds 150

    $still = New-Object System.Collections.ArrayList
    foreach ($run in $running) {
        $finished = $run.proc.HasExited
        if (-not $finished -and -not $run.killed -and ((Get-Date) - $run.started).TotalSeconds -gt ($TimeoutSec + 30)) {
            try { $run.proc.Kill() } catch { }
            $run.killed = $true
            $finished = $true
        }
        if ($finished) {
            $record = Complete-Task $run
            if ($run.killed) { $record.ok = $false; $record.errors = @($record.errors) + 'killed by batch timeout' }
            [void]$results.Add($record)
            $status = if ($record.ok) { 'ok' } else { "FAILED ($($record.exitCode))" }
            Write-Trace ("[batch] <- {0} {1} in {2}s, {3} file(s)" -f $record.id, $status, $record.elapsedSec, @($record.filesWritten).Count)
        }
        else { [void]$still.Add($run) }
    }
    $running = $still
}

# --- aggregate ------------------------------------------------------------------
$ordered = $results | Sort-Object { $_.id }
$resultsPath = Join-Path $OutDir 'results.ndjson'
$lines = @()
foreach ($r in $ordered) { $lines += ($r | ConvertTo-Json -Compress -Depth 5) }
[System.IO.File]::WriteAllLines($resultsPath, $lines, $utf8)

# Overlap: a file written by more than one agent is the one thing a fan-out
# cannot merge for you, so it is reported rather than silently accepted.
$touched = @{}
foreach ($r in $ordered) {
    foreach ($f in @($r.filesWritten)) {
        if (-not $f) { continue }
        if ($touched.ContainsKey($f)) { $touched[$f] += $r.id } else { $touched[$f] = @($r.id) }
    }
}
$overlaps = $touched.GetEnumerator() | Where-Object { @($_.Value).Count -gt 1 }

$after = Get-TreeState
$newChanges = @($after | Where-Object { $before -notcontains $_ })
$changesPath = Join-Path $OutDir 'changes.txt'
[System.IO.File]::WriteAllLines($changesPath, $newChanges, $utf8)

Write-Trace ''
if ($overlaps) {
    Write-Trace '[batch] WARNING overlapping writes:'
    foreach ($o in $overlaps) { Write-Trace ("  {0}  <- {1}" -f $o.Key, (@($o.Value) -join ', ')) }
}
Write-Trace "[batch] working-tree delta: $(@($newChanges).Count) path(s) -> $changesPath"
Write-Trace "[batch] results: $resultsPath"

# stdout: the cheap view. One line per task, nothing else.
foreach ($line in $lines) { [Console]::Out.WriteLine($line) }
exit 0
