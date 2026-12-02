// GodotRealisticMovementHabits.cs — Lane L8 shared zero-GC deterministic locomotion, organic
// gait/lurch kinematics, yaw-slew inertia, wall tangential sliding, sidewalk/crosswalk affinity,
// time-of-day human routines, local obstacle avoidance, and headless verification self-test.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;
using Vector2 = Godot.Vector2;

namespace Zombera.GodotSpike.Crowd
{
    public enum UndeadHabitState : byte { Loiter = 0, InvestigateNoise = 1, CascadingAggro = 2, LungePursuit = 3 }
    public enum PedestrianHabitState : byte { WalkErrand = 0, PauseWindowShop = 1, CheckSurroundings = 2, SocialPairChat = 3, PersonalSpaceYield = 4, PanicFleeToCover = 5 }
    public enum TimeOfDayActivityBand : byte { Night = 0, MorningCommute = 1, MiddayBrowse = 2, EveningHomeward = 3 }

    public readonly record struct ZombieGaitProfile(
        float SpeedScale, float GaitFreq, float LurchAmp, float LimpBias,
        float PhaseOffset, float YawSlewRadPerSec, float FlankBias, float PersonalRadius);

    public readonly struct SidewalkSegment
    {
        public readonly float Ax, Az, Bx, Bz, DirX, DirZ, Length;
        public SidewalkSegment(float ax, float az, float bx, float bz)
        {
            Ax = ax; Az = az; Bx = bx; Bz = bz;
            var dx = bx - ax; var dz = bz - az;
            Length = MathF.Sqrt(dx * dx + dz * dz);
            if (Length > 1e-4f) { DirX = dx / Length; DirZ = dz / Length; } else { DirX = 1f; DirZ = 0f; }
        }
    }

    public readonly record struct MovementObstacleCircle(float X, float Z, float Radius);
    public struct EngagedZombieTrack { public int ZombieId; public float X, Z, Yaw, LastTime; public bool Active; }

    public readonly record struct MovementHabitsSelfTestResult(
        bool Ok, bool HordeSepOk, bool CascadeAggroOk, bool PedHabitsOk, bool SidewalkBiasOk, bool SmoothYawOk)
    {
        public string FormatSmokeLine() =>
            $"[MovementHabits] SelfTest={(Ok ? "PASS" : "FAIL")} HordeSepOk={HordeSepOk} CascadeAggroOk={CascadeAggroOk} " +
            $"PedHabitsOk={PedHabitsOk} SidewalkBiasOk={SidewalkBiasOk} SmoothYawOk={SmoothYawOk}";
    }

    public static class GodotRealisticMovementHabits
    {
        public const float MinZombiePersonalRadius = 0.95f, MaxZombiePersonalRadius = 1.22f;
        public const float MinCascadeDelaySec = 0.40f, MaxCascadeDelaySec = 1.80f;
        public const float LungeDistanceM = 4.50f, SidewalkCurbOffsetM = 1.35f;
        public const float MinStage3HordeSpeedMps = 1.30f, MaxStage3HordeSpeedMps = 2.20f;

        public static uint HashU(int seed) { unchecked { var u = (uint)seed * 0x9E3779B1u; u ^= u >> 16; u *= 0x85EBCA6Bu; u ^= u >> 13; return u; } }
        public static float Hash01(int seed) => (HashU(seed) & 0x00FFFFFFu) / 16777215f;
        public static float ComputeImmediateHordeSpeed(int seed) => MinStage3HordeSpeedMps + Hash01(seed * 59 + 13) * (MaxStage3HordeSpeedMps - MinStage3HordeSpeedMps);
        public static float ComputeShoulderHeadSway(float gaitFreq, float phaseOffset, float timeSec) =>
            MathF.Sin(timeSec * gaitFreq + phaseOffset) * 0.085f + MathF.Sin(timeSec * gaitFreq * 0.5f + phaseOffset * 1.3f) * 0.035f;

        public static ZombieGaitProfile BuildZombieGait(int seed) => new(
            0.72f + Hash01(seed * 17 + 3) * 0.60f, 2.30f + Hash01(seed * 31 + 11) * 2.30f,
            0.08f + Hash01(seed * 47 + 23) * 0.16f, (Hash01(seed * 71 + 41) - 0.5f) * 0.90f,
            Hash01(seed * 97 + 59) * MathF.Tau, 2.60f + Hash01(seed * 131 + 7) * 2.20f,
            (Hash01(seed * 163 + 19) - 0.5f) * 2.0f, MinZombiePersonalRadius + Hash01(seed * 199 + 29) * (MaxZombiePersonalRadius - MinZombiePersonalRadius));

        public static void ComputeShamblingLurch(
            float gaitFreq, float phaseOffset, float lurchAmp, float limpBias,
            float timeSec, float speedRatio, UndeadHabitState state,
            out float lateralWeave, out float speedMod, out float rollLean, out float pitchLean)
        {
            var t = timeSec * gaitFreq + phaseOffset;
            float primary = MathF.Sin(t), limp = MathF.Sin(t * 0.5f + limpBias * 1.4f), strideMask = Math.Clamp(speedRatio, 0f, 1.35f);
            lateralWeave = (primary * 0.72f + limp * 0.28f) * lurchAmp * strideMask;
            speedMod = Math.Clamp(1.0f + primary * limpBias * 0.16f + MathF.Cos(t * 2f) * 0.05f, 0.76f, 1.24f);
            rollLean = limpBias * 0.14f + primary * (0.06f + lurchAmp * 0.35f) * MathF.Max(0.25f, strideMask);
            pitchLean = state switch
            {
                UndeadHabitState.LungePursuit => 0.24f + MathF.Abs(primary) * 0.07f,
                UndeadHabitState.CascadingAggro => 0.11f + MathF.Abs(primary) * 0.05f,
                UndeadHabitState.InvestigateNoise => 0.06f + primary * 0.03f,
                _ => 0.02f + MathF.Sin(timeSec * 1.15f + phaseOffset) * 0.025f
            };
        }

        public static float WrapAnglePi(float angle) { var a = (angle + MathF.PI) % MathF.Tau; return (a < 0f ? a + MathF.Tau : a) - MathF.PI; }

        public static float StepSmoothYaw(float currentYaw, float targetYaw, float maxRadPerSec, float dt)
        {
            if (dt <= 0f || maxRadPerSec <= 0f) return currentYaw;
            var diff = WrapAnglePi(targetYaw - currentYaw);
            var maxStep = maxRadPerSec * dt;
            if (MathF.Abs(diff) <= maxStep) return targetYaw;
            var ease = Math.Clamp(MathF.Abs(diff) / 0.45f, 0.28f, 1.0f);
            return WrapAnglePi(currentYaw + MathF.Sign(diff) * MathF.Min(MathF.Abs(diff), maxStep * ease));
        }

        public static float ComputeTurnBankAngle(float yawRateRadPerSec, float speedMps, float maxBankRad = 0.16f) =>
            Math.Clamp(-yawRateRadPerSec * Math.Clamp(speedMps * 0.22f, 0f, 1.0f) * 0.08f, -maxBankRad, maxBankRad);

        public static void SpringDampPosition2D(
            ref float x, ref float z, ref float vx, ref float vz,
            float targetX, float targetZ, float stiffness, float damping, float maxSpeed, float dt)
        {
            if (dt <= 0f) return;
            vx += ((targetX - x) * stiffness - vx * damping) * dt;
            vz += ((targetZ - z) * stiffness - vz * damping) * dt;
            var spdSq = vx * vx + vz * vz;
            if (spdSq > maxSpeed * maxSpeed && spdSq > 1e-6f)
            {
                var scale = maxSpeed / MathF.Sqrt(spdSq);
                vx *= scale; vz *= scale;
            }
            x += vx * dt; z += vz * dt;
        }

        public static void ComputeWallRepulsionAndSlide(
            float desiredX, float desiredZ, float wallNormX, float wallNormZ, float pushWeight,
            out float outX, out float outZ)
        {
            var intoWall = desiredX * wallNormX + desiredZ * wallNormZ;
            if (intoWall < 0f)
            {
                var tx = desiredX - wallNormX * intoWall; var tz = desiredZ - wallNormZ * intoWall;
                if (tx * tx + tz * tz < 0.04f) { tx = -wallNormZ * 0.65f; tz = wallNormX * 0.65f; }
                outX = tx * 1.15f + wallNormX * (pushWeight * 0.85f);
                outZ = tz * 1.15f + wallNormZ * (pushWeight * 0.85f);
                return;
            }
            outX = desiredX + wallNormX * (pushWeight * 0.35f);
            outZ = desiredZ + wallNormZ * (pushWeight * 0.35f);
        }

        public static void BuildWallNormalField(byte[] blocked, float[] normX, float[] normZ, int gridDim, int[] dirDx, int[] dirDz)
        {
            Array.Clear(normX, 0, normX.Length); Array.Clear(normZ, 0, normZ.Length);
            for (var cz = 0; cz < gridDim; cz++)
                for (var cx = 0; cx < gridDim; cx++)
                {
                    var cell = cz * gridDim + cx; if (blocked[cell] != 0) continue;
                    float nx = 0f, nz = 0f;
                    for (var d = 0; d < 8; d++)
                    {
                        int tx = cx + dirDx[d], tz = cz + dirDz[d];
                        if ((uint)tx >= (uint)gridDim || (uint)tz >= (uint)gridDim || blocked[tz * gridDim + tx] == 0) continue;
                        var w = d < 4 ? 1.0f : 0.65f; nx -= dirDx[d] * w; nz -= dirDz[d] * w;
                    }
                    var len = MathF.Sqrt(nx * nx + nz * nz);
                    if (len > 0.01f) { normX[cell] = nx / len; normZ[cell] = nz / len; }
                }
        }

        public static void ComputeUndeadHabitGoal(
            UndeadHabitState state, float flowX, float flowZ, float px, float pz, float goalX, float goalZ,
            float gaitFreq, float gaitPhase, float lurchAmp, float limpBias, float flankBias, float aggroDelay, float tSec,
            out float fx, out float fz, out float spdFactor)
        {
            fx = flowX; fz = flowZ;
            if (state == UndeadHabitState.Loiter)
            {
                if (MathF.Sin(tSec * 0.45f + gaitPhase) < -0.25f) { fx = fz = 0f; spdFactor = 0.05f; return; }
                var driftAng = gaitPhase + tSec * 0.22f * (flankBias >= 0f ? 1f : -1f);
                fx = MathF.Sin(driftAng); fz = MathF.Cos(driftAng); spdFactor = 0.28f; return;
            }
            ComputeShamblingLurch(gaitFreq, gaitPhase, lurchAmp, limpBias, tSec, 1f, state, out var weave, out var speedMod, out _, out _);
            if (state == UndeadHabitState.InvestigateNoise)
            {
                fx -= fz * (weave * 0.45f); fz += fx * (weave * 0.45f);
                spdFactor = aggroDelay > 0f ? 0.14f : 0.62f * speedMod; return;
            }
            if (state == UndeadHabitState.LungePursuit)
            {
                float toX = goalX - px, toZ = goalZ - pz, dist = MathF.Sqrt(MathF.Max(0.04f, toX * toX + toZ * toZ));
                float nx = toX / dist, nz = toZ / dist, radial = dist < 1.35f ? -0.35f : Math.Clamp((dist - 1.35f) / 2.2f, 0.25f, 1.0f);
                var flank = flankBias * 0.58f;
                fx = nx * radial - nz * flank; fz = nz * radial + nx * flank; spdFactor = 1.24f * speedMod; return;
            }
            var ang = flankBias * 0.20f + weave * 0.85f;
            float ca = MathF.Cos(ang), sa = MathF.Sin(ang);
            float rx = fx * ca - fz * sa, rz = fx * sa + fz * ca;
            fx = rx; fz = rz; spdFactor = speedMod;
        }

        public static bool ComputeObstacleAvoidance2D(
            float px, float pz, float fwdX, float fwdZ,
            ReadOnlySpan<MovementObstacleCircle> obstacles, int count, float actorRadius,
            out float avoidX, out float avoidZ)
        {
            avoidX = 0f; avoidZ = 0f;
            var hitAny = false;
            var limit = Math.Min(count, obstacles.Length);
            for (var i = 0; i < limit; i++)
            {
                var ob = obstacles[i];
                var clearR = ob.Radius + actorRadius + 0.65f;
                var dx = px - ob.X; var dz = pz - ob.Z;
                var dSq = dx * dx + dz * dz;
                if (dSq >= clearR * clearR) continue;
                var dist = MathF.Sqrt(MathF.Max(1e-5f, dSq));
                float nx = dx / dist, nz = dz / dist;
                var pen = 1f - dist / clearR;
                var strength = (0.65f + pen * 2.10f) * pen;
                var side = (fwdX * (-nz) + fwdZ * nx) >= 0f ? 1f : -1f;
                avoidX += (nx * 0.62f + (-nz * side) * 0.78f) * strength;
                avoidZ += (nz * 0.62f + (nx * side) * 0.78f) * strength;
                hitAny = true;
            }
            return hitAny;
        }

        public static bool ResolveObstacleHardClearance2D(
            ref float x, ref float z, ReadOnlySpan<MovementObstacleCircle> obstacles, int count, float actorRadius)
        {
            var pushed = false;
            var limit = Math.Min(count, obstacles.Length);
            for (var i = 0; i < limit; i++)
            {
                var ob = obstacles[i];
                var minR = ob.Radius + actorRadius;
                float dx = x - ob.X, dz = z - ob.Z, dSq = dx * dx + dz * dz;
                if (dSq >= minR * minR) continue;
                var dist = MathF.Sqrt(MathF.Max(1e-5f, dSq));
                float nx = dSq > 1e-5f ? dx / dist : 1f, nz = dSq > 1e-5f ? dz / dist : 0f;
                x = ob.X + nx * (minR + 0.02f); z = ob.Z + nz * (minR + 0.02f);
                pushed = true;
            }
            return pushed;
        }

        public static bool StepEngagedZombieTowardPlayer(
            ref EngagedZombieTrack tr, int zombieId, float simX, float simZ, float simYaw,
            float playerX, float playerZ, float nowSec, float dt,
            out float outX, out float outZ, out float outYaw, out float outSpeed)
        {
            var stepDt = Math.Clamp(dt, 0.005f, 0.10f);
            var fresh = !tr.Active || tr.ZombieId != zombieId || (nowSec - tr.LastTime) > 1.5f;
            if (fresh)
            {
                tr.Active = true; tr.ZombieId = zombieId; tr.X = simX; tr.Z = simZ;
                tr.Yaw = MathF.Atan2(playerX - simX, playerZ - simZ);
            }
            tr.LastTime = nowSec;
            float toPx = playerX - tr.X, toPz = playerZ - tr.Z;
            var dist = MathF.Sqrt(toPx * toPx + toPz * toPz);
            var faceYaw = dist > 1e-4f ? MathF.Atan2(toPx, toPz) : tr.Yaw;
            tr.Yaw = StepSmoothYaw(tr.Yaw, faceYaw, 7.5f, stepDt);
            var combatSpd = 1.15f + Hash01(zombieId * 43 + 7) * 0.50f; // 1.15..1.65 m/s steady close-range shamble
            if (dist > 1.48f)
            {
                var step = MathF.Min(dist - 1.45f, combatSpd * stepDt);
                tr.X += (toPx / dist) * step; tr.Z += (toPz / dist) * step;
                outSpeed = step / stepDt;
            }
            else outSpeed = 0.25f;
            var sway = MathF.Sin(nowSec * 3.1f + zombieId) * 0.025f;
            outX = tr.X + MathF.Cos(tr.Yaw) * sway; outZ = tr.Z - MathF.Sin(tr.Yaw) * sway; outYaw = tr.Yaw;
            float errX = simX - outX, errZ = simZ - outZ;
            return (errX * errX + errZ * errZ) > 0.09f || MathF.Abs(WrapAnglePi(simYaw - outYaw)) > 0.45f;
        }

        public static void StepStage3HordeShamble(
            ref EngagedZombieTrack tr, int zombieId, float seedX, float seedZ, float seedYaw,
            float goalX, float goalZ, float timeSec, float dt,
            out float outX, out float outZ, out float outYaw, out float outSpeed)
        {
            var g = BuildZombieGait(zombieId);
            float bdX = seedX - tr.X, bdZ = seedZ - tr.Z;
            var fresh = !tr.Active || tr.ZombieId != zombieId || timeSec < tr.LastTime - 0.1f
                || (timeSec - tr.LastTime) > 1.25f || (bdX * bdX + bdZ * bdZ) > 22f * 22f;
            var stepDt = fresh ? Math.Clamp(dt > 0f ? dt : 0.033f, 0.016f, 0.06f)
                : (timeSec > tr.LastTime + 1e-4f ? Math.Clamp(dt > 0f ? dt : timeSec - tr.LastTime, 0.008f, 0.10f) : 0f);
            if (fresh)
            {
                tr.Active = true; tr.ZombieId = zombieId; tr.X = seedX; tr.Z = seedZ;
                float gx = goalX - seedX, gz = goalZ - seedZ;
                tr.Yaw = gx * gx + gz * gz > 1.0f ? WrapAnglePi(MathF.Atan2(gx, gz) + g.FlankBias * 0.18f) : seedYaw;
            }
            var baseSpd = 1.26f + Hash01(zombieId * 59 + 13) * 0.30f; // 1.26..1.56 m/s matching RefZombieWalkStrideMps=1.45
            var spd = Math.Clamp(baseSpd * (0.96f + 0.06f * MathF.Sin(timeSec * g.GaitFreq + g.PhaseOffset)), 1.22f, 1.58f);
            float toX = goalX - tr.X, toZ = goalZ - tr.Z, dSq = toX * toX + toZ * toZ;
            if (dSq <= 1.75f * 1.75f)
            {
                if (stepDt > 0f && dSq > 1e-4f) tr.Yaw = StepSmoothYaw(tr.Yaw, MathF.Atan2(toX, toZ), 6.0f, stepDt);
                spd = 0f;
            }
            else if (stepDt > 0f)
            {
                var yawWeave = MathF.Sin(timeSec * g.GaitFreq + g.PhaseOffset) * 0.055f;
                var desiredYaw = WrapAnglePi(MathF.Atan2(toX, toZ) + g.FlankBias * 0.16f + yawWeave);
                tr.Yaw = StepSmoothYaw(tr.Yaw, desiredYaw, g.YawSlewRadPerSec, stepDt);
                tr.X += MathF.Sin(tr.Yaw) * spd * stepDt; tr.Z += MathF.Cos(tr.Yaw) * spd * stepDt;
            }
            if (fresh || stepDt > 0f) tr.LastTime = timeSec;
            outX = tr.X; outZ = tr.Z; outYaw = tr.Yaw; outSpeed = spd;
        }

        public static void EvaluateTimeOfDayRoutine(
            float simHours, out TimeOfDayActivityBand band,
            out float speedMultiplier, out float pauseLikelihood, out float socialLikelihood)
        {
            var h = simHours % 24f; if (h < 0f) h += 24f;
            if (h >= 6f && h < 10f) { band = TimeOfDayActivityBand.MorningCommute; speedMultiplier = 1.12f; pauseLikelihood = 0.14f; socialLikelihood = 0.16f; return; }
            if (h >= 10f && h < 16.5f) { band = TimeOfDayActivityBand.MiddayBrowse; speedMultiplier = 0.98f; pauseLikelihood = 0.48f; socialLikelihood = 0.46f; return; }
            if (h >= 16.5f && h < 21f) { band = TimeOfDayActivityBand.EveningHomeward; speedMultiplier = 1.04f; pauseLikelihood = 0.28f; socialLikelihood = 0.26f; return; }
            band = TimeOfDayActivityBand.Night; speedMultiplier = 0.86f; pauseLikelihood = 0.22f; socialLikelihood = 0.08f;
        }

        public static int BuildSidewalkSegments(
            LoadedWorldSimScene scene, float centerX, float centerZ, float radiusM, SidewalkSegment[] dest, int maxSegments)
        {
            if (dest == null || maxSegments <= 0) return 0;
            var cap = Math.Min(dest.Length, maxSegments);
            var polys = scene?.QueryPolylinesNear(centerX, centerZ, radiusM);
            if (polys == null || polys.Count == 0) polys = scene?.Polylines;
            if (polys == null) return 0;

            var written = 0;
            for (var r = 0; r < polys.Count && written + 2 <= cap; r++)
            {
                var pl = polys[r];
                if (pl?.pointsXZ == null || pl.pointsXZ.Count < 2 || pl.isServiceLane) continue;
                var curb = Math.Clamp(pl.widthMeters * 0.5f, 2.5f, 7.5f) + SidewalkCurbOffsetM;
                for (var p = 0; p + 1 < pl.pointsXZ.Count && written + 2 <= cap; p++)
                {
                    var a = pl.pointsXZ[p]; var b = pl.pointsXZ[p + 1];
                    float dx = b.x - a.x, dz = b.y - a.y, len = MathF.Sqrt(dx * dx + dz * dz);
                    if (len < 3.0f) continue;
                    float rx = -dz / len * curb, rz = dx / len * curb;
                    dest[written++] = new SidewalkSegment(a.x + rx, a.y + rz, b.x + rx, b.y + rz);
                    dest[written++] = new SidewalkSegment(a.x - rx, a.y - rz, b.x - rx, b.y - rz);
                }
            }
            return written;
        }

        public static bool ComputeSidewalkAffinity(
            float x, float z, float moveDirX, float moveDirZ,
            ReadOnlySpan<SidewalkSegment> segments, int count,
            out float pullX, out float pullZ, out float alongX, out float alongZ, out float distToSidewalk)
        {
            pullX = 0f; pullZ = 0f; alongX = moveDirX; alongZ = moveDirZ; distToSidewalk = float.MaxValue;
            var limit = Math.Min(count, segments.Length);
            var bestDistSq = float.MaxValue; var bestIdx = -1;
            float bestCx = x, bestCz = z;
            for (var i = 0; i < limit; i++)
            {
                var s = segments[i];
                if (s.Length <= 1e-3f) continue;
                var t = Math.Clamp(((x - s.Ax) * s.DirX + (z - s.Az) * s.DirZ) / s.Length, 0f, 1f);
                float cx = s.Ax + s.DirX * (t * s.Length), cz = s.Az + s.DirZ * (t * s.Length);
                float dx = cx - x, dz = cz - z, d2 = dx * dx + dz * dz;
                if (d2 < bestDistSq) { bestDistSq = d2; bestIdx = i; bestCx = cx; bestCz = cz; }
            }
            if (bestIdx < 0 || bestDistSq > 18f * 18f) return false;
            distToSidewalk = MathF.Sqrt(bestDistSq);
            var seg = segments[bestIdx];
            var sign = (moveDirX * seg.DirX + moveDirZ * seg.DirZ) >= 0f ? 1f : -1f;
            alongX = seg.DirX * sign; alongZ = seg.DirZ * sign;
            if (distToSidewalk > 0.35f)
            {
                var w = Math.Clamp((distToSidewalk - 0.35f) / 4.5f, 0f, 1f) / distToSidewalk;
                pullX = (bestCx - x) * w; pullZ = (bestCz - z) * w;
            }
            return true;
        }

        public static void ComputeIdleWatchMicroStance(
            int actorSeed, float timeSec, float sectorBiasRad,
            out float watchYawOffset, out float breathY, out float weightShiftX, out float torsoSwayRoll)
        {
            var ph = Hash01(actorSeed * 43 + 17) * MathF.Tau;
            var breathFreq = 1.35f + Hash01(actorSeed * 67 + 5) * 0.45f;
            var scanFreq = 0.42f + Hash01(actorSeed * 89 + 13) * 0.28f;
            var shiftFreq = 0.55f + Hash01(actorSeed * 113 + 7) * 0.25f;
            var shiftWave = MathF.Sin(timeSec * shiftFreq + ph * 0.7f);
            breathY = MathF.Sin(timeSec * breathFreq + ph) * 0.014f;
            weightShiftX = shiftWave * 0.038f;
            torsoSwayRoll = shiftWave * 0.024f;
            watchYawOffset = sectorBiasRad + MathF.Sin(timeSec * scanFreq + ph) * 0.42f
                + MathF.Sin(timeSec * scanFreq * 2.15f + ph * 1.3f) * 0.12f;
        }

        public static MovementHabitsSelfTestResult RunHeadlessSelfTest()
        {
            bool sep = VerifyHordeSeparationAndWallSlide(), aggro = VerifyCascadingAggro(), ped = VerifyPedestrianHabits(), walk = VerifySidewalkAffinity(), yaw = VerifySmoothYawAndSquadPolish();
            return new MovementHabitsSelfTestResult(sep && aggro && ped && walk && yaw, sep, aggro, ped, walk, yaw);
        }

        public static MovementHabitsSelfTestResult RunAndLogHeadlessSelfTest() { var r = RunHeadlessSelfTest(); GD.Print(r.FormatSmokeLine()); return r; }

        private static bool VerifyHordeSeparationAndWallSlide()
        {
            var flow = new GodotSimdHordeFlowField(128); flow.ConfigureArena(0f, 0f, null);
            flow.SeedCluster(24, 0f, 0f, 4.2f, seed: 707, UndeadHabitState.CascadingAggro); flow.RebuildFlowField(28f, 0f);
            Span<float> startX = stackalloc float[24], startZ = stackalloc float[24];
            for (var i = 0; i < 24; i++) { startX[i] = flow.PosX[i]; startZ[i] = flow.PosZ[i]; }
            for (var t = 0; t < 6; t++) flow.Step(0.05f, allowParallel: false);
            var immediateMovers = 0;
            for (var i = 0; i < 24; i++) { float dx = flow.PosX[i] - startX[i], dz = flow.PosZ[i] - startZ[i]; if (dx * dx + dz * dz >= 0.32f * 0.32f) immediateMovers++; }
            for (var t = 0; t < 38; t++) flow.Step(0.05f, allowParallel: false);
            float sumNearest = 0f, sumX = 0f; var blockedHits = 0;
            for (var i = 0; i < flow.AgentCount; i++)
            {
                float xi = flow.PosX[i], zi = flow.PosZ[i], bestSq = float.MaxValue; sumX += xi;
                if (flow.IsPointBlocked(xi, zi)) blockedHits++;
                for (var j = 0; j < flow.AgentCount; j++) { if (i == j) continue; float dx = xi - flow.PosX[j], dz = zi - flow.PosZ[j], d2 = dx * dx + dz * dz; if (d2 < bestSq) bestSq = d2; }
                sumNearest += MathF.Sqrt(bestSq);
            }
            return immediateMovers == 24 && (sumNearest / flow.AgentCount) >= 0.95f && blockedHits == 0
                && (sumX / flow.AgentCount) > 2.2f && GodotTier1CrowdPool.VerifyTier1Stage3Travel();
        }

        private static bool VerifyCascadingAggro()
        {
            var flow = new GodotSimdHordeFlowField(64); flow.ConfigureArena(0f, 0f, null); flow.SeedAgents(16, seed: 909);
            for (var i = 0; i < 4; i++) flow.SetAgentForTest(i, 2.4f + i * 0.45f, (i - 1.5f) * 0.7f, UndeadHabitState.Loiter);
            for (var i = 4; i < 10; i++) flow.SetAgentForTest(i, 10.5f + (i - 4) * 0.5f, ((i % 3) - 1) * 1.1f, UndeadHabitState.Loiter);
            for (var i = 10; i < 16; i++) flow.SetAgentForTest(i, 36f + (i - 10) * 1.2f, ((i % 3) - 1) * 1.5f, UndeadHabitState.Loiter);
            flow.SetPreyAlertPosition(0f, 0f, sightRangeM: 7.0f, immediateFrontRow: true); flow.Step(0.05f, allowParallel: false);
            int frontNow = 0, midNow = 0, farLoiter = 0, midLater = 0;
            for (var i = 0; i < 4; i++) if (flow.HabitState[i] >= (byte)UndeadHabitState.CascadingAggro) frontNow++;
            for (var i = 4; i < 10; i++) if (flow.HabitState[i] >= (byte)UndeadHabitState.CascadingAggro) midNow++;
            for (var i = 10; i < 16; i++) if (flow.HabitState[i] == (byte)UndeadHabitState.Loiter) farLoiter++;
            for (var t = 0; t < 44; t++) flow.Step(0.05f, allowParallel: false);
            var hasLunge = false;
            for (var i = 4; i < 10; i++) if (flow.HabitState[i] >= (byte)UndeadHabitState.CascadingAggro) midLater++;
            for (var i = 0; i < 4; i++) if (flow.HabitState[i] == (byte)UndeadHabitState.LungePursuit) hasLunge = true;
            return frontNow == 4 && midNow == 0 && farLoiter == 6 && midLater >= 4 && hasLunge;
        }

        private static bool VerifyPedestrianHabits()
        {
            EvaluateTimeOfDayRoutine(7.5f, out var bMorn, out var sMorn, out var pMorn, out var socMorn);
            EvaluateTimeOfDayRoutine(12.5f, out var bMid, out _, out var pMid, out var socMid);
            EvaluateTimeOfDayRoutine(23.0f, out var bNight, out var sNight, out _, out _);
            var todOk = bMorn == TimeOfDayActivityBand.MorningCommute && bMid == TimeOfDayActivityBand.MiddayBrowse && bNight == TimeOfDayActivityBand.Night && sMorn > sNight && pMid > pMorn && socMid > socMorn;
            var sys = new GodotPedestrianCrowdPanicSystem(); var panicOk = sys.RunSelfTest(Vector2.Zero);
            sys.Reset(); sys.SetTimeOfDayHours(12.5f);
            Span<MovementObstacleCircle> obs = stackalloc MovementObstacleCircle[] { new(10.0f, 0.7f, 1.35f) }; sys.SetDynamicObstacles(obs);
            var peds = new List<WorldSimPedDto>(4) { new() { Id = 101, X = 0f, Z = 0f, Yaw = 0f, Speed = 0.35f }, new() { Id = 102, X = 1.55f, Z = 0f, Yaw = 3.1f, Speed = 0.35f }, new() { Id = 103, X = 10.0f, Z = 0f, Yaw = 0f, Speed = 1.25f }, new() { Id = 104, X = 25.0f, Z = 0f, Yaw = 0f, Speed = 1.25f } };
            bool sawChat = false, sawYield = false, sawPause = false;
            for (var t = 0; t < 75; t++)
            {
                sys.Update(0.10f, peds, null, null);
                if (sys.TryGetHabitSnapshot(101, out var h1) && h1.HabitState == PedestrianHabitState.SocialPairChat) sawChat = true;
                if (sys.TryGetHabitSnapshot(103, out var h3) && (h3.HabitState == PedestrianHabitState.PersonalSpaceYield || h3.YieldOffsetM > 0.12f)) sawYield = true;
                if (sys.TryGetHabitSnapshot(104, out var h4) && (h4.HabitState == PedestrianHabitState.PauseWindowShop || h4.HabitState == PedestrianHabitState.CheckSurroundings)) sawPause = true;
            }
            return todOk && panicOk && sawChat && sawYield && sawPause;
        }

        private static bool VerifySidewalkAffinity()
        {
            Span<SidewalkSegment> segs = stackalloc SidewalkSegment[] { new(-40f, 5.35f, 40f, 5.35f), new(-40f, -5.35f, 40f, -5.35f) };
            if (!ComputeSidewalkAffinity(0f, 9.2f, 0.707f, -0.707f, segs, 2, out _, out var pullZ, out var alongX, out _, out var dist)) return false;
            if (pullZ >= -0.25f || MathF.Abs(alongX) <= 0.85f || dist < 3.0f) return false;
            var sys = new GodotPedestrianCrowdPanicSystem(); sys.ConfigureSidewalkSegments(segs); sys.SetTimeOfDayHours(8.0f);
            var peds = new List<WorldSimPedDto>(1) { new() { Id = 301, X = 0f, Z = 9.0f, Yaw = 0.75f, Speed = 1.3f } };
            for (var t = 0; t < 10; t++) sys.Update(0.10f, peds, null, null);
            return sys.TryGetHabitSnapshot(301, out var snap) && snap.SidewalkOffsetZ < -0.05f;
        }

        private static bool VerifySmoothYawAndSquadPolish()
        {
            var yaw = StepSmoothYaw(0f, MathF.PI, 3.0f, 0.05f);
            if (MathF.Abs(WrapAnglePi(yaw)) > 3.0f * 0.05f + 0.001f) return false;
            for (var i = 0; i < 40; i++) yaw = StepSmoothYaw(yaw, MathF.PI, 3.0f, 0.05f);
            if (MathF.Abs(WrapAnglePi(yaw - MathF.PI)) > 0.12f) return false;

            var st = new GodotSquadFormationVisuals.SquadMotionState { Initialized = true, X = 0f, Z = 0f, YawRad = 0f };
            Span<MovementObstacleCircle> obs = stackalloc MovementObstacleCircle[] { new(0f, 2.2f, 1.15f) };
            bool sawAvoid = false, clearedCrate = true; float maxLat = 0f;
            for (var i = 0; i < 40; i++)
            {
                GodotSquadFormationVisuals.StepMemberKinematics(ref st, 1, 0f, 6.0f, 0f, obs, 1, i * 0.05f, 0.05f);
                if (st.AvoidanceActive) sawAvoid = true;
                maxLat = MathF.Max(maxLat, MathF.Abs(st.X));
                float odx = st.X - obs[0].X, odz = st.Z - obs[0].Z;
                if (odx * odx + odz * odz < (obs[0].Radius + 0.35f) * (obs[0].Radius + 0.35f)) clearedCrate = false;
            }
            var idleSt = new GodotSquadFormationVisuals.SquadMotionState { Initialized = true, X = 5f, Z = 5f, YawRad = 0.2f };
            for (var i = 0; i < 40; i++)
                GodotSquadFormationVisuals.StepMemberKinematics(ref idleSt, 2, 5f, 5f, 0.2f, obs, 0, i * 0.05f, 0.05f);
            var idleOk = idleSt.IdleSeconds > 1.0f && MathF.Abs(idleSt.WatchYawOffset) > 0.05f
                && (MathF.Abs(idleSt.BreathOffsetY) > 1e-4f || MathF.Abs(idleSt.WeightShiftX) > 1e-4f);
            var zTrack = default(EngagedZombieTrack); float zx = 0f, zz = 5.5f, zy = 0f, zSpd = 0f;
            for (var i = 0; i < 20; i++) StepEngagedZombieTowardPlayer(ref zTrack, 42, -i * 0.4f, 5.5f, -1.5f, 0f, 0f, i * 0.05f, 0.05f, out zx, out zz, out zy, out zSpd);
            var engageOk = zz < 5.0f && zz > 1.3f && MathF.Abs(zx) < 0.15f && zSpd >= 1.14f && zSpd <= 1.66f && MathF.Cos(WrapAnglePi(zy - MathF.PI)) > 0.95f;
            float dogX = 0f, dogZ = 0.2f;
            GodotCompanionVisuals.PushCompanionClearOfFenceSegment(ref dogX, ref dogZ, 0f, -1.5f, -5f, 0f, 5f, 0f, 0.85f);
            var dogOk = dogZ <= -0.84f;
            var s3Track = default(EngagedZombieTrack); float s3x = 0f, s3z = 0f, s3Spd = 0f;
            for (var i = 0; i < 50; i++) StepStage3HordeShamble(ref s3Track, 10003, 0f, 0f, 0f, 0f, 14f, i * 0.05f, 0.05f, out s3x, out s3z, out _, out s3Spd);
            var s3Ok = s3z >= 3.0f && s3z <= 4.1f && s3Spd >= 1.22f && s3Spd <= 1.60f && MathF.Abs(s3x) < 1.2f;
            return sawAvoid && clearedCrate && maxLat > 0.85f && idleOk && engageOk && dogOk && s3Ok;
        }
    }
}
