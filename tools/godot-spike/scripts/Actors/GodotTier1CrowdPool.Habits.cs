// GodotTier1CrowdPool.Habits.cs — Zero-GC realistic movement habits partial for batched Tier-1
// MultiMesh crowds: immediate sustained Stage III boulevard forward travel (0s frozen startup,
// 1.3-2.2 m/s varied speeds, >= 0.95m separation, desynced sinusoidal lurch & shoulder/head sway),
// smooth yaw-slew inertia, civilian speed variance, and idle watch-sector micro-stance.

using System;
using Zombera.GodotSpike.Crowd;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotTier1CrowdPool
    {
        private const int HabitCacheSize = 1024, HabitCacheMask = HabitCacheSize - 1;
        private const float Stage3MinSepM = 1.08f, Stage3MaxDriftFromAnchorSq = 20f * 20f;

        private struct Tier1HabitState
        {
            public int Key;
            public float YawRad, PosX, PosZ, BaseX, BaseZ, ForwardSpeedMps, LastTimeSec;
            public bool Valid;
        }

        private readonly Tier1HabitState[] _habitCache = new Tier1HabitState[HabitCacheSize];
        private readonly float[] _frameZomX = new float[MaxTier1Zombies];
        private readonly float[] _frameZomZ = new float[MaxTier1Zombies];
        private int _frameZomCount;
        private float _habitFrameTime = -1f, _habitStepDt = 0.033f;

        private void ApplyTier1HabitAdjustments(
            GodotWalkableSurfaceSampler surface,
            ref float x, ref float z, ref float yaw, ref float speed,
            int id, float bottomY, float timeSec)
        {
            UpdateHabitFrameClock(timeSec);
            surface?.ResolveParkedVehiclePushout(ref x, ref z);

            var isStage3Extra = id >= 10000;
            var isSimZombie = !isStage3Extra && MathF.Abs(bottomY - _humanBottomY) > 1e-4f;

            if (isStage3Extra)
            {
                StepStage3SustainedZombie(surface, id, timeSec, ref x, ref z, ref yaw, ref speed);
                return;
            }
            if (isSimZombie)
            {
                StepSimZombieHabits(id, timeSec, ref x, ref z, ref yaw, ref speed);
                return;
            }
            StepHumanHabits(id, timeSec, ref x, ref z, ref yaw, ref speed);
        }

        private void UpdateHabitFrameClock(float timeSec)
        {
            if (timeSec < _habitFrameTime - 0.1f)
            {
                _habitFrameTime = timeSec; _habitStepDt = 0.033f; _frameZomCount = 0;
                return;
            }
            if (timeSec > _habitFrameTime + 1e-4f)
            {
                _habitStepDt = _habitFrameTime >= 0f ? Math.Clamp(timeSec - _habitFrameTime, 0.016f, 0.10f) : 0.033f;
                _habitFrameTime = timeSec;
                _frameZomCount = 0;
            }
        }

        private void StepStage3SustainedZombie(
            GodotWalkableSurfaceSampler surface, int id, float timeSec,
            ref float x, ref float z, ref float yaw, ref float speed)
        {
            var g = GodotRealisticMovementHabits.BuildZombieGait(id);
            var key = id ^ 0x40000000;
            ref var e = ref _habitCache[AcquireHabitSlot(key, timeSec)];

            float bdX = x - e.BaseX, bdZ = z - e.BaseZ;
            var needInit = !e.Valid || e.Key != key || timeSec < e.LastTimeSec - 0.1f
                || (timeSec - e.LastTimeSec) > 1.25f || (bdX * bdX + bdZ * bdZ) > 16f * 16f;

            if (needInit)
            {
                e.Valid = true; e.Key = key;
                e.PosX = x; e.PosZ = z; e.BaseX = x; e.BaseZ = z;
                e.ForwardSpeedMps = GodotRealisticMovementHabits.ComputeImmediateHordeSpeed(id); // 1.30..2.20 m/s
                e.YawRad = GodotRealisticMovementHabits.WrapAnglePi(yaw + g.FlankBias * 0.22f);
                // Immediate 0s-startup shambling stride so no Stage III silhouette freezes on spawn frames!
                var initDt = MathF.Max(_habitStepDt, 0.033f);
                e.PosX += MathF.Sin(e.YawRad) * e.ForwardSpeedMps * initDt;
                e.PosZ += MathF.Cos(e.YawRad) * e.ForwardSpeedMps * initDt;
                e.LastTimeSec = timeSec;
            }

            GodotRealisticMovementHabits.ComputeShamblingLurch(
                g.GaitFreq, g.PhaseOffset, g.LurchAmp, g.LimpBias, timeSec,
                1.05f, UndeadHabitState.CascadingAggro, out var weave, out var spdMod, out _, out _);
            var stepSpeed = Math.Clamp(e.ForwardSpeedMps * (0.94f + spdMod * 0.08f), 1.30f, 2.35f);

            if (!needInit && timeSec > e.LastTimeSec + 1e-4f)
            {
                var dt = Math.Clamp(timeSec - e.LastTimeSec, 0.016f, 0.10f);
                float offX = e.PosX - e.BaseX, offZ = e.PosZ - e.BaseZ;
                var desiredYaw = (offX * offX + offZ * offZ) > Stage3MaxDriftFromAnchorSq
                    ? MathF.Atan2(-offX, -offZ) + g.FlankBias * 0.35f
                    : yaw + g.FlankBias * 0.22f;
                e.YawRad = GodotRealisticMovementHabits.StepSmoothYaw(e.YawRad, desiredYaw, g.YawSlewRadPerSec, dt);
                e.PosX += MathF.Sin(e.YawRad) * stepSpeed * dt;
                e.PosZ += MathF.Cos(e.YawRad) * stepSpeed * dt;
                e.LastTimeSec = timeSec;
            }

            TryPushOutsideBuildings(_nearbyBuildings, ref e.PosX, ref e.PosZ, 1.85f, id, 0.8f);
            surface?.ResolveParkedVehiclePushout(ref e.PosX, ref e.PosZ);
            float s = MathF.Sin(e.YawRad), c = MathF.Cos(e.YawRad);
            EnforceFrameZombieSeparation(ref e.PosX, ref e.PosZ, s, c, g.FlankBias >= 0f ? 1f : -1f, id);

            var lat = weave * 0.24f;
            x = e.PosX + c * lat;
            z = e.PosZ - s * lat;
            speed = stepSpeed;
            yaw = GodotRealisticMovementHabits.WrapAnglePi(
                e.YawRad + GodotRealisticMovementHabits.ComputeShoulderHeadSway(g.GaitFreq, g.PhaseOffset, timeSec));
        }

        private void StepSimZombieHabits(int id, float timeSec, ref float x, ref float z, ref float yaw, ref float speed)
        {
            var g = GodotRealisticMovementHabits.BuildZombieGait(id);
            EnforceFrameZombieSeparation(ref x, ref z, MathF.Sin(yaw), MathF.Cos(yaw), g.FlankBias >= 0f ? 1f : -1f, id);
            var targetYaw = yaw;
            if (speed <= 0.22f)
            {
                GodotRealisticMovementHabits.ComputeIdleWatchMicroStance(id, timeSec, 0f, out var watchOff, out _, out var shiftX, out _);
                targetYaw = GodotRealisticMovementHabits.WrapAnglePi(targetYaw + watchOff * 0.55f);
                x += MathF.Cos(targetYaw) * shiftX * 0.6f; z -= MathF.Sin(targetYaw) * shiftX * 0.6f;
            }
            else
            {
                var st = speed > 2.5f ? UndeadHabitState.LungePursuit : UndeadHabitState.CascadingAggro;
                GodotRealisticMovementHabits.ComputeShamblingLurch(g.GaitFreq, g.PhaseOffset, g.LurchAmp, g.LimpBias, timeSec, Math.Clamp(speed * 0.48f, 0.3f, 1.3f), st, out var weave, out var spdMod, out _, out _);
                speed = MathF.Max(1.30f, speed * g.SpeedScale * spdMod);
                x += MathF.Cos(targetYaw) * weave * 0.36f; z -= MathF.Sin(targetYaw) * weave * 0.36f;
                targetYaw = GodotRealisticMovementHabits.WrapAnglePi(targetYaw + GodotRealisticMovementHabits.ComputeShoulderHeadSway(g.GaitFreq, g.PhaseOffset, timeSec));
            }
            yaw = SmoothTier1Yaw(id, true, targetYaw, g.YawSlewRadPerSec, timeSec);
        }

        private void StepHumanHabits(int id, float timeSec, ref float x, ref float z, ref float yaw, ref float speed)
        {
            var speedVar = 0.82f + GodotRealisticMovementHabits.Hash01(id * 37 + 11) * 0.36f;
            var targetYaw = yaw;
            if (speed > 0.20f) speed = MathF.Max(0.30f, speed * speedVar);
            else
            {
                GodotRealisticMovementHabits.ComputeIdleWatchMicroStance(id, timeSec, 0f, out var watchOff, out _, out var shiftX, out _);
                targetYaw = GodotRealisticMovementHabits.WrapAnglePi(targetYaw + watchOff * 0.45f);
                x += MathF.Cos(targetYaw) * shiftX * 0.55f; z -= MathF.Sin(targetYaw) * shiftX * 0.55f;
            }
            yaw = SmoothTier1Yaw(id, false, targetYaw, speed > 2.8f ? 7.5f : 3.4f, timeSec);
        }

        private void EnforceFrameZombieSeparation(ref float x, ref float z, float fwdX, float fwdZ, float flankSign, int id)
        {
            var minSq = Stage3MinSepM * Stage3MinSepM;
            for (var i = 0; i < _frameZomCount; i++)
            {
                float dx = x - _frameZomX[i], dz = z - _frameZomZ[i], dSq = dx * dx + dz * dz;
                if (dSq >= minSq) continue;
                float nx, nz, dist;
                if (dSq > 1e-4f) { dist = MathF.Sqrt(dSq); nx = dx / dist; nz = dz / dist; }
                else { dist = 0f; var a = GodotRealisticMovementHabits.Hash01(id * 31 + i * 17) * MathF.Tau; nx = MathF.Cos(a); nz = MathF.Sin(a); }
                var push = (Stage3MinSepM - dist) + 0.04f;
                var dot = nx * fwdX + nz * fwdZ;
                if (dot < -0.35f)
                {
                    // Fan laterally around slower zombie ahead instead of stalling backward!
                    var tx = -fwdZ * flankSign; var tz = fwdX * flankSign;
                    x += (nx * 0.35f + tx * 0.94f) * push; z += (nz * 0.35f + tz * 0.94f) * push;
                }
                else { x += nx * push; z += nz * push; }
            }
            if (_frameZomCount < _frameZomX.Length) { _frameZomX[_frameZomCount] = x; _frameZomZ[_frameZomCount] = z; _frameZomCount++; }
        }

        private int AcquireHabitSlot(int key, float timeSec)
        {
            var baseSlot = (int)(GodotRealisticMovementHabits.HashU(key) & HabitCacheMask);
            var fallback = baseSlot;
            for (var p = 0; p < 16; p++)
            {
                var idx = (baseSlot + p) & HabitCacheMask;
                ref var slot = ref _habitCache[idx];
                if (slot.Valid && slot.Key == key) return idx;
                if (!slot.Valid || (timeSec - slot.LastTimeSec) > 2.0f) return idx;
            }
            return fallback;
        }

        private float SmoothTier1Yaw(int id, bool isZombie, float targetYaw, float maxSlewRadPerSec, float timeSec)
        {
            var key = isZombie ? (id ^ 0x40000000) : id;
            ref var entry = ref _habitCache[AcquireHabitSlot(key, timeSec)];
            if (!entry.Valid || entry.Key != key || (timeSec - entry.LastTimeSec) > 1.5f)
            {
                entry.Valid = true; entry.Key = key; entry.YawRad = targetYaw; entry.LastTimeSec = timeSec;
                return targetYaw;
            }
            entry.YawRad = GodotRealisticMovementHabits.StepSmoothYaw(entry.YawRad, targetYaw, maxSlewRadPerSec, _habitStepDt);
            entry.LastTimeSec = timeSec;
            return entry.YawRad;
        }

        internal static bool VerifyTier1Stage3Travel()
        {
            var pool = new GodotTier1CrowdPool();
            const int n = 24;
            Span<float> baseX = stackalloc float[n], baseZ = stackalloc float[n];
            Span<float> prevX = stackalloc float[n], prevZ = stackalloc float[n];
            Span<float> curX = stackalloc float[n], curZ = stackalloc float[n];
            float minSpd = float.MaxValue, maxSpd = 0f;

            for (var i = 0; i < n; i++)
            {
                baseX[i] = (i % 6) * 1.45f - 3.6f; baseZ[i] = (i / 6) * 1.65f - 2.5f;
                float x = baseX[i], z = baseZ[i], y = 0.1f, s = 1.6f;
                pool.ApplyTier1HabitAdjustments(null, ref x, ref z, ref y, ref s, 10000 + i, -0.85f, 0.0f);
                prevX[i] = x; prevZ[i] = z;
                if (s < minSpd) minSpd = s; if (s > maxSpd) maxSpd = s;
            }

            var allWindowsOk = true;
            for (var win = 1; win <= 3; win++)
            {
                for (var step = 1; step <= 6; step++)
                {
                    var t = (win - 1) * 0.30f + step * 0.05f;
                    for (var i = 0; i < n; i++)
                    {
                        float x = baseX[i], z = baseZ[i], y = 0.1f, s = 1.6f;
                        pool.ApplyTier1HabitAdjustments(null, ref x, ref z, ref y, ref s, 10000 + i, -0.85f, t);
                        curX[i] = x; curZ[i] = z;
                    }
                }
                for (var i = 0; i < n; i++)
                {
                    float dx = curX[i] - prevX[i], dz = curZ[i] - prevZ[i];
                    if (dx * dx + dz * dz < 0.33f * 0.33f) allWindowsOk = false;
                    prevX[i] = curX[i]; prevZ[i] = curZ[i];
                }
            }

            var minSepSq = float.MaxValue;
            for (var i = 0; i < n; i++)
                for (var j = i + 1; j < n; j++)
                {
                    float dx = curX[i] - curX[j], dz = curZ[i] - curZ[j], d2 = dx * dx + dz * dz;
                    if (d2 < minSepSq) minSepSq = d2;
                }
            return allWindowsOk && MathF.Sqrt(minSepSq) >= 0.90f && (maxSpd - minSpd) >= 0.55f;
        }
    }
}
