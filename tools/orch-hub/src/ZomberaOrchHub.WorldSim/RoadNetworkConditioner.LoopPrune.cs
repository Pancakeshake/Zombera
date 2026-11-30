// RoadNetworkConditioner.LoopPrune.cs — Macro loop & sliver-block cleanup:
// prunes nested unfronted inner parallel loop arcs (#1), short interior chords splitting
// small triangular blocks into unbuildable wedges (#2), and tight buildingless U-shaped
// return loops hanging off closely-spaced junctions on the same cross street (#3).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MinNestedArcLenM = 55.0f;
        private const float MaxNestedArcLenM = 185.0f;
        private const float MaxNestedOuterSepM = 54.0f;
        private const float MaxSliverChordLenM = 72.0f;
        private const float MaxSliverTriClearM = 26.0f;
        private const float MaxUReturnSpanM = 34.0f;
        private const float MaxUReturnLegM = 58.0f;
        private const float MaxUReturnAltM = 28.0f;

        // --- 1. Nested unfronted inner parallel loop arc pruning (#1) ---
        private static List<RoadPolyline> PruneNestedParallelLoopArcs(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 5 || buildings == null || buildings.Count == 0) return roads;
            var bGrid = BuildBuildingGrid(buildings);
            var cur = roads;
            for (var pass = 0; pass < 2; pass++)
            {
                var clusters = BuildEndpointClusters(cur, 1.8f, out var sNode, out var eNode);
                var inc = BuildAdjacency(cur, clusters.Count, sNode, eNode);
                var deg = ComputeNodeDegrees(inc);
                var removed = new bool[cur.Count];
                var any = false;

                for (var i = 0; i < cur.Count; i++)
                {
                    if (removed[i] || cur[i].roadClass != RoadClass.Local) continue;
                    int nA = sNode[i], nB = eNode[i];
                    if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                    var len = TotalLength(cur[i].pointsXZ);
                    if (len < MinNestedArcLenM || len > MaxNestedArcLenM) continue;
                    if (HasInteriorBuilding(cur[i], bGrid, 14.0f, 13.5f)) continue;
                    if (!IsNestedInsideOuterCurve(cur, inc, sNode, eNode, removed, i, nA, nB)) continue;
                    if (!HasShortAlternativePath(inc, removed, i, nA, nB, maxHops: 6, maxDist: 440f)) continue;
                    removed[i] = true; deg[nA]--; deg[nB]--; any = true;
                }
                if (!any) break;
                cur = MergeSameClassDeg2Chains(FilterRemoved(cur, removed));
            }
            return cur;
        }

        private static bool IsNestedInsideOuterCurve(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, int[] sNode, int[] eNode, bool[] removed,
            int selfIdx, int nA, int nB)
        {
            var selfRd = roads[selfIdx]; var pts = selfRd.pointsXZ;
            var p20 = SamplePolylineAtFrac(pts, 0.20f); var p40 = SamplePolylineAtFrac(pts, 0.40f);
            var p60 = SamplePolylineAtFrac(pts, 0.60f); var p80 = SamplePolylineAtFrac(pts, 0.80f);
            for (var o = 0; o < roads.Count; o++)
            {
                if (o == selfIdx || removed[o]) continue;
                var oRd = roads[o];
                if (RoadClassRank(oRd.roadClass) < RoadClassRank(selfRd.roadClass)) continue;
                if (oRd.roadClass == selfRd.roadClass && oRd.widthMeters < selfRd.widthMeters + 0.8f) continue;
                if (TotalLength(oRd.pointsXZ) < 120.0f) continue;
                if (MathF.Abs(oRd.pointsXZ[0].x - p40.x) > 350f && MathF.Abs(oRd.pointsXZ[^1].x - p40.x) > 350f) continue;
                if (MathF.Abs(oRd.pointsXZ[0].y - p40.y) > 350f && MathF.Abs(oRd.pointsXZ[^1].y - p40.y) > 350f) continue;

                var d20 = DistPointToPolyline(p20, oRd.pointsXZ);
                var d40 = DistPointToPolyline(p40, oRd.pointsXZ);
                var d60 = DistPointToPolyline(p60, oRd.pointsXZ);
                var d80 = DistPointToPolyline(p80, oRd.pointsXZ);
                if (d20 > MaxNestedOuterSepM || d40 > MaxNestedOuterSepM || d60 > MaxNestedOuterSepM || d80 > MaxNestedOuterSepM)
                    continue;
                if (MathF.Max(d40, d60) < 10.0f) continue;
                if (NodeCloseToOuter(inc, removed, nA, sNode[o], eNode[o]) || NodeCloseToOuter(inc, removed, nB, sNode[o], eNode[o]))
                    return true;
            }
            return false;
        }

        private static bool NodeCloseToOuter(List<AdjEdge>[] inc, bool[] removed, int node, int oStart, int oEnd)
        {
            if (node == oStart || node == oEnd) return true;
            return HasShortAlternativePath(inc, removed, -1, node, oStart, maxHops: 2, maxDist: 45f)
                || HasShortAlternativePath(inc, removed, -1, node, oEnd, maxHops: 2, maxDist: 45f);
        }

        // --- 2. Tight buildingless U-shaped return loop pruning (#3) ---
        private static List<RoadPolyline> PruneTightUReturnLoops(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 4 || buildings == null || buildings.Count == 0) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i]) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                if (TotalLength(roads[i].pointsXZ) > MaxUReturnSpanM) continue;
                if (TryPruneUReturnAtSpan(roads, clusters, inc, deg, removed, bGrid, i, nA, nB))
                    any = true;
            }
            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                if (TryPruneSingleEdgeUReturn(roads, inc, deg, removed, bGrid, i, nA, nB))
                    any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool TryPruneSingleEdgeUReturn(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, int[] deg, bool[] removed,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, int idx, int nA, int nB)
        {
            var pts = roads[idx].pointsXZ;
            var len = TotalLength(pts);
            var chord = Vector2.Distance(pts[0], pts[^1]);
            if (len < 35.0f || len > 130.0f || chord < 8.0f || chord > 46.0f || len < chord * 2.15f) return false;
            var dirA = (pts[1] - pts[0]).normalized;
            var dirB = (pts[^2] - pts[^1]).normalized;
            if (Vector2.Dot(dirA, dirB) < 0.45f) return false;
            if (!HasShortAlternativePath(inc, removed, idx, nA, nB, maxHops: 2, maxDist: chord * 1.25f + 5.0f)) return false;
            if (HasUniquelyServedBldgOnUReturn(roads, removed, idx, bGrid)) return false;
            removed[idx] = true; deg[nA]--; deg[nB]--;
            return true;
        }

        private static bool HasUniquelyServedBldgOnUReturn(
            List<RoadPolyline> roads, bool[] removed, int selfIdx, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var rd = roads[selfIdx]; var pts = rd.pointsXZ;
            var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
            var served = new HashSet<int>();
            for (var s = 1; s <= 5; s++)
            {
                var p = SamplePolylineAtFrac(pts, s / 6.0f);
                CollectNearbyBuildings(p, hw + 9.5f, bGrid, served, out var bldgs);
                for (var k = 0; k < bldgs.Count; k++)
                    if (!IsBuildingServedByOtherRoad(bldgs[k], roads, removed, selfIdx, 34.0f)) return true;
            }
            return served.Count > 1;
        }

        private static void CollectNearbyBuildings(
            Vector2 p, float marginM, Dictionary<long, List<WorldSimBuildingMeta>> bGrid,
            HashSet<int> seen, out List<WorldSimBuildingMeta> hits)
        {
            hits = new List<WorldSimBuildingMeta>(2);
            var gx = (int)MathF.Floor(p.x / 32f); var gz = (int)MathF.Floor(p.y / 32f);
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
                if (bGrid.TryGetValue(CellKey(gx + ox, gz + oz), out var list))
                    for (var k = 0; k < list.Count; k++)
                        if (DistPointToBuildingBox(p, list[k]) <= marginM && seen.Add(list[k].BuildingIdx))
                            hits.Add(list[k]);
        }

        private static bool IsBuildingServedByOtherRoad(
            WorldSimBuildingMeta b, List<RoadPolyline> roads, bool[] removed, int selfIdx, float maxDistM)
        {
            var bp = new Vector2(b.X, b.Z);
            for (var i = 0; i < roads.Count; i++)
            {
                if (i == selfIdx || removed[i]) continue;
                var pts = roads[i].pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                if (MathF.Abs(pts[0].x - bp.x) > 160f && MathF.Abs(pts[^1].x - bp.x) > 160f) continue;
                if (MathF.Abs(pts[0].y - bp.y) > 160f && MathF.Abs(pts[^1].y - bp.y) > 160f) continue;
                if (DistPointToPolyline(bp, pts) - MathF.Max(2.4f, roads[i].widthMeters * 0.5f) <= maxDistM)
                    return true;
            }
            return false;
        }

        private static bool HasBuildingBoxNearPolyline(
            List<Vector2> pts, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float marginM)
        {
            if (bGrid.Count == 0 || pts == null || pts.Count < 2) return false;
            var lim = hw + marginM;
            for (var s = 0; s <= 6; s++)
            {
                var p = SamplePolylineAtFrac(pts, s / 6.0f);
                var gx = (int)MathF.Floor(p.x / 32f); var gz = (int)MathF.Floor(p.y / 32f);
                for (var ox = -1; ox <= 1; ox++)
                for (var oz = -1; oz <= 1; oz++)
                    if (bGrid.TryGetValue(CellKey(gx + ox, gz + oz), out var list))
                        for (var k = 0; k < list.Count; k++)
                            if (DistPointToBuildingBox(p, list[k]) <= lim) return true;
            }
            return false;
        }

        private static float DistPointToBuildingBox(Vector2 p, WorldSimBuildingMeta b)
        {
            var dx = p.x - b.X; var dz = p.y - b.Z;
            var c = MathF.Cos(-b.YawRad); var s = MathF.Sin(-b.YawRad);
            var lx = MathF.Abs(dx * c - dz * s) - b.Width * 0.5f;
            var lz = MathF.Abs(dx * s + dz * c) - b.Depth * 0.5f;
            var ox = MathF.Max(0f, lx); var oz = MathF.Max(0f, lz);
            return ox > 0f || oz > 0f ? MathF.Sqrt(ox * ox + oz * oz) : MathF.Max(lx, lz);
        }

        private static bool TryPruneUReturnAtSpan(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            List<AdjEdge>[] inc, int[] deg, bool[] removed,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, int spanIdx, int nA, int nB)
        {
            var eA = inc[nA]; var eB = inc[nB];
            if (eA == null || eB == null) return false;
            Vector2 pA = clusters[nA].Pos, pB = clusters[nB].Pos;
            var spanLen = MathF.Max(1f, Vector2.Distance(pA, pB));

            for (var a = 0; a < eA.Count; a++)
            {
                var ea = eA[a];
                if (ea.RoadIdx == spanIdx || removed[ea.RoadIdx] || ea.Length > MaxUReturnLegM) continue;
                if (roads[ea.RoadIdx].roadClass != RoadClass.Local) continue;
                var nC = ea.OtherNode;
                if (nC == nA || nC == nB || deg[nC] < 2) continue;
                if (!TryFindSharedEdge(eB, nC, spanIdx, ea.RoadIdx, removed, out var eb)) continue;
                if (eb.Length > MaxUReturnLegM || roads[eb.RoadIdx].roadClass != RoadClass.Local) continue;

                var pC = clusters[nC].Pos;
                var alt = MathF.Abs((pB.x - pA.x) * (pC.y - pA.y) - (pB.y - pA.y) * (pC.x - pA.x)) / spanLen;
                if (alt > MaxUReturnAltM) continue;

                var drop = PickWeakerUReturnLeg(roads, ea, eb, nA, nB, deg, bGrid);
                if (drop < 0) continue;
                removed[drop] = true;
                deg[nC]--;
                deg[drop == ea.RoadIdx ? nA : nB]--;
                return true;
            }
            return false;
        }

        private static int PickWeakerUReturnLeg(
            List<RoadPolyline> roads, AdjEdge ea, AdjEdge eb, int nA, int nB, int[] deg,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var freeA = deg[nA] >= 3 && !HasInteriorBuilding(roads[ea.RoadIdx], bGrid, 8.0f, 11.0f);
            var freeB = deg[nB] >= 3 && !HasInteriorBuilding(roads[eb.RoadIdx], bGrid, 8.0f, 11.0f);
            if (!freeA && !freeB) return -1;
            if (freeA && !freeB) return ea.RoadIdx;
            if (freeB && !freeA) return eb.RoadIdx;
            var wDiff = roads[ea.RoadIdx].widthMeters - roads[eb.RoadIdx].widthMeters;
            if (MathF.Abs(wDiff) > 0.45f) return wDiff < 0f ? ea.RoadIdx : eb.RoadIdx;
            return ea.Length <= eb.Length ? ea.RoadIdx : eb.RoadIdx;
        }

        // --- 3. Short interior chord splitting small triangular block into unbuildable wedges (#2) ---
        private static List<RoadPolyline> PruneSliverBlockDividers(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 6 || buildings == null || buildings.Count == 0) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass == RoadClass.Highway) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var len = TotalLength(roads[i].pointsXZ);
                if (len < 20.0f || len > MaxSliverChordLenM) continue;
                if (roads[i].roadClass == RoadClass.Arterial && HasContinuingMajorAtBothEnds(roads, inc, removed, i, nA, nB))
                    continue;
                if (HasUniquelyServedBldgOnDetour(roads, removed, i, bGrid, 22.0f)) continue;
                if (!DividesSmallBlockIntoNarrowWedge(roads, clusters, inc, removed, i, nA, nB, len)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool HasContinuingMajorAtBothEnds(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, bool[] removed, int selfIdx, int nA, int nB) =>
            HasOtherMajorEdge(roads, inc[nA], removed, selfIdx) && HasOtherMajorEdge(roads, inc[nB], removed, selfIdx);

        private static bool HasOtherMajorEdge(
            List<RoadPolyline> roads, List<AdjEdge> edges, bool[] removed, int selfIdx)
        {
            if (edges == null) return false;
            for (var i = 0; i < edges.Count; i++)
            {
                var rIdx = edges[i].RoadIdx;
                if (rIdx != selfIdx && !removed[rIdx] && RoadClassRank(roads[rIdx].roadClass) >= 2) return true;
            }
            return false;
        }

        private static bool DividesSmallBlockIntoNarrowWedge(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            List<AdjEdge>[] inc, bool[] removed, int selfIdx, int nA, int nB, float len)
        {
            Vector2 pA = clusters[nA].Pos, pB = clusters[nB].Pos;
            var chord = pB - pA; var chordLen = MathF.Max(1f, chord.magnitude);
            var eA = inc[nA]; var eB = inc[nB];
            if (eA == null || eB == null) return false;
            var selfHw = roads[selfIdx].widthMeters * 0.5f;

            for (var a = 0; a < eA.Count; a++)
            {
                var ea = eA[a];
                if (ea.RoadIdx == selfIdx || removed[ea.RoadIdx]) continue;
                var nC = ea.OtherNode;
                if (nC == nA || nC == nB || !TryFindSharedEdge(eB, nC, selfIdx, ea.RoadIdx, removed, out var eb)) continue;
                if (ea.Length + eb.Length > len * 1.92f) continue;

                var pC = clusters[nC].Pos;
                var cross = (pB.x - pA.x) * (pC.y - pA.y) - (pB.y - pA.y) * (pC.x - pA.x);
                var clearAlt = MathF.Abs(cross) / chordLen - selfHw - 0.25f * (roads[ea.RoadIdx].widthMeters + roads[eb.RoadIdx].widthMeters);
                if (clearAlt >= MaxSliverTriClearM) continue;

                // Confirm a second short cycle exists on the opposite side (so selfIdx is purely an interior block divider)
                if (HasOppositeSideBlockCycle(clusters, inc, removed, selfIdx, nA, nB, nC, MathF.Sign(cross)))
                    return true;
            }
            return false;
        }

        private static bool HasOppositeSideBlockCycle(
            List<(Vector2 Pos, int Deg, float Weight)> clusters, List<AdjEdge>[] inc, bool[] removed,
            int selfIdx, int nA, int nB, int excludeC, int wedgeSign)
        {
            Vector2 pA = clusters[nA].Pos, pB = clusters[nB].Pos;
            var eA = inc[nA];
            if (eA == null) return false;
            for (var a = 0; a < eA.Count; a++)
            {
                var ea = eA[a];
                if (ea.RoadIdx == selfIdx || removed[ea.RoadIdx] || ea.OtherNode == excludeC || ea.OtherNode == nB) continue;
                var pO = clusters[ea.OtherNode].Pos;
                var side = MathF.Sign((pB.x - pA.x) * (pO.y - pA.y) - (pB.y - pA.y) * (pO.x - pA.x));
                if (side == wedgeSign || side == 0) continue;
                if (HasShortAlternativePath(inc, removed, selfIdx, ea.OtherNode, nB, maxHops: 3, maxDist: 165f))
                    return true;
            }
            return false;
        }

        private static int[] ComputeNodeDegrees(List<AdjEdge>[] inc)
        {
            var deg = new int[inc.Length];
            for (var n = 0; n < inc.Length; n++) deg[n] = inc[n]?.Count ?? 0;
            return deg;
        }

        // --- 4. Unfronted 2-edge boomerang / crescent detour loop pruning (#1) ---
        private static List<RoadPolyline> PruneEmptyDetourBoomerangLoops(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 5 || buildings == null || buildings.Count == 0) return roads;
            var bGrid = BuildBuildingGrid(buildings);
            var cur = roads;
            for (var pass = 0; pass < 2; pass++)
            {
                var clusters = BuildEndpointClusters(cur, 1.8f, out var sNode, out var eNode);
                var inc = BuildAdjacency(cur, clusters.Count, sNode, eNode);
                var deg = ComputeNodeDegrees(inc);
                var removed = new bool[cur.Count];
                var any = false;

                for (var n = 0; n < clusters.Count; n++)
                {
                    if (deg[n] != 2 || inc[n] == null || inc[n].Count != 2) continue;
                    if (TryPruneEmptyBoomerangAtTip(cur, clusters, inc, deg, removed, bGrid, n))
                        any = true;
                }
                if (!any) break;
                cur = MergeSameClassDeg2Chains(FilterRemoved(cur, removed));
            }
            return cur;
        }

        private static bool TryPruneEmptyBoomerangAtTip(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            List<AdjEdge>[] inc, int[] deg, bool[] removed,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, int tipNode)
        {
            var e0 = inc[tipNode][0]; var e1 = inc[tipNode][1];
            if (e0.RoadIdx == e1.RoadIdx || removed[e0.RoadIdx] || removed[e1.RoadIdx]) return false;
            if (roads[e0.RoadIdx].roadClass != RoadClass.Local || roads[e1.RoadIdx].roadClass != RoadClass.Local) return false;
            int nA = e0.OtherNode, nB = e1.OtherNode;
            if (nA == nB || deg[nA] < 3 || deg[nB] < 3) return false;
            // Require a pointed/hairpin turnaround at the tip (interior angle < ~72 deg -> dot > 0.30)
            if (Vector2.Dot(e0.OutDir, e1.OutDir) < 0.30f) return false;
            var loopLen = e0.Length + e1.Length;
            if (loopLen < 120.0f || loopLen > 620.0f) return false;
            if (HasBuildingWithinRadius(clusters[tipNode].Pos, 18.0f, bGrid)) return false;
            if (HasInteriorBuilding(roads[e0.RoadIdx], bGrid, 14.0f, 13.5f)) return false;
            if (HasInteriorBuilding(roads[e1.RoadIdx], bGrid, 14.0f, 13.5f)) return false;
            // Must have a much shorter direct alternative between nA and nB (proving this is an empty detour boomerang)
            var maxDirect = MathF.Min(240.0f, loopLen * 0.62f);
            removed[e0.RoadIdx] = true; removed[e1.RoadIdx] = true;
            if (!HasShortAlternativePath(inc, removed, -1, nA, nB, maxHops: 4, maxDist: maxDirect))
            { removed[e0.RoadIdx] = false; removed[e1.RoadIdx] = false; return false; }
            deg[tipNode] = 0; deg[nA]--; deg[nB]--;
            return true;
        }
    }
}
