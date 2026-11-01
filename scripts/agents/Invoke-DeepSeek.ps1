<#
.SYNOPSIS
    Hand one implementation task to DeepSeek Harness and return its answer.

.DESCRIPTION
    The bridge primitive for "Claude Code orchestrates, DeepSeek implements".

    Runs `dsh --profile headless --json` as a child process, feeds the task on
    stdin (so no command-line quoting can corrupt a multi-line prompt), and
    turns the newline-delimited event stream into:

        stdout  the final answer, nothing else
        stderr  a compact trace: session id, each tool call, duration, run dir

    Every run leaves its evidence under artifacts/agent-bridge/<stamp>/:
        task.txt       the task exactly as sent
        events.ndjson  the raw --json stream, written as it arrives
        stderr.txt     dsh diagnostics (reasoning deltas)
        final.txt      the answer
        summary.txt    the human-readable trace

    Start check: a dsh that has produced no event within -StartCapSec is dead.
    Its process chain is stopped by PID and it is launched again, up to
    -StartRetries times. Once the first event has arrived the check is over, and
    only -TimeoutSec applies, so a long quiet run is never touched.

    Do not name a variable `$input` anywhere in this script, even in code that
    never runs. In a [CmdletBinding()] script PowerShell then reads stdin to
    end-of-file before running the first line, so a caller whose stdin stays
    open hangs here with no run dir.

    Exit codes: 0 answered, 1 dsh failed, 2 timed out (including a dead start),
    3 bridge/config error, 4 lab-only guard tripped.

    Lab-only: with -LabRoot, dsh runs in that folder and LiveGuard.ps1 watches -ProtectedRoot.
    -WorkDir, which holds the evidence, defaults to the lab, and one outside the lab is refused.
    It stops this run's own chain only for a write it can tie to this run; any other write is
    reported in the record's liveGuard block. See LiveGuard.ps1.

.PARAMETER Task
    The task text. Everything not bound to a named parameter is joined with
    spaces, so both quoted and unquoted forms work.

.PARAMETER Continue
    Resume the session of the most recent run in this workspace, so the
    implementer keeps the context it built (files read, commands run).

.EXAMPLE
    .\Invoke-DeepSeek.ps1 "Add a NullReferenceException guard to PlayerSpawner.Spawn"

.EXAMPLE
    .\Invoke-DeepSeek.ps1 -Continue "Now run unity recompile and fix the errors"
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0, ValueFromRemainingArguments = $true)]
    [string[]] $Task,

    # Preferred for real briefs: a path to a markdown file holding the task.
    # Immune to command-line quoting, and the brief stays reviewable on disk.
    [string] $TaskFile,

    [string] $WorkDir = (Get-Location).Path,

    [string] $SessionId,

    [switch] $Continue,

    # Headless has no answerer for an approval prompt, so 'ask' fails closed and
    # 'workspace-write' additionally denied shell writes in this repo. Full
    # access is the only mode that runs unattended end to end.
    [ValidateSet('read-only', 'workspace-write', 'danger-full-access')]
    [string] $PermissionMode = 'danger-full-access',

    [int] $TimeoutSec = 1200,

    # Seconds dsh gets to produce its first event. 0 turns the start check off.
    # Measured over 1140 runs: median 9 s, slowest 77 s, under load.
    [int] $StartCapSec = 180,

    # Extra launches after a dead start.
    [int] $StartRetries = 1,

    # Appended with each start-up stage, so the batch runner can see this host is alive.
    [string] $StartMarker,

    # Declares this run lab-only: dsh's working directory, and the guard on -ProtectedRoot.
    [string] $LabRoot,
    [string] $ProtectedRoot = 'A:\Zombera\Assets',

    # Machine-readable single-record output, for the batch fan-out runner. Keeps
    # stdout to one bounded JSON object instead of the full answer.
    [switch] $ResultJson,
    [int] $MaxFinalChars = 600,

    # Override only if dsh is not resolvable from PATH.
    [string] $DshEntry
)

$ErrorActionPreference = 'Stop'

function Write-StartStage([string] $Stage) {
    if (-not $StartMarker) { return }
    # Retried, because a lost stage would make the batch runner stop a healthy host.
    for ($try = 0; $try -lt 40; $try++) {
        try {
            [System.IO.File]::AppendAllText($StartMarker, ("{0:o} {1} pid={2}`r`n" -f (Get-Date), $Stage, $PID))
            return
        }
        catch { Start-Sleep -Milliseconds 50 }
    }
}

Write-StartStage 'script-body'

function Write-Trace([string] $Message) {
    [Console]::Error.WriteLine($Message)
}

function Fail([string] $Message, [int] $Code) {
    Write-Trace "bridge: $Message"
    exit $Code
}

function Quote-Arg([string] $Value) {
    if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }
    return $Value
}

# Stops a process and everything it started, children first, by PID only: the
# user may have their own node, dsh web or blender running. A child older than
# its parent is a reused PID, not a child. Same function in Invoke-DeepSeekBatch.ps1.
function Stop-ProcessChain([int] $RootPid) {
    $all = @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)
    $root = $all | Where-Object { $_.ProcessId -eq $RootPid } | Select-Object -First 1
    if (-not $root) { return @() }
    $chain = New-Object System.Collections.ArrayList
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($root)
    while ($queue.Count -gt 0) {
        $parent = $queue.Dequeue()
        [void]$chain.Add([int]$parent.ProcessId)
        foreach ($p in $all) {
            if ($p.ParentProcessId -eq $parent.ProcessId -and $p.CreationDate -ge $parent.CreationDate) { $queue.Enqueue($p) }
        }
    }
    $chain.Reverse()
    foreach ($id in $chain) {
        try { Stop-Process -Id $id -Force -ErrorAction SilentlyContinue } catch { }
    }
    return @($chain)
}

# --- resolve the dsh entry point ------------------------------------------------
# The PATH entry is a .ps1 shim; a child process cannot run a script, so resolve
# the node entry the shim would have launched.
if (-not $DshEntry) {
    $shim = Get-Command dsh -ErrorAction SilentlyContinue
    if ($shim) {
        $shimDir = Split-Path $shim.Source
        # npx layout (shim in node_modules\.bin) first, then a global install
        # (shim beside node_modules).
        $candidates = @(
            (Join-Path $shimDir '..\@deepseek-ai\dsh\lib\bin.js'),
            (Join-Path $shimDir 'node_modules\@deepseek-ai\dsh\lib\bin.js')
        )
        foreach ($candidate in $candidates) {
            if (Test-Path $candidate) { $DshEntry = (Resolve-Path $candidate).Path; break }
        }
    }
}
if (-not $DshEntry -or -not (Test-Path $DshEntry)) {
    Fail 'cannot locate the dsh entry point; pass -DshEntry <path to @deepseek-ai/dsh/lib/bin.js>' 3
}

$node = Get-Command node -ErrorAction SilentlyContinue
if (-not $node) { Fail 'node.exe not found on PATH' 3 }

$guard = $null
if ($LabRoot) {
    . (Join-Path $PSScriptRoot 'LiveGuard.ps1')
    $labProblem = Get-LabRootProblem $LabRoot $ProtectedRoot
    if ($labProblem) { Fail $labProblem 3 }
    # The default is the caller's folder, which for most callers is live.
    if (-not $PSBoundParameters.ContainsKey('WorkDir')) { $WorkDir = $LabRoot }
}

if (-not (Test-Path $WorkDir)) { Fail "work directory does not exist: $WorkDir" 3 }
$WorkDir = (Resolve-Path $WorkDir).Path

$dshCwd = $WorkDir
if ($LabRoot) {
    $workProblem = Get-WorkDirProblem $WorkDir $LabRoot
    if ($workProblem) { Fail $workProblem 3 }
    $dshCwd = (Resolve-Path $LabRoot).Path
}

if ($TaskFile) {
    if (-not (Test-Path $TaskFile)) { Fail "task file does not exist: $TaskFile" 3 }
    $taskText = (Get-Content $TaskFile -Raw).Trim()
}
else {
    $taskText = ($Task -join ' ').Trim()
}
if (-not $taskText) { Fail 'no task supplied; pass -Task "<text>" or -TaskFile <path>' 3 }

# --- run directory --------------------------------------------------------------
$bridgeRoot = Join-Path $WorkDir 'artifacts\agent-bridge'
# The process id keeps parallel runs (which start in the same second) from
# sharing a directory and overwriting each other's evidence.
$runDir = Join-Path $bridgeRoot ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runDir -Force
$lastSessionFile = Join-Path $bridgeRoot 'last-session.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText((Join-Path $runDir 'task.txt'), $taskText, $utf8)

if ($LabRoot) {
    $guard = New-LiveGuard $LabRoot $ProtectedRoot $runDir
    Start-LiveWatcher $guard (Join-Path $PSScriptRoot 'Watch-LiveWrites.ps1')
    Write-Trace "[live-guard] lab $($guard.labPath), protecting $($guard.protectedPath)"
}

if (-not $SessionId -and $Continue -and (Test-Path $lastSessionFile)) {
    $SessionId = (Get-Content $lastSessionFile -Raw).Trim()
    if ($SessionId) { Write-Trace "[session] resuming $SessionId" }
}

# --- launch ---------------------------------------------------------------------
$dshArgs = @('--profile', 'headless', '--json')
if ($SessionId) { $dshArgs += @('--session-id', $SessionId) }

Write-Trace "[mode] $PermissionMode"

$eventsWriter = New-Object System.IO.StreamWriter((Join-Path $runDir 'events.ndjson'), $false, $utf8)
$eventsWriter.NewLine = "`n"
$eventsWriter.AutoFlush = $true
$stdoutLines = New-Object System.Text.StringBuilder

function Start-Dsh {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $node.Source
    $psi.Arguments = ((@($DshEntry) + $dshArgs) | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $dshCwd
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.EnvironmentVariables['DSH_PERMISSION_MODE'] = $PermissionMode
    # Agent temp lives on A:. dsh snapshots and child compiles filled C: through %TEMP%.
    $agentTemp = 'A:\ZomberaTemp'
    [void][System.IO.Directory]::CreateDirectory($agentTemp)
    $psi.EnvironmentVariables['TEMP'] = $agentTemp
    $psi.EnvironmentVariables['TMP'] = $agentTemp

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $null = $proc.Start()
    Write-StartStage "dsh-launched node=$($proc.Id)"

    return @{
        proc       = $proc
        startedAt  = Get-Date
        lineTask   = $proc.StandardOutput.ReadLineAsync()
        stderrTask = $proc.StandardError.ReadToEndAsync()
        # Async, because a dsh that never reads stdin must not stall the checks below.
        stdinTask  = $proc.StandardInput.WriteAsync($taskText)
        stdinOpen  = $true
        sawEvent   = $false
        atEnd      = $false
    }
}

function Close-DshStdin($run) {
    if (-not $run.stdinOpen -or -not $run.stdinTask.IsCompleted) { return }
    # A process that exits before reading stdin has already failed; the exit
    # code and stderr below are the real diagnosis.
    try { $run.proc.StandardInput.Close() } catch { }
    $run.stdinOpen = $false
}

# Takes every line already read. Returns whether any arrived.
function Read-DshEvents($run) {
    $got = $false
    while (-not $run.atEnd -and $run.lineTask.IsCompleted) {
        $line = $null
        try { $line = $run.lineTask.GetAwaiter().GetResult() } catch { }
        if ($null -eq $line) { $run.atEnd = $true; break }
        $eventsWriter.WriteLine($line)
        [void]$stdoutLines.Append($line).Append("`n")
        if ($guard) { Add-GuardToolEvent $guard $line }
        if (-not $run.sawEvent) {
            $run.sawEvent = $true
            Write-StartStage ('first-event after {0:n1}s' -f ((Get-Date) - $run.startedAt).TotalSeconds)
        }
        $got = $true
        $run.lineTask = $run.proc.StandardOutput.ReadLineAsync()
    }
    return $got
}

# Returns 'exited', 'timeout', 'dead-start' or 'live-guard'.
function Wait-Dsh($run) {
    while ($true) {
        Close-DshStdin $run
        $got = Read-DshEvents $run
        if ($guard -and (Update-LiveGuard $guard)) { return 'live-guard' }
        if ($run.proc.HasExited) { return 'exited' }
        $age = ((Get-Date) - $run.startedAt).TotalSeconds
        if ($StartCapSec -gt 0 -and -not $run.sawEvent -and $age -ge $StartCapSec) { return 'dead-start' }
        if ($age -ge $TimeoutSec) { return 'timeout' }
        if (-not $got) { Start-Sleep -Milliseconds 100 }
    }
}

# A child of dsh can outlive it and hold its pipes open forever, so reading to
# end-of-file is bounded: give up after 5 s with nothing new.
function Complete-DshOutput($run) {
    $lastData = Get-Date
    while (-not $run.atEnd -and ((Get-Date) - $lastData).TotalSeconds -lt 5) {
        if (Read-DshEvents $run) { $lastData = Get-Date } else { Start-Sleep -Milliseconds 50 }
    }
    try { if ($run.stderrTask.Wait(3000)) { return $run.stderrTask.Result } } catch { }
    return ''
}

$launchedAt = Get-Date
$startAttempts = 0
$startHung = $false
$timedOut = $false
$stderr = ''
$stopped = @()
while ($true) {
    $startAttempts++
    $run = Start-Dsh
    $outcome = Wait-Dsh $run
    if ($outcome -ne 'exited') { $stopped = Stop-ProcessChain $run.proc.Id }
    $null = $run.proc.WaitForExit(5000)
    $stderr = Complete-DshOutput $run
    $exitCode = if ($run.proc.HasExited) { $run.proc.ExitCode } else { -1 }
    # Dispose blocks on a read still pending, which is what a surviving child causes.
    if ($run.atEnd -and $run.stderrTask.IsCompleted) { $run.proc.Dispose() }

    if ($outcome -eq 'live-guard') { $guard.stoppedRun = $true; $guard.stoppedPids = $stopped; break }
    if ($outcome -eq 'timeout') { $timedOut = $true; break }
    if ($outcome -eq 'exited') { break }
    Write-Trace "[start] no event from dsh in ${StartCapSec}s (attempt $startAttempts); stopped PIDs $($stopped -join ',')"
    if ($startAttempts -gt $StartRetries) { $timedOut = $true; $startHung = $true; break }
}
$elapsed = [math]::Round(((Get-Date) - $launchedAt).TotalSeconds, 1)
$eventsWriter.Dispose()

if ($guard) { Complete-LiveGuard $guard }
$stdout = $stdoutLines.ToString()
[System.IO.File]::WriteAllText((Join-Path $runDir 'stderr.txt'), $stderr, $utf8)

# --- summarize ------------------------------------------------------------------
$summary = New-Object System.Collections.Generic.List[string]
$summary.Add("task: $taskText")
$summary.Add("workdir: $WorkDir")
$summary.Add("mode: $PermissionMode")
$summary.Add("elapsed: ${elapsed}s")
$summary.Add("exit: $exitCode")
if ($startAttempts -gt 1) { $summary.Add("start attempts: $startAttempts") }

$finalText = ''
$newSession = $null
$toolCount = 0
$errors = @()
$files = @()

foreach ($line in ($stdout -split "`r?`n")) {
    if (-not $line.Trim()) { continue }
    try { $e = $line | ConvertFrom-Json } catch { continue }
    switch ($e.type) {
        'session' { $newSession = $e.sessionId; $summary.Add("session: $($e.sessionId)") }
        'tool_call' {
            $toolCount++
            if ($e.input -and $e.input.file_path) { $files += [string]$e.input.file_path }
            $toolArgs = ''
            if ($e.input) { $toolArgs = ($e.input | ConvertTo-Json -Compress -Depth 3) }
            if ($toolArgs.Length -gt 160) { $toolArgs = $toolArgs.Substring(0, 160) + '...' }
            $summary.Add("[$toolCount] $($e.tool) $toolArgs")
        }
        'error' { $errors += "$($e.message)" }
        'final' { $finalText = "$($e.text)" }
        'text' { if (-not $finalText) { $finalText = "$($e.text)" } }
    }
}

if ($startHung) { $errors += "dead start: no event from dsh in ${StartCapSec}s on all $startAttempts attempt(s)" }
if ($newSession) { [System.IO.File]::WriteAllText($lastSessionFile, $newSession, $utf8) }
if ($guard -and $guard.tripped) { $errors += "live guard: $($guard.tripTime) $($guard.tripPath) :: $($guard.reason)" }
if ($guard -and $guard.writeCount -gt 0) { $summary.Add("live writes seen: $($guard.writeCount), see live-guard.ndjson") }
foreach ($err in $errors) { $summary.Add("error: $err") }
$summary.Add("run: $runDir")

[System.IO.File]::WriteAllLines((Join-Path $runDir 'summary.txt'), $summary)
[System.IO.File]::WriteAllText((Join-Path $runDir 'final.txt'), $finalText, $utf8)

# Progress to stderr so stdout stays a clean answer for the caller to capture.
foreach ($line in $summary) {
    if ($line -like 'task:*') { continue }
    Write-Trace $line
}

$finalExit = 0
if ($startHung) {
    Write-Trace "bridge: dsh never started after $startAttempts attempt(s); nothing ran, so send the same task again"
    $finalExit = 2
}
elseif ($timedOut) {
    Write-Trace "bridge: timed out after ${TimeoutSec}s; stopped PIDs $($stopped -join ','); resume with -Continue"
    $finalExit = 2
}
elseif ($exitCode -ne 0) {
    $tail = (($stderr -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 3) -join ' / ')
    Write-Trace "bridge: dsh exited $exitCode :: $tail"
    $finalExit = 1
}

if ($guard -and $guard.tripped) {
    Write-Trace "bridge: lab-only guard tripped; stopped PIDs $($guard.stoppedPids -join ','); check live for what it wrote"
    $finalExit = 4
}

if ($ResultJson) {
    # Relative, forward-slash paths so the orchestrator can match them against
    # git output without re-deriving the workspace prefix.
    $relativeFiles = @()
    foreach ($f in ($files | Select-Object -Unique)) {
        $r = $f
        if ($r.StartsWith($WorkDir, [System.StringComparison]::OrdinalIgnoreCase)) {
            $r = $r.Substring($WorkDir.Length).TrimStart('\', '/')
        }
        $relativeFiles += ($r -replace '\\', '/')
    }

    $bounded = $finalText
    if ($bounded.Length -gt $MaxFinalChars) { $bounded = $bounded.Substring(0, $MaxFinalChars) + '...' }

    $record = [ordered]@{
        ok            = ($finalExit -eq 0)
        exitCode      = $finalExit
        timedOut      = [bool]$timedOut
        startHung     = [bool]$startHung
        startAttempts = $startAttempts
        elapsedSec    = $elapsed
        sessionId     = $newSession
        toolCalls     = $toolCount
        filesWritten  = @($relativeFiles)
        final         = $bounded
        errors        = @($errors)
        runDir        = $runDir
    }
    if ($guard) { $record['liveGuard'] = Get-LiveGuardReport $guard }
    [Console]::Out.WriteLine(($record | ConvertTo-Json -Compress -Depth 5))
    exit $finalExit
}

[Console]::Out.WriteLine($finalText)
exit $finalExit
