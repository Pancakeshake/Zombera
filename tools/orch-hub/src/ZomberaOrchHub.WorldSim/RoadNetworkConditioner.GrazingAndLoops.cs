// RoadNetworkConditioner.GrazingAndLoops.cs — Iter48 macro topology passes:
// 1. Prunes vacant bowed 1-edge bypass loops off wider corridors enclosing empty grass blocks (#7)
// 2. Relocates grazing acute diagonal side-street merges & converging parcel-squeezing diagonals
//    back upstream into crisp >= 68 deg cubic-Hermite T-junctions (#2, #4)
// 3. Trims ultra-short <= 26 m dead-end corner projection stubs whose neighbors already have frontage (#8).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MinVacantLoopLenM = 65.0f;
        private const float MaxVacantLoopLenM = 220.0f;
        private const float MinVacantLoopOffsetM = 18.0f;
        private const float MaxCornerProjStubLenM = 24.0f;
        private const float GrazingMergeMinNearDot = 0.68f;
        private const float GrazingMergeMinMidDot = 0.82f;

        private static List<RoadPolyline> CleanGrazingMergesVacantLoopsAndStubs(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads == null || roads.Count < 3) return roads;
            var cur = PruneVacantCorridorBypassLoops(roads, buildings);
            if (!ReferenceEquals(cur, roads)) cur = MergeSameClassDeg2Chains(cur);

            var afterGrazing = RelocateGrazingDiagonalMerges(cur, buildings);
            if (!ReferenceEquals(afterGrazing, cur)) cur = MergeSameClassDeg2Chains(afterGrazing);

            var afterStubs = PruneShortCornerProjectionStubs(cur, buildings);
            if (!ReferenceEquals(afterStubs, cur)) cur = MergeSameClassDeg2Chains(afterStubs);
            return cur;
        }

        // --- 1. Vacant bowed 1-edge corridor bypass loop pruner (#7) ---
        private static List<RoadPolyline> PruneVacantCorridorBypassLoops(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 4 || buildings == null || buildings.Count == 0) return roads;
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
                if (len < MinVacantLoopLenM || len > MaxVacantLoopLenM || chord < 30f || len < chord * 1.10f) continue;
                if (MaxOffsetFromChord(pts) < MinVacantLoopOffsetM) continue;
                var maxAlt = MathF.Min(245f, len * 1.48f);
                if (!TryFindShortPathRoads(inc, removed, i, nA, nB, 3, maxAlt, out var altRoads)) continue;
                if (!HasWiderEdge(roads, altRoads, roads[i].widthMeters + 0.9f)) continue;
                if (HasExternalStraightPartner(inc[nA], i, altRoads, -0.78f) || HasExternalStraightPartner(inc[nB], i, altRoads, -0.78f))
                    continue;
                var hw = MathF.Max(2.5f, roads[i].widthMeters * 0.5f);
                if (HasInteriorRoadsideBldg(pts, hw + 18.0f, 16.0f, bGrid)) continue;
                var poly = BuildLoopPolygon(pts, altRoads, roads);
                if (CountBuildingsInsidePolygon(poly, bGrid) > 0) continue;
                if (HasUniquelyServedBldgFast(roads, rGrid, removed, i, bGrid, 22.0f)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool HasWiderEdge(List<RoadPolyline> roads, List<int> idxs, float minWidth)
        {
            for (var k = 0; k < idxs.Count; k++)
                if (roads[idxs[k]].widthMeters >= minWidth) return true;
            return false;
        }

        private static bool HasInteriorRoadsideBldg(
            List<Vector2> pts, float clearM, float endSkipM, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var total = TotalLength(pts);
            if (total <= endSkipM * 2f + 4f) return false;
            var steps = Math.Clamp((int)MathF.Ceiling((total - endSkipM * 2f) / 10f), 3, 24);
            for (var s = 0; s <= steps; s++)
            {
                var d = endSkipM + (total - endSkipM * 2f) * ((float)s / steps);
                if (HasBuildingNearPoint(SampleFromStart(pts, d), 0f, bGrid, clearM)) return true;
            }
            return false;
        }

        // --- 2. Grazing acute diagonal merge & converging parcel-sliver relocator (#2, #4) ---
        private static List<RoadPolyline> RelocateGrazingDiagonalMerges(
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
                    if (TryRelocateGrazingPair(roads, rGrid, sideE, mainE, bGrid, splits))
                    {
                        touched.Add(sideE.RoadIdx); touched.Add(mainE.RoadIdx);
                    }
                }
            }
            return splits.Count > 0 ? ApplySplits(roads, splits) : roads;
        }

        private static bool TryRelocateGrazingPair(
            List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, AdjEdge sideE, AdjEdge mainE,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid,
            Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>> splits)
        {
            var sideRd = roads[sideE.RoadIdx]; var mainRd = roads[mainE.RoadIdx];
            if (sideRd.roadClass != RoadClass.Local || sideRd.widthMeters > 7.5f) return false;
            if (mainRd.widthMeters < sideRd.widthMeters + 0.8f) return false;
            if (sideE.Length < 44f || mainE.Length < 55f) return false;

            var sidePts = new List<Vector2>(sideRd.pointsXZ);
            if (!sideE.AtEnd) sidePts.Reverse();
            var mainPts = new List<Vector2>(mainRd.pointsXZ);
            if (mainE.AtEnd) mainPts.Reverse();
            if (!IsGrazingOrConvergingSliver(sidePts, sideE.Length, mainPts, mainE.Length)) return false;

            var hw = MathF.Max(2.4f, sideRd.widthMeters * 0.5f);
            var mainTotal = TotalLength(mainRd.pointsXZ);
            var mainFwd = mainE.AtEnd ? 1f : -1f;
            var jPos = sidePts[^1];
            var backDists = new[] { 36f, 44f, 52f, 28f };
            var fwdSteps = new[] { 0f, 8f, 14f };

            for (var bi = 0; bi < backDists.Length; bi++)
            {
                var bd = backDists[bi];
                if (bd >= sideE.Length - 20f) continue;
                var kept = TruncatePolylineFromStart(sidePts, sideE.Length - bd, out var endTan);
                if (kept.Count < 2) continue;
                var pCut = kept[^1];
                if (!ProjectOntoPolyline(pCut, mainRd.pointsXZ, out _, out _, out _, out var baseAlong)) continue;

                for (var fi = 0; fi < fwdSteps.Length; fi++)
                {
                    var hitAlong = baseAlong + mainFwd * fwdSteps[fi];
                    if (hitAlong < 18f || mainTotal - hitAlong < 18f) continue;
                    if (!SamplePointAndTanAt(mainRd.pointsXZ, hitAlong, out var segIdx, out var segT, out var pHit, out var mainTan))
                        continue;
                    if (Vector2.Distance(pHit, jPos) < 18f) continue;

                    var arc = TryBuildSteepMergeArc(pCut, endTan, pHit, mainTan);
                    if (arc == null) continue;
                    var mainHw = MathF.Max(3.0f, mainRd.widthMeters * 0.5f);
                    if (HasBuildingOnMergeArc(arc, pHit, mainHw, hw, bGrid, 2.4f)) continue;
                    if (CrossesAnyOtherRoadMultiSeg(arc, roads, rGrid, sideE.RoadIdx, mainE.RoadIdx)) continue;

                    var cand = new List<Vector2>(kept.Count + arc.Count);
                    cand.AddRange(kept); cand.AddRange(arc);
                    if (DiscardedTailHasUnservedBldg(sidePts, sideE.Length - bd, hw, cand, roads, rGrid, sideE.RoadIdx, bGrid))
                        continue;

                    if (!sideE.AtEnd) cand.Reverse();
                    sideRd.pointsXZ = cand;
                    sideRd.profileY = new List<float>(cand.Count);
                    AddSplit(splits, mainE.RoadIdx, segIdx, segT, pHit);
                    return true;
                }
            }
            return false;
        }

        private static bool IsGrazingOrConvergingSliver(
            List<Vector2> sidePts, float sideLen, List<Vector2> mainPts, float mainLen)
        {
            var jPos = sidePts[^1];
            var sideNear = (SampleFromEnd(sidePts, 16f) - jPos).normalized;
            var mainNear = (SampleFromStart(mainPts, 16f) - jPos).normalized;
            if (Vector2.Dot(sideNear, mainNear) >= GrazingMergeMinNearDot
                && DistPointToPolyline(SampleFromEnd(sidePts, 22f), mainPts) <= 21.0f)
                return true;

            if (sideLen < 75f || mainLen < 60f) return false;
            var pMidA = SampleFromEnd(sidePts, 28f);
            var pMidB = SampleFromEnd(sidePts, MathF.Min(52f, sideLen - 10f));
            var mMidA = SampleFromStart(mainPts, 20f);
            var mMidB = SampleFromStart(mainPts, MathF.Min(52f, mainLen - 6f));
            if (Vector2.Dot((pMidB - pMidA).normalized, (mMidB - mMidA).normalized) < GrazingMergeMinMidDot)
                return false;
            return DistPointToPolyline(pMidA, mainPts) <= 24.0f && DistPointToPolyline(SampleFromEnd(sidePts, 44f), mainPts) <= 30.0f;
        }

        private static List<Vector2> TryBuildSteepMergeArc(Vector2 pCut, Vector2 endTan, Vector2 pHit, Vector2 mainTan)
        {
            var chord = pHit - pCut;
            var span = chord.magnitude;
            if (span < 12f || span > 44f) return null;
            var chordDir = chord / span;
            if (Vector2.Dot(endTan, chordDir) < 0.45f) return null;

            var perp = new Vector2(-mainTan.y, mainTan.x);
            if (Vector2.Dot(perp, chordDir) < 0f) perp = -perp;
            var parComp = Math.Clamp(Vector2.Dot(chordDir, mainTan), -0.32f, 0.32f);
            var arriveDir = (perp * MathF.Sqrt(1f - parComp * parComp) + mainTan * parComp).normalized;
            if (Vector2.Dot(chordDir, arriveDir) < 0.45f) return null;

            var arc = new List<Vector2>(8);
            AppendCubicPiece(arc, pCut, endTan, pHit, arriveDir, 8, false, 0.36f, 0.36f);
            return arc;
        }

        private static bool HasBuildingOnMergeArc(
            List<Vector2> arc, Vector2 pHit, float mainHw, float sideHw,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float marginM)
        {
            if (bGrid.Count == 0) return false;
            var checkPts = new List<Vector2>(arc.Count);
            for (var s = 0; s < arc.Count; s++)
                if (Vector2.Distance(arc[s], pHit) > mainHw + 0.5f) checkPts.Add(arc[s]);
            return checkPts.Count >= 2 && HasBuildingBoxNearPolyline(checkPts, sideHw, bGrid, marginM);
        }

        private static bool SamplePointAndTanAt(
            List<Vector2> pts, float dist, out int segIdx, out float segT, out Vector2 pt, out Vector2 tan)
        {
            segIdx = 0; segT = 0f; pt = pts[0]; tan = Vector2.right;
            var acc = 0f;
            for (var i = 1; i < pts.Count; i++)
            {
                var d = Vector2.Distance(pts[i - 1], pts[i]);
                if (acc + d >= dist || i == pts.Count - 1)
                {
                    segIdx = i - 1;
                    segT = d > 1e-4f ? Math.Clamp((dist - acc) / d, 0f, 1f) : 0f;
                    pt = Vector2.Lerp(pts[i - 1], pts[i], segT);
                    tan = d > 1e-4f ? (pts[i] - pts[i - 1]) / d : Vector2.right;
                    return d > 1e-4f;
                }
                acc += d;
            }
            return false;
        }

        private static bool DiscardedTailHasUnservedBldg(
            List<Vector2> sidePts, float cutDist, float hw, List<Vector2> relocatedPts,
            List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, int sideIdx,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var total = TotalLength(sidePts);
            if (total <= cutDist + 1f || bGrid.Count == 0) return false;
            var seen = new HashSet<int>();
            var checkR = hw + 14.0f;
            for (var s = 1; s <= 5; s++)
            {
                var p = SampleFromStart(sidePts, cutDist + (total - cutDist) * (s / 5f));
                int gx0 = (int)MathF.Floor((p.x - checkR) / 32f), gx1 = (int)MathF.Floor((p.x + checkR) / 32f);
                int gz0 = (int)MathF.Floor((p.y - checkR) / 32f), gz1 = (int)MathF.Floor((p.y + checkR) / 32f);
                for (var gx = gx0; gx <= gx1; gx++)
                for (var gz = gz0; gz <= gz1; gz++)
                {
                    if (!bGrid.TryGetValue(CellKey(gx, gz), out var bucket)) continue;
                    for (var k = 0; k < bucket.Count; k++)
                    {
                        var b = bucket[k];
                        if (!seen.Add(b.BuildingIdx)) continue;
                        var bPos = new Vector2(b.X, b.Z);
                        var rad = 0.5f * MathF.Max(b.Width, b.Depth);
                        if (DistPointToPolyline(bPos, sidePts) > hw + rad + 12.0f) continue;
                        if (DistPointToPolyline(bPos, relocatedPts) <= rad + 18.0f) continue;
                        if (IsBldgNearAnyOtherRoad(bPos, rad + 18.0f, roads, rGrid, sideIdx)) continue;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsBldgNearAnyOtherRoad(
            Vector2 bPos, float maxDist, List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, int skipIdx)
        {
            var gx0 = (int)MathF.Floor((bPos.x - maxDist) / GridCellM);
            var gx1 = (int)MathF.Floor((bPos.x + maxDist) / GridCellM);
            var gz0 = (int)MathF.Floor((bPos.y - maxDist) / GridCellM);
            var gz1 = (int)MathF.Floor((bPos.y + maxDist) / GridCellM);
            var seen = new HashSet<int>();
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
            {
                if (!rGrid.TryGetValue(CellKey(gx, gz), out var bucket)) continue;
                for (var k = 0; k < bucket.Count; k++)
                {
                    var r = bucket[k];
                    if (r == skipIdx || !seen.Add(r)) continue;
                    if (DistPointToPolyline(bPos, roads[r].pointsXZ) <= maxDist) return true;
                }
            }
            return false;
        }

        // --- 3. Ultra-short dead-end corner projection stub trimmer (#8) ---
        private static List<RoadPolyline> PruneShortCornerProjectionStubs(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 3 || buildings == null || buildings.Count == 0) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var rGrid = BuildSegmentGrid(roads);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local || roads[i].widthMeters > 8.0f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB) continue;
                var leafStart = deg[nA] == 1 && deg[nB] >= 3;
                var leafEnd = deg[nB] == 1 && deg[nA] >= 3;
                if (!leafStart && !leafEnd) continue;
                var len = TotalLength(roads[i].pointsXZ);
                if (len > MaxCornerProjStubLenM) continue;
                if (HasUniquelyServedBldgFast(roads, rGrid, removed, i, bGrid, 24.0f)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }
    }
}
