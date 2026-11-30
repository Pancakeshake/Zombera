using NUnit.Framework;
using Zombera.Combat.Melee.Actions;
using Zombera.Sim;

namespace OrchMutation.Combat.Tests
{
    [TestFixture]
    public sealed class BodyZoneContactTests
    {
        [Test]
        public void ZoneDamageMultiplier_ReturnsExactMultipliers()
        {
            Assert.That(BodyZoneContact.ZoneDamageMultiplier(BodyZone.Head), Is.EqualTo(1.50f).Within(1e-5f));
            Assert.That(BodyZoneContact.ZoneDamageMultiplier(BodyZone.Legs), Is.EqualTo(0.78f).Within(1e-5f));
            Assert.That(BodyZoneContact.ZoneDamageMultiplier(BodyZone.Torso), Is.EqualTo(1.00f).Within(1e-5f));
            Assert.That(BodyZoneContact.ZoneDamageMultiplier(BodyZone.None), Is.EqualTo(1.00f).Within(1e-5f));
        }

        [Test]
        public void MissSentinel_HasExpectedDefaults()
        {
            var m = BodyZoneContactResult.Miss;
            Assert.That(m.Hit, Is.False);
            Assert.That(m.Graze, Is.False);
            Assert.That(m.Zone, Is.EqualTo(BodyZone.None));
            Assert.That(m.DistanceToSurfaceM, Is.EqualTo(999f));
            Assert.That(m.ClosestDistToSegmentM, Is.EqualTo(999f));
        }

        [Test]
        public void BuildDefenderCapsules_StandingDownAndLerpBoundaries()
        {
            var root = new SimVec3(2f, 1f, -3f);
            // downProgress01 = 0f overrides isDown=true -> standing!
            BodyZoneContact.BuildDefenderCapsules(root, true, out var legs, out var torso, out var head, 90f, 0f);
            Assert.That(legs.A.y, Is.EqualTo(1.05f).Within(1e-4f));
            Assert.That(legs.B.y, Is.EqualTo(1.85f).Within(1e-4f));
            Assert.That(legs.Radius, Is.EqualTo(0.22f).Within(1e-4f));
            Assert.That(torso.A.y, Is.EqualTo(1.85f).Within(1e-4f));
            Assert.That(torso.B.y, Is.EqualTo(2.42f).Within(1e-4f));
            Assert.That(torso.Radius, Is.EqualTo(0.26f).Within(1e-4f));
            Assert.That(head.A.y, Is.EqualTo(2.45f).Within(1e-4f));
            Assert.That(head.B.y, Is.EqualTo(2.72f).Within(1e-4f));
            Assert.That(head.Radius, Is.EqualTo(0.14f).Within(1e-4f));

            // Full down along +X (yaw = 90 deg) when downProgress01 < 0 uses isDown=true
            BodyZoneContact.BuildDefenderCapsules(root, true, out var dLegs, out var dTorso, out var dHead, 90f, -0.5f);
            Assert.That(dLegs.A.x, Is.EqualTo(1.35f).Within(1e-3f));
            Assert.That(dLegs.B.x, Is.EqualTo(1.85f).Within(1e-3f));
            Assert.That(dLegs.A.y, Is.EqualTo(1.22f).Within(1e-4f));
            Assert.That(dLegs.Radius, Is.EqualTo(0.20f).Within(1e-4f));
            Assert.That(dTorso.A.x, Is.EqualTo(1.90f).Within(1e-3f));
            Assert.That(dTorso.B.x, Is.EqualTo(2.35f).Within(1e-3f));
            Assert.That(dTorso.Radius, Is.EqualTo(0.24f).Within(1e-4f));
            Assert.That(dHead.A.x, Is.EqualTo(2.40f).Within(1e-3f));
            Assert.That(dHead.B.x, Is.EqualTo(2.65f).Within(1e-3f));

            // Mid-fall lerp (dp = 0.5)
            BodyZoneContact.BuildDefenderCapsules(SimVec3.Zero, false, out var mLegs, out var mTorso, out var mHead, 0f, 0.5f);
            Assert.That(mLegs.Radius, Is.EqualTo(0.21f).Within(1e-4f));
            Assert.That(mTorso.Radius, Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(mHead.B.z, Is.EqualTo(0.325f).Within(1e-3f));
            Assert.That(mHead.B.y, Is.EqualTo(0.97f).Within(1e-3f));
        }

        [Test]
        public void TestSweptWeapon_ExactHitGrazeMissBoundaries_AndContactAnchoring()
        {
            var defRoot = SimVec3.Zero;

            // Exact hit boundary: x = 0.26 -> surfDist = 0f -> Hit=true!
            var edgeHit = BodyZoneContact.TestSweptWeaponAgainstDefender(
                SimVec3.Zero, SimVec3.Zero,
                new SimVec3(0.26f, 1.15f, -0.2f), new SimVec3(0.26f, 1.15f, 0.2f),
                false, defRoot, false);
            Assert.That(edgeHit.Hit, Is.True);
            Assert.That(edgeHit.Graze, Is.False);
            Assert.That(edgeHit.ContactPoint.x, Is.EqualTo(0.26f).Within(1e-4f));

            // Exact graze boundary: x = 0.3399 -> surfDist = 0.0799f <= GrazeBandMeters -> Graze=true!
            var edgeGraze = BodyZoneContact.TestSweptWeaponAgainstDefender(
                SimVec3.Zero, SimVec3.Zero,
                new SimVec3(0.3399f, 1.15f, -0.2f), new SimVec3(0.3399f, 1.15f, 0.2f),
                false, defRoot, false);
            Assert.That(edgeGraze.Hit, Is.False);
            Assert.That(edgeGraze.Graze, Is.True);
            Assert.That(edgeGraze.ContactPoint.x, Is.EqualTo(0.16995f).Within(1e-3f));

            // Just outside graze band: x = 0.35 -> surfDist = 0.09f -> Miss
            var miss = BodyZoneContact.TestSweptWeaponAgainstDefender(
                SimVec3.Zero, SimVec3.Zero,
                new SimVec3(0.35f, 1.15f, -0.2f), new SimVec3(0.35f, 1.15f, 0.2f),
                false, defRoot, false);
            Assert.That(miss.Hit, Is.False);
            Assert.That(miss.Graze, Is.False);
            Assert.That(miss.DistanceToSurfaceM, Is.EqualTo(0.09f).Within(1e-3f));
        }

        [Test]
        public void TestSweptWeapon_HeadPriorityAndSweptSubsegments()
        {
            var defRoot = SimVec3.Zero;

            // Vertical slash piercing Head (surf=-0.04 <= -0.01) & Torso (surf=-0.16): Head wins!
            var headWin = BodyZoneContact.TestSweptWeaponAgainstDefender(
                SimVec3.Zero, SimVec3.Zero,
                new SimVec3(0.10f, 1.00f, 0f), new SimVec3(0.10f, 1.65f, 0f),
                false, defRoot, false);
            Assert.That(headWin.Hit, Is.True);
            Assert.That(headWin.Zone, Is.EqualTo(BodyZone.Head));

            // Shallow head touch (x=0.135 -> head surf=-0.005 > -0.01) vs deep torso (surf=-0.125): Torso wins!
            var torsoWin = BodyZoneContact.TestSweptWeaponAgainstDefender(
                SimVec3.Zero, SimVec3.Zero,
                new SimVec3(0.135f, 1.00f, 0f), new SimVec3(0.135f, 1.65f, 0f),
                false, defRoot, false);
            Assert.That(torsoWin.Hit, Is.True);
            Assert.That(torsoWin.Zone, Is.EqualTo(BodyZone.Torso));

            // Pure head-only hit (y=1.70, x=0.10) vs pure legs-only hit (y=0.45)
            var headOnly = BodyZoneContact.TestSweptWeaponAgainstDefender(
                SimVec3.Zero, SimVec3.Zero,
                new SimVec3(0.10f, 1.70f, -0.2f), new SimVec3(0.10f, 1.70f, 0.2f),
                false, defRoot, false);
            Assert.That(headOnly.Zone, Is.EqualTo(BodyZone.Head));

            var legsHit = BodyZoneContact.TestSweptWeaponAgainstDefender(
                SimVec3.Zero, SimVec3.Zero,
                new SimVec3(-0.3f, 0.45f, 0f), new SimVec3(0.3f, 0.45f, 0f),
                false, defRoot, false);
            Assert.That(legsHit.Zone, Is.EqualTo(BodyZone.Legs));

            // Swept tip, base, mid, and midBase-midTip paths
            var sweptTip = BodyZoneContact.TestSweptWeaponAgainstDefender(
                new SimVec3(-0.8f, 1.15f, -0.5f), new SimVec3(-0.8f, 1.15f, 0.0f),
                new SimVec3(0.8f, 1.15f, -0.5f), new SimVec3(0.8f, 1.15f, 0.0f),
                true, defRoot, false);
            Assert.That(sweptTip.Hit, Is.True);

            var sweptBase = BodyZoneContact.TestSweptWeaponAgainstDefender(
                new SimVec3(-0.8f, 0.40f, 0f), new SimVec3(-0.8f, 0.40f, 1.5f),
                new SimVec3(0.8f, 0.40f, 0f), new SimVec3(0.8f, 0.40f, 1.5f),
                true, defRoot, false);
            Assert.That(sweptBase.Hit, Is.True);
            Assert.That(sweptBase.Zone, Is.EqualTo(BodyZone.Legs));

            var sweptMid = BodyZoneContact.TestSweptWeaponAgainstDefender(
                new SimVec3(-0.7f, 1.58f, -0.8f), new SimVec3(-0.7f, 1.58f, 0.8f),
                new SimVec3(0.7f, 1.58f, -0.8f), new SimVec3(0.7f, 1.58f, 0.8f),
                true, defRoot, false);
            Assert.That(sweptMid.Hit, Is.True);
            Assert.That(sweptMid.Zone, Is.EqualTo(BodyZone.Head));

            var noPrev = BodyZoneContact.TestSweptWeaponAgainstDefender(
                new SimVec3(-0.8f, 1.15f, -0.5f), new SimVec3(-0.8f, 1.15f, 0.0f),
                new SimVec3(0.8f, 1.15f, -0.5f), new SimVec3(0.8f, 1.15f, 0.0f),
                false, defRoot, false);
            Assert.That(noPrev.Hit, Is.False);
        }

        [Test]
        public void TestProjectileSegment_RespectsExtraRadiusAndDownYaw()
        {
            var hit = BodyZoneContact.TestProjectileSegment(
                new SimVec3(0.17f, 1.70f, -1f), new SimVec3(0.17f, 1.70f, 1f),
                SimVec3.Zero, false);
            Assert.That(hit.Hit, Is.True);
            Assert.That(hit.Zone, Is.EqualTo(BodyZone.Head));

            var miss = BodyZoneContact.TestProjectileSegment(
                new SimVec3(0.19f, 1.70f, -1f), new SimVec3(0.19f, 1.70f, 1f),
                SimVec3.Zero, false, 0f, 0.04f);
            Assert.That(miss.Hit, Is.False);

            var downHit = BodyZoneContact.TestProjectileSegment(
                new SimVec3(0.55f, 0.22f, -1f), new SimVec3(0.55f, 0.22f, 1f),
                SimVec3.Zero, true, 90f, 0.04f);
            Assert.That(downHit.Hit, Is.True);
            Assert.That(downHit.Zone, Is.EqualTo(BodyZone.Head));
        }

        [Test]
        public void SegmentSegmentClosest_CoversNonOrthogonalSkewDegenerateAndClamped()
        {
            // Point-to-point
            var d0 = BodyZoneContact.SegmentSegmentClosest(
                new SimVec3(1f, 0f, 0f), new SimVec3(1f, 0f, 0f),
                new SimVec3(4f, 0f, 0f), new SimVec3(4f, 0f, 0f), out var c1, out var c2);
            Assert.That(d0, Is.EqualTo(3f).Within(1e-4f));

            // Point-to-segment (a <= eps)
            var d1 = BodyZoneContact.SegmentSegmentClosest(
                new SimVec3(2f, 3f, 0f), new SimVec3(2f, 3f, 0f),
                new SimVec3(0f, 0f, 0f), new SimVec3(4f, 0f, 0f), out c1, out c2);
            Assert.That(d1, Is.EqualTo(3f).Within(1e-4f));
            Assert.That(c2.x, Is.EqualTo(2f).Within(1e-4f));

            // Segment-to-point (e <= eps)
            var d2 = BodyZoneContact.SegmentSegmentClosest(
                new SimVec3(0f, 0f, 0f), new SimVec3(4f, 0f, 0f),
                new SimVec3(1f, 2f, 0f), new SimVec3(1f, 2f, 0f), out c1, out c2);
            Assert.That(d2, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(c1.x, Is.EqualTo(1f).Within(1e-4f));

            // Parallel segments (denom == 0)
            var dPar = BodyZoneContact.SegmentSegmentClosest(
                new SimVec3(0f, 0f, 0f), new SimVec3(2f, 0f, 0f),
                new SimVec3(0f, 2f, 0f), new SimVec3(2f, 2f, 0f), out _, out _);
            Assert.That(dPar, Is.EqualTo(2f).Within(1e-4f));

            // Non-orthogonal skew segments (b != 0, a != e) to kill denom=a*e-b*b and (b*f-c*e)/denom mutations!
            var dSkew = BodyZoneContact.SegmentSegmentClosest(
                new SimVec3(0f, 0f, 0f), new SimVec3(2f, 0f, 2f),
                new SimVec3(0f, 1f, 2f), new SimVec3(3f, 1f, 1f), out c1, out c2);
            Assert.That(dSkew, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(c1.x, Is.EqualTo(1.5f).Within(1e-3f));
            Assert.That(c1.z, Is.EqualTo(1.5f).Within(1e-3f));
            Assert.That(c2.x, Is.EqualTo(1.5f).Within(1e-3f));

            // Clamped t < 0 with non-unit a
            var dLow = BodyZoneContact.SegmentSegmentClosest(
                new SimVec3(0f, 0f, -4f), new SimVec3(4f, 0f, -2f),
                new SimVec3(1f, 0f, 0f), new SimVec3(1f, 0f, 3f), out c1, out c2);
            Assert.That(c2.z, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(c1.x, Is.EqualTo(2.4f).Within(1e-2f));
            Assert.That(dLow, Is.GreaterThan(2.0f));

            // Clamped t > 1 with non-unit a and non-zero b
            var dHigh = BodyZoneContact.SegmentSegmentClosest(
                new SimVec3(0f, 0f, 4f), new SimVec3(4f, 0f, 6f),
                new SimVec3(1f, 0f, 0f), new SimVec3(1f, 0f, 2f), out c1, out c2);
            Assert.That(c2.z, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(c1.x, Is.EqualTo(0f).Within(1e-3f));
            Assert.That(dHigh, Is.EqualTo(SimMath.Sqrt(5f)).Within(1e-3f));
        }

        [Test]
        public void TestSegmentAgainstWall_AllSlabsSwapParallelAndExactEdges()
        {
            var wall = new ArenaWall(2f, -1f, 4f, 1f, 2.5f);

            // Entering +X face
            Assert.That(BodyZoneContact.TestSegmentAgainstWall(
                new SimVec3(0f, 1f, 0f), new SimVec3(6f, 1f, 0f), in wall, out var hit), Is.True);
            Assert.That(hit.x, Is.EqualTo(2f).Within(1e-4f));

            // Entering -X face (t1 > t2 swap)
            Assert.That(BodyZoneContact.TestSegmentAgainstWall(
                new SimVec3(6f, 1f, 0f), new SimVec3(0f, 1f, 0f), in wall, out var hitRev), Is.True);
            Assert.That(hitRev.x, Is.EqualTo(4f).Within(1e-4f));

            // Entering bottom Y=0 and top Y=HeightY faces
            Assert.That(BodyZoneContact.TestSegmentAgainstWall(
                new SimVec3(3f, -1f, 0f), new SimVec3(3f, 4f, 0f), in wall, out var hitY0), Is.True);
            Assert.That(hitY0.y, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(BodyZoneContact.TestSegmentAgainstWall(
                new SimVec3(3f, 4f, 0f), new SimVec3(3f, -1f, 0f), in wall, out var hitYTop), Is.True);
            Assert.That(hitYTop.y, Is.EqualTo(2.5f).Within(1e-4f));

            // Parallel ray right on exact boundary origin == minB and origin == maxB (must return true!)
            Assert.That(BodyZoneContact.TestSegmentAgainstWall(
                new SimVec3(2f, 0f, -2f), new SimVec3(2f, 0f, 2f), in wall, out var hitEdge), Is.True);
            Assert.That(hitEdge.z, Is.EqualTo(-1f).Within(1e-4f));
            Assert.That(BodyZoneContact.TestSegmentAgainstWall(
                new SimVec3(4f, 2.5f, -2f), new SimVec3(4f, 2.5f, 2f), in wall, out _), Is.True);

            // Point segment touching exact corner (tMin == tMax) -> true
            Assert.That(BodyZoneContact.TestSegmentAgainstWall(
                new SimVec3(0f, 1f, 0f), new SimVec3(2f, 1f, 0f), in wall, out var cornerTouch), Is.True);
            Assert.That(cornerTouch.x, Is.EqualTo(2f).Within(1e-4f));

            // Parallel ray outside slab -> false
            Assert.That(BodyZoneContact.TestSegmentAgainstWall(
                new SimVec3(0f, 1f, 1.5f), new SimVec3(6f, 1f, 1.5f), in wall, out var missPt), Is.False);
            Assert.That(missPt.Magnitude, Is.EqualTo(0f));

            // Above Y and below Y -> false
            Assert.That(BodyZoneContact.TestSegmentAgainstWall(
                new SimVec3(0f, 2.6f, 0f), new SimVec3(6f, 2.6f, 0f), in wall, out _), Is.False);
            Assert.That(BodyZoneContact.TestSegmentAgainstWall(
                new SimVec3(0f, -0.1f, 0f), new SimVec3(6f, -0.1f, 0f), in wall, out _), Is.False);
        }
    }
}
