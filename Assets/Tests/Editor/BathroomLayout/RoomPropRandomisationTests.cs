using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Editor;

namespace Zombera.Tests.Editor.BathroomLayout
{
    /// <summary>
    ///     Covers what RANDOMISATION does to the placement: that a fresh seed re-rolls the room, and that every
    ///     roll is still a room the placer is allowed to produce.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE TWO HALVES ARE INDEPENDENT AND BOTH ARE NEEDED. "It varies" is worth nothing if a roll can put a
    ///     bath through a wall, and "it is valid" was already true of the one arrangement seed 0 produced — the
    ///     seed only ever chooses among equally good options, and this is the check that the word "equally"
    ///     still holds once the choices are made from a hash rather than from a list order.
    ///     </para>
    ///     <para>
    ///     PURE GEOMETRY, NO SCENE. These run against <c>BathroomPacker</c> directly, so a hundred rolls cost
    ///     milliseconds and cannot leave objects behind. The scene-level path is covered by the placement
    ///     harness, which reads the instantiated renderers.
    ///     </para>
    ///     <para>
    ///     THE SWEEP IS THE POINT. A single seed proves nothing about a hash: the failure this guards against is
    ///     not "the seed is ignored" (that is one roll repeated, and the distinct-layout count catches it) but
    ///     a mix that is biased enough that one bath appears in nine rooms out of ten.
    ///     </para>
    /// </remarks>
    public sealed class RoomPropRandomisationTests
    {
        /// <summary>Rolls per room size. Enough for a bias to show, cheap enough to run on every save.</summary>
        private const int Rolls = 200;

        private static Rect GalleyRoom() => Rect.MinMaxRect(-1.5f, -3f, 1.5f, 3f);

        private static Rect SquareRoom() => Rect.MinMaxRect(-1.5f, -1.5f, 1.5f, 1.5f);

        private static List<RoomDoorway> DoorAt(float x, float z) =>
            new() { new RoomDoorway(new Vector2(x, z)) };

        /// <summary>Every seed that places at all must place a room the rules allow.</summary>
        [Test]
        public void EverySeedPlacesAFixtureSetInsideTheRoomWithNoSharedFloor()
        {
            var room = GalleyRoom();
            var placed = 0;
            var refused = 0;

            for (var seed = 0; seed < Rolls; seed++)
            {
                var placements = new List<RoomPropPlacement>();
                if (!BathroomPacker.TryPack(room, DoorAt(0f, room.yMin), 2f,
                        BathroomModuleCatalog.All, placements, out _, seed))
                {
                    refused++;
                    continue;
                }

                placed++;
                Assert.Greater(placements.Count, 0, $"seed {seed} succeeded but placed nothing");

                for (var i = 0; i < placements.Count; i++)
                {
                    var gap = PropFootprint.NearestWallGap(room, placements[i]);
                    Assert.Greater(gap, -0.001f,
                        $"seed {seed}: {placements[i].Prefab} is {gap:F3} m through a wall");
                }

                for (var i = 0; i < placements.Count; i++)
                for (var j = i + 1; j < placements.Count; j++)
                {
                    var a = PropFootprint.Of(placements[i]);
                    var b = PropFootprint.Of(placements[j]);
                    var sharedX = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
                    var sharedZ = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);

                    Assert.IsFalse(sharedX > 0.001f && sharedZ > 0.001f,
                        $"seed {seed}: {placements[i].Prefab} and {placements[j].Prefab} share " +
                        $"{sharedX:F3} x {sharedZ:F3} m of floor");
                }
            }

            TestContext.WriteLine($"3x6 m, {Rolls} rolls: {placed} placed, {refused} refused");

            // A 3x6 m bathroom is the shape this generator produces most, so a refusal is not merely unlikely —
            // it is a room left bare in the commonest case the tool has.
            Assert.AreEqual(0, refused, "a 3x6 m bathroom must be dressable on every seed");
        }

        /// <summary>
        ///     The rolls have to actually differ, and differ across the whole set of pieces rather than between
        ///     two of them.
        /// </summary>
        /// <remarks>
        ///     THE THRESHOLDS ARE MEASURED, NOT ASPIRATIONAL — each is roughly half of what the current mix
        ///     produces, so a regression that halves the variety fails while ordinary drift does not. A count of
        ///     1 distinct layout is the "seed is ignored" failure; a count of 2 would pass a test that only
        ///     asked for variety while being plainly stamped.
        /// </remarks>
        [Test]
        public void TheDistributionIsBroadAndNotDegenerate()
        {
            var room = GalleyRoom();
            var layouts = new HashSet<string>();
            var wallsPerRole = new Dictionary<RoomPropRole, HashSet<int>>();
            var piecesPerRole = new Dictionary<RoomPropRole, HashSet<string>>();

            for (var seed = 0; seed < Rolls; seed++)
            {
                var placements = new List<RoomPropPlacement>();
                if (!BathroomPacker.TryPack(room, DoorAt(0f, room.yMin), 2f,
                        BathroomModuleCatalog.All, placements, out _, seed))
                    continue;

                var keys = new List<string>(placements.Count);
                foreach (var p in placements)
                {
                    var wall = ContactWall(room, p);
                    keys.Add($"{p.Prefab}@{wall}");
                    Note(wallsPerRole, p.Role, wall);
                    Note(piecesPerRole, p.Role, p.Prefab);
                }

                keys.Sort(System.StringComparer.Ordinal);
                layouts.Add(string.Join("|", keys));
            }

            var report = new System.Text.StringBuilder(512);
            report.AppendLine($"3x6 m, {Rolls} rolls -> {layouts.Count} distinct layouts");

            foreach (var role in BathroomModuleCatalog.RequiredOrder)
            {
                piecesPerRole.TryGetValue(role, out var pieces);
                wallsPerRole.TryGetValue(role, out var walls);
                report.AppendLine($"  {role,-10} pieces={pieces?.Count ?? 0} " +
                                  $"[{string.Join(", ", pieces ?? new HashSet<string>())}]  " +
                                  $"walls={walls?.Count ?? 0}");

                Assert.IsNotNull(pieces, $"{role} was never placed on any seed");
                Assert.GreaterOrEqual(pieces.Count, 2,
                    $"{role} came out as the same prefab on every seed — the piece choice is not random");
                Assert.GreaterOrEqual(walls.Count, 2,
                    $"{role} landed on the same wall on every seed — the wall choice is not random");
            }

            TestContext.WriteLine(report.ToString());

            Assert.GreaterOrEqual(layouts.Count, Rolls / 4,
                $"only {layouts.Count} distinct layouts from {Rolls} rolls");
        }

        /// <summary>Every required role must be present in every room the placer accepts.</summary>
        [Test]
        public void EveryAcceptedRoomCarriesEveryRequiredRole()
        {
            var room = GalleyRoom();

            for (var seed = 0; seed < Rolls; seed++)
            {
                var placements = new List<RoomPropPlacement>();
                if (!BathroomPacker.TryPack(room, DoorAt(0f, room.yMin), 2f,
                        BathroomModuleCatalog.All, placements, out _, seed))
                    continue;

                foreach (var role in BathroomModuleCatalog.RequiredOrder)
                {
                    var found = false;
                    foreach (var p in placements)
                        if (p.Role == role)
                            found = true;

                    Assert.IsTrue(found, $"seed {seed} placed a room with no {role} in it");
                }
            }
        }

        private static void Note(Dictionary<RoomPropRole, HashSet<int>> map, RoomPropRole role, int wall)
        {
            if (!map.TryGetValue(role, out var set))
            {
                set = new HashSet<int>();
                map[role] = set;
            }

            set.Add(wall);
        }

        private static void Note(Dictionary<RoomPropRole, HashSet<string>> map, RoomPropRole role, string piece)
        {
            if (!map.TryGetValue(role, out var set))
            {
                set = new HashSet<string>();
                map[role] = set;
            }

            set.Add(piece);
        }

        /// <summary>
        ///     The wall a prop is physically against, as a small integer for set membership.
        /// </summary>
        /// <remarks>
        ///     From the GEOMETRY and the smallest SIGNED gap, not from the yaw: the yaw carries the front datum
        ///     (a vanity's is 180 out from a toilet's), so two props on the same wall would otherwise count as
        ///     two different walls and a room that never moved would read as spread.
        /// </remarks>
        private static int ContactWall(Rect room, in RoomPropPlacement p)
        {
            var b = PropFootprint.Of(p);
            var gaps = new[]
            {
                b.xMin - room.xMin,
                room.xMax - b.xMax,
                b.yMin - room.yMin,
                room.yMax - b.yMax,
            };

            var best = 0;
            for (var i = 1; i < gaps.Length; i++)
                if (gaps[i] < gaps[best])
                    best = i;

            return best;
        }
    }
}
