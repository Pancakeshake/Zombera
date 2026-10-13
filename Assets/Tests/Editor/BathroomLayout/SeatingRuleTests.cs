using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Editor;

namespace Zombera.Tests.Editor.BathroomLayout
{
    /// <summary>
    ///     Covers the SEATING RULE: all furniture stands on the floor with its back against a wall, except the
    ///     three free-standing cases — a lounge, a kitchen island, and the anchor of a seat group, which is a
    ///     dining table with its chairs arranged around it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     PURE GEOMETRY, NO SCENE, like the randomisation suite next door: every test packs a room through
    ///     <see cref="RoomPropPlacer.TryPack"/> and reads the poses back, so the whole file costs milliseconds.
    ///     </para>
    ///     <para>
    ///     EVERY EXPECTATION IS ON THE GEOMETRY, NEVER THE PIVOT. A pivot stays inside a room while the prop's
    ///     body is through the wall, and stays centred while the body is off-centre by half the author's own
    ///     offset — which is not hypothetical here, because the rule being tested is about where a prop's
    ///     BODY ends up. The measured run x depth rectangle, rotated by the yaw, is the only thing these tests
    ///     look at.
    ///     </para>
    /// </remarks>
    public sealed class SeatingRuleTests
    {
        /// <summary>How far a wall-backed prop's geometry may sit off the wall and still count as against it.</summary>
        private const float TouchGap = 0.060f;

        private const float Epsilon = 0.002f;

        // ── The rule's main clause ──────────────────────────────────────────────────────────────────

        /// <summary>A fixture role still backs onto a wall, at floor level.</summary>
        [Test]
        public void A_FixtureRole_IsSeatedOnAWallAndOnTheFloor()
        {
            var catalog = new List<RoomPropModule>
            {
                WallFixture("Bath01", RoomPropRole.Bathing, 1.70f, 0.70f),
                WallFixture("Toilet01", RoomPropRole.Sanitary, 0.40f, 0.70f),
            };

            var placed = Pack(catalog, new[] { RoomPropRole.Bathing, RoomPropRole.Sanitary }, 3.0f, 6.0f);

            Assert.That(placed, Has.Count.EqualTo(2), "both fixtures should have been seated");

            foreach (var p in placed)
            {
                var module = Find(catalog, p.Prefab);
                var room = Room;
                var gap = NearestWallGap(p, module, room);

                Assert.That(p.Pivot.y, Is.EqualTo(0f).Within(Epsilon), $"{p.Prefab} is not on the floor");
                Assert.That(gap, Is.InRange(-Epsilon, TouchGap),
                    $"{p.Prefab} is not against a wall (gap {gap:F3})");
            }
        }

        /// <summary>
        ///     A dining table is free-standing BY REQUEST — it is the anchor a seat group is arranged around, not
        ///     a prop whose data says so.
        /// </summary>
        [Test]
        public void A_SeatGroupAnchor_OwnsNoWallAndIsCentredOnTheFloor()
        {
            var table = Table("Table11", 1.90f, 0.90f);
            var catalog = new List<RoomPropModule> { table };

            var placed = Pack(catalog, new[] { RoomPropRole.Table }, 5.9f, 5.8f,
                RoomPropRole.Seating, RoomPropRole.Table);

            Assert.That(placed, Has.Count.EqualTo(1), "the table should have been placed");

            var footprint = FootprintOf(placed[0], table);

            Assert.That(placed[0].Pivot.y, Is.EqualTo(0f).Within(Epsilon), "the table is not on the floor");
            Assert.That(footprint.center.x, Is.EqualTo(2.95f).Within(Epsilon), "not centred across the room");
            Assert.That(footprint.center.y, Is.EqualTo(2.90f).Within(Epsilon), "not centred along the room");
            Assert.That(NearestWallGap(placed[0], table, Room), Is.GreaterThan(1f),
                "the table is still against a wall");
        }

        /// <summary>
        ///     A table's own LIVING-ROOM case is the control for the test above: the same role, with no group
        ///     asked for, must stay on a wall.
        /// </summary>
        [Test]
        public void A_TableWithNoSeatGroup_StaysOnAWall()
        {
            var table = Table("Table40", 1.20f, 0.60f);
            var catalog = new List<RoomPropModule> { table };

            var placed = Pack(catalog, new[] { RoomPropRole.Table }, 5.8f, 8.8f);

            Assert.That(placed, Has.Count.EqualTo(1));
            Assert.That(NearestWallGap(placed[0], table, Room), Is.InRange(-Epsilon, TouchGap),
                "a table that is not a group anchor belongs against a wall");
        }

        /// <summary>A lounge stands clear of the walls, by its role's own default.</summary>
        [Test]
        public void A_Lounge_StandsClearOfTheWalls()
        {
            var sofa = FreeFixture("Sofa01", RoomPropRole.Seating, 2.00f, 0.90f);
            var catalog = new List<RoomPropModule> { sofa };

            var placed = Pack(catalog, new[] { RoomPropRole.Seating }, 5.8f, 8.8f);

            Assert.That(placed, Has.Count.EqualTo(1));
            Assert.That(placed[0].Pivot.y, Is.EqualTo(0f).Within(Epsilon), "the sofa is not on the floor");
            Assert.That(NearestWallGap(placed[0], sofa, Room), Is.GreaterThan(1f),
                "the sofa is against a wall");
        }

        /// <summary>A kitchen island is free-standing by ROLE, with no seat group involved.</summary>
        [Test]
        public void A_KitchenIsland_StandsClearOfTheWallsWhileItsCounterRunDoesNot()
        {
            var island = FreeFixture("Island01", RoomPropRole.Island, 2.00f, 0.90f);
            var run = WallFixture("CabinetA01", RoomPropRole.Counter, 1.20f, 0.60f);
            var catalog = new List<RoomPropModule> { island, run };

            var placed = Pack(catalog, new[] { RoomPropRole.Counter, RoomPropRole.Island }, 5.9f, 5.9f);

            Assert.That(placed, Has.Count.EqualTo(2));

            foreach (var p in placed)
            {
                var gap = NearestWallGap(p, Find(catalog, p.Prefab), Room);

                if (p.Prefab == "Island01")
                    Assert.That(gap, Is.GreaterThan(0.5f), "the island is against a wall");
                else
                    Assert.That(gap, Is.InRange(-Epsilon, TouchGap), "the counter run left its wall");
            }
        }

        /// <summary>
        ///     The flag is per ENTRY, not per role: a counter stool is <c>Seating</c> by name and belongs at a
        ///     wall, so clearing its flag must override the role's default.
        /// </summary>
        [Test]
        public void A_SeatingEntryWithTheFlagCleared_StaysOnAWall()
        {
            var stool = new RoomPropModule("Stool01", RoomPropRole.Seating, 0.45f, 0.45f, 0.225f, 0f, true, 0f,
                null, -0.225f, 0.225f, -0.225f, 0.225f, false, false);

            var catalog = new List<RoomPropModule> { stool };
            var placed = Pack(catalog, new[] { RoomPropRole.Seating }, 3.0f, 3.0f);

            Assert.That(placed, Has.Count.EqualTo(1));
            Assert.That(NearestWallGap(placed[0], stool, Room), Is.InRange(-Epsilon, TouchGap),
                "an entry whose free-standing flag is cleared must keep its wall");
        }

        /// <summary>
        ///     A free-standing prop's GEOMETRY is centred, not its pivot.
        /// </summary>
        /// <remarks>
        ///     THE DEFECT THIS PINS. A prop's pivot sits wherever its author put it — measured in this project,
        ///     <c>BathTub06</c>'s pivot is 0.512 m from one edge and 0.688 m from the other. Centring the PIVOT
        ///     therefore puts the piece visibly off centre by half that difference while every clearance check
        ///     still reads clean, so the only way to catch it is to measure the box the geometry occupies.
        /// </remarks>
        [Test]
        public void A_FreeStandingPropsGeometryIsCentred_NotItsPivot()
        {
            // Deliberately lopsided about its own pivot: 0.20 m behind and 0.60 m ahead on the run.
            var bench = new RoomPropModule("Bench01", RoomPropRole.Island, 0.80f, 0.60f, 0.10f, 0f, true, 0f,
                null, -0.20f, 0.60f, -0.10f, 0.50f, false, true);

            var catalog = new List<RoomPropModule> { bench };
            var placed = Pack(catalog, new[] { RoomPropRole.Island }, 6.0f, 4.0f);

            Assert.That(placed, Has.Count.EqualTo(1));

            var footprint = FootprintOf(placed[0], bench);

            Assert.That(footprint.center.x, Is.EqualTo(3.0f).Within(Epsilon),
                "the geometry is not centred across the room - the pivot was centred instead");
            Assert.That(footprint.center.y, Is.EqualTo(2.0f).Within(Epsilon),
                "the geometry is not centred along the room - the pivot was centred instead");
        }

        // ── The seat count ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        ///     The count comes from the chair's own width, and the chairs it asks for always fit at the gap.
        /// </summary>
        /// <remarks>
        ///     THE OLD RULE ASKED FOR CHAIRS IT COULD NOT SEAT. It was a lookup on the table's run alone, and the
        ///     seats were then spread evenly, so a table whose run did not divide by that count overlapped its
        ///     neighbours and the clash test dropped them — measured on a 1.000 m table, 2 of 4 chairs silently
        ///     discarded. The identity asserted here is the fix: whatever is asked for must fit.
        /// </remarks>
        [Test]
        public void SeatsPerSide_NeverAsksForMoreChairsThanTheRunHolds()
        {
            const float Chair = 0.496f;
            const float Gap = 0.10f;

            foreach (var run in new[] { 0.40f, 0.80f, 1.00f, 1.198f, 1.45f, 1.80f, 1.90f, 2.40f, 4.00f })
            {
                var perSide = RoomPropPlacer.SeatsPerSide(run, Chair, Gap);

                Assert.That(perSide, Is.GreaterThanOrEqualTo(0));

                if (perSide == 0)
                {
                    Assert.That(run, Is.LessThan(Chair), $"a {run:F3} m run refused a chair it could hold");
                    continue;
                }

                var span = perSide * Chair + (perSide - 1) * Gap;
                Assert.That(span, Is.LessThanOrEqualTo(run + Epsilon),
                    $"a {run:F3} m run was asked for {perSide} chair(s) needing {span:F3} m");
            }
        }

        /// <summary>
        ///     A table seats every chair its width allows, and puts none of them on a wall.
        /// </summary>
        [Test]
        public void A_DiningSet_SeatsEveryChairTheTableAllows_NoneOnAWall()
        {
            var table = Table("Table11", 1.198f, 0.74f);
            var chair = FreeFixture("Chair04", RoomPropRole.Seating, 0.496f, 0.50f);
            var catalog = new List<RoomPropModule> { table, chair };

            var placed = Pack(catalog, new[] { RoomPropRole.Table }, 5.9f, 5.8f,
                RoomPropRole.Seating, RoomPropRole.Table);

            var chairs = 0;
            foreach (var p in placed)
            {
                if (p.Role != RoomPropRole.Seating)
                    continue;

                chairs++;
                Assert.That(NearestWallGap(p, chair, Room), Is.GreaterThan(TouchGap),
                    "a chair was pushed onto a wall");
            }

            var expected = 2 * RoomPropPlacer.SeatsPerSide(1.198f, 0.496f, 0.10f);

            Assert.That(expected, Is.GreaterThan(0), "the table should seat at least one chair per side");
            Assert.That(chairs, Is.EqualTo(expected),
                $"the table allows {expected} chair(s) but {chairs} were placed - seats are being dropped");
        }

        // ── Helpers ─────────────────────────────────────────────────────────────────────────────────

        /// <summary>The room every test packs into, in room-local XZ with the origin at the corner.</summary>
        private static Rect Room;

        private static RoomPlacementRequest Request(float width, float depth,
            RoomPropRole seatRole = default, RoomPropRole seatAnchorRole = default)
        {
            Room = new Rect(0f, 0f, width, depth);

            return new RoomPlacementRequest
            {
                Interior = Room,
                FloorY = 0f,
                ModuleGap = 0.10f,
                EndInset = 0.05f,
                FreestandingGap = 0.05f,
                WallBackGap = 0.02f,
                MaxAccessories = 2,
                Label = "test",
                Seed = 0,
                SeatRole = seatRole,
                SeatAnchorRole = seatAnchorRole,
            };
        }

        private static List<RoomPropPlacement> Pack(
            List<RoomPropModule> catalog, RoomPropRole[] required, float width, float depth,
            RoomPropRole seatRole = default, RoomPropRole seatAnchorRole = default)
        {
            var request = Request(width, depth, seatRole, seatAnchorRole);
            var placed = new List<RoomPropPlacement>(8);

            var ok = RoomPropPlacer.TryPack(request, catalog, required,
                System.Array.Empty<RoomPropRole>(), placed, out var reason);

            Assert.That(ok, Is.True, $"the room was refused: {reason}");
            return placed;
        }

        /// <summary>A wall-backed fixture, the shape of a bath or a toilet: centred on its pivot.</summary>
        private static RoomPropModule WallFixture(string name, RoomPropRole role, float run, float depth) =>
            new(name, role, run, depth, depth * 0.5f, 0f, true, 0f, null,
                -run * 0.5f, run * 0.5f, -depth * 0.5f, depth * 0.5f, false, false);

        /// <summary>A free-standing piece, flagged the way a lounge or an island is.</summary>
        private static RoomPropModule FreeFixture(string name, RoomPropRole role, float run, float depth) =>
            new(name, role, run, depth, depth * 0.5f, 0f, false, 0f, null,
                -run * 0.5f, run * 0.5f, -depth * 0.5f, depth * 0.5f, false, true);

        /// <summary>A dining table: wall-backed in its own data, free-standing only as a group's anchor.</summary>
        private static RoomPropModule Table(string name, float run, float depth) =>
            new(name, RoomPropRole.Table, run, depth, depth * 0.5f, 0f, true, 0f, null,
                -run * 0.5f, run * 0.5f, -depth * 0.5f, depth * 0.5f, false, false);

        private static RoomPropModule Find(List<RoomPropModule> catalog, string prefab)
        {
            foreach (var m in catalog)
                if (string.Equals(m.Prefab, prefab, System.StringComparison.Ordinal))
                    return m;

            return default;
        }

        /// <summary>
        ///     The room-local XZ rectangle a placement's GEOMETRY occupies: the measured run x depth box,
        ///     rotated by the yaw, exactly as the placer's own clash budget derives it.
        /// </summary>
        private static Rect FootprintOf(in RoomPropPlacement p, in RoomPropModule m)
        {
            var rad = p.Yaw * Mathf.Deg2Rad;
            var cos = Mathf.Cos(rad);
            var sin = Mathf.Sin(rad);

            var minX = float.MaxValue;
            var maxX = float.MinValue;
            var minZ = float.MaxValue;
            var maxZ = float.MinValue;

            for (var corner = 0; corner < 4; corner++)
            {
                var lx = (corner & 1) == 0 ? m.MinAlongRun : m.MaxAlongRun;
                var lz = (corner & 2) == 0 ? m.MinDepth : m.MaxDepth;

                // Unity's yaw turns local +Z toward +X.
                var wx = p.Pivot.x + lx * cos + lz * sin;
                var wz = p.Pivot.z - lx * sin + lz * cos;

                minX = Mathf.Min(minX, wx);
                maxX = Mathf.Max(maxX, wx);
                minZ = Mathf.Min(minZ, wz);
                maxZ = Mathf.Max(maxZ, wz);
            }

            return Rect.MinMaxRect(minX, minZ, maxX, maxZ);
        }

        /// <summary>The smallest SIGNED gap from a placement's geometry to any of the room's four walls.</summary>
        private static float NearestWallGap(in RoomPropPlacement p, in RoomPropModule m, in Rect room)
        {
            var f = FootprintOf(p, m);

            var gaps = new[]
            {
                f.xMin - room.xMin,
                room.xMax - f.xMax,
                f.yMin - room.yMin,
                room.yMax - f.yMax,
            };

            var best = gaps[0];
            for (var i = 1; i < gaps.Length; i++)
                best = Mathf.Min(best, gaps[i]);

            return best;
        }
    }
}
