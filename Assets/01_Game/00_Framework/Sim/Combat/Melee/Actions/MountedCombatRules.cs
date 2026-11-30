// MountedCombatRules.cs — Carrier kinematics, velocity-scaled couched lancing, window lean-out melee, and drive-by ballistics.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs, zero System.Text.Json.

using System;
using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    /// <summary>Pure deterministic rules for horseback, motorcycle, and vehicle drive-by combat.</summary>
    public static class MountedCombatRules
    {
        public const float CouchedMinSpeedMps = 5.5f;
        public const float CouchedLanceLengthM = 2.15f;
        public const float CouchedLanceDamageSpeedCoeff = 0.34f;
        public const float WindowLeanMaxLateralM = 0.48f;
        public const float PassengerArcMinDot = 0.22f;
        private const float Pi = 3.14159265f;

        /// <summary>Advances a carrier along its smooth C1 stadium pass loop without leaving arena bounds.</summary>
        public static void StepCarrierStadiumLoop(MountedCarrierState c, float dt)
        {
            var straightLen = c.HalfStraightZ * 2f;
            var arcLen = Pi * c.TurnRadius;
            var perimeter = 2f * straightLen + 2f * arcLen;
            if (perimeter <= 0.1f) return;

            var s = SimMath.Repeat(c.ProgressM, perimeter);
            var inTurn = (s >= straightLen && s < straightLen + arcLen) || s >= 2f * straightLen + arcLen;
            var targetSpeed = inTurn ? c.CruiseSpeedMps * c.TurnSpeedScale : c.CruiseSpeedMps;
            c.SpeedMps = SimMath.Lerp(c.SpeedMps, targetSpeed, SimMath.Clamp01(dt * 8f));

            var prevPos = c.Pos;
            var nextProgress = c.ProgressM + c.SpeedMps * dt;
            if (nextProgress >= perimeter)
            {
                c.LapsCompleted++;
                nextProgress = SimMath.Repeat(nextProgress, perimeter);
            }
            c.ProgressM = nextProgress;

            EvaluateStadiumPose(c, nextProgress, straightLen, arcLen, out var px, out var pz, out var heading);
            c.Pos = new SimVec3(px, 0f, pz);
            c.HeadingRad = heading;
            c.Vel = dt > 1e-5f
                ? new SimVec3((c.Pos.x - prevPos.x) / dt, 0f, (c.Pos.z - prevPos.z) / dt)
                : new SimVec3(SimMath.Sin(heading) * c.SpeedMps, 0f, SimMath.Cos(heading) * c.SpeedMps);
        }

        private static void EvaluateStadiumPose(
            MountedCarrierState c,
            float s,
            float straightLen,
            float arcLen,
            out float x,
            out float z,
            out float heading)
        {
            var r = c.TurnRadius;
            var side = c.ReturnLeft ? -1f : 1f;
            var centerX = c.PassX + side * r;

            if (s < straightLen)
            {
                x = c.PassX;
                z = -c.HalfStraightZ + s;
                heading = 0f;
                return;
            }

            if (s < straightLen + arcLen)
            {
                var u = (s - straightLen) / arcLen;
                var theta = u * Pi;
                x = centerX - side * r * SimMath.Cos(theta);
                z = c.HalfStraightZ + r * SimMath.Sin(theta);
                heading = side * theta;
                return;
            }

            if (s < 2f * straightLen + arcLen)
            {
                var u = s - (straightLen + arcLen);
                x = c.PassX + side * 2f * r;
                z = c.HalfStraightZ - u;
                heading = Pi;
                return;
            }

            var v = (s - (2f * straightLen + arcLen)) / arcLen;
            var phi = v * Pi;
            x = centerX + side * r * SimMath.Cos(phi);
            z = -c.HalfStraightZ - r * SimMath.Sin(phi);
            heading = Pi + side * phi;
        }

        /// <summary>Updates a mounted fighter's world transform, velocity, and carrier metadata from its carrier.</summary>
        public static void SyncMountedFighterTransform(ArenaFighterState f, MountedCarrierState c)
        {
            var sideSign = GetPassengerSideSign(f.MountKind);
            var leanOffset = sideSign * f.LeanOutRatio * WindowLeanMaxLateralM;
            f.Pos = c.LocalToWorld(f.SeatLocalX + leanOffset, f.SeatLocalY, f.SeatLocalZ);
            f.Vel = c.Vel;
            f.MountSpeedMps = c.SpeedMps;
            f.MountHeadingRad = c.HeadingRad;
            f.MountPosX = c.Pos.x;
            f.MountPosY = c.Pos.y;
            f.MountPosZ = c.Pos.z;
            f.MountHalfWidth = c.HalfWidth;
            f.MountHalfLength = c.HalfLength;

            if (f.LeanOutRatio > f.PeakLeanOutRatio)
            {
                f.PeakLeanOutRatio = f.LeanOutRatio;
            }
        }

        /// <summary>Returns +1 for right-side passenger/saddle weapon side, -1 for left passenger, 0 for driver.</summary>
        public static float GetPassengerSideSign(MountKind kind)
        {
            if (kind == MountKind.CarPassengerLeft) return -1f;
            if (kind == MountKind.CarPassengerRight) return 1f;
            return 0f;
        }

        /// <summary>Returns true if the rider meets speed and weapon rules to couch a lance.</summary>
        public static bool CanCouchLance(ArenaFighterState f, float nowSec)
        {
            return f.IsAlive &&
                   f.MountedAttackMode == MountedAttackMode.CouchedLance &&
                   f.Weapon == CombatWeaponKind.Polearm &&
                   f.MountSpeedMps >= CouchedMinSpeedMps &&
                   nowSec >= f.LanceCooldownUntil;
        }

        /// <summary>
        /// Computes the world-space couched lance segment (base -> tip) strictly outside the carrier cabin AABB.
        /// </summary>
        public static void ComputeCouchedLanceSegment(
            ArenaFighterState f,
            MountedCarrierState c,
            out SimVec3 baseW,
            out SimVec3 tipW)
        {
            var isCar = f.MountKind == MountKind.CarPassengerRight || f.MountKind == MountKind.CarPassengerLeft;
            var side = f.MountKind == MountKind.CarPassengerLeft ? -1f : 1f;
            var clearanceX = isCar ? (c.HalfWidth + 0.14f) : (c.HalfWidth + 0.12f);
            var baseLocalX = side * clearanceX;
            var baseLocalY = isCar ? 1.24f : (f.MountKind == MountKind.Horse ? 1.44f : 1.18f);
            var baseLocalZ = f.SeatLocalZ + 0.18f;

            var tipLocalX = baseLocalX + side * 0.28f;
            var tipLocalY = baseLocalY - 0.08f;
            var tipLocalZ = baseLocalZ + CouchedLanceLengthM;

            baseW = c.LocalToWorld(baseLocalX, baseLocalY, baseLocalZ);
            tipW = c.LocalToWorld(tipLocalX, tipLocalY, tipLocalZ);
        }

        /// <summary>Velocity-scaled couched lance impact damage: base + k * v_rel^2.</summary>
        public static float ComputeCouchedLanceDamage(float baseLanceDmg, float relativeClosingSpeedMps)
        {
            var v = SimMath.Max(0f, relativeClosingSpeedMps);
            return baseLanceDmg + CouchedLanceDamageSpeedCoeff * v * v;
        }

        /// <summary>
        /// Computes the world-space swept blade segment for a car passenger leaning out the open window.
        /// Smoothly sweeps forward-to-aft strictly outside the vehicle right/left door AABB.
        /// </summary>
        public static void ComputeWindowLeanBladeSegment(
            ArenaFighterState f,
            MountedCarrierState c,
            float releaseProgress01,
            out SimVec3 baseW,
            out SimVec3 tipW)
        {
            var side = f.MountKind == MountKind.CarPassengerLeft ? -1f : 1f;
            var t = SimMath.Clamp01(releaseProgress01);
            var angleRad = SimMath.Lerp(-0.78f, 0.88f, t);
            var bladeLen = WeaponCombatCatalog.For(f.Weapon).BladeLengthM;

            var hiltLocalX = side * (c.HalfWidth + 0.18f + 0.10f * f.LeanOutRatio);
            var hiltLocalY = 1.18f;
            var hiltLocalZ = f.SeatLocalZ + SimMath.Lerp(0.45f, -0.35f, t);

            var reachOut = SimMath.Cos(angleRad) * bladeLen;
            var sweepZ = -SimMath.Sin(angleRad) * bladeLen;
            var tipLocalX = hiltLocalX + side * SimMath.Max(0.18f, reachOut);
            var tipLocalY = 1.12f - 0.12f * SimMath.Sin(t * Pi);
            var tipLocalZ = hiltLocalZ + sweepZ;

            baseW = c.LocalToWorld(hiltLocalX, hiltLocalY, hiltLocalZ);
            tipW = c.LocalToWorld(tipLocalX, tipLocalY, tipLocalZ);
        }

        /// <summary>Returns velocity-scaled damage multiplier (+35%..+80%) for lean-out-window melee swings.</summary>
        public static float ComputeWindowMeleeSpeedMultiplier(float mountSpeedMps)
        {
            var t = SimMath.Clamp01((mountSpeedMps - 5.0f) / 10.0f);
            return 1.35f + 0.45f * t;
        }

        /// <summary>Checks whether targetPos sits cleanly inside the valid passenger-side firing hemisphere.</summary>
        public static bool IsTargetInPassengerFiringArc(ArenaFighterState f, MountedCarrierState c, SimVec3 targetPos)
        {
            var side = GetPassengerSideSign(f.MountKind);
            if (SimMath.Abs(side) < 0.5f) return false;

            var toTarget = targetPos.XZ - c.Pos.XZ;
            if (toTarget.SqrMagnitude < 1e-4f) return false;
            var sideDir = c.RightXZ * side;
            return SimVec2.Dot(toTarget.Normalized, sideDir) >= PassengerArcMinDot;
        }

        /// <summary>Computes the outside-window muzzle position for passenger bow or firearm drive-by shots.</summary>
        public static SimVec3 ComputePassengerMuzzleWorld(ArenaFighterState f, MountedCarrierState c)
        {
            var side = f.MountKind == MountKind.CarPassengerLeft ? -1f : 1f;
            var muzzleLocalX = side * (c.HalfWidth + 0.16f + 0.12f * f.LeanOutRatio);
            var muzzleLocalY = 1.34f;
            var muzzleLocalZ = f.SeatLocalZ + 0.10f;
            return c.LocalToWorld(muzzleLocalX, muzzleLocalY, muzzleLocalZ);
        }

        /// <summary>
        /// Solves deterministic lead-angle aim direction so projectile velocity (v_aim + carrierVel) hits targetAim,
        /// compensating for carrier momentum and (for bow arrows) downward gravity arc.
        /// </summary>
        public static void SolveDriveByProjectileVelocity(
            SimVec3 muzzle,
            SimVec3 targetAim,
            SimVec3 carrierVel,
            float muzzleSpeed,
            bool applyGravity,
            out SimVec3 worldVel,
            out SimVec3 aimDir)
        {
            var delta = targetAim - muzzle;
            var dist = SimMath.Max(0.5f, delta.Magnitude);
            var t = dist / SimMath.Max(6f, muzzleSpeed);
            var gravity = applyGravity ? 9.81f : 0f;

            var desiredAim = delta;
            for (var iter = 0; iter < 3; iter++)
            {
                var reqWorld = new SimVec3(
                    delta.x / t,
                    (delta.y + 0.5f * gravity * t * t) / t,
                    delta.z / t);
                desiredAim = reqWorld - carrierVel;
                var aimMag = desiredAim.Magnitude;
                if (aimMag > 1e-3f)
                {
                    t = SimMath.Clamp(t * (aimMag / SimMath.Max(6f, muzzleSpeed)), 0.04f, 1.5f);
                }
            }

            aimDir = desiredAim.SqrMagnitude > 1e-6f ? desiredAim.Normalized : new SimVec3(1f, 0f, 0f);
            worldVel = aimDir * muzzleSpeed + carrierVel;
        }

        /// <summary>
        /// Exact slab ray-AABB intersection test verifying whether a world segment clips the carrier cabin/hull AABB.
        /// </summary>
        public static bool TestSegmentIntersectsCarrierCabin(SimVec3 aWorld, SimVec3 bWorld, MountedCarrierState c)
        {
            var a = c.WorldToLocal(aWorld);
            var b = c.WorldToLocal(bWorld);
            var d = b - a;

            var tMin = 0f;
            var tMax = 1f;
            if (!ClipSlab(a.x, d.x, -c.HalfWidth, c.HalfWidth, ref tMin, ref tMax)) return false;
            if (!ClipSlab(a.y, d.y, c.CabinMinY, c.CabinMaxY, ref tMin, ref tMax)) return false;
            if (!ClipSlab(a.z, d.z, -c.HalfLength, c.HalfLength, ref tMin, ref tMax)) return false;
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
