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
        ///     The coastline frontier: an ocean cell with at least one land neighbour. A route ENDS here, which is
        ///     exactly the sub-cell land/ocean crossing the mouth is later resolved on.
        /// </summary>
        private static bool[] BuildGoalMask(in RiverRouteRequest request)
        {
            var field = request.Field;
            var ocean = request.OceanMask;
            var goal = new bool[field.Width * field.Height];
            if (ocean == null || ocean.Length != goal.Length)
                return goal;

            for (var z = 0; z < field.Height; z++)
            {
                for (var x = 0; x < field.Width; x++)
                {
                    var i = field.Index(x, z);
                    if (ocean[i] && HasLandNeighbour(field, ocean, x, z))
                        goal[i] = true;
                }
            }

            return goal;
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
