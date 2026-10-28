// Owns the once-per-tick translation of focus storey, squad occupancy and nearby houses into chunk swap
// requests. Pure and allocation-free after warm-up: weights come from caller-owned arrays, archetype keys
// are the host's precomputed chunk keys (e.g. "<archetype>#S3"), and no strings are built here.

using System;
using System.Collections.Generic;

namespace Zombera.Interiors
{
    /// <summary>
    /// One squad member the registry reports as inside a house, with the data needed to request its chunk.
    /// The weights array is indexed by storey and owned by the host.
    /// </summary>
    public readonly struct HouseOccupancySample
    {
        public readonly int houseId;
        public readonly int storey;
        public readonly int storeyCount;
        public readonly string archetypeKey;
        public readonly int[] chunkWeights;

        public HouseOccupancySample(
            int houseId,
            int storey,
            int storeyCount,
            string archetypeKey,
            int[] chunkWeights)
        {
            this.houseId = houseId;
            this.storey = storey;
            this.storeyCount = storeyCount;
            this.archetypeKey = archetypeKey;
            this.chunkWeights = chunkWeights;
        }
    }

    public static class HouseChunkRequestPlanner
    {
        /// <summary>
        /// Fills <paramref name="results"/> with this tick's chunk requests, highest priority winning when two
        /// sources name the same chunk. <paramref name="focusHouseId"/> &lt; 0 means there is no focus house.
        /// Returns the request count.
        /// </summary>
        public static int Plan(
            int focusHouseId,
            int focusStorey,
            int focusStoreyCount,
            string focusArchetype,
            int[] focusChunkWeights,
            IReadOnlyList<HouseOccupancySample> squad,
            IReadOnlyList<int> nearHouseIds,
            Func<int, (string archetype, int[] weights)> lookupNear,
            List<HouseSwapRequest> results)
        {
            if (results == null) return 0;
            results.Clear();

            if (focusHouseId >= 0)
            {
                PlanFocus(focusHouseId, focusStorey, focusStoreyCount, focusArchetype, focusChunkWeights, results);
            }

            PlanSquad(squad, results);
            PlanNear(nearHouseIds, lookupNear, results);
            return results.Count;
        }

        private static void PlanFocus(
            int houseId,
            int storey,
            int storeyCount,
            string archetypeKey,
            int[] chunkWeights,
            List<HouseSwapRequest> results)
        {
            if (storey < 0 || storeyCount <= 0 || storey >= storeyCount) return;

            var from = storey > 0 ? storey - 1 : 0;
            var last = storeyCount - 1;
            var to = storey + 1 < last ? storey + 1 : last;
            for (var chunk = from; chunk <= to; chunk++)
            {
                Add(results, houseId, chunk, HouseSwapPriority.Focus, archetypeKey,
                    WeightAt(chunkWeights, chunk));
            }
        }

        private static void PlanSquad(IReadOnlyList<HouseOccupancySample> squad, List<HouseSwapRequest> results)
        {
            if (squad == null) return;

            for (var i = 0; i < squad.Count; i++)
            {
                var sample = squad[i];
                if (sample.houseId < 0) continue;
                if (sample.storey < 0 || sample.storey >= sample.storeyCount) continue;
                Add(results, sample.houseId, sample.storey, HouseSwapPriority.SquadInside,
                    sample.archetypeKey, WeightAt(sample.chunkWeights, sample.storey));
            }
        }

        private static void PlanNear(
            IReadOnlyList<int> nearHouseIds,
            Func<int, (string archetype, int[] weights)> lookupNear,
            List<HouseSwapRequest> results)
        {
            if (nearHouseIds == null || lookupNear == null) return;

            for (var i = 0; i < nearHouseIds.Count; i++)
            {
                var houseId = nearHouseIds[i];
                if (houseId < 0) continue;

                var info = lookupNear(houseId);
                if (string.IsNullOrEmpty(info.archetype)) continue;
                Add(results, houseId, 0, HouseSwapPriority.SquadNear, info.archetype, WeightAt(info.weights, 0));
            }
        }

        private static void Add(
            List<HouseSwapRequest> results,
            int houseId,
            int storey,
            HouseSwapPriority priority,
            string archetypeKey,
            int weight)
        {
            for (var i = 0; i < results.Count; i++)
            {
                var existing = results[i];
                if (existing.houseId != houseId || existing.storey != storey) continue;
                if (priority <= existing.priority) return;

                existing.priority = priority;
                existing.weight = weight;
                if (!string.IsNullOrEmpty(archetypeKey)) existing.archetypeKey = archetypeKey;
                results[i] = existing;
                return;
            }

            results.Add(new HouseSwapRequest
            {
                houseId = houseId,
                storey = storey,
                priority = priority,
                archetypeKey = archetypeKey,
                weight = weight,
            });
        }

        private static int WeightAt(int[] weights, int storey)
        {
            if (weights == null || storey < 0 || storey >= weights.Length) return 0;
            return weights[storey] < 0 ? 0 : weights[storey];
        }
    }
}
