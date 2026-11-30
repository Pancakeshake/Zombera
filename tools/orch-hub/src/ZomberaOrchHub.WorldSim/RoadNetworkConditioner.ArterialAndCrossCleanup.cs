// RoadNetworkConditioner.ArterialAndCrossCleanup.cs — Macro topology passes for iter46:
// 1. Prunes redundant short local peel-off legs of arterial frontage loops enclosing empty grass
//    wedges crowded beside a nearby cross-junction (#5)
// 2. Prunes redundant short cross-streets duplicating an adjacent wider junction <= 38m away (#8)
// 3. Smooths sharp deg-2 reverse-bend V/S-kink seams (including mixed-width arterial->local joins)
//    into one continuous sweeping curve (#2 and #5 corner fairing).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MaxFrontagePeelLenM = 46.0f;
        private const float MaxFrontageLegLenM = 98.0f;
        private const float MaxFrontageWiderSpanM = 128.0f;
        private const float MaxFrontageCrowdStubM = 44.0f;
        private const float MaxDupCrossLenM = 46.0f;
        private const float MaxDupCrossAltDistM = 118.0f;
        private const float MaxDupCrossWedgeDepthM = 38.0f;
        private const float MinDeg2ReverseKinkRad = 0.72f;

        private static List<RoadPolyline> CleanArterialKinksAndDuplicateCrossings(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads == null || roads.Count < 4) return roads;
            var cur = PruneDuplicateCloseCrossConnectors(roads, buildings);
            cur = MergeSameClassDeg2Chains(cur);
            cur = PruneArterialFrontageLoopPeelOffs(cur, buildings);
            cur = SmoothDeg2ReverseKinkSeams(cur, buildings);
            cur = MergeSameClassDeg2Chains(cur);
            return cur;
        }

        // --- 1. Redundant short arterial frontage-loop peel-off pruner (#5) ---
        private static List<RoadPolyline> PruneArterialFrontageLoopPeelOffs(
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
                if (removed[i] || roads[i].roadClass != RoadClass.Local || roads[i].widthMeters > 7.2f) continue;
                var len = TotalLength(roads[i].pointsXZ);
                if (len < 12f || len > MaxFrontagePeelLenM) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;

                var aArt = HasCollectorAtNode(roads, inc[nA], i);
                var bArt = HasCollectorAtNode(roads, inc[nB], i);
                if (aArt == bArt) continue;
                int nArt = aArt ? nA : nB, nLoc = aArt ? nB : nA;
                if (HasStraightPartnerAtNode(inc[nArt], i)) continue;
                if (!FormsCrowdedArterialFrontageLoop(roads, inc, removed, i, nArt, nLoc, bGrid, rGrid))
                    continue;

                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool FormsCrowdedArterialFrontageLoop(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, bool[] removed, int peelIdx, int nArt, int nLoc,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, Dictionary<long, List<int>> rGrid)
        {
            var locEs = inc[nLoc];
            if (locEs == null) return false;
            var peelW = roads[peelIdx].widthMeters;

            for (var k = 0; k < locEs.Count; k++)
            {
                var frontE = locEs[k];
                if (frontE.RoadIdx == peelIdx || removed[frontE.RoadIdx]) continue;
                var frontRd = roads[frontE.RoadIdx];
                if (frontRd.roadClass != RoadClass.Local || frontRd.widthMeters > 7.5f) continue;
                if (frontE.Length < 25f || frontE.Length > MaxFrontageLegLenM) continue;
                var nRejoin = frontE.OtherNode;
                if (nRejoin == nArt || !HasCollectorAtNode(roads, inc[nRejoin], frontE.RoadIdx)) continue;

                if (!TryFindWiderCorridorPath(roads, inc, removed, peelIdx, frontE.RoadIdx, nArt, nRejoin,
                        peelW + 1.2f, out var corrRoads, out var minHopLen))
                    continue;
                if (corrRoads.Count < 2 || minHopLen > MaxFrontageCrowdStubM) continue;

                var frontPath = new List<Vector2>(roads[peelIdx].pointsXZ);
                if (Vector2.Distance(frontPath[^1], roads[frontE.RoadIdx].pointsXZ[0]) >
                    Vector2.Distance(frontPath[0], roads[frontE.RoadIdx].pointsXZ[0]) &&
                    Vector2.Distance(frontPath[^1], roads[frontE.RoadIdx].pointsXZ[^1]) >
                    Vector2.Distance(frontPath[0], roads[frontE.RoadIdx].pointsXZ[^1]))
                    frontPath.Reverse();
                var fPts = roads[frontE.RoadIdx].pointsXZ;
                if (Vector2.Distance(frontPath[^1], fPts[0]) <= Vector2.Distance(frontPath[^1], fPts[^1]))
                    for (var p = 1; p < fPts.Count; p++) frontPath.Add(fPts[p]);
                else
                    for (var p = fPts.Count - 2; p >= 0; p--) frontPath.Add(fPts[p]);

                if (MaxClearDistToRoadSet(roads, peelIdx, corrRoads) > 28f ||
                    MaxClearDistToRoadSet(roads, frontE.RoadIdx, corrRoads) > 28f)
                    continue;
                var poly = BuildLoopPolygon(frontPath, corrRoads, roads);
                if (HasBuildingInsidePolygon(poly, bGrid)) continue;
                if (HasUniquelyServedBldgFast(roads, rGrid, removed, peelIdx, bGrid, 24.0f)) continue;
                return true;
            }
            return false;
        }

        private static bool TryFindWiderCorridorPath(
            List<RoadPolyline> roads, List<AdjEdge>[] inc, bool[] removed, int skipA, int skipB,
            int startNode, int targetNode, float minWidth, out List<int> path, out float minHopLen)
        {
            path = null; minHopLen = float.MaxValue;
            var q = new Queue<(int Node, int Hops, float Dist, float MinHop, List<int> Path)>(12);
            var best = new Dictionary<int, float>(12) { [startNode] = 0f };
            q.Enqueue((startNode, 0, 0f, float.MaxValue, new List<int>(3)));
            var bestDist = MaxFrontageWiderSpanM + 1f;

            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                if (cur.Hops >= 3 || cur.Dist >= bestDist || inc[cur.Node] == null) continue;
                var es = inc[cur.Node];
                for (var i = 0; i < es.Count; i++)
                {
                    var e = es[i];
                    if (e.RoadIdx == skipA || e.RoadIdx == skipB || removed[e.RoadIdx]) continue;
                    var rd = roads[e.RoadIdx];
                    if (rd.widthMeters < minWidth && rd.roadClass == RoadClass.Local) continue;
                    var nd = cur.Dist + e.Length;
                    if (nd >= bestDist) continue;
                    var nMin = MathF.Min(cur.MinHop, e.Length);
                    var np = new List<int>(cur.Path) { e.RoadIdx };
                    if (e.OtherNode == targetNode) { bestDist = nd; path = np; minHopLen = nMin; continue; }
                    if (!best.TryGetValue(e.OtherNode, out var prev) || nd < prev)
                    { best[e.OtherNode] = nd; q.Enqueue((e.OtherNode, cur.Hops + 1, nd, nMin, np)); }
                }
            }
            return path != null;
        }

        // --- 2. Duplicate short cross-connector pruner (#8) ---
        private static List<RoadPolyline> PruneDuplicateCloseCrossConnectors(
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
                if (removed[i] || roads[i].roadClass != RoadClass.Local || roads[i].widthMeters > 7.0f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TotalLength(pts);
                if (len < 14f || len > MaxDupCrossLenM) continue;
                if (IsCollinearThroughSegment(inc, i, nA, nB)) continue;
                var maxAlt = MathF.Min(MaxDupCrossAltDistM, len * 3.15f + 12f);
                if (!TryFindShortPathRoads(inc, removed, i, nA, nB, 4, maxAlt, out var altRoads)) continue;
                if (altRoads.Count < 2 || !HasStrongerRoadInSet(roads, altRoads, roads[i].widthMeters + 1.0f)) continue;
                if (MaxAltRoadOffsetFromChord(pts, altRoads, roads) > MaxDupCrossWedgeDepthM) continue;
                if (HasBuildingInsidePolygon(BuildLoopPolygon(pts, altRoads, roads), bGrid)) continue;
                if (HasUniquelyServedBldgFast(roads, rGrid, removed, i, bGrid, 26.0f)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool IsCollinearThroughSegment(List<AdjEdge>[] inc, int selfIdx, int nA, int nB)
        {
            return HasStraightPartnerAtNode(inc[nA], selfIdx) || HasStraightPartnerAtNode(inc[nB], selfIdx);
        }

        private static bool HasStraightPartnerAtNode(List<AdjEdge> es, int selfIdx)
        {
            if (es == null) return false;
            Vector2 selfDir = default; var found = false;
            for (var k = 0; k < es.Count; k++)
                if (es[k].RoadIdx == selfIdx) { selfDir = es[k].OutDir; found = true; break; }
            if (!found) return false;
            for (var k = 0; k < es.Count; k++)
                if (es[k].RoadIdx != selfIdx && Vector2.Dot(selfDir, es[k].OutDir) <= -0.72f) return true;
            return false;
        }

        private static float MaxAltRoadOffsetFromChord(List<Vector2> selfPts, List<int> altRoads, List<RoadPolyline> roads)
        {
            Vector2 a = selfPts[0], b = selfPts[^1];
            var maxD = 0f;
            for (var k = 0; k < altRoads.Count; k++)
            {
                var pts = roads[altRoads[k]].pointsXZ;
                for (var p = 0; p < pts.Count; p++)
                    maxD = MathF.Max(maxD, DistPointToSeg2D(pts[p], a, b));
            }
            return maxD;
        }

        // --- 3. Sharp deg-2 reverse-kink seam smoother (#2 & #5 corner fairing) ---
        private static List<RoadPolyline> SmoothDeg2ReverseKinkSeams(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 3) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var rGrid = BuildSegmentGrid(roads);
            var removed = new bool[roads.Count];
            var any = false;

            for (var n = 0; n < clusters.Count; n++)
            {
                if (deg[n] != 2 || inc[n] == null || inc[n].Count != 2) continue;
                var e0 = inc[n][0]; var e1 = inc[n][1];
                if (e0.RoadIdx == e1.RoadIdx || removed[e0.RoadIdx] || removed[e1.RoadIdx]) continue;
                var r0 = roads[e0.RoadIdx]; var r1 = roads[e1.RoadIdx];
                if (r0.roadClass != RoadClass.Local || r1.roadClass != RoadClass.Local) continue;
                if (MathF.Abs(r0.widthMeters - r1.widthMeters) > 3.5f) continue;

                var combined = JoinDeg2Pair(r0.pointsXZ, sNode[e0.RoadIdx] == n, r1.pointsXZ, sNode[e1.RoadIdx] == n);
                var joinDist = TotalLength(r0.pointsXZ);
                var hw = MathF.Max(2.4f, MathF.Max(r0.widthMeters, r1.widthMeters) * 0.5f);
                if (!TrySmoothDeg2ReverseKink(combined, joinDist, hw, roads, rGrid, removed, e0.RoadIdx, e1.RoadIdx, bGrid, out var smoothed))
                    continue;
                r0.pointsXZ = smoothed;
                r0.widthMeters = MathF.Max(r0.widthMeters, r1.widthMeters);
                r0.profileY = new List<float>(smoothed.Count);
                removed[e1.RoadIdx] = true; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool TrySmoothDeg2ReverseKink(
            List<Vector2> pts, float joinDist, float hw, List<RoadPolyline> roads, Dictionary<long, List<int>> rGrid,
            bool[] removed, int skipA, int skipB, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, out List<Vector2> result)
        {
            result = pts;
            var res = ResampleUniform(pts, 4.0f);
            if (res.Count < 10) return false;
            var joinK = Math.Clamp((int)MathF.Round(joinDist / 4.0f), 2, res.Count - 3);
            if (!FindReverseKinkNearJoin(res, joinK, out var kA, out var kB)) return false;

            var k0 = kA <= 5 ? 0 : kA - 5;
            var k1 = res.Count - 1 - kB <= 5 ? res.Count - 1 : kB + 5;
            if (k1 - k0 < 5) return false;

            var oldSub = res.GetRange(k0, k1 - k0 + 1);
            var oldLen = TotalLength(oldSub);
            var arc = BuildSmoothSHookArc(res, k0, k1);
            var newLen = TotalLength(arc);
            if (newLen > oldLen * 0.955f) return false;
            if (bGrid.Count > 0 && HasBuildingBoxNearPolyline(arc, hw, bGrid, 2.0f)) return false;
            if (CrossesAnyOtherRoadMultiSeg(arc, roads, rGrid, skipA, skipB)) return false;
            if (bGrid.Count > 0 && HasStrandedSHookBuilding(oldSub, arc, hw, roads, removed, skipA, skipB, bGrid))
                return false;

            var merged = new List<Vector2>(k0 + arc.Count + (res.Count - k1));
            for (var i = 0; i < k0; i++) merged.Add(res[i]);
            merged.AddRange(arc);
            for (var i = k1 + 1; i < res.Count; i++) merged.Add(res[i]);
            result = merged;
            return true;
        }

        private static bool FindReverseKinkNearJoin(List<Vector2> res, int joinK, out int bestA, out int bestB)
        {
            bestA = -1; bestB = -1;
            var n = res.Count;
            var turns = new float[n];
            for (var k = 2; k < n - 2; k++)
            {
                var vIn = res[k] - res[k - 2]; var vOut = res[k + 2] - res[k];
                if (vIn.sqrMagnitude < 9f || vOut.sqrMagnitude < 9f) continue;
                turns[k] = MathF.Atan2(vIn.x * vOut.y - vIn.y * vOut.x, Vector2.Dot(vIn, vOut));
            }
            var bestSc = 0f;
            for (var a = 2; a < n - 4; a++)
            {
                if (MathF.Abs(turns[a]) < MinDeg2ReverseKinkRad) continue;
                for (var b = a + 2; b <= Math.Min(n - 3, a + 9); b++)
                {
                    if (MathF.Abs(turns[b]) < MinDeg2ReverseKinkRad || turns[a] * turns[b] >= 0f) continue;
                    if (Math.Abs(a - joinK) > 3 && Math.Abs(b - joinK) > 3) continue;
                    var sc = MathF.Abs(turns[a]) + MathF.Abs(turns[b]);
                    if (sc > bestSc) { bestSc = sc; bestA = a; bestB = b; }
                }
            }
            return bestA >= 0;
        }
    }
}
