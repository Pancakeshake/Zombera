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
    3 bridge/config error (including no -LabRoot or -Live), 4 a guard tripped,
    5 empty run: dsh exited 0 with no final answer (-RetryEmpty launches one with no tool call once more),
    6 held by orch (a hold, a missing/wrong -Slot, or an unhealthy store),
    7 prompt budget stop, only with -StopAtPromptBudget: one call's prompt hit -MaxPromptTokens. Without it the
      run warns and carries on (off by default on a resume; see BridgeBudget.ps1).

    Every run appends one JSON totals line to <repo>\artifacts\agent-bridge\prompt-budget.ndjson,
    where <repo> is the repo this script lives in (a lab's -WorkDir is not used). Set
    ORCH_BRIDGE_PROMPT_LEDGER to override the full path.

    Every run declares where it may write. -LabRoot <folder> is the guarded run: dsh runs in that
    folder and LiveGuard.ps1 watches -ProtectedRoot (';'-separated; default Assets, ProjectSettings,
    Packages, scripts, tools and artifacts of A:\Zombera). -WorkDir, which holds the evidence,
    defaults to the lab, and one outside the lab is refused, as is a lab holding a link out of it.
    The guard stops this run's own chain only for a write it can tie to this run; any other write
    is reported in the record's liveGuard block. -Live is the unguarded run, in -WorkDir.
    A run with neither is refused before anything starts.

    Every run: SlotRules.ps1 trips on a Unity or Blender call unless -AllowUnity / -AllowBlender,
    and dsh runs in a Job Object (BridgeProcess.ps1), so a stop ends everything it started, orphans
    included. Processes still in the job when dsh exits are ended too, and listed in the record's
    job block, unless -KeepChildren. A lab run records the exact diff of the lab by default
    (TreeDelta.ps1) and prints a digest after the answer, unless -NoLabDigest is passed. The
    default baseline is skipped when the lab holds more than -LabDigestMaxFiles files; a skip
    is traced and the digest says the changes were not recorded. -LabBaseline always takes it,
    past the size guard.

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

    # Optional read-only SigMap preamble, appended to the brief and recorded in the run.
    # Omitted, the brief's first non-empty line (Markdown # stripped) is the question.
    [string] $SigmapQuestion,

    [switch] $NoStyle, [switch] $NoSigmap,  # per-run opt-outs: prompt parts, SigMap; style is off by default on a resume

    [string] $WorkDir = (Get-Location).Path,

    [string] $SessionId,

    [switch] $Continue,

    # Headless has no answerer for an approval prompt, so 'ask' fails closed and
    # 'workspace-write' additionally denied shell writes in this repo. Full
    # access is the only mode that runs unattended end to end.
    [ValidateSet('read-only', 'workspace-write', 'danger-full-access')]
    [string] $PermissionMode = 'danger-full-access',

    # The run limit: 24 h, also the most a caller may ask for. Size it to the job anyway.
    [int] $TimeoutSec = 86400,

    # Report-only: a trace line and the record's idle block when dsh has sent no event for this long.
    # Not a kill, because one tool call (a Blender bake) can rightly run silent for hours.
    [int] $IdleAlarmSec = 1800,

    # Seconds dsh gets to produce its first event. 0 turns the start check off.
    # Measured over 1140 runs: median 9 s, slowest 77 s, under load.
    [int] $StartCapSec = 180,

    # Extra launches after a dead start.
    [int] $StartRetries = 1,

    # An empty run with no tool call is launched once more, fresh. emptyRetried in the record says so.
    [switch] $RetryEmpty,

    # Appended with each start-up stage, so the batch runner can see this host is alive.
    [string] $StartMarker,

    # Declares this run lab-only: dsh's working directory, and the guard on -ProtectedRoot.
    [string] $LabRoot,
    [string[]] $ProtectedRoot = @('Assets', 'ProjectSettings', 'Packages', 'scripts', 'tools', 'artifacts' | ForEach-Object { $(if ($env:ORCH_LIVE_REPO_ROOT) { $env:ORCH_LIVE_REPO_ROOT } else { 'A:\Zombera' }) + '\' + $_ }),

    # Declares this run unguarded: no lab, no watcher, writes land wherever the run points.
    [switch] $Live,

    # Slot rules: without these, a Unity or Blender call trips the run.
    [switch] $AllowUnity,
    [switch] $AllowBlender,

    # Orch: the booking that currently holds the editor slot, required with -AllowUnity once a
    # store exists. -StateRoot/-OrchRoot override ORCH_ROOT exactly as the orch CLI does.
    [Alias('Slot')]
    [string] $SlotId,
    [string] $StateRoot,
    [string] $OrchRoot,

    # Leave processes the run started running after dsh exits, instead of ending them.
    [switch] $KeepChildren,

    # Lab runs: commit the lab to a private repo in the run dir first, and record the exact diff after.
    # The default, unless -NoLabDigest; passing it means always take the baseline, past the size guard.
    [switch] $LabBaseline,

    # Lab runs: do not take the lab baseline by default, and do not print the digest.
    [switch] $NoLabDigest,

    # Lab runs: skip the default baseline when the lab holds more than this many files.
    [int] $LabDigestMaxFiles = 20000,

    # Machine-readable single-record output, for the batch fan-out runner. Keeps
    # stdout to one bounded JSON object instead of the full answer.
    [switch] $ResultJson,
    [int] $MaxFinalChars = 600,

    # Prompt-size budget: warn when one call's prompt (input + cache read + cache write)
    # reaches this many tokens; the run continues. -StopAtPromptBudget stops it and exits 7
    # instead. 0 turns it off. -1 (the default) reads ORCH_BRIDGE_MAX_PROMPT, then 150000; a
    # resume (-SessionId or -Continue) defaults to 0 (off), while an explicit value still
    # applies. The ledger is <repo>\artifacts\agent-bridge\prompt-budget.ndjson, or the full
    # path in ORCH_BRIDGE_PROMPT_LEDGER. See BridgeBudget.ps1.
    [int] $MaxPromptTokens = -1,
    [switch] $StopAtPromptBudget,

    # Override only if dsh is not resolvable from PATH.
    [string] $DshEntry,

    # Optional dsh overlay patch list(s), passed as launcher flags. Each must be an existing file.
    [string[]] $DshPatch,

    [string] $Address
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
# One line for the digest and summary; the JSON record keeps the full error.
function Get-LabNotRecordedReason($LabChanges) {
    $line = @(([string]$LabChanges.error -split "`r?`n") | Where-Object { $_.Trim() }) | Select-Object -First 1
    $line = "$line".Trim()
    if (-not $line) { return 'no baseline' }
    if ($line.Length -gt 160) { return $line.Substring(0, 160) }
    return $line
}
# The block printed after a lab run's answer. Takes the plain values, returns the lines.
function Get-LabDigestLines($LabChanges, [int] $Exit, [int] $Tools, $Elapsed, $TotalTokens, $PeakTokens, [int] $Writes, [string] $RunDir) {
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('--- bridge digest')
    $lines.Add("exit $Exit, $Tools tool calls, $Elapsed s, prompt tokens $TotalTokens (peak $PeakTokens)")
    if (-not $LabChanges -or -not $LabChanges.ok) {
        $lines.Add("lab changes: not recorded ($(Get-LabNotRecordedReason $LabChanges))")
    }
    else {
        $bytes = 0
        if ($LabChanges.diff -and (Test-Path -LiteralPath $LabChanges.diff -PathType Leaf)) { $bytes = (Get-Item -LiteralPath $LabChanges.diff).Length }
        $lines.Add("lab changes: $($LabChanges.count), diff $($LabChanges.diff) ($bytes bytes)")
        foreach ($change in @($LabChanges.changes | Select-Object -First 40)) { $lines.Add("  $change") }
        if ($LabChanges.count -gt 40) { $lines.Add("  ... $($LabChanges.count - 40) more in the diff") }
    }
    $lines.Add("live writes seen: $Writes")
    $lines.Add("run: $RunDir")
    return $lines
}
# A worktree carries an old copy of this script, which misses every later fix. Warned, not refused.
if ($PSScriptRoot.TrimEnd('\') -ne 'A:\Zombera\scripts\agents') {
    Write-Trace "[bridge] WARNING running the copy in $PSScriptRoot; call A:\Zombera\scripts\agents\Invoke-DeepSeek.ps1, a worktree copy misses later bridge fixes"
}
if (-not $LabRoot -and -not $Live) {
    Fail 'refusing to start: pass -LabRoot <folder under A:\ZomberaTemp> for a guarded run, or -Live for an unguarded one' 3
}
if ($LabRoot -and $Live) { Fail '-LabRoot and -Live together: a run is either guarded in a lab or live' 3 }
$resolvedDshPatches = @()
if ($null -ne $DshPatch) {
    foreach ($patchPath in $DshPatch) {
        if (-not $patchPath -or -not (Test-Path -LiteralPath $patchPath -PathType Leaf)) { Fail "dsh patch file not found: $patchPath" 3 }
        $resolvedDshPatches += (Resolve-Path -LiteralPath $patchPath).Path
    }
}
if ($TimeoutSec -gt 86400) { Write-Trace "[limit] -TimeoutSec $TimeoutSec capped at the 24 h run limit, 86400"; $TimeoutSec = 86400 }
. (Join-Path $PSScriptRoot 'BridgeProcess.ps1')
. (Join-Path $PSScriptRoot 'SlotRules.ps1')
. (Join-Path $PSScriptRoot 'TreeDelta.ps1')
. (Join-Path $PSScriptRoot 'OrchGate.ps1')
. (Join-Path $PSScriptRoot 'SigmapContext.ps1'); . (Join-Path $PSScriptRoot 'BridgeStyle.ps1')
. (Join-Path $PSScriptRoot 'BridgeBudget.ps1')
if ($Address) {
    . (Join-Path $PSScriptRoot 'BridgeMailbox.ps1')
    if (-not (Test-OrchMailAddress $Address -AllowOrchestrator)) { Fail "invalid -Address: $Address" 3 }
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
# Absolute, because dsh starts in another folder.
$DshEntry = (Resolve-Path $DshEntry).Path
$node = Get-Command node -ErrorAction SilentlyContinue
if (-not $node) { Fail 'node.exe not found on PATH' 3 }

$guard = $null
if ($LabRoot) {
    . (Join-Path $PSScriptRoot 'LiveGuard.ps1')
    $ProtectedRoot = @($ProtectedRoot | ForEach-Object { $_ -split ';' } | Where-Object { $_.Trim() })
    # The default list skips a folder this repo lacks; a folder the caller names must exist.
    if (-not $PSBoundParameters.ContainsKey('ProtectedRoot')) { $ProtectedRoot = @($ProtectedRoot | Where-Object { Test-Path $_ -PathType Container }) }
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

if ($TaskFile -and -not (Test-Path $TaskFile)) { Fail "task file does not exist: $TaskFile" 3 }
$taskText = Get-DeepSeekBriefText -Task $Task -TaskFile $TaskFile
if (-not $taskText) { Fail 'no task supplied; pass -Task "<text>" or -TaskFile <path>' 3 }

# -1 means the environment sets the default; the brief's default is 150000. 0 keeps the run
# unbudgeted, though the totals are still measured. A resume defaults to 0: its context is
# already large, so a budget would warn (or stop, with -StopAtPromptBudget) on its first call.
if ($MaxPromptTokens -lt 0 -and ($SessionId -or $Continue)) { $MaxPromptTokens = 0 }
elseif ($MaxPromptTokens -lt 0) {
    $envBudget = 0
    if ([int]::TryParse("$env:ORCH_BRIDGE_MAX_PROMPT", [ref]$envBudget) -and $envBudget -ge 0) { $MaxPromptTokens = $envBudget }
    else { $MaxPromptTokens = 150000 }
}
$promptBudget = New-PromptBudget $MaxPromptTokens -StopAtPromptBudget:$StopAtPromptBudget

# --- orch gate ------------------------------------------------------------------
# Before the run dir and before dsh: a held launch leaves no evidence directory behind.
$orchGate = Resolve-BridgeOrchGate -StateRoot $StateRoot -OrchRoot $OrchRoot
Assert-BridgeOrchAllow $orchGate $AllowUnity.IsPresent $AllowBlender.IsPresent $SlotId

# --- run directory --------------------------------------------------------------
$bridgeRoot = Join-Path $WorkDir 'artifacts\agent-bridge'
# The process id keeps parallel runs (which start in the same second) from
# sharing a directory and overwriting each other's evidence.
$runDir = Join-Path $bridgeRoot ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runDir -Force
$bridgeMailRoot = if ($Address) { Register-BridgeMailboxRun -StateRoot $StateRoot -Address $Address -RunDir $runDir }
$lastSessionFile = Join-Path $bridgeRoot 'last-session.txt'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$briefRun = Get-BridgeBriefRun -Text $taskText -AgentsRoot $PSScriptRoot -Question $SigmapQuestion -RunDir $runDir -NoStyle:($NoStyle -or $SessionId -or $Continue) -NoSigmap:$NoSigmap
$taskText = [string]$briefRun.Text; $styleName = [string]$briefRun.Style; $sigmapStatus = [string]$briefRun.Sigmap
[System.IO.File]::WriteAllText((Join-Path $runDir 'task.txt'), $taskText, $utf8)

$slot = New-SlotGuard $AllowUnity.IsPresent $AllowBlender.IsPresent
$baseline = $null
$labDigestSkipped = ''
if ($LabRoot) {
    $ownFiles = @($runDir, $(if ($StartMarker) { Split-Path $StartMarker }))
    $guard = New-LiveGuard $LabRoot $ProtectedRoot $runDir $ownFiles
    Start-LiveWatcher $guard (Join-Path $PSScriptRoot 'Watch-LiveWrites.ps1')
    Write-Trace "[live-guard] lab $($guard.labPath), protecting $($guard.protectedPaths -join ', ')"
    if ($LabBaseline) {
        $baseline = New-LabBaseline $dshCwd $runDir $bridgeRoot
        Write-Trace "[lab-baseline] $(if ($baseline.ok) { 'committed' } else { $baseline.error }) in $($baseline.seconds)s"
    }
    elseif (-not $NoLabDigest) {
        if (Test-LabTreeOver $dshCwd $LabDigestMaxFiles @($runDir)) {
            $labDigestSkipped = "skipped: lab over $LabDigestMaxFiles files"
            Write-Trace "[lab-baseline] skipped: lab has more than $LabDigestMaxFiles files; pass -LabBaseline to force"
        }
        else {
            $baseline = New-LabBaseline $dshCwd $runDir $bridgeRoot
            Write-Trace "[lab-baseline] $(if ($baseline.ok) { 'committed' } else { $baseline.error }) in $($baseline.seconds)s"
        }
    }
}

if (-not $SessionId -and $Continue -and (Test-Path $lastSessionFile)) {
    $SessionId = (Get-Content $lastSessionFile -Raw).Trim()
    if ($SessionId) { Write-Trace "[session] resuming $SessionId" }
}

# --- launch ---------------------------------------------------------------------
$dshArgs = @('--profile', 'headless')
foreach ($patchPath in $resolvedDshPatches) { $dshArgs += @('--patch', $patchPath) }
$dshArgs += '--json'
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
    $agentTemp = $(if ($env:ORCH_AGENT_TEMP) { $env:ORCH_AGENT_TEMP } else { 'A:\ZomberaTemp' })
    [void][System.IO.Directory]::CreateDirectory($agentTemp)
    $psi.EnvironmentVariables['TEMP'] = $agentTemp
    $psi.EnvironmentVariables['TMP'] = $agentTemp

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $null = $proc.Start()
    # At once: node spends far longer starting up than this takes, so nothing it starts is missed.
    $job = New-RunJob $proc
    Write-StartStage "dsh-launched node=$($proc.Id)"

    return @{
        proc       = $proc
        job        = $job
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
        $eventsWriter.WriteLine((Add-DeepSeekEventUtc $line))
        [void]$stdoutLines.Append($line).Append("`n")
        if ($guard) { Add-GuardToolEvent $guard $line }
        Add-SlotToolEvent $slot $line
        if (-not $run.sawEvent) {
            $run.sawEvent = $true
            Write-StartStage ('first-event after {0:n1}s' -f ((Get-Date) - $run.startedAt).TotalSeconds)
        }
        $got = $true
        $run.lastEventAt = Get-Date
        $run.idleAlarmed = $false
        $run.lineTask = $run.proc.StandardOutput.ReadLineAsync()
    }
    return $got
}

# One alarm per quiet stretch once dsh has started; an event ends the stretch. Stops nothing.
function Test-DshIdle($run) {
    if ($IdleAlarmSec -le 0 -or -not $run.sawEvent) { return }
    $quiet = ((Get-Date) - $run.lastEventAt).TotalSeconds
    if ($quiet -gt $idle.longestQuietSec) { $idle.longestQuietSec = [math]::Round($quiet) }
    if ($run.idleAlarmed -or $quiet -lt $IdleAlarmSec) { return }
    $run.idleAlarmed = $true
    $idle.alarms++
    Write-Trace ("[idle] ALARM, not stopping the run: no event from dsh for {0:n0} min; still alive, tools may be running" -f ($quiet / 60))
}

# Returns 'exited', 'timeout', 'dead-start', 'live-guard', 'slot-rule' or 'budget'.
function Wait-Dsh($run) {
    while ($true) {
        Close-DshStdin $run
        $got = Read-DshEvents $run
        if ($got) {
            Read-PromptBudgetEvents $promptBudget (Join-Path $runDir 'events.ndjson')
            if ($promptBudget.stopped) { return 'budget' }
        }
        if ($guard -and (Update-LiveGuard $guard)) { return 'live-guard' }
        Update-SlotProcesses $slot $run.job
        if ($slot.tripped) { return 'slot-rule' }
        if ($run.proc.HasExited) { return 'exited' }
        $age = ((Get-Date) - $run.startedAt).TotalSeconds
        if ($StartCapSec -gt 0 -and -not $run.sawEvent -and $age -ge $StartCapSec) { return 'dead-start' }
        Test-DshIdle $run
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

# True when an attempt made no tool call and ended with no answer: the T15 case.
function Test-EmptyAttempt([string] $Text) {
    $answer = ''
    foreach ($line in ($Text -split "`r?`n")) {
        if (-not $line.Trim()) { continue }
        try { $e = $line | ConvertFrom-Json } catch { continue }
        if ($e.type -eq 'tool_call') { return $false }
        if ($e.type -eq 'final') { $answer = "$($e.text)" }
        elseif ($e.type -eq 'text' -and -not $answer) { $answer = "$($e.text)" }
    }
    return (-not "$answer".Trim())
}

$launchedAt = Get-Date
$startAttempts = 0
$emptyRetries = 0
$startHung = $false
$timedOut = $false
$budgetStopped = $false
$stderr = ''
$stopped = @()
$jobReport = [ordered]@{ held = $false; leftover = @(); leftoverEnded = $false }
$idle = [ordered]@{ alarmSec = $IdleAlarmSec; alarms = 0; longestQuietSec = 0 }
while ($true) {
    $startAttempts++
    $attemptFrom = $stdoutLines.Length
    $run = Start-Dsh
    $jobReport.held = [bool]$run.job
    $outcome = Wait-Dsh $run
    if ($outcome -ne 'exited') { $stopped = Stop-RunTree $run.job $run.proc.Id }
    $null = $run.proc.WaitForExit(5000)
    $slot.lastPoll = [datetime]::MinValue
    Update-SlotProcesses $slot $run.job
    if ($outcome -eq 'exited') { Complete-RunJob $run.job $jobReport $KeepChildren.IsPresent }
    if ($run.job) { $run.job.Dispose() }
    $stderr = Complete-DshOutput $run
    $exitCode = if ($run.proc.HasExited) { $run.proc.ExitCode } else { -1 }
    # Dispose blocks on a read still pending, which is what a surviving child causes.
    if ($run.atEnd -and $run.stderrTask.IsCompleted) { $run.proc.Dispose() }

    # An empty run with no tool call gets one fresh launch, without using up the dead-start budget.
    if ($outcome -eq 'exited' -and $exitCode -eq 0 -and $RetryEmpty -and $emptyRetries -lt 1 -and (Test-EmptyAttempt ($stdoutLines.ToString($attemptFrom, $stdoutLines.Length - $attemptFrom)))) {
        $emptyRetries++
        Write-Trace "[empty] attempt ${startAttempts}: dsh exited 0 with no answer and no tool call; launching once more (-RetryEmpty)"
        continue
    }

    if ($outcome -eq 'live-guard') { $guard.stoppedRun = $true; $guard.stoppedPids = $stopped; break }
    if ($outcome -eq 'slot-rule') { if ($guard) { $guard.stoppedPids = $stopped }; break }
    if ($outcome -eq 'budget') { $budgetStopped = $true; break }
    if ($outcome -eq 'timeout') { $timedOut = $true; break }
    if ($outcome -eq 'exited') { break }
    Write-Trace "[start] no event from dsh in ${StartCapSec}s (attempt $startAttempts); stopped PIDs $($stopped -join ',')"
    if (($startAttempts - $emptyRetries) -gt $StartRetries) { $timedOut = $true; $startHung = $true; break }
}
$elapsed = [math]::Round(((Get-Date) - $launchedAt).TotalSeconds, 1)
$eventsWriter.Dispose()
# Catch the lines that only arrived as dsh exited, for the run totals. It must never start a
# stop after the fact (a warn is fine), and it must not overwrite the last text captured at a stop.
if (-not $promptBudget.stopped) {
    if ($promptBudget.mode -eq 'stop') { $promptBudget.enabled = $false }
    Read-PromptBudgetEvents $promptBudget (Join-Path $runDir 'events.ndjson')
}

if ($guard) { Complete-LiveGuard $guard }
$labChanges = if ($baseline) { Get-LabChanges $baseline $runDir }
              elseif ($labDigestSkipped) { [ordered]@{ ok = $false; error = $labDigestSkipped } }
              else { $null }
$stdout = $stdoutLines.ToString()
[System.IO.File]::WriteAllText((Join-Path $runDir 'stderr.txt'), $stderr, $utf8)

# --- summarize ------------------------------------------------------------------
$summary = New-Object System.Collections.Generic.List[string]
$summary.Add("task: $taskText")
$summary.Add("workdir: $WorkDir")
$summary.Add("mode: $PermissionMode")
if ($resolvedDshPatches.Count) { $summary.Add("dsh patches: $($resolvedDshPatches -join '; ')") }
$summary.Add("elapsed: ${elapsed}s")
$summary.Add("exit: $exitCode")
$summary.Add("style=$styleName"); $summary.Add("sigmap=$sigmapStatus")
if ($startAttempts -gt 1) { $summary.Add("start attempts: $startAttempts") }

$finalText = ''
$newSession = $null
$toolCount = 0
$errors = @()
$files = @()
$budgetFiles = @()

foreach ($line in ($stdout -split "`r?`n")) {
    if (-not $line.Trim()) { continue }
    try { $e = $line | ConvertFrom-Json } catch { continue }
    switch ($e.type) {
        'session' { $newSession = $e.sessionId; $summary.Add("session: $($e.sessionId)") }
        'tool_call' {
            $toolCount++
            if ($e.input -and $e.input.file_path) {
                $files += [string]$e.input.file_path
                if ("$($e.tool)" -match '^(write|edit|create)$') { $budgetFiles += [string]$e.input.file_path }
            }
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
# dsh ended its turn cleanly but said nothing: the T15 case, one "thinking" event and final "".
$emptyRun = ($exitCode -eq 0) -and -not $timedOut -and -not $startHung -and -not $finalText.Trim()
if ($emptyRun) { $errors += "empty run: dsh exited 0 with no final answer after $toolCount tool call(s)" }
if ($newSession) { [System.IO.File]::WriteAllText($lastSessionFile, $newSession, $utf8) }
if ($guard -and $guard.tripped) { $errors += "live guard: $($guard.tripTime) $($guard.tripPath) :: $($guard.reason)" }
if ($slot.tripped) { $errors += "slot rules: $($slot.time) $($slot.rule) :: $($slot.detail)" }
if ($jobReport.leftover.Count) { $summary.Add("left running when dsh exited: $($jobReport.leftover -join ', ')$(if ($jobReport.leftoverEnded) { ', ended' })") }
if ($labChanges) { $summary.Add($(if ($labChanges.ok) { "lab changes: $($labChanges.count), diff $($labChanges.diff)" } else { "lab changes: not recorded ($(Get-LabNotRecordedReason $labChanges))" })) }
if ($guard -and $guard.writeCount -gt 0) { $summary.Add("live writes seen: $($guard.writeCount), see live-guard.ndjson") }
foreach ($err in $errors) { $summary.Add("error: $err") }
if ($emptyRetries -gt 0) { $summary.Add("empty retry: attempt 1 had no answer and no tool call, launched once more") }
if ($budgetStopped) { $summary.Add("prompt budget: stopped at step $($promptBudget.stepAtStop) (call $($promptBudget.calls)), prompt $($promptBudget.promptTokensAtStop) >= $MaxPromptTokens") }
if ($promptBudget.warned) { $summary.Add("prompt budget: warn at step $($promptBudget.stepAtWarn) (call $($promptBudget.callAtWarn)), prompt $($promptBudget.promptTokensAtWarn) >= $MaxPromptTokens; not stopped (warn-only; -StopAtPromptBudget stops)") }
$summary.Add("run: $runDir")

[System.IO.File]::WriteAllLines((Join-Path $runDir 'summary.txt'), $summary)
[System.IO.File]::WriteAllText((Join-Path $runDir 'final.txt'), $finalText, $utf8)
if ($budgetStopped) {
    $budgetSession = if ($newSession) { $newSession } else { $SessionId }
    Write-BridgeBudgetStop -Budget $promptBudget -RunDir $runDir -LabChanges $labChanges -SessionId $budgetSession -Files $budgetFiles
}
if ($promptBudget.warned) {
    Write-Trace "[budget] prompt budget: warn at step $($promptBudget.stepAtWarn) (call $($promptBudget.callAtWarn)), prompt $($promptBudget.promptTokensAtWarn) >= $MaxPromptTokens; not stopped (warn-only; -StopAtPromptBudget stops)"
}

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
elseif ($budgetStopped) {
    Write-Trace "bridge: prompt budget $MaxPromptTokens reached at step $($promptBudget.stepAtStop) (prompt $($promptBudget.promptTokensAtStop)); stopped PIDs $($stopped -join ','); split the rest into a new run, resuming this session keeps the large context"
    $finalExit = 7
}
elseif ($exitCode -ne 0) {
    $tail = (($stderr -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 3) -join ' / ')
    Write-Trace "bridge: dsh exited $exitCode :: $tail"
    $finalExit = 1
}
elseif ($emptyRun) {
    if ($toolCount -eq 0) {
        Write-Trace "bridge: empty run: dsh exited 0 with no answer and no tool call after ${elapsed}s; nothing ran, so send the same task again (or -RetryEmpty)"
    }
    else {
        Write-Trace "bridge: empty run: dsh exited 0 after $toolCount tool call(s) but gave no answer; check what it changed, then -Continue"
    }
    $finalExit = 5
}

if ($guard -and $guard.tripped) {
    Write-Trace "bridge: lab-only guard tripped; stopped PIDs $($guard.stoppedPids -join ','); check live for what it wrote"
    $finalExit = 4
}
if ($slot.tripped) {
    Write-Trace "bridge: slot rules tripped ($($slot.rule)); stopped PIDs $($stopped -join ',')"
    $finalExit = 4
}

$ledgerPath = Get-PromptBudgetLedgerPath -AgentsRoot $PSScriptRoot -Override $env:ORCH_BRIDGE_PROMPT_LEDGER
$ledgerError = Write-PromptBudgetLedger -Path $ledgerPath -Budget $promptBudget -RunDir $runDir -ExitCode $finalExit -Resume ([bool]($SessionId -or $Continue))
if ($ledgerError) { Write-Trace "prompt budget ledger: $ledgerError" }

if ($Address) {
    $mailSessionId = if ($newSession) { $newSession } else { $SessionId }
    Complete-BridgeMailboxRun -Root $bridgeMailRoot -Address $Address -RunDir $runDir -SessionId $mailSessionId -LabRoot $LabRoot -WorkDir $WorkDir -TaskFile $TaskFile -ExitCode $finalExit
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
        emptyRun      = [bool]$emptyRun
        emptyRetried  = ($emptyRetries -gt 0)
        elapsedSec    = $elapsed
        sessionId     = $newSession; style = $styleName; sigmap = $sigmapStatus
        toolCalls     = $toolCount
        filesWritten  = @($relativeFiles)
        final         = $bounded
        errors        = @($errors)
        runDir        = $runDir
        slotGuard     = Get-SlotReport $slot
        job           = $jobReport
        idle          = $idle
        peakPromptTokens = [int]$promptBudget.peak
        promptCalls   = [int]$promptBudget.calls
        totalPromptTokens = [long]$promptBudget.total
    }
    if ($budgetStopped) {
        $record['budgetStopped'] = $true
        $record['promptTokensAtStop'] = [int]$promptBudget.promptTokensAtStop
        $record['stepAtStop'] = [int]$promptBudget.stepAtStop
    }
    if ($promptBudget.warned) {
        $record['budgetWarned'] = $true
        $record['promptTokensAtWarn'] = [int]$promptBudget.promptTokensAtWarn
        $record['stepAtWarn'] = [int]$promptBudget.stepAtWarn
    }
    if ($guard) { $record['liveGuard'] = Get-LiveGuardReport $guard }
    if ($labChanges) { $record['labChanges'] = $labChanges }
    [Console]::Out.WriteLine(($record | ConvertTo-Json -Compress -Depth 5))
    exit $finalExit
}
[Console]::Out.WriteLine($finalText)
if ($LabRoot -and -not $NoLabDigest -and -not $ResultJson) {
    foreach ($line in (Get-LabDigestLines $labChanges $finalExit $toolCount $elapsed $promptBudget.total $promptBudget.peak $guard.writeCount $runDir)) {
        [Console]::Out.WriteLine($line)
    }
}
exit $finalExit
