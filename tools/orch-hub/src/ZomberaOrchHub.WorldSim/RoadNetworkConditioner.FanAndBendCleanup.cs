// RoadNetworkConditioner.FanAndBendCleanup.cs — Macro topology passes for iter43:
// 1. Prunes redundant multi-branch fan / sliver-wedge split links (#1)
// 2. Smooths tight residential interior hairpin loops into clean sweeping arcs (#4)
// 3. Relocates acute near-parallel side-street merges to clean earlier T-junctions (#5).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MaxSliverCordLenM = 86.0f;
        private const float MaxSliverCordClearM = 22.0f;
        private const float MaxSliverBothSidesClearM = 26.0f;
        private const float MaxFanMiddleLenM = 142.0f;
        private const float MinFanMiddleLenM = 84.0f;
        private const float MaxFanPinchClearM = 27.5f;
        private const float MinHairpinLoopRatio = 1.38f;
        private const float ParallelMergeMinDot = 0.76f;

        // --- 1. Multi-branch fan / sliver-wedge split link pruning (#1) ---
        private static List<RoadPolyline> PruneFanWedgeSplitLinks(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 5 || buildings == null || buildings.Count == 0) return roads;
            var cur = PruneNarrowCorridorSliverChords(roads, buildings);
            cur = MergeSameClassDeg2Chains(cur);
            cur = PruneMiddleOfFanWedgeChains(cur, buildings);
            return MergeSameClassDeg2Chains(cur);
        }

        private static List<RoadPolyline> PruneNarrowCorridorSliverChords(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var rGrid = BuildSegmentGrid(roads);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local || roads[i].widthMeters > 7.5f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var len = TotalLength(roads[i].pointsXZ);
                if (len < 16f || len > MaxSliverCordLenM) continue;
                if (!IsSandwichedBetweenTwoRoads(roads, rGrid, removed, i, MaxSliverBothSidesClearM)) continue;
                if (!TryFindShortPathRoads(inc, removed, i, nA, nB, 3, MathF.Min(220f, len * 3.1f), out var altRoads)) continue;
                if (!HasStrongerRoadInSet(roads, altRoads, roads[i].widthMeters)) continue;
                if (MaxClearDistToRoadSet(roads, i, altRoads) > MaxSliverCordClearM) continue;
                if (HasUniquelyServedBldgOnDetour(roads, removed, i, bGrid, 26.0f)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool IsSandwichedBetweenTwoRoads(
            List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, bool[] removed, int selfIdx, float maxSideClr)
        {
            var pts = roads[selfIdx].pointsXZ;
            var chord = pts[^1] - pts[0];
            if (chord.sqrMagnitude < 100f) return false;
            var dir = chord.normalized;
            var leftN = new Vector2(-dir.y, dir.x);
            var p50 = SamplePolylineAtFrac(pts, 0.50f);
            float dL = 999f, dR = 999f;
            var seen = new HashSet<int>();
            var gx = (int)MathF.Floor(p50.x / GridCellM);
            var gz = (int)MathF.Floor(p50.y / GridCellM);
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!rGrid.TryGetValue(CellKey(gx + ox, gz + oz), out var bucket)) continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var r = bucket[b];
                    if (r == selfIdx || removed[r] || !seen.Add(r)) continue;
                    var oPts = roads[r].pointsXZ;
                    if (oPts == null || oPts.Count < 2) continue;
                    SampleSideClearance(p50, leftN, oPts, 0.5f * (roads[r].widthMeters + roads[selfIdx].widthMeters), ref dL, ref dR);
                }
            }
            return dL <= maxSideClr && dR <= maxSideClr;
        }

        private static List<RoadPolyline> PruneMiddleOfFanWedgeChains(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var rGrid = BuildSegmentGrid(roads);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local || roads[i].widthMeters > 7.5f) continue;
                if (!TryTraceFanChain(roads, inc, deg, sNode, eNode, removed, i, out var chain, out var pts, out int nA, out int nB))
                    continue;
                if (deg[nA] < 3 || deg[nB] < 3 || nA == nB) continue;
                var totalLen = TotalLength(pts);
                if (totalLen < MinFanMiddleLenM || totalLen > MaxFanMiddleLenM) continue;
                if (!IsPinchedBetweenLeftAndRightFanRoads(roads, rGrid, removed, chain, pts)) continue;
                if (!HasShortAltSkippingSet(inc, removed, chain, nA, nB, 5, 290f)) continue;
                if (HasUniquelyServedBldgOnChain(roads, removed, chain, bGrid, 32.0f)) continue;
                for (var c = 0; c < chain.Count; c++) removed[chain[c]] = true;
                deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool TryTraceFanChain(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, int[] deg, int[] sNode, int[] eNode, bool[] removed,
            int startIdx, out List<int> chain, out List<Vector2> mergedPts, out int nA, out int nB)
        {
            chain = new List<int>(2) { startIdx };
            mergedPts = new List<Vector2>(roads[startIdx].pointsXZ);
            nA = sNode[startIdx]; nB = eNode[startIdx];
            if (deg[nA] == 2 && deg[nB] >= 3) { mergedPts.Reverse(); (nA, nB) = (nB, nA); }
            if (deg[nA] < 3) return false;
            if (deg[nB] == 2 && inc[nB] != null && inc[nB].Count == 2)
            {
                var nextE = inc[nB][0].RoadIdx == startIdx ? inc[nB][1] : inc[nB][0];
                if (removed[nextE.RoadIdx] || roads[nextE.RoadIdx].roadClass != RoadClass.Local || roads[nextE.RoadIdx].widthMeters > 7.5f)
                    return false;
                chain.Add(nextE.RoadIdx);
                var seg = new List<Vector2>(roads[nextE.RoadIdx].pointsXZ);
                if (nextE.AtEnd) seg.Reverse();
                for (var k = 1; k < seg.Count; k++) mergedPts.Add(seg[k]);
                nB = nextE.OtherNode;
            }
            return deg[nB] >= 3;
        }

        private static bool IsPinchedBetweenLeftAndRightFanRoads(
            List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, bool[] removed, List<int> chain, List<Vector2> pts)
        {
            var chord = pts[^1] - pts[0];
            if (chord.sqrMagnitude < 400f) return false;
            var dir = chord.normalized;
            var leftN = new Vector2(-dir.y, dir.x);
            var p25 = SamplePolylineAtFrac(pts, 0.25f);
            var p50 = SamplePolylineAtFrac(pts, 0.50f);
            var p75 = SamplePolylineAtFrac(pts, 0.75f);
            float dL25 = 999f, dR25 = 999f, dL75 = 999f, dR75 = 999f, dL50 = 999f, dR50 = 999f;
            var seen = new HashSet<int>();
            var gx0 = (int)MathF.Floor((MathF.Min(p25.x, p75.x) - 55f) / GridCellM);
            var gx1 = (int)MathF.Floor((MathF.Max(p25.x, p75.x) + 55f) / GridCellM);
            var gz0 = (int)MathF.Floor((MathF.Min(p25.y, p75.y) - 55f) / GridCellM);
            var gz1 = (int)MathF.Floor((MathF.Max(p25.y, p75.y) + 55f) / GridCellM);
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
            {
                if (!rGrid.TryGetValue(CellKey(gx, gz), out var bucket)) continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var r = bucket[b];
                    if (removed[r] || chain.Contains(r) || !seen.Add(r)) continue;
                    var oPts = roads[r].pointsXZ;
                    if (oPts == null || oPts.Count < 2) continue;
                    var hwSum = 0.5f * roads[r].widthMeters + 3.2f;
                    SampleSideClearance(p25, leftN, oPts, hwSum, ref dL25, ref dR25);
                    SampleSideClearance(p50, leftN, oPts, hwSum, ref dL50, ref dR50);
                    SampleSideClearance(p75, leftN, oPts, hwSum, ref dL75, ref dR75);
                }
            }
            var pinchedWest = dL25 <= MaxFanPinchClearM && dR25 <= MaxFanPinchClearM;
            var pinchedEast = dL75 <= MaxFanPinchClearM && dR75 <= MaxFanPinchClearM;
            return (pinchedWest || pinchedEast) && MathF.Min(dL50, dR50) <= 34.0f && MathF.Max(dL50, dR50) <= 44.0f;
        }

        private static void SampleSideClearance(
            Vector2 p, Vector2 leftN, List<Vector2> oPts, float hwSum, ref float dL, ref float dR)
        {
            var best2 = float.MaxValue; var closest = p;
            for (var s = 1; s < oPts.Count; s++)
            {
                var q = ProjectPointOnSegment(p, oPts[s - 1], oPts[s], out _);
                var d2 = (q - p).sqrMagnitude;
                if (d2 < best2) { best2 = d2; closest = q; }
            }
            var clr = MathF.Sqrt(best2) - hwSum;
            if (clr > 65f) return;
            var side = Vector2.Dot(closest - p, leftN);
            if (side > 2.0f && clr < dL) dL = clr;
            else if (side < -2.0f && clr < dR) dR = clr;
        }

        // --- 2. Tight residential interior hairpin loop smoothing (#4) ---
        private static void SmoothResidentialHairpinLoops(
            List<RoadPolyline> roads, WorldTerrainSampler terrain, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 3) return;
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var rGrid = BuildSegmentGrid(roads);
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (rd.roadClass != RoadClass.Local || rd.pointsXZ == null || rd.pointsXZ.Count < 8) continue;
                var pts = rd.pointsXZ;
                var len = TotalLength(pts);
                var chord = Vector2.Distance(pts[0], pts[^1]);
                if (len < 45f || len > 185f || chord < 22f || len < chord * MinHairpinLoopRatio) continue;
                if (!FindTightHairpinApex(pts, out var apex, out var apexOff) || apexOff < 14.0f) continue;

                var bestArc = TryBuildCleanHairpinArc(roads, rGrid, i, pts[0], pts[^1], apex, apexOff, rd.widthMeters, terrain, bGrid);
                if (bestArc == null) continue;
                rd.pointsXZ = bestArc;
                rd.profileY = new List<float>(bestArc.Count);
            }
        }

        private static bool FindTightHairpinApex(List<Vector2> pts, out Vector2 apex, out float apexOff)
        {
            apex = default; apexOff = 0f;
            var res = ResampleUniform(pts, 5.0f);
            if (res.Count < 9) return false;
            var minDot = 1f; var bestK = -1;
            for (var k = 3; k < res.Count - 3; k++)
            {
                var vIn = res[k - 1] - res[k - 3];
                var vOut = res[k + 3] - res[k + 1];
                if (vIn.sqrMagnitude < 9f || vOut.sqrMagnitude < 9f) continue;
                var dot = Vector2.Dot(vIn.normalized, vOut.normalized);
                if (dot < minDot) { minDot = dot; bestK = k; }
            }
            if (bestK < 0 || minDot > -0.45f) return false;
            apex = res[bestK];
            apexOff = DistPointToSeg2D(apex, pts[0], pts[^1]);
            return true;
        }

        private static bool IsPointNearOtherRoad(
            Vector2 p, List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, int selfIdx, float minClearM)
        {
            var gx = (int)MathF.Floor(p.x / GridCellM);
            var gz = (int)MathF.Floor(p.y / GridCellM);
            var min2 = minClearM * minClearM;
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!rGrid.TryGetValue(CellKey(gx + ox, gz + oz), out var bucket)) continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var r = bucket[b];
                    if (r == selfIdx) continue;
                    var oPts = roads[r].pointsXZ;
                    for (var s = 1; s < oPts.Count; s++)
                        if ((ProjectPointOnSegment(p, oPts[s - 1], oPts[s], out _) - p).sqrMagnitude < min2) return true;
                }
            }
            return false;
        }

        private static List<Vector2> TryBuildCleanHairpinArc(
            List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, int selfIdx, Vector2 p0, Vector2 p1, Vector2 apex, float apexOff,
            float widthM, WorldTerrainSampler terrain, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var chord = p1 - p0;
            var cLen = chord.magnitude;
            var perp = new Vector2(-chord.y, chord.x) / MathF.Max(1e-4f, cLen);
            if (Vector2.Dot(apex - p0, perp) < 0f) perp = -perp;
            var mid = 0.5f * (p0 + p1);
            var hw = MathF.Max(2.4f, widthM * 0.5f);
            var bows = new[] { 0.0f, 0.25f, 0.45f, 0.65f, 0.85f };
            for (var b = 0; b < bows.Length; b++)
            {
                var ctrl = mid + perp * (apexOff * bows[b]);
                var steps = Math.Clamp((int)MathF.Ceiling(cLen / 5.5f), 8, 24);
                var cand = new List<Vector2>(steps + 1);
                var ok = true;
                for (var s = 0; s <= steps; s++)
                {
                    var t = (float)s / steps; var inv = 1f - t;
                    var pt = inv * inv * p0 + 2f * inv * t * ctrl + t * t * p1;
                    if (s > 0 && s < steps && HasBuildingNearPoint(pt, hw, bGrid, 3.0f)) { ok = false; break; }
                    cand.Add(pt);
                }
                if (!ok) continue;
                if (IsPointNearOtherRoad(cand[cand.Count / 2], roads, rGrid, selfIdx, 10.0f)) continue;
                if (terrain != null && !HasCleanConnectorTerrain(cand, terrain)) continue;
                if (CrossesAnyOtherRoadMultiSeg(cand, roads, rGrid, selfIdx)) continue;
                if (TotalLength(cand) < TotalLength(roads[selfIdx].pointsXZ) * 0.86f) return cand;
            }
            return null;
        }

        // --- 3. Acute near-parallel side-street merge relocator (#5) ---
        private static List<RoadPolyline> FixNearParallelSideStreetMerges(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 4) return roads;
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var rGrid = BuildSegmentGrid(roads);
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var splits = new Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>>();
            var touched = new HashSet<int>();

            for (var n = 0; n < clusters.Count; n++)
            {
                var es = inc[n];
                if (es == null || es.Count < 3) continue;
                for (var a = 0; a < es.Count; a++)
                for (var b = 0; b < es.Count; b++)
                {
                    if (a == b) continue;
                    var sideE = es[a]; var mainE = es[b];
                    if (deg[sideE.OtherNode] < 2) continue;
                    if (touched.Contains(sideE.RoadIdx) || touched.Contains(mainE.RoadIdx)) continue;
                    if (TryRelocateParallelSideMerge(roads, rGrid, sideE, mainE, bGrid, splits))
                    {
                        touched.Add(sideE.RoadIdx); touched.Add(mainE.RoadIdx);
                    }
                }
            }
            return splits.Count > 0 ? ApplySplits(roads, splits) : roads;
        }

        private static bool TryRelocateParallelSideMerge(
            List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, AdjEdge sideE, AdjEdge mainE,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid,
            Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>> splits)
        {
            var sideRd = roads[sideE.RoadIdx]; var mainRd = roads[mainE.RoadIdx];
            if (sideRd.roadClass != RoadClass.Local) return false;
            if (RoadClassRank(mainRd.roadClass) < RoadClassRank(sideRd.roadClass)) return false;
            if (mainRd.roadClass == sideRd.roadClass && mainRd.widthMeters < sideRd.widthMeters + 0.8f) return false;
            if (sideE.Length < 44f || mainE.Length < 55f) return false;

            var sidePts = new List<Vector2>(sideRd.pointsXZ);
            if (!sideE.AtEnd) sidePts.Reverse();
            var mainPts = new List<Vector2>(mainRd.pointsXZ);
            if (mainE.AtEnd) mainPts.Reverse();

            var jPos = sidePts[^1];
            var sideDir = (SampleFromEnd(sidePts, 16f) - jPos).normalized;
            var mainDir = (SampleFromStart(mainPts, 16f) - jPos).normalized;
            if (Vector2.Dot(sideDir, mainDir) < ParallelMergeMinDot) return false;
            if (DistPointToPolyline(SampleFromEnd(sidePts, 22f), mainPts) > 19.0f) return false;

            var hw = MathF.Max(2.4f, sideRd.widthMeters * 0.5f);
            var backDists = new[] { 42f, 50f, 35f, 58f };
            for (var k = 0; k < backDists.Length; k++)
            {
                var bd = backDists[k];
                if (bd >= sideE.Length - 22f) continue;
                var pTurn = SampleFromEnd(sidePts, bd);
                if (!ProjectOntoPolyline(pTurn, mainRd.pointsXZ, out var segIdx, out var segT, out var pHit, out var hitAlong))
                    continue;
                var mainTotal = TotalLength(mainRd.pointsXZ);
                if (hitAlong < 24f || mainTotal - hitAlong < 24f) continue;
                var approach = pHit - pTurn;
                if (approach.magnitude < 7f || approach.magnitude > 34f) continue;
                var mainTan = (mainRd.pointsXZ[segIdx + 1] - mainRd.pointsXZ[segIdx]).normalized;
                if (MathF.Abs(Vector2.Dot(approach.normalized, mainTan)) > 0.50f) continue;

                var kept = TruncatePolylineFromStart(sidePts, sideE.Length - (bd + 8f), out var endTan);
                if (kept.Count < 2) continue;
                var ctrl = pTurn + endTan * MathF.Min(4f, approach.magnitude * 0.25f);
                var turnArc = BuildQuadArc(kept[^1], ctrl, pHit, 6);
                if (HasBuildingOnArc(turnArc, hw, bGrid, 2.5f) || CrossesAnyOtherRoadMultiSeg(turnArc, roads, rGrid, sideE.RoadIdx, mainE.RoadIdx))
                    continue;
                if (HasUnservedBldgOnDiscardedTail(sidePts, sideE.Length - bd, hw, mainRd.pointsXZ, bGrid))
                    continue;

                kept.AddRange(turnArc);
                if (!sideE.AtEnd) kept.Reverse();
                sideRd.pointsXZ = kept;
                sideRd.profileY = new List<float>(kept.Count);
                AddSplit(splits, mainE.RoadIdx, segIdx, segT, pHit);
                return true;
            }
            return false;
        }
    }
}
