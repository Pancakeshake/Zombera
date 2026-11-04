<#
.SYNOPSIS
    Queue ONE Unity editor job, wait on the filesystem, then report the job result plus only the
    console lines that appeared while it ran.

.DESCRIPTION
    The glue for an agent loop. Before this script, one loop step meant hand-assembling four or five
    calls and remembering a cursor between them:

        unity command eval "...Queue();"     # queue
        (read artifacts/jobs/last-job.txt)   # wait -- on the FILESYSTEM, never on Unity
        unity command console_status         # did compilation fail?
        unity command console --since <cursor>   # what was logged?
        (write the new cursor somewhere)     # or re-read history every iteration

    This does all of it in one call and advances the cursor for you, so iteration N+1 sees only what
    iteration N did not.

    WHY THE CURSOR MATTERS. 'console --since <cursor>' is the follow mechanism -- there is no
    streaming follow. Without a persisted cursor a loop re-reads tail=100 every pass and re-reports
    the same old errors as if they were new. The cursor lives in artifacts/jobs/console-cursor.txt.

    WHY IT CANNOT HANG ON UNITY. The wait polls last-job.txt on disk. Unity is contacted twice: once
    to queue, once to read the delta. A build occupies the editor for minutes; polling Unity through
    that would be the retry storm that AGENTS.md section 9 exists to prevent.

.PARAMETER Eval
    C# that QUEUES the job, e.g. 'return Zombera.Editor.Build.DevelopmentBuild.Queue();'.
    Runs through 'unity command eval'. Use this for the project's static Queue() entry points.

.PARAMETER Command
    A registered pipeline command that queues the job, e.g. 'zombera_playtest_arm'.
    Use -CommandArgs for its arguments. Exactly one of -Eval / -Command is required.

.PARAMETER TimeoutSeconds
    Wall-clock budget for the job. Default 900 -- a development build measured 137-212 s.

.EXAMPLE
    # Cheap smoke test of the whole path: the 'list' probe has budget 1 and no world access.
    powershell -File scripts\Run-UnityJob.ps1 -Eval 'return Zombera.Editor.WorldProbeRunner.QueueProbe("list");'

.EXAMPLE
    # A real build, with the build report and the console delta in one call.
    powershell -File scripts\Run-UnityJob.ps1 -Eval 'return Zombera.Editor.Build.DevelopmentBuild.Queue();'

.NOTES
    Exit codes: 0 job ran and ok; 1 job failed or timed out; 2 refused (another job is running);
    3 could not queue at all; 6 held by orch (a hold, a missing/wrong -Slot, or an unhealthy store).
#>
[CmdletBinding(DefaultParameterSetName = 'Eval')]
param(
    # C# that QUEUES the job, with NO double quotes in it. The scripts\Run-UnityJob.cmd wrapper and a
    # 'powershell -File' invocation both strip embedded double quotes BEFORE this script runs, so
    # 'QueueProbe("list")' arrives as 'QueueProbe(list)' and fails to compile. Use -EvalFile instead
    # whenever the code needs a string literal.
    [Parameter(ParameterSetName = 'Eval', Mandatory = $true)]
    [string]$Eval,

    # Path to a .cs file holding the C# that queues the job. Read by the CLI, never quoted through a
    # shell, so string literals and multi-line code survive. Keep it OUTSIDE Assets/.
    [Parameter(ParameterSetName = 'EvalFile', Mandatory = $true)]
    [string]$EvalFile,

    [Parameter(ParameterSetName = 'Command', Mandatory = $true)]
    [string]$Command,

    [Parameter(ParameterSetName = 'Command')]
    [string[]]$CommandArgs = @(),

    [string]$ProjectPath = 'A:\Zombera',
    [string]$UnityExe    = '',

    # Orch: the booking that currently holds the editor slot. Required once a store exists.
    [string]$Slot,
    [string]$StateRoot,
    [string]$OrchRoot,

    # Gate only: print the verdict and exit without touching Unity. Used by the offline tests.
    [Parameter(ParameterSetName = 'CheckOnly', Mandatory = $true)]
    [switch]$OrchCheckOnly,

    [int]$TimeoutSeconds = 900,

    # Minimum severity pulled from the buffer: log | warn | error. 'log' fetches everything and
    # filters nothing, which is what you want for a build (its warnings matter).
    [ValidateSet('log', 'warn', 'error')]
    [string]$Level = 'log',

    # Cap on console entries pulled per run. The cursor means this only bites on a huge burst.
    [int]$Tail = 300,

    # Retries for a transient post-domain-reload connection failure (recompile/play mode drop the
    # listener for a few seconds). Waits $RetryDelaySeconds between attempts.
    [int]$Retries = 4,
    [int]$RetryDelaySeconds = 6,

    # Ignore any saved cursor and start the window from 'now'.
    [switch]$ResetCursor,

    # Queue and return immediately without waiting or reading the delta.
    [switch]$NoWait,

    # Print the full record as JSON instead of the human summary.
    [switch]$Json
)

$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------- orch gate
# Before any unity call and before this script writes its trace or artifacts. The gate is read-only.
. (Join-Path $PSScriptRoot 'orch\OrchStore.ps1')
$orchRootInfo = Resolve-OrchRootInfo -StateRoot $StateRoot -OrchRoot $OrchRoot
$orchGateRoot = $orchRootInfo.Root
# A test-state root must never fall through to the real editor on PATH, even for -OrchCheckOnly.
if ([string]::IsNullOrWhiteSpace($UnityExe)) {
    $testLab = [IO.Path]::GetFullPath('A:\ZomberaTemp\orch-lab\test-state').TrimEnd('\') + '\'
    if ($orchGateRoot.StartsWith($testLab, [StringComparison]::OrdinalIgnoreCase)) {
        [Console]::Error.WriteLine('test state root needs -UnityExe')
        exit 3
    }
}
$orchGate = Get-OrchGate -StateRoot $orchGateRoot
$orchRule = ''
$orchReason = ''
if (-not $orchGate.present) {
    Write-OrchNoStoreNotice $orchGate.root $orchRootInfo.Explicit
} elseif ($orchGate.health -ne 'ok') {
    $orchRule = 'store'; $orchReason = "store=$($orchGate.health)"
} elseif ($orchGate.holds.ContainsKey('editor')) {
    $orchRule = 'editor'; $orchReason = [string]$orchGate.holds['editor']
} elseif ([string]::IsNullOrWhiteSpace($Slot)) {
    $orchRule = 'editor'; $orchReason = '-Slot is required and must name the current editor holder'
} elseif ($null -eq $orchGate.holder -or [string]$orchGate.holder.id -cne $Slot) {
    $orchRule = 'editor'; $orchReason = "-Slot '$Slot' is not the current editor holder"
} elseif ([string]$orchGate.holder.kind -ne 'editor') {
    $orchRule = 'editor'; $orchReason = "-Slot '$Slot' is kind $($orchGate.holder.kind), not editor"
}
if ($orchRule) {
    [Console]::Error.WriteLine("held: $orchRule ($orchReason)")
    if ($OrchCheckOnly) { Write-Host 'orch: refused' }
    exit 6
}
if ($OrchCheckOnly) { Write-Host 'orch: allowed'; exit 0 }

# Append-only progress trace, so a hang can be located from outside the process. Cheap, and the only
# way to see where a piped invocation stopped (Write-Host output is buffered by the caller's pipe).
$script:TraceFile = Join-Path (Join-Path $ProjectPath 'artifacts\jobs') 'run-unityjob.trace'
if (Test-Path $script:TraceFile) { Remove-Item $script:TraceFile -Force -ErrorAction SilentlyContinue }
function Trace-Step {
    param([string]$Message)
    try {
        Add-Content -Path $script:TraceFile -Value ("{0:HH:mm:ss.fff} {1}" -f (Get-Date), $Message) -ErrorAction SilentlyContinue
    } catch { }
}

# ---------------------------------------------------------------- paths

$jobFile    = Join-Path $ProjectPath 'artifacts\jobs\last-job.txt'
$artifactDir = Join-Path $ProjectPath 'artifacts\jobs'
$cursorFile = Join-Path $artifactDir 'console-cursor.txt'
$recordFile = Join-Path $artifactDir 'last-step.json'

if (-not $UnityExe) {
    $UnityExe = Join-Path $env:LOCALAPPDATA 'Unity\bin\unity.exe'
}
if (-not (Test-Path $UnityExe)) {
    Write-Error "unity CLI not found at '$UnityExe'. Pass -UnityExe or install it (irm https://unity.com/install.ps1 | iex)."
    exit 3
}
if (-not (Test-Path $artifactDir)) { New-Item -ItemType Directory -Force -Path $artifactDir | Out-Null }

# ---------------------------------------------------------------- unity invocation

# Transient failures seen for a few seconds after a domain reload. They are NOT job failures, and
# treating them as such is what makes a naive loop give up on a healthy editor.
# Deliberately NARROW: a broad pattern (e.g. 'Failed to execute command') also matches a genuine
# compile error, which would then be retried four times and reported as "transient".
$script:TransientRe = 'Network error|Cannot connect|400 Bad Request|Connection refused|actively refused|No Pipeline instance|An error occurred while sending the request'

# Windows command-line quoting for ONE argument. PowerShell 5.1 does not do this when handing an
# array to a native exe: 'QueueProbe("list")' reached the C# compiler as 'QueueProbe(list)' and failed
# with "The name 'list' does not exist in the current context". Quoting it here is what fixes that.
function Format-NativeArg {
    param([string]$Value)
    if ($null -eq $Value) { return '""' }
    if ($Value -eq '') { return '""' }
    if ($Value -notmatch '[\s"]') { return $Value }
    $escaped = $Value -replace '(\\*)"', '$1$1\"'
    $escaped = $escaped -replace '(\\+)$', '$1$1'
    return '"' + $escaped + '"'
}

# Run the CLI, capturing stdout/stderr to FILES rather than pipes.
#
# WHY NOT A PIPE. The Unity CLI starts a resident auth broker that "exits after two idle minutes",
# and a child spawned that way inherits the inheritable stdout handle. A `& $exe ... | Out-String`
# capture therefore does not return when OUR process exits -- it waits for every handle holder, which
# measured as a >5 minute hang on a script whose real work took 2 seconds. Start-Process -Wait waits
# on the direct child only, so redirecting to files is both correct and bounded.
function Invoke-Unity {
    param([string[]]$Arguments)

    $outFile = [IO.Path]::GetTempFileName()
    $errFile = [IO.Path]::GetTempFileName()
    try {
        $argLine = (($Arguments | ForEach-Object { Format-NativeArg $_ }) -join ' ')
        $p = Start-Process -FilePath $UnityExe -ArgumentList $argLine -NoNewWindow -Wait -PassThru `
                           -RedirectStandardOutput $outFile -RedirectStandardError $errFile
        $stdout = if (Test-Path $outFile) { [string](Get-Content $outFile -Raw -ErrorAction SilentlyContinue) } else { '' }
        $stderr = if (Test-Path $errFile) { [string](Get-Content $errFile -Raw -ErrorAction SilentlyContinue) } else { '' }
        return [pscustomobject]@{ Stdout = $stdout; Stderr = $stderr; Exit = $p.ExitCode }
    } finally {
        Remove-Item $outFile, $errFile -Force -ErrorAction SilentlyContinue
    }
}

# Retry wrapper for the two Unity contacts, so a domain reload mid-loop is survivable.
# ONLY a connection-shaped failure is retried. A genuine failure (compilation error, bad arguments)
# returns immediately: retrying it four times just delays the report and mislabels it "transient".
function Invoke-UnityWithRetry {
    param([string[]]$Arguments)

    for ($attempt = 1; $attempt -le $Retries; $attempt++) {
        $r = Invoke-Unity -Arguments $Arguments
        $combined = "$($r.Stdout)$($r.Stderr)"
        if ($combined -notmatch $script:TransientRe) { return $r }

        if ($attempt -lt $Retries) {
            $reason = @($combined -split "`n" | Where-Object { $_ -match $script:TransientRe }) | Select-Object -First 1
            if (-not $reason) { $reason = $combined }
            $reason = ([string]$reason -replace '\s+', ' ').Trim()
            if ($reason.Length -gt 160) { $reason = $reason.Substring(0, 160) }
            Write-Host ("  [retry {0}/{1}] {2}" -f $attempt, $Retries, $reason)
            Start-Sleep -Seconds $RetryDelaySeconds
        } else {
            return $r
        }
    }
}

# PowerShell 5.1 does NOT escape embedded double quotes when handing an argument to a native exe, so
# 'QueueProbe("list")' arrives at the C# compiler as 'QueueProbe(list)' and fails with
# "The name 'list' does not exist in the current context". Invoke-Unity now quotes every argument via
# Format-NativeArg, so callers pass RAW values here.
# NOTE the separate hazard: `powershell -File script.ps1 -Eval '...("x")...'` strips the quotes at
# THAT boundary, before this script runs -- which is what -EvalFile exists for.

# The envelope's first error message, for a failure you can read instead of a wall of JSON.
function Get-EnvelopeError {
    param($Response)
    if ($null -eq $Response) { return '' }
    if ($Response.errors -and $Response.errors.Count -gt 0) {
        return ([string]$Response.errors[0].message -replace '\s+', ' ').Trim()
    }
    return ''
}

function ConvertTo-JsonSafe {
    param([string]$Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    $t = $Text.Trim()
    $start = $t.IndexOf('{')
    if ($start -lt 0) { return $null }
    try { return ($t.Substring($start) | ConvertFrom-Json) } catch { return $null }
}

# The queue call's human text, whichever envelope it arrived in.
# 'eval' returns the handler's string directly under data.result; 'eval_file' returns an EvalResponse
# object whose OWN .result holds the string -- so drill one level when it is not already a string.
function Get-QueueResultText {
    param($Response)
    if ($null -eq $Response) { return '' }
    if (-not $Response.data -or -not $Response.data.result) { return '' }
    $r = $Response.data.result
    if ($r -is [string]) { return $r }
    if ($r.result) { return [string]$r.result }
    return [string]$r
}

# ---------------------------------------------------------------- baseline

$queueArgs = if ($PSCmdlet.ParameterSetName -eq 'Eval') {
    @('command', 'eval', $Eval, '--project-path', $ProjectPath, '--format', 'json', '--no-banner', '--no-pager')
} elseif ($PSCmdlet.ParameterSetName -eq 'EvalFile') {
    if (-not (Test-Path $EvalFile)) {
        Write-Host "Could not queue: -EvalFile '$EvalFile' does not exist."
        exit 3
    }
    @('command', 'eval_file', (Resolve-Path $EvalFile).Path, '--project-path', $ProjectPath, '--format', 'json', '--no-banner', '--no-pager')
} else {
    $a = @('command', $Command, '--project-path', $ProjectPath, '--format', 'json', '--no-banner', '--no-pager')
    if ($CommandArgs.Count -gt 0) { $a += '--'; $a += $CommandArgs }
    $a
}

# Cursor start: the saved one (so the delta is incremental), else "now" (so the first run is not
# handed the whole retained buffer as if it were new).
$cursor0 = $null
if ((Test-Path $cursorFile) -and -not $ResetCursor) {
    $cursor0 = (Get-Content $cursorFile -Raw -ErrorAction SilentlyContinue)
    if ($cursor0) { $cursor0 = $cursor0.Trim() }
}
Trace-Step 'baseline console_status'; $statusBefore = Invoke-UnityWithRetry -Arguments @('command', 'console_status', '--project-path', $ProjectPath, '--format', 'json', '--no-banner', '--no-pager')
$statusBeforeJson = ConvertTo-JsonSafe $statusBefore.Stdout
if (-not $cursor0) {
    if ($statusBeforeJson -and $statusBeforeJson.data.result) { $cursor0 = [string]$statusBeforeJson.data.result.cursor }
    else { $cursor0 = '0' }
}

# Snapshot the job file so we can tell OUR job from the previous one's leftovers.
$jobStampBefore = ''
if (Test-Path $jobFile) {
    $prev = Get-Content $jobFile -Raw
    if ($prev -match 'startedUtc=([^\s]+)') { $jobStampBefore = $Matches[1] }
}

# ---------------------------------------------------------------- queue

$started  = Get-Date
Trace-Step 'queue call'; $queued   = Invoke-UnityWithRetry -Arguments $queueArgs
$queuedJson = ConvertTo-JsonSafe $queued.Stdout
$queueTxt = Get-QueueResultText $queuedJson
if (-not $queueTxt) { $queueTxt = Get-EnvelopeError $queuedJson }
if (-not $queueTxt) { $queueTxt = ($queued.Stdout + $queued.Stderr).Trim() }

if ($queueTxt -match '^\s*REFUSED') {
    Write-Host "REFUSED by EditorJobQueue (one job at a time): $queueTxt"
    exit 2
}
if ($queued.Exit -ne 0 -and $queueTxt -notmatch 'QUEUED|queued') {
    Write-Host "Could not queue (exit $($queued.Exit)): $queueTxt"
    exit 3
}
Write-Host "queued : $queueTxt"

if ($NoWait) { exit 0 }

# ---------------------------------------------------------------- wait on the FILESYSTEM
Trace-Step 'enter wait loop'

$deadline = $started.AddSeconds($TimeoutSeconds)
$timedOut = $true
$jobText  = ''

while ((Get-Date) -lt $deadline) {
    Start-Sleep -Seconds 2
    if (-not (Test-Path $jobFile)) { continue }

    try { $jobText = Get-Content $jobFile -Raw } catch { continue }
    if ($jobText -notmatch 'running=false') { continue }

    # running=false alone is not enough: it is also the state of the PREVIOUS job until ours starts.
    $stamp = ''
    if ($jobText -match 'startedUtc=([^\s]+)') { $stamp = $Matches[1] }
    if ($stamp -and $stamp -eq $jobStampBefore) { continue }

    $timedOut = $false
    break
}

Trace-Step 'left wait loop'; $wallSeconds = [math]::Round(((Get-Date) - $started).TotalSeconds, 1)

if ($timedOut) {
    Write-Host "TIMED OUT after ${TimeoutSeconds}s waiting for a NEW job to finish."
    Write-Host "  The job may still be running. Check artifacts/jobs/last-job.txt and tools > World > Editor Job Queue - Force Reset."
    exit 1
}

$jobOk    = ($jobText -match '(?m)^ok=true')
$jobError = ''
if ($jobText -match '(?m)^error=(.*)$') { $jobError = ([string]$Matches[1]).Trim() }

# ---------------------------------------------------------------- console delta

$deltaArgs = @('command', 'console', '--project-path', $ProjectPath, '--format', 'json',
               '--no-banner', '--no-pager', '--', '--since', $cursor0, '--tail', $Tail, '--level', $Level)
Trace-Step 'console delta call'; $deltaResp = Invoke-UnityWithRetry -Arguments $deltaArgs
$deltaJson = ConvertTo-JsonSafe $deltaResp.Stdout

$entries = @(); $cursor1 = $cursor0; $dropped = $false; $reset = $false
if ($deltaJson -and $deltaJson.data.result) {
    $r = $deltaJson.data.result
    if ($r.entries) { $entries = @($r.entries) }
    if ($r.cursor)  { $cursor1 = [string]$r.cursor }
    $dropped = [bool]$r.dropped
    $reset   = [bool]$r.reset
}

Trace-Step 'statusAfter call'; $statusAfter = Invoke-UnityWithRetry -Arguments @('command', 'console_status', '--project-path', $ProjectPath, '--format', 'json', '--no-banner', '--no-pager')
$statusAfterJson = ConvertTo-JsonSafe $statusAfter.Stdout
$compilationFailed = $false
if ($statusAfterJson -and $statusAfterJson.data.result.groundTruth) {
    $compilationFailed = [bool]$statusAfterJson.data.result.groundTruth.compilationFailed
}

# Compile errors are the single most useful thing to lift out of a build/recompile log.
$compileErrors = @()
foreach ($e in $entries) {
    if ($e.message -match 'error CS\d+') { $compileErrors += ($e.message -replace '\s+', ' ').Trim() }
}

Trace-Step 'building record'
# Advance the cursor so the next iteration sees only what this one did not.
Set-Content -Path $cursorFile -Value $cursor1 -Encoding ASCII

# ---------------------------------------------------------------- record

# The CLI already emitted the delta as JSON -- write it VERBATIM.
# Feeding those entries back through ConvertTo-Json is what hung this script for MINUTES, twice:
# a 300-entry delta measured 730 KB (Unity stack traces are large), and PowerShell 5.1's
# ConvertTo-Json is pathological on a graph that size. Re-encoding valid JSON buys nothing anyway.
$deltaRawFile = Join-Path $artifactDir 'last-console-delta.json'
if ($deltaResp.Stdout) {
    [IO.File]::WriteAllText($deltaRawFile, $deltaResp.Stdout, (New-Object System.Text.UTF8Encoding($false)))
}

# Summaries only -- level + message, stack traces dropped -- so the record stays small and readable.
$entrySummaries = @()
foreach ($e in ($entries | Select-Object -First 40)) {
    $m = ([string]$e.message -replace '\s+', ' ').Trim()
    if ($m.Length -gt 300) { $m = $m.Substring(0, 300) + '...' }
    $entrySummaries += [pscustomobject]@{ level = [string]$e.level; message = $m }
}

$record = [pscustomobject]@{
    queue             = $queueTxt
    jobOk             = $jobOk
    jobError          = $jobError
    wallSeconds       = $wallSeconds
    timedOut          = $false
    cursorFrom        = $cursor0
    cursorTo          = $cursor1
    dropped           = $dropped
    reset             = $reset
    compilationFailed = $compilationFailed
    consoleReturned   = $entries.Count
    compileErrors     = $compileErrors
    entrySummaries    = $entrySummaries
    deltaFile         = $deltaRawFile
    jobFile           = $jobFile
}
Trace-Step 'writing record json'
$record | ConvertTo-Json -Depth 4 | Set-Content -Path $recordFile -Encoding UTF8
Trace-Step 'record written'

if ($Json) {
    $record | ConvertTo-Json -Depth 4
    $exitCode = if ($jobOk) { 0 } else { 1 }
    exit $exitCode
}

Trace-Step 'human summary'; # human summary

Write-Host ''
Write-Host ("=== job {0} in {1}s ===" -f $(if ($jobOk) { 'OK' } else { 'FAILED' }), $wallSeconds)
if ($jobError) { Write-Host "  error: $jobError" }

$detailLines = @()
if ($jobText -match '(?s)--- details ---\r?\n(.*)$') { $detailLines = ($Matches[1] -split "`r?`n") }
if ($detailLines.Count -gt 0) {
    Write-Host '  --- job details ---'
    $detailLines | Select-Object -First 25 | ForEach-Object { Write-Host "  $_" }
    if ($detailLines.Count -gt 25) { Write-Host ("  ... +{0} more lines (see {1})" -f ($detailLines.Count - 25), $recordFile) }
}

Write-Host ''
Write-Host ("=== console delta: {0} entr{1} since cursor {2} -> {3} ===" -f $entries.Count, $(if ($entries.Count -eq 1) { 'y' } else { 'ies' }), $cursor0, $cursor1)
if ($reset)   { Write-Host '  WARNING: the console buffer was RESET -- this delta is incomplete.' }
if ($dropped) { Write-Host '  WARNING: entries were DROPPED by the buffer cap -- this delta is incomplete.' }
if ($compilationFailed) { Write-Host '  COMPILATION FAILED (console_status.groundTruth.compilationFailed = true)' }

if ($compileErrors.Count -gt 0) {
    Write-Host ''
    Write-Host ("=== {0} compile error line(s) ===" -f $compileErrors.Count)
    $compileErrors | Select-Object -First 25 | ForEach-Object { Write-Host "  $_" }
}

if ($entries.Count -gt 0) {
    Write-Host ''
    Write-Host '=== delta (first 20) ==='
    $entries | Select-Object -First 20 | ForEach-Object {
        $m = ($_.message -replace '\s+', ' ').Trim()
        if ($m.Length -gt 150) { $m = $m.Substring(0, 150) + '...' }
        Write-Host ("  [{0,-5}] {1}" -f $_.level, $m)
    }
    if ($entries.Count -gt 20) { Write-Host ("  ... +{0} more" -f ($entries.Count - 20)) }
}

Write-Host ''
Write-Host "record : $recordFile"
Write-Host "cursor : $cursorFile (now $cursor1)"

Trace-Step 'exiting'; $finalCode = if ($jobOk) { 0 } else { 1 }
exit $finalCode

