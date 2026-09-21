using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     The routable surface: which cells a river may never occupy, which cells end a route, and how far every
    ///     other cell is from the nearest of those ends.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THREE HARD EXCLUSIONS, and they are hard because each one is a place water must never be. A pad core is
    ///     reclaimed flat ground that the carve is forbidden to dig, so a river through one is a river through a
    ///     town with no channel under it. A mountain-map edge is a wall, not a coast, so a route that ends there
    ///     has not reached the sea. Ground above the water-surface ceiling is where the profile has already
    ///     refused to carve, so routing over it produces a course that is silently narrowed rather than rejected.
    ///     </para>
    ///     <para>
    ///     THE PAD WALL IS INFLATED BY THE RIVER'S OWN SWEPT RADIUS - wet half-width plus bank shoulder - so the
    ///     detour keeps the whole trench it is about to dig clear of the pad, not merely its centreline. A route
    ///     that only cleared the centreline would put the pad boundary inside the bank.
    ///     </para>
    /// </remarks>
    internal sealed class RiverRouteContext
    {
        private readonly LandformField _field;

        /// <summary>Cells no route control may occupy: inflated pad cores, mountain edges, ground over the ceiling.</summary>
        private readonly bool[] _hard;

        /// <summary>
        ///     Pad cores UN-inflated. Kept separately from <see cref="_hard" /> so the swept-ribbon revalidation can
        ///     test the real ribbon radius against the pad instead of the pad-plus-ribbon wall, which would
        ///     double-count the clearance and reject smoothing several cells further out than necessary.
        /// </summary>
        private readonly bool[] _padCoreRaw;

        /// <summary>
        ///     Terrain barriers UN-inflated: ground over the water ceiling and mountain map edges. These are NOT
        ///     grown into <see cref="_hard" /> by the ribbon radius, because the search only needs the CELL to be
        ///     usable; the ribbon is the revalidation's business.
        /// </summary>
        private readonly bool[] _barrierRaw;

        /// <summary>Local relief per cell, in metres: the height spread across the cell's own 3x3 neighbourhood.</summary>
        private readonly float[] _reliefMeters;

        /// <summary>Ocean cells that touch land. These END a route; every other ocean cell is blocked.</summary>
        private readonly bool[] _goal;

        /// <summary>Chebyshev distance in CELLS to the nearest goal, as an admissible A* heuristic.</summary>
        private readonly int[] _goalDistanceCells;

        /// <summary>Pad apron, a routing preference only.</summary>
        private readonly bool[] _apron;

        public int Width => _field.Width;
        public int Height => _field.Height;
        public float CellSize => _field.CellSize;
        public LandformField Field => _field;
        public bool[] Hard => _hard;
        public bool[] Goal => _goal;
        public bool[] Apron => _apron;

        /// <summary>The swept ribbon's radius in whole cells: the radius the revalidation must clear.</summary>
        public int SweptRadiusCells { get; }

        public int GoalCount { get; }

        private RiverRouteContext(
            LandformField field,
            bool[] hard,
            bool[] padCoreRaw,
            bool[] barrierRaw,
            bool[] goal,
            int[] goalDistanceCells,
            bool[] apron,
            int goalCount,
            int sweptRadiusCells,
            float[] reliefMeters)
        {
            _field = field;
            _hard = hard;
            _padCoreRaw = padCoreRaw;
            _barrierRaw = barrierRaw;
            _goal = goal;
            _goalDistanceCells = goalDistanceCells;
            _apron = apron;
            GoalCount = goalCount;
            SweptRadiusCells = sweptRadiusCells;
            _reliefMeters = reliefMeters;
        }

        /// <summary>Height spread across this cell's 3x3 neighbourhood, in metres.</summary>
        public float Relief(int index) =>
            _reliefMeters != null && index < _reliefMeters.Length ? _reliefMeters[index] : 0f;

        public int Index(int x, int z) => z * _field.Width + x;

        public bool InField(int x, int z) =>
            x >= 0 && z >= 0 && x < _field.Width && z < _field.Height;

        /// <summary>True when a route control may not occupy this cell.</summary>
        public bool IsHard(int index) => _hard[index];

        /// <summary>True when this cell is in a pad core, un-inflated.</summary>
        public bool IsPadCore(int index) => _padCoreRaw != null && index < _padCoreRaw.Length && _padCoreRaw[index];

        /// <summary>True when this cell is ground over the ceiling or a mountain map edge, un-inflated.</summary>
        public bool IsBarrier(int index) => _barrierRaw[index];

        public bool IsGoal(int index) => _goal[index];

        /// <summary>Admissible A* heuristic: king-move distance to the nearest goal, in step units.</summary>
        public float Heuristic(int index) => _goalDistanceCells[index] * 1f;

        /// <summary>
        ///     True when the whole swept ribbon at this world XZ clears every pad core and terrain barrier.
        /// </summary>
        /// <remarks>
        ///     THE ONE CLEARANCE QUESTION, ASKED BY BOTH CALLERS. The smoothing revalidation and the source test used
        ///     to be separate implementations of it, and only the smoothing one existed - so a source whose own CELL
        ///     was clear but whose 44 m ribbon reached into a cliff was accepted, and the first thing the route did was
        ///     cut a notch into a mountainside. Measured on seed 1: the chosen source carried the course 21.2 m from a
        ///     barrier cell while the carve's own validator demanded the full ribbon radius of clearance.
        ///     <para>
        ///     ENFORCED FOR AN AUTHORED SOURCE ONLY, AND THAT IS A MEASURED DECISION RATHER THAN AN OVERSIGHT. Applying
        ///     it to the AUTO-SELECTED candidates was tried twice and measured both times. It does fix what it targets:
        ///     the mouth moved from (568,6973) to (4243,8848), barrier clearance went 21.2 m to 150.3 m, and the
        ///     source's 5x5 local relief fell from 821 m to 172 m. But the route it then chose cut a much worse
        ///     channel - the overlay's maximum cut below the coarse field rose from 23.4 m to 478.6 m, and the cut at
        ///     the shoulder edge from 15.3 m to 52.2 m. Clearance from CLIFFS is not the same objective as a gentle
        ///     carve: a course can stand far from every >950 m wall and still cross a ridge. Making the carve gentle
        ///     means preferring LOW CROSS-SLOPE along the course, and this test does not measure that. Keep the
        ///     numbers above as the objective to beat before re-applying it.
        ///     </para>
        /// </remarks>
        public bool IsRibbonClear(Vector2 worldXZ)
        {
            var radiusCells = Mathf.Max(1, SweptRadiusCells);
            var radiusSq = radiusCells * radiusCells;
            var cx = Mathf.FloorToInt((worldXZ.x - _field.OriginXZ.x) / _field.CellSize);
            var cz = Mathf.FloorToInt((worldXZ.y - _field.OriginXZ.y) / _field.CellSize);
            for (var dz = -radiusCells; dz <= radiusCells; dz++)
            {
                for (var dx = -radiusCells; dx <= radiusCells; dx++)
                {
                    if (dx * dx + dz * dz > radiusSq)
                        continue;
                    var x = cx + dx;
                    var z = cz + dz;
                    if (!InField(x, z))
                        return false;
                    var index = Index(x, z);
                    if (IsPadCore(index) || IsBarrier(index))
                        return false;
                }
            }

            return true;
        }

        public float GroundY(int index) => _field.WorldHeights[index];

        public Vector2 CellCenterXZ(int x, int z) => _field.CellCenterXZ(x, z);

        public static RiverRouteContext Create(in RiverRouteRequest request)
        {
            var field = request.Field;
            var count = field.Width * field.Height;
            var clearance = Mathf.Max(0f, request.Profile.RouteObstacleClearanceMeters);
            var sweptRadiusMeters = request.SweptRadiusMeters + clearance;
            var sweptRadiusCells = Mathf.CeilToInt(sweptRadiusMeters / Mathf.Max(0.01f, field.CellSize));
            var padCoreRaw = CopyMask(request.PadCore, count);
            var relief = BuildReliefField(field);
            var barrier = BuildBarrierMask(
                field, request.WaterCeilingWorldY, request.Boundary, relief, request.Profile.RouteMaxLocalReliefMeters);
            var hard = BuildHardMask(field, padCoreRaw, barrier, sweptRadiusCells);
            var goal = BuildGoalMask(request);
            return new RiverRouteContext(
                field,
                hard,
                padCoreRaw,
                barrier,
                goal,
                BuildGoalDistanceCells(field, goal),
                request.PadApron,
                CountTrue(goal, count),
                Mathf.Max(1, sweptRadiusCells),
                relief);
        }

        /// <summary>
        ///     Height spread across each cell's neighbourhood, in metres.
        /// </summary>
        /// <remarks>
        ///     The cliff detector. A downhill-only cost model cannot see a cliff at all - a route along the top of an
        ///     880 m wall descends perfectly happily - so the terrain's own roughness has to be a term in the cost,
        ///     and rough enough ground has to be excluded outright.
        ///     <para>
        ///     THE WINDOW IS TWO CELLS, not one. A 3x3 window covers 45 m and is blind to a slot canyon only 30-60 m
        ///     wide: measured on seed 1, a source at 168 m read 67.7 m of relief over 3x3 while the walls 30 m
        ///     either side stood at 800-1000 m, so the guard let it through and the river ran down a slot. Widening
        ///     to 5x5 costs one linear pass and is the difference between seeing the canyon and not.
        ///     </para>
        ///     <para>
        ///     IT IS STILL NOT WIDE ENOUGH, AND WIDENING IT IS NOT THE FIX. Widening to the swept radius (7x7, 45 m)
        ///     was measured: this guard's reading for the live source rose only from 112.9 m to 183.3 m, still far
        ///     below the 300 m exclusion, and the build then failed with 446 EdgeMismatch issues. The reason is not
        ///     the window - the delivered terrain around that same source reads walls of 929 m and 927 m ONE CELL
        ///     diagonally with the channel floor at 132 m, so the router is measuring roughly 183 m of spread where
        ///     the baked terrain has 800 m. A bigger window on the same field cannot see a wall the field does not
        ///     contain.
        ///     </para>
        /// </remarks>
        private static float[] BuildReliefField(LandformField field)
        {
            const int Window = 2;
            var relief = new float[field.Width * field.Height];
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var min = float.MaxValue;
                    var max = float.MinValue;
                    for (var dz = -Window; dz <= Window; dz++)
                    {
                        var nz = z + dz;
                        if (nz < 0 || nz >= field.Height)
                            continue;
                        for (var dx = -Window; dx <= Window; dx++)
                        {
                            var nx = x + dx;
                            if (nx < 0 || nx >= field.Width)
                                continue;
                            var y = field.WorldHeights[field.Index(nx, nz)];
                            if (y < min) min = y;
                            if (y > max) max = y;
                        }
                    }

                    relief[field.Index(x, z)] = max > min ? max - min : 0f;
                }
            }

            return relief;
        }

        private static bool[] CopyMask(bool[] mask, int count)
        {
            var copy = new bool[count];
            if (mask == null)
                return copy;
            var length = Mathf.Min(count, mask.Length);
            for (var i = 0; i < length; i++)
                copy[i] = mask[i];
            return copy;
        }

        /// <summary>
        ///     The union the search walks: the pad core grown by the swept ribbon, plus every terrain barrier cell.
        /// </summary>
        private static bool[] BuildHardMask(
            LandformField field, bool[] padCoreRaw, bool[] barrier, int sweptRadiusCells)
        {
            var hard = new bool[field.Width * field.Height];
            if (sweptRadiusCells > 0)
                InflateInto(hard, field, padCoreRaw, sweptRadiusCells);
            for (var i = 0; i < hard.Length; i++)
            {
                if (barrier[i])
                    hard[i] = true;
            }

            return hard;
        }

        /// <summary>
        ///     Ground above the water-surface ceiling, a guard band along every mountain map edge, and every cell
        ///     whose local relief marks it as a cliff rather than ground a river could occupy.
        /// </summary>
        private static bool[] BuildBarrierMask(
            LandformField field,
            float ceiling,
            WorldMapBoundaryLayout boundary,
            float[] relief,
            float maxLocalReliefMeters)
        {
            var barrier = new bool[field.Width * field.Height];
            var cliffGuard = maxLocalReliefMeters > 0f;
            for (var i = 0; i < barrier.Length; i++)
            {
                if (field.WorldHeights[i] > ceiling)
                    barrier[i] = true;
                else if (cliffGuard && relief[i] > maxLocalReliefMeters)
                    barrier[i] = true;
            }

            MarkMountainEdges(barrier, field, boundary);
            return barrier;
        }

        /// <summary>Grows a mask by a disc of <paramref name="radiusCells" /> around every set cell.</summary>
        private static void InflateInto(bool[] target, LandformField field, bool[] source, int radiusCells)
        {
            var radiusSq = radiusCells * radiusCells;
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    if (!source[field.Index(x, z)])
                        continue;
                    StampDisc(target, field, x, z, radiusCells, radiusSq);
                }
            }
        }

        private static void StampDisc(
            bool[] target, LandformField field, int x, int z, int radiusCells, int radiusSq)
        {
            for (var dz = -radiusCells; dz <= radiusCells; dz++)
            {
                var nz = z + dz;
                if (nz < 0 || nz >= field.Height)
                    continue;
                for (var dx = -radiusCells; dx <= radiusCells; dx++)
                {
                    if (dx * dx + dz * dz > radiusSq)
                        continue;
                    var nx = x + dx;
                    if (nx < 0 || nx >= field.Width)
                        continue;
                    target[field.Index(nx, nz)] = true;
                }
            }
        }

        /// <summary>
        ///     Marks a two-cell guard band along every map edge whose boundary kind is Mountains. The band is what
        ///     stops a route from treating a wall as a coast and ending on it.
        /// </summary>
        private static void MarkMountainEdges(
            bool[] hard, LandformField field, WorldMapBoundaryLayout boundary)
        {
            var band = 2;
            if (boundary.West == WorldMapBoundaryKind.Mountains)
                FillColumn(hard, field, band, true);
            if (boundary.East == WorldMapBoundaryKind.Mountains)
                FillColumn(hard, field, band, false);
            if (boundary.South == WorldMapBoundaryKind.Mountains)
                FillRow(hard, field, band, true);
            if (boundary.North == WorldMapBoundaryKind.Mountains)
                FillRow(hard, field, band, false);
        }

        private static void FillColumn(bool[] hard, LandformField field, int band, bool fromWest)
        {
            for (var z = 0; z < field.Height; z++)
            {
                for (var k = 0; k < band && k < field.Width; k++)
                {
                    var x = fromWest ? k : field.Width - 1 - k;
                    hard[field.Index(x, z)] = true;
                }
            }
        }

        private static void FillRow(bool[] hard, LandformField field, int band, bool fromSouth)
        {
            for (var x = 0; x < field.Width; x++)
            {
                for (var k = 0; k < band && k < field.Height; k++)
                {
                    var z = fromSouth ? k : field.Height - 1 - k;
                    hard[field.Index(x, z)] = true;
                }
            }
        }

        /// <summary>
        ///     The coastline frontier: a SEA-connected ocean cell with at least one land neighbour. A route ENDS
        ///     here, which is exactly the sub-cell land/ocean crossing the mouth is later resolved on.
        /// </summary>
        /// <remarks>
        ///     CONNECTIVITY IS PART OF THE PREDICATE, and it did not used to be. "Ocean cell with a land neighbour"
        ///     is satisfied by any below-sea-level puddle, so on a coastal shelf of near-sea-level noise a course
        ///     could end in the first gap between two shoals - measured on seed 1, 301 m short of open water, with
        ///     islets standing between the mouth and the sea. Flood-filling from the map edge first means a body of
        ///     water only counts as the sea if it actually reaches it.
        /// </remarks>
        private static bool[] BuildGoalMask(in RiverRouteRequest request)
        {
            var field = request.Field;
            var ocean = request.OceanMask;
            var goal = new bool[field.Width * field.Height];
            if (ocean == null || ocean.Length != goal.Length)
                return goal;

            var sea = BuildSeaMask(request);
            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var i = field.Index(x, z);
                    if (ocean[i] && sea[i] && HasLandNeighbour(field, ocean, x, z))
                        goal[i] = true;
                }
            }

            return goal;
        }

        /// <summary>
        ///     Ocean cells reachable from the map edge through other ocean cells: the SEA, as opposed to every
        ///     puddle and lagoon the ocean classification also covers.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     SEEDED FROM THE MAP EDGE because that is where the sea is by definition; the per-edge boundary
        ///     layout already distinguishes an ocean edge from a mountain one, and a mountain edge simply seeds
        ///     nothing.
        ///     </para>
        ///     <para>
        ///     A FLOOD FILL THAT FINDS NOTHING FALLS BACK TO THE RAW MASK rather than to an empty goal set. A map
        ///     whose sea never touches its edge - an enclosed map, or one whose ocean ring was classified a cell
        ///     inside - would otherwise have no goal at all, and every river would fail to route. The fallback
        ///     keeps the router no worse than it was on any world this logic does not understand.
        ///     </para>
        /// </remarks>
        internal static bool[] BuildSeaMask(in RiverRouteRequest request)
        {
            var field = request.Field;
            var ocean = request.OceanMask;
            var count = field.Width * field.Height;
            var sea = new bool[count];
            if (ocean == null || ocean.Length != count)
                return sea;

            var queue = new Queue<int>(4096);
            for (var x = 0; x < field.Width; x++)
            {
                TrySeedSea(field, ocean, sea, queue, x, 0);
                TrySeedSea(field, ocean, sea, queue, x, field.Height - 1);
            }

            for (var z = 0; z < field.Height; z++)
            {
                TrySeedSea(field, ocean, sea, queue, 0, z);
                TrySeedSea(field, ocean, sea, queue, field.Width - 1, z);
            }

            if (queue.Count == 0)
            {
                System.Array.Copy(ocean, sea, count);
                return sea;
            }

            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                var x = i % field.Width;
                var z = i / field.Width;
                TrySeedSea(field, ocean, sea, queue, x - 1, z);
                TrySeedSea(field, ocean, sea, queue, x + 1, z);
                TrySeedSea(field, ocean, sea, queue, x, z - 1);
                TrySeedSea(field, ocean, sea, queue, x, z + 1);
            }

            return sea;
        }

        private static void TrySeedSea(
            LandformField field, bool[] ocean, bool[] sea, Queue<int> queue, int x, int z)
        {
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return;
            var i = field.Index(x, z);
            if (sea[i] || !ocean[i])
                return;
            sea[i] = true;
            queue.Enqueue(i);
        }

        private static bool HasLandNeighbour(LandformField field, bool[] ocean, int x, int z)
        {
            if (x > 0 && !ocean[field.Index(x - 1, z)]) return true;
            if (x < field.Width - 1 && !ocean[field.Index(x + 1, z)]) return true;
            if (z > 0 && !ocean[field.Index(x, z - 1)]) return true;
            if (z < field.Height - 1 && !ocean[field.Index(x, z + 1)]) return true;
            return false;
        }

        /// <summary>
        ///     Two-pass king-move distance transform from every goal cell. Ignoring obstacles can only make the
        ///     distance SHORTER, so the result stays admissible however the hard mask is shaped.
        /// </summary>
        private static int[] BuildGoalDistanceCells(LandformField field, bool[] goal)
        {
            const int Unreached = int.MaxValue / 4;
            var w = field.Width;
            var h = field.Height;
            var distance = new int[w * h];
            for (var i = 0; i < distance.Length; i++)
                distance[i] = goal[i] ? 0 : Unreached;

            for (var z = 0; z < h; z++)
            {
                for (var x = 0; x < w; x++)
                {
                    var i = z * w + x;
                    Relax(distance, i, x > 0 ? i - 1 : -1);
                    Relax(distance, i, z > 0 ? i - w : -1);
                    Relax(distance, i, x > 0 && z > 0 ? i - w - 1 : -1);
                    Relax(distance, i, x < w - 1 && z > 0 ? i - w + 1 : -1);
                }
            }

            for (var z = h - 1; z >= 0; z--)
            {
                for (var x = w - 1; x >= 0; x--)
                {
                    var i = z * w + x;
                    Relax(distance, i, x < w - 1 ? i + 1 : -1);
                    Relax(distance, i, z < h - 1 ? i + w : -1);
                    Relax(distance, i, x < w - 1 && z < h - 1 ? i + w + 1 : -1);
                    Relax(distance, i, x > 0 && z < h - 1 ? i + w - 1 : -1);
                }
            }

            return distance;
        }

        private static void Relax(int[] distance, int index, int neighbour)
        {
            if (neighbour < 0)
                return;
            var candidate = distance[neighbour] + 1;
            if (candidate < distance[index])
                distance[index] = candidate;
        }

        private static int CountTrue(bool[] mask, int count)
        {
            var total = 0;
            for (var i = 0; i < count; i++)
            {
                if (mask[i])
                    total++;
            }

            return total;
        }
    }
}
