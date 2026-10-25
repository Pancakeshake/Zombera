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
        events.ndjson  the raw --json stream
        stderr.txt     dsh diagnostics (reasoning deltas)
        final.txt      the answer
        summary.txt    the human-readable trace

    Exit codes: 0 answered, 1 dsh failed, 2 timed out, 3 bridge/config error.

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

    # Machine-readable single-record output, for the batch fan-out runner. Keeps
    # stdout to one bounded JSON object instead of the full answer.
    [switch] $ResultJson,
    [int] $MaxFinalChars = 600,

    # Override only if dsh is not resolvable from PATH.
    [string] $DshEntry
)

$ErrorActionPreference = 'Stop'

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

if (-not (Test-Path $WorkDir)) { Fail "work directory does not exist: $WorkDir" 3 }
$WorkDir = (Resolve-Path $WorkDir).Path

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

if (-not $SessionId -and $Continue -and (Test-Path $lastSessionFile)) {
    $SessionId = (Get-Content $lastSessionFile -Raw).Trim()
    if ($SessionId) { Write-Trace "[session] resuming $SessionId" }
}

# --- launch ---------------------------------------------------------------------
$dshArgs = @('--profile', 'headless', '--json')
if ($SessionId) { $dshArgs += @('--session-id', $SessionId) }

$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $node.Source
$psi.Arguments = ((@($DshEntry) + $dshArgs) | ForEach-Object { Quote-Arg $_ }) -join ' '
$psi.WorkingDirectory = $WorkDir
$psi.UseShellExecute = $false
$psi.CreateNoWindow = $true
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.EnvironmentVariables['DSH_PERMISSION_MODE'] = $PermissionMode

Write-Trace "[mode] $PermissionMode"

$proc = New-Object System.Diagnostics.Process
$proc.StartInfo = $psi
$null = $proc.Start()

$stdoutTask = $proc.StandardOutput.ReadToEndAsync()
$stderrTask = $proc.StandardError.ReadToEndAsync()

$launchedAt = Get-Date
try {
    $proc.StandardInput.Write($taskText)
    $proc.StandardInput.Close()
}
catch {
    # A process that exits before reading stdin has already failed; the exit
    # code and stderr below are the real diagnosis.
}

$timedOut = -not $proc.WaitForExit($TimeoutSec * 1000)
if ($timedOut) {
    try { $proc.Kill() } catch { }
}
$proc.WaitForExit()

try { $stdout = $stdoutTask.GetAwaiter().GetResult() } catch { $stdout = '' }
try { $stderr = $stderrTask.GetAwaiter().GetResult() } catch { $stderr = '' }
$exitCode = $proc.ExitCode
$elapsed = [math]::Round(((Get-Date) - $launchedAt).TotalSeconds, 1)
$proc.Dispose()

$eventsFile = Join-Path $runDir 'events.ndjson'
[System.IO.File]::WriteAllText($eventsFile, $stdout, $utf8)
[System.IO.File]::WriteAllText((Join-Path $runDir 'stderr.txt'), $stderr, $utf8)
[System.IO.File]::WriteAllText((Join-Path $runDir 'task.txt'), $taskText, $utf8)

# --- summarize ------------------------------------------------------------------
$summary = New-Object System.Collections.Generic.List[string]
$summary.Add("task: $taskText")
$summary.Add("workdir: $WorkDir")
$summary.Add("mode: $PermissionMode")
$summary.Add("elapsed: ${elapsed}s")
$summary.Add("exit: $exitCode")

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
            $input = ''
            if ($e.input) { $input = ($e.input | ConvertTo-Json -Compress -Depth 3) }
            if ($input.Length -gt 160) { $input = $input.Substring(0, 160) + '...' }
            $summary.Add("[$toolCount] $($e.tool) $input")
        }
        'error' { $errors += "$($e.message)" }
        'final' { $finalText = "$($e.text)" }
        'text' { if (-not $finalText) { $finalText = "$($e.text)" } }
    }
}

if ($newSession) { [System.IO.File]::WriteAllText($lastSessionFile, $newSession, $utf8) }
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
if ($timedOut) {
    Write-Trace "bridge: timed out after ${TimeoutSec}s; resume with -Continue"
    $finalExit = 2
}
elseif ($exitCode -ne 0) {
    $tail = (($stderr -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 3) -join ' / ')
    Write-Trace "bridge: dsh exited $exitCode :: $tail"
    $finalExit = 1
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
        ok           = ($finalExit -eq 0)
        exitCode     = $finalExit
        timedOut     = [bool]$timedOut
        elapsedSec   = $elapsed
        sessionId    = $newSession
        toolCalls    = $toolCount
        filesWritten = @($relativeFiles)
        final        = $bounded
        errors       = @($errors)
        runDir       = $runDir
    }
    [Console]::Out.WriteLine(($record | ConvertTo-Json -Compress -Depth 5))
    exit $finalExit
}

[Console]::Out.WriteLine($finalText)
exit $finalExit
