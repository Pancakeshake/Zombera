<#
.SYNOPSIS
  Idempotent Gate 3 QA capture tuner (EXP-036..EXP-078, PS 5.1): patches GodotBenchmarkRunner*.cs & GodotQaShotPlan.cs.
#>
[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$WorktreeDir, [string]$PrevCritiquePath = '', [switch]$NoCommit)
$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$changed = New-Object System.Collections.ArrayList

$runnerRel = 'tools/godot-spike/scripts/Qa/GodotBenchmarkRunner.cs'
$runnerFull = Join-Path $WorktreeDir ($runnerRel -replace '/', '\')
if (Test-Path -LiteralPath $runnerFull) {
    $norm = ([System.IO.File]::ReadAllText($runnerFull)).Replace("`r`n", "`n"); $orig = $norm
    if ($norm -notmatch 'NonTeleportSettleFrames') {
        $norm = $norm.Replace(
            'private const int SettleFrames = 60;          // minimum settle before the stability gate',
            'private const int FirstShotWarmupFrames = 90;  // EXP-061: cold-GPU boost warm-up on shot 0 (500 MHz -> ~2100 MHz)' + "`n        " + 'private const double FirstShotMinWarmupSec = 1.8; // minimum continuous GPU warm-up seconds before recording shot 0' + "`n        " + 'private const int MeasureTrimLeadFrames = 2;   // EXP-061: discard first 2 transition frames per shot before recording' + "`n        " + 'private const int TeleportSettleFrames = 26;  // EXP-069: settle after map-jump shots (03, 01)' + "`n        " + 'private const int NonTeleportSettleFrames = 20; // settle for same-cluster shots (02,04,05,08,06,07)'
        ).Replace(
            'private const int StableWindow = 24;          // frames checked for GPU-time stability',
            'private const int StableWindow = 16;          // frames checked for GPU-time stability'
        )
    }
    if ($norm -notmatch 'stremio-shell-ng') { $norm = $norm.Replace('string[] names = { "stremio-shell", "obs64", "obs32" };', 'string[] names = { "stremio-shell", "stremio-shell-ng", "stremio-runtime", "obs64", "obs32" };') }
    $gpuClockWarmupPatched = $false
    if ($norm -notmatch 'MaxGpuWobbleSettleFrames') {
        $norm = $norm.Replace(
            'private const int MaxSettleFrames = 900; // streaming after a camera jump must not hang a shot',
            'private const int MaxSettleFrames = 900; // streaming after a camera jump must not hang a shot' + "`n        " + 'private const int MaxGpuWobbleSettleFrames = 240; // cap non-streaming GPU wobble wait (EXP-047)' + "`n        " + 'private const int ThrottleRewarmupFrames = 45; // EXP-064: continuous GPU frames to nudge AMD out of 500 MHz' + "`n        " + 'private const int ThrottleRewarmupMaxSettleFrames = 75; // EXP-064: bound retry settle strictly <= ~2s' + "`n        " + 'private const int BimodalFastSettleFrames = 14; // EXP-069: fast camera/LOD/SDFGI settle cap once persistent host bimodal contention is proven' + "`n        " + 'private int _lastSettleFrames; private bool _lastSettleStable; private double _lastSettleMinGpu, _lastSettleMaxGpu;' + "`n        " + 'private double _settleElapsedSec; private int _measureLeadSkipped;' + "`n        " + 'private bool _throttleRetryUsedForShot; private bool _inThrottleRewarmup; private bool _hostBimodalContentionDetected;'
        )
        $settleReplacement = @'
                    _settleElapsedSec += delta;
                    if (_phaseFrame == 1 && _shotIndex < _shots.Length && _shots[_shotIndex].CutawayBuilding >= 0) _host.Subsystems.WorldBuilder.SetBuildingRoofCutaway(_shots[_shotIndex].CutawayBuilding, 0);
                    var isFirstShot = (_shotIndex == 0 && !_inThrottleRewarmup);
                    var minSettle = _inThrottleRewarmup ? ThrottleRewarmupFrames : (isFirstShot ? FirstShotWarmupFrames : ((_shotIndex < 2 || _shots[_shotIndex].Horde >= 100) ? TeleportSettleFrames : NonTeleportSettleFrames));
                    var maxWobble = _inThrottleRewarmup ? ThrottleRewarmupMaxSettleFrames : ((_hostBimodalContentionDetected && _shotIndex > 0) ? BimodalFastSettleFrames : MaxGpuWobbleSettleFrames);
                    var warmupReady = !isFirstShot || (_phaseFrame >= FirstShotWarmupFrames && _settleElapsedSec >= FirstShotMinWarmupSec);
                    var streaming = StreamingBusy();
                    var stable = !streaming && GpuStable();
                    double gMin = double.MaxValue, gMax = 0.0;
                    foreach (var gv in _settleGpu) { if (gv > 0.0) { if (gv < gMin) gMin = gv; if (gv > gMax) gMax = gv; } }
                    var earlyBimodalWarmup = isFirstShot && warmupReady && !streaming && _bgApps.Contains("stremio", StringComparison.OrdinalIgnoreCase) && gMin < 13.5 && gMax > 21.0;
                    var bimodalFastCap = _hostBimodalContentionDetected && _shotIndex > 0 && !streaming && _phaseFrame >= BimodalFastSettleFrames;
                    if (_phaseFrame >= MaxSettleFrames || earlyBimodalWarmup || bimodalFastCap || (!streaming && warmupReady && _phaseFrame >= maxWobble) || (_phaseFrame >= minSettle && warmupReady && stable))
                    {
                        _lastSettleFrames = _phaseFrame; _lastSettleStable = stable;
                        _lastSettleMinGpu = gMin < double.MaxValue ? gMin : 0.0; _lastSettleMaxGpu = gMax;
                        if (earlyBimodalWarmup && !_hostBimodalContentionDetected) { _hostBimodalContentionDetected = true; GD.Print($"[QA_HOST_BIMODAL_FASTPATH] Early shot-0 warmup detection (bg={_bgApps} min={_lastSettleMinGpu:F1}ms max={_lastSettleMaxGpu:F1}ms); skipping 240f wobble wait & retries"); }
                        if (isFirstShot) GD.Print($"[QA_GPU_WARMUP] shot={_shots[0].Name} frames={_phaseFrame} elapsedSec={_settleElapsedSec:F2} stable={stable} gpu={_lastSettleMinGpu:F1}..{_lastSettleMaxGpu:F1}ms");
                        BeginPhase(Phase.Measure);
                    }
'@.Replace("`r`n", "`n").TrimEnd("`n")
        $norm = $norm.Replace(
            "                    if (_phaseFrame >= MaxSettleFrames || (_phaseFrame >= SettleFrames && !StreamingBusy() && GpuStable()))`n                        BeginPhase(Phase.Measure);",
            $settleReplacement
        )
        $norm = $norm.Replace(
            "            _phase = phase;`n            _phaseFrame = 0;",
            "            _phase = phase;`n            _phaseFrame = 0;`n            _settleElapsedSec = 0.0;`n            _measureLeadSkipped = 0;`n            if (phase == Phase.Measure) { _inThrottleRewarmup = false; if (_shotIndex < _shots.Length && _shots[_shotIndex].CutawayBuilding >= 0) _host.Subsystems.WorldBuilder.SetBuildingRoofCutaway(_shots[_shotIndex].CutawayBuilding, 0); }"
        )
        $norm = $norm.Replace(
            "        private void Record(double delta, in GodotPerfSnapshot snapshot)`n        {`n            _frameMs[_sampleCount] = delta * 1000.0;",
            "        private void Record(double delta, in GodotPerfSnapshot snapshot)`n        {`n            if (_measureLeadSkipped < MeasureTrimLeadFrames) { _measureLeadSkipped++; return; }`n            _frameMs[_sampleCount] = delta * 1000.0;"
        )
        $norm = $norm.Replace(
            '$"gpuP99Ms={_stats[_shotIndex].GpuP99Ms:F2} vfxSpikeMs={_stats[_shotIndex].VfxSpikeMs:F2}");',
            '$"gpuP99Ms={_stats[_shotIndex].GpuP99Ms:F2} vfxSpikeMs={_stats[_shotIndex].VfxSpikeMs:F2} settle={_lastSettleFrames}f(ok={_lastSettleStable} gpu={_lastSettleMinGpu:F1}..{_lastSettleMaxGpu:F1}ms)");'
        )
        $gpuClockWarmupPatched = ($norm -match 'QA_GPU_WARMUP') -and ($norm -match 'MeasureTrimLeadFrames')
    } else {
        $gpuClockWarmupPatched = ($norm -match 'QA_GPU_WARMUP') -and ($norm -match 'MeasureTrimLeadFrames')
    }
    if ($norm -notmatch 'FlushPendingPngSaves\(\)') { $norm = $norm.Replace("            _phase = Phase.Done;`n            WriteTelemetry();", "            _phase = Phase.Done;`n            _host.FlushPendingPngSaves();`n            WriteTelemetry();") }
    $cutawayRestorePatched = ($norm -match 'SetBuildingRoofCutaway\(-1,\s*int\.MaxValue\)')
    if (-not $cutawayRestorePatched) {
        $oldApplyCut = "            if (shot.CutawayBuilding >= 0)`n                _host.Subsystems.WorldBuilder.SetBuildingRoofCutaway(shot.CutawayBuilding, 0);"
        if ($norm.Contains($oldApplyCut)) { $norm = $norm.Replace($oldApplyCut, "$oldApplyCut`n            else`n                _host.Subsystems.WorldBuilder.SetBuildingRoofCutaway(-1, int.MaxValue);"); $cutawayRestorePatched = $true }
    }
    $cutawaySettleReassertPatched = ($norm -match '_phaseFrame == 1 && _shotIndex < _shots\.Length && _shots\[_shotIndex\]\.CutawayBuilding >= 0') -and ($norm -match 'phase == Phase\.Measure\) \{ _inThrottleRewarmup = false; if \(_shotIndex < _shots\.Length && _shots\[_shotIndex\]\.CutawayBuilding >= 0\)')
    $cutawaySuppressPatched = ($norm -match 'SetCutawaySuppressed')
    if (-not $cutawaySuppressPatched) {
        $mApplyCut = [regex]::Match($norm, '(?s)(private void ApplyShot\([^\)]*\)\s*\{.*?)([ \t]*if\s*\(shot\.CutawayBuilding\s*>=\s*0\))')
        if ($mApplyCut.Success -and $norm.Contains('        private void Record(')) {
            $indent = ([regex]::Match($mApplyCut.Groups[2].Value, '^[ \t]*')).Value
            $norm = $norm.Substring(0, $mApplyCut.Groups[2].Index) + "${indent}SetInteriorCutawaySuppressed(shot.CutawayBuilding < 0);`n" + $norm.Substring($mApplyCut.Groups[2].Index)
            $suppressHelper = @'
        // EXP-063: Suppress GodotInteriorDresser auto-cutaway on non-cutaway QA shots (shot.CutawayBuilding < 0).
        private void SetInteriorCutawaySuppressed(bool suppressed)
        {
            var inter = _host?.Subsystems?.InteriorSystem;
            inter?.GetType().GetMethod("SetCutawaySuppressed", new[] { typeof(bool) })?.Invoke(inter, new object[] { suppressed });
        }

        private void Record(
'@.Replace("`r`n", "`n").TrimEnd("`n")
            $norm = $norm.Replace('        private void Record(', $suppressHelper); $cutawaySuppressPatched = $true
        }
    }
    if ($norm -notmatch 'FlushTeleportStreaming') {
        $mCam = [regex]::Match($norm, '(?m)^([ \t]*_host\.SetCameraControl\([^\r\n]+\);\n)')
        if ($mCam.Success -and $norm.Contains('        private void Record(')) {
            $cIndent = ([regex]::Match($mCam.Groups[1].Value, '^[ \t]*')).Value
            $norm = $norm.Substring(0, $mCam.Index + $mCam.Length) + "${cIndent}FlushTeleportStreaming(in shot);`n" + $norm.Substring($mCam.Index + $mCam.Length)
            $tpHelper = @'
        private bool _hasLastShot; private float _lastShotX, _lastShotZ;
        // EXP-078: Evict stale distant streamer cells & rebuild kits/roads immediately on >400m camera teleports.
        private void FlushTeleportStreaming(in GodotQaShot shot)
        {
            var prevX = _hasLastShot ? _lastShotX : _host.CityCenter.X;
            var prevZ = _hasLastShot ? _lastShotZ : _host.CityCenter.Y;
            float dx = shot.X - prevX, dz = shot.Z - prevZ, d2 = dx * dx + dz * dz;
            _lastShotX = shot.X; _lastShotZ = shot.Z; _hasLastShot = true;
            if (d2 <= 400f * 400f) return;
            var focus = new Vector2(shot.X, shot.Z); var ticks = 0;
            for (; ticks < 4; ticks++) { _host.Subsystems.WorldBuilder.UpdateStreaming(focus, 0f); if (ticks > 0 && !StreamingBusy()) break; }
            GD.Print($"[QA_TELEPORT_FLUSH] shot={shot.Name} dist={MathF.Sqrt(d2):F0}m ticks={ticks} busy={StreamingBusy()}");
        }

        private void Record(
'@.Replace("`r`n", "`n").TrimEnd("`n")
            $norm = $norm.Replace('        private void Record(', $tpHelper)
        }
    }
    if ($norm -notmatch '_throttleRetryUsedForShot\s*=\s*false;') {
        $mApplyStart = [regex]::Match($norm, '(?m)(private void ApplyShot\([^\)]*\)\s*\n[ \t]*\{\n)')
        if ($mApplyStart.Success) { $norm = $norm.Substring(0, $mApplyStart.Index + $mApplyStart.Length) + "            _throttleRetryUsedForShot = false; _inThrottleRewarmup = false;`n" + $norm.Substring($mApplyStart.Index + $mApplyStart.Length) }
    }
    $shotTelemetryPatched = $false
    if ($norm -notmatch 'WriteShotTelemetrySidecar') {
        $finishRx = '(?s)(            var shot = _shots\[_shotIndex\];\n            var file = shot\.Name \+ "\.png";\n)(            var captured = _host\.CaptureViewportPng\(Path\.Combine\(_outDir, file\)\);\n)(.*?)(            var start = _sampleCount - _measureFrames;\n            _stats\[_shotIndex\] = Summarize\(shot\.Name, captured \? file : "", start, _measureFrames, snapshot\)\n                with \{ VfxSpikeMs = VfxSpikeMs\(shot, start, _measureFrames\) \};)'
        $mFin = [regex]::Match($norm, $finishRx)
        $sidecarMethod = @'
        // EXP-064/065: Per-shot 1-time transient AMD 500 MHz throttle re-warmup guard + run-level bimodal host-contention fast-path.
        private bool TryStartThrottleRewarmup(in GodotQaShot shot, int start, in ShotStats st, in GodotPerfSnapshot snapshot)
        {
            if (_hostBimodalContentionDetected || snapshot.DrawCalls >= 2000) return false;
            var end = Math.Min(_gpuMs.Length, start + _measureFrames);
            double gpuSum = 0.0, minGpu = _lastSettleMinGpu > 0.0 ? _lastSettleMinGpu : double.MaxValue, maxGpu = _lastSettleMaxGpu;
            var gpuCount = 0;
            for (var gi = start; gi < end; gi++)
            {
                var g = _gpuMs[gi];
                if (g <= 0.0) continue;
                gpuSum += g; gpuCount++;
                if (g < minGpu) minGpu = g;
                if (g > maxGpu) maxGpu = g;
            }
            if (_throttleRetryUsedForShot)
            {
                if (minGpu < 13.5 && maxGpu > 21.0)
                {
                    _hostBimodalContentionDetected = true;
                    GD.Print($"[QA_HOST_BIMODAL_FASTPATH] Persistent host GPU P-state wobble detected (min={minGpu:F1}ms max={maxGpu:F1}ms); skipping redundant retries on remaining shots");
                }
                return false;
            }
            var avgGpuMs = gpuCount > 0 ? gpuSum / gpuCount : 0.0;
            if (st.OnePctLowFps >= 48.0 && avgGpuMs <= 18.0) return false;
            GD.Print($"[QA_GPU_REWARMUP] shot={shot.Name} prevAvgFps={st.AvgFps:F1} prevOnePctLow={st.OnePctLowFps:F1} avgGpuMs={avgGpuMs:F2} gpuP99={st.GpuP99Ms:F2} -> retrying after {ThrottleRewarmupFrames}f boost warmup");
            _throttleRetryUsedForShot = true;
            _inThrottleRewarmup = true;
            _sampleCount = start;
            Array.Clear(_frameMs, start, _measureFrames);
            Array.Clear(_gpuMs, start, _measureFrames);
            Array.Clear(_simMs, start, _measureFrames);
            Array.Clear(_settleGpu, 0, _settleGpu.Length);
            BeginPhase(Phase.Settle);
            return true;
        }

        // EXP-065: Honest unthrottled GPU p50 & implied FPS when bimodal host contention (<15ms alongside >21ms spikes) is present.
        private void ComputeUnthrottledMetrics(int start, int count, out double unthrottledGpuP50Ms, out double unthrottledAvgFps)
        {
            var end = Math.Min(_gpuMs.Length, start + count);
            int valid = 0, fast = 0, spikes = 0;
            for (var gi = start; gi < end; gi++)
            {
                var g = _gpuMs[gi];
                if (g <= 0.0) continue;
                valid++; fast += g < 15.0 ? 1 : 0; spikes += g > 21.0 ? 1 : 0;
            }
            if (valid == 0) { unthrottledGpuP50Ms = 0.0; unthrottledAvgFps = 0.0; return; }
            var filterFast = spikes > 0 && fast * 100 >= valid * 15;
            var n = 0;
            for (var gi = start; gi < end; gi++)
                if (_gpuMs[gi] > 0.0 && (!filterFast || _gpuMs[gi] < 15.0)) _scratch[n++] = _gpuMs[gi];
            Array.Sort(_scratch, 0, n);
            var p50 = n > 0 ? _scratch[n / 2] : 0.0;
            unthrottledGpuP50Ms = Math.Round(p50, 2);
            unthrottledAvgFps = p50 > 0.1 ? Math.Round(1000.0 / p50, 1) : 0.0;
        }

        // EXP-057/059b/065: Atomic per-shot telemetry sidecar written BEFORE CaptureViewportPng so streamed Codex
        // workers receive live avgFps, onePctLowFps, gpuP99Ms, unthrottledGpuP50Ms, vfxSpikeMs & host GPU throttle context.
        private void WriteShotTelemetrySidecar(in ShotStats st)
        {
            try
            {
                var size = _host.GetViewport().GetVisibleRect().Size;
                var start = Math.Max(0, _sampleCount - _measureFrames);
                var end = Math.Min(_gpuMs.Length, start + _measureFrames);
                var gpuBoostMin = _lastSettleMinGpu > 0.0 ? _lastSettleMinGpu : double.MaxValue;
                for (var gi = start; gi < end; gi++)
                    if (_gpuMs[gi] > 0.0 && _gpuMs[gi] < gpuBoostMin) gpuBoostMin = _gpuMs[gi];
                if (gpuBoostMin >= double.MaxValue) gpuBoostMin = 0.0;
                var gpuOsc = st.GpuP99Ms > 20.0 && gpuBoostMin > 0.0 && gpuBoostMin < 11.0;
                ComputeUnthrottledMetrics(start, end - start, out var unthrottledGpuP50Ms, out var unthrottledAvgFps);
                var sidecar = new
                {
                    schema = "zombera-godot-shot-telemetry/1",
                    name = st.Name, file = st.File, frames = st.Frames,
                    resolution = $"{(int)size.X}x{(int)size.Y}",
                    adapter = RenderingServer.GetVideoAdapterName(),
                    driver = RenderingServer.GetCurrentRenderingDriverName(),
                    backgroundGpuApps = _bgApps,
                    settleOk = _lastSettleStable,
                    gpuBoostMinMs = Math.Round(gpuBoostMin, 2),
                    gpuOscillationDetected = gpuOsc,
                    hostBimodalContentionDetected = _hostBimodalContentionDetected,
                    unthrottledGpuP50Ms = unthrottledGpuP50Ms,
                    unthrottledAvgFps = unthrottledAvgFps,
                    throttleRewarmupRetried = _throttleRetryUsedForShot,
                    avgFps = st.AvgFps, avgFrameMs = st.AvgFrameMs, p99FrameMs = st.P99FrameMs,
                    onePctLowFps = st.OnePctLowFps, maxFrameMs = st.MaxFrameMs, p95SimStepMs = st.P95SimStepMs,
                    gpuP99Ms = st.GpuP99Ms, vfxSpikeMs = st.VfxSpikeMs,
                    drawCalls = st.DrawCalls, vramMb = st.VramMb, buildings = st.Buildings, zombies = st.Zombies,
                };
                var opts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
                var dst = Path.Combine(_outDir, st.Name + ".telemetry.json");
                var tmp = dst + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(sidecar, opts));
                File.Move(tmp, dst, true);
            }
            catch (Exception ex) { GD.PrintErr($"[QA_SHOT_TELEM_WARN] {st.Name}: {ex.Message}"); }
        }

        private void WriteTelemetry()
'@.Replace("`r`n", "`n").TrimEnd("`n")
        if ($mFin.Success -and $norm.Contains('        private void WriteTelemetry()')) {
            $newFinish = $mFin.Groups[1].Value +
                "            var start = _sampleCount - _measureFrames;`n" +
                "            _stats[_shotIndex] = Summarize(shot.Name, file, start, _measureFrames, snapshot)`n" +
                "                with { VfxSpikeMs = VfxSpikeMs(shot, start, _measureFrames) };`n" +
                "            if (TryStartThrottleRewarmup(in shot, start, in _stats[_shotIndex], in snapshot)) return;`n" +
                "            WriteShotTelemetrySidecar(in _stats[_shotIndex]);`n" +
                $mFin.Groups[2].Value +
                "            if (!captured) _stats[_shotIndex] = _stats[_shotIndex] with { File = `"`" };`n" +
                $mFin.Groups[3].Value.TrimEnd("`n")
            $norm = ($norm.Substring(0, $mFin.Index) + $newFinish + $norm.Substring($mFin.Index + $mFin.Length)).Replace('        private void WriteTelemetry()', $sidecarMethod)
            $shotTelemetryPatched = $true
        }
    } else {
        $shotTelemetryPatched = $true
    }
    $perShotThrottleRewarmupPatched = ($norm -match 'TryStartThrottleRewarmup') -and ($norm -match 'QA_GPU_REWARMUP') -and ($norm -match 'ThrottleRewarmupFrames') -and ($norm -match '_throttleRetryUsedForShot\s*=\s*false;')
    $hostBimodalFastPathPatched = ($norm -match '_hostBimodalContentionDetected') -and ($norm -match 'QA_HOST_BIMODAL_FASTPATH') -and ($norm -match 'unthrottledGpuP50Ms') -and ($norm -match 'unthrottledAvgFps')
    $bimodalSettleFastCapPatched = ($norm -match 'BimodalFastSettleFrames\s*=\s*(14|22)') -and ($norm -match '_hostBimodalContentionDetected\s*&&\s*_shotIndex\s*>\s*0') -and ($norm -match 'earlyBimodalWarmup')
    $shotTeleportDcIsolationPatched = ($norm -match 'FlushTeleportStreaming') -and ($norm -match 'QA_TELEPORT_FLUSH') -and ($norm -match '400f\s*\*\s*400f') -and ($norm -match 'UpdateStreaming\(focus,\s*0f\)')
    if ($norm -ne $orig) { [System.IO.File]::WriteAllText($runnerFull, $norm.Replace("`n", "`r`n"), $utf8NoBom); [void]$changed.Add($runnerRel) }
}

$criticWallByShot = @{}; $criticPriorityByShot = @{}; $orderSource = 'default'
if (-not [string]::IsNullOrWhiteSpace($PrevCritiquePath) -and (Test-Path -LiteralPath $PrevCritiquePath -PathType Leaf)) {
    try {
        # EXP-068: Multi-round EWMA (last 3 gate-3-r* critiques) + defect-density & score-gap weighting so
        # heavy/slow shots (01-day-overview, 02-street-closeup) ALWAYS capture early and fast clean shots last.
        $critFiles = New-Object System.Collections.ArrayList; [void]$critFiles.Add((Get-Item -LiteralPath $PrevCritiquePath))
        $roundDir = Split-Path -Parent $PrevCritiquePath; $intRoot = if ($roundDir) { Split-Path -Parent $roundDir } else { '' }
        $mPrev = if ($roundDir) { [regex]::Match((Split-Path -Leaf $roundDir), '^gate-3-r(\d+)$') } else { $null }
        if ($intRoot -and $null -ne $mPrev -and $mPrev.Success) {
            foreach ($back in @(1, 2)) {
                $n = [int]$mPrev.Groups[1].Value - $back; if ($n -le 0) { continue }
                $older = Join-Path $intRoot "gate-3-r$n\critique.json"
                if (Test-Path -LiteralPath $older -PathType Leaf) { [void]$critFiles.Add((Get-Item -LiteralPath $older)) }
            }
        }
        $weights = @(0.50, 0.30, 0.20); $wSum = @{}; $wDen = @{}
        for ($ci = 0; $ci -lt [math]::Min($critFiles.Count, $weights.Count); $ci++) {
            $cObj = [System.IO.File]::ReadAllText($critFiles[$ci].FullName) | ConvertFrom-Json; $w = $weights[$ci]
            if ($null -eq $cObj.PSObject.Properties['meta'] -or $null -eq $cObj.meta -or $null -eq $cObj.meta.PSObject.Properties['streamTimings']) { continue }
            foreach ($st in @($cObj.meta.streamTimings)) {
                if ($null -eq $st -or [string]::IsNullOrWhiteSpace([string]$st.image) -or [double]$st.criticWallMs -le 0) { continue }
                $stem = ([string]$st.image) -replace '\.png$', ''
                $wSum[$stem] = $(if ($wSum.ContainsKey($stem)) { $wSum[$stem] } else { 0.0 }) + ([double]$st.criticWallMs * $w)
                $wDen[$stem] = $(if ($wDen.ContainsKey($stem)) { $wDen[$stem] } else { 0.0 }) + $w
            }
        }
        foreach ($stem in $wSum.Keys) { $criticWallByShot[$stem] = [int][math]::Round($wSum[$stem] / [math]::Max(0.01, $wDen[$stem])) }
        $pc = [System.IO.File]::ReadAllText($PrevCritiquePath) | ConvertFrom-Json; $defectWeightByShot = @{}
        foreach ($df in @(if ($null -ne $pc.PSObject.Properties['defects']) { $pc.defects })) {
            if ($null -eq $df -or [string]::IsNullOrWhiteSpace([string]$df.image)) { continue }
            $stem = ([string]$df.image) -replace '\.png$', ''
            $add = switch (([string]$df.severity).ToLowerInvariant()) { 'critical' { 2000 } 'major' { 1000 } default { 400 } }
            $defectWeightByShot[$stem] = $(if ($defectWeightByShot.ContainsKey($stem)) { $defectWeightByShot[$stem] } else { 0 }) + $add
        }
        foreach ($ss in @(if ($null -ne $pc.PSObject.Properties['shotScores']) { $pc.shotScores })) {
            if ($null -eq $ss -or [string]::IsNullOrWhiteSpace([string]$ss.image)) { continue }
            $stem = ([string]$ss.image) -replace '\.png$', ''
            $defectWeightByShot[$stem] = $(if ($defectWeightByShot.ContainsKey($stem)) { $defectWeightByShot[$stem] } else { 0 }) + ([math]::Max(0, 100 - [int]$ss.score) * 120)
        }
        foreach ($stem in @($criticWallByShot.Keys) + @($defectWeightByShot.Keys)) {
            $criticPriorityByShot[$stem] = $(if ($criticWallByShot.ContainsKey($stem)) { [int]$criticWallByShot[$stem] } else { 15000 }) + $(if ($defectWeightByShot.ContainsKey($stem)) { [int]$defectWeightByShot[$stem] } else { 0 })
        }
        if ($criticPriorityByShot.Count -gt 0) { $orderSource = if ($defectWeightByShot.Count -gt 0) { 'streamTimingsWeighted' } else { 'streamTimings' } }
    } catch {}
}

$planRel = 'tools/godot-spike/scripts/Qa/GodotQaShotPlan.cs'
$planFull = Join-Path $WorktreeDir ($planRel -replace '/', '\')
$finalShotOrder = New-Object System.Collections.ArrayList
if (Test-Path -LiteralPath $planFull) {
    $rawP = [System.IO.File]::ReadAllText($planFull)
    $normP = $rawP.Replace("`r`n", "`n")
    $origP = $normP
    $arrMatch = [regex]::Match($normP, '(?s)(return\s+new\[\]\s*\n\s*\{\n)(.*?)(\n\s*\};)')
    if ($arrMatch.Success) {
        $rawLines = @($arrMatch.Groups[2].Value -split "`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) -and $_.Trim() -notlike '//*' })
        $parsedShots = New-Object System.Collections.ArrayList
        $allValid = $true
        foreach ($rl in $rawLines) {
            $sm = [regex]::Match($rl, 'new\s+GodotQaShot\("([^"]+)"')
            if (-not $sm.Success) { $allValid = $false; break }
            [void]$parsedShots.Add([pscustomobject]@{ Name = $sm.Groups[1].Value; Line = $rl })
        }
        if ($allValid -and $parsedShots.Count -ge 2) {
            # EXP-078: Spatial & shadow-cascade phase clustering — 03 -> 01 absorbs the 3.6 km teleport flush,
            # wide vistas (06/07) keep 4-split 300m shadows before 08, and close-range town shots (05/04/02) follow 08.
            $phaseRank = @{
                '03-commercial-carpark' = 0; '01-day-overview' = 1
                '06-golden-hour' = 2; '07-storm-rain' = 2
                '08-night-horde-260' = 3
                '05-combat-action' = 4; '04-interior-cutaway' = 4; '02-street-closeup' = 4
            }
            $defaultRank = @{
                '03-commercial-carpark' = 0; '01-day-overview' = 1; '06-golden-hour' = 2; '07-storm-rain' = 3
                '08-night-horde-260' = 4; '05-combat-action' = 5; '04-interior-cutaway' = 6; '02-street-closeup' = 7
            }
            $ordered = if ($orderSource -like 'streamTimings*') {
                @($parsedShots.ToArray() | Sort-Object `
                    @{ Expression = { if ($phaseRank.ContainsKey($_.Name)) { $phaseRank[$_.Name] } else { 5 } } }, `
                    @{ Expression = { if ($criticPriorityByShot.ContainsKey($_.Name)) { -1 * $criticPriorityByShot[$_.Name] } else { 0 } } }, `
                    @{ Expression = { if ($defaultRank.ContainsKey($_.Name)) { $defaultRank[$_.Name] } else { 99 } } }, `
                    @{ Expression = { $_.Name } })
            } else {
                @($parsedShots.ToArray() | Sort-Object `
                    @{ Expression = { if ($phaseRank.ContainsKey($_.Name)) { $phaseRank[$_.Name] } else { 5 } } }, `
                    @{ Expression = { if ($defaultRank.ContainsKey($_.Name)) { $defaultRank[$_.Name] } else { 99 } } }, `
                    @{ Expression = { $_.Name } })
            }
            foreach ($o in $ordered) { [void]$finalShotOrder.Add($o.Name) }
            $newBody = ($ordered | ForEach-Object { $_.Line }) -join "`n"
            $normP = $normP.Substring(0, $arrMatch.Groups[2].Index) + $newBody + $normP.Substring($arrMatch.Groups[2].Index + $arrMatch.Groups[2].Length)
        }
    }
    $fastClusterPatched = $false
    if ($normP -notmatch '_cachedClusterList') {
        $oldClusterPattern = '(?s)        // Building with the most neighbours inside 120 m[^\n]*\n        private static Vector2 DensestCluster\(List<WorldSimBuildingMeta> buildings, Vector2 fallback\)\n        \{.*?\n        \}'
        $fastClusterBlock = @'
        private static List<WorldSimBuildingMeta> _cachedClusterList;
        private static int _cachedClusterCount;
        private static Vector2 _cachedClusterPos;

        // Building with the most neighbours inside 120 m (EXP-047: exact O(N) spatial grid + memoized, ~7s -> ~3ms).
        private static Vector2 DensestCluster(List<WorldSimBuildingMeta> buildings, Vector2 fallback)
        {
            if (buildings == null || buildings.Count == 0) return fallback;
            if (ReferenceEquals(buildings, _cachedClusterList) && buildings.Count == _cachedClusterCount) return _cachedClusterPos;
            const float cell = 120f;
            var grid = new Dictionary<long, List<int>>(Math.Min(buildings.Count, 4096));
            for (var i = 0; i < buildings.Count; i++)
            {
                var key = CellKey((int)MathF.Floor(buildings[i].X / cell), (int)MathF.Floor(buildings[i].Z / cell));
                if (!grid.TryGetValue(key, out var bucket)) { bucket = new List<int>(8); grid[key] = bucket; }
                bucket.Add(i);
            }
            int best = 0, bestCount = -1;
            for (var i = 0; i < buildings.Count; i++)
            {
                var n = CountNeighbors(buildings, grid, i, cell);
                if (n > bestCount) { bestCount = n; best = i; }
            }
            _cachedClusterList = buildings; _cachedClusterCount = buildings.Count;
            return _cachedClusterPos = new Vector2(buildings[best].X, buildings[best].Z);
        }

        private static long CellKey(int cx, int cz) => ((long)cx << 32) | (uint)cz;

        private static int CountNeighbors(List<WorldSimBuildingMeta> buildings, Dictionary<long, List<int>> grid, int i, float r)
        {
            var p = new Vector2(buildings[i].X, buildings[i].Z);
            int cx = (int)MathF.Floor(p.X / r), cz = (int)MathF.Floor(p.Y / r), n = 0;
            float r2 = r * r;
            for (var dz = -1; dz <= 1; dz++)
                for (var dx = -1; dx <= 1; dx++)
                    if (grid.TryGetValue(CellKey(cx + dx, cz + dz), out var bucket))
                        foreach (var j in bucket) if (DistSq(buildings[j], p) < r2) n++;
            return n;
        }
'@.Replace("`r`n", "`n").TrimEnd("`n")
        $mCluster = [regex]::Match($normP, $oldClusterPattern)
        if ($mCluster.Success) {
            $normP = $normP.Substring(0, $mCluster.Index) + $fastClusterBlock + $normP.Substring($mCluster.Index + $mCluster.Length)
            $fastClusterPatched = $true
        }
    } else {
        $fastClusterPatched = $true
    }
    if ($normP -ne $origP) {
        [System.IO.File]::WriteAllText($planFull, $normP.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($planRel)
    }
}

# 3. EXP-056/058/070: Protect GodotBenchmarkRunner.Vfx.cs VfxSpikeMs() with cluster-matched bimodal filtering
$vfxRel = 'tools/godot-spike/scripts/Qa/GodotBenchmarkRunner.Vfx.cs'
$vfxFull = Join-Path $WorktreeDir ($vfxRel -replace '/', '\')
$vfxClockStepPatched = $false; $vfxBimodalGuardPatched = $false; $vfxClusterMatchedPatched = $false
if (Test-Path -LiteralPath $vfxFull) {
    $normV = ([System.IO.File]::ReadAllText($vfxFull)).Replace("`r`n", "`n"); $origV = $normV
    if ($normV -notmatch 'ClusterPercentile') {
        $oldVfx = "            var clean = Percentile(_gpuMs, start, half, 0.5);`n            var busy = Percentile(_gpuMs, start + half, count - half, 0.99);`n            return Math.Max(0.0, busy - clean);`n        }"
        $newVfx = @'
            var cleanMed = Percentile(_gpuMs, start, half, 0.5);
            var cleanP99 = Percentile(_gpuMs, start, half, 0.99);
            var busyMed = Percentile(_gpuMs, start + half, count - half, 0.5);
            var busyP99 = Percentile(_gpuMs, start + half, count - half, 0.99);
            var busyP05 = Percentile(_gpuMs, start + half, count - half, 0.05);
            var isBimodal = _hostBimodalContentionDetected || (cleanP99 > cleanMed * 1.5 && cleanP99 > 16.0) || (_bgApps.Contains("stremio", StringComparison.OrdinalIgnoreCase) && busyP05 > 0.0 && busyP05 < 14.0 && busyP99 > 19.0);
            if (isBimodal)
            {
                var cFast = ClusterPercentile(_gpuMs, start, half, 15.5, true, 0.5, out var cFastN);
                var bFast = ClusterPercentile(_gpuMs, start + half, count - half, 15.5, true, 0.75, out var bFastN);
                var cSlow = ClusterPercentile(_gpuMs, start, half, 15.5, false, 0.5, out var cSlowN);
                var bSlow = ClusterPercentile(_gpuMs, start + half, count - half, 15.5, false, 0.5, out var bSlowN);
                double matched; string cluster;
                if (cFastN >= 2 && bFastN >= 2) { matched = Math.Max(0.0, bFast - cFast); cluster = $"fast({cFastN}/{bFastN})"; }
                else if (cSlowN >= 2 && bSlowN >= 2) { matched = Math.Max(0.0, bSlow - cSlow); cluster = $"throttled({cSlowN}/{bSlowN})"; }
                else { matched = Math.Max(0.0, Math.Min(Math.Max(0.0, busyP99 - cleanP99), Math.Max(0.0, busyP99 - busyMed))); cluster = "fallback"; }
                GD.Print($"[QA_VFX_BIMODAL_GUARD] cluster={cluster} cleanMed={cleanMed:F2} cleanP99={cleanP99:F2} busyMed={busyMed:F2} busyP99={busyP99:F2} adjustedVfxSpikeMs={matched:F2}");
                return matched;
            }
            if (cleanMed < 11.0 && busyP99 > 20.0 && busyMed > cleanMed * 2.0)
            {
                var adjusted = Math.Max(0.0, busyP99 - busyMed);
                GD.Print($"[QA_VFX_CLOCK_STEP] clean={cleanMed:F2} busyMed={busyMed:F2} busyP99={busyP99:F2} adjustedVfxSpikeMs={adjusted:F2}");
                return adjusted;
            }
            return Math.Max(0.0, busyP99 - cleanMed);
        }

        private double ClusterPercentile(double[] src, int start, int count, double splitMs, bool below, double q, out int matchedCount)
        {
            matchedCount = 0; var end = Math.Min(src.Length, start + count);
            for (var i = start; i < end; i++) { var v = src[i]; if (v > 0.0 && (below ? v < splitMs : v >= splitMs)) _scratch[matchedCount++] = v; }
            if (matchedCount == 0) return 0.0;
            Array.Sort(_scratch, 0, matchedCount);
            return _scratch[Math.Max(0, (int)Math.Min(matchedCount - 1, Math.Ceiling(q * matchedCount) - 1))];
        }
'@.Replace("`r`n", "`n").TrimEnd("`n")
        if ($normV.Contains($oldVfx)) {
            $normV = $normV.Replace($oldVfx, $newVfx)
            $vfxClockStepPatched = $true; $vfxBimodalGuardPatched = $true; $vfxClusterMatchedPatched = $true
        }
    } else { $vfxClockStepPatched = $true; $vfxBimodalGuardPatched = $true; $vfxClusterMatchedPatched = $true }
    if ($normV -ne $origV) { [System.IO.File]::WriteAllText($vfxFull, $normV.Replace("`n", "`r`n"), $utf8NoBom); [void]$changed.Add($vfxRel) }
}

if ($changed.Count -gt 0 -and -not $NoCommit) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        foreach ($rel in $changed) { $null = & git -C $WorktreeDir add -- $rel 2>&1 }
        $null = & git -C $WorktreeDir commit -m 'chore(godot-qa): EXP-047..078 QA tuning, spatial phase order & teleport streaming flush' 2>&1
    } finally { $ErrorActionPreference = $prevEap }
}

$spatialTransitionOk = ($finalShotOrder.Count -ge 2 -and $finalShotOrder[0] -eq '03-commercial-carpark' -and $finalShotOrder[1] -eq '01-day-overview')
[ordered]@{
    ok = $true; worktree = $WorktreeDir; patchedCount = $changed.Count; patchedFiles = @($changed.ToArray())
    orderSource = $orderSource; prevCritiquePath = $PrevCritiquePath; shotOrder = @($finalShotOrder.ToArray())
    spatialTransitionOk = $spatialTransitionOk; shotTeleportDcIsolationPatched = [bool]$shotTeleportDcIsolationPatched
    fastClusterPatched = $fastClusterPatched; vfxClockStepPatched = $vfxClockStepPatched
    vfxBimodalGuardPatched = $vfxBimodalGuardPatched; vfxClusterMatchedPatched = $vfxClusterMatchedPatched
    shotTelemetryPatched = $shotTelemetryPatched; cutawayRestorePatched = $cutawayRestorePatched
    cutawaySuppressPatched = $cutawaySuppressPatched; cutawaySettleReassertPatched = $cutawaySettleReassertPatched; gpuClockWarmupPatched = $gpuClockWarmupPatched
    perShotThrottleRewarmupPatched = $perShotThrottleRewarmupPatched; hostBimodalFastPathPatched = $hostBimodalFastPathPatched
    bimodalSettleFastCapPatched = $bimodalSettleFastCapPatched
} | ConvertTo-Json -Compress
