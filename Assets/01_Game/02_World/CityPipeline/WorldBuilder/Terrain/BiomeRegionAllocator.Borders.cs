using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Border-distance authoring for <see cref="BiomeRegionAllocator"/>.
    ///
    /// The allocator publishes one hard dominant biome per cell. So the painter can feather those
    /// seams instead of drawing a visible cut, every allocatable land cell also records how many
    /// cells away the nearest foreign-owned cell is (capped) and which biome owns it. A multi-source
    /// BFS over 4-connected neighbours supplies both in O(cells), deterministically.
    ///
    /// A majority-filter smoothing pass then melts single-cell jaggies at the seams, and the border
    /// fields are recomputed for the smoothed assignment so the painted gradient follows the final
    /// shape.
    /// </summary>
    public static partial class BiomeRegionAllocator
    {
        private const int BorderInterior = BiomeField.InteriorBorderDistance;

        /// <summary>
        /// Stored border-distance cap, also the widest ecotone the painter can feather. It is wider
        /// than <see cref="BiomeField.MaxBorderDistance"/> because the painted ecotone is authored in
        /// metres (about 150 m each side) and a 4-cell cap only reached 60 m on the Large tier.
        /// </summary>
        private const int BorderMaxDistance = BiomeOrganicSettings.EcotoneMaxHalfWidthCells;

        /// <summary>How many majority-filter passes run after consolidation.</summary>
        private const int BorderSmoothingPasses = 2;

        /// <summary>
        /// Recomputes <see cref="BiomeField.BiomeBorderDistance"/> /
        /// <see cref="BiomeField.BiomeBorderNeighbor"/> from the current assignment. Cells that are
        /// not allocatable land, or that sit deeper than <see cref="BorderMaxDistance"/> inside their
        /// region, are reset to the interior sentinel so the painter's fast path applies to them.
        /// </summary>
        internal static void ComputeBorderFields(BiomeField field, bool[] eligible, int[] assignment)
        {
            if (field == null || eligible == null || assignment == null)
                return;

            var distance = field.BiomeBorderDistance;
            var neighbor = field.BiomeBorderNeighbor;
            for (var cell = 0; cell < distance.Length; cell++)
            {
                distance[cell] = (byte)BorderInterior;
                neighbor[cell] = -1;
            }

            var queue = new int[assignment.Length];
            var tail = SeedBorderCells(field, eligible, assignment, distance, neighbor, queue);
            var head = 0;
            var width = field.Width;
            var height = field.Height;
            while (head < tail)
            {
                var cell = queue[head++];
                var cellDistance = distance[cell];
                if (cellDistance >= BorderMaxDistance)
                    continue;
                var next = (byte)(cellDistance + 1);
                var x = cell % width;
                var z = cell / width;
                tail = RelaxBorderNeighbor(eligible, distance, queue, tail, cell - 1, x > 0, next);
                tail = RelaxBorderNeighbor(eligible, distance, queue, tail, cell + 1, x < width - 1, next);
                tail = RelaxBorderNeighbor(eligible, distance, queue, tail, cell - width, z > 0, next);
                tail = RelaxBorderNeighbor(eligible, distance, queue, tail, cell + width, z < height - 1, next);
            }

            PropagateNearestNeighbor(field, eligible, distance, neighbor);
        }

        /// <summary>
        /// Seeds distance 0 on every allocatable cell that touches a foreign biome, storing the
        /// lowest foreign biome index it borders. Returns the queue length.
        /// </summary>
        private static int SeedBorderCells(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            byte[] distance,
            int[] neighbor,
            int[] queue)
        {
            var width = field.Width;
            var height = field.Height;
            var tail = 0;
            for (var cell = 0; cell < assignment.Length; cell++)
            {
                if (!eligible[cell])
                    continue;
                var own = assignment[cell];
                if (own < 0)
                    continue;
                var x = cell % width;
                var z = cell / width;
                var best = -1;
                best = MinForeign(assignment, eligible, cell - 1, x > 0, own, best);
                best = MinForeign(assignment, eligible, cell + 1, x < width - 1, own, best);
                best = MinForeign(assignment, eligible, cell - width, z > 0, own, best);
                best = MinForeign(assignment, eligible, cell + width, z < height - 1, own, best);
                if (best < 0)
                    continue;
                distance[cell] = 0;
                neighbor[cell] = best;
                queue[tail++] = cell;
            }

            return tail;
        }

        private static int MinForeign(
            int[] assignment,
            bool[] eligible,
            int neighbour,
            bool inBounds,
            int own,
            int best)
        {
            if (!inBounds || !eligible[neighbour])
                return best;
            var other = assignment[neighbour];
            if (other < 0 || other == own)
                return best;
            return best < 0 || other < best ? other : best;
        }

        /// <summary>Enqueues an unvisited cell at <paramref name="nextDistance"/>.</summary>
        private static int RelaxBorderNeighbor(
            bool[] eligible,
            byte[] distance,
            int[] queue,
            int tail,
            int neighbour,
            bool inBounds,
            byte nextDistance)
        {
            if (!inBounds || !eligible[neighbour] || distance[neighbour] != BorderInterior)
                return tail;
            distance[neighbour] = nextDistance;
            queue[tail] = neighbour;
            return tail + 1;
        }

        /// <summary>
        /// Level-by-level propagation of the nearest foreign biome index. Reading only from the
        /// previous distance level makes each minimum final as soon as its level is written, so ties
        /// resolve on the lowest biome index regardless of scan order.
        /// </summary>
        private static void PropagateNearestNeighbor(
            BiomeField field,
            bool[] eligible,
            byte[] distance,
            int[] neighbor)
        {
            var width = field.Width;
            var height = field.Height;
            for (var level = 1; level <= BorderMaxDistance; level++)
            {
                for (var cell = 0; cell < distance.Length; cell++)
                {
                    if (!eligible[cell] || distance[cell] != level)
                        continue;
                    var x = cell % width;
                    var z = cell / width;
                    var best = neighbor[cell];
                    best = MinNeighborAtLevel(neighbor, distance, cell - 1, x > 0, level, best);
                    best = MinNeighborAtLevel(neighbor, distance, cell + 1, x < width - 1, level, best);
                    best = MinNeighborAtLevel(neighbor, distance, cell - width, z > 0, level, best);
                    best = MinNeighborAtLevel(neighbor, distance, cell + width, z < height - 1, level, best);
                    neighbor[cell] = best;
                }
            }
        }

        private static int MinNeighborAtLevel(
            int[] neighbor,
            byte[] distance,
            int neighbour,
            bool inBounds,
            int level,
            int best)
        {
            if (!inBounds || distance[neighbour] != level - 1)
                return best;
            var candidate = neighbor[neighbour];
            if (candidate < 0)
                return best;
            return best < 0 || candidate < best ? candidate : best;
        }

        // ---------------------------------------------------------------- majority smoothing

        /// <summary>
        /// Melts hard seams: a cell whose four neighbours hold at least three cells of one single
        /// different biome flips to that biome, unless the flip would push its own biome under its
        /// authored visible floor. Decisions are taken against a pass-start snapshot and applied in
        /// row-major order with a running quota guard, so the result is order-stable and can never
        /// delete a biome or shrink one below its floor.
        /// </summary>
        /// <param name="floors">Minimum cell count per biome, indexed by biome index.</param>
        internal static void SmoothBiomeBorders(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            int[] floors)
        {
            var snapshot = new int[assignment.Length];
            for (var pass = 0; pass < BorderSmoothingPasses; pass++)
            {
                if (!RunSmoothingPass(field, eligible, assignment, floors, snapshot))
                    return;
            }
        }

        private static bool RunSmoothingPass(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            int[] floors,
            int[] snapshot)
        {
            Array.Copy(assignment, snapshot, assignment.Length);
            var counts = CountAssigned(field.BiomeCount, snapshot, eligible);
            var changed = false;
            for (var cell = 0; cell < assignment.Length; cell++)
            {
                if (!eligible[cell])
                    continue;
                var own = assignment[cell];
                if (own < 0)
                    continue;
                var target = PickMajorityNeighbor(field, eligible, snapshot, cell);
                if (target < 0 || target == own)
                    continue;
                if (counts[own] <= FloorFor(floors, own))
                    continue;
                assignment[cell] = target;
                counts[own]--;
                counts[target]++;
                changed = true;
            }

            return changed;
        }

        private static int[] CountAssigned(int biomeCount, int[] assignment, bool[] eligible)
        {
            var counts = new int[biomeCount];
            for (var cell = 0; cell < assignment.Length; cell++)
            {
                if (!eligible[cell])
                    continue;
                var own = assignment[cell];
                if (own >= 0 && own < biomeCount)
                    counts[own]++;
            }

            return counts;
        }

        private static int FloorFor(int[] floors, int biome)
        {
            if (floors == null || biome < 0 || biome >= floors.Length)
                return 0;
            return Math.Max(0, floors[biome]);
        }

        /// <summary>
        /// Returns the biome owning at least three of the cell's four in-field neighbours, or -1.
        /// Only four neighbours exist, so at most one biome can reach three.
        /// </summary>
        private static int PickMajorityNeighbor(
            BiomeField field,
            bool[] eligible,
            int[] snapshot,
            int cell)
        {
            var width = field.Width;
            var height = field.Height;
            var x = cell % width;
            var z = cell / width;
            var own = snapshot[cell];
            var n0 = ReadNeighborValue(snapshot, eligible, cell - 1, x > 0, own);
            var n1 = ReadNeighborValue(snapshot, eligible, cell + 1, x < width - 1, own);
            var n2 = ReadNeighborValue(snapshot, eligible, cell - width, z > 0, own);
            var n3 = ReadNeighborValue(snapshot, eligible, cell + width, z < height - 1, own);
            if (n0 >= 0 && CountMatches(n0, n1, n2, n3, n0) >= 3)
                return n0;
            if (n1 >= 0 && CountMatches(n0, n1, n2, n3, n1) >= 3)
                return n1;
            if (n2 >= 0 && CountMatches(n0, n1, n2, n3, n2) >= 3)
                return n2;
            if (n3 >= 0 && CountMatches(n0, n1, n2, n3, n3) >= 3)
                return n3;
            return -1;
        }

        /// <summary>Neighbour's biome index, or -1 when out of field, locked, unassigned, or own.</summary>
        private static int ReadNeighborValue(
            int[] snapshot,
            bool[] eligible,
            int neighbour,
            bool inBounds,
            int own)
        {
            if (!inBounds || !eligible[neighbour])
                return -1;
            var other = snapshot[neighbour];
            return other == own ? -1 : other;
        }

        private static int CountMatches(int a, int b, int c, int d, int value)
        {
            var count = 0;
            if (a == value)
                count++;
            if (b == value)
                count++;
            if (c == value)
                count++;
            if (d == value)
                count++;
            return count;
        }
    }
}
