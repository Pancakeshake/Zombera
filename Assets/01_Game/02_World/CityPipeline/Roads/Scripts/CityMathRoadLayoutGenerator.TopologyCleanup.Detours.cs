using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Upstream iter41 macro topology passes (mirroring RoadNetworkConditioner.DetourPrune.cs):
    // 1. Prunes single-edge acute hairpin detour loops enclosing empty grass triangles (#1)
    // 2. Collapses twin diagonal Y-connectors pinching narrow islands onto a corridor (#3)
    // 3. Smooths tight back-to-back reverse S-hooks (including across deg-2 seams) into one bend (#4).
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float TopoMinHairpinDetourM = 85f;
        private const float TopoMaxHairpinDetourM = 280f;
        private const float TopoMinHairpinApexOffM = 32f;
        private const float TopoMaxTwinDiagLegM = 72f;
        private const float TopoMaxTwinCorridorM = 95f;
        private const float TopoMaxTwinClearAltM = 21f;
        private const float TopoMinSHookTurnRad = 1.22f;

        // --- 1. Single-edge acute hairpin detour loop pruning (#1) ---
        private static List<RoadPolyline> TopoPruneAcuteHairpinDetours(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 4) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i])) continue;
                var nA = sNode[i];
                var nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var pts = roads[i].pointsXZ;
                var len = TopoPolyLength(pts);
                var chord = Vector2.Distance(pts[0], pts[pts.Count - 1]);
                if (len < TopoMinHairpinDetourM || len > TopoMaxHairpinDetourM || chord < 20f || len < chord * 1.65f)
                    continue;
                if (!TopoFindInteriorHairpinApex(pts, out var apex, out var apexOff) || apexOff < TopoMinHairpinApexOffM)
                    continue;
                if (TopoHasBlockNearPoint(apex, 24f, blocks, blockGrid)) continue;
                if (!TopoHasAltPath(inc, removed, i, nA, nB, 3, len * 1.05f)) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true;
                deg[nA]--;
                deg[nB]--;
                any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoFindInteriorHairpinApex(List<Vector2> pts, out Vector2 apex, out float apexOff)
        {
            apex = default;
            apexOff = 0f;
            var res = TopoResampleUniform(pts, 6f);
            if (res.Count < 10) return false;
            var minDot = 1f;
            var bestK = -1;
            var first = Mathf.Max(4, res.Count / 6);
            var last = Mathf.Min(res.Count - 5, res.Count - 1 - res.Count / 6);
            for (var k = first; k <= last; k++)
            {
                var vIn = res[k - 1] - res[k - 4];
                var vOut = res[k + 4] - res[k + 1];
                if (vIn.sqrMagnitude < 16f || vOut.sqrMagnitude < 16f) continue;
                var dot = Vector2.Dot(vIn.normalized, vOut.normalized);
                if (dot < minDot) { minDot = dot; bestK = k; }
            }
            if (bestK < 0 || minDot > -0.35f) return false;
            apex = res[bestK];
            apexOff = PointSegmentDistance(apex, pts[0], pts[pts.Count - 1]);
            return true;
        }

        // --- 2. Twin diagonal Y-connector triangle collapse onto a through corridor (#3) ---
        private static List<RoadPolyline> TopoPruneTwinDiagonalYConnectors(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 5) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var any = false;

            for (var n = 0; n < nodes.Count; n++)
            {
                if (deg[n] != 3 || inc[n] == null || inc[n].Count != 3) continue;
                if (TopoTryCollapseTwinAtApex(roads, nodes, inc, deg, removed, blocks, blockGrid, n))
                    any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoTryCollapseTwinAtApex(
            List<RoadPolyline> roads, List<Vector2> nodes, List<TopoAdjEdge>[] inc, int[] deg, bool[] removed,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid, int apex)
        {
            var edges = inc[apex];
            var pApex = nodes[apex];
            for (var a = 0; a < edges.Count; a++)
            for (var b = a + 1; b < edges.Count; b++)
            {
                var e1 = edges[a];
                var e2 = edges[b];
                if (removed[e1.RoadIdx] || removed[e2.RoadIdx]) continue;
                if (TopoIsProtectedRoad(roads[e1.RoadIdx]) || TopoIsProtectedRoad(roads[e2.RoadIdx])) continue;
                if (e1.Length > TopoMaxTwinDiagLegM || e2.Length > TopoMaxTwinDiagLegM) continue;
                var nA = e1.OtherNode;
                var nB = e2.OtherNode;
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                if (!TopoFindShortCorridor(roads, nodes, inc, removed, e1.RoadIdx, e2.RoadIdx, nA, nB, out var corrW))
                    continue;
                var legW = Mathf.Max(roads[e1.RoadIdx].widthMeters, roads[e2.RoadIdx].widthMeters);
                if (corrW < legW - 0.25f) continue;
                var clearAlt = PointSegmentDistance(pApex, nodes[nA], nodes[nB]) - 0.5f * corrW - 0.5f * legW;
                if (clearAlt >= TopoMaxTwinClearAltM || TopoHasBlockInTriangle(nodes[nA], nodes[nB], pApex, blocks, blockGrid))
                    continue;
                var drop = TopoPickMoreAcuteTwinLeg(roads, nodes, removed, blocks, blockGrid, apex, e1, e2);
                if (drop < 0) continue;
                removed[drop] = true;
                deg[apex]--;
                deg[drop == e1.RoadIdx ? nA : nB]--;
                return true;
            }
            return false;
        }

        private static bool TopoFindShortCorridor(
            List<RoadPolyline> roads, List<Vector2> nodes, List<TopoAdjEdge>[] inc, bool[] removed,
            int skip1, int skip2, int nA, int nB, out float minW)
        {
            minW = 0f;
            var eA = inc[nA];
            if (eA == null) return false;
            var maxLen = Mathf.Min(TopoMaxTwinCorridorM, Vector2.Distance(nodes[nA], nodes[nB]) * 1.15f + 5f);
            for (var i = 0; i < eA.Count; i++)
            {
                var s1 = eA[i];
                if (s1.RoadIdx == skip1 || s1.RoadIdx == skip2 || removed[s1.RoadIdx] || s1.Length > maxLen) continue;
                if (s1.OtherNode == nB) { minW = roads[s1.RoadIdx].widthMeters; return true; }
                if (TopoMatchesSecondCorridorHop(roads, inc[s1.OtherNode], removed, skip1, skip2, s1, nB, maxLen, out minW))
                    return true;
            }
            return false;
        }

        private static bool TopoMatchesSecondCorridorHop(
            List<RoadPolyline> roads, List<TopoAdjEdge> eM, bool[] removed,
            int skip1, int skip2, TopoAdjEdge s1, int nB, float maxLen, out float minW)
        {
            minW = 0f;
            if (eM == null) return false;
            for (var j = 0; j < eM.Count; j++)
            {
                var s2 = eM[j];
                if (s2.RoadIdx == skip1 || s2.RoadIdx == skip2 || s2.RoadIdx == s1.RoadIdx || removed[s2.RoadIdx]) continue;
                if (s2.OtherNode != nB || s1.Length + s2.Length > maxLen) continue;
                minW = Mathf.Min(roads[s1.RoadIdx].widthMeters, roads[s2.RoadIdx].widthMeters);
                return true;
            }
            return false;
        }

        private static int TopoPickMoreAcuteTwinLeg(
            List<RoadPolyline> roads, List<Vector2> nodes, bool[] removed,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid, int apex, TopoAdjEdge e1, TopoAdjEdge e2)
        {
            var free1 = !TopoHasUniquelyServedBlock(roads, removed, e1.RoadIdx, blocks, blockGrid);
            var free2 = !TopoHasUniquelyServedBlock(roads, removed, e2.RoadIdx, blocks, blockGrid);
            if (!free1 && !free2) return -1;
            if (free1 && !free2) return e1.RoadIdx;
            if (free2 && !free1) return e2.RoadIdx;

            var pA = nodes[e1.OtherNode];
            var pB = nodes[e2.OtherNode];
            var pX = nodes[apex];
            var corrDir = (pB - pA).normalized;
            var align1 = Mathf.Abs(Vector2.Dot((pA - pX).normalized, corrDir));
            var align2 = Mathf.Abs(Vector2.Dot((pB - pX).normalized, corrDir));
            if (Mathf.Abs(align1 - align2) > 0.06f) return align1 > align2 ? e1.RoadIdx : e2.RoadIdx;
            return e1.Length >= e2.Length ? e1.RoadIdx : e2.RoadIdx;
        }

        private static bool TopoHasBlockInTriangle(
            Vector2 a, Vector2 b, Vector2 c, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid)
        {
            if (blocks.Count == 0) return false;
            var minX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
            var maxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
            var minZ = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
            var maxZ = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
            var gx0 = Mathf.FloorToInt(minX / TopoBlockCellMeters);
            var gx1 = Mathf.FloorToInt(maxX / TopoBlockCellMeters);
            var gz0 = Mathf.FloorToInt(minZ / TopoBlockCellMeters);
            var gz1 = Mathf.FloorToInt(maxZ / TopoBlockCellMeters);
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
                if (TopoCellHasBlockInTri(gx, gz, a, b, c, blocks, grid)) return true;
            return false;
        }

        private static bool TopoCellHasBlockInTri(
            int gx, int gz, Vector2 a, Vector2 b, Vector2 c,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid)
        {
            if (!grid.TryGetValue(((long)gx << 32) ^ (uint)gz, out var bucket)) return false;
            for (var k = 0; k < bucket.Count; k++)
                if (TopoPointInTri(blocks[bucket[k]].Bounds.center, a, b, c)) return true;
            return false;
        }

        private static bool TopoPointInTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            var s1 = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
            var s2 = (c.x - b.x) * (p.y - b.y) - (c.y - b.y) * (p.x - b.x);
            var s3 = (a.x - c.x) * (p.y - c.y) - (a.y - c.y) * (p.x - c.x);
            return (s1 >= 0f && s2 >= 0f && s3 >= 0f) || (s1 <= 0f && s2 <= 0f && s3 <= 0f);
        }

        // --- 3. Tight back-to-back reverse S-hook smoothing (#4) ---
        private static List<RoadPolyline> TopoSmoothReverseSHooks(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 2) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var anyRemoved = false;

            for (var n = 0; n < nodes.Count; n++)
            {
                if (deg[n] != 2 || inc[n] == null || inc[n].Count != 2) continue;
                var e0 = inc[n][0];
                var e1 = inc[n][1];
                if (e0.RoadIdx == e1.RoadIdx || removed[e0.RoadIdx] || removed[e1.RoadIdx]) continue;
                var r0 = roads[e0.RoadIdx];
                var r1 = roads[e1.RoadIdx];
                if (TopoIsProtectedRoad(r0) || TopoIsProtectedRoad(r1)) continue;
                if (Mathf.Abs(r0.widthMeters - r1.widthMeters) > 3.5f) continue;

                var combined = TopoJoinDeg2Pair(r0.pointsXZ, sNode[e0.RoadIdx] == n, r1.pointsXZ, sNode[e1.RoadIdx] == n);
                var hw = Mathf.Max(2.4f, Mathf.Max(r0.widthMeters, r1.widthMeters) * 0.5f);
                if (!TopoTrySmoothSHookPoints(combined, hw, blocks, blockGrid, out var smoothed)) continue;
                r0.pointsXZ = smoothed;
                r0.widthMeters = Mathf.Max(r0.widthMeters, r1.widthMeters);
                if (r0.profileY != null && r0.profileY.Count > 0) r0.profileY.Clear();
                removed[e1.RoadIdx] = true;
                anyRemoved = true;
            }

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i])) continue;
                var hw = Mathf.Max(2.4f, roads[i].widthMeters * 0.5f);
                if (!TopoTrySmoothSHookPoints(roads[i].pointsXZ, hw, blocks, blockGrid, out var smoothed)) continue;
                roads[i].pointsXZ = smoothed;
                if (roads[i].profileY != null && roads[i].profileY.Count > 0) roads[i].profileY.Clear();
            }
            return anyRemoved ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static List<Vector2> TopoJoinDeg2Pair(List<Vector2> a, bool aStartsAtNode, List<Vector2> b, bool bStartsAtNode)
        {
            var res = new List<Vector2>(a.Count + b.Count);
            if (aStartsAtNode) for (var i = a.Count - 1; i >= 0; i--) res.Add(a[i]);
            else res.AddRange(a);
            if (bStartsAtNode) for (var i = 1; i < b.Count; i++) res.Add(b[i]);
            else for (var i = b.Count - 2; i >= 0; i--) res.Add(b[i]);
            return res;
        }

        private static bool TopoTrySmoothSHookPoints(
            List<Vector2> pts, float hw, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid,
            out List<Vector2> result)
        {
            result = pts;
            var res = TopoResampleUniform(pts, 6f);
            if (res.Count < 11) return false;
            if (!TopoFindOppositeTurnPair(res, out var kA, out var kB)) return false;

            var k0 = kA <= 6 ? 0 : kA - 4;
            var k1 = res.Count - 1 - kB <= 6 ? res.Count - 1 : kB + 5;
            if (k1 - k0 < 5) return false;

            var oldSub = res.GetRange(k0, k1 - k0 + 1);
            var arc = TopoBuildSmoothSHookArc(res, k0, k1);
            if (TopoPolyLength(arc) > TopoPolyLength(oldSub) * 0.82f) return false;
            if (blocks.Count > 0 && TopoHasBlockAlongPolyline(arc, hw + 2.2f, blocks, blockGrid)) return false;

            var merged = new List<Vector2>(k0 + arc.Count + (res.Count - k1));
            for (var i = 0; i < k0; i++) merged.Add(res[i]);
            merged.AddRange(arc);
            for (var i = k1 + 1; i < res.Count; i++) merged.Add(res[i]);
            result = merged;
            return true;
        }

        private static bool TopoFindOppositeTurnPair(List<Vector2> res, out int bestA, out int bestB)
        {
            bestA = -1;
            bestB = -1;
            var n = res.Count;
            var turns = new float[n];
            for (var k = 4; k < n - 4; k++)
            {
                var vIn = res[k - 1] - res[k - 4];
                var vOut = res[k + 4] - res[k + 1];
                if (vIn.sqrMagnitude < 16f || vOut.sqrMagnitude < 16f) continue;
                turns[k] = Mathf.Atan2(vIn.x * vOut.y - vIn.y * vOut.x, Vector2.Dot(vIn, vOut));
            }
            var bestScore = 0f;
            for (var a = 4; a < n - 7; a++)
            {
                if (Mathf.Abs(turns[a]) < TopoMinSHookTurnRad) continue;
                for (var b = a + 3; b <= Mathf.Min(n - 5, a + 14); b++)
                {
                    if (Mathf.Abs(turns[b]) < TopoMinSHookTurnRad || turns[a] * turns[b] >= 0f) continue;
                    var sc = Mathf.Abs(turns[a]) + Mathf.Abs(turns[b]);
                    if (sc > bestScore) { bestScore = sc; bestA = a; bestB = b; }
                }
            }
            return bestA >= 0;
        }

        private static List<Vector2> TopoBuildSmoothSHookArc(List<Vector2> res, int k0, int k1)
        {
            var p0 = res[k0];
            var p1 = res[k1];
            var chord = p1 - p0;
            var cLen = Mathf.Max(1f, chord.magnitude);
            var cDir = chord / cLen;
            var e0 = k0 > 0 ? (res[k0] - res[k0 - 1]).normalized : (res[1] - res[0]).normalized;
            var e1 = k1 + 1 < res.Count ? (res[k1 + 1] - res[k1]).normalized : (res[k1] - res[k1 - 1]).normalized;
            var t0 = Vector2.Lerp(e0, cDir, k0 == 0 ? 0.65f : 0.45f).normalized;
            var t1 = Vector2.Lerp(e1, cDir, k1 == res.Count - 1 ? 0.65f : 0.40f).normalized;
            var c0 = p0 + t0 * (cLen * 0.34f);
            var c1 = p1 - t1 * (cLen * 0.34f);
            var steps = Mathf.Clamp(Mathf.CeilToInt(cLen / 5.5f), 6, 18);
            var arc = new List<Vector2>(steps + 1);
            for (var s = 0; s <= steps; s++)
            {
                var t = (float)s / steps;
                var omt = 1f - t;
                arc.Add(omt * omt * omt * p0 + 3f * omt * omt * t * c0 + 3f * omt * t * t * c1 + t * t * t * p1);
            }
            return arc;
        }

        private static List<Vector2> TopoResampleUniform(List<Vector2> pts, float stepM)
        {
            var total = TopoPolyLength(pts);
            var count = Mathf.Max(2, Mathf.CeilToInt(total / stepM));
            var outPts = new List<Vector2>(count + 1);
            for (var s = 0; s <= count; s++) outPts.Add(TopoSampleAtFrac(pts, (float)s / count));
            return outPts;
        }
    }
}
