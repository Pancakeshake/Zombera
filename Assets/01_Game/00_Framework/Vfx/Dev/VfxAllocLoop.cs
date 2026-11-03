#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Diagnostics;
using UnityEngine;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>Result of one synchronous allocation-loop run. JSON-serialisable for the slot probe.</summary>
    [Serializable]
    public sealed class VfxAllocLoopReport
    {
        public bool ok;
        public bool pass;
        public string error;
        public int warmFrames;
        public int frames;
        public int controlBytesPerFrame;
        public int gcCountDelta;
        public long totalMemoryDelta;
        public long monoUsedDelta;
        public bool detected;
        public int poolGrowths;
        public float elapsedMs;
        public int impactsPlayed;
        public int impactsRejected;
        public string completedUtc;
    }

    /// <summary>
    ///     Runs the stress-frame workload plus the director's per-frame bodies inside one synchronous call, so no
    ///     game frame can add allocation noise. Editor/development builds only.
    /// </summary>
    public static class VfxAllocLoop
    {
        private const int HandleCount = 8;
        private const int FootstepsPerFrame = 8;
        private const float FrameSeconds = 1f / 60f;
        private static readonly SurfaceKind[] Surfaces =
        {
            SurfaceKind.Concrete, SurfaceKind.Brick, SurfaceKind.Plaster, SurfaceKind.Metal,
            SurfaceKind.Wood, SurfaceKind.Dirt, SurfaceKind.Grass, SurfaceKind.Sand,
            SurfaceKind.Water, SurfaceKind.Glass, SurfaceKind.Flesh, SurfaceKind.Zombie,
            SurfaceKind.Mud, SurfaceKind.Snow
        };

        // Held so the negative control's per-frame garbage is observable and not optimised away.
        private static byte[] _controlScratch;

        // Keeps the simulated clock monotonic across control/quiet runs; a backwards jump would stall the 4 Hz tick.
        private static float _simulatedNow;

        public static VfxAllocLoopReport Run(int warmFrames, int frames, int controlBytesPerFrame)
        {
            if (warmFrames < 0) warmFrames = 0;
            if (frames < 0) frames = 0;
            if (controlBytesPerFrame < 0) controlBytesPerFrame = 0;

            var report = new VfxAllocLoopReport
            {
                warmFrames = warmFrames,
                frames = frames,
                controlBytesPerFrame = controlBytesPerFrame
            };
            var state = new LoopState { Now = Mathf.Max(_simulatedNow, Time.time) };
            var watch = Stopwatch.StartNew();
            try
            {
                if (!Acquire(state))
                {
                    report.error = "VfxDirector is not available";
                    return report;
                }

                for (var i = 0; i < warmFrames; i++) StepFrame(state);
                state.ResetCounts();
                Measure(state, frames, controlBytesPerFrame, report);
                report.ok = true;
            }
            catch (Exception exception)
            {
                report.error = exception.GetType().Name + ": " + exception.Message;
            }
            finally
            {
                watch.Stop();
                report.elapsedMs = (float)watch.Elapsed.TotalMilliseconds;
                report.impactsPlayed = state.Played;
                report.impactsRejected = state.Rejected;
                report.completedUtc = DateTime.UtcNow.ToString("o");
                _simulatedNow = state.Now;
                Release(state);
            }

            report.pass = report.ok &&
                          (controlBytesPerFrame > 0
                              ? report.detected
                              : !report.detected && report.poolGrowths == 0);
            return report;
        }

        private static void Measure(
            LoopState state,
            int frames,
            int controlBytesPerFrame,
            VfxAllocLoopReport report)
        {
            VfxAllocSnapshot.Settle();
            var before = VfxAllocSnapshot.Take(true);
            var growthBefore = VfxDirector.DevPoolGrowths;

            for (var i = 0; i < frames; i++)
            {
                if (controlBytesPerFrame > 0) _controlScratch = new byte[controlBytesPerFrame];
                StepFrame(state);
            }

            var after = VfxAllocSnapshot.Take(true);
            report.gcCountDelta = after.collections - before.collections;
            report.totalMemoryDelta = after.totalMemory - before.totalMemory;
            report.monoUsedDelta = after.monoUsed - before.monoUsed;
            report.poolGrowths = VfxDirector.DevPoolGrowths - growthBefore;
            report.detected = VfxAllocSnapshot.Detected(before, after);
        }

        private static bool Acquire(LoopState state)
        {
            if (!VfxDirector.TryGetDiagnostics(out _)) return false;

            state.Keys[0] = VfxService.Key("impact.bullet.concrete");
            state.Keys[1] = VfxService.Key("impact.bullet.metal");
            state.Listener = VfxService.FootstepListener;
            var camera = Camera.main;
            if (camera != null)
            {
                var cameraTransform = camera.transform;
                state.Origin = cameraTransform.position;
                state.Forward = cameraTransform.forward;
                state.Right = cameraTransform.right;
            }
            else
            {
                state.Origin = Vector3.zero;
                state.Forward = Vector3.forward;
                state.Right = Vector3.right;
            }

            for (var i = 0; i < HandleCount; i++)
            {
                state.Handles[i] = VfxService.Acquire(
                    state.Keys[i & 1],
                    HandlePathPosition(state.Origin, state.Forward, state.Right, 0f, i),
                    Quaternion.identity,
                    VfxPriority.PlayerBase);
            }

            for (var i = 0; i < HandleCount; i++)
            {
                if (state.Handles[i].IsValid) VfxService.RequestLight(state.Handles[i], VfxPriority.PlayerBase);
            }

            return true;
        }

        private static void Release(LoopState state)
        {
            for (var i = 0; i < HandleCount; i++)
            {
                if (state.Handles[i].IsValid) VfxService.Release(state.Handles[i], 0f);
            }
        }

        private static void StepFrame(LoopState state)
        {
            RunWork(state);
            VfxDirector.DevStep(state.Now);
            state.Now += FrameSeconds;
            state.FrameIndex++;
        }

        private static void RunWork(LoopState state)
        {
            var calls = 4 + (state.FrameIndex < 20 ? 1 : 0);
            for (var call = 0; call < calls; call++)
            {
                var surface = Surfaces[state.CallIndex % Surfaces.Length];
                var distance = 5f + (state.CallIndex % 8) * 5f;
                var lateral = ((state.CallIndex % 5) - 2) * 0.35f;
                var point = state.Origin + state.Forward * distance + state.Right * lateral;
                var impact = new VfxImpact(
                    point,
                    -state.Forward,
                    null,
                    surface,
                    ImpactClass.Bullet,
                    1f,
                    VfxPriority.ActiveCombat);
                if (VfxService.PlayImpact(in impact)) state.Played++;
                else state.Rejected++;
                VfxService.PlayOneShot(
                    state.Keys[state.CallIndex & 1],
                    point,
                    Quaternion.identity,
                    VfxPriority.ActiveCombat,
                    1f);
                state.CallIndex++;
            }

            var listener = state.Listener;
            if (listener != null)
            {
                for (var i = 0; i < FootstepsPerFrame; i++)
                {
                    var lateral = ((i & 3) - 1.5f) * 0.25f;
                    var point = state.Origin + state.Forward * (4f + (i >> 2) * 0.4f) + state.Right * lateral;
                    listener.OnFootstep(point, null, false);
                }
            }

            var path01 = Mathf.PingPong(state.FrameIndex / 60f, 1f);
            for (var i = 0; i < HandleCount; i++)
            {
                var position = HandlePathPosition(state.Origin, state.Forward, state.Right, path01, i);
                VfxService.Move(state.Handles[i], position, Quaternion.identity);
            }
        }

        private static Vector3 HandlePathPosition(
            Vector3 origin,
            Vector3 forward,
            Vector3 right,
            float path01,
            int index)
        {
            var lateral = (index - 3.5f) * 0.7f;
            var distance = 5f + path01 * 195f;
            return origin + forward * distance + right * lateral + Vector3.up * 0.05f;
        }

        private sealed class LoopState
        {
            public readonly VfxHandle[] Handles = new VfxHandle[HandleCount];
            public readonly VfxKey[] Keys = new VfxKey[2];
            public IFootstepListener Listener;
            public Vector3 Origin;
            public Vector3 Forward;
            public Vector3 Right;
            public float Now;
            public int FrameIndex;
            public int CallIndex;
            public int Played;
            public int Rejected;

            public void ResetCounts()
            {
                Played = 0;
                Rejected = 0;
            }
        }
    }
}
#endif
