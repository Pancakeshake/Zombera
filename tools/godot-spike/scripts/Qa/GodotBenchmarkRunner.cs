// GodotBenchmarkRunner.cs — Track A QA harness: one Godot run walks the 8-shot plan
// (apply → settle → measure frame times → capture PNG) and writes telemetry.json.

using System;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotBenchmarkRunner : IGodotQaHarness
    {
        private const int SettleFrames = 60;          // minimum settle before the stability gate
        private const int StableWindow = 24;          // frames checked for GPU-time stability
        private const float StableSpread = 0.2f;      // allowed (max-min)/min before we measure
        private readonly double[] _settleGpu = new double[StableWindow];
        private string _bgApps = "";
        private const int DefaultMeasureFrames = 120;
        private const int MaxSettleFrames = 900; // streaming after a camera jump must not hang a shot

        private bool StreamingBusy() => _host.Subsystems.WorldBuilder is ZomberaSceneBuilder b && b.StreamingBusy;

        private bool GpuStable() {
            if (_phaseFrame < StableWindow) return false;
            double min = double.MaxValue, max = 0.0;
            foreach (var v in _settleGpu) {
                if (v <= 0.0) return false;
                if (v < min) min = v;
                if (v > max) max = v;
            }
            return max - min <= StableSpread * min;
        }

        private void WarnBackgroundGpuApps() {
            string[] names = { "stremio-shell", "obs64", "obs32" };
            _bgApps = "";
            foreach (var n in names)
                if (System.Diagnostics.Process.GetProcessesByName(n).Length > 0)
                    _bgApps = _bgApps.Length == 0 ? n : _bgApps + ", " + n;
            if (_bgApps.Length > 0)
                GD.Print($"[QA] WARNING: background GPU apps may corrupt frame timing: {_bgApps}");
        }

        private enum Phase { Setup, Settle, Measure, Done }

        public readonly record struct ShotStats(
            string Name, string File, int Frames, double AvgFps, double AvgFrameMs, double P99FrameMs,
            double OnePctLowFps, double MaxFrameMs, double P95SimStepMs, int DrawCalls, float VramMb,
            int Buildings, int Zombies, double GpuP99Ms, double VfxSpikeMs);

        private ZomberaMain _host;
        private GodotQaShot[] _shots;
        private ShotStats[] _stats;
        private double[] _frameMs;
        private double[] _simMs;
        private double[] _scratch;
        private string _outDir;
        private int _measureFrames;
        private int _shotIndex;
        private int _phaseFrame;
        private int _sampleCount;
        private Phase _phase;
        private DateTime _startedUtc;

        public bool IsActive { get; private set; }

        public void Initialize(ZomberaMain host, GodotRuntimeOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.ShotsDir) && options.BenchmarkFrames <= 0) return;
            _host = host;
            // Force true borderless 2560x1440 so the capture viewport isn't shrunk by window decorations (gate-3-r2 captured 2560x1061).
            DisplayServer.WindowSetFlag(DisplayServer.WindowFlags.Borderless, true);
            DisplayServer.WindowSetPosition(Vector2I.Zero);
            DisplayServer.WindowSetSize(new Vector2I(2560, 1440));
            _outDir = string.IsNullOrWhiteSpace(options.ShotsDir)
                ? ProjectSettings.GlobalizePath("user://qa")
                : options.ShotsDir;
            Directory.CreateDirectory(_outDir);
            _measureFrames = options.BenchmarkFrames > 0 ? options.BenchmarkFrames : DefaultMeasureFrames;
            _shots = GodotQaShotPlan.Build(host);
            _stats = new ShotStats[_shots.Length];
            _frameMs = new double[_shots.Length * _measureFrames];
            _simMs = new double[_frameMs.Length];
            _scratch = new double[_frameMs.Length];
            EnableGpuTiming();
            _startedUtc = DateTime.UtcNow;
            host.SetHudVisible(false);
            WarnBackgroundGpuApps();
            IsActive = true;
            GD.Print($"[QA] {_shots.Length} shots x {_measureFrames} frames -> {_outDir}");
        }

        public void OnFrame(double delta, in GodotPerfSnapshot snapshot)
        {
            switch (_phase)
            {
                case Phase.Setup:
                    ApplyShot(_shots[_shotIndex]);
                    BeginPhase(Phase.Settle);
                    break;
                case Phase.Settle:
                    _settleGpu[_phaseFrame % StableWindow] = GpuFrameMs();
                    _phaseFrame++;
                    if (_phaseFrame >= MaxSettleFrames || (_phaseFrame >= SettleFrames && !StreamingBusy() && GpuStable()))
                        BeginPhase(Phase.Measure);
                    break;
                case Phase.Measure:
                    Record(delta, snapshot);
                    break;
            }

            // Non-cutaway shots: re-assert the full roof every frame so the interior dresser's proximity
            // auto-cutaway can't strip it mid-capture (fixes 02 "furnished rooms open to the sky").
            if ((_phase == Phase.Settle || _phase == Phase.Measure)
                && _shotIndex < _shots.Length && _shots[_shotIndex].CutawayBuilding < 0)
                _host.Subsystems.WorldBuilder.SetBuildingRoofCutaway(-1, int.MaxValue);
        }

        private void BeginPhase(Phase phase)
        {
            _phase = phase;
            _phaseFrame = 0;
        }

        private void ApplyShot(in GodotQaShot shot)
        {
            _host.SetCameraControl(shot.X, shot.Z, shot.YawDeg, shot.PitchDeg, shot.Distance);
            _host.SetAtmosphereControl(shot.Hour, shot.Weather, null);
            _host.SetHordeCount(shot.Horde);
            _host.SetScenario(shot.Scenario);
            if (shot.CutawayBuilding >= 0)
                _host.Subsystems.WorldBuilder.SetBuildingRoofCutaway(shot.CutawayBuilding, 0);
            else // every non-cutaway shot: clear any roof cut a prior shot left open (fixes 08 exposed storefront)
                _host.Subsystems.WorldBuilder.SetBuildingRoofCutaway(-1, int.MaxValue);
        }

        private void Record(double delta, in GodotPerfSnapshot snapshot)
        {
            _frameMs[_sampleCount] = delta * 1000.0;
            _gpuMs[_sampleCount] = GpuFrameMs();
            DriveVfx(_shots[_shotIndex]);
            _simMs[_sampleCount] = snapshot.SimStepMs;
            _sampleCount++;
            if (++_phaseFrame < _measureFrames) return;
            FinishShot(snapshot);
        }

        private void FinishShot(in GodotPerfSnapshot snapshot)
        {
            var shot = _shots[_shotIndex];
            var file = shot.Name + ".png";
            var captured = _host.CaptureViewportPng(Path.Combine(_outDir, file));
            if (shot.CutawayBuilding >= 0)
                _host.Subsystems.WorldBuilder.SetBuildingRoofCutaway(shot.CutawayBuilding, int.MaxValue);
            var start = _sampleCount - _measureFrames;
            _stats[_shotIndex] = Summarize(shot.Name, captured ? file : "", start, _measureFrames, snapshot)
                with { VfxSpikeMs = VfxSpikeMs(shot, start, _measureFrames) };
            GD.Print($"[QA_SHOT] {shot.Name} avgFps={_stats[_shotIndex].AvgFps:F1} p99Ms={_stats[_shotIndex].P99FrameMs:F2} " +
                     $"gpuP99Ms={_stats[_shotIndex].GpuP99Ms:F2} vfxSpikeMs={_stats[_shotIndex].VfxSpikeMs:F2}");
            if (++_shotIndex < _shots.Length)
            {
                BeginPhase(Phase.Setup);
                return;
            }
            _phase = Phase.Done;
            WriteTelemetry();
            _host.GetTree().Quit();
        }

        private ShotStats Summarize(string name, string file, int start, int count, in GodotPerfSnapshot s)
        {
            var sum = 0.0;
            var max = 0.0;
            for (var i = start; i < start + count; i++)
            {
                sum += _frameMs[i];
                max = Math.Max(max, _frameMs[i]);
            }
            var p99 = Percentile(_frameMs, start, count, 0.99);
            var p95Sim = Percentile(_simMs, start, count, 0.95);
            var avgMs = sum / Math.Max(1, count);
            return new ShotStats(name, file, count, 1000.0 / avgMs, avgMs, p99, 1000.0 / p99, max, p95Sim,
                s.DrawCalls, s.VramMb, s.Buildings, s.Zombies, Percentile(_gpuMs, start, count, 0.99), 0.0);
        }

        // Sorts a copy in the preallocated scratch buffer; runs once per shot, not per frame.
        private double Percentile(double[] src, int start, int count, double q)
        {
            if (count <= 0) return 0.0;
            Array.Copy(src, start, _scratch, 0, count);
            Array.Sort(_scratch, 0, count);
            var idx = (int)Math.Min(count - 1, Math.Ceiling(q * count) - 1);
            return _scratch[Math.Max(0, idx)];
        }

        private void WriteTelemetry()
        {
            Array.Sort(_stats, (a, b) => string.CompareOrdinal(a.Name, b.Name)); // restore 01..08 order after capturing 03 first
            var all = Summarize("all", "", 0, _sampleCount, default);
            var size = _host.GetViewport().GetVisibleRect().Size;
            var maxVram = 0f;
            var maxDraws = 0;
            var maxSpike = 0.0;
            foreach (var st in _stats)
            {
                maxVram = Math.Max(maxVram, st.VramMb);
                maxDraws = Math.Max(maxDraws, st.DrawCalls);
                maxSpike = Math.Max(maxSpike, st.VfxSpikeMs);
            }
            var doc = new
            {
                schema = "zombera-godot-qa-telemetry/1",
                startedUtc = _startedUtc.ToString("o"),
                backgroundGpuApps = _bgApps,
                finishedUtc = DateTime.UtcNow.ToString("o"),
                adapter = RenderingServer.GetVideoAdapterName(),
                driver = RenderingServer.GetCurrentRenderingDriverName(),
                resolution = $"{(int)size.X}x{(int)size.Y}",
                seed = _host.AssetPaths?.SeedLabel ?? "",
                framesPerShot = _measureFrames,
                avgFps = all.AvgFps,
                avgFrameMs = all.AvgFrameMs,
                p99FrameMs = all.P99FrameMs,
                onePctLowFps = all.OnePctLowFps,
                maxFrameMs = all.MaxFrameMs,
                p95SimStepMs = all.P95SimStepMs,
                gpuP99Ms = all.GpuP99Ms,
                vfxSpikeMs = maxSpike,
                drawCalls = maxDraws,
                vramMb = maxVram,
                shots = _stats,
            };
            var opts = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
            var path = Path.Combine(_outDir, "telemetry.json");
            File.WriteAllText(path, JsonSerializer.Serialize(doc, opts));
            GD.Print($"[QA_OK] {path} avgFps={all.AvgFps:F1} onePctLow={all.OnePctLowFps:F1} p95Sim={all.P95SimStepMs:F2}");
        }
    }
}
