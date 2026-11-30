// RoadNetworkConditioner.cs — Pure C# road geometry & topology conditioner:
// splits T-junctions & mid-span intersections, bridges nearby orphan stubs, clears building
// footprints, subdivides to terrain-conforming segments, and solves smooth hillside grades.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float EndpointWeldM = 4.2f;
        private const float TSplitSnapM = 6.5f;
        private const float OrphanBridgeM = 24.0f;
        private const float MaxSegmentLenM = 4.5f;
        private const float MinSegmentLenM = 0.45f;
        private const float GridCellM = 40f;

        public static List<RoadPolyline> Condition(
            List<RoadPolyline> rawRoads, WorldTerrainSampler terrain, List<WorldSimBuildingMeta> buildings)
        {
            if (rawRoads == null || rawRoads.Count == 0) return rawRoads ?? new List<RoadPolyline>();
            var roads = CloneValidRoads(rawRoads);
            roads = DeduplicateParallelOverlaps(roads);
            roads = SplitMidSpanCrossings(roads);
            roads = SnapAndSplitIntersections(roads, TSplitSnapM);
            roads = BridgeNearbyOrphans(roads, OrphanBridgeM);
            roads = PruneIsolatedOrphanShards(roads, buildings);
            roads = SplitMidSpanCrossings(roads);
            roads = SnapAndSplitIntersections(roads, 4.5f);
            roads = RemoveDuplicateAndLoopEdges(roads, buildings);
            roads = CollapseCloseJunctionNodes(roads, 6.8f);
            roads = MergeSameClassDeg2Chains(roads);
            roads = RemoveDuplicateAndLoopEdges(roads, buildings);
            roads = MergeSameClassDeg2Chains(roads);
            roads = PruneShortDeadEndStubs(roads, buildings, 45.0f);
            roads = MergeSameClassDeg2Chains(roads);
            roads = RemoveDuplicateAndLoopEdges(roads, buildings);
            roads = MergeSameClassDeg2Chains(roads);
            roads = SimplifyJunctionTopology(roads, terrain, buildings);
            roads = SmoothSharpKinks(roads, buildings);
            roads = SubdivideRoads(roads, MaxSegmentLenM);
            roads = FinalizeBuildingClearanceAndSpurs(roads, buildings);
            roads = DeduplicateShortVertices(roads, 1.35f);
            FairOpenCurves(roads, buildings);
            if (terrain != null) SolveTerrainConformingGrades(roads, terrain);
            return roads;
        }

        private static List<RoadPolyline> CloneValidRoads(List<RoadPolyline> raw)
        {
            var list = new List<RoadPolyline>(raw.Count);
            var nextId = 1;
            for (var i = 0; i < raw.Count; i++)
            {
                var r = raw[i];
                if (r?.pointsXZ == null || r.pointsXZ.Count < 2) continue;
                var pts = new List<Vector2>(r.pointsXZ.Count);
                for (var p = 0; p < r.pointsXZ.Count; p++)
                    if (pts.Count == 0 || (r.pointsXZ[p] - pts[^1]).sqrMagnitude >= 0.09f) pts.Add(r.pointsXZ[p]);
                if (pts.Count < 2 || TotalLength(pts) < 1.2f) continue;
                list.Add(new RoadPolyline { id = r.id > 0 ? r.id : nextId++, roadClass = r.roadClass, widthMeters = r.widthMeters > 0.5f ? r.widthMeters : 6.8f, pointsXZ = pts, profileY = new List<float>(pts.Count) });
            }
            return list;
        }

        private static List<RoadPolyline> SnapAndSplitIntersections(List<RoadPolyline> roads, float snapM)
        {
            var grid = BuildSegmentGrid(roads);
            var splits = new Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>>();
            var epWeld2 = EndpointWeldM * EndpointWeldM;
            var snap2 = snapM * snapM;

            for (var i = 0; i < roads.Count; i++)
            {
                TrySnapEndpoint(roads, i, 0, grid, epWeld2, snap2, splits);
                TrySnapEndpoint(roads, i, roads[i].pointsXZ.Count - 1, grid, epWeld2, snap2, splits);
            }
            return ApplySplits(roads, splits);
        }

        private static List<RoadPolyline> BridgeNearbyOrphans(List<RoadPolyline> roads, float bridgeM)
        {
            var grid = BuildSegmentGrid(roads);
            var splits = new Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>>();
            var bridge2 = bridgeM * bridgeM;
            var clusters = BuildEndpointClusters(roads, 1.5f, out var sNode, out var eNode);

            for (var i = 0; i < roads.Count; i++)
            {
                var pts = roads[i].pointsXZ;
                if (clusters[sNode[i]].Deg <= 1) TryBridgeEndpoint(roads, i, 0, grid, bridge2, splits);
                if (clusters[eNode[i]].Deg <= 1) TryBridgeEndpoint(roads, i, pts.Count - 1, grid, bridge2, splits);
            }
            return ApplySplits(roads, splits);
        }

        private static void TrySnapEndpoint(
            List<RoadPolyline> roads, int roadIdx, int ptIdx, Dictionary<long, List<int>> grid,
            float epWeld2, float snap2, Dictionary<int, List<(int, float, Vector2)>> splits)
        {
            var pt = roads[roadIdx].pointsXZ[ptIdx];
            if (!FindClosestTarget(roads, roadIdx, pt, grid, snap2, out var bestR, out var bestSeg, out var bestT, out var bestPt, out var bestD2)) return;
            var targetPts = roads[bestR].pointsXZ;
            var atStart = bestSeg == 0 && bestT < 0.08f;
            var atEnd = bestSeg == targetPts.Count - 2 && bestT > 0.92f;
            if ((atStart || atEnd) && bestD2 <= epWeld2) { roads[roadIdx].pointsXZ[ptIdx] = atStart ? targetPts[0] : targetPts[^1]; return; }
            roads[roadIdx].pointsXZ[ptIdx] = bestPt;
            if (!atStart && !atEnd) AddSplit(splits, bestR, bestSeg, bestT, bestPt);
        }

        private static void TryBridgeEndpoint(
            List<RoadPolyline> roads, int roadIdx, int ptIdx, Dictionary<long, List<int>> grid,
            float bridge2, Dictionary<int, List<(int, float, Vector2)>> splits)
        {
            var pts = roads[roadIdx].pointsXZ; var pt = pts[ptIdx];
            var dirOut = ptIdx == 0 ? (pts[0] - pts[1]) : (pts[^1] - pts[^2]);
            if (dirOut.sqrMagnitude < 1e-4f) return;
            dirOut.Normalize();
            if (!FindClosestTarget(roads, roadIdx, pt, grid, bridge2, out var bestR, out var bestSeg, out var bestT, out var bestPt, out var bestD2) || bestD2 < 0.25f) return;
            if (Vector2.Dot(dirOut, (bestPt - pt).normalized) < 0.15f && bestD2 > 25f) return;
            if (ptIdx == 0) pts.Insert(0, bestPt); else pts.Add(bestPt);
            var targetPts = roads[bestR].pointsXZ;
            var atEnd = (bestSeg == 0 && bestT < 0.05f) || (bestSeg == targetPts.Count - 2 && bestT > 0.95f);
            if (!atEnd) AddSplit(splits, bestR, bestSeg, bestT, bestPt);
        }

        private static bool FindClosestTarget(
            List<RoadPolyline> roads, int skipIdx, Vector2 pt, Dictionary<long, List<int>> grid, float maxD2,
            out int bestR, out int bestSeg, out float bestT, out Vector2 bestPt, out float bestD2)
        {
            bestR = -1; bestSeg = 0; bestT = 0f; bestPt = pt; bestD2 = maxD2;
            var gx = (int)MathF.Floor(pt.x / GridCellM); var gz = (int)MathF.Floor(pt.y / GridCellM);
            var visited = new HashSet<int>();
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!grid.TryGetValue(CellKey(gx + ox, gz + oz), out var bucket)) continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var rIdx = bucket[b];
                    if (rIdx == skipIdx || !visited.Add(rIdx)) continue;
                    var tPts = roads[rIdx].pointsXZ;
                    for (var s = 0; s < tPts.Count - 1; s++)
                    {
                        var proj = ProjectPointOnSegment(pt, tPts[s], tPts[s + 1], out var t);
                        var d2 = (proj - pt).sqrMagnitude;
                        if (d2 < bestD2) { bestD2 = d2; bestR = rIdx; bestSeg = s; bestT = t; bestPt = proj; }
                    }
                }
            }
            return bestR >= 0;
        }

        private static List<RoadPolyline> ApplySplits(
            List<RoadPolyline> roads, Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>> splits)
        {
            if (splits.Count == 0) return roads;
            var outList = new List<RoadPolyline>(roads.Count + splits.Count * 2);
            var nextId = roads.Count + 1000;
            for (var i = 0; i < roads.Count; i++)
            {
                var r = roads[i];
                if (!splits.TryGetValue(i, out var sp) || sp.Count == 0) { outList.Add(r); continue; }
                sp.Sort((a, b) => a.SegIdx != b.SegIdx ? a.SegIdx.CompareTo(b.SegIdx) : a.T.CompareTo(b.T));
                var cur = new List<Vector2> { r.pointsXZ[0] };
                var spIdx = 0;
                for (var s = 0; s < r.pointsXZ.Count - 1; s++)
                {
                    while (spIdx < sp.Count && sp[spIdx].SegIdx == s)
                    {
                        var pt = sp[spIdx++].Pt;
                        if ((pt - cur[^1]).sqrMagnitude > 0.36f) { cur.Add(pt); EmitSubRoad(outList, r, cur, ref nextId); cur = new List<Vector2> { pt }; }
                        else if (cur.Count >= 2) { cur[^1] = pt; EmitSubRoad(outList, r, cur, ref nextId); cur = new List<Vector2> { pt }; }
                    }
                    if ((r.pointsXZ[s + 1] - cur[^1]).sqrMagnitude > 0.09f) cur.Add(r.pointsXZ[s + 1]);
                }
                EmitSubRoad(outList, r, cur, ref nextId);
            }
            return outList;
        }

        private static void EmitSubRoad(List<RoadPolyline> dst, RoadPolyline src, List<Vector2> pts, ref int nextId)
        {
            if (pts.Count < 2 || TotalLength(pts) < 1.0f) return;
            dst.Add(new RoadPolyline { id = nextId++, roadClass = src.roadClass, widthMeters = src.widthMeters, pointsXZ = pts, profileY = new List<float>(pts.Count) });
        }

        private static List<RoadPolyline> PruneIsolatedOrphanShards(List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            var n = roads.Count;
            var parent = new int[n];
            var compLen = new float[n];
            for (var i = 0; i < n; i++) { parent[i] = i; compLen[i] = TotalLength(roads[i].pointsXZ); }
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Union(int a, int b) { var ra = Find(a); var rb = Find(b); if (ra == rb) return; parent[rb] = ra; compLen[ra] += compLen[rb]; }

            var hubOwner = new Dictionary<long, int>(n * 2);
            for (var i = 0; i < n; i++)
            {
                var pts = roads[i].pointsXZ;
                foreach (var ep in new[] { pts[0], pts[^1] })
                {
                    var k = CellKey((int)MathF.Round(ep.x / 3.0f), (int)MathF.Round(ep.y / 3.0f));
                    if (hubOwner.TryGetValue(k, out var first)) Union(first, i);
                    else hubOwner[k] = i;
                }
            }

            const float bridgeCell = 165f;
            var allGrid = new Dictionary<long, List<(Vector2 Pt, int Root)>>(2048);
            var compEndpoints = new Dictionary<int, List<Vector2>>(128);
            for (var i = 0; i < n; i++)
            {
                var root = Find(i);
                var pts = roads[i].pointsXZ;
                for (var p = 0; p < pts.Count; p++) AddToRootGrid(allGrid, pts[p], root, bridgeCell);
                if (!compEndpoints.TryGetValue(root, out var list)) { list = new List<Vector2>(8); compEndpoints[root] = list; }
                list.Add(pts[0]); list.Add(pts[^1]);
            }

            var rootsOrdered = new List<int>(compEndpoints.Keys);
            rootsOrdered.Sort((a, b) => compLen[a].CompareTo(compLen[b]));
            var bridges = new List<RoadPolyline>(96);
            var bridgedRoots = new HashSet<int>();
            var nextId = n + 5000;
            for (var pass = 0; pass < 2; pass++)
                for (var rIdx = 0; rIdx < rootsOrdered.Count; rIdx++)
                {
                    var root = Find(rootsOrdered[rIdx]);
                    if (compLen[root] >= 18000f) continue;
                    if (!TryFindLargerNeighbor(compEndpoints[rootsOrdered[rIdx]], root, Find, compLen, allGrid, bridgeCell, out var bestA, out var bestB, out var targetRoot)) continue;
                    bridges.Add(new RoadPolyline { id = nextId++, roadClass = RoadClass.Local, widthMeters = 6.8f, pointsXZ = new List<Vector2> { bestA, bestB }, profileY = new List<float>(2) });
                    bridgedRoots.Add(root);
                    Union(targetRoot, root);
                }

            var kept = new List<RoadPolyline>(n + bridges.Count);
            for (var i = 0; i < n; i++)
            {
                var root = Find(i);
                if (compLen[root] < 90f && !bridgedRoots.Contains(root) && roads[i].roadClass == RoadClass.Local) continue;
                kept.Add(roads[i]);
            }
            kept.AddRange(bridges);
            return kept.Count > 0 ? kept : roads;
        }

        private static bool TryFindLargerNeighbor(
            List<Vector2> eps, int root, Func<int, int> find, float[] compLen,
            Dictionary<long, List<(Vector2 Pt, int Root)>> grid, float cell,
            out Vector2 bestA, out Vector2 bestB, out int bestRoot)
        {
            bestA = default; bestB = default; bestRoot = -1;
            var bestD2 = cell * cell;
            var myLen = compLen[find(root)];
            for (var e = 0; e < eps.Count; e++)
            {
                var ep = eps[e];
                var gx = (int)MathF.Floor(ep.x / cell);
                var gz = (int)MathF.Floor(ep.y / cell);
                for (var ox = -1; ox <= 1; ox++)
                for (var oz = -1; oz <= 1; oz++)
                {
                    if (!grid.TryGetValue(CellKey(gx + ox, gz + oz), out var bucket)) continue;
                    for (var b = 0; b < bucket.Count; b++)
                    {
                        var otherRoot = find(bucket[b].Root);
                        if (otherRoot == find(root)) continue;
                        if (compLen[otherRoot] < myLen) continue;
                        var d2 = (ep - bucket[b].Pt).sqrMagnitude;
                        if (d2 > 1f && d2 < bestD2) { bestD2 = d2; bestA = ep; bestB = bucket[b].Pt; bestRoot = otherRoot; }
                    }
                }
            }
            return bestRoot >= 0;
        }

        private static void AddToRootGrid(Dictionary<long, List<(Vector2 Pt, int Root)>> grid, Vector2 p, int root, float cell)
        {
            var k = CellKey((int)MathF.Floor(p.x / cell), (int)MathF.Floor(p.y / cell));
            if (!grid.TryGetValue(k, out var list)) { list = new List<(Vector2, int)>(8); grid[k] = list; }
            list.Add((p, root));
        }

        private static Dictionary<long, List<int>> BuildSegmentGrid(List<RoadPolyline> roads)
        {
            var grid = new Dictionary<long, List<int>>(1024);
            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r].pointsXZ;
                for (var p = 1; p < pts.Count; p++)
                {
                    var a = pts[p - 1]; var b = pts[p];
                    var gx0 = (int)MathF.Floor((MathF.Min(a.x, b.x) - 2f) / GridCellM);
                    var gx1 = (int)MathF.Floor((MathF.Max(a.x, b.x) + 2f) / GridCellM);
                    var gz0 = (int)MathF.Floor((MathF.Min(a.y, b.y) - 2f) / GridCellM);
                    var gz1 = (int)MathF.Floor((MathF.Max(a.y, b.y) + 2f) / GridCellM);
                    for (var gx = gx0; gx <= gx1; gx++)
                    for (var gz = gz0; gz <= gz1; gz++)
                    {
                        var k = CellKey(gx, gz);
                        if (!grid.TryGetValue(k, out var list)) { list = new List<int>(8); grid[k] = list; }
                        if (list.Count == 0 || list[^1] != r) list.Add(r);
                    }
                }
            }
            return grid;
        }

        private static List<RoadPolyline> CollapseCloseJunctionNodes(List<RoadPolyline> roads, float maxCollapseM)
        {
            if (roads.Count < 3) return roads;
            var clusters = BuildEndpointClusters(roads, 0.6f, out var startNode, out var endNode);
            var nCount = clusters.Count;
            var parent = new int[nCount];
            var minB = new Vector2[nCount];
            var maxB = new Vector2[nCount];
            for (var i = 0; i < nCount; i++) { parent[i] = i; minB[i] = clusters[i].Pos; maxB[i] = clusters[i].Pos; }

            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }

            var mergedAny = false;
            for (var i = 0; i < roads.Count; i++)
            {
                var na = startNode[i]; var nb = endNode[i];
                if (na == nb) continue;
                var da = clusters[na].Deg; var db = clusters[nb].Deg;
                if (da < 2 || db < 2 || (da < 3 && db < 3)) continue;
                var pts = roads[i].pointsXZ;
                if (Vector2.Distance(pts[0], pts[^1]) > maxCollapseM || TotalLength(pts) > maxCollapseM) continue;
                var ra = Find(na); var rb = Find(nb);
                if (ra == rb) continue;
                var lo = new Vector2(MathF.Min(minB[ra].x, minB[rb].x), MathF.Min(minB[ra].y, minB[rb].y));
                var hi = new Vector2(MathF.Max(maxB[ra].x, maxB[rb].x), MathF.Max(maxB[ra].y, maxB[rb].y));
                if (hi.x - lo.x > 10.5f || hi.y - lo.y > 10.5f) continue;
                parent[rb] = ra; minB[ra] = lo; maxB[ra] = hi; mergedAny = true;
            }
            if (!mergedAny) return roads;

            var sumPos = new Vector2[nCount];
            var sumWt = new float[nCount];
            var cnt = new int[nCount];
            for (var i = 0; i < nCount; i++)
            {
                var r = Find(i);
                sumPos[r] += clusters[i].Pos * clusters[i].Weight;
                sumWt[r] += clusters[i].Weight;
                cnt[r]++;
            }

            var kept = new List<RoadPolyline>(roads.Count);
            for (var i = 0; i < roads.Count; i++)
            {
                var ra = Find(startNode[i]); var rb = Find(endNode[i]);
                var pts = roads[i].pointsXZ;
                if (ra == rb && TotalLength(pts) <= maxCollapseM + 2.5f) continue;
                if (cnt[ra] > 1) SnapEndpointToAnchor(pts, true, sumPos[ra] / sumWt[ra]);
                if (cnt[rb] > 1) SnapEndpointToAnchor(pts, false, sumPos[rb] / sumWt[rb]);
                if (pts.Count >= 2 && TotalLength(pts) >= 1.2f) kept.Add(roads[i]);
            }
            return kept.Count > 0 ? kept : roads;
        }

        private static List<(Vector2 Pos, int Deg, float Weight)> BuildEndpointClusters(
            List<RoadPolyline> roads, float weldM, out int[] startNode, out int[] endNode)
        {
            startNode = new int[roads.Count];
            endNode = new int[roads.Count];
            var nodes = new List<(Vector2 Sum, int Deg, float Wt)>(roads.Count);
            var grid = new Dictionary<long, List<int>>(roads.Count);
            var weld2 = weldM * weldM;

            int Assign(Vector2 p, float wt)
            {
                var gx = (int)MathF.Floor(p.x / 8f); var gz = (int)MathF.Floor(p.y / 8f);
                var best = -1; var bestD2 = weld2;
                for (var ox = -1; ox <= 1; ox++)
                for (var oz = -1; oz <= 1; oz++)
                {
                    if (!grid.TryGetValue(CellKey(gx + ox, gz + oz), out var b)) continue;
                    for (var k = 0; k < b.Count; k++)
                    {
                        var idx = b[k];
                        var c = nodes[idx].Sum / nodes[idx].Wt;
                        var d2 = (c - p).sqrMagnitude;
                        if (d2 < bestD2) { bestD2 = d2; best = idx; }
                    }
                }
                if (best >= 0)
                {
                    var cur = nodes[best];
                    nodes[best] = (cur.Sum + p * wt, cur.Deg + 1, cur.Wt + wt);
                    return best;
                }
                var id = nodes.Count;
                nodes.Add((p * wt, 1, wt));
                var key = CellKey(gx, gz);
                if (!grid.TryGetValue(key, out var list)) { list = new List<int>(4); grid[key] = list; }
                list.Add(id);
                return id;
            }

            for (var i = 0; i < roads.Count; i++)
            {
                var wt = (float)ClassPriority(roads[i].roadClass);
                startNode[i] = Assign(roads[i].pointsXZ[0], wt);
                endNode[i] = Assign(roads[i].pointsXZ[^1], wt);
            }
            var res = new List<(Vector2, int, float)>(nodes.Count);
            for (var i = 0; i < nodes.Count; i++) res.Add((nodes[i].Sum / nodes[i].Wt, nodes[i].Deg, nodes[i].Wt));
            return res;
        }

        private static List<RoadPolyline> MergeSameClassDeg2Chains(List<RoadPolyline> roads)
        {
            var cur = roads;
            for (var pass = 0; pass < 8 && cur.Count >= 2; pass++)
            {
                var clusters = BuildEndpointClusters(cur, 1.5f, out var sNode, out var eNode);
                var inc = new List<(int R, bool AtEnd)>[clusters.Count];
                for (var i = 0; i < cur.Count; i++)
                {
                    (inc[sNode[i]] ??= new List<(int, bool)>(3)).Add((i, false));
                    (inc[eNode[i]] ??= new List<(int, bool)>(3)).Add((i, true));
                }
                var used = new bool[cur.Count];
                var next = new List<RoadPolyline>(cur.Count);
                var merged = false;
                for (var n = 0; n < inc.Length; n++)
                {
                    if (inc[n] == null || inc[n].Count != 2) continue;
                    var a = inc[n][0]; var b = inc[n][1];
                    if (a.R == b.R || used[a.R] || used[b.R]) continue;
                    var ra = cur[a.R]; var rb = cur[b.R];
                    if (ra.roadClass != rb.roadClass || MathF.Abs(ra.widthMeters - rb.widthMeters) > 1.2f) continue;
                    next.Add(JoinRoadPair(ra, a.AtEnd, rb, b.AtEnd));
                    used[a.R] = true; used[b.R] = true; merged = true;
                }
                if (!merged) break;
                for (var i = 0; i < cur.Count; i++) if (!used[i]) next.Add(cur[i]);
                cur = next;
            }
            return cur;
        }

        private static RoadPolyline JoinRoadPair(RoadPolyline a, bool aAtEnd, RoadPolyline b, bool bAtEnd)
        {
            var pa = new List<Vector2>(a.pointsXZ);
            var pb = new List<Vector2>(b.pointsXZ);
            if (!aAtEnd) pa.Reverse();
            if (bAtEnd) pb.Reverse();
            for (var i = (pb[0] - pa[^1]).sqrMagnitude < 0.09f ? 1 : 0; i < pb.Count; i++) pa.Add(pb[i]);
            return new RoadPolyline { id = a.id, roadClass = a.roadClass, widthMeters = MathF.Max(a.widthMeters, b.widthMeters), pointsXZ = pa, profileY = new List<float>(pa.Count) };
        }

        private static void SnapEndpointToAnchor(List<Vector2> pts, bool atStart, Vector2 anchor)
        {
            if (atStart) { pts[0] = anchor; while (pts.Count > 2 && (pts[1] - anchor).sqrMagnitude < 2.25f) pts.RemoveAt(1); }
            else { pts[^1] = anchor; while (pts.Count > 2 && (pts[^2] - anchor).sqrMagnitude < 2.25f) pts.RemoveAt(pts.Count - 2); }
        }

        private static void AccumHub(Dictionary<long, (float Sum, int Cnt)> hubs, Vector2 p, float y)
        {
            var k = CellKey((int)MathF.Round(p.x / 2.0f), (int)MathF.Round(p.y / 2.0f));
            hubs[k] = hubs.TryGetValue(k, out var cur) ? (cur.Sum + y, cur.Cnt + 1) : (y, 1);
        }

        private static float GetHubY(Dictionary<long, (float Sum, int Cnt)> hubs, Vector2 p, float fallback)
        {
            var k = CellKey((int)MathF.Round(p.x / 2.0f), (int)MathF.Round(p.y / 2.0f));
            return hubs.TryGetValue(k, out var cur) && cur.Cnt > 0 ? cur.Sum / cur.Cnt : fallback;
        }

        private static Vector2 ProjectPointOnSegment(Vector2 p, Vector2 a, Vector2 b, out float t)
        {
            var ab = b - a; var len2 = ab.sqrMagnitude;
            if (len2 < 1e-6f) { t = 0f; return a; }
            t = Math.Clamp(Vector2.Dot(p - a, ab) / len2, 0f, 1f);
            return a + ab * t;
        }

        private static float TotalLength(List<Vector2> pts)
        {
            var sum = 0f;
            for (var i = 1; i < pts.Count; i++) sum += Vector2.Distance(pts[i - 1], pts[i]);
            return sum;
        }

        private static long CellKey(int gx, int gz) => ((long)gx << 32) | (uint)gz;
    }
}
