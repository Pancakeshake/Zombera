<#
.SYNOPSIS
  Unified 24/7 Godot 4.7.2 Marathon Cycle Runner with workflow telemetry logging.
  Runs: <500L lint -> dotnet build -> headless smoke test (0 warnings) -> single-process UI sweep
  and/or 2560x1440 8-shot QA capture under .gpu.lock -> optional Codex Red-Pen Critic + annotated PNGs,
  and appends a timing/metrics record to A:\Zombera\artifacts\godot-factory\workflow-metrics.jsonl.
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
    [switch]$AutoIngestCritique,
    [switch]$SkipSmoke,
    [switch]$ForceSmoke,
    [switch]$FastPlaytest,
    [switch]$FullWorldPlaytest,
    [int]$Gate = 3,
    [int]$BenchmarkFrames = 120,
    [int]$FastVisualFrames = 0,
    [int]$MaxFileLines = 500
)

$ErrorActionPreference = 'Stop'
if (-not [string]::IsNullOrWhiteSpace($Worktree)) {
    $candidateSpike = Join-Path $Worktree 'tools\godot-spike'
    $spike = if (Test-Path -LiteralPath $candidateSpike) { $candidateSpike } else { $Worktree }
} else {
    $spike = Split-Path -Parent $PSScriptRoot
}
$effectiveBenchmarkFrames = if ($FastVisualFrames -gt 0) { $FastVisualFrames } else { $BenchmarkFrames }
$factoryRoot = 'A:\Zombera\artifacts\godot-factory'
$metricsFile = Join-Path $factoryRoot 'workflow-metrics.jsonl'
$godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
$lockScript = Join-Path $PSScriptRoot 'Acquire-GodotGpuLock.ps1'

if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
    $OutDir = Join-Path $factoryRoot "agy\cycles\$stamp-$Tag"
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
    $tier1RefCount = [int]$guardJson.Tier1RefCount
    $tier1LinkedFiles = [int]$guardJson.Tier1LinkedFiles
    if ($guardExit -ne 0 -or -not $guardJson.Pass) {
        throw "Architecture guardrails FAILED: oversized=$($guardJson.OversizedFiles -join ',') unity=$($guardJson.UnityViolationFiles -join ',')"
    }
} else {
    $oversized = @()
    Get-ChildItem (Join-Path $spike 'scripts') -Recurse -Filter '*.cs' | ForEach-Object {
        $lines = (Get-Content $_.FullName | Measure-Object -Line).Lines
        if ($lines -ge $MaxFileLines) { $oversized += "$($_.Name):${lines}L" }
    }
    if ($oversized.Count -gt 0) { throw "Static <${MaxFileLines}L lint FAILED: $($oversized -join ', ')" }
}

# 1b. Pre-commit visual & shader invariants check (EXP-032 Upgrade #2: non-blocking telemetry + warning)
$invScript = Join-Path $PSScriptRoot 'Verify-GodotVisualInvariants.ps1'
$visualInvariantsOk = $true; $visualInvariantFailures = @()
if (Test-Path -LiteralPath $invScript) {
    try {
        $invOut = & $invScript -Worktree $spike
        $invJson = ($invOut | Out-String) | ConvertFrom-Json
        $visualInvariantsOk = [bool]$invJson.ok
        $visualInvariantFailures = @($invJson.failures)
        if (-not $visualInvariantsOk) {
            Write-Host "[VISUAL_INVARIANTS_WARN] $($visualInvariantFailures.Count) static invariant violation(s): $($visualInvariantFailures -join ' | ')"
        } else {
            Write-Host "[VISUAL_INVARIANTS_OK] static checks passed ($($invJson.computeMs)ms)"
        }
    } catch {
        Write-Host "[VISUAL_INVARIANTS_WARN] Checker error: $($_.Exception.Message)"
    }
}

# 2. dotnet build (EXP-025 / EXP-029 / EXP-030: parallel MSBuild + content-hash --no-dependencies for Track-A-only merges)
$csprojPath = Join-Path $spike 'ZomberaGodotSpike.csproj'
$wtRoot = Split-Path -Parent (Split-Path -Parent $spike)
$upstreamStampPath = Join-Path $spike '.godot\mono\temp\.upstream-hash'
function Get-UpstreamLibsState([string]$Root) {
    $deps = @(
        @{ dir = 'tools\offline-world\simhost'; dll = 'tools\offline-world\simhost\bin\Debug\netstandard2.1\Zombera.Sim.dll' },
        @{ dir = 'tools\orch-hub\src\ZomberaOrchHub.UnityCore'; dll = 'tools\orch-hub\src\ZomberaOrchHub.UnityCore\bin\Debug\net10.0\ZomberaOrchHub.UnityCore.dll' },
        @{ dir = 'tools\orch-hub\src\ZomberaOrchHub.WorldSim'; dll = 'tools\orch-hub\src\ZomberaOrchHub.WorldSim\bin\Debug\net10.0\ZomberaOrchHub.WorldSim.dll' }
    )
    $allDllsExist = $true
    $sha = [System.Security.Cryptography.IncrementalHash]::CreateHash([System.Security.Cryptography.HashAlgorithmName]::SHA256)
    try {
        foreach ($d in $deps) {
            $dllPath = Join-Path $Root $d.dll
            $srcDir = Join-Path $Root $d.dir
            if (-not (Test-Path -LiteralPath $dllPath) -or -not (Test-Path -LiteralPath $srcDir)) { $allDllsExist = $false; continue }
            $files = New-Object System.Collections.Generic.List[string]
            foreach ($f in [System.IO.Directory]::EnumerateFiles($srcDir, '*.cs', [System.IO.SearchOption]::AllDirectories)) {
                if ($f -like '*\obj\*' -or $f -like '*\bin\*') { continue }
                $files.Add($f)
            }
            foreach ($f in [System.IO.Directory]::EnumerateFiles($srcDir, '*.csproj', [System.IO.SearchOption]::TopDirectoryOnly)) { $files.Add($f) }
            $files.Sort([System.StringComparer]::OrdinalIgnoreCase)
            foreach ($f in $files) {
                $nb = [System.Text.Encoding]::UTF8.GetBytes($f.Substring($Root.Length).ToLowerInvariant() + "`n")
                $sha.AppendData($nb)
                $fb = [System.IO.File]::ReadAllBytes($f)
                $sha.AppendData($fb)
            }
        }
        $hashHex = ([System.BitConverter]::ToString($sha.GetHashAndReset()) -replace '-', '').ToLowerInvariant()
        return [pscustomobject]@{ Ready = $allDllsExist; Hash = $hashHex }
    } finally { $sha.Dispose() }
}
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$upState = Get-UpstreamLibsState $wtRoot
$prevHash = if (Test-Path -LiteralPath $upstreamStampPath) { ([System.IO.File]::ReadAllText($upstreamStampPath)).Trim() } else { '' }
$fastNoDeps = ($upState.Ready -and -not [string]::IsNullOrEmpty($prevHash) -and ($upState.Hash -eq $prevHash))
$buildArgs = @('build', $csprojPath, '-c', 'Debug', '--no-restore', '-m', '-p:BuildInParallel=true', '-p:UseSharedCompilation=true', '--verbosity', 'minimal')
if ($fastNoDeps) { $buildArgs += '--no-dependencies' }
$buildOut = & dotnet @buildArgs 2>&1
$buildExit = $LASTEXITCODE
if ($buildExit -ne 0 -and $fastNoDeps) {
    Write-Host "[BUILD_FALLBACK] --no-dependencies failed; rebuilding with full project graph..."
    $fastNoDeps = $false
    $buildOut = & dotnet build $csprojPath -c Debug --no-restore -m -p:BuildInParallel=true -p:UseSharedCompilation=true --verbosity minimal 2>&1
    $buildExit = $LASTEXITCODE
}
if ($buildExit -ne 0 -and (($buildOut -join "`n") -match 'NETSDK1004|project\.assets\.json|NuGet|restore')) {
    Write-Host "[BUILD_FALLBACK] --no-restore needs restore; running full dotnet build..."
    $fastNoDeps = $false
    $buildOut = & dotnet build $csprojPath -c Debug -m -p:BuildInParallel=true -p:UseSharedCompilation=true --verbosity minimal 2>&1
    $buildExit = $LASTEXITCODE
}
if ($buildExit -eq 0 -and -not $fastNoDeps -and -not [string]::IsNullOrEmpty($upState.Hash)) {
    $stampDir = Split-Path -Parent $upstreamStampPath
    if (-not (Test-Path -LiteralPath $stampDir)) { New-Item -ItemType Directory -Force -Path $stampDir | Out-Null }
    [System.IO.File]::WriteAllText($upstreamStampPath, $upState.Hash, (New-Object System.Text.UTF8Encoding($false)))
}
$sw.Stop(); $buildMs = [int]$sw.ElapsedMilliseconds
$buildOut | Out-File (Join-Path $OutDir 'build.log') -Encoding utf8
if ($buildExit -ne 0) { throw "dotnet build failed (see $OutDir\build.log)" }
$warnMatch = [regex]::Match(($buildOut -join "`n"), '(\d+)\s+Warning\(s\)')
$buildWarnings = if ($warnMatch.Success) { [int]$warnMatch.Groups[1].Value } else { 0 }

# 3. Headless smoke test (EXP-015: skip redundant cold boot when -QaSuite runs at Gate 3+ or -SkipSmoke unless -ForceSmoke)
$skipColdSmoke = ($SkipSmoke -and -not $ForceSmoke) -or ($QaSuite -and $Gate -ge 3 -and -not $ForceSmoke)
$smokeMs = 0
$godotWarnings = 0
$p95SimStepMs = $null
if ($skipColdSmoke) {
    $smokeMode = if ($QaSuite) { 'inline-qa-verified' } else { 'skipped' }
    Write-Host "[SMOKE_SKIP] mode=$smokeMode (eliminating redundant cold world boot)"
} else {
    $smokeMode = 'standalone-headless'
    $sw.Restart()
    $smokeLog = Join-Path $OutDir 'smoke.log'
    $smokeErr = Join-Path $OutDir 'smoke.err.log'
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

$gpuLockWaitMs = 0
$uiSweepMs = $null
$qaCaptureMs = $null
$qaColdBootMs = $null
$qaActiveRenderMs = $null
$avgFps = $null; $onePctLowFps = $null; $drawCalls = $null; $uiShotCount = 0
$gpuContenders = @()

# 3b. EXP-005 Background GPU Workload Tagger (stremio-shell is a constant baseline load; never ask to close)
$stremioActive = $false
if ($UiSweep -or $QaSuite -or $VerifyPlaytest) {
    $watchList = @('stremio-shell', 'stremio', 'obs64', 'ffmpeg', 'blender', 'unity', 'vlc', 'mpv')
    $found = New-Object System.Collections.ArrayList
    foreach ($proc in @(Get-Process -ErrorAction SilentlyContinue)) {
        $pname = if ($null -ne $proc.ProcessName) { $proc.ProcessName.ToLowerInvariant() } else { '' }
        if ($watchList -contains $pname -and -not $found.Contains($proc.ProcessName)) {
            [void]$found.Add($proc.ProcessName)
            if ($pname -like 'stremio*') { $stremioActive = $true }
        }
    }
    if ($found.Count -gt 0) {
        $gpuContenders = @($found.ToArray() | Sort-Object)
        $nonStremio = @($gpuContenders | Where-Object { $_.ToLowerInvariant() -notlike 'stremio*' })
        if ($nonStremio.Count -gt 0) {
            Write-Host "[GPU_CONTENTION_NOTE] Extra background GPU process(es): $($nonStremio -join ', ')"
        }
    }
}

# 4. Single-process G7 UI Sweep (EXP-001) under .gpu.lock
if ($UiSweep) {
    $uiOut = Join-Path $OutDir 'ui-sweep'
    New-Item -ItemType Directory -Force -Path $uiOut | Out-Null
    $lockStart = [System.Diagnostics.Stopwatch]::StartNew()
    $timing = @{ uiMs = 0 }
    $uiAction = {
        $lockStart.Stop()
        $tRun = [System.Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process -FilePath $godot -ArgumentList @(
            '--rendering-driver', 'd3d12', '--windowed', '--resolution', '1600x900',
            '--path', $spike, '--', '--ui-shots-dir', $uiOut, '--bridge-port', '0'
        ) -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $uiOut 'godot.log') -RedirectStandardError (Join-Path $uiOut 'godot.err.log')
        if (-not $p.WaitForExit(90000)) { Stop-Process -Id $p.Id -Force; throw "UI sweep timed out" }
        $tRun.Stop()
        $timing.uiMs = [int]$tRun.ElapsedMilliseconds
    }.GetNewClosure()
    & $lockScript -Owner "marathon-$Tag-ui" -Action $uiAction -TimeoutSeconds 300
    $gpuLockWaitMs += [int]$lockStart.ElapsedMilliseconds
    $uiSweepMs = $timing.uiMs
    $uiShotCount = @(Get-ChildItem $uiOut -Filter '*.png' -File).Count
}

# 5. Full 2560x1440 8-shot benchmark under .gpu.lock (requires GodotBenchmarkRunner on branch)
$qaOut = if ($FlatQaOut) { $OutDir } else { Join-Path $OutDir 'qa-suite' }
$captureResolution = $null
if ($QaSuite) {
    New-Item -ItemType Directory -Force -Path $qaOut | Out-Null
    $lockStart = [System.Diagnostics.Stopwatch]::StartNew()
    $timing = @{ qaMs = 0 }
    $qaAction = {
        $lockStart.Stop()
        $tRun = [System.Diagnostics.Stopwatch]::StartNew()
        $p = Start-Process -FilePath $godot -ArgumentList @(
            '--rendering-driver', 'd3d12', '--borderless', '--position', '0,0', '--resolution', '2560x1440', '--path', $spike,
            '--', '--shots-dir', $qaOut, '--benchmark-frames', "$effectiveBenchmarkFrames", '--disable-vsync', '--hide-hud', '--bridge-port', '0'
        ) -PassThru -NoNewWindow -RedirectStandardOutput (Join-Path $qaOut 'godot.log') -RedirectStandardError (Join-Path $qaOut 'godot.err.log')
        if (-not $p.WaitForExit(600000)) { Stop-Process -Id $p.Id -Force; throw "QA suite timed out" }
        $tRun.Stop()
        $timing.qaMs = [int]$tRun.ElapsedMilliseconds
    }.GetNewClosure()
    & $lockScript -Owner "marathon-$Tag-qa" -Action $qaAction -TimeoutSeconds 900
    $gpuLockWaitMs += [int]$lockStart.ElapsedMilliseconds
    $qaCaptureMs = $timing.qaMs
    $telPath = Join-Path $qaOut 'telemetry.json'
    $t = $null
    if (Test-Path -LiteralPath $telPath) {
        $t = Get-Content -LiteralPath $telPath -Raw | ConvertFrom-Json
        $avgFps = [math]::Round($t.avgFps, 1)
        $onePctLowFps = [math]::Round($t.onePctLowFps, 1)
        $p95SimStepMs = [math]::Round($t.p95SimStepMs, 2)
        $drawCalls = [int]$t.drawCalls
        $captureResolution = if ($null -ne $t.resolution) { [string]$t.resolution } else { '' }
        if ($null -ne $t.startedUtc -and $null -ne $t.finishedUtc) {
            try {
                $qaActiveRenderMs = [int][math]::Round(([datetime]::Parse([string]$t.finishedUtc) - [datetime]::Parse([string]$t.startedUtc)).TotalMilliseconds)
                $qaColdBootMs = [math]::Max(0, $qaCaptureMs - $qaActiveRenderMs)
            } catch {}
        }
        if ($captureResolution -ne '2560x1440') {
            Write-Host "[RESOLUTION_WARN] Expected 2560x1440 capture but telemetry.json reported '$captureResolution' (window clamping or display mismatch)!"
        }
    }
    if ($smokeMode -eq 'inline-qa-verified') {
        $qaLogText = [string](Get-Content (Join-Path $qaOut 'godot.log') -Raw -ErrorAction SilentlyContinue)
        $qaErrText = [string](Get-Content (Join-Path $qaOut 'godot.err.log') -Raw -ErrorAction SilentlyContinue)
        if (Test-Path -LiteralPath (Join-Path $qaOut 'godot.log.err')) {
            $qaErrText += "`n" + [string](Get-Content (Join-Path $qaOut 'godot.log.err') -Raw -ErrorAction SilentlyContinue)
        }
        $qaCombined = "$qaLogText`n$qaErrText"
        if ($qaLogText -notmatch '\[QA_OK\]') { throw "Inline QA boot check FAILED: missing [QA_OK] in $qaOut\godot.log" }
        $qaErrors = ([regex]::Matches($qaCombined, '(?m)(^|\s)(SCRIPT ERROR:|ERROR:|Unhandled Exception)')).Count
        $qaWarns = ([regex]::Matches($qaCombined, 'WARNING:|ERROR:')).Count
        $godotWarnings += $qaWarns
        if ($qaErrors -gt 0) { throw "Inline QA boot check FAILED: $qaErrors Godot script/C# runtime error(s) in $qaOut\godot*.log" }
        if ($null -eq $t) { throw "Inline QA boot check FAILED: missing or invalid telemetry.json in $qaOut" }
        $shotCnt = @($t.shots).Count
        if ($shotCnt -ne 8) { throw "Inline QA boot check FAILED: expected 8 shots in telemetry.json, found $shotCnt" }
        Write-Host "[INLINE_QA_SMOKE_OK] shots=$shotCnt errors=0 warnings=$qaWarns"
    }
    if ((Test-Path -LiteralPath $invScript) -and (Test-Path -LiteralPath (Join-Path $qaOut 'godot.log'))) {
        try {
            $rtInv = ((& $invScript -Worktree $spike -LogPath (Join-Path $qaOut 'godot.log') | Out-String) | ConvertFrom-Json)
            $visualInvariantsOk = [bool]$rtInv.ok
            $visualInvariantFailures = @($rtInv.failures)
            if (-not $visualInvariantsOk) { Write-Host "[VISUAL_INVARIANTS_WARN] runtime+static ($($visualInvariantFailures.Count)): $($visualInvariantFailures -join ' | ')" }
        } catch {}
    }
}

# 5b + 6. Post-QA Playtest Gate & Codex Red-Pen Critic (EXP-019: overlap concurrently when both enabled!)
$tier1ProbeMs = $null; $tier1ActionsPassed = $null; $tier1ActionsTotal = $null; $verifyPlaytestMs = $null
$criticMs = 0; $annotateMs = 0; $codexScore = $null; $overlappedPostQaMs = $null
$verifyScript = Join-Path $PSScriptRoot 'Verify-GodotLivePlaytest.ps1'
$parallelCritic = Join-Path $PSScriptRoot 'Run-CodexGodotCriticParallel.ps1'
$serialCritic = Join-Path $PSScriptRoot 'Run-CodexGodotCritic.ps1'
$annotateScript = Join-Path $PSScriptRoot 'Annotate-GodotCritique.ps1'
$ingestScript = Join-Path $PSScriptRoot 'Ingest-GodotCritiqueToBacklog.ps1'
$proofDir = Join-Path $OutDir 'playtest-proof'
$critiquePath = Join-Path $qaOut 'critique.json'
$wantCritic = ($RunCritic -and $QaSuite)
$useFastPlaytest = [bool]$FastPlaytest -or ($Gate -ge 3 -and $QaSuite -and $VerifyPlaytest -and -not $FullWorldPlaytest)

function Quote-PsArg([string]$a) { if ($a -match '[\s"]') { return '"' + ($a -replace '"', '\"') + '"' }; return $a }
function Start-AsyncPsJob([string[]]$ScriptArgs) {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'powershell.exe'
    $allArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $ScriptArgs
    $psi.Arguments = (($allArgs | ForEach-Object { Quote-PsArg $_ }) -join ' ')
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $utf8; $psi.StandardErrorEncoding = $utf8
    $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi
    $jSw = [System.Diagnostics.Stopwatch]::StartNew()
    [void]$p.Start()
    return [pscustomobject]@{ Proc = $p; Sw = $jSw; ElapsedMs = 0; OutTask = $p.StandardOutput.ReadToEndAsync(); ErrTask = $p.StandardError.ReadToEndAsync() }
}

function Invoke-PostCriticSteps([string]$CritPath, [string]$QaDir, [string]$AnnScript, [string]$IngScript, [bool]$DoIngest, [string]$RunTag) {
    $aMs = 0; $score = $null
    if ((Test-Path -LiteralPath $CritPath) -and (Test-Path -LiteralPath $AnnScript)) {
        $aSw = [System.Diagnostics.Stopwatch]::StartNew()
        & $AnnScript -RoundDir $QaDir | Out-Null
        $aSw.Stop(); $aMs = [int]$aSw.ElapsedMilliseconds
        $score = (Get-Content -LiteralPath $CritPath -Raw | ConvertFrom-Json).overallScore
    }
    if ($DoIngest -and (Test-Path -LiteralPath $CritPath) -and (Test-Path -LiteralPath $IngScript)) {
        $ingestOut = & $IngScript -CritiquePath $CritPath -RoundTag $RunTag
        Write-Host "[AUTO_INGEST] $($ingestOut -join ' ')"
    }
    return [pscustomobject]@{ AnnotateMs = $aMs; Score = $score }
}

if ($VerifyPlaytest -and $wantCritic) {
    if (-not (Test-Path -LiteralPath $verifyScript)) { throw "Verify script missing: $verifyScript" }
    $overlapSw = [System.Diagnostics.Stopwatch]::StartNew()
    $playArgs = @($verifyScript, '-ProjectDir', $spike, '-CaptureDir', $proofDir)
    if ($useFastPlaytest) { $playArgs += '-FastPlaytest' }
    $useParallel = (Test-Path -LiteralPath $parallelCritic)
    $criticExec = if ($useParallel) { $parallelCritic } else { $serialCritic }
    $criticArgs = @($criticExec, '-RoundDir', $qaOut, '-Gate', "$Gate")

    $playJob = Start-AsyncPsJob $playArgs
    $criticJob = if (Test-Path -LiteralPath $criticExec) { Start-AsyncPsJob $criticArgs } else { $null }
    $postCriticDone = $false
    try {
        while ($true) {
            if ($playJob.Proc.HasExited -and $playJob.Sw.IsRunning) { $playJob.Sw.Stop(); $playJob.ElapsedMs = [int]$playJob.Sw.ElapsedMilliseconds }
            if ($null -ne $criticJob -and $criticJob.Proc.HasExited -and $criticJob.Sw.IsRunning) { $criticJob.Sw.Stop(); $criticJob.ElapsedMs = [int]$criticJob.Sw.ElapsedMilliseconds }
            if ($null -ne $criticJob -and $criticJob.Proc.HasExited -and -not $postCriticDone) {
                $criticJob.Proc.WaitForExit()
                $criticMs = $criticJob.ElapsedMs
                $cOk = ($criticJob.Proc.ExitCode -eq 0 -and (Test-Path -LiteralPath $critiquePath))
                if (-not $cOk -and $useParallel -and (Test-Path -LiteralPath $serialCritic)) {
                    $cErr = ''; try { $cErr = $criticJob.ErrTask.GetAwaiter().GetResult() } catch {}
                    Write-Host "[CRITIC_FALLBACK] Overlapped parallel critic failed (exit=$($criticJob.Proc.ExitCode)): $cErr; falling back to serial..."
                    $sw.Restart(); & $serialCritic -RoundDir $qaOut -Gate $Gate | Out-Null; $sw.Stop(); $criticMs = [int]$sw.ElapsedMilliseconds
                }
                $pc = Invoke-PostCriticSteps $critiquePath $qaOut $annotateScript $ingestScript ([bool]$AutoIngestCritique) $Tag
                $annotateMs = $pc.AnnotateMs; $codexScore = $pc.Score
                $postCriticDone = $true
            }
            if ($playJob.Proc.HasExited -and ($null -eq $criticJob -or $postCriticDone)) { break }
            if ($overlapSw.Elapsed.TotalSeconds -gt 600) { throw "Overlapped post-QA (playtest + critic) exceeded 600s watchdog limit" }
            Start-Sleep -Milliseconds 100
        }
        $playJob.Proc.WaitForExit()
        $vOutTxt = $playJob.OutTask.GetAwaiter().GetResult()
        $vErrTxt = $playJob.ErrTask.GetAwaiter().GetResult()
        $vJsonLine = @($vOutTxt -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') }) | Select-Object -Last 1
        $vJson = if ($vJsonLine) { $vJsonLine | ConvertFrom-Json } else { $null }
        if ($playJob.Proc.ExitCode -ne 0 -or $null -eq $vJson -or -not $vJson.ok) {
            throw "Tier-1 live playtest gate FAILED (exit=$($playJob.Proc.ExitCode)): $vOutTxt $vErrTxt"
        }
        $tier1ProbeMs = [double]$vJson.probeMs
        $tier1ActionsPassed = [int]$vJson.actionsPassed
        if ($null -ne $vJson.actionsTotal) { $tier1ActionsTotal = [int]$vJson.actionsTotal }
        if ($null -ne $vJson.lockWaitMs) { $gpuLockWaitMs += [int]$vJson.lockWaitMs }
        $verifyPlaytestMs = if ($null -ne $vJson.execMs -and [int]$vJson.execMs -gt 0) { [int]$vJson.execMs } elseif ($null -ne $vJson.wallMs) { [int]$vJson.wallMs } else { $playJob.ElapsedMs }
    } finally {
        foreach ($jb in @($playJob, $criticJob)) {
            if ($null -eq $jb) { continue }
            try { if (-not $jb.Proc.HasExited) { Stop-Process -Id $jb.Proc.Id -Force -ErrorAction SilentlyContinue } } catch {}
            try { $jb.Proc.Dispose() } catch {}
        }
    }
    $overlapSw.Stop()
    $overlappedPostQaMs = [int]$overlapSw.ElapsedMilliseconds
    $savedOverlap = [math]::Max(0, ($verifyPlaytestMs + $criticMs + $annotateMs) - $overlappedPostQaMs)
    Write-Host "[POST_QA_OVERLAP] overlappedMs=$overlappedPostQaMs verifyPlaytestMs=$verifyPlaytestMs criticMs=$criticMs annotateMs=$annotateMs savedMs=$savedOverlap"
} else {
    if ($VerifyPlaytest) {
        if (-not (Test-Path -LiteralPath $verifyScript)) { throw "Verify script missing: $verifyScript" }
        $vParams = @{ ProjectDir = $spike; CaptureDir = $proofDir }
        if ($useFastPlaytest) { $vParams.FastPlaytest = $true }
        $vOut = & $verifyScript @vParams
        $vExit = $LASTEXITCODE
        $vJson = ($vOut | Out-String) | ConvertFrom-Json
        if ($vExit -ne 0 -or -not $vJson.ok) { throw "Tier-1 live playtest gate FAILED: $($vOut -join ' ')" }
        $tier1ProbeMs = [double]$vJson.probeMs
        $tier1ActionsPassed = [int]$vJson.actionsPassed
        if ($null -ne $vJson.actionsTotal) { $tier1ActionsTotal = [int]$vJson.actionsTotal }
        if ($null -ne $vJson.lockWaitMs) { $gpuLockWaitMs += [int]$vJson.lockWaitMs }
        $verifyPlaytestMs = if ($null -ne $vJson.execMs -and [int]$vJson.execMs -gt 0) { [int]$vJson.execMs } elseif ($null -ne $vJson.wallMs) { [int]$vJson.wallMs } else { $null }
    }
    if ($wantCritic) {
        $criticRan = $false
        if (Test-Path -LiteralPath $parallelCritic) {
            $sw.Restart()
            try {
                & $parallelCritic -RoundDir $qaOut -Gate $Gate | Out-Null
                if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $critiquePath)) { $criticRan = $true }
            } catch {
                Write-Host "[CRITIC_FALLBACK] Parallel critic failed ($($_.Exception.Message)); falling back to serial..."
            }
            $sw.Stop(); $criticMs = [int]$sw.ElapsedMilliseconds
        }
        if (-not $criticRan -and (Test-Path -LiteralPath $serialCritic)) {
            $sw.Restart()
            & $serialCritic -RoundDir $qaOut -Gate $Gate | Out-Null
            $sw.Stop(); $criticMs = [int]$sw.ElapsedMilliseconds
        }
        $pc = Invoke-PostCriticSteps $critiquePath $qaOut $annotateScript $ingestScript ([bool]$AutoIngestCritique) $Tag
        $annotateMs = $pc.AnnotateMs; $codexScore = $pc.Score
    }
}

# 7. Parse [BOOT_PROFILE] if emitted in smoke.log or qaOut\godot.log, then append row to workflow-metrics.jsonl
$bootProfile = $null
foreach ($bpLog in @((Join-Path $qaOut 'godot.log'), (Join-Path $OutDir 'smoke.log'))) {
    if ($null -ne $bootProfile -or -not (Test-Path -LiteralPath $bpLog)) { continue }
    $bpLine = [System.IO.File]::ReadLines($bpLog) | Where-Object { $_ -match '\[BOOT_PROFILE\]' } | Select-Object -Last 1
    if ($bpLine) {
        $bp = [ordered]@{}
        foreach ($m in [regex]::Matches($bpLine, '([A-Za-z0-9_]+)=([^\s]+)')) {
            $k = $m.Groups[1].Value; $v = $m.Groups[2].Value; $num = 0L
            $bp[$k] = if ([long]::TryParse($v, [ref]$num)) { $num } else { $v }
        }
        if ($bp.Count -gt 0) { $bootProfile = $bp }
    }
}
$row = [ordered]@{
    tsUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    tag = $Tag
    lane = $Lane
    buildMs = $buildMs
    smokeMs = $smokeMs
    smokeMode = $smokeMode
    benchmarkFrames = $effectiveBenchmarkFrames
    gpuLockWaitMs = $gpuLockWaitMs
    qaCaptureMs = $qaCaptureMs
    qaColdBootMs = $qaColdBootMs
    qaActiveRenderMs = $qaActiveRenderMs
    verifyPlaytestMs = $verifyPlaytestMs
    fastPlaytest = $useFastPlaytest
    uiSweepMs = $uiSweepMs
    uiShotCount = $uiShotCount
    criticMs = $criticMs
    annotateMs = $annotateMs
    overlappedPostQaMs = $overlappedPostQaMs
    avgFps = $avgFps
    onePctLowFps = $onePctLowFps
    p95SimStepMs = $p95SimStepMs
    drawCalls = $drawCalls
    captureResolution = $captureResolution
    codexScore = $codexScore
    stremioActive = $stremioActive
    gpuContenders = @($gpuContenders)
    tier1RefCount = $tier1RefCount
    tier1LinkedFiles = $tier1LinkedFiles
    tier1ProbeMs = $tier1ProbeMs
    tier1ActionsPassed = $tier1ActionsPassed
    tier1ActionsTotal = $tier1ActionsTotal
    bootProfile = $bootProfile
    visualInvariantsOk = $visualInvariantsOk
    visualInvariantFailures = @($visualInvariantFailures)
    warnings = ($buildWarnings + $godotWarnings)
}
$jsonLine = $row | ConvertTo-Json -Depth 4 -Compress
Add-Content -Path $metricsFile -Value $jsonLine -Encoding utf8

# 8. Auto-refresh visual progress gallery (ROUND_LOG.md) + live bottleneck status
$roundLogScript = Join-Path $PSScriptRoot 'Update-GodotRoundLog.ps1'
if (Test-Path -LiteralPath $roundLogScript) {
    & $roundLogScript | Out-Null
}
$bottleneckScript = Join-Path $PSScriptRoot 'Get-GodotWorkflowBottlenecks.ps1'
if (Test-Path -LiteralPath $bottleneckScript) {
    & $bottleneckScript | Out-Null
}
Write-Host $jsonLine
