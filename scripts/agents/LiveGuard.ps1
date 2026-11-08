<#
.SYNOPSIS
    The lab-only guard of Invoke-DeepSeek.ps1, dot-sourced when a run passes -LabRoot.

.DESCRIPTION
    A lab-only run has its working directory moved to the lab, so a relative path cannot land
    in live. While it runs, two sources are compared against the protected folder:

        the run's own tool calls   its edit and write tools, and the text of its shell commands
        Watch-LiveWrites.ps1       every change under the folder, from anyone

    A change event carries no process id, and other chats write to live on purpose, for example
    in a granted Unity slot. So a write alone never stops a run. The run's chain is stopped only
    when the write is tied to the run itself:

        tripped immediately   an edit or write tool call whose path is under the protected folder
        tripped on a write    a shell command that runs a changing git command on the live repo,
                              or that names the exact changed file with a writing verb

    Every other write is reported, never acted on: 'suspect' if the run had a shell command
    running at the time, otherwise 'unattributed'.

    What this cannot do:
    - Prevent. Real dsh reports a tool call after making the write, so the first write lands and
      the caller has to undo it. The guard stops whatever would have come next.
    - Attribute a write hidden in a script, a variable or an absolute .NET path. Reported only.
    - See a folder outside the protected roots. The default list is Assets, ProjectSettings,
      Packages, scripts, tools and artifacts of the live repo; writes under the run's own run dir
      and start marker are ignored.
    - Check a link the run creates. A lab holding a junction or symlink that leads out of it is
      refused before the run starts, but one made during the run is not looked at.
    - Stop a detached child whose parent has already exited. It is not findable from the chain.
    - See past its capacity. A starved watcher is late, and a 64 KB buffer overflow or more than
      2000 events sets lostChanges in the report. A write after the run ends is not seen.
    - Guard a run that does not pass -LabRoot.
    A clean report is therefore not proof: check git status on live after the run as well.
#>

. (Join-Path $PSScriptRoot 'SlotRules.ps1')
. (Join-Path $PSScriptRoot 'BridgeProcess.ps1')
. (Join-Path $PSScriptRoot 'OwnedOutputGuard.ps1')

$script:FileWriteTools = 'write', 'edit'
$script:AttributionWindowSec = 120
$script:SuspectGraceSec = 30
$script:WritingVerbs = 'set-content|add-content|out-file|writealltext|writeallbytes|writealllines|appendall|copy-item|move-item|remove-item|new-item|rename-item|\bcp\b|\bmv\b|\brm\b|\bdel\b|\bcopy\b|\bmove\b|\btee\b|>'
$script:GitChanges = 'apply|am|checkout|restore|reset|stash|merge|rebase|pull|clean|rm|mv|cherry-pick|revert|switch'
$script:GitReadOnlyFlags = '--check|--stat|--numstat|--summary|--dry-run|--cached|\bstash\s+(list|show)\b'

# Lower case, backslashes, drive form: a shell command may spell one path as A:/x, A:\\x or /a/x.
function ConvertTo-GuardText([string] $Text) {
    $t = $Text.ToLowerInvariant().Replace('/', '\')
    $t = [regex]::Replace($t, '\\{2,}', '\')
    return [regex]::Replace($t, '(^|[\s"''=])\\([a-z])\\', '$1$2:\')
}

function Resolve-GuardPath([string] $Path, [string] $Base) {
    $p = (ConvertTo-GuardText $Path).Trim('"', "'", ' ')
    try {
        if (-not [System.IO.Path]::IsPathRooted($p)) { $p = Join-Path $Base $p }
        return ([System.IO.Path]::GetFullPath($p)).TrimEnd('\').ToLowerInvariant()
    }
    catch { return $p }
}

function Test-UnderRoot([string] $Path, [string] $Root) {
    return $Path -eq $Root -or $Path.StartsWith($Root + '\')
}

function Test-UnderAny([string] $Path, $Roots) {
    foreach ($r in $Roots) { if (Test-UnderRoot $Path $r) { return $true } }
    return $false
}

# Where a folder really is once junctions, symlinks and subst are followed; lower case. Null if it cannot be opened.
function Get-RealPath([string] $Path) {
    $final = [ZomberaBridge.Paths]::FinalPath($Path)
    if (-not $final) { return $null }
    return $final.TrimEnd('\').ToLowerInvariant()
}

# Returns the problem as text, or nothing. A lab that holds a protected folder protects nothing.
function Get-LabRootProblem([string] $Lab, [string[]] $Protected) {
    if (-not (Test-Path $Lab -PathType Container)) { return "lab root does not exist, prepare it first: $Lab" }
    $real = Get-RealPath (Resolve-Path $Lab).Path
    if (-not $real) { return "lab root cannot be opened: $Lab" }
    foreach ($root in $Protected) {
        if (-not (Test-Path $root -PathType Container)) { return "protected root does not exist: $root" }
        $p = Get-RealPath (Resolve-Path $root).Path
        if (Test-UnderRoot $real $p) { return "lab root is inside the protected root ${root}, links followed: $Lab -> $real" }
        if (Test-UnderRoot $p $real) { return "lab root contains the protected root ${root}: $Lab" }
    }
    return Get-LabLinkProblem $Lab $real
}

# A junction or symlink in the lab that leads out of it would carry a relative write into live.
function Get-LabLinkProblem([string] $Lab, [string] $RealLab) {
    $scanned = 0
    foreach ($link in [ZomberaBridge.Paths]::FindReparsePoints((Resolve-Path $Lab).Path, [ref]$scanned)) {
        if ($link.StartsWith('?')) { return "cannot list $($link.Substring(1)) in the lab, so a link there cannot be checked" }
        $target = Get-RealPath $link
        if (-not $target) { return "a link in the lab cannot be resolved: $link" }
        if (-not (Test-UnderRoot $target $RealLab)) { return "a link in the lab leads out of it: $link -> $target" }
    }
}

# Returns the problem as text, or nothing.
function Get-WorkDirProblem([string] $Work, [string] $Lab) {
    $w = Get-RealPath (Resolve-Path $Work).Path
    $l = Get-RealPath (Resolve-Path $Lab).Path
    if (-not $w -or -not (Test-UnderRoot $w $l)) { return "work directory is outside the lab root: $Work (lab: $Lab). Omit -WorkDir to use the lab." }
}

# True for a git command that changes the working tree of the live repo. Needs the repo in the
# text: `git -C <repo> ...`, or a `cd <repo>` before it, or a shell tool workdir there. A repo held in
# a variable or a script is not seen, which leaves that write to the report-only path.
function Test-GitChangesLive([string] $Text, [string] $Repo, [bool] $StartsInRepo) {
    $repoPattern = [regex]::Escape($Repo) + '(?=\\?(?:[\s"'']|$))'
    $inRepo = $StartsInRepo
    foreach ($segment in [regex]::Split($Text, ';|&&|\|\||\r?\n')) {
        $cd = [regex]::Match($segment, '^\s*(?:cd|set-location|sl|push-location|pushd)\s+(.+)$')
        if ($cd.Success) { $inRepo = [regex]::IsMatch($cd.Groups[1].Value, '^["'']?' + $repoPattern); continue }
        $git = [regex]::Match($segment, '\bgit(?:\.exe)?["'']?((?:\s+(?:-c\s+\S+|--[\w-]+(?:=\S+)?))*)\s+([\w-]+)')
        if (-not $git.Success) { continue }
        if ($git.Groups[2].Value -notmatch "^(?:$script:GitChanges)$" -or $segment -match $script:GitReadOnlyFlags) { continue }
        $options = $git.Groups[1].Value
        if ($options -match ('-c\s+["'']?' + $repoPattern)) { return $true }
        if ($options -notmatch '-c\s+["'']?[a-z]:\\' -and $inRepo) { return $true }
    }
    return $false
}

function Test-CommandWritesFile([string] $Text, [string] $Path) {
    foreach ($segment in [regex]::Split($Text, ';|&&|\|\||\r?\n')) {
        if ($segment.Contains($Path) -and $segment -match $script:WritingVerbs) { return $true }
    }
    return $false
}

# The live repo is taken to be the parent of the first protected root. Writes under -Exclude are the
# bridge's own (run dir, batch start marker) and are ignored.
function New-LiveGuard([string] $Lab, [string[]] $Protected, [string] $RunDir, [string[]] $Exclude = @()) {
    $paths = @($Protected | ForEach-Object { (Resolve-Path $_).Path })
    $roots = @($paths | ForEach-Object { Resolve-GuardPath $_ '' })
    return @{
        labPath       = (Resolve-Path $Lab).Path
        protectedPaths = $paths
        roots         = $roots
        excludes      = @($Exclude | Where-Object { $_ } | ForEach-Object { Resolve-GuardPath $_ '' })
        repo          = (Split-Path $roots[0])
        cwd           = (Resolve-GuardPath (Resolve-Path $Lab).Path '')
        watchFile     = (Join-Path $RunDir 'live-writes.ndjson')
        verdictFile   = (Join-Path $RunDir 'live-guard.ndjson')
        proc          = $null
        reader        = $null
        ready         = $false
        watcherEnded  = $false
        overflow      = $false
        capped        = $false
        shells        = New-Object System.Collections.ArrayList
        writes        = New-Object System.Collections.ArrayList
        writeCount    = 0
        tripped       = $false
        reason        = ''
        tripPath      = ''
        tripTime      = ''
        stoppedRun    = $false
        stoppedPids   = @()
    }
}

function Start-LiveWatcher($guard, [string] $WatcherScript, [int] $ReadyCapSec = 20) {
    [System.IO.File]::WriteAllText($guard.watchFile, '')
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $PSHOME 'powershell.exe'
    $psi.Arguments = "-NoProfile -ExecutionPolicy Bypass -File `"$WatcherScript`" -Root `"$($guard.protectedPaths -join ';')`" -OutFile `"$($guard.watchFile)`" -ParentPid $PID"
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $null = $proc.Start()
    $proc.StandardInput.Close()
    $null = $proc.StandardOutput.ReadToEndAsync()
    $guard.errTask = $proc.StandardError.ReadToEndAsync()
    $guard.proc = $proc
    $stream = New-Object System.IO.FileStream($guard.watchFile, 'Open', 'Read', 'ReadWrite, Delete')
    $guard.reader = New-Object System.IO.StreamReader($stream)

    $t = Get-Date
    while (-not $guard.ready -and ((Get-Date) - $t).TotalSeconds -lt $ReadyCapSec -and -not $proc.HasExited) {
        $null = Update-LiveGuard $guard
        if (-not $guard.ready) { Start-Sleep -Milliseconds 100 }
    }
    if (-not $guard.ready) { Write-Trace "[live-guard] WARNING watcher not ready after ${ReadyCapSec}s; tool calls are still checked, writes may go unseen" }
}

function Set-GuardTrip($guard, [string] $Reason, [string] $Path) {
    if ($guard.tripped) { return }
    $guard.tripped = $true
    $guard.reason = $Reason
    $guard.tripPath = $Path
    $guard.tripTime = (Get-Date).ToString('o')
    Write-Trace "[live-guard] TRIPPED $($guard.tripTime) $Path :: $Reason"
}

function Add-GuardToolEvent($guard, [string] $Line) {
    if (-not $Line.StartsWith('{"type":"tool_')) { return }
    try { $e = $Line | ConvertFrom-Json } catch { return }
    if ($e.type -eq 'tool_result') { Close-GuardShell $guard $e.callId; return }
    if ($e.type -ne 'tool_call' -or -not $e.input) { return }
    if ($script:FileWriteTools -contains $e.tool) { Test-GuardFileTool $guard $e; return }
    if ($e.tool -eq 'working_directory') { $guard.cwd = Resolve-GuardPath "$($e.input.cd)" $guard.cwd; return }
    if ($script:ShellTools -contains $e.tool) { Add-GuardShell $guard $e }
}

function Test-GuardFileTool($guard, $toolCall) {
    $path = Resolve-GuardPath "$($toolCall.input.file_path)" $guard.cwd
    if ((Test-UnderAny $path $guard.roots) -and -not (Test-UnderAny $path $guard.excludes)) { Set-GuardTrip $guard "$($toolCall.tool) tool call on a protected path" $path }
    $ownedProblem = Get-OwnedOutputPathProblem $path
    if ($ownedProblem) { Set-GuardTrip $guard "$($toolCall.tool) tool call on owned pipeline output: $ownedProblem" $path }
}

function Add-GuardShell($guard, $toolCall) {
    $workdir = $guard.cwd
    if ($toolCall.input.workdir) { $workdir = Resolve-GuardPath "$($toolCall.input.workdir)" $guard.cwd }
    if ($guard.shells.Count -ge 200) { $guard.shells.RemoveAt(0) }
    [void]$guard.shells.Add(@{
        id = $toolCall.callId; startedAt = Get-Date; endedAt = $null
        text = ConvertTo-GuardText "$($toolCall.input.command)"
        inRepo = ($workdir -eq $guard.repo)
    })
}

function Close-GuardShell($guard, [string] $CallId) {
    foreach ($s in $guard.shells) {
        if ($s.id -eq $CallId -and -not $s.endedAt) { $s.endedAt = Get-Date; return }
    }
}

# 'attributed', 'suspect' or 'unattributed'. The second value is why.
function Get-WriteClass($guard, [string] $Path, [datetime] $Now) {
    $suspect = $false
    foreach ($s in $guard.shells) {
        if (($Now - $s.startedAt).TotalSeconds -gt $script:AttributionWindowSec) { continue }
        if (Test-GitChangesLive $s.text $guard.repo $s.inRepo) { return 'attributed', 'a git command of this run changes the live repo' }
        if (Test-CommandWritesFile $s.text $Path) { return 'attributed', 'a shell command of this run writes this file by name' }
        if (-not $s.endedAt -or ($Now - $s.endedAt).TotalSeconds -le $script:SuspectGraceSec) { $suspect = $true }
    }
    if ($suspect) { return 'suspect', 'a shell command of this run was running; it may or may not be this run' }
    return 'unattributed', 'no shell command of this run was running'
}

function Add-GuardWrite($guard, $record) {
    $path = Resolve-GuardPath "$($record.path)" ''
    if (Test-UnderAny $path $guard.excludes) { return }
    $class, $why = if ($guard.tripped) { 'after-trip', 'seen after the guard tripped' } else { Get-WriteClass $guard $path (Get-Date) }
    $guard.writeCount++
    if ($guard.writes.Count -lt 50) {
        [void]$guard.writes.Add([ordered]@{ time = $record.time; change = $record.change; path = $record.path; class = $class })
    }
    $verdict = ([ordered]@{ time = $record.time; change = $record.change; path = $record.path; class = $class; why = $why } | ConvertTo-Json -Compress)
    [System.IO.File]::AppendAllText($guard.verdictFile, $verdict + "`r`n")
    if ($class -eq 'attributed') { Set-GuardTrip $guard $why $path; return }
    if ($class -ne 'after-trip' -and $guard.writeCount -le 5) { Write-Trace "[live-guard] ALARM, not stopping the run: $($record.time) $($record.path) is $class ($why)" }
}

# Reads what the watcher has written since last time. Returns whether the run should stop.
function Update-LiveGuard($guard) {
    if ($guard.reader) {
        while ($null -ne ($line = $guard.reader.ReadLine())) {
            if (-not $line.Trim()) { continue }
            try { $r = $line | ConvertFrom-Json } catch { continue }
            switch ($r.type) {
                'ready' { $guard.ready = $true }
                'overflow' { $guard.overflow = $true; Write-Trace "[live-guard] WARNING the watcher lost changes: $($r.message)" }
                'capped' { $guard.capped = $true }
                'write' { Add-GuardWrite $guard $r }
            }
        }
    }
    return [bool]$guard.tripped
}

# Gives an idle-priority watcher a moment to catch up, then stops it by its own PID.
function Complete-LiveGuard($guard) {
    if (-not $guard.proc) { return }
    Start-Sleep -Milliseconds 1500
    $null = Update-LiveGuard $guard
    $guard.watcherEnded = $guard.proc.HasExited
    $null = Stop-ProcessChain $guard.proc.Id
    $null = $guard.proc.WaitForExit(3000)
    $null = Update-LiveGuard $guard
    if ($guard.reader) { $guard.reader.Dispose() }
}

function Get-LiveGuardReport($guard) {
    return [ordered]@{
        labRoot       = $guard.labPath
        protectedRoot = $guard.protectedPaths[0]
        protectedRoots = @($guard.protectedPaths)
        watcher       = $(if (-not $guard.ready) { 'not-ready' } elseif ($guard.watcherEnded) { 'died' } else { 'ran' })
        lostChanges   = [bool]($guard.overflow -or $guard.capped)
        tripped       = [bool]$guard.tripped
        reason        = $guard.reason
        path          = $guard.tripPath
        time          = $guard.tripTime
        stoppedRun    = [bool]$guard.stoppedRun
        stoppedPids   = @($guard.stoppedPids)
        writeCount    = $guard.writeCount
        writes        = @($guard.writes)
    }
}
