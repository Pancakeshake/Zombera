// EditMode tests for canonical Track D Interior prop bindings, layout resolution,
// geometric validation (prop overlaps, door clearances, tabletop overhangs), and
// zero-alloc runtime NPC interaction socket registration/claiming.

using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Zombera.Interiors;

namespace Zombera.Tests.Interiors
{
    public sealed class InteriorPropBindingsCatalogTests
    {
        private static readonly string[] CanonicalBuildings = { "corner-shop", "house-two-storey", "clinic" };

        private static InteriorPropBindingsCatalog LoadCanonicalCatalog()
        {
            var jsonPath = Path.Combine(Application.dataPath, "Resources/Interiors/interior-prop-bindings.json");
            Assert.That(File.Exists(jsonPath), Is.True, "Canonical JSON missing at " + jsonPath);
            return InteriorPropBindingsCatalog.Parse(File.ReadAllText(jsonPath));
        }

        [TearDown]
        public void TearDown() => InteriorInteractionSocketRegistry.Clear();

        [Test]
        public void ParseCanonicalJson_LoadsAllBlueprintsPropsAndKinds()
        {
            var catalog = LoadCanonicalCatalog();

            Assert.That(catalog.SchemaVersion, Is.GreaterThanOrEqualTo(22));
            Assert.That(catalog.Props.Count, Is.GreaterThanOrEqualTo(50));
            Assert.That(catalog.InteractionKinds.Count, Is.GreaterThanOrEqualTo(9));
            Assert.That(catalog.Buildings.Count, Is.GreaterThanOrEqualTo(3));

            for (var i = 0; i < CanonicalBuildings.Length; i++)
            {
                Assert.That(catalog.TryResolveBlueprint(CanonicalBuildings[i], out var bp), Is.True, CanonicalBuildings[i]);
                Assert.That(bp.AllPlacements.Length, Is.GreaterThan(0), CanonicalBuildings[i]);
                for (var p = 0; p < bp.AllPlacements.Length; p++)
                {
                    var key = bp.AllPlacements[p].PropKey;
                    Assert.That(catalog.TryGetProp(key, out _), Is.True, "Missing prop def: " + key);
                }
            }
        }

        [Test]
        public void ResolveAllCanonicalBuildings_Produces171PropsAndAllTypedNpcSockets()
        {
            var catalog = LoadCanonicalCatalog();
            var props = new List<InteriorResolvedProp>(128);
            var sockets = new List<InteriorInteractionSocket>(16);
            var seenTypes = new HashSet<InteriorSocketType>();
            var totalProps = 0;
            var totalSockets = 0;

            for (var i = 0; i < CanonicalBuildings.Length; i++)
            {
                var id = CanonicalBuildings[i];
                Assert.That(catalog.TryResolveBlueprint(id, out var bp), Is.True);
                Assert.That(InteriorCanonicalRoomLayouts.TryGet(id, out var layout), Is.True);

                props.Clear();
                sockets.Clear();
                InteriorLayoutResolver.ResolveBuilding(
                    catalog, bp, Matrix4x4.identity, layout.RoomRects, layout.DefaultStoreyHeight,
                    i + 1, props, sockets, layout.LayoutCenterXZ);

                totalProps += props.Count;
                totalSockets += sockets.Count;
                for (var s = 0; s < sockets.Count; s++)
                    seenTypes.Add(sockets[s].SocketType);
            }

            Assert.That(totalProps, Is.EqualTo(171));
            Assert.That(totalSockets, Is.EqualTo(11));

            var requiredTypes = new[]
            {
                InteriorSocketType.BehindCounter_Clerk,
                InteriorSocketType.BehindCounter_Receptionist,
                InteriorSocketType.FrontCounter_Customer,
                InteriorSocketType.Browse_Shelf,
                InteriorSocketType.Sleep_Supine,
                InteriorSocketType.Sit_WatchTV,
                InteriorSocketType.Sit_Eat,
                InteriorSocketType.Sit_DeskWork,
                InteriorSocketType.Waiting_Seated
            };
            for (var i = 0; i < requiredTypes.Length; i++)
                Assert.That(seenTypes.Contains(requiredTypes[i]), Is.True, "Missing socket type: " + requiredTypes[i]);
        }

        [Test]
        public void ValidateAllCanonicalBuildings_ZeroOverlapsDoorBlocksOrOverhangs()
        {
            var catalog = LoadCanonicalCatalog();
            var props = new List<InteriorResolvedProp>(128);
            var sockets = new List<InteriorInteractionSocket>(16);
            var violations = new List<InteriorLayoutViolation>(16);

            for (var i = 0; i < CanonicalBuildings.Length; i++)
            {
                var id = CanonicalBuildings[i];
                Assert.That(catalog.TryResolveBlueprint(id, out var bp), Is.True);
                Assert.That(InteriorCanonicalRoomLayouts.TryGet(id, out var layout), Is.True);

                props.Clear();
                sockets.Clear();
                violations.Clear();

                InteriorLayoutResolver.ResolveBuilding(
                    catalog, bp, Matrix4x4.identity, layout.RoomRects, layout.DefaultStoreyHeight,
                    i + 1, props, sockets, layout.LayoutCenterXZ);
                InteriorLayoutValidator.Validate(props, layout.DoorExclusions, violations);

                Assert.That(violations.Count, Is.EqualTo(0),
                    id + " had " + violations.Count + " layout violations" +
                    (violations.Count > 0 ? $" (first: {violations[0].Kind} {violations[0].PropId} vs {violations[0].OtherId} mag={violations[0].Magnitude:F3})" : string.Empty));
            }
        }

        [Test]
        public void SocketRegistry_ClaimsReleasesAndFiltersByBuildingAndType()
        {
            var catalog = LoadCanonicalCatalog();
            var props = new List<InteriorResolvedProp>(128);
            var sockets = new List<InteriorInteractionSocket>(16);
            var buffer = new List<InteriorInteractionSocket>(16);

            for (var i = 0; i < CanonicalBuildings.Length; i++)
            {
                var id = CanonicalBuildings[i];
                catalog.TryResolveBlueprint(id, out var bp);
                InteriorCanonicalRoomLayouts.TryGet(id, out var layout);
                props.Clear();
                sockets.Clear();
                InteriorLayoutResolver.ResolveBuilding(
                    catalog, bp, Matrix4x4.Translate(new Vector3(i * 40f, 0f, 0f)),
                    layout.RoomRects, layout.DefaultStoreyHeight, 100 + i, props, sockets, layout.LayoutCenterXZ);
                InteriorInteractionSocketRegistry.RegisterBuilding(100 + i, sockets);
            }

            Assert.That(InteriorInteractionSocketRegistry.RegisteredBuildingCount, Is.EqualTo(3));
            Assert.That(InteriorInteractionSocketRegistry.TotalSocketCount, Is.EqualTo(11));

            var claimed = InteriorInteractionSocketRegistry.TryClaimNearestSocket(
                new Vector3(40f, 0f, 0f), InteriorSocketType.Sit_WatchTV, agentId: 77, maxDistance: 50f, out var tvSocket);
            Assert.That(claimed, Is.True);
            Assert.That(tvSocket.BuildingId, Is.EqualTo("house-two-storey"));
            Assert.That(InteriorInteractionSocketRegistry.ClaimedSocketCount, Is.EqualTo(1));

            var contested = InteriorInteractionSocketRegistry.TryClaimNearestSocket(
                tvSocket.Position, InteriorSocketType.Sit_WatchTV, agentId: 88, maxDistance: 50f, out _);
            Assert.That(contested, Is.False);

            Assert.That(InteriorInteractionSocketRegistry.GetSocketsInBuilding(102, buffer), Is.EqualTo(5));
            Assert.That(InteriorInteractionSocketRegistry.ReleaseAllForAgent(77), Is.EqualTo(1));
            Assert.That(InteriorInteractionSocketRegistry.ClaimedSocketCount, Is.EqualTo(0));

            InteriorInteractionSocketRegistry.UnregisterBuilding(102);
            Assert.That(InteriorInteractionSocketRegistry.TotalSocketCount, Is.EqualTo(6));
        }

        [Test]
        public void TryResolveBlueprint_MatchesExactAndUnityArchetypeAliases()
        {
            var catalog = LoadCanonicalCatalog();

            Assert.That(catalog.TryResolveBlueprint("Commercial_Corner_Shop_01", out var shop), Is.True);
            Assert.That(shop.BuildingId, Is.EqualTo("corner-shop"));

            Assert.That(catalog.TryResolveBlueprint("Residential_Suburban_TwoStorey_02", out var house), Is.True);
            Assert.That(house.BuildingId, Is.EqualTo("house-two-storey"));

            Assert.That(catalog.TryResolveBlueprint("Medical_Clinic_Main", out var clinic), Is.True);
            Assert.That(clinic.BuildingId, Is.EqualTo("clinic"));
        }

        [Test]
        public void BuildRoomRectsAndDoorsFromHousePlanData_ProducesExpectedBounds()
        {
            var plan = HousePlanData.Create(width: 4, depth: 3, storeyCount: 1, cellSize: 2f, storeyHeight: 3f);
            plan.rooms = new[] { new HouseRoom { name = "l0_living", storey = 0 } };
            plan.occupied[plan.CellIndex(0, 1, 1)] = 1;
            plan.roomAt[plan.CellIndex(0, 1, 1)] = 0;
            plan.occupied[plan.CellIndex(0, 2, 1)] = 1;
            plan.roomAt[plan.CellIndex(0, 2, 1)] = 0;
            plan.doors = new[]
            {
                new HouseDoorRecord { storey = 0, vertical = false, line = 1, span = 1, isFront = true }
            };

            var rects = InteriorCanonicalRoomLayouts.BuildRoomRectsFromPlan(plan);
            var doors = InteriorCanonicalRoomLayouts.BuildDoorExclusionsFromPlan(plan);

            Assert.That(rects.TryGetValue("l0_living", out var living), Is.True);
            Assert.That(living.Length, Is.EqualTo(1));
            Assert.That(living[0].xMin, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(living[0].xMax, Is.EqualTo(6f).Within(1e-4f));
            Assert.That(living[0].yMin, Is.EqualTo(2f).Within(1e-4f));
            Assert.That(living[0].yMax, Is.EqualTo(4f).Within(1e-4f));
            Assert.That(doors.Count, Is.EqualTo(1));
            Assert.That(doors[0].Label, Is.EqualTo("front_door"));
        }
    }
}
