using System;
using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class BiomeRegionAllocator
    {
        private const int MaxCleanupPasses = 8;

        /// <summary>
        /// Reshapes the raw allocation into solid, well-defined regions:
        ///
        /// * patches below the authored visible-patch floor are absorbed into the neighbour they
        ///   share the most border with (never a biome's largest patch), which removes the stray
        ///   slivers that frontier growth leaves behind; and
        /// * when <c>singlePatchPerBiome</c> is set, every non-largest patch of a biome is absorbed
        ///   the same way, so each biome reads as one solid area that transitions into its neighbours.
        ///
        /// Absorption always targets a neighbour whose own patch is that biome's largest (a stable
        /// region) when one exists, so the merge converges instead of shuffling slivers around.
        /// </summary>
        internal static void ConsolidatePatches(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            int biomeCount,
            int minPatchCells,
            bool singlePatchPerBiome)
        {
            for (var pass = 0; pass < MaxCleanupPasses; pass++)
            {
                var components = LabelPatches(field, eligible, assignment, biomeCount);
                if (components == null)
                    return;
                if (!AbsorbWeakPatches(field, eligible, assignment, components, minPatchCells, singlePatchPerBiome))
                    return;
            }
        }

        // ---------------------------------------------------------------- patch labelling

        private sealed class PatchSet
        {
            public int[] Label;
            public int[] Cells;
            public int[] Start;
            public int[] Size;
            public int[] Record;
            public int[] LargestOfRecord;
            public int Count;
        }

        private static void TryVisit(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            int[] label,
            int[] queue,
            int neighbour,
            bool inBounds,
            int patch,
            int record,
            ref int tail)
        {
            if (!inBounds || !eligible[neighbour] || label[neighbour] >= 0)
                return;
            if (assignment[neighbour] != record)
                return;
            label[neighbour] = patch;
            queue[tail++] = neighbour;
        }

        private static PatchSet LabelPatches(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            int biomeCount)
        {
            var cellCount = assignment.Length;
            var set = new PatchSet
            {
                Label = new int[cellCount],
                LargestOfRecord = new int[biomeCount]
            };
            for (var i = 0; i < cellCount; i++)
                set.Label[i] = -1;
            for (var i = 0; i < biomeCount; i++)
                set.LargestOfRecord[i] = -1;

            var queue = new int[cellCount];
            var sizes = new List<int>(64);
            var record = new List<int>(64);
            var width = field.Width;
            var height = field.Height;

            for (var cell = 0; cell < cellCount; cell++)
            {
                if (!eligible[cell] || set.Label[cell] >= 0)
                    continue;

                var patch = sizes.Count;
                var own = assignment[cell];
                var head = 0;
                var tail = 0;
                queue[tail++] = cell;
                set.Label[cell] = patch;

                while (head < tail)
                {
                    var current = queue[head++];
                    var x = current % width;
                    var z = current / width;
                    TryVisit(field, eligible, assignment, set.Label, queue, current - 1, x > 0, patch, own, ref tail);
                    TryVisit(field, eligible, assignment, set.Label, queue, current + 1, x < width - 1, patch, own, ref tail);
                    TryVisit(field, eligible, assignment, set.Label, queue, current - width, z > 0, patch, own, ref tail);
                    TryVisit(field, eligible, assignment, set.Label, queue, current + width, z < height - 1, patch, own, ref tail);
                }

                sizes.Add(tail);
                record.Add(own);
            }

            set.Count = sizes.Count;
            if (set.Count == 0)
                return null;

            set.Size = sizes.ToArray();
            set.Record = record.ToArray();
            for (var patch = 0; patch < set.Count; patch++)
            {
                var own = set.Record[patch];
                if (own < 0 || own >= biomeCount)
                    continue;
                var largest = set.LargestOfRecord[own];
                if (largest < 0 || set.Size[patch] > set.Size[largest])
                    set.LargestOfRecord[own] = patch;
            }

            set.Start = new int[set.Count];
            var offset = 0;
            for (var patch = 0; patch < set.Count; patch++)
            {
                set.Start[patch] = offset;
                offset += set.Size[patch];
            }

            set.Cells = new int[offset];
            var cursor = new int[set.Count];
            for (var cell = 0; cell < cellCount; cell++)
            {
                if (!eligible[cell])
                    continue;
                var patch = set.Label[cell];
                set.Cells[set.Start[patch] + cursor[patch]++] = cell;
            }

            return set;
        }

        // ---------------------------------------------------------------- absorption

        /// <summary>Absorbs every patch that fails the solidity rules. Returns true when anything moved.</summary>
        private static bool AbsorbWeakPatches(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            PatchSet set,
            int minPatchCells,
            bool singlePatchPerBiome)
        {
            var movedAny = false;
            var borders = new int[field.BiomeCount];
            var stable = new bool[field.BiomeCount];
            var width = field.Width;
            var height = field.Height;

            for (var patch = 0; patch < set.Count; patch++)
            {
                if (!ShouldAbsorb(set, patch, minPatchCells, singlePatchPerBiome))
                    continue;

                var target = PickAbsorbTarget(field, eligible, set, patch, borders, stable, width, height);
                if (target < 0)
                    continue;

                Reassign(set, patch, target, assignment);
                movedAny = true;
            }

            return movedAny;
        }

        private static bool ShouldAbsorb(PatchSet set, int patch, int minPatchCells, bool singlePatchPerBiome)
        {
            var own = set.Record[patch];
            if (own < 0)
                return false;

            // A biome's largest patch always survives: it is the visible region and the one the
            // classifier's presence guarantee is built on.
            if (set.LargestOfRecord[own] == patch)
                return false;

            return singlePatchPerBiome || set.Size[patch] < minPatchCells;
        }

        /// <summary>
        /// Prefers a neighbour whose adjacent patch is that biome's largest (stable) region, then the
        /// biggest shared border, then the lowest record index so the merge is deterministic.
        /// </summary>
        private static int PickAbsorbTarget(
            BiomeField field,
            bool[] eligible,
            PatchSet set,
            int patch,
            int[] borders,
            bool[] stable,
            int width,
            int height)
        {
            var own = set.Record[patch];
            Array.Clear(borders, 0, borders.Length);
            Array.Clear(stable, 0, stable.Length);
            var start = set.Start[patch];
            var end = start + set.Size[patch];

            for (var i = start; i < end; i++)
            {
                var cell = set.Cells[i];
                var x = cell % width;
                var z = cell / width;
                TallyNeighbour(field, eligible, set, patch, own, cell - 1, x > 0, borders, stable);
                TallyNeighbour(field, eligible, set, patch, own, cell + 1, x < width - 1, borders, stable);
                TallyNeighbour(field, eligible, set, patch, own, cell - width, z > 0, borders, stable);
                TallyNeighbour(field, eligible, set, patch, own, cell + width, z < height - 1, borders, stable);
            }

            return ChooseTarget(set, borders, stable);
        }

        private static void TallyNeighbour(
            BiomeField field,
            bool[] eligible,
            PatchSet set,
            int patch,
            int own,
            int neighbour,
            bool inBounds,
            int[] borders,
            bool[] stable)
        {
            if (!inBounds || !eligible[neighbour] || set.Label[neighbour] == patch)
                return;
            var other = set.Label[neighbour];
            if (other < 0)
                return;
            var record = set.Record[other];
            if (record < 0 || record == own || record >= field.BiomeCount)
                return;

            borders[record]++;
            if (set.LargestOfRecord[record] == other)
                stable[record] = true;
        }

        private static int ChooseTarget(PatchSet set, int[] borders, bool[] stable)
        {
            var best = -1;
            var bestStable = false;
            var bestBorder = 0;
            for (var record = 0; record < borders.Length; record++)
            {
                var border = borders[record];
                if (border <= 0)
                    continue;

                var isStable = stable[record];
                if (best >= 0)
                {
                    if (isStable != bestStable)
                    {
                        if (!isStable)
                            continue;
                    }
                    else if (border < bestBorder || (border == bestBorder && record > best))
                    {
                        continue;
                    }
                }

                best = record;
                bestStable = isStable;
                bestBorder = border;
            }

            return best;
        }

        private static void Reassign(PatchSet set, int patch, int target, int[] assignment)
        {
            var start = set.Start[patch];
            var end = start + set.Size[patch];
            for (var i = start; i < end; i++)
                assignment[set.Cells[i]] = target;
        }
    }
}
