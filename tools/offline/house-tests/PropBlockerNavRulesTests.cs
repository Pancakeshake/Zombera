// Offline tests for the C3/C4 prop-blocker decisions and the C1/C2 regeneration policy. Sources are linked from
// the lab Assets tree, never copied, and none of them needs UnityEngine.

using NUnit.Framework;
using Zombera.Interiors;

namespace Zombera.HouseTests
{
    [TestFixture]
    public sealed class PropBlockerNavRulesTests
    {
        private static PropNavBlockerFacts Facts(
            float sx, float sy, float sz, float underside = 0f, int storey = 0,
            PropBlockerRect[] clearances = null)
        {
            var footprint = PropBlockerRect.AxisAligned(0f, 0f, sx, sz);
            return new PropNavBlockerFacts(true, storey, sx, sy, sz, underside,
                footprint.Grow(PropBlockerRules.AgentRadiusMeters), clearances);
        }

        [Test]
        public void AreaGate_ChairFootprint_AddsBlocker()
        {
            var action = PropBlockerRules.DecideNavBlocker(Facts(0.44f, 0.90f, 0.53f));
            Assert.That(action, Is.EqualTo(PropNavBlockerAction.AddBlocker));
        }

        [Test]
        public void AreaGate_BaseCabinetFootprint_AddsBlocker()
        {
            var action = PropBlockerRules.DecideNavBlocker(Facts(0.42f, 0.92f, 0.60f));
            Assert.That(action, Is.EqualTo(PropNavBlockerAction.AddBlocker));
        }

        [Test]
        public void HeightGate_ThinFootprint_IsStillSkipped()
        {
            Assert.That(PropBlockerRules.BlockerMinFootprintSqm, Is.EqualTo(0.20f));
            var action = PropBlockerRules.DecideNavBlocker(Facts(0.60f, 0.29f, 0.60f));
            Assert.That(action, Is.EqualTo(PropNavBlockerAction.SkipSize));
        }

        [Test]
        public void Underside_AtWallCabinetConst_SkipsWallMounted()
        {
            var action = PropBlockerRules.DecideNavBlocker(
                Facts(0.70f, 0.70f, 0.35f, PropBlockerRules.WallMountedUndersideMeters));
            Assert.That(action, Is.EqualTo(PropNavBlockerAction.SkipWallMounted));
        }

        [Test]
        public void C3Decisions_Couch_Adds()
        {
            var action = PropBlockerRules.DecideNavBlocker(Facts(1.90f, 0.85f, 0.90f));
            Assert.That(action, Is.EqualTo(PropNavBlockerAction.AddBlocker));
        }

        [Test]
        public void C3Decisions_Chair_Adds()
        {
            var action = PropBlockerRules.DecideNavBlocker(Facts(0.44f, 0.90f, 0.53f));
            Assert.That(action, Is.EqualTo(PropNavBlockerAction.AddBlocker));
        }

        [Test]
        public void C3Decisions_BaseCabinet_Adds()
        {
            var action = PropBlockerRules.DecideNavBlocker(Facts(0.42f, 0.92f, 0.60f));
            Assert.That(action, Is.EqualTo(PropNavBlockerAction.AddBlocker));
        }

        [Test]
        public void C3Decisions_WallCabinet_Skips()
        {
            var action = PropBlockerRules.DecideNavBlocker(
                Facts(0.70f, 0.70f, 0.35f, 1.5f));
            Assert.That(action, Is.EqualTo(PropNavBlockerAction.SkipWallMounted));
        }

        [Test]
        public void C3Containment_CushionInsideSofa_IsDropped()
        {
            var sofa = PropBlockerRect.AxisAligned(0f, 0f, 2.0f, 0.9f);
            var cushion = PropBlockerRect.AxisAligned(0.4f, 0f, 0.4f, 0.4f);
            Assert.That(sofa.Contains(in cushion), Is.True);
            Assert.That(PropBlockerRules.IsInsideAnyMarked(in cushion, new[] { sofa }), Is.True);
        }

        [Test]
        public void DoorKeepClear_UsesOnePointTwoMeterOpening_NotTheWholeCell()
        {
            var door = PropBlockerRect.DoorClearance(0f, 0f, 0f,
                PropBlockerRules.DoorOpeningWidthMeters);
            Assert.That(door.HalfSizeX, Is.EqualTo(0.6f).Within(0.0001f));

            var outsideRealOpening = PropBlockerRect.AxisAligned(1.05f, 0f, 0.10f, 0.30f)
                .Grow(PropBlockerRules.AgentRadiusMeters);
            Assert.That(outsideRealOpening.Overlaps(in door), Is.False,
                "a prop outside the 1.2 m opening must not be kept clear by the old 3 m cell");
        }

        [Test]
        public void Flood_BlockerAcrossDoorway_IsSealed()
        {
            var result = EvaluateWithDoorBlocker(blockDoor: true);
            Assert.That(result.IsReachable(0), Is.False,
                "the far room point must be cut off by a blocker in the doorway");
        }

        [Test]
        public void Flood_CornerBlocker_IsAccepted()
        {
            var result = EvaluateWithDoorBlocker(blockDoor: false);
            Assert.That(result.IsReachable(0), Is.True);
        }

        [Test]
        public void Flood_IsDeterministic_AndMutationChangesVerdict()
        {
            var first = EvaluateWithDoorBlocker(blockDoor: true);
            var second = EvaluateWithDoorBlocker(blockDoor: true);
            var control = EvaluateWithDoorBlocker(blockDoor: false);

            Assert.That(first.IsReachable(0), Is.EqualTo(second.IsReachable(0)));
            Assert.That(first.UnreachableCount, Is.EqualTo(second.UnreachableCount));
            Assert.That(first.IsReachable(0), Is.Not.EqualTo(control.IsReachable(0)));
        }

        private static PropReachabilityResult EvaluateWithDoorBlocker(bool blockDoor)
        {
            var bounds = new PropReachabilityBounds(0f, 0f, 4f, 4f);
            var walls = new[]
            {
                PropBlockerRect.AxisAligned(2f, 0.45f, 0.2f, 0.9f),
                PropBlockerRect.AxisAligned(2f, 3.05f, 0.2f, 1.9f),
                PropBlockerRect.AxisAligned(2f, 0f, 4f, 0.2f),
                PropBlockerRect.AxisAligned(2f, 4f, 4f, 0.2f),
                PropBlockerRect.AxisAligned(0f, 2f, 0.2f, 4f),
                PropBlockerRect.AxisAligned(4f, 2f, 0.2f, 4f),
            };
            var doors = new[]
            {
                PropBlockerRect.AxisAligned(2f, 1.5f, 0.2f, 1.2f),
            };
            var blockers = blockDoor
                ? new[] { PropBlockerRect.AxisAligned(2f, 1.5f, 0.7f, 1.2f) }
                : new[] { PropBlockerRect.AxisAligned(3.6f, 3.6f, 0.5f, 0.5f) };
            return PropReachabilityRules.Evaluate(
                in bounds, walls, doors, blockers,
                new PropReachabilityPoint(1f, 1.5f),
                new[] { new PropReachabilityPoint(3f, 1.5f) });
        }

        [Test]
        public void Seed_KnownPath_IsStable()
        {
            const string path =
                "Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete/Residential/5x4/Residential_1_Bedroom_5x4_2.prefab";
            Assert.That(HouseRegenerationPolicy.SeedFor(path), Is.EqualTo(1065530625));
        }

        [Test]
        public void Seed_BackslashPath_NormalisesToForwardSlash()
        {
            const string slash = "Assets/Test/House.prefab";
            Assert.That(HouseRegenerationPolicy.SeedFor("Assets\\Test\\House.prefab"),
                Is.EqualTo(HouseRegenerationPolicy.SeedFor(slash)));
        }

        [Test]
        public void Seed_DifferentPath_Changes()
        {
            Assert.That(HouseRegenerationPolicy.SeedFor("Assets/Test/A.prefab"),
                Is.Not.EqualTo(HouseRegenerationPolicy.SeedFor("Assets/Test/B.prefab")));
        }

        [Test]
        public void RoofCheck_RoomsWithNoRoofChildren_Fails()
        {
            Assert.That(HouseRegenerationPolicy.IsRoofMissingForRooms(true, 0), Is.True);
            Assert.That(HouseRegenerationPolicy.IsRoofMissingForRooms(true, 1), Is.False);
            Assert.That(HouseRegenerationPolicy.IsRoofMissingForRooms(false, 0), Is.False);
        }
    }
}
