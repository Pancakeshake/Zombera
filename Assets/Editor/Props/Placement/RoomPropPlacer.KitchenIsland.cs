#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     THE ISLAND: a breakfast-bar island standing clear of the run, with stools along its far side.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THERE IS NO ISLAND PREFAB IN THIS PACK, and that is why one has never appeared. The palette's
    ///     <c>Island</c> role has no entries at all — the role exists, the prefabs do not — so the fitted-run
    ///     planner looked up an island module, found nothing, and reported "the palette offers no island module" on
    ///     every kitchen it ever dressed.
    ///     </para>
    ///     <para>
    ///     AN ISLAND IS A LINE OF BASE CABINETS. That is not a workaround; it is what an island is — the same
    ///     carcasses as the run, standing clear of every wall with a worktop on them. They are chained socket to
    ///     socket exactly as the wall run is, so the joints come out at the same 0.001 mm and the worktop is
    ///     continuous, and they carry the SAME DOOR-STYLE FAMILY as the run, because a kitchen is one finish.
    ///     </para>
    ///     <para>
    ///     IT IS TURNED TO FACE THE WALL. The island's doors open onto the working aisle between it and the run,
    ///     which is where a person stands to use both, so its rotation is the run's own turned through 180 degrees.
    ///     Seating then goes on the far side, facing back at the island — the arrangement every breakfast bar has.
    ///     </para>
    ///     <para>
    ///     IT IS REFUSED MORE OFTEN THAN IT IS BUILT, and deliberately: half the placements are drawn without one,
    ///     and a room whose clear depth cannot hold a worktop, two working aisles and a seating strip cannot take
    ///     one at all. Measured on the shipped prefabs, only the 4x6's 5.90 x 5.90 m kitchen is deep enough; the
    ///     4x3 and 3x5 kitchens are 2.90 m deep and need 3.20 m.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>An island to build: where it stands, how long it is, and how many stools sit at it.</summary>
        public readonly struct PlannedIsland
        {
            /// <summary>The wall the island runs PARALLEL to — the run's own wall.</summary>
            public readonly int WallId;

            /// <summary>Room-local coordinate of the island's centre ALONG that wall's run axis.</summary>
            public readonly float CentreAlong;

            /// <summary>Room-local coordinate of the island's centre ACROSS, on the wall's off-axis.</summary>
            public readonly float CentreAcross;

            /// <summary>Total run of the island's cabinets, in metres.</summary>
            public readonly float Length;

            /// <summary>The island's cabinets, in chain order — indices into the palette.</summary>
            public readonly List<int> Cabinets;

            /// <summary>How many stools to stand along the far long side.</summary>
            public readonly int StoolCount;

            /// <summary>Why this island, for the log and the report.</summary>
            public readonly string Note;

            internal PlannedIsland(int wallId, float centreAlong, float centreAcross, float length,
                List<int> cabinets, int stoolCount, string note)
            {
                WallId = wallId;
                CentreAlong = centreAlong;
                CentreAcross = centreAcross;
                Length = length;
                Cabinets = cabinets;
                StoolCount = stoolCount;
                Note = note;
            }
        }

        /// <summary>
        ///     Plans an island parallel to the run, or says why not.
        /// </summary>
        /// <remarks>
        ///     THE HALF THAT GET NO ISLAND ARE DRAWN, NOT REFUSED, and that is the point of the feature: a kitchen
        ///     with a bar in the middle of it every single time is as repetitive as one with a bare floor every
        ///     time. The draw comes first so a room that could take an island gets one half the time, and the
        ///     geometry comes second so a room that cannot take one never does.
        /// </remarks>
        /// <param name="run">The wall run the island stands parallel to.</param>
        /// <param name="runFrom">Start of the stretch of that wall the kitchen uses, along the run axis.</param>
        /// <param name="runTo">End of that stretch.</param>
        /// <param name="runDepth">Depth of the wall run, so the working aisle is measured from its front.</param>
        public static bool TryPlanIsland(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog, string family,
            in WallRun run, float runFrom, float runTo, float runDepth, int seed,
            out PlannedIsland island, out string reason)
        {
            island = default;

            // ── THE DRAW, BEFORE ANY GEOMETRY ────────────────────────────────────────────────────────────────
            if (Mix(seed, IslandSalt) % 2 != 0)
            {
                reason = "the draw asked for a kitchen without one (50% of placements)";
                return false;
            }

            var counters = CollectIndices(catalog, RoomPropRole.Counter, family);
            if (counters.Count == 0)
            {
                reason = $"no {family ?? "matching"} base cabinets to build one from";
                return false;
            }

            // The deepest cabinet decides the strip the island needs, because the island can be built from any of
            // them and the aisle arithmetic has to hold for the worst case.
            var islandDepth = 0f;
            foreach (var index in counters)
                islandDepth = Mathf.Max(islandDepth, catalog[index].MaxDepth - catalog[index].MinDepth);

            if (islandDepth <= 0f)
            {
                reason = "the family's cabinets report no depth";
                return false;
            }

            // THE CLEAR DEPTH IS THE WHOLE ROOM, because the run is against one wall and the island faces the
            // other: from the run's own front to the far wall there has to be an aisle, the island and a second
            // aisle for the stools.
            var clearDepth = run.RunsAlongX ? request.Interior.height : request.Interior.width;
            var needed = runDepth + 2f * DefaultMinAisle + islandDepth;

            if (clearDepth < needed - Epsilon)
            {
                reason = $"the room is {clearDepth:F2} m deep across this wall and needs {needed:F2} m for a " +
                         $"{runDepth:F2} run, two {DefaultMinAisle:F2} aisles and a {islandDepth:F2} island";
                return false;
            }

            // ── HOW LONG, AND HOW MANY STOOLS ────────────────────────────────────────────────────────────────
            // THREE OR FOUR CABINETS, because that is the shortest bar anybody sits at. Two cabinets is 0.83 m of
            // worktop and seats one person awkwardly; the point of the feature is a breakfast bar with a few stools
            // along it, and a 1.24-1.65 m island is the smallest that reads as one.
            var wanted = 3 + PickIndex(seed, IslandSalt + 1, 2);
            var count = Mathf.Min(wanted, counters.Count);

            var cabinets = new List<int>(count);
            var length = 0f;
            for (var i = 0; i < count; i++)
            {
                var index = counters[i];
                var width = catalog[index].AxisFootprint;
                if (width <= 0f)
                    continue;

                cabinets.Add(index);
                length += width;
            }

            if (cabinets.Count < 2)
            {
                reason = "fewer than two usable cabinets to build one from";
                return false;
            }

            // The chain overlaps at every joint, so the run is shorter than the sum of its widths.
            length -= Mathf.Abs(DefaultJointOverlap) * (cabinets.Count - 1);

            // ── WHERE IT STANDS ──────────────────────────────────────────────────────────────────────────────
            // Centred on the stretch of wall the kitchen uses, and set a WORKING AISLE off the run's front rather
            // than halfway across the room. The two are different kitchens: the midpoint of a 5.90 m room leaves
            // 2.35 m to work in and 2.35 m behind the stools, where a person wants about 1.20 m at the bench and
            // the rest of the space behind them to get into a seat.
            var wallLo = run.RunsAlongX ? request.Interior.xMin : request.Interior.yMin;
            var wallHi = run.RunsAlongX ? request.Interior.xMax : request.Interior.yMax;

            var centreAlong = Mathf.Clamp((runFrom + runTo) * 0.5f,
                wallLo + length * 0.5f, wallHi - length * 0.5f);

            // CLAMPED BY THE SEATING STRIP, which is what a room only just deep enough runs out of first: on the
            // 3.20 m minimum the island stops 1.00 m off the run's front and leaves exactly 1.00 m behind it.
            var inwardSign = run.RunsAlongX ? run.InwardNormal.y : run.InwardNormal.x;
            var offWall = Mathf.Min(runDepth + WorkingAisle + islandDepth * 0.5f,
                clearDepth - DefaultMinAisle - islandDepth * 0.5f);
            var centreAcross = run.WallCoord + inwardSign * offWall;

            // AS MANY STOOLS AS THE BAR HAS ROOM FOR. A stool needs about 0.58 m of bar to sit at without its
            // neighbour's elbows in the way, so the drawn count is capped by the island's own length rather than
            // trusted: four stools on a 1.24 m island would overlap each other and the last would hang off the end.
            var stoolRoom = Mathf.Max(1, Mathf.FloorToInt(length / 0.58f));
            var stools = Mathf.Clamp(2 + PickIndex(seed, IslandSalt + 2, 2), 1, stoolRoom);

            island = new PlannedIsland(run.Id, centreAlong, centreAcross, length, cabinets, stools,
                $"island parallel to wall {run.Id}: {cabinets.Count} cabinet(s) over {length:F2} m, " +
                $"{offWall:F2} m off the wall face, {stools} stool(s)");
            reason = null;
            return true;
        }

        /// <summary>
        ///     Where to start walking the stool candidates, so different placements get different chairs.
        /// </summary>
        /// <remarks>
        ///     A STARTING OFFSET RATHER THAN A DRAW, because the candidates are not interchangeable: the builder
        ///     walks the list from here and keeps the first one tall enough for the bar. A draw would have to be
        ///     retried on rejection, and the retries would land on the same chair every time.
        /// </remarks>
        public static int StoolStartIndex(int seed, int count) =>
            count <= 1 ? 0 : PickIndex(seed, StoolSalt, count);

        /// <summary>
        ///     The pack's seats, smallest first — the candidates for a stool.
        /// </summary>
        /// <remarks>
        ///     OFFERED AS A LIST RATHER THAN A CHOICE, because which of these suits a breakfast bar is a question
        ///     about HEIGHT and the palette does not carry a height. The builder measures each candidate against the
        ///     island's own worktop, which is the only place that number exists.
        /// </remarks>
        public static List<int> StoolCandidates(IReadOnlyList<RoomPropModule> catalog)
        {
            var found = new List<int>(8);
            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (!module.IsValid || module.Role != RoomPropRole.Seating || !module.StandsOnFloor)
                    continue;

                found.Add(i);
            }

            found.Sort((a, b) =>
            {
                var byWidth = catalog[a].AxisFootprint.CompareTo(catalog[b].AxisFootprint);
                return byWidth != 0 ? byWidth : string.CompareOrdinal(catalog[a].Prefab, catalog[b].Prefab);
            });
            return found;
        }

        /// <summary>Salt for the island's own draws, kept clear of every other choice.</summary>
        private const int IslandSalt = 1409;

        /// <summary>
        ///     The working aisle between the run's front and the island's, in metres.
        /// </summary>
        /// <remarks>
        ///     1.20 rather than the 1.00 minimum: a dishwasher door is 0.60 and a person standing at an open one
        ///     needs the rest, which is the same reasoning <see cref="DefaultMinAisle" /> records. The island is set
        ///     this far off the run and the leftover space goes behind the stools, where a seat needs room to be
        ///     pulled out rather than a walkway.
        /// </remarks>
        private const float WorkingAisle = 1.20f;

        /// <summary>Salt for the stool candidate offset.</summary>
        private const int StoolSalt = 1423;

        /// <summary>
        ///     Run-axis length two chained pieces share when the caller has not supplied the palette's own value.
        /// </summary>
        /// <remarks>
        ///     A default rather than a duplicate of the palette: <see cref="TryPlanIsland"/> is pure geometry and has
        ///     no palette, and the measured value for this pack is −0.010 on every kitchen prefab. The builder
        ///     passes the palette's real figure where it matters.
        /// </remarks>
        private const float DefaultJointOverlap = -0.010f;
    }
}
#endif
