<#
.SYNOPSIS
    Hand one implementation task to a headless Codex run and return its answer.
.DESCRIPTION
    The Codex twin of Invoke-DeepSeek.ps1: same parameters, stdout/stderr split, run-dir
    layout and exit codes (0 ok, 1 failed, 2 timeout/dead start, 3 config, 4 guard,
    5 empty, 6 orch hold). Runs `codex exec --json` with the brief on stdin, maps the
    JSONL to the machine record, and reuses the shared Job Object, process-tree, live
    guard, slot, orch gate, TreeDelta and mailbox helpers. Never reads auth.json.
.EXAMPLE
    .\Invoke-Codex.ps1 -TaskFile brief.md -LabRoot A:\ZomberaTemp\my-lab -ResultJson
#>
[CmdletBinding()]
param(
    [Parameter(Position = 0, ValueFromRemainingArguments = $true)]
    [string[]] $Task,
    [string] $TaskFile,
    [string] $SigmapQuestion,
    [switch] $NoSigmap,
    [string] $WorkDir = (Get-Location).Path,
    [string] $SessionId,
    [switch] $Continue,
    [ValidateSet('read-only', 'workspace-write', 'danger-full-access')]
    [string] $PermissionMode = 'danger-full-access',
    [ValidateSet('mechanical', 'design')]
    [string] $Tier = 'mechanical',
    [string] $Model = '',
    [ValidateSet('', 'low', 'medium', 'high', 'xhigh', 'max', 'ultra')]
    [string] $ReasoningEffort = '',
    [string[]] $Image = @(),
    [ValidateSet('orchestrator', 'worker')]
    [string] $Role = 'orchestrator',
    [string] $ProfileId = '',
    [int] $TimeoutSec = 86400,
    [int] $IdleAlarmSec = 1800,
    [int] $StartCapSec = 180,
    [int] $StartRetries = 1,
    [switch] $RetryEmpty,
    [string] $StartMarker,
    [string] $LabRoot,
    [string[]] $ProtectedRoot = @('Assets', 'ProjectSettings', 'Packages', 'scripts', 'tools', 'artifacts' | ForEach-Object { $(if ($env:ORCH_LIVE_REPO_ROOT) { $env:ORCH_LIVE_REPO_ROOT } else { 'A:\Zombera' }) + '\' + $_ }),
    [switch] $Live,
    [switch] $AllowUnity,
    [switch] $AllowBlender,
    [Alias('Slot')]
    [string] $SlotId,
    [string] $StateRoot,
    [string] $OrchRoot,
    [switch] $KeepChildren,
    [switch] $LabBaseline,
    [switch] $ResultJson,
    [int] $MaxFinalChars = 600,
    [string] $CodexEntry,
    [string] $Address
)
$ErrorActionPreference = 'Stop'
function Write-StartStage([string] $Stage) {
    if (-not $StartMarker) { return }
    for ($try = 0; $try -lt 40; $try++) {
        try {
            [IO.File]::AppendAllText($StartMarker, ("{0:o} {1} pid={2}`r`n" -f (Get-Date), $Stage, $PID))
            return
        } catch { Start-Sleep -Milliseconds 50 }
    }
}
Write-StartStage 'script-body'
function Write-Trace([string] $Message) { [Console]::Error.WriteLine($Message) }
function Fail([string] $Message, [int] $Code) { Write-Trace "codex-bridge: $Message"; exit $Code }
# The default SigMap question is the brief's first non-empty line with '#' stripped.
function Get-CodexSigmapQuestion([string] $BriefText) {
    foreach ($line in @(([string]$BriefText) -split "`r?`n")) {
        $trimmed = $line.Trim()
        if (-not $trimmed) { continue }
        return ($trimmed.TrimStart('#').Trim())
    }
    return ''
}
if ($PSScriptRoot.TrimEnd('\') -ne 'A:\Zombera\scripts\agents') {
    Write-Trace "[codex-bridge] WARNING running the copy in $PSScriptRoot; land it on live after review"
}
if (-not $LabRoot -and -not $Live) {
    Fail 'refusing to start: pass -LabRoot <folder under A:\ZomberaTemp> for a guarded run, or -Live for an unguarded one' 3
}
if ($LabRoot -and $Live) { Fail '-LabRoot and -Live together: a run is either guarded in a lab or live' 3 }
if ($TimeoutSec -gt 86400) { Write-Trace "[limit] -TimeoutSec $TimeoutSec capped at the 24 h run limit, 86400"; $TimeoutSec = 86400 }
. (Join-Path $PSScriptRoot 'BridgeProcess.ps1')
. (Join-Path $PSScriptRoot 'SlotRules.ps1')
. (Join-Path $PSScriptRoot 'TreeDelta.ps1')
. (Join-Path $PSScriptRoot 'OrchGate.ps1')
. (Join-Path $PSScriptRoot 'SigmapContext.ps1')
. (Join-Path $PSScriptRoot 'CodexEvents.ps1')
. (Join-Path $PSScriptRoot 'CodexTiers.ps1')
if ($Address) {
    . (Join-Path $PSScriptRoot 'BridgeMailbox.ps1')
    if (-not (Test-OrchMailAddress $Address -AllowOrchestrator)) { Fail "invalid -Address: $Address" 3 }
}
if ($Role -eq 'worker' -and ($Address -eq 'grandplan' -or [string]::IsNullOrWhiteSpace($Address))) {
    Fail 'worker role requires a non-root -Address' 3
}

# --- resolve the Codex entry point ------------------------------------------------
# A .ps1/.cmd entry is a test or wrapper seam; a real Codex is codex.exe.
if (-not $CodexEntry -and -not [string]::IsNullOrWhiteSpace($env:ORCH_CODEX_ENTRY)) { $CodexEntry = $env:ORCH_CODEX_ENTRY }
if (-not $CodexEntry) {
    $command = Get-Command codex -ErrorAction SilentlyContinue
    if ($command) { $CodexEntry = $command.Source }
}
if (-not $CodexEntry -or -not (Test-Path $CodexEntry)) {
    Fail 'cannot locate codex; pass -CodexEntry <codex.exe> (or set ORCH_CODEX_ENTRY for a fake)' 3
}
$CodexEntry = (Resolve-Path $CodexEntry).Path
$entryExtension = [IO.Path]::GetExtension($CodexEntry).ToLowerInvariant()
$entryHost = ''
if ($entryExtension -eq '.ps1') { $entryHost = Join-Path $PSHOME 'powershell.exe' }
elseif ($entryExtension -eq '.cmd' -or $entryExtension -eq '.bat') { $entryHost = (Join-Path $env:SystemRoot 'System32\cmd.exe') }

$guard = $null
if ($LabRoot) {
    . (Join-Path $PSScriptRoot 'LiveGuard.ps1')
    $ProtectedRoot = @($ProtectedRoot | ForEach-Object { $_ -split ';' } | Where-Object { $_.Trim() })
    if (-not $PSBoundParameters.ContainsKey('ProtectedRoot')) { $ProtectedRoot = @($ProtectedRoot | Where-Object { Test-Path $_ -PathType Container }) }
    $labProblem = Get-LabRootProblem $LabRoot $ProtectedRoot
    if ($labProblem) { Fail $labProblem 3 }
    if (-not $PSBoundParameters.ContainsKey('WorkDir')) { $WorkDir = $LabRoot }
}
if (-not (Test-Path $WorkDir)) { Fail "work directory does not exist: $WorkDir" 3 }
$WorkDir = (Resolve-Path $WorkDir).Path
$codexCwd = $WorkDir
if ($LabRoot) {
    $workProblem = Get-WorkDirProblem $WorkDir $LabRoot
    if ($workProblem) { Fail $workProblem 3 }
    $codexCwd = (Resolve-Path $LabRoot).Path
}
if ($TaskFile -and -not (Test-Path $TaskFile)) { Fail "task file does not exist: $TaskFile" 3 }
$taskText = Get-DeepSeekBriefText -Task $Task -TaskFile $TaskFile
if (-not $taskText) { Fail 'no task supplied; pass -Task "<text>" or -TaskFile <path>' 3 }
foreach ($imagePath in @($Image)) {
    if ([string]::IsNullOrWhiteSpace([string]$imagePath) -or -not [IO.File]::Exists([string]$imagePath)) { Fail "image attachment not found: $imagePath" 3 }
}

# --- model tier -----------------------------------------------------------------
# One table (CodexTiers.ps1) fills the model/effort the caller left out; explicit
# -Model or -ReasoningEffort always wins.
$tierLaunch = Get-CodexTierLaunch -Tier $Tier -Model $Model -ReasoningEffort $ReasoningEffort
$Model = [string]$tierLaunch.Model
$ReasoningEffort = [string]$tierLaunch.ReasoningEffort

$orchGate = Resolve-BridgeOrchGate -StateRoot $StateRoot -OrchRoot $OrchRoot
Assert-BridgeOrchAllow $orchGate $AllowUnity.IsPresent $AllowBlender.IsPresent $SlotId

# --- run directory --------------------------------------------------------------
$bridgeRoot = Join-Path $WorkDir 'artifacts\agent-bridge'
$runDir = Join-Path $bridgeRoot ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runDir -Force
$bridgeMailRoot = if ($Address) { Register-BridgeMailboxRun -StateRoot $StateRoot -Address $Address -RunDir $runDir }
$lastCodexSessionFile = Join-Path $bridgeRoot 'last-codex-session.txt'
$sharedSessionFile = Join-Path $bridgeRoot 'last-session.txt'
$sharedProviderFile = Join-Path $bridgeRoot 'last-session.provider'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$sigmapRun = $null
$sigmapState = 'off'
if (-not $NoSigmap) {
    $sigmapQuestion = $SigmapQuestion
    if ([string]::IsNullOrWhiteSpace($sigmapQuestion)) { $sigmapQuestion = Get-CodexSigmapQuestion $taskText }
    if (-not [string]::IsNullOrWhiteSpace($sigmapQuestion)) {
        $sigmapRun = Add-SigmapContextToBrief -BriefText $taskText -Question $sigmapQuestion -RunDir $runDir
        $taskText = [string]$sigmapRun.BriefText
        if ($sigmapRun.Query.ok) {
            $sigmapState = "ok files=$(@($sigmapRun.Query.results).Count) secs=$($sigmapRun.Query.secs)"
        } else {
            # Missing or failed SigMap never blocks the run; it is recorded as skipped.
            $sigmapState = "skipped ($($sigmapRun.Query.error))"
        }
    }
}
[IO.File]::WriteAllText((Join-Path $runDir 'task.txt'), $taskText, $utf8)

$slot = New-SlotGuard $AllowUnity.IsPresent $AllowBlender.IsPresent
$baseline = $null
if ($LabRoot) {
    $ownFiles = @($runDir, $(if ($StartMarker) { Split-Path $StartMarker }))
    $guard = New-LiveGuard $LabRoot $ProtectedRoot $runDir $ownFiles
    Start-LiveWatcher $guard (Join-Path $PSScriptRoot 'Watch-LiveWrites.ps1')
    Write-Trace "[live-guard] lab $($guard.labPath), protecting $($guard.protectedPaths -join ', ')"
    if ($LabBaseline) {
        $baseline = New-LabBaseline $codexCwd $runDir $bridgeRoot
        Write-Trace "[lab-baseline] $(if ($baseline.ok) { 'committed' } else { $baseline.error }) in $($baseline.seconds)s"
    }
}

if (-not $SessionId -and $Continue) {
    if (Test-Path $lastCodexSessionFile) {
        $SessionId = ([IO.File]::ReadAllText($lastCodexSessionFile, $utf8)).Trim()
    } elseif (Test-Path $sharedSessionFile) {
        $provider = ''
        if (Test-Path $sharedProviderFile) { $provider = ([IO.File]::ReadAllText($sharedProviderFile, $utf8)).Trim() }
        if ($provider -ne 'codex') {
            Fail 'refusing -Continue: last-session.txt was not written by the Codex bridge; pass -SessionId <codex thread id>' 3
        }
        $SessionId = ([IO.File]::ReadAllText($sharedSessionFile, $utf8)).Trim()
    }
    if ($SessionId) { Write-Trace "[session] resuming $SessionId" }
}

# --- launch ---------------------------------------------------------------------
$codexArgs = @('exec')
if ($SessionId) {
    $codexArgs += @('resume', '--json', '--skip-git-repo-check')
    $codexArgs += @('-c', ('sandbox_mode=' + $PermissionMode))
    $codexArgs += @('-c', 'approval_policy=never')
    if ($Model) { $codexArgs += @('-m', $Model) }
    if ($ReasoningEffort) { $codexArgs += @('-c', ('model_reasoning_effort=' + $ReasoningEffort)) }
    foreach ($imagePath in @($Image)) { $codexArgs += @('-i', [string]$imagePath) }
    $codexArgs += @([string]$SessionId, '-')
} else {
    $codexArgs += @('--json', '--skip-git-repo-check', '-C', $codexCwd, '--sandbox', $PermissionMode)
    $codexArgs += @('-c', 'approval_policy=never')
    if ($Model) { $codexArgs += @('-m', $Model) }
    if ($ReasoningEffort) { $codexArgs += @('-c', ('model_reasoning_effort=' + $ReasoningEffort)) }
    foreach ($imagePath in @($Image)) { $codexArgs += @('-i', [string]$imagePath) }
    $codexArgs += '-'
}
Write-Trace "[mode] $PermissionMode provider=codex"

$eventsWriter = New-Object IO.StreamWriter((Join-Path $runDir 'events.ndjson'), $false, $utf8)
$eventsWriter.NewLine = "`n"
$eventsWriter.AutoFlush = $true

function Start-Codex {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    if ($entryHost) {
        if ($entryExtension -eq '.ps1') {
            $psi.FileName = $entryHost
            # A literal "-" is PowerShell's own parameter marker when the entry is a .ps1
            # test seam; the seam reads stdin regardless, so give it a harmless token.
            $hostArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $CodexEntry) + @($codexArgs | ForEach-Object { if ([string]$_ -eq '-') { '--stdin-' } else { $_ } })
            $psi.Arguments = (($hostArgs) | ForEach-Object { Quote-Arg ([string]$_) }) -join ' '
        } else {
            $psi.FileName = $entryHost
            $psi.Arguments = '/d /c ""' + $CodexEntry + '" ' + ((@($codexArgs) | ForEach-Object { Quote-Arg ([string]$_) }) -join ' ') + '"'
        }
    } else {
        $psi.FileName = $CodexEntry
        $psi.Arguments = (@($codexArgs) | ForEach-Object { Quote-Arg ([string]$_) }) -join ' '
    }
    $psi.WorkingDirectory = $codexCwd
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $agentTemp = $(if ($env:ORCH_AGENT_TEMP) { $env:ORCH_AGENT_TEMP } else { 'A:\ZomberaTemp' })
    [void][IO.Directory]::CreateDirectory($agentTemp)
    $psi.EnvironmentVariables['TEMP'] = $agentTemp
    $psi.EnvironmentVariables['TMP'] = $agentTemp
    # T24l: every headless bridge child carries the process-scoped marker, with or
    # without -Address, so it can never forge user-word/approval calls.
    $psi.EnvironmentVariables['ORCH_BRIDGE_PROCESS'] = '1'
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $startedAt = Get-Date
    $null = $proc.Start()
    $job = $null
    if ($env:ORCH_TEST_CODEX_NO_JOB -ne '1') { $job = New-RunJob $proc }
    else { Write-Trace '[job] test seam: no Job Object; the creation-checked chain stop is used' }
    Write-StartStage "codex-launched pid=$($proc.Id)"
    return @{
        proc = $proc; job = $job; startedAt = $startedAt
        lineTask = $proc.StandardOutput.ReadLineAsync()
        stderrTask = $proc.StandardError.ReadToEndAsync()
        stdinTask = $proc.StandardInput.WriteAsync($taskText)
        stdinOpen = $true; sawEvent = $false; atEnd = $false; lastEventAt = $startedAt; idleAlarmed = $false
    }
}
function Close-CodexStdin($run) {
    if (-not $run.stdinOpen -or -not $run.stdinTask.IsCompleted) { return }
    try { $run.proc.StandardInput.Close() } catch { }
    $run.stdinOpen = $false
}
function Read-CodexEvents($run, $state) {
    $got = $false
    while (-not $run.atEnd -and $run.lineTask.IsCompleted) {
        $line = $null
        try { $line = $run.lineTask.GetAwaiter().GetResult() } catch { }
        if ($null -eq $line) { $run.atEnd = $true; break }
        $eventsWriter.WriteLine($line)
        $info = Add-CodexEventLine $state $line
        Invoke-CodexGuardEvent $guard $slot $info
        $recognized = [bool]$info.Protocol -or ([string]$info.Kind -notin @('blank', 'malformed', 'other'))
        if (-not $run.sawEvent -and $recognized) {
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
function Test-CodexIdle($run) {
    if ($IdleAlarmSec -le 0 -or -not $run.sawEvent) { return }
    $quiet = ((Get-Date) - $run.lastEventAt).TotalSeconds
    if ($quiet -gt $idle.longestQuietSec) { $idle.longestQuietSec = [math]::Round($quiet) }
    if ($run.idleAlarmed -or $quiet -lt $IdleAlarmSec) { return }
    $run.idleAlarmed = $true
    $idle.alarms++
    Write-Trace ("[idle] ALARM, not stopping the run: no event from codex for {0:n0} min" -f ($quiet / 60))
}
function Wait-Codex($run, $state) {
    while ($true) {
        Close-CodexStdin $run
        $got = Read-CodexEvents $run $state
        if ($guard -and (Update-LiveGuard $guard)) { return 'live-guard' }
        Update-SlotProcesses $slot $run.job
        if ($slot.tripped) { return 'slot-rule' }
        if ($run.proc.HasExited) { return 'exited' }
        $age = ((Get-Date) - $run.startedAt).TotalSeconds
        if ($StartCapSec -gt 0 -and -not $run.sawEvent -and $age -ge $StartCapSec) { return 'dead-start' }
        Test-CodexIdle $run
        if ($age -ge $TimeoutSec) { return 'timeout' }
        if (-not $got) { Start-Sleep -Milliseconds 100 }
    }
}
function Complete-CodexOutput($run) {
    $lastData = Get-Date
    while (-not $run.atEnd -and ((Get-Date) - $lastData).TotalSeconds -lt 5) {
        if (Read-CodexEvents $run $state) { $lastData = Get-Date } else { Start-Sleep -Milliseconds 50 }
    }
    try { if ($run.stderrTask.Wait(3000)) { return $run.stderrTask.Result } } catch { }
    return ''
}

$launchedAt = Get-Date
$startAttempts = 0
$emptyRetries = 0
$startHung = $false
$timedOut = $false
$stderr = ''
$stopped = @()
$state = New-CodexRunState
$jobReport = [ordered]@{ held = $false; leftover = @(); leftoverEnded = $false }
$idle = [ordered]@{ alarmSec = $IdleAlarmSec; alarms = 0; longestQuietSec = 0 }
while ($true) {
    $startAttempts++
    $state = New-CodexRunState
    try { $run = Start-Codex }
    catch { Fail ("codex could not start: " + $_.Exception.Message) 3 }
    $jobReport.held = [bool]$run.job
    $outcome = Wait-Codex $run $state
    if ($outcome -ne 'exited') { $stopped = Stop-RunTree $run.job $run.proc.Id $run.startedAt }
    $null = $run.proc.WaitForExit(5000)
    $slot.lastPoll = [datetime]::MinValue
    Update-SlotProcesses $slot $run.job
    if ($outcome -eq 'exited') { Complete-RunJob $run.job $jobReport $KeepChildren.IsPresent }
    if ($run.job) { $run.job.Dispose() }
    $stderr = Complete-CodexOutput $run
    $exitCode = if ($run.proc.HasExited) { $run.proc.ExitCode } else { -1 }
    if ($run.atEnd -and $run.stderrTask.IsCompleted) { $run.proc.Dispose() }
    if ($outcome -eq 'exited' -and $exitCode -eq 0 -and $RetryEmpty -and $emptyRetries -lt 1 -and
        [string]::IsNullOrWhiteSpace([string]$state.final) -and [int]$state.toolCalls -eq 0) {
        $emptyRetries++
        Write-Trace "[empty] attempt ${startAttempts}: codex exited 0 with no answer and no tool call; launching once more (-RetryEmpty)"
        continue
    }
    if ($outcome -eq 'live-guard') { $guard.stoppedRun = $true; $guard.stoppedPids = $stopped; break }
    if ($outcome -eq 'slot-rule') { if ($guard) { $guard.stoppedPids = $stopped }; break }
    if ($outcome -eq 'timeout') { $timedOut = $true; break }
    if ($outcome -eq 'exited') { break }
    Write-Trace "[start] no event from codex in ${StartCapSec}s (attempt $startAttempts); stopped PIDs $($stopped -join ',')"
    if (($startAttempts - $emptyRetries) -gt $StartRetries) { $timedOut = $true; $startHung = $true; break }
}
$elapsed = [math]::Round(((Get-Date) - $launchedAt).TotalSeconds, 1)
$eventsWriter.Dispose()
if ($guard) { Complete-LiveGuard $guard }
$labChanges = if ($baseline) { Get-LabChanges $baseline $runDir } else { $null }
[IO.File]::WriteAllText((Join-Path $runDir 'stderr.txt'), $stderr, $utf8)

$finalText = [string]$state.final
if ([string]::IsNullOrWhiteSpace($finalText)) { $finalText = [string]$state.lastAgent }
$newSession = [string]$state.sessionId
if ([string]::IsNullOrWhiteSpace($newSession) -and -not [string]::IsNullOrWhiteSpace($SessionId)) { $newSession = [string]$SessionId }
if (-not [string]::IsNullOrWhiteSpace($newSession)) {
    [IO.File]::WriteAllText($lastCodexSessionFile, $newSession, $utf8)
}
$usage = Get-CodexEventUsage $state
$errors = @($state.errors)
if ($startHung) { $errors += "dead start: no event from codex in ${StartCapSec}s on all $startAttempts attempt(s)" }
if ($state.malformed -gt 0) { $errors += "non-JSON stdout lines: $($state.malformed) (raw events kept)" }
$incompleteTurn = [bool]($state.sawTurn -and -not $state.lastTurnClosed)
if ($state.turnFailed) { $errors += 'codex reported a failed turn; earlier text is not a successful answer' }
elseif ($incompleteTurn) { $errors += 'codex ended with the current turn still open; earlier text is not a successful answer' }
$emptyRun = ($exitCode -eq 0) -and -not $timedOut -and -not $startHung -and -not $state.turnFailed -and -not $incompleteTurn -and [string]::IsNullOrWhiteSpace($finalText)
if ($emptyRun) { $errors += "empty run: codex exited 0 with no final answer after $($state.toolCalls) tool call(s)" }
if ($guard -and $guard.tripped) { $errors += "live guard: $($guard.tripTime) $($guard.tripPath) :: $($guard.reason)" }
if ($slot.tripped) { $errors += "slot rules: $($slot.time) $($slot.rule) :: $($slot.detail)" }
$relativeFiles = @()
foreach ($f in @($state.files | Select-Object -Unique)) {
    $r = [string]$f
    if ($r.StartsWith($WorkDir, [StringComparison]::OrdinalIgnoreCase)) { $r = $r.Substring($WorkDir.Length).TrimStart('\', '/') }
    $relativeFiles += ($r -replace '\\', '/')
}
$bounded = $finalText
if ($bounded.Length -gt $MaxFinalChars) { $bounded = $bounded.Substring(0, $MaxFinalChars) + '...' }

$finalExit = 0
if ($startHung) { Write-Trace "codex-bridge: codex never started after $startAttempts attempt(s); nothing ran, so send the same task again"; $finalExit = 2 }
elseif ($timedOut) { Write-Trace "codex-bridge: timed out after ${TimeoutSec}s; stopped PIDs $($stopped -join ','); resume with -Continue"; $finalExit = 2 }
elseif ($exitCode -ne 0) {
    $tail = (($stderr -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 3) -join ' / ')
    Write-Trace "codex-bridge: codex exited $exitCode :: $tail"
    $finalExit = 1
} elseif ($state.turnFailed -or $incompleteTurn) {
    Write-Trace "codex-bridge: codex did not complete a successful turn (failed=$($state.turnFailed) incomplete=$incompleteTurn); earlier text is not accepted as success"
    $finalExit = 1
} elseif ($emptyRun) {
    $why = if ($state.toolCalls -eq 0) { 'no answer and no tool call; nothing ran, so send the same task again' } else { 'tool calls ran but no answer; check what changed, then -Continue' }
    Write-Trace "codex-bridge: empty run after ${elapsed}s: $why"
    $finalExit = 5
}
if ($guard -and $guard.tripped) { Write-Trace "codex-bridge: lab-only guard tripped; stopped PIDs $($guard.stoppedPids -join ',')"; $finalExit = 4 }
if ($slot.tripped) { Write-Trace "codex-bridge: slot rules tripped ($($slot.rule)); stopped PIDs $($stopped -join ',')"; $finalExit = 4 }

$summary = New-Object System.Collections.Generic.List[string]
$effectiveModel = if (-not [string]::IsNullOrWhiteSpace([string]$state.model)) { [string]$state.model } else { $Model }
$summary.Add("task: $taskText")
$summary.Add("workdir: $WorkDir")
$summary.Add("mode: $PermissionMode")
$summary.Add('provider: codex')
$summary.Add("tier: $($tierLaunch.Tier)")
$summary.Add("model: $effectiveModel")
$summary.Add("effort: $ReasoningEffort")
$summary.Add("role: $Role")
if ($ProfileId) { $summary.Add("profile: $ProfileId") }
$summary.Add("elapsed: ${elapsed}s")
$summary.Add("exit: $finalExit")
$summary.Add("sigmap=$sigmapState")
if ($startAttempts -gt 1) { $summary.Add("start attempts: $startAttempts") }
if ($newSession) { $summary.Add("session: $newSession") }
if ($state.toolCalls -gt 0) { $summary.Add("tool calls: $($state.toolCalls)") }
if (@($relativeFiles).Count -gt 0) { $summary.Add("files: $((@($relativeFiles) -join ', '))") }
if ($usage.total -gt 0) { $summary.Add("tokens: input=$($usage.input) cached=$($usage.cached) output=$($usage.output) reasoning=$($usage.reasoning) total=$($usage.total)") }
if ($jobReport.leftover.Count) { $summary.Add("left running when codex exited: $($jobReport.leftover -join ', ')$(if ($jobReport.leftoverEnded) { ', ended' })") }
if ($labChanges) { $summary.Add("lab changes: $($labChanges.count), diff $($labChanges.diff)") }
if ($guard -and $guard.writeCount -gt 0) { $summary.Add("live writes seen: $($guard.writeCount), see live-guard.ndjson") }
foreach ($err in $errors) { $summary.Add("error: $err") }
if ($emptyRetries -gt 0) { $summary.Add('empty retry: attempt 1 had no answer and no tool call, launched once more') }
$summary.Add("run: $runDir")
[IO.File]::WriteAllLines((Join-Path $runDir 'summary.txt'), $summary, $utf8)
[IO.File]::WriteAllText((Join-Path $runDir 'final.txt'), $finalText, $utf8)
[IO.File]::WriteAllText((Join-Path $runDir 'provider.txt'), 'codex', $utf8)

$providerRecord = [ordered]@{
    provider = 'codex'; tier = [string]$tierLaunch.Tier; model = $effectiveModel; effort = $ReasoningEffort; sigmap = $sigmapState
    profileId = $ProfileId; role = $Role; threadId = [string]$newSession
    ok = ($finalExit -eq 0); exitCode = [int]$finalExit; timedOut = [bool]$timedOut; startHung = [bool]$startHung
    startAttempts = [int]$startAttempts; emptyRun = [bool]$emptyRun; emptyRetried = ($emptyRetries -gt 0)
    elapsedSec = [double]$elapsed; sessionId = [string]$newSession; toolCalls = [int]$state.toolCalls
    filesWritten = @($relativeFiles); errors = @($errors); usage = $usage; runDir = $runDir
}
[IO.File]::WriteAllText((Join-Path $runDir 'run.json'), (($providerRecord | ConvertTo-Json -Compress -Depth 6) + "`n"), $utf8)

foreach ($line in $summary) { if ($line -notlike 'task:*') { Write-Trace $line } }

if ($Address) {
    # A Codex thread id must never become the mailbox's DeepSeek resume id. The mailbox
    # session is intentionally left without a sessionId for a Codex bridge run.
    Complete-BridgeMailboxRun -Root $bridgeMailRoot -Address $Address -RunDir $runDir -SessionId '' -LabRoot $LabRoot -WorkDir $WorkDir -TaskFile $TaskFile -ExitCode $finalExit -SkipDelivery
}

if ($ResultJson) {
    $record = [ordered]@{
        ok = ($finalExit -eq 0); exitCode = [int]$finalExit; timedOut = [bool]$timedOut; startHung = [bool]$startHung
        startAttempts = [int]$startAttempts; emptyRun = [bool]$emptyRun; emptyRetried = ($emptyRetries -gt 0)
        elapsedSec = [double]$elapsed; sessionId = [string]$newSession; threadId = [string]$newSession
        provider = 'codex'; tier = [string]$tierLaunch.Tier; model = $effectiveModel; effort = $ReasoningEffort; sigmap = $sigmapState
        profileId = $ProfileId; role = $Role; toolCalls = [int]$state.toolCalls
        filesWritten = @($relativeFiles); final = $bounded; errors = @($errors); runDir = $runDir
        usage = $usage; slotGuard = Get-SlotReport $slot; job = $jobReport; idle = $idle
    }
    if ($guard) { $record['liveGuard'] = Get-LiveGuardReport $guard }
    if ($labChanges) { $record['labChanges'] = $labChanges }
    [Console]::Out.WriteLine(($record | ConvertTo-Json -Compress -Depth 6))
    exit $finalExit
}
[Console]::Out.WriteLine($finalText)
exit $finalExit
