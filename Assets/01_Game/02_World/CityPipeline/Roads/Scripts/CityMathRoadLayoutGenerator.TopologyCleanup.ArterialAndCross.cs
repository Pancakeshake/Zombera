using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Upstream iter46 macro topology cleanup (mirroring RoadNetworkConditioner.ArterialAndCrossCleanup):
    // 1. Prunes redundant short transverse cross-connectors duplicating an adjacent junction <= 38m away (#8)
    // 2. Prunes redundant short local peel-offs of arterial frontage loops enclosing empty grass wedges
    //    crowded next to a nearby cross-junction (#5)
    // 3. Smooths sharp deg-2 reverse-bend V/S-kink seams (including mixed-width arterial->local joins)
    //    into one continuous sweeping curve (#2 & #5 corner fairing).
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float TopoMaxFrontagePeelM = 46f;
        private const float TopoMaxFrontageLegM = 98f;
        private const float TopoMaxFrontageWiderSpanM = 128f;
        private const float TopoMaxFrontageCrowdStubM = 44f;
        private const float TopoMaxDupCrossLenM = 46f;
        private const float TopoMaxDupCrossAltM = 118f;
        private const float TopoMaxDupCrossWedgeM = 38f;
        private const float TopoMinDeg2KinkRad = 0.72f;

        private static List<RoadPolyline> TopoCleanArterialKinksAndCrossings(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads == null || roads.Count < 4) return roads;
            var cur = TopoPruneDuplicateCloseCrossings(roads, blocks, blockGrid);
            cur = TopoPruneArterialFrontagePeelOffs(cur, blocks, blockGrid);
            cur = TopoSmoothDeg2ReverseKinks(cur, blocks, blockGrid);
            return cur;
        }

        // --- 1. Duplicate short cross-connector pruner (#8) ---
        private static List<RoadPolyline> TopoPruneDuplicateCloseCrossings(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (blocks.Count == 0) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || roads[i].widthMeters > 7f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TopoPolyLength(pts);
                if (len < 14f || len > TopoMaxDupCrossLenM) continue;
                if (TopoHasStraightPartner(inc[nA], i) || TopoHasStraightPartner(inc[nB], i)) continue;
                var maxAlt = Mathf.Min(TopoMaxDupCrossAltM, len * 3.15f + 12f);
                if (!TopoFindShortAltRoadSet(inc, removed, i, nA, nB, 4, maxAlt, out var altRoads)) continue;
                if (altRoads.Count < 2 || !TopoHasWiderRoad(roads, altRoads, roads[i].widthMeters + 0.5f)) continue;
                if (TopoMaxAltOffsetFromChord(pts, altRoads, roads) > TopoMaxDupCrossWedgeM) continue;
                if (TopoHasBlockInsidePolygon(TopoBuildLoopPolygon(pts, altRoads, roads), blocks, blockGrid)) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoHasStraightPartner(List<TopoAdjEdge> es, int selfIdx)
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

        private static float TopoMaxAltOffsetFromChord(List<Vector2> selfPts, List<int> altRoads, List<RoadPolyline> roads)
        {
            Vector2 a = selfPts[0], b = selfPts[selfPts.Count - 1];
            var maxD = 0f;
            for (var k = 0; k < altRoads.Count; k++)
            {
                var pts = roads[altRoads[k]].pointsXZ;
                for (var p = 0; p < pts.Count; p++)
                    maxD = Mathf.Max(maxD, PointSegmentDistance(pts[p], a, b));
            }
            return maxD;
        }

        // --- 2. Redundant short arterial frontage-loop peel-off pruner (#5) ---
        private static List<RoadPolyline> TopoPruneArterialFrontagePeelOffs(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (blocks.Count == 0) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || roads[i].widthMeters > 7.2f) continue;
                var len = TopoPolyLength(roads[i].pointsXZ);
                if (len < 12f || len > TopoMaxFrontagePeelM) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;

                var aArt = TopoHasCollectorAtNode(roads, inc[nA], i);
                var bArt = TopoHasCollectorAtNode(roads, inc[nB], i);
                if (aArt == bArt) continue;
                int nArt = aArt ? nA : nB, nLoc = aArt ? nB : nA;
                if (TopoHasStraightPartner(inc[nArt], i)) continue;
                if (!TopoFormsCrowdedFrontageLoop(roads, inc, removed, i, nArt, nLoc, blocks, blockGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoFormsCrowdedFrontageLoop(
            List<RoadPolyline> roads, List<TopoAdjEdge>[] inc, bool[] removed, int peelIdx, int nArt, int nLoc,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var locEs = inc[nLoc];
            if (locEs == null) return false;
            var peelW = roads[peelIdx].widthMeters;

            for (var k = 0; k < locEs.Count; k++)
            {
                var frontE = locEs[k];
                if (frontE.RoadIdx == peelIdx || removed[frontE.RoadIdx]) continue;
                var frontRd = roads[frontE.RoadIdx];
                if (TopoIsProtectedRoad(frontRd) || frontRd.widthMeters > 7.5f) continue;
                if (frontE.Length < 25f || frontE.Length > TopoMaxFrontageLegM) continue;
                var nRejoin = frontE.OtherNode;
                if (nRejoin == nArt || !TopoHasCollectorAtNode(roads, inc[nRejoin], frontE.RoadIdx)) continue;

                if (!TopoFindWiderCorridorPath(roads, inc, removed, peelIdx, frontE.RoadIdx, nArt, nRejoin,
                        peelW + 1.2f, out var corrRoads, out var minHop))
                    continue;
                if (corrRoads.Count < 2 || minHop > TopoMaxFrontageCrowdStubM) continue;
                if (TopoMaxClearToSet(roads, peelIdx, corrRoads) > 28f ||
                    TopoMaxClearToSet(roads, frontE.RoadIdx, corrRoads) > 28f)
                    continue;

                var frontPath = TopoConcatPair(roads[peelIdx].pointsXZ, roads[frontE.RoadIdx].pointsXZ);
                if (TopoHasBlockInsidePolygon(TopoBuildLoopPolygon(frontPath, corrRoads, roads), blocks, blockGrid)) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, peelIdx, blocks, blockGrid)) continue;
                return true;
            }
            return false;
        }

        private static List<Vector2> TopoConcatPair(List<Vector2> a, List<Vector2> b)
        {
            var res = new List<Vector2>(a);
            Vector2 b0 = b[0], b1 = b[b.Count - 1];
            var endDist = Mathf.Min(Vector2.Distance(res[res.Count - 1], b0), Vector2.Distance(res[res.Count - 1], b1));
            var startDist = Mathf.Min(Vector2.Distance(res[0], b0), Vector2.Distance(res[0], b1));
            if (startDist < endDist) res.Reverse();
            if (Vector2.Distance(res[res.Count - 1], b0) <= Vector2.Distance(res[res.Count - 1], b1))
                for (var p = 1; p < b.Count; p++) res.Add(b[p]);
            else
                for (var p = b.Count - 2; p >= 0; p--) res.Add(b[p]);
            return res;
        }

        private static bool TopoFindWiderCorridorPath(
            List<RoadPolyline> roads, List<TopoAdjEdge>[] inc, bool[] removed, int skipA, int skipB,
            int startNode, int targetNode, float minWidth, out List<int> path, out float minHop)
        {
            path = null; minHop = float.MaxValue;
            var q = new Queue<(int Node, int Hops, float Dist, float MinH, List<int> Path)>(12);
            var best = new Dictionary<int, float>(12) { [startNode] = 0f };
            q.Enqueue((startNode, 0, 0f, float.MaxValue, new List<int>(3)));
            var bestDist = TopoMaxFrontageWiderSpanM + 1f;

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
                    var nMin = Mathf.Min(cur.MinH, e.Length);
                    var np = new List<int>(cur.Path) { e.RoadIdx };
                    if (e.OtherNode == targetNode) { bestDist = nd; path = np; minHop = nMin; continue; }
                    if (!best.TryGetValue(e.OtherNode, out var prev) || nd < prev)
                    { best[e.OtherNode] = nd; q.Enqueue((e.OtherNode, cur.Hops + 1, nd, nMin, np)); }
                }
            }
            return path != null;
        }

        // --- 3. Sharp deg-2 reverse-kink seam smoother (#2 & #5 corner fairing) ---
        private static List<RoadPolyline> TopoSmoothDeg2ReverseKinks(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 3) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var n = 0; n < nodes.Count; n++)
            {
                if (deg[n] != 2 || inc[n] == null || inc[n].Count != 2) continue;
                var e0 = inc[n][0]; var e1 = inc[n][1];
                if (e0.RoadIdx == e1.RoadIdx || removed[e0.RoadIdx] || removed[e1.RoadIdx]) continue;
                var r0 = roads[e0.RoadIdx]; var r1 = roads[e1.RoadIdx];
                if (TopoIsProtectedRoad(r0) || TopoIsProtectedRoad(r1)) continue;
                if (Mathf.Abs(r0.widthMeters - r1.widthMeters) > 3.5f) continue;

                var combined = TopoJoinDeg2Pair(r0.pointsXZ, sNode[e0.RoadIdx] == n, r1.pointsXZ, sNode[e1.RoadIdx] == n);
                var joinDist = TopoPolyLength(r0.pointsXZ);
                var hw = Mathf.Max(2.4f, Mathf.Max(r0.widthMeters, r1.widthMeters) * 0.5f);
                if (!TopoTrySmoothDeg2Kink(combined, joinDist, hw, roads, e0.RoadIdx, e1.RoadIdx, blocks, blockGrid, out var smoothed))
                    continue;
                r0.pointsXZ = smoothed;
                r0.widthMeters = Mathf.Max(r0.widthMeters, r1.widthMeters);
                if (r0.profileY != null && r0.profileY.Count > 0) r0.profileY.Clear();
                removed[e1.RoadIdx] = true; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoTrySmoothDeg2Kink(
            List<Vector2> pts, float joinDist, float hw, List<RoadPolyline> roads, int skipA, int skipB,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid, out List<Vector2> result)
        {
            result = pts;
            var res = TopoResampleUniform(pts, 4f);
            if (res.Count < 10) return false;
            var joinK = Mathf.Clamp(Mathf.RoundToInt(joinDist / 4f), 2, res.Count - 3);
            if (!TopoFindReverseKinkNearJoin(res, joinK, out var kA, out var kB)) return false;

            var k0 = kA <= 5 ? 0 : kA - 5;
            var k1 = res.Count - 1 - kB <= 5 ? res.Count - 1 : kB + 5;
            if (k1 - k0 < 5) return false;

            var oldSub = res.GetRange(k0, k1 - k0 + 1);
            var arc = TopoBuildSmoothSHookArc(res, k0, k1);
            if (TopoPolyLength(arc) > TopoPolyLength(oldSub) * 0.955f) return false;
            for (var s = 1; s < arc.Count - 1; s++)
                if (TopoHasBlockNearPoint(arc[s], hw + 2f, blocks, blockGrid)) return false;
            if (TopoArcCrossesOther(arc, roads, skipA, skipB)) return false;

            var merged = new List<Vector2>(k0 + arc.Count + (res.Count - k1));
            for (var i = 0; i < k0; i++) merged.Add(res[i]);
            merged.AddRange(arc);
            for (var i = k1 + 1; i < res.Count; i++) merged.Add(res[i]);
            result = merged;
            return true;
        }

        private static bool TopoFindReverseKinkNearJoin(List<Vector2> res, int joinK, out int bestA, out int bestB)
        {
            bestA = -1; bestB = -1;
            var n = res.Count;
            var turns = new float[n];
            for (var k = 2; k < n - 2; k++)
            {
                var vIn = res[k] - res[k - 2]; var vOut = res[k + 2] - res[k];
                if (vIn.sqrMagnitude < 9f || vOut.sqrMagnitude < 9f) continue;
                turns[k] = Mathf.Atan2(vIn.x * vOut.y - vIn.y * vOut.x, Vector2.Dot(vIn, vOut));
            }
            var bestSc = 0f;
            for (var a = 2; a < n - 4; a++)
            {
                if (Mathf.Abs(turns[a]) < TopoMinDeg2KinkRad) continue;
                for (var b = a + 2; b <= Mathf.Min(n - 3, a + 9); b++)
                {
                    if (Mathf.Abs(turns[b]) < TopoMinDeg2KinkRad || turns[a] * turns[b] >= 0f) continue;
                    if (Mathf.Abs(a - joinK) > 3 && Mathf.Abs(b - joinK) > 3) continue;
                    var sc = Mathf.Abs(turns[a]) + Mathf.Abs(turns[b]);
                    if (sc > bestSc) { bestSc = sc; bestA = a; bestB = b; }
                }
            }
            return bestA >= 0;
        }
    }
}
