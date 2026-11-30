using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Global post-collection cross-run utility-pole deduplication (14.0 m minimum separation)
    ///     with deterministic wire-degree priority, span endpoint remapping, self-loop / short-span
    ///     pruning, and undirected wire deduplication.
    /// </summary>
    public static partial class CityPowerLinePlacer
    {
        public const float CrossRunPoleMinSpacingMeters = 14.0f;
        private const float DedupeGridCellMeters = 16.0f;
        private const float MinRemappedWireSpanMeters = 1.5f;

        /// <summary>
        ///     Merges/prunes cross-run utility poles closer than <paramref name="minSpacingMeters"/>,
        ///     keeping higher wire-degree poles first (ties broken deterministically by XZ), then
        ///     remaps every wire span to the surviving poles while removing degenerate/duplicate spans.
        /// </summary>
        internal static List<PoleCandidate> DeduplicatePolesAndRemapSpans(
            IReadOnlyList<PoleCandidate> rawPoles,
            IReadOnlyList<(int A, int B)> rawSpans,
            float minSpacingMeters,
            out List<(int A, int B)> remappedSpans)
        {
            remappedSpans = new List<(int A, int B)>(rawSpans != null ? rawSpans.Count : 0);
            if (rawPoles == null || rawPoles.Count == 0)
                return new List<PoleCandidate>(0);

            var degrees = CountWireDegrees(rawPoles.Count, rawSpans);
            var order = BuildPriorityOrder(rawPoles, degrees);

            var kept = new List<PoleCandidate>(rawPoles.Count);
            var keptGrid = new Dictionary<long, List<int>>(rawPoles.Count / 2 + 1);
            var remap = new int[rawPoles.Count];

            for (var o = 0; o < order.Length; o++)
            {
                var rawIdx = order[o];
                var pole = rawPoles[rawIdx];
                var mergeTarget = FindNearestKeptPoleIndex(kept, keptGrid, pole.PositionXZ, minSpacingMeters);
                if (mergeTarget >= 0)
                {
                    remap[rawIdx] = mergeTarget;
                    continue;
                }

                var newIdx = kept.Count;
                kept.Add(pole);
                remap[rawIdx] = newIdx;
                InsertPoleIntoGrid(keptGrid, pole.PositionXZ, newIdx);
            }

            RemapAndFilterSpans(kept, rawSpans, remap, remappedSpans);
            return kept;
        }

        private static int[] CountWireDegrees(int poleCount, IReadOnlyList<(int A, int B)> spans)
        {
            var deg = new int[poleCount];
            if (spans == null)
                return deg;

            for (var i = 0; i < spans.Count; i++)
            {
                var a = spans[i].A;
                var b = spans[i].B;
                if (a >= 0 && a < poleCount) deg[a]++;
                if (b >= 0 && b < poleCount) deg[b]++;
            }
            return deg;
        }

        private static int[] BuildPriorityOrder(IReadOnlyList<PoleCandidate> poles, int[] degrees)
        {
            var order = new int[poles.Count];
            for (var i = 0; i < order.Length; i++)
                order[i] = i;

            Array.Sort(order, (a, b) =>
            {
                var cmp = degrees[b].CompareTo(degrees[a]);
                if (cmp != 0) return cmp;
                cmp = poles[a].PositionXZ.x.CompareTo(poles[b].PositionXZ.x);
                return cmp != 0 ? cmp : poles[a].PositionXZ.y.CompareTo(poles[b].PositionXZ.y);
            });
            return order;
        }

        private static int FindNearestKeptPoleIndex(
            List<PoleCandidate> kept, Dictionary<long, List<int>> grid, Vector2 pos, float maxDistMeters)
        {
            var gx = Mathf.FloorToInt(pos.x / DedupeGridCellMeters);
            var gz = Mathf.FloorToInt(pos.y / DedupeGridCellMeters);
            var bestD2 = maxDistMeters * maxDistMeters;
            var best = -1;

            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!grid.TryGetValue(DedupeCellKey(gx + ox, gz + oz), out var bucket))
                    continue;
                for (var k = 0; k < bucket.Count; k++)
                {
                    var idx = bucket[k];
                    var d2 = (kept[idx].PositionXZ - pos).sqrMagnitude;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        best = idx;
                    }
                }
            }
            return best;
        }

        private static void InsertPoleIntoGrid(Dictionary<long, List<int>> grid, Vector2 pos, int keptIdx)
        {
            var key = DedupeCellKey(
                Mathf.FloorToInt(pos.x / DedupeGridCellMeters),
                Mathf.FloorToInt(pos.y / DedupeGridCellMeters));
            if (!grid.TryGetValue(key, out var bucket))
                grid[key] = bucket = new List<int>(4);
            bucket.Add(keptIdx);
        }

        private static void RemapAndFilterSpans(
            List<PoleCandidate> kept,
            IReadOnlyList<(int A, int B)> rawSpans,
            int[] remap,
            List<(int A, int B)> dst)
        {
            if (rawSpans == null || rawSpans.Count == 0)
                return;

            var minD2 = MinRemappedWireSpanMeters * MinRemappedWireSpanMeters;
            var seenEdges = new HashSet<long>();
            for (var i = 0; i < rawSpans.Count; i++)
            {
                var rawA = rawSpans[i].A;
                var rawB = rawSpans[i].B;
                if (rawA < 0 || rawA >= remap.Length || rawB < 0 || rawB >= remap.Length)
                    continue;

                var na = remap[rawA];
                var nb = remap[rawB];
                if (na == nb)
                    continue;
                if ((kept[na].PositionXZ - kept[nb].PositionXZ).sqrMagnitude < minD2)
                    continue;

                var lo = na < nb ? na : nb;
                var hi = na < nb ? nb : na;
                var edgeKey = ((long)lo << 32) | (uint)hi;
                if (seenEdges.Add(edgeKey))
                    dst.Add((na, nb));
            }
        }

        private static long DedupeCellKey(int gx, int gz) => ((long)gx << 32) ^ (uint)gz;
    }
}
