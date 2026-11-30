using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Upstream iter47 macro topology cleanup (mirroring RoadNetworkConditioner.MicroLoopsAndElbows):
    // 1. Prunes pinched curb-sized 180-deg self-loop / teardrop return hooks beside junctions (#3)
    // 2. Prunes shortest transverse return leg of tiny <= 860 m^2 micro-loops wrapping <= 1 small
    //    block plus follow-up unserved backside sliver return loops (#4)
    // 3. Replaces sharp pointed interior bend elbows (even beside an adjacent block) with a smooth
    //    G1 continuous-radius two-piece Hermite curve shifted clear of the block (#8).
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float TopoMaxPinchedSelfLoopM = 85f;
        private const float TopoMaxPinchedSelfDiamM = 32f;
        private const float TopoMaxMicroTriReturnM = 34f;
        private const float TopoMaxMicroTriAltM = 95f;
        private const float TopoMaxMicroTriAreaSqM = 860f;
        private const float TopoMaxMicroTriCrowdHopM = 24f;
        private const float TopoMaxSharpElbowDot = 0.35f;

        private static List<RoadPolyline> TopoCleanMicroLoopsAndElbows(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads == null || roads.Count < 2) return roads;
            var cur = TopoPrunePinchedSelfLoops(roads, blocks, blockGrid);
            var afterMicro = TopoPruneMicroSingleBlockLoops(cur, blocks, blockGrid);
            if (!ReferenceEquals(afterMicro, cur))
                cur = TopoMergeSameWidthDeg2Local(afterMicro);
            var afterBack = TopoPruneBacksideSliverLoops(cur, blocks, blockGrid);
            if (!ReferenceEquals(afterBack, cur))
                cur = TopoMergeSameWidthDeg2Local(afterBack);
            TopoSmoothPointedElbows(cur, blocks, blockGrid);
            return cur;
        }

        // --- 1. Pinched 180-deg curb-sized self-loop pruner (#3) ---
        private static List<RoadPolyline> TopoPrunePinchedSelfLoops(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (TopoIsProtectedRoad(rd) || rd.widthMeters > 8f || rd.pointsXZ.Count < 4) continue;
                var pts = rd.pointsXZ;
                var isSelf = sNode[i] == eNode[i] || Vector2.Distance(pts[0], pts[pts.Count - 1]) <= 6f;
                if (!isSelf || deg[sNode[i]] < 3) continue;
                var len = TopoPolyLength(pts);
                if (len < 12f || len > TopoMaxPinchedSelfLoopM) continue;
                var maxD = 0f;
                for (var p = 1; p < pts.Count - 1; p++) maxD = Mathf.Max(maxD, Vector2.Distance(pts[0], pts[p]));
                if (maxD > TopoMaxPinchedSelfDiamM) continue;
                if (TopoHasBlockInsidePolygon(pts, blocks, blockGrid)) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        // --- 2. Micro-triangle / single-block cramped return-leg & backside sliver pruners (#4) ---
        private static List<RoadPolyline> TopoPruneMicroSingleBlockLoops(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 4 || blocks.Count == 0) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || roads[i].widthMeters > 7.5f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TopoPolyLength(pts);
                if (len < 12f || len > TopoMaxMicroTriReturnM) continue;
                if (!TopoFindShortAltRoadSet(inc, removed, i, nA, nB, 4, TopoMaxMicroTriAltM, out var altRoads)) continue;
                if (altRoads.Count < 2 || TopoMinEdgeLength(roads, altRoads) > TopoMaxMicroTriCrowdHopM) continue;
                if (TopoHasExtStraightPartner(inc[nA], i, altRoads, -0.72f) || TopoHasExtStraightPartner(inc[nB], i, altRoads, -0.72f))
                    continue;
                var poly = TopoBuildLoopPolygon(pts, altRoads, roads);
                if (TopoPolygonAreaAbs(poly) > TopoMaxMicroTriAreaSqM) continue;
                if (TopoCountBlocksInsidePolygon(poly, blocks, blockGrid) > 1) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static List<RoadPolyline> TopoPruneBacksideSliverLoops(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 4 || blocks.Count == 0) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || roads[i].widthMeters > 7.5f) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TopoPolyLength(pts);
                var chord = Vector2.Distance(pts[0], pts[pts.Count - 1]);
                if (len < 30f || len > 98f || len < chord * 1.08f) continue;
                if (!TopoFindShortAltRoadSet(inc, removed, i, nA, nB, 3, 130f, out var altRoads)) continue;
                if (altRoads.Count < 2 || TopoMinEdgeLength(roads, altRoads) > TopoMaxMicroTriCrowdHopM) continue;
                if (TopoHasExtStraightPartner(inc[nA], i, altRoads, -0.88f) || TopoHasExtStraightPartner(inc[nB], i, altRoads, -0.88f))
                    continue;
                if (TopoMaxClearToSet(roads, i, altRoads) > 24f) continue;
                var poly = TopoBuildLoopPolygon(pts, altRoads, roads);
                if (TopoCountBlocksInsidePolygon(poly, blocks, blockGrid) > 1) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static List<RoadPolyline> TopoMergeSameWidthDeg2Local(List<RoadPolyline> roads)
        {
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
                if (Mathf.Abs(r0.widthMeters - r1.widthMeters) > 0.5f) continue;
                r0.pointsXZ = TopoJoinDeg2Pair(r0.pointsXZ, sNode[e0.RoadIdx] == n, r1.pointsXZ, sNode[e1.RoadIdx] == n);
                if (r0.profileY != null && r0.profileY.Count > 0) r0.profileY.Clear();
                removed[e1.RoadIdx] = true; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoHasExtStraightPartner(List<TopoAdjEdge> es, int selfIdx, List<int> altRoads, float negDotLim)
        {
            if (es == null) return false;
            Vector2 selfDir = default; var found = false;
            for (var k = 0; k < es.Count; k++)
                if (es[k].RoadIdx == selfIdx) { selfDir = es[k].OutDir; found = true; break; }
            if (!found) return false;
            for (var k = 0; k < es.Count; k++)
            {
                var r = es[k].RoadIdx;
                if (r == selfIdx || altRoads.Contains(r)) continue;
                if (Vector2.Dot(selfDir, es[k].OutDir) <= negDotLim) return true;
            }
            return false;
        }

        private static float TopoMinEdgeLength(List<RoadPolyline> roads, List<int> idxs)
        {
            var best = float.MaxValue;
            for (var k = 0; k < idxs.Count; k++) best = Mathf.Min(best, TopoPolyLength(roads[idxs[k]].pointsXZ));
            return best;
        }

        private static float TopoPolygonAreaAbs(List<Vector2> poly)
        {
            if (poly == null || poly.Count < 3) return float.MaxValue;
            double sum = 0;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                sum += (double)poly[j].x * poly[i].y - (double)poly[i].x * poly[j].y;
            return (float)(System.Math.Abs(sum) * 0.5);
        }

        private static int TopoCountBlocksInsidePolygon(
            List<Vector2> poly, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid)
        {
            if (poly == null || poly.Count < 3 || blocks.Count == 0) return 0;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (var i = 0; i < poly.Count; i++)
            {
                var p = poly[i];
                if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                if (p.y < minZ) minZ = p.y; if (p.y > maxZ) maxZ = p.y;
            }
            var x0 = Mathf.FloorToInt(minX / TopoBlockCellMeters); var x1 = Mathf.FloorToInt(maxX / TopoBlockCellMeters);
            var z0 = Mathf.FloorToInt(minZ / TopoBlockCellMeters); var z1 = Mathf.FloorToInt(maxZ / TopoBlockCellMeters);
            var seen = new HashSet<int>(); var cnt = 0;
            for (var gx = x0; gx <= x1; gx++)
            for (var gz = z0; gz <= z1; gz++)
            {
                if (!grid.TryGetValue(((long)gx << 32) ^ (uint)gz, out var bucket)) continue;
                for (var b = 0; b < bucket.Count; b++)
                {
                    var bi = bucket[b];
                    if (!seen.Add(bi)) continue;
                    var ctr = blocks[bi].Bounds.center;
                    if (ctr.x >= minX && ctr.x <= maxX && ctr.y >= minZ && ctr.y <= maxZ && TopoPointInPoly2D(ctr, poly))
                        cnt++;
                }
            }
            return cnt;
        }

        // --- 3. Sharp pointed interior elbow continuous-radius smoother (#8) ---
        private static void TopoSmoothPointedElbows(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (TopoIsProtectedRoad(rd) || rd.pointsXZ.Count < 6 || TopoPolyLength(rd.pointsXZ) < 60f) continue;
                var res = TopoResampleUniform(rd.pointsXZ, 4f);
                if (res.Count < 16) continue;
                var hw = Mathf.Max(2.5f, rd.widthMeters * 0.5f);
                var modified = false;
                for (var pass = 0; pass < 3; pass++)
                {
                    if (!TopoTrySmoothOneElbow(res, hw, roads, i, blocks, blockGrid, out var next)) break;
                    res = next; modified = true;
                }
                if (!modified) continue;
                rd.pointsXZ = res;
                if (rd.profileY != null && rd.profileY.Count > 0) rd.profileY.Clear();
            }
        }

        private static bool TopoTrySmoothOneElbow(
            List<Vector2> res, float hw, List<RoadPolyline> roads, int selfIdx,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid, out List<Vector2> next)
        {
            next = res;
            var apexK = TopoFindSharpestElbow(res, out _, out _);
            if (apexK < 0) return false;
            var fracs = new[] { 0f, 0.30f, 0.60f, 0.85f, 1.00f };
            var arms = new[] { 10, 8, 6 };

            for (var ai = 0; ai < arms.Length; ai++)
            {
                var arm = arms[ai];
                int k0 = apexK - arm, k1 = apexK + arm;
                if (k0 < 2 || k1 > res.Count - 3) continue;
                Vector2 pA = res[k0], pB = res[k1], pApex = res[apexK];
                var tA = (res[k0] - res[k0 - 2]).normalized;
                var tB = (res[k1 + 2] - res[k1]).normalized;
                if (Vector2.Dot(tA, (pApex - pA).normalized) < 0.45f || Vector2.Dot(tB, (pB - pApex).normalized) < 0.45f)
                    continue;
                var tQ = (pB - pA).normalized;
                var baseMid = 0.25f * pA + 0.5f * pApex + 0.25f * pB;

                for (var si = 0; si < fracs.Length; si++)
                {
                    var q = Vector2.Lerp(baseMid, pApex, fracs[si]);
                    if (Vector2.Dot((q - pA).normalized, tA) < 0.35f || Vector2.Dot((pB - q).normalized, tB) < 0.35f)
                        continue;
                    var arc = TopoBuildG1TwoPieceHermite(pA, tA, q, tQ, pB, tB);
                    var blocked = false;
                    for (var s = 1; s < arc.Count - 1; s++)
                        if (TopoHasBlockNearPoint(arc[s], hw + 2.4f, blocks, blockGrid)) { blocked = true; break; }
                    if (blocked || TopoCrossesOtherRoad(arc, roads, selfIdx)) continue;
                    var merged = new List<Vector2>(k0 + arc.Count + (res.Count - k1));
                    for (var k = 0; k < k0; k++) merged.Add(res[k]);
                    merged.AddRange(arc);
                    for (var k = k1 + 1; k < res.Count; k++) merged.Add(res[k]);
                    next = merged;
                    return true;
                }
            }
            return false;
        }

        private static int TopoFindSharpestElbow(List<Vector2> res, out Vector2 bestIn, out Vector2 bestOut)
        {
            bestIn = default; bestOut = default;
            var bestK = -1; var minDot = TopoMaxSharpElbowDot;
            for (var k = 6; k < res.Count - 6; k++)
            {
                var dIn = res[k] - res[k - 4]; var dOut = res[k + 4] - res[k];
                if (dIn.sqrMagnitude < 100f || dOut.sqrMagnitude < 100f) continue;
                var uIn = dIn.normalized; var uOut = dOut.normalized;
                var dot = Vector2.Dot(uIn, uOut);
                if (dot >= minDot) continue;
                var locIn = (res[k] - res[k - 2]).normalized;
                var locOut = (res[k + 2] - res[k]).normalized;
                if (Vector2.Dot(locIn, locOut) > 0.38f) continue;
                var minD1 = 1f;
                for (var j = k - 1; j <= k + 1; j++)
                    minD1 = Mathf.Min(minD1, Vector2.Dot((res[j] - res[j - 1]).normalized, (res[j + 1] - res[j]).normalized));
                if (minD1 > 0.68f) continue;
                minDot = dot; bestK = k; bestIn = uIn; bestOut = uOut;
            }
            return bestK;
        }

        private static List<Vector2> TopoBuildG1TwoPieceHermite(
            Vector2 pA, Vector2 tA, Vector2 q, Vector2 tQ, Vector2 pB, Vector2 tB)
        {
            var pts = new List<Vector2>(17);
            TopoAppendCubicPiece(pts, pA, tA, q, tQ, 8, true, 0.36f, 0.42f);
            TopoAppendCubicPiece(pts, q, tQ, pB, tB, 8, false, 0.42f, 0.36f);
            return pts;
        }

        private static void TopoAppendCubicPiece(
            List<Vector2> dst, Vector2 p0, Vector2 t0, Vector2 p1, Vector2 t1, int steps, bool includeStart, float f0, float f1)
        {
            var len = Mathf.Max(1f, Vector2.Distance(p0, p1));
            var c0 = p0 + t0 * (len * f0);
            var c1 = p1 - t1 * (len * f1);
            for (var s = includeStart ? 0 : 1; s <= steps; s++)
            {
                var t = (float)s / steps; var inv = 1f - t;
                dst.Add(inv * inv * inv * p0 + 3f * inv * inv * t * c0 + 3f * inv * t * t * c1 + t * t * t * p1);
            }
        }
    }
}
