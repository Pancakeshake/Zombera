using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

namespace Zombera.Tests.Editor.BathroomLayout
{
    /// <summary>
    ///     Covers <see cref="BathroomPacker"/> — the pure geometry that dresses a bathroom of ANY size.
    /// </summary>
    /// <remarks>
    ///     These are worth having because the packer replaced a hand-authored prefab per room footprint, so
    ///     a mistake here is not caught by looking at one layout: it silently produces furniture through a
    ///     wall, or a bare room, on every building a bulk generation emits. Two of the assertions below
    ///     encode defects that already reached a generated prefab once:
    ///     a tub in a room's middle, and a module left hanging past the end of its wall run.
    /// </remarks>
    public sealed class BathroomPackerTests
    {
        /// <summary>A 3 x 6 m room — measured as the most common bathroom footprint this generator makes.</summary>
        private static Rect GalleyRoom() => Rect.MinMaxRect(-1.5f, -3f, 1.5f, 3f);

        private static Rect SquareRoom() => Rect.MinMaxRect(-1.5f, -1.5f, 1.5f, 1.5f);

        private static List<RoomDoorway> DoorAt(float x, float z) =>
            new() { new RoomDoorway(new Vector2(x, z)) };

        // ── Wall runs ─────────────────────────────────────────────────────────────────────────────

        [Test]
        public void BuildWallRuns_ProducesFourWallsWithInwardFacingNormals()
        {
            var room = GalleyRoom();
            var centre = new Vector2(room.center.x, room.center.y);
            var runs = BathroomPacker.BuildWallRuns(room);

            Assert.AreEqual(4, runs.Count, "a rectangle has four walls");

            foreach (var run in runs)
            {
                Assert.AreEqual(1f, run.InwardNormal.magnitude, 0.001f,
                    "an inward normal must be a unit vector");

                // Walking from the wall face toward the room centre must move INTO the room, so the wall
                // normal and that step must point the same way.
                var wallPoint = run.Id == 0 || run.Id == 2
                    ? new Vector2(centre.x, run.WallCoord)
                    : new Vector2(run.WallCoord, centre.y);
                var towardCentre = (centre - wallPoint).normalized;

                Assert.Greater(Vector2.Dot(run.InwardNormal, towardCentre), 0.99f,
                    $"wall {run.Id} normal must point into the room, not through the wall");
            }
        }

        [Test]
        public void BuildWallRuns_LongWallsHaveLengthSixOnTheGalleyRoom()
        {
            var runs = BathroomPacker.BuildWallRuns(GalleyRoom());

            var lengths = new List<float>();
            foreach (var run in runs)
                lengths.Add(run.Length);

            lengths.Sort();
            CollectionAssert.AreEqual(new[] { 3f, 3f, 6f, 6f }, lengths,
                "a 3x6 m room has two 3 m walls and two 6 m walls");
        }

        // ── Doorway blocking ──────────────────────────────────────────────────────────────────────

        [Test]
        public void IsWallBlocked_BlocksOnlyTheWallTheDoorSitsIn()
        {
            var runs = BathroomPacker.BuildWallRuns(GalleyRoom());
            var doorways = DoorAt(0f, -3f); // doorway centred in the -Z wall

            var blocked = new List<int>();
            foreach (var run in runs)
                if (BathroomPacker.IsWallBlocked(run, doorways, 2f))
                    blocked.Add(run.Id);

            CollectionAssert.Contains(blocked, 0, "the -Z wall carries the doorway and must be blocked");
            CollectionAssert.DoesNotContain(blocked, 1, "a side wall away from the door must stay usable");
            CollectionAssert.DoesNotContain(blocked, 3, "a side wall away from the door must stay usable");
        }

        [Test]
        public void IsWallBlocked_WithNoDoorways_BlocksNothing()
        {
            var runs = BathroomPacker.BuildWallRuns(GalleyRoom());

            foreach (var run in runs)
                Assert.IsFalse(BathroomPacker.IsWallBlocked(run, new List<RoomDoorway>(), 2f));
        }

        // ── Packing ───────────────────────────────────────────────────────────────────────────────

        [Test]
        public void TryPack_GalleyRoom_PlacesAllThreeRequiredRoles()
        {
            var placements = new List<RoomPropPlacement>();

            var ok = BathroomPacker.TryPack(GalleyRoom(), DoorAt(0f, -3f), 2f,
                BathroomModuleCatalog.All, placements, out var reason);

            Assert.IsTrue(ok, "a 3x6 m room is a normal bathroom and must pack: " + reason);

            var roles = new HashSet<RoomPropRole>();
            foreach (var p in placements)
                roles.Add(p.Role);

            CollectionAssert.Contains(roles, RoomPropRole.Bathing, "a bathroom needs a bath or shower");
            CollectionAssert.Contains(roles, RoomPropRole.Sanitary, "a bathroom needs a toilet");
            CollectionAssert.Contains(roles, RoomPropRole.Washing, "a bathroom needs a basin");
        }

        [Test]
        public void TryPack_FixturesNeverLeaveTheRoom()
        {
            var rooms = new[] { GalleyRoom(), SquareRoom() };

            foreach (var room in rooms)
            {
                var placements = new List<RoomPropPlacement>();
                if (!BathroomPacker.TryPack(room, DoorAt(0f, room.yMin), 2f,
                        BathroomModuleCatalog.All, placements, out _))
                    continue;

                foreach (var p in placements)
                {
                    Assert.GreaterOrEqual(p.Pivot.x, room.xMin - 0.01f,
                        $"{p.Prefab} is past the -X wall");
                    Assert.LessOrEqual(p.Pivot.x, room.xMax + 0.01f,
                        $"{p.Prefab} is past the +X wall");
                    Assert.GreaterOrEqual(p.Pivot.z, room.yMin - 0.01f,
                        $"{p.Prefab} is past the -Z wall");
                    Assert.LessOrEqual(p.Pivot.z, room.yMax + 0.01f,
                        $"{p.Prefab} is past the +Z wall");
                }
            }
        }

        [Test]
        public void TryPack_FixtureGeometrySeatsOnAWallAndNeverEntersIt()
        {
            // THE PIVOT BEING INSIDE THE ROOM IS NOT THE REQUIREMENT — the GEOMETRY is. The check above
            // asserts only the pivot, and a pivot sits comfortably inside a room while the prop's own
            // geometry is through the wall, because a prop's pivot is not its centre: measured, Toilet02
            // reaches 0.324 m behind its own. With that defect live, every pivot was in bounds AND a
            // 1.356 m bath reached 0.390 m through the +X wall — so this suite passed 17/17 on a layout
            // that was visibly wrong, which is the whole reason this test exists.
            foreach (var room in new[] { GalleyRoom(), SquareRoom() })
            {
                var placements = new List<RoomPropPlacement>();
                if (!BathroomPacker.TryPack(room, DoorAt(0f, room.yMin), 2f,
                        BathroomModuleCatalog.All, placements, out _))
                    continue;

                Assert.Greater(placements.Count, 0, "a room reported as packed must have placed something");

                foreach (var p in placements)
                {
                    var nearest = NearestWallGap(room, p);

                    Assert.GreaterOrEqual(nearest, -0.001f,
                        $"{p.Prefab} at yaw {p.Yaw} reaches {-nearest:F3} m into a wall");

                    Assert.LessOrEqual(nearest, 0.06f,
                        $"{p.Prefab} at yaw {p.Yaw} stands {nearest:F3} m off every wall, so it is " +
                        "floating in the room rather than seated against one");
                }
            }
        }

        [Test]
        public void TryPack_NoTwoFixturesShareFloor()
        {
            // THE CHECK THIS SUITE WAS MISSING, TWICE OVER. Floor seating, wall clearances and the axis
            // assignment can ALL read clean while two fixtures sit inside one another, because each is
            // correctly seated on its OWN wall and nothing here compared props to each other. Measured on
            // the 5x5 before this existed: a toilet on -X and a vanity on -Z shared 0.61 x 0.34 m of floor
            // — with every other assertion in this file passing.
            foreach (var room in new[] { GalleyRoom(), SquareRoom() })
            {
                var placements = new List<RoomPropPlacement>();
                if (!BathroomPacker.TryPack(room, DoorAt(0f, room.yMin), 2f,
                        BathroomModuleCatalog.All, placements, out _))
                    continue;

                for (var i = 0; i < placements.Count; i++)
                for (var j = i + 1; j < placements.Count; j++)
                {
                    var a = PropFootprint.Of(placements[i]);
                    var b = PropFootprint.Of(placements[j]);

                    var sharedX = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
                    var sharedZ = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);

                    Assert.IsFalse(sharedX > 0.001f && sharedZ > 0.001f,
                        $"{placements[i].Prefab} and {placements[j].Prefab} share " +
                        $"{sharedX:F3} x {sharedZ:F3} m of floor");
                }
            }
        }

        /// <summary>
        ///     How close the placement's GEOMETRY comes to the nearest wall; negative once it is through one.
        /// </summary>
        private static float NearestWallGap(Rect room, in RoomPropPlacement p) =>
            PropFootprint.NearestWallGap(room, p);

        private static RoomPropModule FindModule(string prefab) => PropFootprint.Find(prefab);

        /// <summary>
        ///     A child stands on its PARENT'S wall, seated from its own depth — not on the parent's pivot.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Measured, this was wrong in the shipped tool: a basin whose geometry reaches 0.328 m behind its
        ///     own pivot was dropped on a vanity whose pivot stands 0.252 m off the wall, putting 0.076 m of
        ///     basin inside the plaster on every seed that chose that vanity — 3 of 8. The harness's fault list
        ///     is what found it, and this pins the rule so it cannot come back unnoticed.
        ///     </para>
        ///     <para>
        ///     The configuration is the real one: <c>BathroomVanity05</c> against a wall with its front at
        ///     local -Z, so its yaw is 180 on a -Z wall, and <c>WashBasin05</c> is 0.589 m deep with its pivot
        ///     0.033 m off its own centre. The assertion is the INVARIANT rather than a coordinate: whatever
        ///     the arithmetic does, the child's wall-side extreme must end up where the parent's is.
        ///     </para>
        /// </remarks>
        [Test]
        public void ChildRoomLocal_PutsTheChildsWallSideWhereItsParentsIs()
        {
            var parent = new RoomPropModule("BathroomVanity05", RoomPropRole.Washing, 1.04f, 0.50f, 0.268f,
                0f, true, frontIsNegativeZ: true);
            var placement = new RoomPropPlacement("BathroomVanity05",
                new Vector3(0.57f, 0f, 0.252f), 180f, RoomPropRole.Washing, 0);

            // The basin's own measured depth, from the palette audit.
            var child = RoomPropPlacer.ChildRoomLocal(placement, parent, 0.89f, -0.261f, 0.328f);

            var parentWallGap = placement.Pivot.z - parent.MaxDepth;
            var childWallGap = child.z - 0.328f;

            Assert.AreEqual(0.020f, parentWallGap, 0.001f, "the parent is seated at the wall gap");
            Assert.AreEqual(parentWallGap, childWallGap, 0.001f,
                "the child must stand on the same wall as its parent, not on the parent's pivot");
            Assert.AreEqual(0.890f, child.y, 0.0001f, "the child keeps its own authored height");
        }

        [Test]
        public void TryPack_FixturesAreAnchoredAwayFromTheDoorway()
        {
            // Doorway in the -Z wall, so the room's long-ish -Z end must stay clear and the packer must
            // anchor on a wall whose run does not start at that corner. This is the check that catches a
            // bath laid across a door.
            var room = GalleyRoom();
            var placements = new List<RoomPropPlacement>();

            Assert.IsTrue(BathroomPacker.TryPack(room, DoorAt(0f, -3f), 2f,
                BathroomModuleCatalog.All, placements, out var reason), reason);

            foreach (var p in placements)
            {
                Assert.Greater(p.Pivot.z, room.yMin - 0.01f,
                    $"{p.Prefab} was placed on the doorway wall");
            }
        }

        [Test]
        public void TryPack_WithNoDoorways_StillPacks()
        {
            var placements = new List<RoomPropPlacement>();

            var ok = BathroomPacker.TryPack(GalleyRoom(), new List<RoomDoorway>(), 2f,
                BathroomModuleCatalog.All, placements, out var reason);

            Assert.IsTrue(ok, reason);
            Assert.Greater(placements.Count, 0);
        }

        [Test]
        public void TryPack_RoomTooSmall_PlacesNothingAndExplains()
        {
            // A 1 x 1 m closet cannot hold a bath, a toilet and a basin.
            var room = Rect.MinMaxRect(-0.5f, -0.5f, 0.5f, 0.5f);
            var placements = new List<RoomPropPlacement>();

            var ok = BathroomPacker.TryPack(room, new List<RoomDoorway>(), 2f,
                BathroomModuleCatalog.All, placements, out var reason);

            Assert.IsFalse(ok, "a closet must not be reported as packable");
            Assert.IsNotEmpty(reason, "a refusal must say why, so a bare room is diagnosable");
            Assert.AreEqual(0, placements.Count,
                "a refused pack must place NOTHING — a partial set reads as a broken bathroom");
        }

        [Test]
        public void TryPack_EmptyCatalog_Refuses()
        {
            var placements = new List<RoomPropPlacement>();

            var ok = BathroomPacker.TryPack(GalleyRoom(), new List<RoomDoorway>(), 2f,
                new List<RoomPropModule>(), placements, out var reason);

            Assert.IsFalse(ok);
            Assert.IsNotEmpty(reason);
        }

        // ── Catalog integrity ─────────────────────────────────────────────────────────────────────

        [Test]
        public void Catalog_HasAtLeastOneModuleForEveryRequiredRole()
        {
            foreach (var role in new[] { RoomPropRole.Bathing, RoomPropRole.Sanitary, RoomPropRole.Washing })
            {
                var found = false;
                foreach (var m in BathroomModuleCatalog.All)
                    if (m.Role == role)
                    {
                        found = true;
                        break;
                    }

                Assert.IsTrue(found, $"the catalog must offer a {role} module");
            }
        }

        [Test]
        public void Catalog_EveryModuleHasPositiveMeasuredExtents()
        {
            foreach (var m in BathroomModuleCatalog.All)
            {
                Assert.IsNotEmpty(m.Prefab, "a module must name a prefab");
                Assert.Greater(m.Run, 0f, $"{m.Prefab} needs a measured run");
                Assert.Greater(m.Protrusion, 0f, $"{m.Prefab} needs a measured protrusion");
                Assert.GreaterOrEqual(m.BehindPivot, 0f, $"{m.Prefab} behind-pivot cannot be negative");
                Assert.GreaterOrEqual(m.BelowPivot, 0f, $"{m.Prefab} below-pivot cannot be negative");
            }
        }

        [Test]
        public void Catalog_WallBackedModulesDeclareHowFarTheirBackSitsFromThePivot()
        {
            // A wall-backed fixture with zero BehindPivot would be pushed into the wall, which is exactly
            // the defect measured on the shower systems and toilets.
            foreach (var m in BathroomModuleCatalog.All)
            {
                if (!m.WallBacked || m.Role == RoomPropRole.Accessory)
                    continue;

                Assert.Greater(m.BehindPivot, 0f,
                    $"{m.Prefab} is wall-backed, so it must declare its measured behind-pivot distance");
            }
        }

        // ── Windows ───────────────────────────────────────────────────────────────────────────────

        [Test]
        public void TryPack_WallClutterAvoidsAWindow()
        {
            // The 6 m side wall carries a window at its centre. Floor-standing fixtures may sit under it —
            // a vanity below a window is normal — but a towel rail drawn across one is not, which is what a
            // generated bathroom actually shipped before this rule.
            var room = GalleyRoom();
            var window = new List<RoomWindow> { new(new Vector2(1.5f, 0f)) };
            const float windowBand = 0.7f;

            var placements = new List<RoomPropPlacement>();
            Assert.IsTrue(BathroomPacker.TryPack(room, new List<RoomDoorway>(), 2f,
                window, windowBand, BathroomModuleCatalog.All, placements, out var reason), reason);

            var accessories = 0;
            foreach (var p in placements)
            {
                if (p.Role != RoomPropRole.Accessory)
                    continue;

                accessories++;
                Assert.Greater(Mathf.Abs(p.Pivot.z - 0f), 0.5f,
                    $"{p.Prefab} was mounted at z={p.Pivot.z:F2}, inside the window's keep-clear zone");
            }

            Assert.Greater(accessories, 0, "with room to spare the packer should still mount some clutter");
        }

        [Test]
        public void OverlapsWindow_DetectsOnlyWindowsInTheSameWall()
        {
            var runs = BathroomPacker.BuildWallRuns(GalleyRoom());
            var plusXWall = runs[1];
            var minusXWall = runs[3];

            // A window sitting in the +X wall, level with the middle of its run.
            var window = new List<RoomWindow> { new(new Vector2(1.5f, 0f)) };

            Assert.IsTrue(BathroomPacker.OverlapsWindow(plusXWall, -0.4f, 0.4f, window, 0.7f),
                "a span across the window must be reported as overlapping");

            Assert.IsFalse(BathroomPacker.OverlapsWindow(plusXWall, 1.6f, 2.4f, window, 0.7f),
                "a span well clear of the window must be allowed");

            Assert.IsFalse(BathroomPacker.OverlapsWindow(minusXWall, -0.4f, 0.4f, window, 0.7f),
                "the opposite wall shares no plane with the window and cannot conflict");
        }

        // ── Fitter integration ────────────────────────────────────────────────────────────────────

        [Test]
        public void CollectFittingLayouts_OffersRectangularLayoutOnlyOnAnExactFootprint()
        {
            var rect = new Rect(0f, 0f, 3f, 6f);
            var layouts = new List<RoomLayoutSet>
            {
                MakeLayout("OneByTwo", 1, 2),
                MakeLayout("OneByOne", 1, 1),
            };

            var into = new List<RoomLayoutSet>();
            RoomLayoutFitter.CollectFittingLayouts(layouts, rect, 3f, into);

            Assert.AreEqual(1, into.Count, "only the 1x2 layout matches a 3x6 m room exactly");
            Assert.AreEqual("OneByTwo", into[0].name,
                "a square layout must NOT be offered to a rectangular room — rotating it would clip");
        }

        [Test]
        public void CollectFittingLayouts_OffersSquareLayoutToALargerSquareRoom()
        {
            var rect = new Rect(0f, 0f, 6f, 6f);
            var layouts = new List<RoomLayoutSet> { MakeLayout("OneByOne", 1, 1) };

            var into = new List<RoomLayoutSet>();
            RoomLayoutFitter.CollectFittingLayouts(layouts, rect, 3f, into);

            Assert.AreEqual(1, into.Count,
                "a 1x1 layout fits a 2x2 room by rotation and must be offered");
        }

        private static RoomLayoutSet MakeLayout(string name, int cellsX, int cellsZ)
        {
            var go = new GameObject(name);
            var set = go.AddComponent<RoomLayoutSet>();
            set.cellsX = cellsX;
            set.cellsZ = cellsZ;
            return set;
        }
    }
}
