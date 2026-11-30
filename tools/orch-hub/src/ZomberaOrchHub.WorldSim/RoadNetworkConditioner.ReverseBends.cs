// RoadNetworkConditioner.ReverseBends.cs — Closely-spaced hillside reverse S-bend relaxation (#7),
// post-simplify orphan shard cleanup (#0), and shared grid-accelerated topology helpers.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float ReverseBendMinRad = 0.72f;
        private const float MaxReverseBendSpanM = 54.0f;

        // --- 4. Closely spaced opposing hillside reverse S-bend relaxation (#7) ---
        private static void SmoothAbruptReverseSBends(
            List<RoadPolyline> roads, WorldTerrainSampler terrain, List<WorldSimBuildingMeta> buildings)
        {
            if (roads == null || roads.Count == 0) return;
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var rGrid = BuildSegmentGrid(roads);
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (rd.pointsXZ == null || rd.pointsXZ.Count < 10) continue;
                if (TotalLength(rd.pointsXZ) < 42f) continue;
                RelaxReverseSBendsOnRoad(rd, roads, rGrid, i, terrain, bGrid);
            }
        }

        private static void RelaxReverseSBendsOnRoad(
            RoadPolyline rd, List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, int selfIdx,
            WorldTerrainSampler terrain, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var res = ResampleUniform(rd.pointsXZ, 4.0f);
            if (res.Count < 11) return;
            var turns = ComputeWindowTurns(res, 3);
            var bands = FindReverseBendWindows(turns, res.Count);
            if (bands.Count == 0) return;

            var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
            var modified = false;
            for (var b = 0; b < bands.Count; b++)
            {
                var (lo, hi) = bands[b];
                for (var iter = 0; iter < 110; iter++)
                {
                    for (var k = lo; k <= hi; k++)
                    {
                        var avg = 0.5f * (res[k - 1] + res[k + 1]);
                        var cand = Vector2.Lerp(res[k], avg, 0.72f);
                        if (!IsBendMoveBuildingSafe(res[k], cand, hw, bGrid, 3.0f)) continue;
                        if (terrain != null && !IsLocalMoveGradeSafe(res, k, cand, terrain)) continue;
                        res[k] = cand;
                        modified = true;
                    }
                }
            }
            if (modified && !CrossesAnyOtherRoadMultiSeg(res, roads, rGrid, selfIdx))
            {
                rd.pointsXZ = res;
                rd.profileY = new List<float>(res.Count);
            }
        }

        private static bool IsBendMoveBuildingSafe(
            Vector2 curPt, Vector2 candPt, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float margin)
        {
            if (!HasBuildingNearPoint(candPt, hw, bGrid, margin)) return true;
            var curClr = MinBuildingClearance(curPt, hw, bGrid);
            var candClr = MinBuildingClearance(candPt, hw, bGrid);
            return candClr >= curClr + 0.002f;
        }

        private static float MinBuildingClearance(Vector2 p, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (bGrid.Count == 0) return 999f;
            var minClr = 999f;
            var gx = (int)MathF.Floor(p.x / 32f); var gz = (int)MathF.Floor(p.y / 32f);
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!bGrid.TryGetValue(CellKey(gx + ox, gz + oz), out var list)) continue;
                for (var k = 0; k < list.Count; k++)
                {
                    var b = list[k];
                    var clr = Vector2.Distance(p, new Vector2(b.X, b.Z)) - MathF.Max(b.Width, b.Depth) * 0.5f - hw;
                    if (clr < minClr) minClr = clr;
                }
            }
            return minClr;
        }

        // --- 5. Post-simplify orphan shard guard (#0) ---
        private static List<RoadPolyline> PrunePostSimplifyOrphanShards(List<RoadPolyline> roads)
        {
            if (roads == null || roads.Count < 4) return roads;
            var clusters = BuildEndpointClusters(roads, 2.2f, out var sNode, out var eNode);
            var n = roads.Count;
            var parent = new int[n]; var compLen = new float[n]; var compCnt = new int[n];
            for (var i = 0; i < n; i++) { parent[i] = i; compLen[i] = TotalLength(roads[i].pointsXZ); compCnt[i] = 1; }
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Union(int a, int b)
            {
                a = Find(a); b = Find(b);
                if (a == b) return;
                parent[b] = a; compLen[a] += compLen[b]; compCnt[a] += compCnt[b];
            }
            var nodeOwner = new int[clusters.Count];
            Array.Fill(nodeOwner, -1);
            for (var i = 0; i < n; i++)
            {
                if (nodeOwner[sNode[i]] >= 0) Union(nodeOwner[sNode[i]], i); else nodeOwner[sNode[i]] = i;
                if (nodeOwner[eNode[i]] >= 0) Union(nodeOwner[eNode[i]], i); else nodeOwner[eNode[i]] = i;
            }
            var maxLen = 0f;
            for (var i = 0; i < n; i++) if (compLen[Find(i)] > maxLen) maxLen = compLen[Find(i)];
            if (maxLen < 400f) return roads;
            var kept = new List<RoadPolyline>(n);
            for (var i = 0; i < n; i++)
            {
                var r = Find(i);
                if (roads[i].roadClass == RoadClass.Local && compCnt[r] <= 4 && compLen[r] < 240f) continue;
                kept.Add(roads[i]);
            }
            return kept.Count > 0 ? kept : roads;
        }

        // --- Compact grid-accelerated geometry helpers ---
        private static bool TryFindShortPathRoads(
            List<AdjEdge>[] inc, bool[] removed, int skipIdx, int nA, int nB, int maxHops, float maxDist, out List<int> pathRoads)
        {
            pathRoads = null;
            var q = new Queue<(int Node, int Hops, float Dist, List<int> Path)>(16);
            var best = new Dictionary<int, float>(16) { [nA] = 0f };
            q.Enqueue((nA, 0, 0f, new List<int>(3)));
            var bestDist = maxDist + 1f;
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                if (cur.Hops >= maxHops || cur.Dist >= bestDist) continue;
                var edges = inc[cur.Node];
                if (edges == null) continue;
                for (var i = 0; i < edges.Count; i++)
                {
                    var e = edges[i];
                    if (e.RoadIdx == skipIdx || removed[e.RoadIdx]) continue;
                    var nd = cur.Dist + e.Length;
                    if (nd >= bestDist) continue;
                    var np = new List<int>(cur.Path) { e.RoadIdx };
                    if (e.OtherNode == nB) { bestDist = nd; pathRoads = np; continue; }
                    if (!best.TryGetValue(e.OtherNode, out var prev) || nd < prev)
                    { best[e.OtherNode] = nd; q.Enqueue((e.OtherNode, cur.Hops + 1, nd, np)); }
                }
            }
            return pathRoads != null;
        }

        private static bool HasStrongerRoadInSet(List<RoadPolyline> roads, List<int> set, float selfW)
        {
            for (var i = 0; i < set.Count; i++)
                if (roads[set[i]].widthMeters >= selfW + 0.5f || RoadClassRank(roads[set[i]].roadClass) > 1) return true;
            return false;
        }

        private static float MaxClearDistToRoadSet(List<RoadPolyline> roads, int selfIdx, List<int> set)
        {
            var pts = roads[selfIdx].pointsXZ; var selfHw = roads[selfIdx].widthMeters * 0.5f;
            var maxClr = 0f;
            for (var s = 1; s <= 3; s++)
            {
                var p = SamplePolylineAtFrac(pts, s * 0.25f);
                var best = float.MaxValue;
                for (var k = 0; k < set.Count; k++)
                {
                    var d = DistPointToPolyline(p, roads[set[k]].pointsXZ) - selfHw - roads[set[k]].widthMeters * 0.5f;
                    if (d < best) best = d;
                }
                if (best > maxClr) maxClr = best;
            }
            return maxClr;
        }

        private static bool HasShortAltSkippingSet(
            List<AdjEdge>[] inc, bool[] removed, List<int> skipSet, int nA, int nB, int maxHops, float maxDist)
        {
            var prev = new bool[skipSet.Count];
            for (var i = 0; i < skipSet.Count; i++) { prev[i] = removed[skipSet[i]]; removed[skipSet[i]] = true; }
            var ok = HasShortAlternativePath(inc, removed, -1, nA, nB, maxHops, maxDist);
            for (var i = 0; i < skipSet.Count; i++) removed[skipSet[i]] = prev[i];
            return ok;
        }

        private static bool HasUniquelyServedBldgOnChain(
            List<RoadPolyline> roads, bool[] removed, List<int> chain,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float maxAltDist)
        {
            var prev = new bool[chain.Count];
            for (var i = 0; i < chain.Count; i++) { prev[i] = removed[chain[i]]; removed[chain[i]] = true; }
            var unique = false;
            for (var i = 0; i < chain.Count && !unique; i++)
                unique = HasUniquelyServedBldgOnDetour(roads, removed, chain[i], bGrid, maxAltDist);
            for (var i = 0; i < chain.Count; i++) removed[chain[i]] = prev[i];
            return unique;
        }

        private static bool CrossesAnyOtherRoadMultiSeg(
            List<Vector2> cand, List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, int skipA, int skipB = -1)
        {
            var seen = new HashSet<int>();
            float cMinX = float.MaxValue, cMaxX = float.MinValue, cMinZ = float.MaxValue, cMaxZ = float.MinValue;
            for (var k = 0; k < cand.Count; k++)
            {
                var p = cand[k];
                if (p.x < cMinX) cMinX = p.x; if (p.x > cMaxX) cMaxX = p.x;
                if (p.y < cMinZ) cMinZ = p.y; if (p.y > cMaxZ) cMaxZ = p.y;
            }
            var gx0 = (int)MathF.Floor((cMinX - 2f) / GridCellM);
            var gx1 = (int)MathF.Floor((cMaxX + 2f) / GridCellM);
            var gz0 = (int)MathF.Floor((cMinZ - 2f) / GridCellM);
            var gz1 = (int)MathF.Floor((cMaxZ + 2f) / GridCellM);
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
            {
                if (!rGrid.TryGetValue(CellKey(gx, gz), out var bucket)) continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var i = bucket[b];
                    if (i == skipA || i == skipB || !seen.Add(i)) continue;
                    if (PolylinesIntersectInterior(cand, roads[i].pointsXZ)) return true;
                }
            }
            return false;
        }

        private static bool PolylinesIntersectInterior(List<Vector2> aPts, List<Vector2> bPts)
        {
            if (bPts == null || bPts.Count < 2) return false;
            for (var k = 1; k < aPts.Count; k++)
            {
                var a = aPts[k - 1]; var b = aPts[k];
                var minX = MathF.Min(a.x, b.x); var maxX = MathF.Max(a.x, b.x);
                var minZ = MathF.Min(a.y, b.y); var maxZ = MathF.Max(a.y, b.y);
                for (var s = 1; s < bPts.Count; s++)
                {
                    var c = bPts[s - 1]; var d = bPts[s];
                    if (MathF.Max(c.x, d.x) < minX || MathF.Min(c.x, d.x) > maxX ||
                        MathF.Max(c.y, d.y) < minZ || MathF.Min(c.y, d.y) > maxZ) continue;
                    if (SegIntersectsInterior(a, b, c, d)) return true;
                }
            }
            return false;
        }

        private static Vector2 SampleFromStart(List<Vector2> pts, float dist)
        {
            var total = TotalLength(pts);
            return SamplePolylineAtFrac(pts, total > 1e-3f ? Math.Clamp(dist / total, 0f, 1f) : 0f);
        }

        private static Vector2 SampleFromEnd(List<Vector2> pts, float dist)
        {
            var total = TotalLength(pts);
            return SamplePolylineAtFrac(pts, total > 1e-3f ? Math.Clamp(1f - dist / total, 0f, 1f) : 1f);
        }

        private static bool ProjectOntoPolyline(
            Vector2 p, List<Vector2> pts, out int bestSeg, out float bestT, out Vector2 bestPt, out float alongDist)
        {
            bestSeg = -1; bestT = 0f; bestPt = p; alongDist = 0f;
            var best2 = float.MaxValue; var acc = 0f;
            for (var s = 0; s < pts.Count - 1; s++)
            {
                var q = ProjectPointOnSegment(p, pts[s], pts[s + 1], out var t);
                var d2 = (q - p).sqrMagnitude;
                var step = Vector2.Distance(pts[s], pts[s + 1]);
                if (d2 < best2) { best2 = d2; bestSeg = s; bestT = t; bestPt = q; alongDist = acc + step * t; }
                acc += step;
            }
            return bestSeg >= 0;
        }

        private static List<Vector2> BuildQuadArc(Vector2 p0, Vector2 ctrl, Vector2 p1, int steps)
        {
            var arc = new List<Vector2>(steps);
            for (var s = 1; s <= steps; s++)
            {
                var t = (float)s / steps; var inv = 1f - t;
                arc.Add(inv * inv * p0 + 2f * inv * t * ctrl + t * t * p1);
            }
            return arc;
        }

        private static bool HasBuildingOnArc(List<Vector2> arc, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float margin)
        {
            for (var i = 0; i < arc.Count - 1; i++)
                if (HasBuildingNearPoint(arc[i], hw, bGrid, margin)) return true;
            return false;
        }

        private static bool HasUnservedBldgOnDiscardedTail(
            List<Vector2> sidePts, float cutDist, float hw, List<Vector2> mainPts, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var total = TotalLength(sidePts);
            for (var s = 1; s <= 4; s++)
            {
                var d = cutDist + (total - cutDist) * (s * 0.2f);
                var p = SampleFromStart(sidePts, d);
                if (!HasBuildingNearPoint(p, hw, bGrid, 10.5f)) continue;
                if (DistPointToPolyline(p, mainPts) > 22.0f) return true;
            }
            return false;
        }

        private static float[] ComputeWindowTurns(List<Vector2> res, int win)
        {
            var turns = new float[res.Count];
            for (var k = win; k < res.Count - win; k++)
            {
                var vIn = res[k] - res[k - win]; var vOut = res[k + win] - res[k];
                if (vIn.sqrMagnitude < 16f || vOut.sqrMagnitude < 16f) continue;
                turns[k] = MathF.Atan2(vIn.x * vOut.y - vIn.y * vOut.x, Vector2.Dot(vIn, vOut));
            }
            return turns;
        }

        private static List<(int Lo, int Hi)> FindReverseBendWindows(float[] turns, int n)
        {
            var peaks = new List<(int Idx, int Sign)>(8);
            var k = 3;
            while (k < n - 3)
            {
                if (MathF.Abs(turns[k]) < ReverseBendMinRad) { k++; continue; }
                var sign = turns[k] > 0f ? 1 : -1;
                var bestIdx = k; var bestAbs = MathF.Abs(turns[k]);
                while (k < n - 3 && MathF.Abs(turns[k]) >= ReverseBendMinRad * 0.65f && (turns[k] > 0f ? 1 : -1) == sign)
                {
                    if (MathF.Abs(turns[k]) > bestAbs) { bestAbs = MathF.Abs(turns[k]); bestIdx = k; }
                    k++;
                }
                peaks.Add((bestIdx, sign));
            }
            var bands = new List<(int Lo, int Hi)>(4);
            var maxStepSpan = (int)(MaxReverseBendSpanM / 4.0f);
            for (var i = 0; i + 1 < peaks.Count; i++)
            {
                if (peaks[i].Sign == peaks[i + 1].Sign) continue;
                if (peaks[i + 1].Idx - peaks[i].Idx > maxStepSpan) continue;
                var lo = Math.Max(1, peaks[i].Idx - 7);
                var hi = Math.Min(n - 2, peaks[i + 1].Idx + 7);
                if (bands.Count > 0 && lo <= bands[^1].Hi) bands[^1] = (bands[^1].Lo, Math.Max(bands[^1].Hi, hi));
                else bands.Add((lo, hi));
            }
            return bands;
        }

        private static bool IsLocalMoveGradeSafe(List<Vector2> res, int k, Vector2 cand, WorldTerrainSampler terrain)
        {
            var yC = terrain.Sample(cand.x, cand.y);
            var yP = terrain.Sample(res[k - 1].x, res[k - 1].y);
            var yN = terrain.Sample(res[k + 1].x, res[k + 1].y);
            var dP = MathF.Max(0.5f, Vector2.Distance(res[k - 1], cand));
            var dN = MathF.Max(0.5f, Vector2.Distance(cand, res[k + 1]));
            return MathF.Abs(yC - yP) / dP <= 0.17f && MathF.Abs(yN - yC) / dN <= 0.17f;
        }
    }
}
