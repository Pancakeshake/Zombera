using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    // P15 R12 (review Q8): two town networks that a river splits, with no road between them, get one bridge where
    // their streets come closest across it. P9's facing-end bridges need stubs at the bank; these streets stop short.
    public static partial class CityGroundModel
    {
        private const float SplitNetworkMinMeters = 400f;
        private const float SplitSampleMeters = 5f;
        private const float SplitBankReachMeters = 40f;

        private readonly struct StreetSample
        {
            public readonly int Road;
            public readonly Vector2 XZ;
            public StreetSample(int road, Vector2 xz) => (Road, XZ) = (road, xz);
        }

        public static List<RoadPolyline> BridgeRiverSplitNetworks(List<RoadPolyline> roads, HydrologyPlan water,
            IEnumerable<CityGroundLot> lots)
        {
            var added = new List<RoadPolyline>();
            if (roads == null || water?.WaterClass == null)
                return added;
            var samples = SampleRoads(roads);
            var parent = JoinedRoads(roads.Count, samples);
            var bankSamples = BankStreetSamples(roads, samples, parent, water);
            var candidates = SplitCandidates(bankSamples, parent, water);
            if (candidates.Count == 0)
                return added;
            var outlines = LotOutlines(lots);
            var bridgeMids = new List<Vector2>();
            foreach (var road in roads)
                if (road.isOrganicRiverBridge && road.pointsXZ.Count >= 2)
                    bridgeMids.Add((road.pointsXZ[0] + road.pointsXZ[^1]) * 0.5f);
            var nextId = 0;
            foreach (var road in roads)
                nextId = Mathf.Max(nextId, road.id + 1);
            foreach (var (_, a, b) in candidates)
            {
                var sa = bankSamples[a];
                var sb = bankSamples[b];
                var mid = (sa.XZ + sb.XZ) * 0.5f;
                if (Find(parent, sa.Road) == Find(parent, sb.Road) || NearBridge(bridgeMids, mid) ||
                    CrossesLot(outlines, sa.XZ, sb.XZ, water))
                    continue;
                var bridge = SplitBridge(nextId + added.Count, roads[sa.Road], sa.XZ, roads[sb.Road], sb.XZ);
                parent[Find(parent, sa.Road)] = Find(parent, sb.Road);
                roads.Add(bridge);
                added.Add(bridge);
                bridgeMids.Add(mid);
            }

            return added;
        }

        private static List<StreetSample> SampleRoads(List<RoadPolyline> roads)
        {
            var samples = new List<StreetSample>();
            for (var r = 0; r < roads.Count; r++)
            {
                var q = roads[r].pointsXZ;
                for (var i = 1; i < q.Count; i++)
                {
                    var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(q[i - 1], q[i]) / SplitSampleMeters));
                    for (var s = i == 1 ? 0 : 1; s <= steps; s++)
                        samples.Add(new StreetSample(r, Vector2.Lerp(q[i - 1], q[i], s / (float)steps)));
                }
            }

            return samples;
        }

        // Roads whose samples come within ~3 m share a network; highways and bridges join networks too.
        private static int[] JoinedRoads(int count, List<StreetSample> samples)
        {
            var parent = new int[count];
            for (var i = 0; i < count; i++)
                parent[i] = i;
            var keys = new Dictionary<Vector2Int, int>();
            foreach (var sample in samples)
            {
                var key = new Vector2Int(Mathf.FloorToInt(sample.XZ.x / 3f), Mathf.FloorToInt(sample.XZ.y / 3f));
                for (var dx = -1; dx <= 1; dx++)
                for (var dz = -1; dz <= 1; dz++)
                    if (keys.TryGetValue(new Vector2Int(key.x + dx, key.y + dz), out var other))
                        parent[Find(parent, other)] = Find(parent, sample.Road);
                keys[key] = sample.Road;
            }

            return parent;
        }

        private static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
                i = parent[i] = parent[parent[i]];
            return i;
        }

        // Plain-street samples within 40 m of river water, on networks with at least 400 m of street.
        private static List<StreetSample> BankStreetSamples(List<RoadPolyline> roads, List<StreetSample> samples,
            int[] parent, HydrologyPlan water)
        {
            var length = new Dictionary<int, float>();
            for (var r = 0; r < roads.Count; r++)
            {
                var q = roads[r].pointsXZ;
                var root = Find(parent, r);
                for (var i = 1; i < q.Count; i++)
                    length[root] = (length.TryGetValue(root, out var l) ? l : 0f) + Vector2.Distance(q[i - 1], q[i]);
            }

            var bank = new List<StreetSample>();
            foreach (var sample in samples)
                if (IsPlainStreet(roads[sample.Road]) && length[Find(parent, sample.Road)] >= SplitNetworkMinMeters &&
                    NearRiver(water, sample.XZ))
                    bank.Add(sample);
            return bank;
        }

        private static bool IsPlainStreet(RoadPolyline road) =>
            !road.isOrganicRiverBridge && !road.isShoreAccess && !road.isDirtTrack &&
            road.roadClass != RoadClass.Highway && (road.id < 580000 || road.id >= 590000);

        private static bool NearRiver(HydrologyPlan water, Vector2 p)
        {
            for (var dx = -SplitBankReachMeters; dx <= SplitBankReachMeters; dx += water.CellSizeMeters)
            for (var dz = -SplitBankReachMeters; dz <= SplitBankReachMeters; dz += water.CellSizeMeters)
                if (water.WaterClass[IndexAt(water, p + new Vector2(dx, dz))] == WorldWaterClass.River)
                    return true;
            return false;
        }

        // Pairs from different networks that P9's crossing rule accepts, shortest first.
        private static List<(float D, int A, int B)> SplitCandidates(List<StreetSample> bank, int[] parent,
            HydrologyPlan water)
        {
            var candidates = new List<(float D, int A, int B)>();
            for (var a = 0; a < bank.Count; a++)
            for (var b = a + 1; b < bank.Count; b++)
            {
                var d = Vector2.Distance(bank[a].XZ, bank[b].XZ);
                if (d < 10f || d > 150f || Find(parent, bank[a].Road) == Find(parent, bank[b].Road))
                    continue;
                if (CrossesRiver(water, bank[a].XZ, bank[b].XZ, d) && WetNearBothBanks(water, bank[a].XZ, bank[b].XZ, d))
                    candidates.Add((d, a, b));
            }

            candidates.Sort((x, y) => x.D.CompareTo(y.D));
            return candidates;
        }

        // Restored courses (P13 R17) mark dry beds River with no depth; the water under a bridge must be real.
        private static bool WetNearBothBanks(HydrologyPlan water, Vector2 a, Vector2 b, float d)
        {
            if (water.DepthMeters == null || water.DepthMeters.Length != water.WaterClass.Length)
                return true;
            float first = -1f, last = -1f;
            var steps = Mathf.CeilToInt(d / 3f);
            for (var s = 0; s <= steps; s++)
            {
                var along = s == steps ? d : s * 3f;
                if (water.DepthMeters[IndexAt(water, Vector2.Lerp(a, b, along / d))] <= 0.05f)
                    continue;
                first = first < 0f ? along : first;
                last = along;
            }

            return first >= 0f && first <= MaxBridgeApproachMeters && d - last <= MaxBridgeApproachMeters;
        }

        private static Vector2Int LotCell(Vector2 p) => new(Mathf.FloorToInt(p.x / 30f), Mathf.FloorToInt(p.y / 30f));

        // Lot rings hashed into every 30 m cell their bounds touch.
        private static Dictionary<Vector2Int, List<Vector2[]>> LotOutlines(IEnumerable<CityGroundLot> lots)
        {
            var cells = new Dictionary<Vector2Int, List<Vector2[]>>();
            if (lots == null)
                return cells;
            foreach (var lot in lots)
            {
                if (lot?.Outline == null || lot.Outline.Length < 3)
                    continue;
                var ring = new Vector2[lot.Outline.Length];
                for (var i = 0; i < ring.Length; i++)
                    ring[i] = new Vector2(lot.Outline[i][0], lot.Outline[i][1]);
                AddLotCells(cells, ring);
            }

            return cells;
        }

        private static void AddLotCells(Dictionary<Vector2Int, List<Vector2[]>> cells, Vector2[] ring)
        {
            Vector2 min = ring[0], max = ring[0];
            foreach (var p in ring)
                (min, max) = (Vector2.Min(min, p), Vector2.Max(max, p));
            Vector2Int lo = LotCell(min), hi = LotCell(max);
            for (var x = lo.x; x <= hi.x; x++)
            for (var z = lo.y; z <= hi.y; z++)
            {
                var key = new Vector2Int(x, z);
                if (!cells.TryGetValue(key, out var list))
                    cells[key] = list = new List<Vector2[]>();
                list.Add(ring);
            }
        }

        // The dry approach may not run through a lot; the bridge would cut someone's yard.
        private static bool CrossesLot(Dictionary<Vector2Int, List<Vector2[]>> cells, Vector2 a, Vector2 b,
            HydrologyPlan water)
        {
            var steps = Mathf.CeilToInt(Vector2.Distance(a, b) / 3f);
            for (var s = 1; s < steps; s++)
            {
                var p = Vector2.Lerp(a, b, s / (float)steps);
                if (water.WaterClass[IndexAt(water, p)] == WorldWaterClass.River ||
                    !cells.TryGetValue(LotCell(p), out var rings))
                    continue;
                foreach (var ring in rings)
                    if (InsideRing(ring, p))
                        return true;
            }

            return false;
        }

        private static bool InsideRing(Vector2[] ring, Vector2 p)
        {
            var inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                if ((ring[i].y > p.y) != (ring[j].y > p.y) &&
                    p.x < (ring[j].x - ring[i].x) * (p.y - ring[i].y) / (ring[j].y - ring[i].y) + ring[i].x)
                    inside = !inside;
            return inside;
        }

        private static RoadPolyline SplitBridge(int id, RoadPolyline ra, Vector2 a, RoadPolyline rb, Vector2 b)
        {
            var ya = InsertLanding(ra, ref a);
            var yb = InsertLanding(rb, ref b);
            var bridge = new RoadPolyline
            {
                id = id, roadClass = RoadClass.Local, isOrganicRiverBridge = true,
                widthMeters = Mathf.Min(ra.widthMeters, rb.widthMeters),
                pointsXZ = new List<Vector2> { a, b }
            };
            if (ya.HasValue && yb.HasValue)
                bridge.profileY = new List<float> { ya.Value, yb.Value };
            return bridge;
        }

        // The landing becomes a vertex of the street, so the bridge joins it; returns the street's height there.
        private static float? InsertLanding(RoadPolyline road, ref Vector2 p)
        {
            var q = road.pointsXZ;
            var profile = road.profileY != null && road.profileY.Count == q.Count ? road.profileY : null;
            var best = 1;
            var bestD = float.MaxValue;
            for (var i = 1; i < q.Count; i++)
            {
                var d = DistanceToSegment(p, q[i - 1], q[i]);
                if (d < bestD)
                    (best, bestD) = (i, d);
            }

            var t = Vector2.Distance(q[best - 1], q[best]) > 1e-3f
                ? Vector2.Distance(q[best - 1], p) / Vector2.Distance(q[best - 1], q[best])
                : 0f;
            float? y = profile == null ? null : Mathf.Lerp(profile[best - 1], profile[best], Mathf.Clamp01(t));
            if (Vector2.Distance(q[best - 1], p) < 0.5f || Vector2.Distance(q[best], p) < 0.5f)
            {
                p = Vector2.Distance(q[best - 1], p) < 0.5f ? q[best - 1] : q[best];
                return y;
            }

            q.Insert(best, p);
            profile?.Insert(best, y.Value);
            return y;
        }
    }
}
