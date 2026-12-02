// GodotTier1CrowdPool.Habits.cs — Lane L8 zero-GC realistic movement habits partial for
// batched Tier-1 MultiMesh crowds (smooth yaw-slew inertia, individualized zombie shambling
// gait/lurch weave, civilian speed variance, and subtle idle watch-sector micro-stance).

using System;
using Zombera.GodotSpike.Crowd;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTier1CrowdPool
    {
        private const int HabitCacheSize = 1024;
        private const int HabitCacheMask = HabitCacheSize - 1;

        private struct Tier1HabitState
        {
            public int Key;
            public float YawRad;
            public float LastTimeSec;
            public bool Valid;
        }

        private readonly Tier1HabitState[] _habitCache = new Tier1HabitState[HabitCacheSize];
        private float _habitFrameTime = -1f;
        private float _habitStepDt = 0.033f;

        private void ApplyTier1HabitAdjustments(
            GodotWalkableSurfaceSampler surface,
            ref float x, ref float z, ref float yaw, ref float speed,
            int id, float bottomY, float timeSec)
        {
            surface?.ResolveParkedVehiclePushout(ref x, ref z);

            if (timeSec > _habitFrameTime + 1e-4f)
            {
                _habitStepDt = _habitFrameTime >= 0f ? Math.Clamp(timeSec - _habitFrameTime, 0.008f, 0.10f) : 0.033f;
                _habitFrameTime = timeSec;
            }

            var isZombie = id >= 10000 || MathF.Abs(bottomY - _humanBottomY) > 1e-4f;
            var targetYaw = yaw;

            if (isZombie)
                ApplyTier1ZombieHabits(id, timeSec, ref x, ref z, ref speed, ref targetYaw);
            else
                ApplyTier1HumanHabits(id, timeSec, ref x, ref z, ref speed, ref targetYaw);

            var maxSlew = isZombie
                ? 2.8f + GodotRealisticMovementHabits.Hash01(id * 131 + 7) * 2.0f
                : (speed > 2.8f ? 7.5f : 3.4f);
            yaw = SmoothTier1Yaw(id, isZombie, targetYaw, maxSlew, timeSec);
        }

        private static void ApplyTier1ZombieHabits(
            int id, float timeSec, ref float x, ref float z, ref float speed, ref float targetYaw)
        {
            var g = GodotRealisticMovementHabits.BuildZombieGait(id);
            var moving = speed > 0.22f;
            if (!moving)
            {
                GodotRealisticMovementHabits.ComputeIdleWatchMicroStance(
                    id, timeSec, 0f, out var watchOff, out _, out var shiftX, out _);
                targetYaw = GodotRealisticMovementHabits.WrapAnglePi(targetYaw + watchOff * 0.55f);
                var cy = MathF.Cos(targetYaw); var sy = MathF.Sin(targetYaw);
                x += cy * shiftX * 0.6f; z -= sy * shiftX * 0.6f;
                return;
            }

            var state = speed > 2.65f ? UndeadHabitState.LungePursuit : UndeadHabitState.CascadingAggro;
            GodotRealisticMovementHabits.ComputeShamblingLurch(
                g.GaitFreq, g.PhaseOffset, g.LurchAmp, g.LimpBias, timeSec,
                Math.Clamp(speed * 0.45f, 0.2f, 1.3f), state,
                out var weave, out var spdMod, out _, out _);

            speed = MathF.Max(0.30f, speed * g.SpeedScale * spdMod);
            var c = MathF.Cos(targetYaw); var s = MathF.Sin(targetYaw);
            var latOffset = weave * 0.42f;
            x += c * latOffset;
            z -= s * latOffset;
        }

        private static void ApplyTier1HumanHabits(
            int id, float timeSec, ref float x, ref float z, ref float speed, ref float targetYaw)
        {
            var speedVar = 0.82f + GodotRealisticMovementHabits.Hash01(id * 37 + 11) * 0.36f;
            if (speed > 0.20f)
            {
                speed = MathF.Max(0.30f, speed * speedVar);
                return;
            }

            GodotRealisticMovementHabits.ComputeIdleWatchMicroStance(
                id, timeSec, 0f, out var watchOff, out _, out var shiftX, out _);
            targetYaw = GodotRealisticMovementHabits.WrapAnglePi(targetYaw + watchOff * 0.45f);
            var cy = MathF.Cos(targetYaw); var sy = MathF.Sin(targetYaw);
            x += cy * shiftX * 0.55f; z -= sy * shiftX * 0.55f;
        }

        private float SmoothTier1Yaw(int id, bool isZombie, float targetYaw, float maxSlewRadPerSec, float timeSec)
        {
            var key = isZombie ? (id ^ 0x40000000) : id;
            var slot = (int)(GodotRealisticMovementHabits.HashU(key) & HabitCacheMask);
            ref var entry = ref _habitCache[slot];

            if (!entry.Valid || entry.Key != key || (timeSec - entry.LastTimeSec) > 1.5f)
            {
                entry.Valid = true;
                entry.Key = key;
                entry.YawRad = targetYaw;
                entry.LastTimeSec = timeSec;
                return targetYaw;
            }

            var smoothed = GodotRealisticMovementHabits.StepSmoothYaw(entry.YawRad, targetYaw, maxSlewRadPerSec, _habitStepDt);
            entry.YawRad = smoothed;
            entry.LastTimeSec = timeSec;
            return smoothed;
        }
    }
}
