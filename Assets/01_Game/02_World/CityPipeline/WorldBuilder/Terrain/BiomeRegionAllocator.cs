using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Deterministic, quota-aware land biome region allocator.
    ///
    /// Replaces per-cell curve argmax with a single authority: every allocatable land cell ends up
    /// owned by exactly one biome, chosen so that each biome receives a contiguous region sized
    /// inside its authored <see cref="WorldBiomeRecord.MinLandSharePercent"/> /
    /// <see cref="WorldBiomeRecord.MaxLandSharePercent"/> budget. Ocean and Shore cells arrive
    /// locked (coastal hydrology owns them) and the CityArea overlay never enters the field.
    /// </summary>
    public static partial class BiomeRegionAllocator
    {
        private const float ShareTotalEpsilon = 0.01f;
        private const int TargetStreamSalt = 0x51ED2701;

        /// <summary>Allocates the natural biome field. Throws when the profile cannot be honoured.</summary>
        public static void Allocate(in BiomeRegionAllocationArgs args)
        {
            var field = args.Field;
            if (field == null)
                throw new ArgumentNullException(nameof(field));

            var records = args.Records;
            if (records == null || records.Count == 0)
                return;

            var biomes = CollectAllocatableBiomes(records);
            if (biomes.Count == 0)
                return;

            if (!TryValidateLandShares(records, out var error))
                throw new WorldBuildStageException(WorldBuildStageId.ClassifyBiomesAndBuildability, error);

            var cellCount = field.Width * field.Height;
            var eligible = BuildEligibleMask(args.LockedCells, cellCount);
            var landCells = CountEligible(eligible);
            EnsureEnoughLandForEveryBiome(biomes, landCells);

            var targets = ComputeTargets(records, biomes, landCells, args.Seed, out var floors);
            var assignment = new int[cellCount];
            for (var i = 0; i < cellCount; i++)
                assignment[i] = -1;

            var borderNoise = new BorderNoise(field, biomes.Count, args.Seed, args.CellSizeMeters);
            var growth = new RegionGrowth(
                field, biomes, eligible, assignment, targets, floors, args.Seed, args.CompactnessBias,
                borderNoise);
            growth.Run();

            var minPatchCells = ResolveMinPatchCells(args.CellSizeMeters, args.MinPatchKm2);
            var singlePatch = args.SinglePatchPerBiome && !BiomeOrganicSettings.PreserveQuotaAreas;
            ConsolidatePatches(
                field,
                eligible,
                assignment,
                field.BiomeCount,
                minPatchCells,
                singlePatch);

            // Border distances describe the consolidated shape, so the painter feathers the real
            // seam. The majority filter then melts single-cell jaggies, consolidation runs again to
            // keep the "one solid region per biome" invariant, and the distances are recomputed so
            // the painted gradient follows the smoothed field. Roughening runs last so the majority
            // filter cannot melt the one-cell notches that keep a border off a single grid line.
            var floorsByBiome = BuildFloorLookup(field.BiomeCount, biomes, floors, minPatchCells);
            SmoothBiomeBorders(field, eligible, assignment, floorsByBiome);
            ConsolidatePatches(
                field,
                eligible,
                assignment,
                field.BiomeCount,
                minPatchCells,
                singlePatch);
            RepairQuotas(field, eligible, assignment, targets, biomes);
            ComputeBorderFields(field, eligible, assignment);
            RoughenBorders(field, eligible, assignment, args.Seed);
            ComputeBorderFields(field, eligible, assignment);

            WriteAllocation(
                field, eligible, assignment, biomes, ResolveEcotoneHalfWidthCells(args.CellSizeMeters));
            ExportAllocation(field, eligible, assignment, targets, biomes, args);
        }

        /// <summary>
        /// Publishes the quota the allocator was given and the cells each biome actually kept, so a
        /// gate can prove the new border shaping did not steal area from any biome. The target path
        /// is untouched by the organic-border work, so these targets are the baseline allocation.
        /// </summary>
        private static void ExportAllocation(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            int[] targets,
            List<int> biomes,
            in BiomeRegionAllocationArgs args)
        {
            if (!WorldFeatureExport.Enabled)
                return;

            var finalCells = new int[field.BiomeCount];
            for (var cell = 0; cell < assignment.Length; cell++)
            {
                if (!eligible[cell])
                    continue;
                var index = assignment[cell] >= 0 ? assignment[cell] : biomes[0];
                finalCells[index]++;
            }

            var json = new System.Text.StringBuilder(512);
            json.Append("{\"seed\":").Append(args.Seed)
                .Append(",\"cellSizeMeters\":")
                .Append(args.CellSizeMeters.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture))
                .Append(",\"ecotoneHalfWidthCells\":")
                .Append(ResolveEcotoneHalfWidthCells(args.CellSizeMeters))
                .Append(",\"biomes\":[");
            for (var slot = 0; slot < biomes.Count; slot++)
            {
                if (slot > 0)
                    json.Append(',');
                var index = biomes[slot];
                json.Append("{\"id\":\"").Append(field.BiomeStableIds[index])
                    .Append("\",\"targetCells\":").Append(targets[slot])
                    .Append(",\"finalCells\":").Append(finalCells[index])
                    .Append('}');
            }

            json.Append("]}");
            WorldFeatureExport.Write("w4_biomes", json.ToString());
        }

        /// <summary>
        /// Expands the per-quota floors into a biome-index lookup, raising each entry to at least the
        /// authored visible-patch floor so smoothing can never shrink a region below what the world
        /// is willing to draw.
        /// </summary>
        private static int[] BuildFloorLookup(int biomeCount, List<int> biomes, int[] floors, int minPatchCells)
        {
            var lookup = new int[biomeCount];
            for (var i = 0; i < biomes.Count && i < floors.Length; i++)
            {
                var index = biomes[i];
                if (index < 0 || index >= biomeCount)
                    continue;
                lookup[index] = Mathf.Max(floors[i], minPatchCells);
            }

            return lookup;
        }

        /// <summary>Converts the authored visible-patch floor from km2 into planning cells.</summary>
        internal static int ResolveMinPatchCells(float cellSizeMeters, float minPatchKm2)
        {
            if (cellSizeMeters <= 0.01f || minPatchKm2 <= 0f)
                return 1;
            var cellsPerKm2 = 1_000_000f / (cellSizeMeters * cellSizeMeters);
            return Mathf.Max(1, Mathf.RoundToInt(minPatchKm2 * cellsPerKm2));
        }

        // ---------------------------------------------------------------- profile plan

        /// <summary>Record indices that take part in quota allocation, in palette order.</summary>
        public static List<int> CollectAllocatableBiomes(IReadOnlyList<WorldBiomeRecord> records)
        {
            var list = new List<int>(records?.Count ?? 0);
            if (records == null)
                return list;

            for (var i = 0; i < records.Count; i++)
            {
                var record = records[i];
                if (record == null || !record.IsAllocatedLandBiome)
                    continue;
                list.Add(i);
            }

            return list;
        }

        /// <summary>
        /// Validates the authored land-share budget. Every land biome needs a positive minimum that
        /// does not exceed its maximum, total minima must fit inside 100%, and total maxima must be
        /// able to cover 100%.
        /// </summary>
        public static bool TryValidateLandShares(IReadOnlyList<WorldBiomeRecord> records, out string error)
        {
            error = null;
            var biomes = CollectAllocatableBiomes(records);
            if (biomes.Count == 0)
            {
                error = "Biome region allocation failed: the palette has no allocatable land biomes.";
                return false;
            }

            var totalMin = 0f;
            var totalMax = 0f;
            for (var i = 0; i < biomes.Count; i++)
            {
                var record = records[biomes[i]];
                if (!TryValidateRecord(record, out error))
                    return false;
                totalMin += record.MinLandSharePercent;
                totalMax += record.MaxLandSharePercent;
            }

            if (totalMin > 100f + ShareTotalEpsilon)
            {
                error =
                    $"Biome region allocation failed: authored minimum land shares total {totalMin:0.##}% " +
                    "which exceeds 100%. Lower Min Land Share Percent on one or more biomes.";
                return false;
            }

            if (totalMax < 100f - ShareTotalEpsilon)
            {
                error =
                    $"Biome region allocation failed: authored maximum land shares total only {totalMax:0.##}% " +
                    "so they cannot cover the map. Raise Max Land Share Percent on one or more biomes.";
                return false;
            }

            return true;
        }

        private static bool TryValidateRecord(WorldBiomeRecord record, out string error)
        {
            error = null;
            if (!(record.MinLandSharePercent > 0f))
            {
                error =
                    $"Biome region allocation failed: land biome '{record.StableId}' has " +
                    $"Min Land Share Percent {record.MinLandSharePercent:0.##}. Every allocatable land biome " +
                    "needs a positive minimum so it is guaranteed to appear.";
                return false;
            }

            if (record.MinLandSharePercent > record.MaxLandSharePercent)
            {
                error =
                    $"Biome region allocation failed: land biome '{record.StableId}' has " +
                    $"Min Land Share Percent {record.MinLandSharePercent:0.##} above " +
                    $"Max Land Share Percent {record.MaxLandSharePercent:0.##}.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Fails loudly only when the map physically cannot carry every required biome. An authored
        /// minimum that does not fit is scaled down instead, because the hard guarantee is that every
        /// biome appears somewhere — not that every biome hits its full share on a tiny map.
        /// </summary>
        private static void EnsureEnoughLandForEveryBiome(List<int> biomes, int landCells)
        {
            if (landCells >= biomes.Count)
                return;

            throw new WorldBuildStageException(
                WorldBuildStageId.ClassifyBiomesAndBuildability,
                $"Biome region allocation failed: {biomes.Count} land biomes are required but the map only " +
                $"has {landCells} allocatable land cells. Generate a larger map or reduce the number of " +
                "natural biomes in the palette.");
        }

        // ---------------------------------------------------------------- quota targets

        /// <summary>
        /// Samples one deterministic share per biome inside its authored range, converts it to cells,
        /// then redistributes the integer rounding remainder while keeping every quota inside its
        /// range. Quotas sum to <paramref name="landCells"/> whenever the ranges allow it.
        /// </summary>
        /// <param name="floors">
        /// Guaranteed per-biome cell minimums. These match the authored minima on normal maps and are
        /// scaled down proportionally (never below one cell) only when the map is too small.
        /// </param>
        public static int[] ComputeTargets(
            IReadOnlyList<WorldBiomeRecord> records,
            IReadOnlyList<int> biomes,
            int landCells,
            int seed,
            out int[] floors)
        {
            var count = biomes.Count;
            var targets = new int[count];
            floors = new int[count];
            var ceilings = new int[count];
            var rng = new DeterministicRng(unchecked(seed ^ TargetStreamSalt));

            for (var i = 0; i < count; i++)
            {
                var record = records[biomes[i]];
                floors[i] = Mathf.CeilToInt(landCells * record.MinLandSharePercent / 100f);
                ceilings[i] = Mathf.Max(floors[i], Mathf.FloorToInt(landCells * record.MaxLandSharePercent / 100f));
            }

            FitFloorsToLand(floors, ceilings, landCells);

            for (var i = 0; i < count; i++)
            {
                var record = records[biomes[i]];
                var share = Mathf.Lerp(record.MinLandSharePercent, record.MaxLandSharePercent, rng.NextFloat01());
                targets[i] = Mathf.Clamp(Mathf.RoundToInt(landCells * share / 100f), floors[i], ceilings[i]);
            }

            var total = 0;
            for (var i = 0; i < count; i++)
                total += targets[i];

            if (total < landCells)
                DistributeRemainder(targets, ceilings, landCells - total);
            else if (total > landCells)
                DistributeRemainder(targets, floors, total - landCells, subtract: true);

            return targets;
        }

        /// <summary>
        /// Shrinks authored floors when their total exceeds the available land, keeping at least one
        /// cell per biome and never letting a floor pass its ceiling.
        /// </summary>
        private static void FitFloorsToLand(int[] floors, int[] ceilings, int landCells)
        {
            var total = 0;
            for (var i = 0; i < floors.Length; i++)
                total += floors[i];

            if (total <= landCells)
                return;

            var scaled = 0;
            for (var i = 0; i < floors.Length; i++)
            {
                floors[i] = Mathf.Max(1, Mathf.RoundToInt(landCells * floors[i] / (float)total));
                scaled += floors[i];
            }

            while (scaled > landCells)
            {
                var largest = -1;
                for (var i = 0; i < floors.Length; i++)
                {
                    if (floors[i] <= 1)
                        continue;
                    if (largest < 0 || floors[i] > floors[largest])
                        largest = i;
                }

                if (largest < 0)
                    break;
                floors[largest]--;
                scaled--;
            }

            for (var i = 0; i < floors.Length; i++)
            {
                if (ceilings[i] < floors[i])
                    ceilings[i] = floors[i];
            }
        }

        /// <summary>
        /// Hands out (or removes) <paramref name="amount"/> cells proportionally to each biome's
        /// remaining headroom (or slack), finishing with largest-remainder rounding. Bounded by
        /// <paramref name="limits"/> so quotas never leave their authored range.
        /// </summary>
        private static void DistributeRemainder(int[] targets, int[] limits, int amount, bool subtract = false)
        {
            var count = targets.Length;
            var capacity = 0L;
            for (var i = 0; i < count; i++)
                capacity += Math.Max(0, subtract ? targets[i] - limits[i] : limits[i] - targets[i]);

            if (capacity <= 0L)
                return;

            if (amount > capacity)
                amount = (int)capacity;

            var remainders = new double[count];
            var placed = 0;
            for (var i = 0; i < count; i++)
            {
                var headroom = Math.Max(0, subtract ? targets[i] - limits[i] : limits[i] - targets[i]);
                if (headroom == 0)
                {
                    remainders[i] = -1d;
                    continue;
                }

                var exact = (double)amount * headroom / capacity;
                var take = (int)Math.Floor(exact);
                if (take > headroom)
                    take = headroom;

                if (subtract)
                    targets[i] -= take;
                else
                    targets[i] += take;

                placed += take;
                remainders[i] = exact - take;
            }

            var leftover = amount - placed;
            while (leftover > 0)
            {
                var best = -1;
                var bestRemainder = -1d;
                for (var i = 0; i < count; i++)
                {
                    if (remainders[i] <= bestRemainder)
                        continue;
                    if (!HasHeadroom(targets, limits, i, subtract))
                        continue;
                    bestRemainder = remainders[i];
                    best = i;
                }

                if (best < 0)
                    break;

                targets[best] += subtract ? -1 : 1;
                remainders[best] = -1d;
                leftover--;
            }
        }

        private static bool HasHeadroom(int[] targets, int[] limits, int index, bool subtract) =>
            subtract ? targets[index] > limits[index] : targets[index] < limits[index];

        // ---------------------------------------------------------------- eligible mask

        private static bool[] BuildEligibleMask(bool[] lockedCells, int cellCount)
        {
            var eligible = new bool[cellCount];
            for (var i = 0; i < cellCount; i++)
                eligible[i] = lockedCells == null || !lockedCells[i];
            return eligible;
        }

        private static int CountEligible(bool[] eligible)
        {
            var total = 0;
            for (var i = 0; i < eligible.Length; i++)
            {
                if (eligible[i])
                    total++;
            }

            return total;
        }

        // ---------------------------------------------------------------- write-out

        /// <summary>
        /// Publishes one dominant biome per allocated cell plus a soft ecotone band: within
        /// <paramref name="ecotoneHalfWidth"/> cells of a seam the cell carries a complementary
        /// share of the biome across that seam, so every consumer that samples the weights paints a
        /// gradient instead of a cut. The dominant index still names the same winner.
        /// </summary>
        private static void WriteAllocation(
            BiomeField field,
            bool[] eligible,
            int[] assignment,
            List<int> biomes,
            int ecotoneHalfWidth)
        {
            var fallback = biomes[0];
            for (var cell = 0; cell < assignment.Length; cell++)
            {
                if (!eligible[cell])
                    continue;

                var recordIndex = assignment[cell];
                if (recordIndex < 0)
                    recordIndex = fallback;

                for (var b = 0; b < field.BiomeCount; b++)
                    field.Weights[field.WeightIndex(cell, b)] = 0f;

                var neighbor = field.BiomeBorderNeighbor[cell];
                var distance = field.BiomeBorderDistance[cell];
                if (neighbor >= 0 && neighbor != recordIndex && neighbor < field.BiomeCount &&
                    distance <= ecotoneHalfWidth)
                {
                    var t = Mathf.Clamp01((distance + 0.5f) / ecotoneHalfWidth);
                    var foreign = 0.5f * (1f - t * t * (3f - 2f * t));
                    field.Weights[field.WeightIndex(cell, recordIndex)] = 1f - foreign;
                    field.Weights[field.WeightIndex(cell, neighbor)] = foreign;
                }
                else
                {
                    field.Weights[field.WeightIndex(cell, recordIndex)] = 1f;
                }

                field.DominantBiomeIndex[cell] = recordIndex;
            }
        }
    }
}
