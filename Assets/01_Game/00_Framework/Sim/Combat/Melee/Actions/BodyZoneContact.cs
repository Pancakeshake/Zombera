// BodyZoneContact.cs — 3-capsule defender model, exact 3D swept blade-to-capsule contact, and wall-bounce tests.
// Gate G2 parity: netstandard2.1, C# 9, zero UnityEngine refs.

using Zombera.Sim;

namespace Zombera.Combat.Melee.Actions
{
    public readonly struct DefenderCapsule
    {
        public readonly BodyZone Zone;
        public readonly SimVec3 A;
        public readonly SimVec3 B;
        public readonly float Radius;

        public DefenderCapsule(BodyZone zone, SimVec3 a, SimVec3 b, float radius)
        {
            Zone = zone;
            A = a;
            B = b;
            Radius = radius;
        }
    }

    public readonly struct BodyZoneContactResult
    {
        public readonly bool Hit;
        public readonly bool Graze;
        public readonly BodyZone Zone;
        public readonly SimVec3 ContactPoint;
        public readonly float DistanceToSurfaceM;
        public readonly float ClosestDistToSegmentM;

        public BodyZoneContactResult(
            bool hit,
            bool graze,
            BodyZone zone,
            SimVec3 contactPoint,
            float distanceToSurfaceM,
            float closestDistToSegmentM)
        {
            Hit = hit;
            Graze = graze;
            Zone = zone;
            ContactPoint = contactPoint;
            DistanceToSurfaceM = distanceToSurfaceM;
            ClosestDistToSegmentM = closestDistToSegmentM;
        }

        public static BodyZoneContactResult Miss =>
            new BodyZoneContactResult(false, false, BodyZone.None, SimVec3.Zero, 999f, 999f);
    }

    /// <summary>Exact 3D geometric contact queries between swept weapons/projectiles, 3-capsule bodies, and arena walls.</summary>
    public static class BodyZoneContact
    {
        public const float GrazeBandMeters = 0.08f;

        public static float ZoneDamageMultiplier(BodyZone zone)
        {
            switch (zone)
            {
                case BodyZone.Head: return 1.50f;
                case BodyZone.Legs: return 0.78f;
                default: return 1.00f;
            }
        }

        public static void BuildDefenderCapsules(
            SimVec3 rootPos,
            bool isDown,
            out DefenderCapsule legs,
            out DefenderCapsule torso,
            out DefenderCapsule head,
            float yawDeg = 0f,
            float downProgress01 = -1f)
        {
            var dp = downProgress01 >= 0f ? SimMath.Clamp01(downProgress01) : (isDown ? 1f : 0f);
            var standLegsA = new SimVec3(rootPos.x, rootPos.y + 0.05f, rootPos.z);
            var standLegsB = new SimVec3(rootPos.x, rootPos.y + 0.85f, rootPos.z);
            var standTorsoA = new SimVec3(rootPos.x, rootPos.y + 0.85f, rootPos.z);
            var standTorsoB = new SimVec3(rootPos.x, rootPos.y + 1.42f, rootPos.z);
            var standHeadA = new SimVec3(rootPos.x, rootPos.y + 1.45f, rootPos.z);
            var standHeadB = new SimVec3(rootPos.x, rootPos.y + 1.72f, rootPos.z);

            if (dp <= 0.01f)
            {
                legs = new DefenderCapsule(BodyZone.Legs, standLegsA, standLegsB, 0.22f);
                torso = new DefenderCapsule(BodyZone.Torso, standTorsoA, standTorsoB, 0.26f);
                head = new DefenderCapsule(BodyZone.Head, standHeadA, standHeadB, 0.14f);
                return;
            }

            var fwd = SimMath.ForwardXZFromYawDeg(yawDeg);
            var f3 = new SimVec3(fwd.x, 0f, fwd.y);
            var yLow = rootPos.y + 0.22f;
            var baseCenter = new SimVec3(rootPos.x, yLow, rootPos.z);
            var downLegsA = baseCenter - f3 * 0.65f;
            var downLegsB = baseCenter - f3 * 0.15f;
            var downTorsoA = baseCenter - f3 * 0.10f;
            var downTorsoB = baseCenter + f3 * 0.35f;
            var downHeadA = baseCenter + f3 * 0.40f;
            var downHeadB = baseCenter + f3 * 0.65f;

            legs = new DefenderCapsule(BodyZone.Legs, SimVec3.Lerp(standLegsA, downLegsA, dp), SimVec3.Lerp(standLegsB, downLegsB, dp), SimMath.Lerp(0.22f, 0.20f, dp));
            torso = new DefenderCapsule(BodyZone.Torso, SimVec3.Lerp(standTorsoA, downTorsoA, dp), SimVec3.Lerp(standTorsoB, downTorsoB, dp), SimMath.Lerp(0.26f, 0.24f, dp));
            head = new DefenderCapsule(BodyZone.Head, SimVec3.Lerp(standHeadA, downHeadA, dp), SimVec3.Lerp(standHeadB, downHeadB, dp), 0.14f);
        }

        /// <summary>
        /// Tests current blade segment and swept tip/mid/base paths from previous tick against all 3 defender capsules.
        /// </summary>
        public static BodyZoneContactResult TestSweptWeaponAgainstDefender(
            SimVec3 prevBase,
            SimVec3 prevTip,
            SimVec3 curBase,
            SimVec3 curTip,
            bool hasPrev,
            SimVec3 defenderRoot,
            bool defenderDown,
            float defenderYawDeg = 0f,
            float downProgress01 = -1f)
        {
            BuildDefenderCapsules(defenderRoot, defenderDown, out var legs, out var torso, out var head, defenderYawDeg, downProgress01);

            var best = TestSweepAgainstCapsule(prevBase, prevTip, curBase, curTip, hasPrev, in head);
            var torsoRes = TestSweepAgainstCapsule(prevBase, prevTip, curBase, curTip, hasPrev, in torso);
            var legsRes = TestSweepAgainstCapsule(prevBase, prevTip, curBase, curTip, hasPrev, in legs);

            best = PickBetterContact(best, torsoRes);
            best = PickBetterContact(best, legsRes);
            return best;
        }

        /// <summary>
        /// Tests a swept weapon against a shield bearer's held outer shield plate (local origin (+0.105, 0.96, +0.59),
        /// outer blue face z=+0.617) BEFORE body capsules so blocks anchor right at the outer shield surface.
        /// </summary>
        public static BodyZoneContactResult TestSweptWeaponAgainstShieldGuard(
            SimVec3 prevBase,
            SimVec3 prevTip,
            SimVec3 curBase,
            SimVec3 curTip,
            bool hasPrev,
            SimVec3 defenderRoot,
            float defenderYawDeg)
        {
            var rad = defenderYawDeg * SimMath.Deg2Rad;
            var sinY = SimMath.Sin(rad);
            var cosY = SimMath.Cos(rad);

            var curBaseL = WorldToDefenderLocal(curBase, defenderRoot, sinY, cosY);
            var curTipL = WorldToDefenderLocal(curTip, defenderRoot, sinY, cosY);
            if (TryIntersectShieldPlate(curBaseL, curTipL, out var hitL))
            {
                return BuildShieldBlockContact(hitL, defenderRoot, sinY, cosY);
            }

            if (!hasPrev) return BodyZoneContactResult.Miss;

            var prevTipL = WorldToDefenderLocal(prevTip, defenderRoot, sinY, cosY);
            if (TryIntersectShieldPlate(prevTipL, curTipL, out hitL))
            {
                return BuildShieldBlockContact(hitL, defenderRoot, sinY, cosY);
            }

            var prevMidL = WorldToDefenderLocal(SimVec3.Lerp(prevBase, prevTip, 0.65f), defenderRoot, sinY, cosY);
            var curMidL = SimVec3.Lerp(curBaseL, curTipL, 0.65f);
            return TryIntersectShieldPlate(prevMidL, curMidL, out hitL)
                ? BuildShieldBlockContact(hitL, defenderRoot, sinY, cosY)
                : BodyZoneContactResult.Miss;
        }

        private static SimVec3 WorldToDefenderLocal(SimVec3 w, SimVec3 root, float sinY, float cosY)
        {
            var dx = w.x - root.x;
            var dz = w.z - root.z;
            return new SimVec3(dx * cosY - dz * sinY, w.y - root.y, dx * sinY + dz * cosY);
        }

        private static bool TryIntersectShieldPlate(SimVec3 a, SimVec3 b, out SimVec3 hitLocal)
        {
            var tMin = 0f;
            var tMax = 1f;
            // Matches shield.glb bounds [-0.271..+0.271, -0.320..+0.320, -0.026..+0.026] at KI_Shield_Block_Loop (+0.106, 0.955, +0.590).
            if (!ClipSlab(a.x, b.x - a.x, -0.18f, 0.39f, ref tMin, ref tMax) ||
                !ClipSlab(a.y, b.y - a.y, 0.62f, 1.30f, ref tMin, ref tMax) ||
                !ClipSlab(a.z, b.z - a.z, 0.54f, 0.635f, ref tMin, ref tMax))
            {
                hitLocal = SimVec3.Zero;
                return false;
            }

            hitLocal = SimVec3.Lerp(a, b, tMin);
            return true;
        }

        private static BodyZoneContactResult BuildShieldBlockContact(SimVec3 hitLocal, SimVec3 root, float sinY, float cosY)
        {
            var faceLocal = new SimVec3(hitLocal.x, hitLocal.y, 0.617f);
            var contactWorld = SwingTraceSet.TransformLocalToWorld(root, faceLocal, sinY, cosY);
            return new BodyZoneContactResult(true, false, BodyZone.Torso, contactWorld, 0f, 0f);
        }

        /// <summary>Tests a projectile flight segment [prevPos, curPos] against all 3 defender capsules.</summary>
        public static BodyZoneContactResult TestProjectileSegment(
            SimVec3 prevPos,
            SimVec3 curPos,
            SimVec3 defenderRoot,
            bool defenderDown,
            float defenderYawDeg = 0f,
            float extraRadius = 0.04f)
        {
            BuildDefenderCapsules(defenderRoot, defenderDown, out var legs, out var torso, out var head, defenderYawDeg);

            var best = TestSingleSegmentAgainstCapsule(prevPos, curPos, in head, extraRadius);
            best = PickBetterContact(best, TestSingleSegmentAgainstCapsule(prevPos, curPos, in torso, extraRadius));
            best = PickBetterContact(best, TestSingleSegmentAgainstCapsule(prevPos, curPos, in legs, extraRadius));
            return best;
        }

        /// <summary>Exact 3D segment-to-segment distance and closest points (Ericson §5.1.9).</summary>
        public static float SegmentSegmentClosest(
            SimVec3 p1,
            SimVec3 q1,
            SimVec3 p2,
            SimVec3 q2,
            out SimVec3 c1,
            out SimVec3 c2)
        {
            var d1 = q1 - p1;
            var d2 = q2 - p2;
            var r = p1 - p2;
            var a = SimVec3.Dot(d1, d1);
            var e = SimVec3.Dot(d2, d2);
            var f = SimVec3.Dot(d2, r);

            ComputeClosestSegmentParams(a, e, f, SimVec3.Dot(d1, r), SimVec3.Dot(d1, d2), out var s, out var t);
            c1 = p1 + d1 * s;
            c2 = p2 + d2 * t;
            return (c1 - c2).Magnitude;
        }

        /// <summary>Slab intersection test of 3D segment [a, b] against an ArenaWall box.</summary>
        public static bool TestSegmentAgainstWall(SimVec3 a, SimVec3 b, in ArenaWall wall, out SimVec3 hitPoint)
        {
            var tMin = 0f;
            var tMax = 1f;
            if (!ClipSlab(a.x, b.x - a.x, wall.MinX, wall.MaxX, ref tMin, ref tMax) ||
                !ClipSlab(a.y, b.y - a.y, 0f, wall.HeightY, ref tMin, ref tMax) ||
                !ClipSlab(a.z, b.z - a.z, wall.MinZ, wall.MaxZ, ref tMin, ref tMax))
            {
                hitPoint = SimVec3.Zero;
                return false;
            }

            hitPoint = SimVec3.Lerp(a, b, tMin);
            return true;
        }

        private static BodyZoneContactResult TestSweepAgainstCapsule(
            SimVec3 prevBase,
            SimVec3 prevTip,
            SimVec3 curBase,
            SimVec3 curTip,
            bool hasPrev,
            in DefenderCapsule cap)
        {
            var best = TestSingleSegmentAgainstCapsule(curBase, curTip, in cap, 0f);
            if (!hasPrev)
            {
                return best;
            }

            var midBase = SimVec3.Lerp(prevBase, curBase, 0.5f);
            var midTip = SimVec3.Lerp(prevTip, curTip, 0.5f);
            var prevMid = SimVec3.Lerp(prevBase, prevTip, 0.5f);
            var curMid = SimVec3.Lerp(curBase, curTip, 0.5f);

            best = PickCloserSurface(best, TestSingleSegmentAgainstCapsule(midBase, midTip, in cap, 0f));
            best = PickCloserSurface(best, TestSingleSegmentAgainstCapsule(prevTip, curTip, in cap, 0f));
            best = PickCloserSurface(best, TestSingleSegmentAgainstCapsule(prevMid, curMid, in cap, 0f));
            best = PickCloserSurface(best, TestSingleSegmentAgainstCapsule(prevBase, curBase, in cap, 0f));
            return best;
        }

        private static BodyZoneContactResult TestSingleSegmentAgainstCapsule(
            SimVec3 segA,
            SimVec3 segB,
            in DefenderCapsule cap,
            float extraRadius)
        {
            var segDist = SegmentSegmentClosest(segA, segB, cap.A, cap.B, out var c1, out var c2);
            var surfDist = segDist - (cap.Radius + extraRadius);
            var isHit = surfDist <= 0f;
            var isGraze = !isHit && surfDist <= GrazeBandMeters;
            // On direct penetration, anchor the contact point on the penetrating weapon head/blade itself (c1)
            // rather than pulling it halfway back toward the defender's spine axis.
            var contactPt = isHit ? c1 : SimVec3.Lerp(c1, c2, 0.5f);
            return new BodyZoneContactResult(isHit, isGraze, cap.Zone, contactPt, surfDist, segDist);
        }

        private static BodyZoneContactResult PickCloserSurface(in BodyZoneContactResult a, in BodyZoneContactResult b)
        {
            return b.DistanceToSurfaceM < a.DistanceToSurfaceM ? b : a;
        }

        private static BodyZoneContactResult PickBetterContact(in BodyZoneContactResult a, in BodyZoneContactResult b)
        {
            if (a.Hit && b.Hit)
            {
                if (a.Zone == BodyZone.Head && a.DistanceToSurfaceM <= -0.01f) return a;
                if (b.Zone == BodyZone.Head && b.DistanceToSurfaceM <= -0.01f) return b;
                return b.DistanceToSurfaceM < a.DistanceToSurfaceM ? b : a;
            }

            if (a.Hit) return a;
            if (b.Hit) return b;
            return b.DistanceToSurfaceM < a.DistanceToSurfaceM ? b : a;
        }

        private static void ComputeClosestSegmentParams(
            float a,
            float e,
            float f,
            float c,
            float b,
            out float s,
            out float t)
        {
            const float eps = 1e-6f;
            if (a <= eps && e <= eps)
            {
                s = 0f;
                t = 0f;
                return;
            }

            if (a <= eps)
            {
                s = 0f;
                t = SimMath.Clamp01(f / e);
                return;
            }

            if (e <= eps)
            {
                t = 0f;
                s = SimMath.Clamp01(-c / a);
                return;
            }

            var denom = a * e - b * b;
            s = denom > eps ? SimMath.Clamp01((b * f - c * e) / denom) : 0f;
            t = (b * s + f) / e;
            if (t < 0f)
            {
                t = 0f;
                s = SimMath.Clamp01(-c / a);
            }
            else if (t > 1f)
            {
                t = 1f;
                s = SimMath.Clamp01((b - c) / a);
            }
        }

        private static bool ClipSlab(float origin, float delta, float minB, float maxB, ref float tMin, ref float tMax)
        {
            if (SimMath.Abs(delta) < 1e-6f)
            {
                return origin >= minB && origin <= maxB;
            }

            var inv = 1f / delta;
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
