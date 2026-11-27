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

    Start check: a task host that has not launched dsh within -HostCapSec is dead.
    Its process chain is stopped by PID and it is launched again, up to
    -StartRetries times. Once dsh is launched, the bridge's own check takes over.

    Every task declares where it may write, or the whole batch is refused before any task starts:
    a "labRoot" (or -LabRoot), or "live": true (or -Live). "allowUnity" / "allowBlender" (or the
    switches) lift the slot rules for a task. A task whose dsh exits 0 with no answer fails with exit 5
    and "emptyRun": true; "retryEmpty" (or -RetryEmpty) launches one with no tool call once more.
    See Invoke-DeepSeek.ps1.

    Evidence: <OutDir>/tasks/<id>/brief.md, start-<attempt>.log and results.ndjson,
              <OutDir>/changes.txt        paths changed during the batch that a task's file tool named
              <OutDir>/changes-other.txt  paths changed during the batch that no task named: another
                                          chat, or one of this batch's shell commands
    Both come from content hashes of every dirty or untracked path of -WorkDir's repo, before and
    after (TreeDelta.ps1), so a further edit to an already-dirty file is seen. For an exact diff of
    a lab, pass -LabBaseline: each record then carries labChanges. A lab task without it runs the
    child with -NoLabDigest, so the batch keeps its old output and cost.

.EXAMPLE
    .\Invoke-DeepSeekBatch.ps1 -TasksFile artifacts\agent-bridge\tasks.json -MaxParallel 4
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $TasksFile,

    [string] $WorkDir = (Get-Location).Path,

    [int] $MaxParallel = 3,

    # Passed to each bridge: the run limit, 24 h at most, and the report-only no-event alarm.
    [int] $TimeoutSec = 86400,
    [int] $IdleAlarmSec = 1800,

    # Seconds a task host gets to launch dsh. 0 turns this check off.
    [int] $HostCapSec = 60,

    # Passed to the bridge: seconds dsh gets to produce its first event.
    [int] $StartCapSec = 180,

    # Extra launches after a dead start, at each level.
    [int] $StartRetries = 1,

    [int] $MaxFinalChars = 500,

    # Passed to each bridge: its prompt-size budget (0 turns it off). -1 lets the bridge apply
    # ORCH_BRIDGE_MAX_PROMPT or its own 150000 default. A task's "maxPromptTokens" wins for that task.
    [int] $MaxPromptTokens = -1,

    # Passed to each bridge: dsh overlay patch list(s). Each must be an existing file.
    [string[]] $DshPatch,

    [string] $OutDir,

    [string] $BridgeScript,

    # Declares every task lab-only; a task's own "labRoot" overrides it. See Invoke-DeepSeek.ps1.
    [string] $LabRoot,
    # ';'-separated; the bridge's default list when omitted.
    [string[]] $ProtectedRoot,

    # Declares every task without a lab unguarded and live.
    [switch] $Live,

    # Passed to every task; a task's "allowUnity" / "allowBlender" / "retryEmpty" sets it for that task alone.
    [switch] $AllowUnity,
    [switch] $AllowBlender,
    [switch] $RetryEmpty,
    [switch] $KeepChildren,
    [switch] $LabBaseline,

    # Orch: default booking for every task; a task's own "slot" wins. See Invoke-DeepSeek.ps1.
    [string] $Slot,
    [string] $StateRoot,
    [string] $OrchRoot
)

$ErrorActionPreference = 'Stop'

function Write-Trace([string] $Message) { [Console]::Error.WriteLine($Message) }

# A worktree carries an old copy of this script, which misses every later fix. Warned, not refused.
if ($PSScriptRoot.TrimEnd('\') -ne 'A:\Zombera\scripts\agents') {
    Write-Trace "[batch] WARNING running the copy in $PSScriptRoot; call A:\Zombera\scripts\agents\Invoke-DeepSeekBatch.ps1, a worktree copy misses later bridge fixes"
}

. (Join-Path $PSScriptRoot 'BridgeProcess.ps1')
. (Join-Path $PSScriptRoot 'TreeDelta.ps1')
. (Join-Path $PSScriptRoot 'OrchGate.ps1')

# Without an explicit -WorkDir a lab task's host gets none, so the bridge uses that task's lab.
# With one, the bridge refuses any task whose lab does not hold it.
$workDirGiven = $PSBoundParameters.ContainsKey('WorkDir')
if ($LabRoot -and -not $workDirGiven) { $WorkDir = $LabRoot }

if (-not (Test-Path $WorkDir)) { throw "work directory does not exist: $WorkDir" }
$WorkDir = (Resolve-Path $WorkDir).Path
if (-not (Test-Path $TasksFile)) { throw "tasks file does not exist: $TasksFile" }

$resolvedDshPatches = @()
if ($null -ne $DshPatch) {
    foreach ($patchPath in $DshPatch) {
        if (-not $patchPath -or -not (Test-Path -LiteralPath $patchPath -PathType Leaf)) { throw "dsh patch file not found: $patchPath" }
        $resolvedDshPatches += (Resolve-Path -LiteralPath $patchPath).Path
    }
}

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
    $own = $entry -isnot [string]
    $taskLab = if ($own -and $entry.labRoot) { [string]$entry.labRoot } else { $LabRoot }
    # A task's own "slot" wins over the batch-level -Slot.
    $taskSlot = if ($own -and $entry.slot) { [string]$entry.slot } else { $Slot }
    $taskMax = $MaxPromptTokens
    if ($own -and $entry.PSObject.Properties['maxPromptTokens'] -and $null -ne $entry.maxPromptTokens) {
        $taskMax = [int]$entry.maxPromptTokens
    }
    # Per-task prompt style and SigMap opt-outs; the bridge's defaults apply when absent.
    $taskStyle = if ($own -and $entry.style) { [string]$entry.style } else { '' }
    $taskSigmap = if ($own -and $entry.sigmap) { [string]$entry.sigmap } else { '' }
    $tasks += [pscustomobject]@{
        id = $id; brief = $brief; scope = $scope; labRoot = $taskLab; slot = $taskSlot
        maxPromptTokens = $taskMax
        style = $taskStyle; sigmap = $taskSigmap
        live = ($own -and $entry.live -eq $true) -or ($Live -and -not $taskLab)
        allowUnity = $AllowUnity -or ($own -and $entry.allowUnity -eq $true)
        allowBlender = $AllowBlender -or ($own -and $entry.allowBlender -eq $true)
        retryEmpty = $RetryEmpty -or ($own -and $entry.retryEmpty -eq $true)
    }
}

if ($tasks.Count -eq 0) { throw 'tasks file contains no tasks' }
# Refused before anything starts, so a batch never runs half of its tasks unguarded.
$undeclared = @($tasks | Where-Object { -not $_.labRoot -and -not $_.live } | ForEach-Object { $_.id })
if ($undeclared) { throw ("refusing to start: task(s) $($undeclared -join ', ') declare neither a lab nor live; give each a ""labRoot"" or ""live"": true, or pass -LabRoot or -Live") }
$both = @($tasks | Where-Object { $_.labRoot -and $_.live } | ForEach-Object { $_.id })
if ($both) { throw ("task(s) $($both -join ', ') declare both a lab and live") }
$dupes = $tasks | Group-Object id | Where-Object { $_.Count -gt 1 }
if ($dupes) { throw ("duplicate task ids: " + (($dupes | ForEach-Object { $_.Name }) -join ', ')) }

# Batch-level holds that apply to every task are refused before any task starts. Per-task slots
# are enforced by each bridge child, so one held task does not stop its siblings.
$orchGate = Resolve-BridgeOrchGate -StateRoot $StateRoot -OrchRoot $OrchRoot
if ($null -ne $orchGate) {
    if ($orchGate.health -ne 'ok') { Exit-OrchHeld 'store' "store=$($orchGate.health)" }
    if ($orchGate.holds.ContainsKey('bridge-launch')) { Exit-OrchHeld 'bridge-launch' ([string]$orchGate.holds['bridge-launch']) }
    if ($AllowBlender -and $orchGate.holds.ContainsKey('blender')) { Exit-OrchHeld 'blender' ([string]$orchGate.holds['blender']) }
    # A global -AllowUnity applies to every task, so a global editor hold refuses the whole batch.
    if ($AllowUnity -and $orchGate.holds.ContainsKey('editor')) { Exit-OrchHeld 'editor' ([string]$orchGate.holds['editor']) }
}

$utf8 = New-Object System.Text.UTF8Encoding($false)
foreach ($t in $tasks) {
    $dir = Join-Path (Join-Path $OutDir 'tasks') $t.id
    $null = New-Item -ItemType Directory -Path $dir -Force
    [System.IO.File]::WriteAllText((Join-Path $dir 'brief.md'), $t.brief, $utf8)
}

$before = Get-TreeSnapshot $WorkDir
Write-Trace "[batch] $($tasks.Count) task(s), max $MaxParallel in parallel, $OutDir"

# --- launch ---------------------------------------------------------------------
function Start-Task($task, $exe, $bridge, $workdir, $timeout, $maxFinal, [int] $attempt = 1) {
    $taskDir = Join-Path (Join-Path $OutDir 'tasks') $task.id
    $briefPath = Join-Path $taskDir 'brief.md'
    $marker = Join-Path $taskDir "start-$attempt.log"
    $args = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $bridge,
              '-TaskFile', $briefPath, '-ResultJson',
              '-TimeoutSec', "$timeout", '-IdleAlarmSec', "$IdleAlarmSec", '-MaxFinalChars', "$maxFinal",
              '-StartCapSec', "$StartCapSec", '-StartRetries', "$StartRetries", '-StartMarker', $marker)
    if ($workDirGiven -or -not $task.labRoot) { $args += @('-WorkDir', $workdir) }
    if ($task.slot) { $args += @('-Slot', $task.slot) }
    if ($task.maxPromptTokens -ge 0) { $args += @('-MaxPromptTokens', "$($task.maxPromptTokens)") }
    if ($resolvedDshPatches.Count) { $args += @('-DshPatch') + $resolvedDshPatches }
    if ($StateRoot) { $args += @('-StateRoot', $StateRoot) }
    if ($OrchRoot) { $args += @('-OrchRoot', $OrchRoot) }
    if ($task.labRoot) { $args += @('-LabRoot', $task.labRoot) }
    if ($task.labRoot -and $ProtectedRoot) { $args += @('-ProtectedRoot', ($ProtectedRoot -join ';')) }
    if ($task.labRoot -and $LabBaseline) { $args += '-LabBaseline' }
    elseif ($task.labRoot) { $args += '-NoLabDigest' }
    foreach ($flag in 'live', 'allowUnity', 'allowBlender', 'retryEmpty') { if ($task.$flag) { $args += ('-' + $flag) } }
    if ($task.style -eq 'none') { $args += '-NoStyle' }
    if ($task.sigmap -eq 'none') { $args += '-NoSigmap' }
    if ($KeepChildren) { $args += '-KeepChildren' }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.Arguments = (($args | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.WorkingDirectory = $workdir
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $null = $proc.Start()
    # A task host has nothing to read, and must not inherit an open stdin from the caller.
    $proc.StandardInput.Close()
    return [pscustomobject]@{
        id = $task.id
        task = $task
        attempt = $attempt
        marker = $marker
        hostReady = $false
        proc = $proc
        outTask = $proc.StandardOutput.ReadToEndAsync()
        errTask = $proc.StandardError.ReadToEndAsync()
        started = Get-Date
        killed = $false
    }
}

# Shares the file for writing, so this poll can never block the host's own append.
function Read-StartMarker([string] $Path) {
    if (-not (Test-Path $Path)) { return '' }
    try {
        $stream = New-Object System.IO.FileStream($Path, 'Open', 'Read', 'ReadWrite')
        try { return (New-Object System.IO.StreamReader($stream)).ReadToEnd() } finally { $stream.Dispose() }
    }
    catch { return '' }
}

# True once the task host has been silent past its cap without launching dsh.
function Test-HostDead($run) {
    if ($HostCapSec -le 0 -or $run.hostReady) { return $false }
    if ((Read-StartMarker $run.marker) -match '(dsh|codex)-launched') { $run.hostReady = $true; return $false }
    return ((Get-Date) - $run.started).TotalSeconds -gt $HostCapSec
}

function Get-TaskText($streamTask) {
    # Bounded: an orphan that inherited this pipe must not stall the whole batch.
    try { if ($streamTask.Wait(3000)) { return $streamTask.Result } } catch { }
    return ''
}

function Complete-Task($run) {
    $stdout = Get-TaskText $run.outTask
    $stderrText = Get-TaskText $run.errTask
    $run.proc.WaitForExit(3000) | Out-Null
    $procExit = if ($run.proc.HasExited) { $run.proc.ExitCode } else { -1 }
    # Dispose blocks on a read still pending, which is what a surviving child causes.
    if ($run.outTask.IsCompleted -and $run.errTask.IsCompleted) { $run.proc.Dispose() }

    $jsonLine = $stdout -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1
    $rec = $null
    if ($jsonLine) { try { $rec = $jsonLine | ConvertFrom-Json } catch { } }

    if (-not $rec) {
        return [ordered]@{
            id = $run.id; ok = $false; exitCode = $procExit; elapsedSec = 0; toolCalls = 0
            filesWritten = @(); final = ''
            errors = @("bridge produced no JSON record: " + $stderrText.Trim())
            sessionId = $null; runDir = $null; peakPromptTokens = 0
        }
    }

    $provider = [string]$rec.provider
    if ([string]::IsNullOrWhiteSpace($provider)) { $provider = 'deepseek' }
    return [ordered]@{
        id           = $run.id
        ok           = [bool]$rec.ok -and -not [bool]$rec.emptyRun
        exitCode     = $rec.exitCode
        provider     = $provider
        style        = $rec.style
        sigmap       = $rec.sigmap
        elapsedSec   = $rec.elapsedSec
        toolCalls    = $rec.toolCalls
        filesWritten = @($rec.filesWritten)
        final        = [string]$rec.final
        sessionId    = $rec.sessionId
        errors       = @($rec.errors)
        runDir       = $rec.runDir
        startHung    = [bool]$rec.startHung
        emptyRun     = [bool]$rec.emptyRun
        emptyRetried = [bool]$rec.emptyRetried
        liveGuard    = $rec.liveGuard
        slotGuard    = $rec.slotGuard
        job          = $rec.job
        labChanges   = $rec.labChanges
        idle         = $rec.idle
        peakPromptTokens = [int]$rec.peakPromptTokens
        budgetStopped = [bool]$rec.budgetStopped
        promptTokensAtStop = [int]$rec.promptTokensAtStop
        stepAtStop   = [int]$rec.stepAtStop
    }
}

# The dead-start record: exit code 2 keeps its meaning, timed out.
function New-DeadHostRecord($run) {
    return [ordered]@{
        id = $run.id; ok = $false; exitCode = 2
        elapsedSec = [math]::Round(((Get-Date) - $run.started).TotalSeconds, 1); toolCalls = 0
        filesWritten = @(); final = ''
        errors = @("dead start: task host did not launch dsh in ${HostCapSec}s on all $($run.attempt) attempt(s)")
        sessionId = $null; runDir = $null; startHung = $true; peakPromptTokens = 0
    }
}

$pending = @($tasks)
$running = New-Object System.Collections.ArrayList
$results = New-Object System.Collections.ArrayList

# A dead start can use its caps before the real run begins, so they extend the
# last-resort kill. The bridge's own -TimeoutSec is still what ends a long run.
$killAfterSec = $TimeoutSec + 30 + ($StartCapSec * ($StartRetries + 1))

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
        if (-not $finished -and (Test-HostDead $run)) {
            $stopped = Stop-ProcessChain $run.proc.Id
            Write-Trace "[batch] start check: $($run.id) host did not launch dsh in ${HostCapSec}s (attempt $($run.attempt)); stopped PIDs $($stopped -join ',')"
            if ($run.attempt -le $StartRetries) {
                [void]$still.Add((Start-Task $run.task $psExe $BridgeScript $WorkDir $TimeoutSec $MaxFinalChars ($run.attempt + 1)))
                continue
            }
            $record = New-DeadHostRecord $run
            [void]$results.Add($record)
            Write-Trace ("[batch] <- {0} FAILED (2) in {1}s, dead start" -f $record.id, $record.elapsedSec)
            continue
        }
        if (-not $finished -and -not $run.killed -and ((Get-Date) - $run.started).TotalSeconds -gt $killAfterSec) {
            $null = Stop-ProcessChain $run.proc.Id
            $run.killed = $true
            $finished = $true
        }
        if ($finished) {
            $record = Complete-Task $run
            if ($run.killed) { $record.ok = $false; $record.errors = @($record.errors) + 'killed by batch timeout' }
            [void]$results.Add($record)
            $status = if ($record.emptyRun) { "FAILED ($($record.exitCode)), empty run" } elseif ($record.ok) { 'ok' } else { "FAILED ($($record.exitCode))" }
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

$changesPath = Join-Path $OutDir 'changes.txt'
$otherPath = Join-Path $OutDir 'changes-other.txt'
$own = @($OutDir) + @($ordered | ForEach-Object { $_.runDir } | Where-Object { $_ })
$named, $other = Split-BatchChanges $before (Get-TreeSnapshot $WorkDir) $touched $own
[System.IO.File]::WriteAllLines($changesPath, [string[]]@($named), $utf8)
[System.IO.File]::WriteAllLines($otherPath, [string[]]@($other), $utf8)

Write-Trace ''
if ($overlaps) {
    Write-Trace '[batch] WARNING overlapping writes:'
    foreach ($o in $overlaps) { Write-Trace ("  {0}  <- {1}" -f $o.Key, (@($o.Value) -join ', ')) }
}
if (-not $before.ok) { Write-Trace "[batch] no working-tree delta: $($before.reason); pass -LabBaseline for a lab diff" }
Write-Trace "[batch] working-tree delta: $(@($named).Count) path(s) named by a task -> $changesPath"
Write-Trace "[batch]                     $(@($other).Count) path(s) no task named (another chat, or a shell command) -> $otherPath"
Write-Trace "[batch] results: $resultsPath"

# stdout: the cheap view. One line per task, nothing else.
foreach ($line in $lines) { [Console]::Out.WriteLine($line) }
exit 0
