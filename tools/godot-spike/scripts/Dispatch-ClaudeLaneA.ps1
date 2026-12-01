<#
.SYNOPSIS
  Headless Antigravity -> External Claude CLI Bridge dispatcher for Godot Marathon Lane A (World/GFX).
  Uses authenticated claude.exe -p --output-format stream-json strictly inside A:\ZomberaTemp\wt-godot-claude
  with unbuffered async Process I/O (AutoFlush), real-time heartbeat in cli-runs/<TaskId>-live.txt,
  60s console progress heartbeat, hard wall-clock + no-edit bash-loop watchdogs (EXP-028), and
  anti-Blender-poll + fast single-shot guardrails. Windows PowerShell 5.1 compatible.
#>
param(
    [Parameter(Mandatory = $true)][string]$TaskId,
    [string]$Brief = "",
    [string]$BriefFile = "",
    [string]$Model = "opus",
    [ValidateSet('', 'low', 'medium', 'high', 'max')][string]$Effort = "",
    [int]$FastVisualFrames = 15,
    [int]$MaxMinutes = 25,
    [int]$NoEditFastFailMinutes = 6,
    [int]$IdleBashLimitMinutes = 15,
    [int]$HeartbeatSeconds = 60,
    [bool]$AutoSalvageCommit = $true,
    [string]$WorkpackFile = "",
    [string]$Worktree = "A:\ZomberaTemp\wt-godot-claude",
    [switch]$ZeroGpu,
    [switch]$NoAutoWorkpack,
    [switch]$DryRun,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
if (-not [string]::IsNullOrWhiteSpace($BriefFile)) {
    if (-not (Test-Path -LiteralPath $BriefFile)) { throw "BriefFile not found: $BriefFile" }
    $Brief = [IO.File]::ReadAllText($BriefFile, [System.Text.Encoding]::UTF8)
}
if ([string]::IsNullOrWhiteSpace($Brief)) { throw "Provide either -Brief or -BriefFile." }
$claudeExe = Join-Path $env:USERPROFILE '.local\bin\claude.exe'
$worktree = $Worktree
$branchName = ([string](& git -C $worktree rev-parse --abbrev-ref HEAD 2>$null | Select-Object -First 1)).Trim()
if ([string]::IsNullOrWhiteSpace($branchName)) { $branchName = 'godot/claude-world-gfx' }
$isTrackA = ($worktree -ieq 'A:\ZomberaTemp\wt-godot-claude')
$logRoot = 'A:\Zombera\artifacts\godot-factory\claude\dispatches'
$liveDir = 'A:\Zombera\artifacts\godot-factory\claude\cli-runs'
$dispatchMetricsPath = 'A:\Zombera\artifacts\godot-factory\claude\dispatch-metrics.jsonl'
New-Item -ItemType Directory -Force -Path $logRoot | Out-Null
New-Item -ItemType Directory -Force -Path $liveDir | Out-Null

if (-not (Test-Path -LiteralPath $claudeExe)) { throw "Claude CLI not found at $claudeExe" }
if (-not (Test-Path -LiteralPath $worktree)) { throw "Track A worktree missing: $worktree" }

# Verify CLI OAuth auth status first (never bypass auth) & detect --effort support (EXP-045)
$authRaw = & $claudeExe auth status 2>&1
$authJson = $authRaw | Out-String | ConvertFrom-Json
if (-not $authJson.loggedIn) { throw "Claude CLI is not signed in. Run: & '$claudeExe' auth login" }
$cliHelpTxt = (& $claudeExe --help 2>&1) -join "`n"
$cliSupportsEffort = ($cliHelpTxt -match '--effort\b')
$effortApplied = (-not [string]::IsNullOrWhiteSpace($Effort) -and $cliSupportsEffort)
$verifMatch = [regex]::Match($Brief, '(?mi)^##\s*Verification\b')
$briefFixBody = if ($verifMatch.Success) { $Brief.Substring(0, $verifMatch.Index) } else { $Brief }
$briefNumberedItems = ([regex]::Matches($briefFixBody, '(?m)^\s*\d+[\.\)]\s+')).Count
if ($briefNumberedItems -gt 4) {
    Write-Host "[LANE_A_BRIEF_WARN] Brief has $briefNumberedItems numbered items (> 4). 3-fix briefs hit 100% first-pass commit rate and avoid thinking stalls."
}

function Get-DirtyTrackAFiles([string]$Repo) {
    return @(& git -C $Repo status --short 2>$null | Where-Object { $_ -notmatch '^\?\? tools/(offline-world/simhost|orch-hub/src/.+/bin)/' -and -not [string]::IsNullOrWhiteSpace($_) })
}

function Get-WorktreeFingerprint([string]$Repo) {
    $head = ([string](& git -C $Repo rev-parse HEAD 2>$null | Select-Object -First 1)).Trim()
    $st = @(Get-DirtyTrackAFiles $Repo)
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.Append($head).Append('|').Append($st.Count)
    foreach ($entry in $st) {
        $rel = if ($entry.Length -gt 3) { $entry.Substring(3).Trim().Trim('"') } else { $entry.Trim() }
        $full = Join-Path $Repo ($rel -replace '/', '\')
        $stamp = if (Test-Path -LiteralPath $full -PathType Leaf) {
            $fi = Get-Item -LiteralPath $full -ErrorAction SilentlyContinue
            if ($null -ne $fi) { "$($fi.Length):$($fi.LastWriteTimeUtc.Ticks)" } else { '0' }
        } else { 'dir' }
        [void]$sb.Append(';').Append($entry.Trim()).Append('=').Append($stamp)
    }
    return [pscustomobject]@{ Key = $sb.ToString(); DirtyCount = $st.Count }
}

function Stop-ProcessTree([int]$RootProcId) {
    if ($RootProcId -le 0) { return }
    try { & taskkill /PID $RootProcId /T /F 2>$null | Out-Null } catch {}
    try { Stop-Process -Id $RootProcId -Force -ErrorAction SilentlyContinue } catch {}
}

function Test-WorktreeHasHttpQaPlan([string]$RepoRoot) {
    $searchDir = Join-Path $RepoRoot 'tools\godot-spike\scripts'
    if (-not (Test-Path -LiteralPath $searchDir)) { return $false }
    foreach ($bf in [System.IO.Directory]::EnumerateFiles($searchDir, 'GodotHttpControlBridge*.cs', [System.IO.SearchOption]::AllDirectories)) {
        try {
            if ([System.IO.File]::ReadAllText($bf).IndexOf('/qa/plan', [System.StringComparison]::Ordinal) -ge 0) { return $true }
        } catch {}
    }
    return $false
}

function Resolve-VisualInvariantsScript([string]$RepoRoot) {
    $cands = @(
        (Join-Path $RepoRoot 'tools\godot-spike\scripts\Verify-GodotVisualInvariants.ps1'),
        (Join-Path $PSScriptRoot 'Verify-GodotVisualInvariants.ps1'),
        'A:\ZomberaTemp\wt-godot-agy\tools\godot-spike\scripts\Verify-GodotVisualInvariants.ps1'
    )
    foreach ($c in $cands) { if (Test-Path -LiteralPath $c) { return $c } }
    return ''
}

function Resolve-AutoWorkpackFile([string]$ExplicitPath, [switch]$Disabled) {
    if ($Disabled) { return '' }
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        if (-not (Test-Path -LiteralPath $ExplicitPath)) { throw "WorkpackFile not found: $ExplicitPath" }
        return (Resolve-Path -LiteralPath $ExplicitPath).Path
    }
    $intRoot = 'A:\Zombera\artifacts\godot-factory\integrated'
    if (-not (Test-Path -LiteralPath $intRoot)) { return '' }
    $cands = @(Get-ChildItem -LiteralPath $intRoot -Directory -Filter 'gate-3-r*' -ErrorAction SilentlyContinue |
        ForEach-Object {
            $wp = Join-Path $_.FullName 'lane-a-workpack.md'
            if (Test-Path -LiteralPath $wp -PathType Leaf) {
                $m = [regex]::Match($_.Name, '(\d+)$')
                [pscustomobject]@{ Round = $(if ($m.Success) { [int]$m.Groups[1].Value } else { 0 }); Path = $wp }
            }
        } | Sort-Object Round -Descending)
    if ($cands.Count -gt 0) { return $cands[0].Path }
    return ''
}

$visualCheckFrames = if ($FastVisualFrames -gt 0) { $FastVisualFrames } else { 15 }
$hasHttpQaPlan = Test-WorktreeHasHttpQaPlan $worktree
$visualCheckMode = if ($hasHttpQaPlan) { 'fast-http-single-shot' } else { 'qa-suite-fast-frames' }
$invScriptResolved = Resolve-VisualInvariantsScript $worktree
$resolvedWorkpack = Resolve-AutoWorkpackFile $WorkpackFile -Disabled:$NoAutoWorkpack
$workpackInjected = $false; $workpackPath = ''; $workpackLines = 0; $workpackSection = ''
if (-not [string]::IsNullOrWhiteSpace($resolvedWorkpack)) {
    $sameAsBrief = (-not [string]::IsNullOrWhiteSpace($BriefFile)) -and (Test-Path -LiteralPath $BriefFile) -and (((Resolve-Path -LiteralPath $BriefFile).Path) -ieq $resolvedWorkpack)
    $wpArr = [IO.File]::ReadAllLines($resolvedWorkpack, [System.Text.Encoding]::UTF8)
    if (-not $sameAsBrief -and $wpArr.Length -gt 0 -and $wpArr.Length -lt 200) {
        $workpackInjected = $true; $workpackPath = $resolvedWorkpack; $workpackLines = $wpArr.Length
        $wpRule = '2-MINUTE FIRST-EDIT RULE (EXP-042): Start your first Edit within 2 minutes using the anchored `file:line` index below — skip full-file exploratory reads on anchored files!'
        $workpackSection = "`n`n## Auto-Injected Lane A Workpack v2 (Jump Directly To Anchored Lines)`n$wpRule`n`n" + (($wpArr -join "`n").TrimEnd())
    }
}

$rule6Text = if ($hasHttpQaPlan) {
    "6. FAST INTERMEDIATE VISUAL CHECKS (EXP-016 / EXP-027 / EXP-034): This worktree supports HTTP /qa/plan. For quick 1-3 shot checks (e.g. shots 02, 03, 08), PREFER powershell -NoProfile -ExecutionPolicy Bypass -File tools/godot-spike/scripts/Capture-GodotSingleShotFast.ps1 -Shots 02,03,08 -OutDir <dir> (~5-8 s warm HTTP vs ~95 s cold, 15x+ faster!). When you need all 8 shots for an intermediate check, run Capture-GodotQaSuite.ps1 -NoBuild -Frames $visualCheckFrames -OutDir <dir>, and run -Frames 120 ONLY ONCE on your final pre-commit capture!"
} else {
    "6. FAST INTERMEDIATE VISUAL CHECKS (EXP-016 / EXP-034): This worktree does NOT expose HTTP /qa/plan yet, so DO NOT call Capture-GodotSingleShotFast.ps1 (it will fail fast to avoid hanging). Instead, for fast intermediate visual checks, run powershell -NoProfile -ExecutionPolicy Bypass -File tools/godot-spike/scripts/Capture-GodotQaSuite.ps1 -NoBuild -Frames $visualCheckFrames -OutDir <dir> (~25 s), and run -Frames 120 ONLY ONCE on your final pre-commit capture!"
}
$rule8Text = if (-not [string]::IsNullOrWhiteSpace($invScriptResolved)) {
    "8. PRE-COMMIT VISUAL & SHADER INVARIANTS (EXP-032 / EXP-034): Before committing shader, MultiMesh, or lighting edits, run: powershell -NoProfile -ExecutionPolicy Bypass -File `"$invScriptResolved`" -Worktree $worktree (checks float32 world-coord wrapping in .gdshader, .SrgbToLinear() on MultiMesh SetInstanceColor, and active night OmniLight cap <= 6)."
} else {
    "8. PRE-COMMIT VISUAL & SHADER INVARIANTS (EXP-032): Verify float32 world-coord wrapping in .gdshader, .SrgbToLinear() on MultiMesh SetInstanceColor, and active night OmniLight cap <= 6 before committing."
}

$stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
$promptPath = Join-Path $logRoot "$stamp-$TaskId.prompt.txt"
$outLog = Join-Path $logRoot "$stamp-$TaskId.stream.jsonl"
$errLog = Join-Path $logRoot "$stamp-$TaskId.err.log"
$liveFile = Join-Path $liveDir "$TaskId-live.txt"

$gpuRuleText = if ($ZeroGpu) {
    "2. STRICTLY ZERO-GPU MODE: The user is actively playing Godot live on desktop right now. NEVER launch windowed Godot, NEVER capture screenshots, and NEVER acquire .gpu.lock! Verify strictly via dotnet build + Check-GodotArchitectureGuardrails.ps1 + Godot --headless -- --smoke-test ONLY."
} else {
    "2. Wrap all real-GPU D3D12 Godot captures with tools/godot-spike/scripts/Acquire-GodotGpuLock.ps1."
}
$commitRuleText = if ($isTrackA) {
    "4. Update A:\Zombera\artifacts\godot-factory\claude\state.json and commit cleanly on $branchName when verified."
} else {
    "4. Commit cleanly on $branchName inside $worktree when verified (do NOT modify claude\state.json or any other worktree)."
}
$roleTitle = if ($isTrackA) {
    "You are External Claude Marathon Director owning Lane A (World, Kits, Streetscape, Lighting, VFX, QA)`nstrictly inside worktree $worktree (branch $branchName)."
} else {
    "You are External Claude CLI Parity Engineer owning task $TaskId`nstrictly inside worktree $worktree (branch $branchName)."
}

$fullPrompt = @"
$roleTitle

HARD RULES:
1. NEVER edit Unity Assets/, ProjectSettings/, or A:\ZomberaTemp\wt-godot-agy.
$gpuRuleText
3. Keep all .cs files < 500 lines, 0 warnings, 0 errors.
$commitRuleText
5. NON-INTERACTIVE HEADLESS CLI RULE: You are running under claude -p. NEVER launch long commands with run_in_background and end your turn to wait — claude -p exits immediately and kills background jobs! Always execute dotnet build, verification, and git commit SYNCHRONOUSLY before your final message.
$rule6Text
7. NEVER POLL OR WAIT FOR BACKGROUND PROCESSES (EXP-028): NEVER poll, sleep, or wait for external background processes. Watchdog enforces a hard $MaxMinutes-minute wall-clock limit and $NoEditFastFailMinutes-minute no-edit kill.
$rule8Text

ASSIGNED TASK ($TaskId):
$Brief$workpackSection
"@

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[IO.File]::WriteAllText($promptPath, $fullPrompt, $utf8NoBom)

# Guard against colliding with an active Claude Desktop / CLI edit session in wt-godot-claude
$dirty = @(Get-DirtyTrackAFiles $worktree)
if ($dirty.Count -gt 0 -and -not $Force) {
    $msg = "wt-godot-claude has $($dirty.Count) active uncommitted Track A changes (likely active Claude session). Pass -Force or wait for commit."
    if ($DryRun) {
        [ordered]@{
            ok = $true; dryRun = $true; readyToDispatch = $false; reason = $msg
            authEmail = $authJson.email; worktree = $worktree; zeroGpu = [bool]$ZeroGpu; dirtyCount = $dirty.Count
            effort = $Effort; cliSupportsEffort = $cliSupportsEffort; effortApplied = $effortApplied
            noEditFastFailMinutes = $NoEditFastFailMinutes; briefNumberedItems = $briefNumberedItems
            worktreeHasHttpQaPlan = $hasHttpQaPlan; visualCheckMode = $visualCheckMode
            visualInvariantsScript = $invScriptResolved
            workpackInjected = $workpackInjected; workpackPath = $workpackPath; workpackLines = $workpackLines
            maxMinutes = $MaxMinutes; idleBashLimitMinutes = $IdleBashLimitMinutes
            autoSalvageCommit = $AutoSalvageCommit; antiBlenderPollRule = $true; promptPath = $promptPath
        } | ConvertTo-Json -Compress
        exit 0
    }
    throw $msg
}

$cliArgs = @(
    '-p', '--model', $Model, '--output-format', 'stream-json', '--verbose',
    '--permission-mode', 'bypassPermissions',
    '--add-dir', $worktree, '--add-dir', 'A:\Zombera\artifacts\godot-factory\claude'
)
if ($effortApplied) { $cliArgs += @('--effort', $Effort) }

if ($DryRun) {
    [ordered]@{
        ok = $true; dryRun = $true; readyToDispatch = $true
        claudeExe = $claudeExe; authEmail = $authJson.email; subscription = $authJson.subscriptionType
        worktree = $worktree; zeroGpu = [bool]$ZeroGpu; fastVisualFrames = $visualCheckFrames
        effort = $Effort; cliSupportsEffort = $cliSupportsEffort; effortApplied = $effortApplied
        noEditFastFailMinutes = $NoEditFastFailMinutes; briefNumberedItems = $briefNumberedItems
        worktreeHasHttpQaPlan = $hasHttpQaPlan; visualCheckMode = $visualCheckMode
        visualInvariantsScript = $invScriptResolved
        workpackInjected = $workpackInjected; workpackPath = $workpackPath; workpackLines = $workpackLines
        maxMinutes = $MaxMinutes; idleBashLimitMinutes = $IdleBashLimitMinutes
        heartbeatSeconds = $HeartbeatSeconds; autoSalvageCommit = $AutoSalvageCommit
        antiBlenderPollRule = $true; visualInvariantsRule = ($invScriptResolved -ne '')
        dispatchMetricsPath = $dispatchMetricsPath; promptPath = $promptPath
        streamLog = $outLog; liveHeartbeat = $liveFile
    } | ConvertTo-Json -Compress
    exit 0
}

function Format-LiveHeartbeat([string]$JsonLine, [int]$EventCount) {
    $ts = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    $evType = 'raw'; $detail = ''
    try {
        $obj = $JsonLine | ConvertFrom-Json
        if ($null -ne $obj.type) { $evType = [string]$obj.type }
        if ($null -ne $obj.subtype) { $evType = "$evType/$($obj.subtype)" }
        if ($null -ne $obj.message -and $null -ne $obj.message.content) {
            foreach ($c in @($obj.message.content)) {
                if ($c.type -eq 'tool_use' -and $null -ne $c.name) { $detail = "tool=$($c.name)"; break }
                if ($c.type -eq 'text' -and $null -ne $c.text) { $detail = ([string]$c.text -replace '\s+', ' ').Trim(); break }
            }
        } elseif ($null -ne $obj.result) {
            $detail = ([string]$obj.result -replace '\s+', ' ').Trim()
        }
    } catch { $detail = ($JsonLine -replace '\s+', ' ').Trim() }
    if ($detail.Length -gt 140) { $detail = $detail.Substring(0, 140) + '...' }
    return "[$ts] task=$TaskId events=$EventCount type=$evType $detail".Trim()
}

$escapedArgs = ($cliArgs | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $claudeExe; $psi.Arguments = $escapedArgs; $psi.WorkingDirectory = $worktree
$psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
$psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
$psi.StandardOutputEncoding = $utf8NoBom; $psi.StandardErrorEncoding = $utf8NoBom

$proc = New-Object System.Diagnostics.Process; $proc.StartInfo = $psi
$outWriter = New-Object System.IO.StreamWriter($outLog, $false, $utf8NoBom); $outWriter.AutoFlush = $true
$errWriter = New-Object System.IO.StreamWriter($errLog, $false, $utf8NoBom); $errWriter.AutoFlush = $true
$eventCount = 0; $streamBytes = 0L; $exit = -1; $timedOut = $false; $timeoutReason = ''
$startedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
$dispatchSw = [System.Diagnostics.Stopwatch]::StartNew()
$fp = Get-WorktreeFingerprint $worktree
$lastEditAt = Get-Date
$lastHeartbeatAt = Get-Date
$dirtyFileCount = $fp.DirtyCount
$firstEditSec = $null
$thinkingTokensMax = 0

try {
    [IO.File]::WriteAllText($liveFile, "[$startedUtc] task=$TaskId events=0 type=starting model=$Model effort=$Effort maxMin=$MaxMinutes fastFailMin=$NoEditFastFailMinutes", $utf8NoBom)
    [void]$proc.Start()
    $proc.StandardInput.Write($fullPrompt)
    $proc.StandardInput.Close()

    $outTask = $proc.StandardOutput.ReadLineAsync()
    $errTask = $proc.StandardError.ReadLineAsync()
    $outDone = $false; $errDone = $false

    while (-not ($outDone -and $errDone)) {
        $waitList = New-Object System.Collections.Generic.List[System.Threading.Tasks.Task]
        if (-not $outDone) { $waitList.Add($outTask) }
        if (-not $errDone) { $waitList.Add($errTask) }
        if ($waitList.Count -gt 0) { [void][System.Threading.Tasks.Task]::WaitAny($waitList.ToArray(), 250) }

        if (-not $outDone -and $outTask.IsCompleted) {
            $line = $outTask.Result
            if ($null -eq $line) { $outDone = $true }
            else {
                $outWriter.WriteLine($line)
                $streamBytes += $utf8NoBom.GetByteCount($line) + 2
                $eventCount++
                if ($line.IndexOf('"thinking_tokens"', [System.StringComparison]::Ordinal) -ge 0) {
                    $tm = [regex]::Match($line, '"estimated_tokens"\s*:\s*(\d+)')
                    if ($tm.Success) { $tk = [int]$tm.Groups[1].Value; if ($tk -gt $thinkingTokensMax) { $thinkingTokensMax = $tk } }
                }
                [IO.File]::WriteAllText($liveFile, (Format-LiveHeartbeat $line $eventCount), $utf8NoBom)
                $outTask = $proc.StandardOutput.ReadLineAsync()
            }
        }
        if (-not $errDone -and $errTask.IsCompleted) {
            $eLine = $errTask.Result
            if ($null -eq $eLine) { $errDone = $true }
            else { $errWriter.WriteLine($eLine); $errTask = $proc.StandardError.ReadLineAsync() }
        }

        $now = Get-Date
        if ($HeartbeatSeconds -gt 0 -and ($now - $lastHeartbeatAt).TotalSeconds -ge $HeartbeatSeconds) {
            $curFp = Get-WorktreeFingerprint $worktree
            $dirtyFileCount = $curFp.DirtyCount
            if ($null -eq $firstEditSec -and ($curFp.DirtyCount -gt 0 -or $curFp.Key -ne $fp.Key)) { $firstEditSec = [math]::Round($dispatchSw.Elapsed.TotalSeconds, 2) }
            if ($curFp.Key -ne $fp.Key) { $fp = $curFp; $lastEditAt = $now }
            $elapsedMin = [math]::Round($dispatchSw.Elapsed.TotalMinutes, 1)
            $streamMB = [math]::Round($streamBytes / 1048576.0, 2)
            $sinceEditMin = [math]::Round(($now - $lastEditAt).TotalMinutes, 1)
            $feStr = if ($null -ne $firstEditSec) { "${firstEditSec}s" } else { 'pending' }
            Write-Host "[LANE_A_HEARTBEAT] task=$TaskId elapsedMin=$elapsedMin/$MaxMinutes streamMB=$streamMB dirtyFiles=$dirtyFileCount firstEdit=$feStr thinkingMax=$thinkingTokensMax sinceEditMin=$sinceEditMin events=$eventCount"
            $lastHeartbeatAt = $now
        }

        if ($NoEditFastFailMinutes -gt 0 -and $null -eq $firstEditSec -and $dispatchSw.Elapsed.TotalMinutes -ge $NoEditFastFailMinutes) {
            $curFp = Get-WorktreeFingerprint $worktree
            $dirtyFileCount = $curFp.DirtyCount
            if ($curFp.DirtyCount -gt 0 -or $curFp.Key -ne $fp.Key) {
                $firstEditSec = [math]::Round($dispatchSw.Elapsed.TotalSeconds, 2); $fp = $curFp; $lastEditAt = $now
            } else {
                $timedOut = $true; $timeoutReason = "thinking_stall_no_edits_${NoEditFastFailMinutes}m"; $exit = 124
                Write-Host "[LANE_A_WATCHDOG] KILL task=$TaskId reason=$timeoutReason elapsedMin=$([math]::Round($dispatchSw.Elapsed.TotalMinutes, 1)) thinkingMax=$thinkingTokensMax dirtyFiles=0 streamMB=$([math]::Round($streamBytes / 1048576.0, 2))"
                Stop-ProcessTree $proc.Id
                break
            }
        }

        if ($MaxMinutes -gt 0 -and $dispatchSw.Elapsed.TotalMinutes -ge $MaxMinutes) {
            $timedOut = $true; $timeoutReason = "hard_wall_clock_${MaxMinutes}m"; $exit = 124
            Write-Host "[LANE_A_WATCHDOG] KILL task=$TaskId reason=$timeoutReason elapsedMin=$([math]::Round($dispatchSw.Elapsed.TotalMinutes, 1)) streamMB=$([math]::Round($streamBytes / 1048576.0, 2))"
            Stop-ProcessTree $proc.Id
            break
        }

        if ($IdleBashLimitMinutes -gt 0 -and $eventCount -gt 0 -and ($now - $lastEditAt).TotalMinutes -ge $IdleBashLimitMinutes) {
            $curFp = Get-WorktreeFingerprint $worktree
            $dirtyFileCount = $curFp.DirtyCount
            if ($null -eq $firstEditSec -and ($curFp.DirtyCount -gt 0 -or $curFp.Key -ne $fp.Key)) { $firstEditSec = [math]::Round($dispatchSw.Elapsed.TotalSeconds, 2) }
            if ($curFp.Key -ne $fp.Key) {
                $fp = $curFp; $lastEditAt = $now
            } else {
                $timedOut = $true; $timeoutReason = "no_file_edits_${IdleBashLimitMinutes}m_loop"; $exit = 124
                Write-Host "[LANE_A_WATCHDOG] KILL task=$TaskId reason=$timeoutReason elapsedMin=$([math]::Round($dispatchSw.Elapsed.TotalMinutes, 1)) dirtyFiles=$dirtyFileCount streamMB=$([math]::Round($streamBytes / 1048576.0, 2))"
                Stop-ProcessTree $proc.Id
                break
            }
        }
    }

    if (-not $timedOut) {
        $proc.WaitForExit()
        $exit = $proc.ExitCode
    } else {
        try { [void]$proc.WaitForExit(3000) } catch {}
    }
    if ($null -eq $firstEditSec) {
        $endFp = Get-WorktreeFingerprint $worktree
        if ($endFp.DirtyCount -gt 0 -or $endFp.Key -ne $fp.Key) { $firstEditSec = [math]::Round($dispatchSw.Elapsed.TotalSeconds, 2) }
    }

    # EXP-032 Upgrade #3: Watchdog Auto-Salvage Commit (90s bounded commit-only pass if dirty Track A edits exist)
    $salvaged = $false; $salvageSha = ''; $salvageDurationSec = 0.0
    $postDirty = @(Get-DirtyTrackAFiles $worktree | Where-Object { $_ -match 'tools/godot-spike/' })
    $dirtyFileCount = $postDirty.Count
    if ($timedOut -and $AutoSalvageCommit -and $postDirty.Count -gt 0) {
        $beforeHead = ([string](& git -C $worktree rev-parse --short HEAD 2>$null | Select-Object -First 1)).Trim()
        Write-Host "[LANE_A_SALVAGE] Launching bounded 90s commit-only salvage pass for $($postDirty.Count) dirty file(s)..."
        $salvagePrompt = @"
WATCHDOG SALVAGE COMMIT PASS (HARD 90s LIMIT) inside A:\ZomberaTemp\wt-godot-claude (branch godot/claude-world-gfx).
DO NOT add new features, DO NOT launch Godot or capture screenshots, and DO NOT sleep or poll any process.
1. Run: dotnet build tools/godot-spike/ZomberaGodotSpike.csproj -c Debug --no-restore --nologo --verbosity minimal
2. If build exits 0 with 0 errors: stage ONLY modified/new Track A files under tools/godot-spike/ (never bin/, obj/, or Unity Assets/) and run git commit with a concise message describing the completed changes from task '$TaskId'.
3. If build fails: fix ONLY the compile error quickly or exit without committing broken code.
"@
        $salPsi = New-Object System.Diagnostics.ProcessStartInfo
        $salPsi.FileName = $claudeExe; $salPsi.Arguments = $escapedArgs; $salPsi.WorkingDirectory = $worktree
        $salPsi.UseShellExecute = $false; $salPsi.CreateNoWindow = $true
        $salPsi.RedirectStandardInput = $true; $salPsi.RedirectStandardOutput = $true; $salPsi.RedirectStandardError = $true
        $salSw = [System.Diagnostics.Stopwatch]::StartNew()
        $salProc = New-Object System.Diagnostics.Process; $salProc.StartInfo = $salPsi
        try {
            [void]$salProc.Start()
            $salProc.StandardInput.Write($salvagePrompt); $salProc.StandardInput.Close()
            $salOutT = $salProc.StandardOutput.ReadToEndAsync(); $salErrT = $salProc.StandardError.ReadToEndAsync()
            if (-not $salProc.WaitForExit(90000)) {
                Stop-ProcessTree $salProc.Id
                try { [void]$salProc.WaitForExit(2000) } catch {}
            }
            $afterHead = ([string](& git -C $worktree rev-parse --short HEAD 2>$null | Select-Object -First 1)).Trim()
            if (-not [string]::IsNullOrEmpty($afterHead) -and $afterHead -ne $beforeHead) {
                $salvaged = $true; $salvageSha = $afterHead
                Write-Host "[LANE_A_SALVAGE] SUCCESS committed $beforeHead -> $afterHead"
            } else {
                Write-Host "[LANE_A_SALVAGE] No new commit produced (HEAD remained $beforeHead)"
            }
        } catch {
            Write-Host "[LANE_A_SALVAGE] Salvage pass error: $($_.Exception.Message)"
        } finally {
            $salSw.Stop(); $salvageDurationSec = [math]::Round($salSw.Elapsed.TotalSeconds, 2)
            try { $salProc.Dispose() } catch {}
        }
    }

    $finishedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    $termType = if ($timedOut) { $(if ($salvaged) { "timed_out_salvaged/$timeoutReason" } else { "timed_out/$timeoutReason" }) } else { 'exited' }
    [IO.File]::WriteAllText($liveFile, "[$finishedUtc] task=$TaskId events=$eventCount type=$termType exitCode=$exit salvaged=$salvaged", $utf8NoBom)
} finally {
    $dispatchSw.Stop()
    $finishedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    $durationSec = [math]::Round($dispatchSw.Elapsed.TotalSeconds, 2)
    $streamMB = [math]::Round($streamBytes / 1048576.0, 2)
    try {
        $metricRow = ([ordered]@{
            taskId = $TaskId; model = $Model; effort = $Effort; effortApplied = $effortApplied; worktree = $worktree; zeroGpu = [bool]$ZeroGpu
            startedUtc = $startedUtc; finishedUtc = $finishedUtc
            durationSec = $durationSec; firstEditSec = $firstEditSec; thinkingTokensMax = $thinkingTokensMax
            events = $eventCount; streamMB = $streamMB; briefNumberedItems = $briefNumberedItems
            workpackInjected = $workpackInjected; workpackPath = $workpackPath
            exitCode = $exit; timedOut = $timedOut; timeoutReason = $timeoutReason
            autoSalvageCommit = $AutoSalvageCommit; salvaged = $salvaged; salvageSha = $salvageSha; salvageDurationSec = $salvageDurationSec
            maxMinutes = $MaxMinutes; noEditFastFailMinutes = $NoEditFastFailMinutes; idleBashLimitMinutes = $IdleBashLimitMinutes
            fastVisualFrames = $visualCheckFrames
        } | ConvertTo-Json -Compress)
        Add-Content -Path $dispatchMetricsPath -Value $metricRow -Encoding utf8
    } catch {}
    $outWriter.Dispose(); $errWriter.Dispose(); $proc.Dispose()
}

[ordered]@{
    ok = ($exit -eq 0 -and -not $timedOut); exitCode = $exit; timedOut = $timedOut; timeoutReason = $timeoutReason
    autoSalvageCommit = $AutoSalvageCommit; salvaged = $salvaged; salvageSha = $salvageSha; salvageDurationSec = $salvageDurationSec
    taskId = $TaskId; worktree = $worktree; zeroGpu = [bool]$ZeroGpu; effort = $Effort; effortApplied = $effortApplied; events = $eventCount; durationSec = $durationSec
    firstEditSec = $firstEditSec; thinkingTokensMax = $thinkingTokensMax; briefNumberedItems = $briefNumberedItems; streamMB = $streamMB
    workpackInjected = $workpackInjected; workpackPath = $workpackPath; workpackLines = $workpackLines
    dirtyFiles = $dirtyFileCount; maxMinutes = $MaxMinutes; noEditFastFailMinutes = $NoEditFastFailMinutes; idleBashLimitMinutes = $IdleBashLimitMinutes
    fastVisualFrames = $visualCheckFrames; dispatchMetricsPath = $dispatchMetricsPath
    promptPath = $promptPath; streamLog = $outLog; errLog = $errLog; liveHeartbeat = $liveFile
} | ConvertTo-Json -Compress
if ($exit -ne 0 -or $timedOut) { exit $(if ($exit -ne 0) { $exit } else { 124 }) }
