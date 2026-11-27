using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class BiomeRegionAllocator
    {
        /// <summary>
        /// Smooth per-slot noise added to the frontier score. The raw 4-connected growth front is a
        /// square (Manhattan metric), so equal suitability produced km-long axis-aligned borders;
        /// a low-frequency per-slot bias bends that front into a shape no grid line can follow.
        /// Two shared noise fields are rotated per biome, so the fields cost one pass over the map
        /// instead of one per biome.
        /// </summary>
        private sealed class BorderNoise
        {
            private readonly float[] _fieldA;
            private readonly float[] _fieldB;
            private readonly float[] _cos;
            private readonly float[] _sin;
            private readonly float _amplitude;

            public BorderNoise(BiomeField field, int slotCount, int seed, float cellSizeMeters)
            {
                var cellCount = field.Width * field.Height;
                _fieldA = new float[cellCount];
                _fieldB = new float[cellCount];
                _cos = new float[slotCount];
                _sin = new float[slotCount];
                _amplitude = BiomeOrganicSettings.BorderNoiseAmplitude;

                var scale = Mathf.Max(1f, cellSizeMeters) / BiomeOrganicSettings.BorderNoiseWavelengthMeters;
                var noiseA = new DeterministicNoise2D(unchecked(seed ^ 0x2F1B3C5D));
                var noiseB = new DeterministicNoise2D(unchecked(seed ^ 0x6A09E667));
                for (var z = 0; z < field.Height; z++)
                {
                    for (var x = 0; x < field.Width; x++)
                    {
                        var cell = z * field.Width + x;
                        _fieldA[cell] = SampleCentered(noiseA, x, z, scale);
                        _fieldB[cell] = SampleCentered(noiseB, x, z, scale);
                    }
                }

                for (var slot = 0; slot < slotCount; slot++)
                {
                    var angle = Hash01(seed, slot) * Mathf.PI * 2f;
                    _cos[slot] = Mathf.Cos(angle);
                    _sin[slot] = Mathf.Sin(angle);
                }
            }

            public float Sample(int cell, int slot) =>
                _amplitude * (_cos[slot] * _fieldA[cell] + _sin[slot] * _fieldB[cell]);

            private static float SampleCentered(DeterministicNoise2D noise, int x, int z, float scale) =>
                noise.Fbm(x * scale, z * scale, BiomeOrganicSettings.BorderNoiseOctaves) * 2f - 1f;

            private static float Hash01(int seed, int slot)
            {
                unchecked
                {
                    var h = (uint)seed * 0x9E3779B1u ^ (uint)slot * 0x85EBCA6Bu;
                    h ^= h >> 15;
                    h *= 0xC2B2AE35u;
                    h ^= h >> 13;
                    return (h & 0x00FFFFFF) / 16777215f;
                }
            }
        }

        /// <summary>Ecotone half-width in cells for this map's cell size.</summary>
        internal static int ResolveEcotoneHalfWidthCells(float cellSizeMeters) =>
            Mathf.Clamp(
                Mathf.RoundToInt(BiomeOrganicSettings.EcotoneHalfWidthMeters / Mathf.Max(1f, cellSizeMeters)),
                2,
                BiomeOrganicSettings.EcotoneMaxHalfWidthCells);

        /// <summary>
        /// Moves roughly half of the cells that face a seam across it, but only when the destination
        /// biome already touches them. That turns every smooth border into a chain of one-cell
        /// notches, so no stretch can lie on one allocator grid line for more than a few cells, and
        /// because the cell joins the adjacent region it can never create a detached patch. The
        /// donor keeps at least two same-biome neighbours so removing the cell cannot sever it.
        /// </summary>
        internal static void RoughenBorders(BiomeField field, bool[] eligible, int[] assignment, int seed)
        {
            var width = field.Width;
            var height = field.Height;
            var snapshot = new int[assignment.Length];
            Array.Copy(assignment, snapshot, assignment.Length);

            for (var cell = 0; cell < assignment.Length; cell++)
            {
                if (!eligible[cell])
                    continue;
                var own = snapshot[cell];
                var other = field.BiomeBorderNeighbor[cell];
                if (own < 0 || other < 0 || other == own || field.BiomeBorderDistance[cell] > 0)
                    continue;
                if (SameBiomeNeighbours(snapshot, width, height, cell, own) < 2)
                    continue;
                if (!HasNeighbour(snapshot, width, height, cell, other))
                    continue;
                if (Hash01(cell, seed) >= BiomeOrganicSettings.BorderCrinkleChance)
                    continue;
                assignment[cell] = other;
            }
        }

        /// <summary>
        /// Restores each biome's authored cell target after patch consolidation. Consolidation has
        /// to hand a biome's surplus patches to its neighbours, and which patches exist depends on
        /// the border shape, so without this repair the visible shares drift from the quota whenever
        /// the seams move. Under-target biomes claim the nearest cells from over-target neighbours,
        /// growing from their own edge, so the repair keeps every region connected.
        /// </summary>
        internal static void RepairQuotas(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            int[] targets,
            List<int> biomes)
        {
            var count = new int[field.BiomeCount];
            for (var cell = 0; cell < assignment.Length; cell++)
            {
                if (!eligible[cell])
                    continue;
                var index = assignment[cell] >= 0 ? assignment[cell] : biomes[0];
                count[index]++;
            }

            var targetByRecord = new int[field.BiomeCount];
            for (var i = 0; i < targetByRecord.Length; i++)
                targetByRecord[i] = -1;
            for (var slot = 0; slot < biomes.Count; slot++)
                targetByRecord[biomes[slot]] = targets[slot];

            var order = new int[biomes.Count];
            for (var i = 0; i < order.Length; i++)
                order[i] = i;
            Array.Sort(order, (a, b) =>
            {
                var needA = targets[a] - count[biomes[a]];
                var needB = targets[b] - count[biomes[b]];
                return needA != needB ? needB - needA : biomes[a] - biomes[b];
            });

            for (var i = 0; i < order.Length; i++)
            {
                var record = biomes[order[i]];
                var deficit = targets[order[i]] - count[record];
                if (deficit > 0)
                    ClaimNearest(field, eligible, assignment, count, targetByRecord, record, deficit);
            }
        }

        private static void ClaimNearest(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            int[] count,
            int[] targetByRecord,
            int record,
            int deficit)
        {
            var width = field.Width;
            var height = field.Height;
            var cellCount = assignment.Length;
            var queue = new int[cellCount];
            var seen = new bool[cellCount];
            var tail = 0;
            for (var cell = 0; cell < cellCount; cell++)
            {
                if (!eligible[cell] || assignment[cell] != record)
                    continue;
                seen[cell] = true;
                queue[tail++] = cell;
            }

            var head = 0;
            while (head < tail && deficit > 0)
            {
                var cell = queue[head++];
                var x = cell % width;
                var z = cell / width;
                for (var n = 0; n < 4; n++)
                {
                    var neighbour = n == 0 ? cell - 1 : n == 1 ? cell + 1 : n == 2 ? cell - width : cell + width;
                    var inBounds = n == 0 ? x > 0 : n == 1 ? x < width - 1 : n == 2 ? z > 0 : z < height - 1;
                    if (!inBounds || !eligible[neighbour] || seen[neighbour])
                        continue;
                    seen[neighbour] = true;
                    var owner = assignment[neighbour];
                    if (owner == record)
                    {
                        queue[tail++] = neighbour;
                        continue;
                    }
                    if (owner < 0 || targetByRecord[owner] < 0 || count[owner] <= targetByRecord[owner])
                        continue;

                    assignment[neighbour] = record;
                    count[owner]--;
                    count[record]++;
                    deficit--;
                    queue[tail++] = neighbour;
                    if (deficit == 0)
                        return;
                }
            }
        }

        private static int SameBiomeNeighbours(
            int[] assignment, int width, int height, int cell, int biome)
        {
            var x = cell % width;
            var z = cell / width;
            var count = 0;
            if (x > 0 && assignment[cell - 1] == biome)
                count++;
            if (x < width - 1 && assignment[cell + 1] == biome)
                count++;
            if (z > 0 && assignment[cell - width] == biome)
                count++;
            if (z < height - 1 && assignment[cell + width] == biome)
                count++;
            return count;
        }

        private static bool HasNeighbour(int[] assignment, int width, int height, int cell, int biome)
        {
            var x = cell % width;
            var z = cell / width;
            return (x > 0 && assignment[cell - 1] == biome) ||
                (x < width - 1 && assignment[cell + 1] == biome) ||
                (z > 0 && assignment[cell - width] == biome) ||
                (z < height - 1 && assignment[cell + width] == biome);
        }

        private static float Hash01(int cell, int seed)
        {
            unchecked
            {
                var h = (uint)cell * 0x9E3779B1u ^ (uint)seed * 0x85EBCA6Bu;
                h ^= h >> 15;
                h *= 0xC2B2AE35u;
                h ^= h >> 13;
                return (h & 0x00FFFFFF) / 16777215f;
            }
        }
    }
}
