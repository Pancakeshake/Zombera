using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Upstream iter43 macro topology passes (mirroring RoadNetworkConditioner.FanAndBendCleanup/ReverseBends):
    // 1. Prunes multi-branch fan / sliver-wedge split links (#1)
    // 2. Detects nearly-closed dead-end hooks stopping just short of another road (#3)
    // 3. Smooths tight residential interior hairpin loops (#4)
    // 4. Relocates acute near-parallel side-street merges onto clean earlier T-junctions (#5)
    // 5. Relaxes closely-spaced opposing reverse S-bends (#7) & guards against orphan mini-shards (#0).
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float TopoMaxSliverCordM = 86f;
        private const float TopoMaxSliverCordClearM = 22f;
        private const float TopoMaxFanMiddleLenM = 142f;
        private const float TopoMinFanMiddleLenM = 84f;
        private const float TopoMaxFanPinchClearM = 27.5f;
        private const float TopoParallelMergeMinDot = 0.76f;
        private const float TopoReverseBendMinRad = 0.72f;
        private const float TopoMaxReverseBendSpanM = 54f;

        // --- #3 helper: dead-end tip stopping just short of another road ---
        private static bool TopoIsTipNearAnotherRoad(
            List<RoadPolyline> roads, int selfIdx, Vector2 deadTip, Vector2 juncPt, float maxGapM)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                if (i == selfIdx) continue;
                var pts = roads[i].pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                for (var s = 1; s < pts.Count; s++)
                {
                    var q = TopoProjectOnSeg(deadTip, pts[s - 1], pts[s], out _);
                    if (Vector2.Distance(q, deadTip) <= maxGapM && Vector2.Distance(q, juncPt) >= 14f)
                        return true;
                }
            }
            return false;
        }

        // --- #1: Multi-branch fan / sliver-wedge split link pruning ---
        private static List<RoadPolyline> TopoPruneFanWedgeLinks(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 5) return roads;
            var cur = TopoPruneSliverCorridorChords(roads, blocks, blockGrid);
            return TopoPruneMiddleOfFanChains(cur, blocks, blockGrid);
        }

        private static List<RoadPolyline> TopoPruneSliverCorridorChords(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;
            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || roads[i].widthMeters > 7.5f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var len = TopoPolyLength(roads[i].pointsXZ);
                if (len < 16f || len > TopoMaxSliverCordM) continue;
                if (!TopoIsSandwichedBetweenTwoRoads(roads, removed, i, 26f)) continue;
                if (!TopoFindShortAltRoadSet(inc, removed, i, nA, nB, 3, Mathf.Min(220f, len * 3.1f), out var alt)) continue;
                if (!TopoHasWiderRoad(roads, alt, roads[i].widthMeters)) continue;
                if (TopoMaxClearToSet(roads, i, alt) > TopoMaxSliverCordClearM) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static List<RoadPolyline> TopoPruneMiddleOfFanChains(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;
            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || roads[i].widthMeters > 7.5f) continue;
                if (!TopoTryTraceFanChain(roads, inc, deg, sNode, eNode, removed, i, out var chain, out var pts, out var nA, out var nB))
                    continue;
                if (deg[nA] < 3 || deg[nB] < 3 || nA == nB) continue;
                var totalLen = TopoPolyLength(pts);
                if (totalLen < TopoMinFanMiddleLenM || totalLen > TopoMaxFanMiddleLenM) continue;
                if (!TopoIsPinchedBetweenFanRoads(roads, removed, chain, pts)) continue;
                if (!TopoHasAltSkippingChain(inc, removed, chain, nA, nB, 5, 290f)) continue;
                if (TopoHasUniqueBlockOnChain(roads, removed, chain, blocks, blockGrid)) continue;
                for (var c = 0; c < chain.Count; c++) removed[chain[c]] = true;
                deg[nA]--; deg[nB]--; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoTryTraceFanChain(
            List<RoadPolyline> roads, List<TopoAdjEdge>[] inc, int[] deg, int[] sNode, int[] eNode, bool[] removed,
            int startIdx, out List<int> chain, out List<Vector2> merged, out int nA, out int nB)
        {
            chain = new List<int>(2) { startIdx };
            merged = new List<Vector2>(roads[startIdx].pointsXZ);
            nA = sNode[startIdx]; nB = eNode[startIdx];
            if (deg[nA] == 2 && deg[nB] >= 3) { merged.Reverse(); var tmp = nA; nA = nB; nB = tmp; }
            if (deg[nA] < 3) return false;
            if (deg[nB] == 2 && inc[nB] != null && inc[nB].Count == 2)
            {
                var nextE = inc[nB][0].RoadIdx == startIdx ? inc[nB][1] : inc[nB][0];
                if (removed[nextE.RoadIdx] || TopoIsProtectedRoad(roads[nextE.RoadIdx]) || roads[nextE.RoadIdx].widthMeters > 7.5f)
                    return false;
                chain.Add(nextE.RoadIdx);
                var seg = new List<Vector2>(roads[nextE.RoadIdx].pointsXZ);
                if (Vector2.Distance(seg[0], merged[merged.Count - 1]) > Vector2.Distance(seg[seg.Count - 1], merged[merged.Count - 1]))
                    seg.Reverse();
                for (var k = 1; k < seg.Count; k++) merged.Add(seg[k]);
                nB = nextE.OtherNode;
            }
            return deg[nB] >= 3;
        }

        private static bool TopoIsPinchedBetweenFanRoads(
            List<RoadPolyline> roads, bool[] removed, List<int> chain, List<Vector2> pts)
        {
            var chord = pts[pts.Count - 1] - pts[0];
            if (chord.sqrMagnitude < 400f) return false;
            var dir = chord.normalized;
            var leftN = new Vector2(-dir.y, dir.x);
            var p25 = TopoSampleAtFrac(pts, 0.25f);
            var p50 = TopoSampleAtFrac(pts, 0.50f);
            var p75 = TopoSampleAtFrac(pts, 0.75f);
            float dL25 = 999f, dR25 = 999f, dL50 = 999f, dR50 = 999f, dL75 = 999f, dR75 = 999f;
            for (var r = 0; r < roads.Count; r++)
            {
                if (removed[r] || chain.Contains(r)) continue;
                var oPts = roads[r].pointsXZ;
                if (oPts == null || oPts.Count < 2) continue;
                var hwSum = 0.5f * roads[r].widthMeters + 3.2f;
                TopoSampleSideClr(p25, leftN, oPts, hwSum, ref dL25, ref dR25);
                TopoSampleSideClr(p50, leftN, oPts, hwSum, ref dL50, ref dR50);
                TopoSampleSideClr(p75, leftN, oPts, hwSum, ref dL75, ref dR75);
            }
            var pinchedW = dL25 <= TopoMaxFanPinchClearM && dR25 <= TopoMaxFanPinchClearM;
            var pinchedE = dL75 <= TopoMaxFanPinchClearM && dR75 <= TopoMaxFanPinchClearM;
            return (pinchedW || pinchedE) && Mathf.Min(dL50, dR50) <= 34f && Mathf.Max(dL50, dR50) <= 44f;
        }

        // --- #4: Tight residential hairpin loop smoothing ---
        private static void TopoSmoothResidentialHairpins(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (TopoIsProtectedRoad(rd) || rd.pointsXZ.Count < 4) continue;
                var pts = rd.pointsXZ;
                var len = TopoPolyLength(pts);
                var chord = Vector2.Distance(pts[0], pts[pts.Count - 1]);
                if (len < 45f || len > 185f || chord < 22f || len < chord * 1.38f) continue;
                if (!TopoFindTightHairpinApex(pts, out var apex, out var apexOff) || apexOff < 14f) continue;
                var arc = TopoTryBuildHairpinArc(roads, i, pts[0], pts[pts.Count - 1], apex, apexOff, rd.widthMeters, blocks, blockGrid);
                if (arc == null) continue;
                rd.pointsXZ = arc;
                if (rd.profileY != null && rd.profileY.Count > 0) rd.profileY.Clear();
            }
        }

        private static bool TopoFindTightHairpinApex(List<Vector2> pts, out Vector2 apex, out float apexOff)
        {
            apex = default; apexOff = 0f;
            var res = TopoResampleUniform(pts, 5f);
            if (res.Count < 9) return false;
            var minDot = 1f; var bestK = -1;
            for (var k = 3; k < res.Count - 3; k++)
            {
                var vIn = res[k - 1] - res[k - 3]; var vOut = res[k + 3] - res[k + 1];
                if (vIn.sqrMagnitude < 9f || vOut.sqrMagnitude < 9f) continue;
                var dot = Vector2.Dot(vIn.normalized, vOut.normalized);
                if (dot < minDot) { minDot = dot; bestK = k; }
            }
            if (bestK < 0 || minDot > -0.45f) return false;
            apex = res[bestK];
            apexOff = PointSegmentDistance(apex, pts[0], pts[pts.Count - 1]);
            return true;
        }

        private static bool TopoIsPointNearOtherRoad(Vector2 p, List<RoadPolyline> roads, int selfIdx, float minClearM)
        {
            for (var r = 0; r < roads.Count; r++)
                if (r != selfIdx && TopoDistToPolyline(p, roads[r].pointsXZ) < minClearM) return true;
            return false;
        }

        private static List<Vector2> TopoTryBuildHairpinArc(
            List<RoadPolyline> roads, int selfIdx, Vector2 p0, Vector2 p1, Vector2 apex, float apexOff,
            float widthM, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var chord = p1 - p0;
            var perp = new Vector2(-chord.y, chord.x) / Mathf.Max(1e-4f, chord.magnitude);
            if (Vector2.Dot(apex - p0, perp) < 0f) perp = -perp;
            var mid = 0.5f * (p0 + p1);
            var hw = Mathf.Max(2.4f, widthM * 0.5f);
            var bows = new[] { 0f, 0.25f, 0.45f, 0.65f, 0.85f };
            for (var b = 0; b < bows.Length; b++)
            {
                var ctrl = mid + perp * (apexOff * bows[b]);
                var steps = Mathf.Clamp(Mathf.CeilToInt(chord.magnitude / 5.5f), 8, 24);
                var cand = new List<Vector2>(steps + 1);
                var ok = true;
                for (var s = 0; s <= steps; s++)
                {
                    var t = (float)s / steps; var inv = 1f - t;
                    var pt = inv * inv * p0 + 2f * inv * t * ctrl + t * t * p1;
                    if (s > 0 && s < steps && TopoHasBlockNearPoint(pt, hw + 2.5f, blocks, blockGrid)) { ok = false; break; }
                    cand.Add(pt);
                }
                if (ok && !TopoIsPointNearOtherRoad(cand[cand.Count / 2], roads, selfIdx, 10f)
                    && !TopoCrossesOtherRoad(cand, roads, selfIdx) && TopoPolyLength(cand) < TopoPolyLength(roads[selfIdx].pointsXZ) * 0.86f)
                    return cand;
            }
            return null;
        }

        // --- #5: Acute near-parallel side-street merge relocation ---
        private static List<RoadPolyline> TopoFixNearParallelSideMerges(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 4) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var touched = new HashSet<int>();
            var extraSplits = new List<RoadPolyline>();
            for (var n = 0; n < nodes.Count; n++)
            {
                var es = inc[n];
                if (es == null || es.Count < 3) continue;
                for (var a = 0; a < es.Count; a++)
                for (var b = 0; b < es.Count; b++)
                {
                    if (a == b || deg[es[a].OtherNode] < 2 || touched.Contains(es[a].RoadIdx) || touched.Contains(es[b].RoadIdx)) continue;
                    if (TopoTryRelocateParallelMerge(roads, es[a], es[b], nodes[n], blocks, blockGrid, extraSplits))
                    { touched.Add(es[a].RoadIdx); touched.Add(es[b].RoadIdx); }
                }
            }
            if (extraSplits.Count == 0) return roads;
            var outList = new List<RoadPolyline>(roads.Count + extraSplits.Count);
            outList.AddRange(roads);
            outList.AddRange(extraSplits);
            return outList;
        }

        private static bool TopoTryRelocateParallelMerge(
            List<RoadPolyline> roads, TopoAdjEdge sideE, TopoAdjEdge mainE, Vector2 jPos,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid, List<RoadPolyline> extraSplits)
        {
            var sideRd = roads[sideE.RoadIdx]; var mainRd = roads[mainE.RoadIdx];
            if (TopoIsProtectedRoad(sideRd) || mainRd.widthMeters < sideRd.widthMeters + 0.8f) return false;
            if (sideE.Length < 44f || mainE.Length < 55f) return false;

            var sideAtEnd = Vector2.Distance(sideRd.pointsXZ[sideRd.pointsXZ.Count - 1], jPos) <= Vector2.Distance(sideRd.pointsXZ[0], jPos);
            var mainAtEnd = Vector2.Distance(mainRd.pointsXZ[mainRd.pointsXZ.Count - 1], jPos) <= Vector2.Distance(mainRd.pointsXZ[0], jPos);
            var sidePts = new List<Vector2>(sideRd.pointsXZ);
            if (!sideAtEnd) sidePts.Reverse();
            var mainPts = new List<Vector2>(mainRd.pointsXZ);
            if (mainAtEnd) mainPts.Reverse();

            var sDir = (TopoSampleAtFrac(sidePts, Mathf.Clamp01(1f - 16f / sideE.Length)) - jPos).normalized;
            var mDir = (TopoSampleAtFrac(mainPts, Mathf.Clamp01(16f / mainE.Length)) - jPos).normalized;
            if (Vector2.Dot(sDir, mDir) < TopoParallelMergeMinDot) return false;
            if (TopoDistToPolyline(TopoSampleAtFrac(sidePts, Mathf.Clamp01(1f - 22f / sideE.Length)), mainPts) > 19f) return false;

            var hw = Mathf.Max(2.4f, sideRd.widthMeters * 0.5f);
            var backDists = new[] { 42f, 50f, 35f, 58f };
            for (var k = 0; k < backDists.Length; k++)
            {
                var bd = backDists[k];
                if (bd >= sideE.Length - 22f) continue;
                var pTurn = TopoSampleAtFrac(sidePts, Mathf.Clamp01(1f - bd / sideE.Length));
                if (!TopoProjectOnPolyline(pTurn, mainRd.pointsXZ, out var segIdx, out var pHit, out var along)) continue;
                var mTot = TopoPolyLength(mainRd.pointsXZ);
                if (along < 24f || mTot - along < 24f) continue;
                var app = pHit - pTurn;
                if (app.magnitude < 7f || app.magnitude > 34f) continue;
                var mTan = (mainRd.pointsXZ[segIdx + 1] - mainRd.pointsXZ[segIdx]).normalized;
                if (Mathf.Abs(Vector2.Dot(app.normalized, mTan)) > 0.50f) continue;

                var kept = TopoTrimSpurPoints(sidePts, false, sideE.Length - (bd + 8f));
                if (kept.Count < 2) continue;
                var endTan = (kept[kept.Count - 1] - kept[kept.Count - 2]).normalized;
                var ctrl = pTurn + endTan * Mathf.Min(4f, app.magnitude * 0.25f);
                var arc = new List<Vector2>(6);
                var blocked = false;
                for (var s = 1; s <= 6; s++)
                {
                    var t = s / 6f; var inv = 1f - t;
                    var pt = inv * inv * kept[kept.Count - 1] + 2f * inv * t * ctrl + t * t * pHit;
                    if (s < 6 && TopoHasBlockNearPoint(pt, hw + 2f, blocks, blockGrid)) { blocked = true; break; }
                    arc.Add(pt);
                }
                if (blocked) continue;
                kept.AddRange(arc);
                if (!sideAtEnd) kept.Reverse();
                sideRd.pointsXZ = kept;
                if (sideRd.profileY != null && sideRd.profileY.Count > 0) sideRd.profileY.Clear();
                TopoSplitRoadAtSegment(mainRd, segIdx, pHit, extraSplits);
                return true;
            }
            return false;
        }

        // --- #7: Closely spaced opposing hillside reverse S-bend relaxation ---
        private static void TopoSmoothAbruptReverseSBends(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (rd == null || rd.pointsXZ == null || rd.pointsXZ.Count < 4 || TopoPolyLength(rd.pointsXZ) < 42f) continue;
                var res = TopoResampleUniform(rd.pointsXZ, 4f);
                if (res.Count < 11) continue;
                var bands = TopoFindReverseBendBands(res);
                if (bands.Count == 0) continue;
                var hw = Mathf.Max(2.4f, rd.widthMeters * 0.5f);
                var mod = false;
                for (var b = 0; b < bands.Count; b++)
                {
                    var (lo, hi) = bands[b];
                    for (var iter = 0; iter < 110; iter++)
                    for (var k = lo; k <= hi; k++)
                    {
                        var cand = Vector2.Lerp(res[k], 0.5f * (res[k - 1] + res[k + 1]), 0.72f);
                        if (TopoHasBlockNearPoint(cand, hw + 2.5f, blocks, blockGrid)) continue;
                        res[k] = cand; mod = true;
                    }
                }
                if (mod && !TopoCrossesOtherRoad(res, roads, i))
                {
                    rd.pointsXZ = res;
                    if (rd.profileY != null && rd.profileY.Count > 0) rd.profileY.Clear();
                }
            }
        }

        // --- #0: Post-simplify disconnected mini-shard guard ---
        private static List<RoadPolyline> TopoPruneOrphanShards(List<RoadPolyline> roads)
        {
            if (roads.Count < 4) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out _);
            var n = roads.Count;
            var parent = new int[n]; var compLen = new float[n]; var compCnt = new int[n];
            for (var i = 0; i < n; i++) { parent[i] = i; compLen[i] = TopoPolyLength(roads[i].pointsXZ); compCnt[i] = 1; }
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) { parent[b] = a; compLen[a] += compLen[b]; compCnt[a] += compCnt[b]; } }
            var owner = new int[nodes.Count];
            for (var i = 0; i < owner.Length; i++) owner[i] = -1;
            for (var i = 0; i < n; i++)
            {
                if (owner[sNode[i]] >= 0) Union(owner[sNode[i]], i); else owner[sNode[i]] = i;
                if (owner[eNode[i]] >= 0) Union(owner[eNode[i]], i); else owner[eNode[i]] = i;
            }
            var maxLen = 0f;
            for (var i = 0; i < n; i++) if (compLen[Find(i)] > maxLen) maxLen = compLen[Find(i)];
            if (maxLen < 400f) return roads;
            var kept = new List<RoadPolyline>(n);
            for (var i = 0; i < n; i++)
            {
                var r = Find(i);
                if (!TopoIsProtectedRoad(roads[i]) && compCnt[r] <= 4 && compLen[r] < 240f) continue;
                kept.Add(roads[i]);
            }
            return kept.Count > 0 ? kept : roads;
        }

        private static bool TopoIsSandwichedBetweenTwoRoads(List<RoadPolyline> roads, bool[] removed, int selfIdx, float maxSideClr)
        {
            var pts = roads[selfIdx].pointsXZ;
            var chord = pts[pts.Count - 1] - pts[0];
            if (chord.sqrMagnitude < 100f) return false;
            var dir = chord.normalized;
            var leftN = new Vector2(-dir.y, dir.x);
            var p50 = TopoSampleAtFrac(pts, 0.50f);
            float dL = 999f, dR = 999f;
            for (var r = 0; r < roads.Count; r++)
            {
                if (r == selfIdx || removed[r] || roads[r].pointsXZ == null || roads[r].pointsXZ.Count < 2) continue;
                TopoSampleSideClr(p50, leftN, roads[r].pointsXZ, 0.5f * (roads[r].widthMeters + roads[selfIdx].widthMeters), ref dL, ref dR);
            }
            return dL <= maxSideClr && dR <= maxSideClr;
        }

        private static List<(int Lo, int Hi)> TopoFindReverseBendBands(List<Vector2> res)
        {
            var n = res.Count;
            var turns = new float[n];
            for (var k = 3; k < n - 3; k++)
            {
                var vIn = res[k] - res[k - 3]; var vOut = res[k + 3] - res[k];
                if (vIn.sqrMagnitude >= 16f && vOut.sqrMagnitude >= 16f)
                    turns[k] = Mathf.Atan2(vIn.x * vOut.y - vIn.y * vOut.x, Vector2.Dot(vIn, vOut));
            }
            var peaks = new List<(int Idx, int Sign)>(8);
            var idx = 3;
            while (idx < n - 3)
            {
                if (Mathf.Abs(turns[idx]) < TopoReverseBendMinRad) { idx++; continue; }
                var sign = turns[idx] > 0f ? 1 : -1; var bestI = idx; var bestA = Mathf.Abs(turns[idx]);
                while (idx < n - 3 && Mathf.Abs(turns[idx]) >= TopoReverseBendMinRad * 0.65f && (turns[idx] > 0f ? 1 : -1) == sign)
                { if (Mathf.Abs(turns[idx]) > bestA) { bestA = Mathf.Abs(turns[idx]); bestI = idx; } idx++; }
                peaks.Add((bestI, sign));
            }
            var bands = new List<(int Lo, int Hi)>(4);
            var maxStep = (int)(TopoMaxReverseBendSpanM / 4f);
            for (var i = 0; i + 1 < peaks.Count; i++)
            {
                if (peaks[i].Sign == peaks[i + 1].Sign || peaks[i + 1].Idx - peaks[i].Idx > maxStep) continue;
                var lo = Mathf.Max(1, peaks[i].Idx - 7); var hi = Mathf.Min(n - 2, peaks[i + 1].Idx + 7);
                if (bands.Count > 0 && lo <= bands[bands.Count - 1].Hi) bands[bands.Count - 1] = (bands[bands.Count - 1].Lo, Mathf.Max(bands[bands.Count - 1].Hi, hi));
                else bands.Add((lo, hi));
            }
            return bands;
        }
    }
}
