// RoadNetworkConditioner.TopologyPrune.cs — Macro street-network topology pruning:
// trims/omits unserved dead-end spurs, prunes empty narrow 1/2-hop lens bypasses, and
// removes redundant parallel interior connectors inside narrow unbuildable sliver blocks
// without breaking SCC connectivity or served building frontage.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MaxUnservedLocalSpurM = 260.0f;
        private const float MaxUnservedArterialSpurM = 220.0f;
        private const float SpurBldgFrontMarginM = 14.0f;
        private const float MinEmptyFieldTipClearM = 36.0f;
        private const float SpurTrimTailTriggerM = 30.0f;
        private const float SpurTrimKeepPastBldgM = 14.0f;
        private const float MaxLensBypassLenM = 145.0f;
        private const float MaxLensAltPathLenM = 165.0f;
        private const float MaxLensLateralSepM = 32.0f;
        private const float MaxParallelConnLenM = 95.0f;
        private const float MaxParallelConnSepM = 24.5f;

        private static List<RoadPolyline> SimplifyMacroTopology(
            List<RoadPolyline> roads, WorldTerrainSampler terrain, List<WorldSimBuildingMeta> buildings)
        {
            if (roads == null || roads.Count < 3) return roads;
            var hasBldgs = buildings != null && buildings.Count > 0;
            if (hasBldgs)
            {
                roads = PruneUnservedDeadEndSpurs(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
            }
            roads = PruneRedundantLensBypasses(roads, buildings);
            roads = MergeSameClassDeg2Chains(roads);
            if (hasBldgs)
            {
                roads = PruneRedundantParallelConnectors(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = PruneNestedParallelLoopArcs(roads, buildings);
                roads = PruneEmptyDetourBoomerangLoops(roads, buildings);
                roads = PruneTightUReturnLoops(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = PruneSliverBlockDividers(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = PruneAcuteNeedleTriangleChords(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = PruneAcuteHairpinDetourLoops(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = PruneTwinDiagonalYConnectors(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = PruneFanWedgeSplitLinks(roads, buildings);
                roads = PruneVacantBentBypassLoops(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = PruneShallowVacantTriangularLinks(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = ConsolidateMicroSpacedForkClusters(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = MergeTangentialPinchedDualApproaches(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = SimplifyZigzagCollectorPockets(roads, buildings);
                roads = FixNearParallelSideStreetMerges(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                RelaxSharpEndpointApproachHooks(roads, buildings);
                roads = SmoothTightReverseSHooks(roads, buildings);
                SmoothResidentialHairpinLoops(roads, terrain, buildings);
                roads = PruneUnservedDeadEndSpurs(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = CollapseTwinParallelMouthArms(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
                roads = CleanArterialKinksAndDuplicateCrossings(roads, buildings);
            }
            StraightenWigglyOpenConnectors(roads, terrain, buildings);
            SmoothAbruptReverseSBends(roads, terrain, buildings);
            roads = SmoothAcuteHairpinElbows(roads, buildings);
            roads = MergeSameClassDeg2Chains(roads);
            roads = CleanMicroLoopsAndPointedElbows(roads, buildings);
            roads = CleanGrazingMergesVacantLoopsAndStubs(roads, buildings);
            roads = PrunePostSimplifyOrphanShards(roads);
            return roads;
        }

        // --- 1. Unserved dead-end spur pruning & trimming (#3) ---
        private static List<RoadPolyline> PruneUnservedDeadEndSpurs(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            var bGrid = BuildBuildingGrid(buildings);
            if (bGrid.Count == 0) return roads;
            var cur = roads;
            for (var pass = 0; pass < 4; pass++)
            {
                var clusters = BuildEndpointClusters(cur, 1.8f, out var sNode, out var eNode);
                var nonLeafDeg = ComputeNonLeafDegrees(cur, clusters, sNode, eNode, bGrid);
                var rGrid = BuildSegmentGrid(cur);
                var next = new List<RoadPolyline>(cur.Count);
                var changed = false;
                for (var i = 0; i < cur.Count; i++)
                {
                    var rd = cur[i];
                    int d0 = clusters[sNode[i]].Deg, d1 = clusters[eNode[i]].Deg;
                    var jNonLeaf = d0 == 1 ? nonLeafDeg[eNode[i]] : nonLeafDeg[sNode[i]];
                    if (!TryKeepOrTrimSpur(cur, rGrid, i, rd, d0, d1, jNonLeaf, bGrid, out var trimmed, out var mod))
                    { changed = true; continue; }
                    if (mod) changed = true;
                    next.Add(trimmed);
                }
                if (!changed || next.Count == 0) break;
                cur = next;
            }
            return cur;
        }

        private static int[] ComputeNonLeafDegrees(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            int[] sNode, int[] eNode, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var nonLeaf = new int[clusters.Count];
            for (var i = 0; i < sNode.Length; i++)
            {
                int dS = clusters[sNode[i]].Deg, dE = clusters[eNode[i]].Deg;
                var hw = MathF.Max(2.4f, roads[i].widthMeters * 0.5f);
                if (dE >= 2 || (dS >= 3 && FindFarthestServedDistOnSpur(roads[i].pointsXZ, false, hw, bGrid, 8.0f) > 0f))
                    nonLeaf[sNode[i]]++;
                if (dS >= 2 || (dE >= 3 && FindFarthestServedDistOnSpur(roads[i].pointsXZ, true, hw, bGrid, 8.0f) > 0f))
                    nonLeaf[eNode[i]]++;
            }
            return nonLeaf;
        }

        private static bool TryKeepOrTrimSpur(
            List<RoadPolyline> allRoads, Dictionary<long, List<int>> rGrid, int selfIdx, RoadPolyline rd, int d0, int d1, int jNonLeaf,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, out RoadPolyline result, out bool modified)
        {
            result = rd; modified = false;
            if (rd.roadClass == RoadClass.Highway || jNonLeaf < 2) return true;
            var deadStart = d0 == 1 && d1 >= 2;
            var deadEnd = d1 == 1 && d0 >= 2;
            if (!deadStart && !deadEnd) return true;

            var len = TotalLength(rd.pointsXZ);
            var maxOmit = rd.roadClass == RoadClass.Arterial ? MaxUnservedArterialSpurM : MaxUnservedLocalSpurM;
            if (len > maxOmit) return true;

            var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
            var deadTip = deadStart ? rd.pointsXZ[0] : rd.pointsXZ[^1];
            var juncPt = deadStart ? rd.pointsXZ[^1] : rd.pointsXZ[0];
            // Short unserved T-extension stubs (<= 42m) into open grass beside a served T-junction (#7)
            if (rd.roadClass == RoadClass.Local && len <= 42.0f
                && !HasBuildingWithinRadius(deadTip, 12.0f + hw, bGrid)
                && FindFarthestServedDistOnSpur(rd.pointsXZ, deadStart, hw, bGrid, 8.5f) <= 0f)
                return false;
            // Dead-end U-hook stubs curling back toward their own cross street with no abutting building (#3)
            if (rd.roadClass == RoadClass.Local && len <= 85.0f && Vector2.Distance(deadTip, juncPt) <= len * 0.48f
                && !HasBuildingBoxNearPolyline(rd.pointsXZ, hw, bGrid, 9.5f))
                return false;
            // Nearly-closed dead-end hooks stopping within <= 24m of another road without connecting (iter43 #3)
            if (rd.roadClass == RoadClass.Local && len <= 110.0f && IsTipNearAnotherRoad(allRoads, rGrid, selfIdx, deadTip, juncPt, 24.0f))
            {
                var servedNearLoop = FindFarthestServedDistOnSpur(rd.pointsXZ, deadStart, hw, bGrid, 10.5f);
                if (servedNearLoop <= 0f) return false;
                if (len - servedNearLoop >= 16.0f)
                {
                    result = CloneWithTrimmedTail(rd, deadStart, MathF.Max(14.0f, servedNearLoop + 10.0f));
                    modified = true;
                }
                return true;
            }
            // Longer spurs: only omit/trim when the dead tip genuinely extends into an empty field (never in-city plaza/park bends)
            if (HasBuildingWithinRadius(deadTip, MinEmptyFieldTipClearM + hw, bGrid)) return true;

            var lastServed = FindFarthestServedDistOnSpur(rd.pointsXZ, deadStart, hw, bGrid, SpurBldgFrontMarginM);
            if (lastServed <= 0f) return false;
            if (rd.roadClass == RoadClass.Arterial || len - lastServed <= SpurTrimTailTriggerM) return true;

            var keepLen = MathF.Min(len, MathF.Max(18.0f, lastServed + SpurTrimKeepPastBldgM));
            if (keepLen >= len - 6.0f) return true;
            result = CloneWithTrimmedTail(rd, deadStart, keepLen);
            modified = true;
            return true;
        }

        private static bool IsTipNearAnotherRoad(
            List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid, int selfIdx, Vector2 deadTip, Vector2 juncPt, float maxGapM)
        {
            var lim2 = maxGapM * maxGapM;
            var gx = (int)MathF.Floor(deadTip.x / GridCellM);
            var gz = (int)MathF.Floor(deadTip.y / GridCellM);
            var seen = new HashSet<int>();
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!rGrid.TryGetValue(CellKey(gx + ox, gz + oz), out var bucket)) continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var i = bucket[b];
                    if (i == selfIdx || !seen.Add(i)) continue;
                    var pts = roads[i].pointsXZ;
                    if (pts == null || pts.Count < 2) continue;
                    for (var s = 1; s < pts.Count; s++)
                    {
                        var q = ProjectPointOnSegment(deadTip, pts[s - 1], pts[s], out _);
                        if ((q - deadTip).sqrMagnitude <= lim2 && Vector2.Distance(q, juncPt) >= 14.0f)
                            return true;
                    }
                }
            }
            return false;
        }

        private static float FindFarthestServedDistOnSpur(
            List<Vector2> pts, bool deadStart, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float marginM)
        {
            var total = TotalLength(pts);
            var juncSkip = MathF.Min(total * 0.25f, 10.0f);
            var best = 0f; var acc = 0f;
            for (var i = 1; i < pts.Count; i++)
            {
                var step = Vector2.Distance(pts[i - 1], pts[i]);
                var sub = Math.Max(1, (int)MathF.Ceiling(step / 6.0f));
                for (var s = 0; s <= sub; s++)
                {
                    var t = (float)s / sub;
                    var distAlong = acc + step * t;
                    var distFromJunc = deadStart ? (total - distAlong) : distAlong;
                    if (distFromJunc < juncSkip || distFromJunc <= best) continue;
                    var p = Vector2.Lerp(pts[i - 1], pts[i], t);
                    if (HasBuildingNearPoint(p, hw, bGrid, marginM)) best = distFromJunc;
                }
                acc += step;
            }
            return best;
        }

        private static RoadPolyline CloneWithTrimmedTail(RoadPolyline rd, bool deadStart, float keepLen)
        {
            var ordered = new List<Vector2>(rd.pointsXZ);
            if (deadStart) ordered.Reverse();
            var kept = TruncatePolylineFromStart(ordered, keepLen, out _);
            if (deadStart) kept.Reverse();
            return new RoadPolyline
            {
                id = rd.id, roadClass = rd.roadClass, widthMeters = rd.widthMeters,
                pointsXZ = kept, profileY = new List<float>(kept.Count)
            };
        }

        // --- 2. Redundant 1-hop & 2-hop empty lens bypass pruning (#5) ---
        private static List<RoadPolyline> PruneRedundantLensBypasses(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 4) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = new int[clusters.Count];
            for (var n = 0; n < clusters.Count; n++) deg[n] = inc[n]?.Count ?? 0;
            var bGrid = BuildBuildingGrid(buildings);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local) continue;
                var nA = sNode[i]; var nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var len = TotalLength(roads[i].pointsXZ);
                if (len < 12f || len > MaxLensBypassLenM) continue;
                if (!HasStrongerNarrowLensAlternative(roads, inc, removed, bGrid, i, nA, nB, len)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool HasStrongerNarrowLensAlternative(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, bool[] removed,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, int selfIdx, int nA, int nB, float selfLen)
        {
            var eA = inc[nA];
            if (eA == null) return false;
            var selfRd = roads[selfIdx];
            var maxAltLen = MathF.Min(MaxLensAltPathLenM, selfLen * 1.45f);
            for (var k = 0; k < eA.Count; k++)
            {
                var step1 = eA[k];
                if (step1.RoadIdx == selfIdx || removed[step1.RoadIdx]) continue;
                var r1 = roads[step1.RoadIdx];
                if (!IsEqualOrStrongerEdge(r1, selfRd)) continue;
                if (step1.OtherNode == nB && step1.Length <= maxAltLen
                    && IsPreferredOver(r1, step1.Length, selfRd, selfLen)
                    && MaxSampleDistToPath(selfRd.pointsXZ, r1.pointsXZ, null) <= MaxLensLateralSepM
                    && !HasUniquelyServedInteriorBuilding(selfRd, r1, null, bGrid))
                    return true;

                if (step1.Length < maxAltLen && HasTwoHopLensAlt(roads, inc[step1.OtherNode], removed, bGrid, selfIdx, step1, nB, maxAltLen))
                    return true;
            }
            return false;
        }

        private static bool HasTwoHopLensAlt(
            List<RoadPolyline> roads, List<AdjEdge> eMid, bool[] removed,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, int selfIdx, AdjEdge step1, int nB, float maxAltLen)
        {
            if (eMid == null) return false;
            var selfRd = roads[selfIdx]; var r1 = roads[step1.RoadIdx];
            for (var m = 0; m < eMid.Count; m++)
            {
                var step2 = eMid[m];
                if (step2.OtherNode != nB || step2.RoadIdx == selfIdx || step2.RoadIdx == step1.RoadIdx || removed[step2.RoadIdx])
                    continue;
                var r2 = roads[step2.RoadIdx];
                if (step1.Length + step2.Length > maxAltLen || !IsEqualOrStrongerEdge(r2, selfRd)) continue;
                if (MaxSampleDistToPath(selfRd.pointsXZ, r1.pointsXZ, r2.pointsXZ) <= MaxLensLateralSepM
                    && !HasUniquelyServedInteriorBuilding(selfRd, r1, r2, bGrid))
                    return true;
            }
            return false;
        }

        // --- 3. Redundant parallel interior triangle/block connector pruning (#2) ---
        private static List<RoadPolyline> PruneRedundantParallelConnectors(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 5) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = new int[clusters.Count];
            for (var n = 0; n < clusters.Count; n++) deg[n] = inc[n]?.Count ?? 0;
            var bGrid = BuildBuildingGrid(buildings);
            var segGrid = BuildSegmentGrid(roads);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local) continue;
                var nA = sNode[i]; var nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var len = TotalLength(roads[i].pointsXZ);
                if (len < 18f || len > MaxParallelConnLenM) continue;
                if (HasInteriorBuilding(roads[i], bGrid, 12.0f, 13.5f)) continue;
                if (!HasStrongerParallelCorridor(roads, i, sNode, eNode, segGrid, bGrid, removed)) continue;
                if (!HasShortAlternativePath(inc, removed, i, nA, nB, maxHops: 4, maxDist: 155f)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool HasStrongerParallelCorridor(
            List<RoadPolyline> roads, int selfIdx, int[] sNode, int[] eNode,
            Dictionary<long, List<int>> segGrid, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, bool[] removed)
        {
            var selfRd = roads[selfIdx]; var pts = selfRd.pointsXZ;
            var chord = pts[^1] - pts[0];
            if (chord.sqrMagnitude < 16f) return false;
            var dir = chord.normalized;
            int nA = sNode[selfIdx], nB = eNode[selfIdx];
            var p15 = SamplePolylineAtFrac(pts, 0.15f);
            var p50 = SamplePolylineAtFrac(pts, 0.50f);
            var p85 = SamplePolylineAtFrac(pts, 0.85f);
            var gx = (int)MathF.Floor(p50.x / GridCellM); var gz = (int)MathF.Floor(p50.y / GridCellM);
            var seen = new HashSet<int>();

            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!segGrid.TryGetValue(CellKey(gx + ox, gz + oz), out var list)) continue;
                for (var k = 0; k < list.Count; k++)
                {
                    var oIdx = list[k];
                    if (oIdx == selfIdx || removed[oIdx] || !seen.Add(oIdx)) continue;
                    // Never treat colinear continuations or V-forks sharing an endpoint as side-by-side parallel connectors
                    if (sNode[oIdx] == nA || sNode[oIdx] == nB || eNode[oIdx] == nA || eNode[oIdx] == nB) continue;
                    var oRd = roads[oIdx];
                    if (!IsSideBySideParallelMatch(selfRd, dir, p15, p50, p85, oRd, bGrid)) continue;
                    return true;
                }
            }
            return false;
        }

        private static bool IsSideBySideParallelMatch(
            RoadPolyline selfRd, Vector2 dir, Vector2 p15, Vector2 p50, Vector2 p85,
            RoadPolyline oRd, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var oPts = oRd.pointsXZ;
            var oChord = oPts[^1] - oPts[0];
            var oLen = oChord.magnitude;
            if (oLen < 12f) return false;
            var oDir = oChord / oLen;
            if (MathF.Abs(Vector2.Dot(dir, oDir)) < 0.80f) return false;
            if (!IsStrongerParallelCandidate(oRd, selfRd, bGrid)) return false;

            // Require true side-by-side longitudinal overlap (not end-to-end colinear proximity)
            var t15 = Vector2.Dot(p15 - oPts[0], oDir) / oLen;
            var t50 = Vector2.Dot(p50 - oPts[0], oDir) / oLen;
            var t85 = Vector2.Dot(p85 - oPts[0], oDir) / oLen;
            var minT = MathF.Min(t15, MathF.Min(t50, t85));
            var maxT = MathF.Max(t15, MathF.Max(t50, t85));
            var overlap = MathF.Min(1.08f, maxT) - MathF.Max(-0.08f, minT);
            if (overlap < MathF.Max(0.45f, (maxT - minT) * 0.65f)) return false;

            var d15 = DistPointToPolyline(p15, oPts);
            var d50 = DistPointToPolyline(p50, oPts);
            var d85 = DistPointToPolyline(p85, oPts);
            return d50 >= 3.0f && d15 <= MaxParallelConnSepM && d50 <= MaxParallelConnSepM && d85 <= MaxParallelConnSepM;
        }

        private static bool IsStrongerParallelCandidate(
            RoadPolyline cand, RoadPolyline self, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var rankDiff = RoadClassRank(cand.roadClass) - RoadClassRank(self.roadClass);
            if (rankDiff != 0) return rankDiff > 0;
            if (MathF.Abs(cand.widthMeters - self.widthMeters) > 0.5f) return cand.widthMeters > self.widthMeters;
            if (HasInteriorBuilding(cand, bGrid, 10.0f, 13.5f)) return true;
            var lenDiff = TotalLength(cand.pointsXZ) - TotalLength(self.pointsXZ);
            return MathF.Abs(lenDiff) > 3f ? lenDiff > 0f : cand.id < self.id;
        }

        private static bool HasShortAlternativePath(
            List<AdjEdge>[] inc, bool[] removed, int skipRoadIdx, int startNode, int targetNode, int maxHops, float maxDist)
        {
            var queue = new Queue<(int Node, int Hops, float Dist)>(16);
            var best = new Dictionary<int, float>(16) { [startNode] = 0f };
            queue.Enqueue((startNode, 0, 0f));
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (cur.Hops >= maxHops) continue;
                var edges = inc[cur.Node];
                if (edges == null) continue;
                for (var i = 0; i < edges.Count; i++)
                {
                    var e = edges[i];
                    if (e.RoadIdx == skipRoadIdx || removed[e.RoadIdx]) continue;
                    var nd = cur.Dist + e.Length;
                    if (nd > maxDist) continue;
                    if (e.OtherNode == targetNode) return true;
                    if (!best.TryGetValue(e.OtherNode, out var prev) || nd < prev)
                    { best[e.OtherNode] = nd; queue.Enqueue((e.OtherNode, cur.Hops + 1, nd)); }
                }
            }
            return false;
        }

        private static bool HasUniquelyServedInteriorBuilding(
            RoadPolyline selfRd, RoadPolyline altA, RoadPolyline altB, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (bGrid.Count == 0 || selfRd.pointsXZ == null || selfRd.pointsXZ.Count < 2) return false;
            var hw = MathF.Max(2.4f, selfRd.widthMeters * 0.5f);
            var altHw = MathF.Max(altA.widthMeters, altB?.widthMeters ?? 0f) * 0.5f;
            for (var s = 1; s <= 4; s++)
            {
                var p = SamplePolylineAtFrac(selfRd.pointsXZ, 0.16f + 0.17f * s);
                if (HasUnservedBldgNearSample(p, hw, altA, altB, altHw, bGrid)) return true;
            }
            return false;
        }

        private static bool HasUnservedBldgNearSample(
            Vector2 p, float hw, RoadPolyline altA, RoadPolyline altB, float altHw,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var gx = (int)MathF.Floor(p.x / 32f); var gz = (int)MathF.Floor(p.y / 32f);
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!bGrid.TryGetValue(CellKey(gx + ox, gz + oz), out var list)) continue;
                for (var k = 0; k < list.Count; k++)
                {
                    var b = list[k]; var bR = MathF.Max(b.Width, b.Depth) * 0.5f;
                    var lim = hw + bR + 10.5f;
                    var bp = new Vector2(b.X, b.Z);
                    if ((p - bp).sqrMagnitude > lim * lim) continue;
                    var altDist = DistPointToPolyline(bp, altA.pointsXZ);
                    if (altB != null) altDist = MathF.Min(altDist, DistPointToPolyline(bp, altB.pointsXZ));
                    if (altDist > altHw + bR + 16.5f) return true;
                }
            }
            return false;
        }
    }
}
