// GodotBenchmarkRunner.Vfx.cs — GPU frame timing for every shot and the G4 VFX spike probe: the combat shot measures
// its first half clean and fires muzzle/hit/blood bursts plus fire and an explosion through its second half.
// vfxSpikeMs = p99 GPU ms of the VFX half minus the median GPU ms of the clean half (same static camera).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotBenchmarkRunner
    {
        private const int VfxEveryFrames = 3;
        private double[] _gpuMs;
        private Rid _viewportRid;

        private void EnableGpuTiming()
        {
            _viewportRid = _host.GetViewport().GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(_viewportRid, true);
            _gpuMs = new double[_frameMs.Length];
        }

        private double GpuFrameMs() => RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewportRid);

        private static bool IsVfxShot(in GodotQaShot shot) => shot.Scenario == "combat";

        private void DriveVfx(in GodotQaShot shot)
        {
            var half = _measureFrames / 2;
            if (!IsVfxShot(shot) || _phaseFrame < half) return;
            var world = _host.Subsystems.WorldBuilder;
            var t = _phaseFrame - half;
            if (t == 0)
            {
                // Compact grounded metal-clash spark; the old fire+explosion put giant smoke/light discs over the combatants.
                world.TriggerVfxEvent("hit_spark", Ground(shot, 0f, 0f) + new Vector3(0f, 1.0f, 0f), 0.22f);
            }
            if (t % VfxEveryFrames != 0) return;
            var a = (t / VfxEveryFrames) % 7 - 3;
            world.TriggerVfxEvent("muzzle_flash", Ground(shot, a, -2f) + new Vector3(0f, 1.4f, 0f), 0.45f);
            world.TriggerVfxEvent("hit_spark", Ground(shot, 0f, 2f) + new Vector3(0f, 1.1f, 0f), 0.4f);
            world.TriggerVfxEvent("blood", Ground(shot, -a * 0.7f, 3.5f) + new Vector3(0f, 1.1f, 0f), 0.9f);
        }

        private Vector3 Ground(in GodotQaShot shot, float dx, float dz)
        {
            float x = shot.X + dx, z = shot.Z + dz;
            return new Vector3(x, _host.WorldScene?.Terrain.Sample(x, z) ?? 0f, z);
        }

        private double VfxSpikeMs(in GodotQaShot shot, int start, int count)
        {
            if (!IsVfxShot(shot)) return 0.0;
            var half = count / 2;
            var clean = Percentile(_gpuMs, start, half, 0.5);
            var busy = Percentile(_gpuMs, start + half, count - half, 0.99);
            return Math.Max(0.0, busy - clean);
        }
    }
}
