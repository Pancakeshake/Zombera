<#
.SYNOPSIS
  Unified 24/7 Godot 4.7.2 Marathon Cycle Runner with workflow telemetry logging (EXP-033).
  Runs: <500L lint -> visual invariants -> parallel/content-hash dotnet build -> inline or
  headless smoke -> UI sweep / 2560x1440 8-shot QA capture under .gpu.lock with PIPELINED
  streaming Codex Red-Pen Critic (-CaptureDoneFile) -> overlapped live playtest + annotation
  + ingest + ROUND_LOG.md + workflow-metrics.jsonl. Windows PowerShell 5.1 compatible.
#>
param(
    [string]$Tag = "cycle",
    [string]$Lane = "lane-d-workflow-opt",
    [string]$Worktree = "",
    [string]$OutDir = "",
    [switch]$UiSweep,
    [Alias('RunQa')][switch]$QaSuite,
    [switch]$FlatQaOut,
    [switch]$VerifyPlaytest,
    [switch]$RunCritic,
    [switch]$DisableStreamCritic,
    [switch]$AutoIngestCritique,
    [switch]$SkipSmoke,
    [switch]$ForceSmoke,
    [switch]$FastPlaytest,
    [switch]$FullWorldPlaytest,
    [int]$Gate = 3,
    [int]$BenchmarkFrames = 120,
    [int]$FastVisualFrames = 0,
    [int]$StreamWorkers = 0,
    [string]$PrevRoundDir = "",
    [switch]$NoDependencies,
    [int]$MaxFileLines = 500
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'GodotCycleHelpers.ps1')

$spike = if (-not [string]::IsNullOrWhiteSpace($Worktree)) {
    $cand = Join-Path $Worktree 'tools\godot-spike'
    if (Test-Path -LiteralPath $cand) { $cand } else { $Worktree }
} else { Split-Path -Parent $PSScriptRoot }

$effectiveBenchmarkFrames = if ($FastVisualFrames -gt 0) { $FastVisualFrames } else { $BenchmarkFrames }
$factoryRoot = 'A:\Zombera\artifacts\godot-factory'
$metricsFile = Join-Path $factoryRoot 'workflow-metrics.jsonl'
$godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
$lockScript = Join-Path $PSScriptRoot 'Acquire-GodotGpuLock.ps1'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $factoryRoot ("agy\cycles\" + (Get-Date).ToString('yyyyMMdd-HHmmss') + "-$Tag")
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

# 1. Static architecture guardrails (<500L, 0 UnityEngine, Tier-1 reuse audit)
$guardScript = Join-Path $PSScriptRoot 'Check-GodotArchitectureGuardrails.ps1'
$tier1RefCount = 0; $tier1LinkedFiles = 0
if (Test-Path -LiteralPath $guardScript) {
    $global:LASTEXITCODE = 0
    $guardOut = & $guardScript -ProjectDir $spike -MaxLines $MaxFileLines
    $guardExit = if ($null -eq $LASTEXITCODE) { 0 } else { [int]$LASTEXITCODE }
    $guardJson = ($guardOut | Out-String) | ConvertFrom-Json
    $tier1RefCount = [int]$guardJson.Tier1RefCount; $tier1LinkedFiles = [int]$guardJson.Tier1LinkedFiles
    if ($guardExit -ne 0 -or -not $guardJson.Pass) {
        throw "Architecture guardrails FAILED: oversized=$($guardJson.OversizedFiles -join ',') unity=$($guardJson.UnityViolationFiles -join ',')"
    }
}

# 1b. Pre-commit visual & shader invariants check (EXP-032 Upgrade #2: non-blocking telemetry + warning)
$invScript = Join-Path $PSScriptRoot 'Verify-GodotVisualInvariants.ps1'
$visualInvariantsOk = $true; $visualInvariantFailures = @()
if (Test-Path -LiteralPath $invScript) {
    try {
        $invJson = ((& $invScript -Worktree $spike | Out-String) | ConvertFrom-Json)
        $visualInvariantsOk = [bool]$invJson.ok; $visualInvariantFailures = @($invJson.failures)
        if (-not $visualInvariantsOk) { Write-Host "[VISUAL_INVARIANTS_WARN] $($visualInvariantFailures.Count) static violation(s): $($visualInvariantFailures -join ' | ')" }
        else { Write-Host "[VISUAL_INVARIANTS_OK] static checks passed ($($invJson.computeMs)ms)" }
    } catch { Write-Host "[VISUAL_INVARIANTS_WARN] Checker error: $($_.Exception.Message)" }
}

# 2. dotnet build (EXP-025/029/030: parallel MSBuild + content-hash --no-dependencies)
$csprojPath = Join-Path $spike 'ZomberaGodotSpike.csproj'
$wtRoot = Split-Path -Parent (Split-Path -Parent $spike)
$upstreamStampPath = Join-Path $spike '.godot\mono\temp\.upstream-hash'
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$upState = Get-UpstreamLibsState $wtRoot
$prevHash = if (Test-Path -LiteralPath $upstreamStampPath) { ([System.IO.File]::ReadAllText($upstreamStampPath)).Trim() } else { '' }
$fastNoDeps = ($upState.Ready -and ($NoDependencies -or $upState.DllsUpToDate -or (-not [string]::IsNullOrEmpty($prevHash) -and ($upState.Hash -eq $prevHash))))
$buildArgs = @('build', $csprojPath, '-c', 'Debug', '--no-restore', '-m', '-p:BuildInParallel=true', '-p:UseSharedCompilation=true', '--verbosity', 'minimal')
if ($fastNoDeps) { $buildArgs += '--no-dependencies' }
$buildOut = & dotnet @buildArgs 2>&1; $buildExit = $LASTEXITCODE
if ($buildExit -ne 0 -and $fastNoDeps) {
    Write-Host "[BUILD_FALLBACK] --no-dependencies failed; rebuilding full project graph..."
    $fastNoDeps = $false
    $buildOut = & dotnet build $csprojPath -c Debug --no-restore -m -p:BuildInParallel=true -p:UseSharedCompilation=true --verbosity minimal 2>&1; $buildExit = $LASTEXITCODE
}
if ($buildExit -ne 0 -and (($buildOut -join "`n") -match 'NETSDK1004|project\.assets\.json|NuGet|restore')) {
    Write-Host "[BUILD_FALLBACK] --no-restore needs restore; running full dotnet build..."
    $fastNoDeps = $false
    $buildOut = & dotnet build $csprojPath -c Debug -m -p:BuildInParallel=true -p:UseSharedCompilation=true --verbosity minimal 2>&1; $buildExit = $LASTEXITCODE
}
if ($buildExit -eq 0 -and -not $fastNoDeps -and -not [string]::IsNullOrEmpty($upState.Hash)) {
    $stampDir = Split-Path -Parent $upstreamStampPath
    if (-not (Test-Path -LiteralPath $stampDir)) { New-Item -ItemType Directory -Force -Path $stampDir | Out-Null }
    [System.IO.File]::WriteAllText($upstreamStampPath, $upState.Hash, $utf8NoBom)
}
$sw.Stop(); $buildMs = [int]$sw.ElapsedMilliseconds
Write-Host "[BUILD_MODE] noDeps=$fastNoDeps dllsUpToDate=$($upState.DllsUpToDate) buildMs=$buildMs"
$buildOut | Out-File (Join-Path $OutDir 'build.log') -Encoding utf8
if ($buildExit -ne 0) { throw "dotnet build failed (see $OutDir\build.log)" }
$warnMatch = [regex]::Match(($buildOut -join "`n"), '(\d+)\s+Warning\(s\)')
$buildWarnings = if ($warnMatch.Success) { [int]$warnMatch.Groups[1].Value } else { 0 }

# 3. Headless smoke test (EXP-015: skip redundant cold boot when -QaSuite runs at Gate 3+)
$skipColdSmoke = ($SkipSmoke -and -not $ForceSmoke) -or ($QaSuite -and $Gate -ge 3 -and -not $ForceSmoke)
$smokeMs = 0; $godotWarnings = 0; $p95SimStepMs = $null
if ($skipColdSmoke) {
    $smokeMode = if ($QaSuite) { 'inline-qa-verified' } else { 'skipped' }
    Write-Host "[SMOKE_SKIP] mode=$smokeMode (eliminating redundant cold world boot)"
} else {
    $smokeMode = 'standalone-headless'
    $sw.Restart()
    $smokeLog = Join-Path $OutDir 'smoke.log'; $smokeErr = Join-Path $OutDir 'smoke.err.log'
    $sp = Start-Process -FilePath $godot -ArgumentList @('--headless', '--path', $spike, '--', '--smoke-test', '--horde', '260', '--bridge-port', '0') `
        -PassThru -NoNewWindow -RedirectStandardOutput $smokeLog -RedirectStandardError $smokeErr
    if (-not $sp.WaitForExit(180000)) { Stop-Process -Id $sp.Id -Force; throw "Smoke test timed out" }
    $sw.Stop(); $smokeMs = [int]$sw.ElapsedMilliseconds
    $smokeText = (Get-Content $smokeLog -Raw -ErrorAction SilentlyContinue) + "`n" + (Get-Content $smokeErr -Raw -ErrorAction SilentlyContinue)
    if ($smokeText -notmatch '\[SMOKE_OK\]') { throw "Smoke test missing [SMOKE_OK] (see $smokeLog)" }
    $godotWarnings = ([regex]::Matches($smokeText, 'WARNING:|ERROR:')).Count
    $stepMatch = [regex]::Match($smokeText, 'StepMs=([\d\.]+)')
    $p95SimStepMs = if ($stepMatch.Success) { [double]$stepMatch.Groups[1].Value } else { $null }
}

$gpuLockWaitMs = 0; $uiSweepMs = $null; $qaCaptureMs = $null; $qaColdBootMs = $null; $qaActiveRenderMs = $null
$avgFps = $null; $onePctLowFps = $null; $drawCalls = $null; $uiShotCount = 0
$gpuContenders = @(); $stremioActive = $false
if ($UiSweep -or $QaSuite -or $VerifyPlaytest) {
    $gc = Get-GpuContenders
    $gpuContenders = $gc.Contenders; $stremioActive = $gc.StremioActive
    $nonStremio = @($gpuContenders | Where-Object { $_.ToLowerInvariant() -notlike 'stremio*' })
    if ($nonStremio.Count -gt 0) { Write-Host "[GPU_CONTENTION_NOTE] Extra background GPU process(es): $($nonStremio -join ', ')" }
}

# 4. Single-process G7 UI Sweep (EXP-001) under .gpu.lock
if ($UiSweep) {
    $uiOut = Join-Path $OutDir 'ui-sweep'; New-Item -ItemType Directory -Force -Path $uiOut | Out-Null
    $lockStart = [System.Diagnostics.Stopwatch]::StartNew(); $timing = @{ uiMs = 0 }
    $uiAction = {
        $lockStart.Stop(); $tRun = [System.Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process -FilePath $godot -ArgumentList @('--rendering-driver', 'd3d12', '--windowed', '--resolution', '1600x900', '--path', $spike, '--', '--ui-shots-dir', $uiOut, '--bridge-port', '0') `
            -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $uiOut 'godot.log') -RedirectStandardError (Join-Path $uiOut 'godot.err.log')
        if (-not $p.WaitForExit(90000)) { Stop-Process -Id $p.Id -Force; throw "UI sweep timed out" }
        $tRun.Stop(); $timing.uiMs = [int]$tRun.ElapsedMilliseconds
    }.GetNewClosure()
    & $lockScript -Owner "marathon-$Tag-ui" -Action $uiAction -TimeoutSeconds 300
    $gpuLockWaitMs += [int]$lockStart.ElapsedMilliseconds; $uiSweepMs = $timing.uiMs
    $uiShotCount = @(Get-ChildItem $uiOut -Filter '*.png' -File).Count
}

$verifyScript   = Join-Path $PSScriptRoot 'Verify-GodotLivePlaytest.ps1'
$parallelCritic = Join-Path $PSScriptRoot 'Run-CodexGodotCriticParallel.ps1'
$serialCritic   = Join-Path $PSScriptRoot 'Run-CodexGodotCritic.ps1'
$annotateScript = Join-Path $PSScriptRoot 'Annotate-GodotCritique.ps1'
$ingestScript   = Join-Path $PSScriptRoot 'Ingest-GodotCritiqueToBacklog.ps1'
$workpackScript = Join-Path $PSScriptRoot 'Build-GodotLaneAWorkpack.ps1'
$qaOut = if ($FlatQaOut) { $OutDir } else { Join-Path $OutDir 'qa-suite' }
$proofDir = Join-Path $OutDir 'playtest-proof'
$critiquePath = Join-Path $qaOut 'critique.json'
$captureResolution = $null
$wantCritic = ($RunCritic -and $QaSuite)
$useFastPlaytest = [bool]$FastPlaytest -or ($Gate -ge 3 -and $QaSuite -and $VerifyPlaytest -and -not $FullWorldPlaytest)
$useStreamCritic = ($wantCritic -and -not $DisableStreamCritic -and (Test-Path -LiteralPath $parallelCritic))
$resolvedPrevRoundDir = Resolve-PrevGateRoundDir $qaOut $PrevRoundDir
$streamedCriticJob = $null; $captureDoneFlag = Join-Path $qaOut 'qa-capture-done.flag'
$streamedShots = 0; $streamOverlapSavedMs = 0; $criticPostCaptureTailMs = 0

# 5. Full 2560x1440 8-shot benchmark under .gpu.lock + EXP-033/043 Pipelined Streaming Critic!
if ($QaSuite) {
    New-Item -ItemType Directory -Force -Path $qaOut | Out-Null
    if (Test-Path -LiteralPath $captureDoneFlag) { Remove-Item -LiteralPath $captureDoneFlag -Force -ErrorAction SilentlyContinue }
    # Remove any stale PNGs from a prior run in same directory so streaming critic only sees fresh captures
    if ($useStreamCritic) {
        $effectiveStreamWorkers = if ($StreamWorkers -gt 0) { $StreamWorkers } else { 4 }
        Get-ChildItem -LiteralPath $qaOut -Filter '*.png' -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
        Get-ChildItem -LiteralPath $qaOut -Filter '*.telemetry.json' -File -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
        Write-Host "[STREAM_CRITIC_START] Launching pipelined Codex critic (${effectiveStreamWorkers}w stream + 120s worker timeout/retry + 150s partial rescue + 1500ms stagger + 854px ref) alongside Godot QA capture (flag=$captureDoneFlag)"
        $scArgs = @($parallelCritic, '-RoundDir', $qaOut, '-Gate', "$Gate", '-StreamWorkers', "$effectiveStreamWorkers", '-CaptureDoneFile', $captureDoneFlag)
        if ($resolvedPrevRoundDir -ne '') { $scArgs += @('-PrevRoundDir', $resolvedPrevRoundDir) }
        $streamedCriticJob = Start-AsyncPsJob $scArgs
    }

    $qaFailed = $false
    try {
        $lockStart = [System.Diagnostics.Stopwatch]::StartNew(); $timing = @{ qaMs = 0 }
        $qaAction = {
            $lockStart.Stop(); $tRun = [System.Diagnostics.Stopwatch]::StartNew()
            $qaLogPath = Join-Path $qaOut 'godot.log'
            $qaErrPath = Join-Path $qaOut 'godot.err.log'
            $p = Start-Process -FilePath $godot -ArgumentList @(
                '--rendering-driver', 'd3d12', '--borderless', '--position', '0,0', '--resolution', '2560x1440', '--path', $spike,
                '--', '--shots-dir', $qaOut, '--benchmark-frames', "$effectiveBenchmarkFrames", '--disable-vsync', '--hide-hud', '--bridge-port', '0'
            ) -PassThru -NoNewWindow -RedirectStandardOutput $qaLogPath -RedirectStandardError $qaErrPath
            $null = Wait-GodotQaWithCrashFailFast -Proc $p -ErrLogPath $qaErrPath -OutLogPath $qaLogPath -QaOutDir $qaOut -MaxTimeoutSeconds 600 -CrashGraceSeconds 10 -PollMs 2000
            $tRun.Stop(); $timing.qaMs = [int]$tRun.ElapsedMilliseconds
        }.GetNewClosure()
        & $lockScript -Owner "marathon-$Tag-qa" -Action $qaAction -TimeoutSeconds 900
        $gpuLockWaitMs += [int]$lockStart.ElapsedMilliseconds; $qaCaptureMs = $timing.qaMs
        if ($useStreamCritic) { [System.IO.File]::WriteAllText($captureDoneFlag, "done", $utf8NoBom) }
    } catch {
        $qaFailed = $true
        Stop-AsyncPsJob $streamedCriticJob; $streamedCriticJob = $null
        throw
    } finally {
        if ($qaFailed -and $null -ne $streamedCriticJob) { Stop-AsyncPsJob $streamedCriticJob; $streamedCriticJob = $null }
    }

    $telPath = Join-Path $qaOut 'telemetry.json'; $t = $null
    if (Test-Path -LiteralPath $telPath) {
        $t = Get-Content -LiteralPath $telPath -Raw | ConvertFrom-Json
        $avgFps = [math]::Round($t.avgFps, 1); $onePctLowFps = [math]::Round($t.onePctLowFps, 1)
        $p95SimStepMs = [math]::Round($t.p95SimStepMs, 2); $drawCalls = [int]$t.drawCalls
        $captureResolution = if ($null -ne $t.resolution) { [string]$t.resolution } else { '' }
        if ($null -ne $t.startedUtc -and $null -ne $t.finishedUtc) {
            try {
                $qaActiveRenderMs = [int][math]::Round(([datetime]::Parse([string]$t.finishedUtc) - [datetime]::Parse([string]$t.startedUtc)).TotalMilliseconds)
                $qaColdBootMs = [math]::Max(0, $qaCaptureMs - $qaActiveRenderMs)
            } catch {}
        }
        if ($captureResolution -ne '2560x1440') { Write-Host "[RESOLUTION_WARN] Expected 2560x1440 capture but telemetry.json reported '$captureResolution'!" }
    }
    if ($smokeMode -eq 'inline-qa-verified') {
        $qaLogText = [string](Get-Content (Join-Path $qaOut 'godot.log') -Raw -ErrorAction SilentlyContinue)
        $qaErrText = [string](Get-Content (Join-Path $qaOut 'godot.err.log') -Raw -ErrorAction SilentlyContinue)
        if (Test-Path -LiteralPath (Join-Path $qaOut 'godot.log.err')) { $qaErrText += "`n" + [string](Get-Content (Join-Path $qaOut 'godot.log.err') -Raw -ErrorAction SilentlyContinue) }
        $qaCombined = "$qaLogText`n$qaErrText"
        if ($qaLogText -notmatch '\[QA_OK\]') { Stop-AsyncPsJob $streamedCriticJob; throw "Inline QA boot check FAILED: missing [QA_OK] in $qaOut\godot.log" }
        $qaErrors = ([regex]::Matches($qaCombined, '(?m)(^|\s)(SCRIPT ERROR:|ERROR:|Unhandled Exception)')).Count
        $qaWarnFiltered = [regex]::Replace($qaCombined, '(?m)^\[QA\]\s+WARNING:\s+background GPU apps[^\r\n]*\r?\n?', '')
        $qaWarns = ([regex]::Matches($qaWarnFiltered, 'WARNING:|ERROR:')).Count
        $godotWarnings += $qaWarns
        if ($qaErrors -gt 0) { Stop-AsyncPsJob $streamedCriticJob; throw "Inline QA boot check FAILED: $qaErrors runtime error(s) in $qaOut\godot*.log" }
        if ($null -eq $t -or @($t.shots).Count -ne 8) { Stop-AsyncPsJob $streamedCriticJob; throw "Inline QA boot check FAILED: missing/incomplete telemetry.json in $qaOut" }
        Write-Host "[INLINE_QA_SMOKE_OK] shots=$(@($t.shots).Count) errors=0 warnings=$qaWarns"
    }
    if ((Test-Path -LiteralPath $invScript) -and (Test-Path -LiteralPath (Join-Path $qaOut 'godot.log'))) {
        try {
            $rtInv = ((& $invScript -Worktree $spike -LogPath (Join-Path $qaOut 'godot.log') | Out-String) | ConvertFrom-Json)
            $visualInvariantsOk = [bool]$rtInv.ok; $visualInvariantFailures = @($rtInv.failures)
            if (-not $visualInvariantsOk) { Write-Host "[VISUAL_INVARIANTS_WARN] runtime+static ($($visualInvariantFailures.Count)): $($visualInvariantFailures -join ' | ')" }
        } catch {}
    }
}

# 5b + 6. Post-QA Playtest Gate & Critic Tail (EXP-019 + EXP-033 streaming + EXP-047 durable metrics/workpack!)
$tier1ProbeMs = $null; $tier1ActionsPassed = $null; $tier1ActionsTotal = $null; $verifyPlaytestMs = $null
$playtestOk = $null; $playtestError = ''; $postQaError = ''
$criticMs = 0; $annotateMs = 0; $codexScore = $null; $overlappedPostQaMs = $null

function Parse-CriticSummaryJson([object]$Job) {
    if ($null -eq $Job) { return $null }
    try {
        $txt = $Job.OutTask.GetAwaiter().GetResult()
        $idx = $txt.IndexOf('{')
        if ($idx -ge 0) { return ($txt.Substring($idx) | ConvertFrom-Json) }
    } catch {}
    return $null
}

if ($VerifyPlaytest -and $wantCritic) {
    if (-not (Test-Path -LiteralPath $verifyScript)) { Stop-AsyncPsJob $streamedCriticJob; throw "Verify script missing: $verifyScript" }
    $overlapSw = [System.Diagnostics.Stopwatch]::StartNew()
    $playArgs = @($verifyScript, '-ProjectDir', $spike, '-CaptureDir', $proofDir)
    if ($useFastPlaytest) { $playArgs += '-FastPlaytest' }
    $useParallel = (Test-Path -LiteralPath $parallelCritic)
    $criticExec = if ($useParallel) { $parallelCritic } else { $serialCritic }

    $playJob = Start-AsyncPsJob $playArgs
    $criticJob = if ($null -ne $streamedCriticJob) { $streamedCriticJob } elseif (Test-Path -LiteralPath $criticExec) {
        $nsArgs = @($criticExec, '-RoundDir', $qaOut, '-Gate', "$Gate")
        if ($resolvedPrevRoundDir -ne '') {
            if ($useParallel -or (Ensure-SerialCriticDeltaAnchor $criticExec)) { $nsArgs += @('-PrevRoundDir', $resolvedPrevRoundDir) }
        }
        Start-AsyncPsJob $nsArgs
    } else { $null }
    $postCriticDone = $false
    try {
        while ($true) {
            if ($playJob.Proc.HasExited -and $playJob.Sw.IsRunning) { $playJob.Sw.Stop(); $playJob.ElapsedMs = [int]$playJob.Sw.ElapsedMilliseconds }
            if ($null -ne $criticJob -and $criticJob.Proc.HasExited -and $criticJob.Sw.IsRunning) { $criticJob.Sw.Stop(); $criticJob.ElapsedMs = [int]$criticJob.Sw.ElapsedMilliseconds }
            if ($null -ne $criticJob -and $criticJob.Proc.HasExited -and -not $postCriticDone) {
                $criticJob.Proc.WaitForExit()
                $cJson = Parse-CriticSummaryJson $criticJob
                $criticMs = if ($null -ne $cJson -and $null -ne $cJson.postCaptureTailMs -and $useStreamCritic) { [int]$cJson.postCaptureTailMs } else { $criticJob.ElapsedMs }
                if ($null -ne $cJson) {
                    if ($null -ne $cJson.streamedShots) { $streamedShots = [int]$cJson.streamedShots }
                    if ($null -ne $cJson.overlapSavedMs) { $streamOverlapSavedMs = [int]$cJson.overlapSavedMs }
                    if ($null -ne $cJson.postCaptureTailMs) { $criticPostCaptureTailMs = [int]$cJson.postCaptureTailMs }
                }
                $cOk = ($criticJob.Proc.ExitCode -eq 0 -and (Test-Path -LiteralPath $critiquePath))
                if (-not $cOk) {
                    $cErr = ''; try { $cErr = $criticJob.ErrTask.GetAwaiter().GetResult() } catch {}
                    Write-Host "[CRITIC_FALLBACK] Overlapped/streamed parallel critic failed (exit=$($criticJob.Proc.ExitCode)): $cErr"
                    $criticMs = Invoke-CriticFallback $parallelCritic $serialCritic $qaOut $Gate $resolvedPrevRoundDir $critiquePath
                }
                $pc = Invoke-PostCriticSteps $critiquePath $qaOut $annotateScript $ingestScript ([bool]$AutoIngestCritique) $Tag $workpackScript
                $annotateMs = $pc.AnnotateMs; $codexScore = $pc.Score
                $postCriticDone = $true
            }
            if ($playJob.Proc.HasExited -and ($null -eq $criticJob -or $postCriticDone)) { break }
            if ($overlapSw.Elapsed.TotalSeconds -gt 600) { $postQaError = "Overlapped post-QA (playtest + critic) exceeded 600s watchdog limit"; break }
            Start-Sleep -Milliseconds 100
        }
        if ([string]::IsNullOrWhiteSpace($postQaError)) {
            $playJob.Proc.WaitForExit()
            $vOutTxt = $playJob.OutTask.GetAwaiter().GetResult(); $vErrTxt = $playJob.ErrTask.GetAwaiter().GetResult()
            $vJsonLine = @($vOutTxt -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') }) | Select-Object -Last 1
            $vJson = if ($vJsonLine) { try { $vJsonLine | ConvertFrom-Json } catch { $null } } else { $null }
            if ($playJob.Proc.ExitCode -ne 0 -or $null -eq $vJson -or -not $vJson.ok) {
                $playtestOk = $false
                $playtestError = if ($null -ne $vJson -and -not [string]::IsNullOrWhiteSpace([string]$vJson.error)) { [string]$vJson.error } else { ("exit=$($playJob.Proc.ExitCode): " + (($vOutTxt + ' ' + $vErrTxt).Trim())) }
                if ($playtestError.Length -gt 320) { $playtestError = $playtestError.Substring(0, 320) + '...' }
                $postQaError = "Tier-1 live playtest gate FAILED ($playtestError)"
                Write-Host "[PLAYTEST_GATE_FAIL] $postQaError (continuing to flush workflow-metrics.jsonl & workpack before throwing)"
            } else {
                $playtestOk = $true
                $tier1ProbeMs = [double]$vJson.probeMs; $tier1ActionsPassed = [int]$vJson.actionsPassed
                if ($null -ne $vJson.actionsTotal) { $tier1ActionsTotal = [int]$vJson.actionsTotal }
                if ($null -ne $vJson.lockWaitMs) { $gpuLockWaitMs += [int]$vJson.lockWaitMs }
                $verifyPlaytestMs = if ($null -ne $vJson.execMs -and [int]$vJson.execMs -gt 0) { [int]$vJson.execMs } elseif ($null -ne $vJson.wallMs) { [int]$vJson.wallMs } else { $playJob.ElapsedMs }
            }
        }
    } finally {
        Stop-AsyncPsJob $playJob; Stop-AsyncPsJob $criticJob
    }
    $overlapSw.Stop(); $overlappedPostQaMs = [int]$overlapSw.ElapsedMilliseconds
    $ptMsSafe = if ($null -ne $verifyPlaytestMs) { [int]$verifyPlaytestMs } else { [int]$playJob.ElapsedMs }
    $savedOverlap = [math]::Max(0, ($ptMsSafe + $criticMs + $annotateMs) - $overlappedPostQaMs) + $streamOverlapSavedMs
    Write-Host "[POST_QA_OVERLAP] overlappedMs=$overlappedPostQaMs verifyPlaytestMs=$ptMsSafe criticTailMs=$criticMs annotateMs=$annotateMs streamOverlapSavedMs=$streamOverlapSavedMs totalOverlapSavedMs=$savedOverlap playtestOk=$playtestOk"
} else {
    if ($VerifyPlaytest) {
        if (-not (Test-Path -LiteralPath $verifyScript)) { throw "Verify script missing: $verifyScript" }
        $vParams = @{ ProjectDir = $spike; CaptureDir = $proofDir }
        if ($useFastPlaytest) { $vParams.FastPlaytest = $true }
        try {
            $vOut = & $verifyScript @vParams; $vExit = $LASTEXITCODE
            $vJson = ($vOut | Out-String) | ConvertFrom-Json
            if ($vExit -ne 0 -or $null -eq $vJson -or -not $vJson.ok) {
                $playtestOk = $false; $playtestError = if ($null -ne $vJson -and $vJson.error) { [string]$vJson.error } else { ($vOut -join ' ') }
                $postQaError = "Tier-1 live playtest gate FAILED: $playtestError"
            } else {
                $playtestOk = $true
                $tier1ProbeMs = [double]$vJson.probeMs; $tier1ActionsPassed = [int]$vJson.actionsPassed
                if ($null -ne $vJson.actionsTotal) { $tier1ActionsTotal = [int]$vJson.actionsTotal }
                if ($null -ne $vJson.lockWaitMs) { $gpuLockWaitMs += [int]$vJson.lockWaitMs }
                $verifyPlaytestMs = if ($null -ne $vJson.execMs -and [int]$vJson.execMs -gt 0) { [int]$vJson.execMs } elseif ($null -ne $vJson.wallMs) { [int]$vJson.wallMs } else { $null }
            }
        } catch {
            $playtestOk = $false; $playtestError = $_.Exception.Message
            $postQaError = "Tier-1 live playtest gate FAILED: $playtestError"
            Write-Host "[PLAYTEST_GATE_FAIL] $postQaError"
        }
    }
    if ($wantCritic) {
        if ($null -ne $streamedCriticJob) {
            try {
                $streamedCriticJob.Proc.WaitForExit()
                $cJson = Parse-CriticSummaryJson $streamedCriticJob
                $criticMs = if ($null -ne $cJson -and $null -ne $cJson.postCaptureTailMs) { [int]$cJson.postCaptureTailMs } else { [int]$streamedCriticJob.Sw.ElapsedMilliseconds }
                if ($null -ne $cJson) { $streamedShots = [int]$cJson.streamedShots; $streamOverlapSavedMs = [int]$cJson.overlapSavedMs; $criticPostCaptureTailMs = [int]$cJson.postCaptureTailMs }
                if ($streamedCriticJob.Proc.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $critiquePath)) {
                    $criticMs = Invoke-CriticFallback $parallelCritic $serialCritic $qaOut $Gate $resolvedPrevRoundDir $critiquePath
                }
            } finally { Stop-AsyncPsJob $streamedCriticJob }
        } elseif (Test-Path -LiteralPath $parallelCritic) {
            $pArgs = @{ RoundDir = $qaOut; Gate = $Gate }; if ($resolvedPrevRoundDir -ne '') { $pArgs.PrevRoundDir = $resolvedPrevRoundDir }
            $sw.Restart(); & $parallelCritic @pArgs | Out-Null; $sw.Stop(); $criticMs = [int]$sw.ElapsedMilliseconds
        } elseif (Test-Path -LiteralPath $serialCritic) {
            $criticMs = Invoke-CriticFallback '' $serialCritic $qaOut $Gate $resolvedPrevRoundDir $critiquePath
        }
        $pc = Invoke-PostCriticSteps $critiquePath $qaOut $annotateScript $ingestScript ([bool]$AutoIngestCritique) $Tag $workpackScript
        $annotateMs = $pc.AnnotateMs; $codexScore = $pc.Score
    }
}

# 7. Parse [BOOT_PROFILE] & ALWAYS append row to workflow-metrics.jsonl (EXP-047: even if playtest failed!)
$bootProfile = Parse-BootProfileFromLogs @((Join-Path $qaOut 'godot.log'), (Join-Path $OutDir 'smoke.log'))
$row = [ordered]@{
    tsUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    tag = $Tag; lane = $Lane; buildMs = $buildMs; noDepsBuild = $fastNoDeps; smokeMs = $smokeMs; smokeMode = $smokeMode
    benchmarkFrames = $effectiveBenchmarkFrames; gpuLockWaitMs = $gpuLockWaitMs
    qaCaptureMs = $qaCaptureMs; qaColdBootMs = $qaColdBootMs; qaActiveRenderMs = $qaActiveRenderMs
    verifyPlaytestMs = $verifyPlaytestMs; fastPlaytest = $useFastPlaytest; playtestOk = $playtestOk; playtestError = $playtestError
    uiSweepMs = $uiSweepMs; uiShotCount = $uiShotCount
    criticMs = $criticMs; annotateMs = $annotateMs; overlappedPostQaMs = $overlappedPostQaMs
    streamedCritic = $useStreamCritic; streamedShots = $streamedShots
    streamOverlapSavedMs = $streamOverlapSavedMs; criticPostCaptureTailMs = $criticPostCaptureTailMs
    avgFps = $avgFps; onePctLowFps = $onePctLowFps; p95SimStepMs = $p95SimStepMs; drawCalls = $drawCalls
    captureResolution = $captureResolution; codexScore = $codexScore
    stremioActive = $stremioActive; gpuContenders = @($gpuContenders)
    tier1RefCount = $tier1RefCount; tier1LinkedFiles = $tier1LinkedFiles
    tier1ProbeMs = $tier1ProbeMs; tier1ActionsPassed = $tier1ActionsPassed; tier1ActionsTotal = $tier1ActionsTotal
    bootProfile = $bootProfile; visualInvariantsOk = $visualInvariantsOk
    visualInvariantFailures = @($visualInvariantFailures); warnings = ($buildWarnings + $godotWarnings)
}
$jsonLine = $row | ConvertTo-Json -Depth 4 -Compress
Add-Content -Path $metricsFile -Value $jsonLine -Encoding utf8

# 8. Auto-refresh visual progress gallery (ROUND_LOG.md) + live bottleneck status
$roundLogScript = Join-Path $PSScriptRoot 'Update-GodotRoundLog.ps1'
if (Test-Path -LiteralPath $roundLogScript) { & $roundLogScript | Out-Null }
$bottleneckScript = Join-Path $PSScriptRoot 'Get-GodotWorkflowBottlenecks.ps1'
if (Test-Path -LiteralPath $bottleneckScript) { & $bottleneckScript | Out-Null }
Write-Host $jsonLine
if (-not [string]::IsNullOrWhiteSpace($postQaError)) { throw $postQaError }
