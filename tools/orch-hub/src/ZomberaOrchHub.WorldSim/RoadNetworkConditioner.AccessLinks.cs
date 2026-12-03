// Join separated blocks to a nearby street only where a surface road fits the land.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float AccessReachM = 165f, AccessWidthM = 6.8f;
        private readonly record struct AccessSegment(int Road, Vector2 A, Vector2 B);
        private readonly record struct AccessLink(int Target, Vector2 A, Vector2 B, float DistanceSq);

        private static List<RoadPolyline> ConnectStreetIslands(List<RoadPolyline> roads, StreetAccessLand land)
        {
            var islands = new StreetIslands(roads);
            var streets = new Dictionary<long, List<AccessSegment>>();
            var endpoints = new Dictionary<int, List<Vector2>>();
            for (int i = 0; i < roads.Count; i++)
            {
                var pts = roads[i].pointsXZ;
                int root = islands.Root(i);
                if (!endpoints.TryGetValue(root, out var ends)) endpoints[root] = ends = new();
                ends.Add(pts[0]);
                ends.Add(pts[^1]);
                for (int k = 1; k < pts.Count; k++) IndexAccessSegment(streets, new(i, pts[k - 1], pts[k]));
            }

            var ordered = new List<int>(endpoints.Keys);
            ordered.Sort((a, b) => islands.Length[a] != islands.Length[b] ? islands.Length[a].CompareTo(islands.Length[b]) : a.CompareTo(b));
            var links = new List<RoadPolyline>();
            for (int pass = 0; pass < 2; pass++)
                foreach (int original in ordered)
                    ConnectOneIsland(original, endpoints[original], islands, streets, land, links, roads.Count);

            var kept = new List<RoadPolyline>(roads.Count + links.Count);
            for (int i = 0; i < roads.Count; i++)
                if (islands.Length[islands.Root(i)] >= 90f || roads[i].roadClass != RoadClass.Local || roads[i].isDirtTrack)
                    kept.Add(roads[i]);
            kept.AddRange(links);
            return kept.Count > 0 ? kept : roads;
        }

        private static void ConnectOneIsland(int source, List<Vector2> ends, StreetIslands islands,
            Dictionary<long, List<AccessSegment>> streets, StreetAccessLand land, List<RoadPolyline> links, int roadCount)
        {
            int root = islands.Root(source);
            if (islands.Length[root] >= 18000f) return;
            var best = new AccessLink(-1, default, default, AccessReachM * AccessReachM);
            foreach (var end in ends) FindAccessLink(end, root, islands, streets, land, ref best);
            if (best.Target < 0) return;
            links.Add(new RoadPolyline { id = roadCount + 5000 + links.Count, roadClass = RoadClass.Local, widthMeters = AccessWidthM,
                pointsXZ = new List<Vector2> { best.A, best.B }, profileY = new List<float>(2) });
            islands.Join(best.Target, root);
        }

        private static void FindAccessLink(Vector2 end, int root, StreetIslands islands, Dictionary<long, List<AccessSegment>> streets,
            StreetAccessLand land, ref AccessLink best)
        {
            int x = AccessBucket(end.x), z = AccessBucket(end.y);
            for (int ix = x - 1; ix <= x + 1; ix++)
                for (int iz = z - 1; iz <= z + 1; iz++)
                    if (streets.TryGetValue(CellKey(ix, iz), out var segments))
                        ConsiderAccessSegments(end, root, islands, segments, land, ref best);
        }

        private static void ConsiderAccessSegments(Vector2 end, int root, StreetIslands islands, List<AccessSegment> segments,
            StreetAccessLand land, ref AccessLink best)
        {
            foreach (var segment in segments)
            {
                int target = islands.Root(segment.Road);
                if (target == root || islands.Length[target] < islands.Length[root]) continue;
                var point = ProjectPointOnSegment(end, segment.A, segment.B, out _);
                float distanceSq = (end - point).sqrMagnitude;
                if (distanceSq <= 1f || distanceSq >= best.DistanceSq) continue;
                if (land.Allows(end, point, AccessWidthM * 0.5f)) best = new(target, end, point, distanceSq);
            }
        }

        private static void IndexAccessSegment(Dictionary<long, List<AccessSegment>> grid, AccessSegment seg)
        {
            for (int x = AccessBucket(MathF.Min(seg.A.x, seg.B.x)); x <= AccessBucket(MathF.Max(seg.A.x, seg.B.x)); x++)
                for (int z = AccessBucket(MathF.Min(seg.A.y, seg.B.y)); z <= AccessBucket(MathF.Max(seg.A.y, seg.B.y)); z++)
                {
                    long key = CellKey(x, z);
                    if (!grid.TryGetValue(key, out var segments)) grid[key] = segments = new();
                    segments.Add(seg);
                }
        }

        private static int AccessBucket(float v) => (int)MathF.Floor(v / AccessReachM);

        private sealed class StreetIslands
        {
            private readonly int[] _parent;
            public readonly float[] Length;

            public StreetIslands(List<RoadPolyline> roads)
            {
                _parent = new int[roads.Count];
                Length = new float[roads.Count];
                var owners = new Dictionary<int, int>();
                BuildEndpointClusters(roads, 1.5f, out var starts, out var ends);
                for (int i = 0; i < roads.Count; i++)
                {
                    _parent[i] = i;
                    Length[i] = TotalLength(roads[i].pointsXZ);
                    JoinAt(owners, starts[i], i);
                    JoinAt(owners, ends[i], i);
                }
            }

            private void JoinAt(Dictionary<int, int> owners, int node, int road)
            {
                if (owners.TryGetValue(node, out int first)) Join(first, road);
                else owners[node] = road;
            }

            public int Root(int road)
            {
                while (_parent[road] != road)
                {
                    _parent[road] = _parent[_parent[road]];
                    road = _parent[road];
                }
                return road;
            }

            public void Join(int target, int source)
            {
                int a = Root(target), b = Root(source);
                if (a == b) return;
                _parent[b] = a;
                Length[a] += Length[b];
            }
        }
    }
}
