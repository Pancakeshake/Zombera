// ElevationCombatRules.cs — Prone hurtbox/dispersion, rooftop downward aim pitch, parapet clearance, and 3D ballistics.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System;
using Zombera.Characters;
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    /// <summary>Pure deterministic rules for prone aiming and elevated rooftop downward combat.</summary>
    public static class ElevationCombatRules
    {
        public const float StandingHurtboxHeightM = 1.75f;
        public const float CrouchedHurtboxHeightM = 1.25f;
        public const float ProneHurtboxHeightM = 0.55f;
        public const float ProneMuzzleHeightM = 0.28f;
        public const float ProneMinMuzzleClearanceM = 0.18f;
        public const float ProneStandUpTriggerDistM = 2.80f;
        public const float ProneStandUpDurationSec = 0.45f;
        public const float RooftopDownwardPitchThresholdRad = -22f * SimMath.Deg2Rad;
        public const float RooftopPolearmReachM = 2.85f;

        /// <summary>Returns the vertical hurtbox height for the given combat stance.</summary>
        public static float GetHurtboxHeightM(CombatStance stance)
        {
            switch (stance)
            {
                case CombatStance.Prone: return ProneHurtboxHeightM;
                case CombatStance.Crouched: return CrouchedHurtboxHeightM;
                default: return StandingHurtboxHeightM;
            }
        }

        /// <summary>Returns the vertical hurtbox center Y in world space for the given stance and deck elevation.</summary>
        public static float GetHurtboxCenterY(CombatStance stance, float elevationY)
        {
            switch (stance)
            {
                case CombatStance.Prone: return elevationY + 0.28f;
                case CombatStance.Crouched: return elevationY + 0.65f;
                default: return elevationY + 0.95f;
            }
        }

        /// <summary>
        /// Computes angular dispersion (radians). Prone elbow/bipod bracing tightens spread cleanly vs standing.
        /// </summary>
        public static float ComputeDispersionRad(CombatStance stance, float skillLevel)
        {
            var eased = SkillProgressionCurve.Eased(skillLevel);
            var standing = SimMath.Lerp(0.060f, 0.012f, eased);
            switch (stance)
            {
                case CombatStance.Prone: return standing * 0.36f;
                case CombatStance.Crouched: return standing * 0.68f;
                default: return standing;
            }
        }

        /// <summary>Returns recoil/cadence fire-interval multiplier (prone bracing recovers faster than standing).</summary>
        public static float ComputeFireIntervalScale(CombatStance stance)
        {
            return stance == CombatStance.Prone ? 0.78f : (stance == CombatStance.Crouched ? 0.90f : 1.0f);
        }

        /// <summary>
        /// Computes world muzzle/release position and measures clearance above ground (prone) or parapet lip (rooftop).
        /// </summary>
        public static SimVec3 ComputeMuzzleWorld(
            ArenaFighterState f,
            bool hasPlatform,
            in ArenaPlatform platform,
            out float clearanceM)
        {
            var fwd = SimMath.ForwardXZFromYawDeg(f.YawDeg);
            if (f.Stance == CombatStance.Prone)
            {
                clearanceM = ProneMuzzleHeightM;
                return new SimVec3(f.Pos.x + fwd.x * 0.62f, f.ElevationY + ProneMuzzleHeightM, f.Pos.z + fwd.y * 0.62f);
            }

            if (hasPlatform && f.ElevationY > 0.5f)
            {
                var muzzleY = f.ElevationY + 1.38f;
                clearanceM = muzzleY - platform.ParapetTopY;
                // Lean forward over the parapet edge so steep downward lines of fire cleanly clear the parapet lip.
                var muzzleZ = SimMath.Max(f.Pos.z + fwd.y * 0.45f, platform.ParapetEdgeZ + 0.14f);
                return new SimVec3(f.Pos.x + fwd.x * 0.30f, muzzleY, muzzleZ);
            }

            var standY = f.ElevationY + 1.38f;
            clearanceM = 1.38f;
            return new SimVec3(f.Pos.x + fwd.x * 0.35f, standY, f.Pos.z + fwd.y * 0.35f);
        }

        /// <summary>Computes signed vertical aim pitch in radians (negative = aiming downward).</summary>
        public static float ComputeAimPitchRad(SimVec3 origin, SimVec3 targetAim)
        {
            var dx = targetAim.x - origin.x;
            var dy = targetAim.y - origin.y;
            var dz = targetAim.z - origin.z;
            var horiz = SimMath.Max(0.05f, SimMath.Sqrt(dx * dx + dz * dz));
            return (float)Math.Atan2(dy, horiz);
        }

        /// <summary>
        /// Selects target aim height. Steep rooftop downward shots expose top-down head/upper-torso targets.
        /// </summary>
        public static SimVec3 ComputeAimTargetPoint(SimVec3 muzzle, ArenaFighterState target, bool fromElevated)
        {
            var baseAimY = target.Pos.y + 1.24f;
            if (!fromElevated) return new SimVec3(target.Pos.x, baseAimY, target.Pos.z);

            var pitch = ComputeAimPitchRad(muzzle, new SimVec3(target.Pos.x, baseAimY, target.Pos.z));
            var highGroundHeadAimY = pitch <= RooftopDownwardPitchThresholdRad
                ? target.Pos.y + 1.54f
                : target.Pos.y + 1.34f;
            return new SimVec3(target.Pos.x, highGroundHeadAimY, target.Pos.z);
        }

        /// <summary>
        /// Solves 3D projectile velocity from elevated muzzle down to targetAim under gravity (bow arrows or grenades).
        /// </summary>
        public static void SolveElevatedBallisticVelocity(
            SimVec3 muzzle,
            SimVec3 targetAim,
            float launchSpeed,
            bool isGrenade,
            out SimVec3 worldVel,
            out float flightTimeSec)
        {
            var delta = targetAim - muzzle;
            var horiz = SimMath.Max(0.5f, SimMath.Sqrt(delta.x * delta.x + delta.z * delta.z));

            if (isGrenade)
            {
                // Gentle lob (+1.6 m/s up) clears the rooftop parapet cleanly before dropping into the cluster below.
                const float lobVy = 1.6f;
                var drop = SimMath.Max(0.5f, muzzle.y - SimMath.Max(0.15f, targetAim.y));
                flightTimeSec = (lobVy + SimMath.Sqrt(lobVy * lobVy + 2f * 9.81f * drop)) / 9.81f;
                var invT = 1f / SimMath.Max(0.25f, flightTimeSec);
                worldVel = new SimVec3(delta.x * invT, lobVy, delta.z * invT);
                return;
            }

            var dist = SimMath.Max(0.5f, delta.Magnitude);
            flightTimeSec = dist / SimMath.Max(8f, launchSpeed);
            for (var iter = 0; iter < 3; iter++)
            {
                var reqVel = new SimVec3(
                    delta.x / flightTimeSec,
                    (delta.y + 0.5f * 9.81f * flightTimeSec * flightTimeSec) / flightTimeSec,
                    delta.z / flightTimeSec);
                var mag = reqVel.Magnitude;
                if (mag > 1e-3f)
                {
                    flightTimeSec = SimMath.Clamp(flightTimeSec * (mag / SimMath.Max(8f, launchSpeed)), 0.04f, 1.8f);
                }
            }

            worldVel = new SimVec3(
                delta.x / flightTimeSec,
                (delta.y + 0.5f * 9.81f * flightTimeSec * flightTimeSec) / flightTimeSec,
                delta.z / flightTimeSec);
        }

        /// <summary>
        /// Computes downward parapet polearm thrust segment from rooftop shoulder down toward a ramp climber.
        /// </summary>
        public static void ComputeDownwardPolearmSegment(
            ArenaFighterState atk,
            in ArenaPlatform platform,
            SimVec3 targetCenter,
            float releaseFrac01,
            out SimVec3 baseW,
            out SimVec3 tipW,
            out float pitchRad)
        {
            var pivotY = atk.ElevationY + 1.28f;
            var pivotZ = SimMath.Max(atk.Pos.z + 0.32f, platform.ParapetEdgeZ + 0.14f);
            var pivot = new SimVec3(atk.Pos.x, pivotY, pivotZ);
            var dir = (targetCenter - pivot).Normalized;
            pitchRad = ComputeAimPitchRad(pivot, targetCenter);

            var thrustExt = SimMath.Lerp(0.45f, 1.0f, SimMath.Sin(SimMath.Clamp01(releaseFrac01) * 3.14159265f));
            var shaftStart = 0.25f * thrustExt;
            var spearLen = 2.25f;
            baseW = pivot + dir * shaftStart;
            tipW = pivot + dir * (shaftStart + spearLen * thrustExt);
        }

        /// <summary>Returns true if a prone shot violates minimum ground clearance or clips the floor plane.</summary>
        public static bool TestShotClipsGround(SimVec3 muzzle, SimVec3 targetAim, float groundY)
        {
            if (muzzle.y < groundY + ProneMinMuzzleClearanceM - 1e-4f) return true;
            var mid = SimVec3.Lerp(muzzle, targetAim, 0.5f);
            return mid.y < groundY + 0.05f;
        }

        /// <summary>Exact 3D slab ray-AABB test verifying whether a rooftop shot/thrust clips the parapet wall.</summary>
        public static bool TestShotClipsParapet(SimVec3 a, SimVec3 b, in ArenaPlatform p)
        {
            var minZ = p.ParapetEdgeZ - p.ParapetThicknessM;
            var maxZ = p.ParapetEdgeZ;
            var d = b - a;
            var tMin = 0f;
            var tMax = 1f;
            if (!ClipSlab(a.x, d.x, p.MinX, p.MaxX, ref tMin, ref tMax)) return false;
            if (!ClipSlab(a.y, d.y, p.TopY, p.ParapetTopY, ref tMin, ref tMax)) return false;
            if (!ClipSlab(a.z, d.z, minZ, maxZ, ref tMin, ref tMax)) return false;
            return tMin <= tMax;
        }

        private static bool ClipSlab(float origin, float dir, float minB, float maxB, ref float tMin, ref float tMax)
        {
            if (SimMath.Abs(dir) < 1e-6f)
            {
                return origin >= minB && origin <= maxB;
            }

            var inv = 1f / dir;
            var t1 = (minB - origin) * inv;
            var t2 = (maxB - origin) * inv;
            if (t1 > t2)
            {
                var tmp = t1;
                t1 = t2;
                t2 = tmp;
            }

            if (t1 > tMin) tMin = t1;
            if (t2 < tMax) tMax = t2;
            return tMin <= tMax;
        }
    }
}
