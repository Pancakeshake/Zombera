// RoadNetworkConditioner.SliverAndCollectorCleanup.cs — Macro topology passes for iter45:
// 1. Collapses twin side-by-side parallel arms enclosing needle curb slivers (#3)
// 2. Merges tangential dual approaches pinching a tapering unusable strip upstream (#5)
// 3. Simplifies NE-style zigzag residential connector pockets, collapses <= 20m micro-stems
//    into crisp 4-way collector hubs, and smooths collector reverse/bulge kinks (#4).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MaxTwinArmLenM = 72.0f;
        private const float MaxTwinEndGapM = 18.0f;
        private const float MaxTwinMidSepM = 19.5f;
        private const float MaxPinchCrossStubM = 24.0f;
        private const float MaxMicroStemLenM = 20.5f;
        private const float MaxPocketZigzagLenM = 72.0f;

        // --- 1. Twin parallel dual-mouth arm collapse (#3) ---
        private static List<RoadPolyline> CollapseTwinParallelMouthArms(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 4) return roads;
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var cur = roads;
            for (var pass = 0; pass < 3; pass++)
            {
                if (!CollapseTwinArmPairsPass(cur, bGrid, out var next)) break;
                cur = next;
            }
            return cur;
        }

        private static bool CollapseTwinArmPairsPass(
            List<RoadPolyline> roads, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, out List<RoadPolyline> result)
        {
            result = roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var rGrid = BuildSegmentGrid(roads);
            var lens = new float[roads.Count];
            for (var k = 0; k < roads.Count; k++)
                lens[k] = roads[k].pointsXZ != null && roads[k].pointsXZ.Count >= 2 ? TotalLength(roads[k].pointsXZ) : 0f;
            var removed = new bool[roads.Count];
            var touchedNode = new HashSet<int>();
            var seen = new HashSet<int>();
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i]) continue;
                var rA = roads[i];
                var lenA = lens[i];
                if (rA.roadClass != RoadClass.Local || lenA < 22f || lenA > MaxTwinArmLenM) continue;
                int nA0 = sNode[i], nA1 = eNode[i];
                if (touchedNode.Contains(nA0) || touchedNode.Contains(nA1)) continue;
                Vector2 a0 = rA.pointsXZ[0], a1 = rA.pointsXZ[^1];
                var dA = (a1 - a0).normalized;
                seen.Clear();
                CollectGridRoadCandidates(rGrid, a0, seen);

                foreach (var j in seen)
                {
                    if (j <= i || removed[j]) continue;
                    var rB = roads[j];
                    var lenB = lens[j];
                    if (rB.roadClass != RoadClass.Local || lenB < 22f || lenB > MaxTwinArmLenM || MathF.Abs(lenA - lenB) > 18f) continue;
                    if (!MatchParallelTwinEnds(rB.pointsXZ, a0, a1, dA, out var b0, out var b1, out var bRev)) continue;
                    int nB0 = bRev ? eNode[j] : sNode[j];
                    int nB1 = bRev ? sNode[j] : eNode[j];
                    if (nA0 == nB0 || nA1 == nB1 || nA0 == nB1 || nA1 == nB0) continue;
                    if (touchedNode.Contains(nB0) || touchedNode.Contains(nB1)) continue;

                    var midA = SamplePolylineAtFrac(rA.pointsXZ, 0.5f);
                    var midB = SamplePolylineAtFrac(rB.pointsXZ, 0.5f);
                    if (Vector2.Distance(midA, midB) > MaxTwinMidSepM) continue;
                    if (HasBuildingInsidePolygon(new List<Vector2> { a0, a1, b1, b0 }, bGrid)) continue;

                    var has0 = HasCrossStubOrHubLink(inc, nA0, nB0, out var stub0);
                    var has1 = HasCrossStubOrHubLink(inc, nA1, nB1, out var stub1);
                    if (!has0 && !has1) continue;

                    var p0 = PickSpineAnchor(roads, inc, clusters, nA0, nB0, i, j, stub0, dA, bGrid);
                    var p1 = PickSpineAnchor(roads, inc, clusters, nA1, nB1, i, j, stub1, -dA, bGrid);
                    if (HasBuildingNearPoint(0.5f * (p0 + p1), MathF.Max(rA.widthMeters, rB.widthMeters) * 0.5f, bGrid, 1.5f))
                        continue;

                    ApplyTwinArmCollapseInPlace(roads, removed, i, j, stub0, stub1, sNode, eNode, nA0, nB0, nA1, nB1, p0, p1);
                    touchedNode.Add(nA0); touchedNode.Add(nA1); touchedNode.Add(nB0); touchedNode.Add(nB1);
                    any = true;
                    break;
                }
            }
            if (!any) return false;
            result = FilterRemoved(roads, removed);
            return true;
        }

        private static void CollectGridRoadCandidates(Dictionary<long, List<int>> rGrid, Vector2 pt, HashSet<int> dst)
        {
            int cx = (int)MathF.Floor(pt.x / GridCellM), cz = (int)MathF.Floor(pt.y / GridCellM);
            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
                if (rGrid.TryGetValue(CellKey(cx + dx, cz + dz), out var bucket))
                    for (var k = 0; k < bucket.Count; k++) dst.Add(bucket[k]);
        }

        private static bool MatchParallelTwinEnds(
            List<Vector2> bPts, Vector2 a0, Vector2 a1, Vector2 dA, out Vector2 b0, out Vector2 b1, out bool bRev)
        {
            b0 = bPts[0]; b1 = bPts[^1]; bRev = false;
            var dB = (b1 - b0).normalized;
            var dot = Vector2.Dot(dA, dB);
            if (MathF.Abs(dot) < 0.85f) return false;
            if (dot < 0f) { (b0, b1) = (b1, b0); bRev = true; }
            var g0 = Vector2.Distance(a0, b0);
            var g1 = Vector2.Distance(a1, b1);
            return g0 >= 3.0f && g0 <= MaxTwinEndGapM && g1 >= 3.0f && g1 <= MaxTwinEndGapM;
        }

        private static bool HasCrossStubOrHubLink(List<AdjEdge>[] inc, int nA, int nB, out int stubRoadIdx)
        {
            stubRoadIdx = -1;
            var es = inc[nA];
            if (es == null) return false;
            for (var k = 0; k < es.Count; k++)
                if (es[k].OtherNode == nB && es[k].Length <= MaxTwinEndGapM + 2f)
                { stubRoadIdx = es[k].RoadIdx; return true; }
            return false;
        }

        private static Vector2 PickSpineAnchor(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            int nA, int nB, int rA, int rB, int stubIdx, Vector2 spineDir, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var scoreA = ContinuationAlignScore(roads, inc[nA], rA, rB, stubIdx, spineDir);
            var scoreB = ContinuationAlignScore(roads, inc[nB], rA, rB, stubIdx, spineDir);
            var pos = scoreA > scoreB + 0.25f ? clusters[nA].Pos
                : (scoreB > scoreA + 0.25f ? clusters[nB].Pos : 0.5f * (clusters[nA].Pos + clusters[nB].Pos));
            return HasBuildingNearPoint(pos, 4.5f, bGrid, 1.5f) ? 0.5f * (clusters[nA].Pos + clusters[nB].Pos) : pos;
        }

        private static float ContinuationAlignScore(
            List<RoadPolyline> roads, List<AdjEdge> es, int rA, int rB, int stubIdx, Vector2 spineDir)
        {
            if (es == null) return 0f;
            var best = 0f;
            for (var k = 0; k < es.Count; k++)
            {
                var r = es[k].RoadIdx;
                if (r == rA || r == rB || r == stubIdx) continue;
                var align = MathF.Abs(Vector2.Dot(es[k].OutDir, spineDir));
                var score = align + (roads[r].widthMeters >= 8.5f ? 0.4f : 0f);
                if (score > best) best = score;
            }
            return best;
        }

        private static void ApplyTwinArmCollapseInPlace(
            List<RoadPolyline> roads, bool[] removed, int keepIdx, int dropIdx, int stub0, int stub1,
            int[] sNode, int[] eNode, int nA0, int nB0, int nA1, int nB1, Vector2 p0, Vector2 p1)
        {
            removed[dropIdx] = true;
            if (stub0 >= 0) removed[stub0] = true;
            if (stub1 >= 0) removed[stub1] = true;

            var spine = roads[keepIdx];
            spine.widthMeters = MathF.Max(spine.widthMeters, roads[dropIdx].widthMeters);
            spine.pointsXZ = BuildLinearPolyline(p0, p1, 4.0f);
            spine.profileY = new List<float>(spine.pointsXZ.Count);

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || i == keepIdx) continue;
                var s0 = sNode[i] == nA0 || sNode[i] == nB0;
                var e0 = eNode[i] == nA0 || eNode[i] == nB0;
                var s1 = sNode[i] == nA1 || sNode[i] == nB1;
                var e1 = eNode[i] == nA1 || eNode[i] == nB1;
                if ((s0 && e0) || (s1 && e1)) { removed[i] = true; continue; }
                if (s0) ReattachEndpointSmoothly(roads[i], false, p0);
                if (e0) ReattachEndpointSmoothly(roads[i], true, p0);
                if (s1) ReattachEndpointSmoothly(roads[i], false, p1);
                if (e1) ReattachEndpointSmoothly(roads[i], true, p1);
            }
        }

        private static void ReattachEndpointSmoothly(RoadPolyline rd, bool atEnd, Vector2 target)
        {
            var pts = new List<Vector2>(rd.pointsXZ);
            if (!atEnd) pts.Reverse();
            if (Vector2.Distance(pts[^1], target) < 0.25f) { pts[^1] = target; }
            else
            {
                var total = TotalLength(pts);
                var cut = MathF.Min(24f, total * 0.38f);
                var kept = TruncatePolylineFromStart(pts, total - cut, out var tan);
                if (kept.Count >= 2)
                {
                    var span = Vector2.Distance(kept[^1], target);
                    var tangCtrl = kept[^1] + tan * (span * 0.35f);
                    var ctrl = Vector2.Lerp(tangCtrl, 0.5f * (kept[^1] + target), 0.45f);
                    var arc = BuildQuadArc(kept[^1], ctrl, target, Math.Clamp((int)MathF.Ceiling(span / 4.5f), 2, 7));
                    kept.AddRange(arc);
                    pts = kept;
                }
                else pts.Add(target);
            }
            if (!atEnd) pts.Reverse();
            rd.pointsXZ = pts;
            rd.profileY = new List<float>(pts.Count);
        }

        private static List<Vector2> BuildLinearPolyline(Vector2 a, Vector2 b, float stepM)
        {
            var steps = Math.Clamp((int)MathF.Ceiling(Vector2.Distance(a, b) / stepM), 2, 24);
            var pts = new List<Vector2>(steps + 1);
            for (var s = 0; s <= steps; s++) pts.Add(Vector2.Lerp(a, b, (float)s / steps));
            return pts;
        }

        // --- 2. Tangential pinched dual-approach upstream merge (#5) ---
        private static List<RoadPolyline> MergeTangentialPinchedDualApproaches(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 5) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var rGrid = BuildSegmentGrid(roads);
            var splits = new Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>>();
            var touched = new HashSet<int>();

            for (var i = 0; i < roads.Count; i++)
            {
                var len = TotalLength(roads[i].pointsXZ);
                if (len < 6f || len > MaxPinchCrossStubM) continue;
                int n1 = sNode[i], n2 = eNode[i];
                if (n1 == n2 || deg[n1] < 3 || deg[n2] < 3) continue;
                TryMergePinchedPairAcrossStub(roads, inc, clusters, i, n1, n2, bGrid, rGrid, touched, splits);
            }
            return splits.Count > 0 ? ApplySplits(roads, splits) : roads;
        }

        private static void TryMergePinchedPairAcrossStub(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            int stubIdx, int n1, int n2, Dictionary<long, List<WorldSimBuildingMeta>> bGrid,
            Dictionary<long, List<int>> rGrid, HashSet<int> touched,
            Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>> splits)
        {
            var es1 = inc[n1]; var es2 = inc[n2];
            if (es1 == null || es2 == null) return;
            for (var a = 0; a < es1.Count; a++)
            for (var b = 0; b < es2.Count; b++)
            {
                var e1 = es1[a]; var e2 = es2[b];
                if (e1.RoadIdx == stubIdx || e2.RoadIdx == stubIdx || e1.RoadIdx == e2.RoadIdx) continue;
                if (touched.Contains(e1.RoadIdx) || touched.Contains(e2.RoadIdx)) continue;
                if (TryRelocateMinorPinchArm(roads, e1, e2, clusters[n1].Pos, clusters[n2].Pos, bGrid, rGrid, splits))
                { touched.Add(e1.RoadIdx); touched.Add(e2.RoadIdx); return; }
                if (TryRelocateMinorPinchArm(roads, e2, e1, clusters[n2].Pos, clusters[n1].Pos, bGrid, rGrid, splits))
                { touched.Add(e1.RoadIdx); touched.Add(e2.RoadIdx); return; }
            }
        }

        private static bool TryRelocateMinorPinchArm(
            List<RoadPolyline> roads, AdjEdge minorE, AdjEdge mainE, Vector2 jMinor, Vector2 jMain,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, Dictionary<long, List<int>> rGrid,
            Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>> splits)
        {
            var minorRd = roads[minorE.RoadIdx]; var mainRd = roads[mainE.RoadIdx];
            if (minorRd.roadClass != RoadClass.Local || minorRd.widthMeters > 7.0f) return false;
            if (mainRd.widthMeters < minorRd.widthMeters + 1.5f && mainRd.roadClass == RoadClass.Local) return false;
            if (minorE.Length < 55f || mainE.Length < 45f) return false;

            var minorPts = new List<Vector2>(minorRd.pointsXZ);
            if (!minorE.AtEnd) minorPts.Reverse();
            var mainPts = new List<Vector2>(mainRd.pointsXZ);
            if (mainE.AtEnd) mainPts.Reverse();

            var dMinor = (SampleFromEnd(minorPts, 32f) - jMinor).normalized;
            var dMain = (SampleFromStart(mainPts, 32f) - jMain).normalized;
            if (Vector2.Dot(dMinor, dMain) < 0.72f) return false;

            var clr20 = DistPointToPolyline(SampleFromEnd(minorPts, 20f), mainPts) - 0.5f * (minorRd.widthMeters + mainRd.widthMeters);
            if (clr20 > 14.0f) return false;

            var hw = MathF.Max(2.5f, minorRd.widthMeters * 0.5f);
            var backDists = new[] { 46f, 54f, 38f, 62f, 32f };
            for (var k = 0; k < backDists.Length; k++)
            {
                var bd = backDists[k];
                if (bd >= minorE.Length - 22f) continue;
                var pTurn = SampleFromEnd(minorPts, bd);
                if (!ProjectOntoPolyline(pTurn, mainRd.pointsXZ, out var seg, out var t, out var pHit, out var along)) continue;
                var mainTot = TotalLength(mainRd.pointsXZ);
                if (Vector2.Distance(pHit, jMain) < 34f || along < 20f || mainTot - along < 20f) continue;
                var app = pHit - pTurn;
                if (app.magnitude < 8f || app.magnitude > 36f) continue;
                var mainTan = (mainRd.pointsXZ[seg + 1] - mainRd.pointsXZ[seg]).normalized;
                if (MathF.Abs(Vector2.Dot(app.normalized, mainTan)) > 0.52f) continue;

                var kept = TruncatePolylineFromStart(minorPts, minorE.Length - (bd + 8f), out var endTan);
                if (kept.Count < 2) continue;
                var ctrl = pTurn + endTan * MathF.Min(4.5f, app.magnitude * 0.25f);
                var arc = BuildQuadArc(kept[^1], ctrl, pHit, 6);
                if (HasBuildingOnArc(arc, hw, bGrid, 2.2f) || CrossesAnyOtherRoadMultiSeg(arc, roads, rGrid, minorE.RoadIdx, mainE.RoadIdx))
                    continue;
                if (HasUnservedBldgOnDiscardedTail(minorPts, minorE.Length - bd, hw, mainRd.pointsXZ, bGrid))
                    continue;

                kept.AddRange(arc);
                if (!minorE.AtEnd) kept.Reverse();
                minorRd.pointsXZ = kept;
                minorRd.profileY = new List<float>(kept.Count);
                AddSplit(splits, mainE.RoadIdx, seg, t, pHit);
                return true;
            }
            return false;
        }

        // --- 3. NE residential pocket zigzag pruning, micro-stem collapse & collector smoothing (#4) ---
        private static List<RoadPolyline> SimplifyZigzagCollectorPockets(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 4) return roads;
            var cur = PruneRedundantPocketZigzagLinks(roads, buildings);
            cur = MergeSameClassDeg2Chains(cur);
            cur = CollapseCollectorMicroStems(cur, buildings);
            cur = MergeSameClassDeg2Chains(cur);
            SmoothCollectorBendBulges(cur, buildings);
            return cur;
        }

        private static List<RoadPolyline> PruneRedundantPocketZigzagLinks(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (buildings == null || buildings.Count == 0) return roads;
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
                var pts = roads[i].pointsXZ;
                var len = TotalLength(pts);
                var chord = Vector2.Distance(pts[0], pts[^1]);
                if (len < 34f || len > MaxPocketZigzagLenM || chord < 22f || len < chord * 1.15f) continue;
                if (MaxOffsetFromChord(pts) < 12.0f) continue;
                if (!TryFindShortPathRoads(inc, removed, i, nA, nB, 4, 215f, out var altRoads)) continue;
                if (!HasStrongerRoadInSet(roads, altRoads, roads[i].widthMeters + 1.0f)) continue;
                if (MaxClearDistToRoadSet(roads, i, altRoads) > 38.0f) continue;
                if (HasUniquelyServedBldgFast(roads, rGrid, removed, i, bGrid, 28.0f)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool HasUniquelyServedBldgFast(
            List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, bool[] removed, int selfIdx,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float maxAltDistM)
        {
            var rd = roads[selfIdx];
            var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
            var seenB = new HashSet<int>();
            var nearR = new HashSet<int>();
            for (var s = 1; s <= 7; s++)
            {
                var p = SamplePolylineAtFrac(rd.pointsXZ, s / 8.0f);
                CollectNearbyBuildings(p, hw + 10.5f, bGrid, seenB, out var hits);
                for (var k = 0; k < hits.Count; k++)
                {
                    var bp = new Vector2(hits[k].X, hits[k].Z);
                    nearR.Clear();
                    CollectGridRoadCandidates(rGrid, bp, nearR);
                    var served = false;
                    foreach (var ri in nearR)
                    {
                        if (ri == selfIdx || removed[ri]) continue;
                        if (DistPointToPolyline(bp, roads[ri].pointsXZ) - MathF.Max(2.4f, roads[ri].widthMeters * 0.5f) <= maxAltDistM)
                        { served = true; break; }
                    }
                    if (!served) return true;
                }
            }
            return false;
        }

        private static List<RoadPolyline> CollapseCollectorMicroStems(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var removed = new bool[roads.Count];
            var touchedNode = new HashSet<int>();
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local || roads[i].widthMeters > 6.5f) continue;
                var len = TotalLength(roads[i].pointsXZ);
                if (len < 6f || len > MaxMicroStemLenM) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] != 3 || deg[nB] != 3 || touchedNode.Contains(nA) || touchedNode.Contains(nB)) continue;
                var aColl = HasCollectorAtNode(roads, inc[nA], i);
                var bColl = HasCollectorAtNode(roads, inc[nB], i);
                if (aColl == bColl) continue;
                int hubNode = aColl ? nA : nB, sideNode = aColl ? nB : nA;
                var hubPos = clusters[hubNode].Pos;
                var sideEs = inc[sideNode];
                var ok = true;
                for (var k = 0; k < sideEs.Count; k++)
                {
                    if (sideEs[k].RoadIdx == i) continue;
                    var oIdx = sideEs[k].RoadIdx;
                    var oRd = roads[oIdx];
                    if (sideEs[k].OtherNode == hubNode || sNode[oIdx] == eNode[oIdx] || oRd.widthMeters > 6.5f || TotalLength(oRd.pointsXZ) < 35f)
                    { ok = false; break; }
                    var midPt = 0.5f * (clusters[sideNode].Pos + hubPos);
                    if (HasBuildingNearPoint(midPt, oRd.widthMeters * 0.5f, bGrid, 2.0f)) { ok = false; break; }
                }
                if (!ok) continue;
                removed[i] = true;
                touchedNode.Add(hubNode); touchedNode.Add(sideNode);
                for (var k = 0; k < sideEs.Count; k++)
                    if (sideEs[k].RoadIdx != i) ReattachEndpointSmoothly(roads[sideEs[k].RoadIdx], sideEs[k].AtEnd, hubPos);
                any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool HasCollectorAtNode(List<RoadPolyline> roads, List<AdjEdge> es, int skipIdx)
        {
            var cnt = 0;
            for (var k = 0; k < es.Count; k++)
                if (es[k].RoadIdx != skipIdx && (roads[es[k].RoadIdx].widthMeters >= 8.5f || roads[es[k].RoadIdx].roadClass != RoadClass.Local)) cnt++;
            return cnt >= 2;
        }
    }
}
