using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Upstream iter42 macro topology passes (mirroring RoadNetworkConditioner.WiggleAndNeedle.cs):
    // 1. Prunes short acute-tip needle-triangle chords enclosing pointed unbuildable strips (#2)
    // 2. Simplifies unfronted multi-reversal wiggly open-grass connectors into one clean curve (#3).
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float TopoMaxNeedleChordM = 74f;
        private const float TopoMinNeedleTipDot = 0.74f;
        private const float TopoMaxNeedleClearM = 32.5f;
        private const float TopoMinWiggleLenM = 65f;
        private const float TopoMaxWiggleLenM = 280f;
        private const float TopoMinWiggleTurnRad = 0.28f;

        // --- 1. Acute-tip needle triangle chord pruning (#2) ---
        private static List<RoadPolyline> TopoPruneAcuteNeedleChords(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 5) return roads;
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
                var len = TopoPolyLength(roads[i].pointsXZ);
                if (len < 22f || len > TopoMaxNeedleChordM) continue;
                if (!TopoFormsAcuteNeedle(roads, nodes, inc, removed, i, nA, nB, len)) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true;
                deg[nA]--;
                deg[nB]--;
                any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoFormsAcuteNeedle(
            List<RoadPolyline> roads, List<Vector2> nodes, List<TopoAdjEdge>[] inc, bool[] removed,
            int selfIdx, int nA, int nB, float selfLen)
        {
            var selfRd = roads[selfIdx];
            var pA = nodes[nA];
            var pB = nodes[nB];
            var dirAB = (pB - pA).normalized;
            var sharpA = TopoHasAcutePartner(roads, inc[nA], removed, selfIdx, selfRd.widthMeters, dirAB);
            var sharpB = TopoHasAcutePartner(roads, inc[nB], removed, selfIdx, selfRd.widthMeters, -dirAB);
            if (!sharpA && !sharpB) return false;
            if (!TopoFindShortestAltNodes(inc, removed, selfIdx, nA, nB, 3, selfLen * 1.72f, out var path))
                return false;

            var maxClear = 0f;
            for (var k = 1; k < path.Count - 1; k++)
            {
                var d = PointSegmentDistance(nodes[path[k]], pA, pB) - 0.5f * selfRd.widthMeters - 3.5f;
                if (d > maxClear) maxClear = d;
            }
            return maxClear <= TopoMaxNeedleClearM;
        }

        private static bool TopoHasAcutePartner(
            List<RoadPolyline> roads, List<TopoAdjEdge> edges, bool[] removed, int selfIdx, float selfW, Vector2 outDir)
        {
            if (edges == null) return false;
            for (var i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.RoadIdx == selfIdx || removed[e.RoadIdx]) continue;
                if (roads[e.RoadIdx].widthMeters < selfW - 0.25f) continue;
                if (Vector2.Dot(outDir, e.OutDir) >= TopoMinNeedleTipDot) return true;
            }
            return false;
        }

        private static bool TopoFindShortestAltNodes(
            List<TopoAdjEdge>[] inc, bool[] removed, int skipIdx, int start, int target,
            int maxHops, float maxDist, out List<int> path)
        {
            path = null;
            var queue = new Queue<(int Node, int Hops, float Dist, List<int> Nodes)>(16);
            var best = new Dictionary<int, float>(16) { [start] = 0f };
            queue.Enqueue((start, 0, 0f, new List<int> { start }));
            var bestTarget = maxDist + 1f;

            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (cur.Hops >= maxHops || inc[cur.Node] == null) continue;
                var edges = inc[cur.Node];
                for (var i = 0; i < edges.Count; i++)
                {
                    var e = edges[i];
                    if (e.RoadIdx == skipIdx || removed[e.RoadIdx]) continue;
                    var nd = cur.Dist + e.Length;
                    if (nd > maxDist || nd >= bestTarget) continue;
                    if (e.OtherNode == target)
                    {
                        bestTarget = nd;
                        path = new List<int>(cur.Nodes) { target };
                        continue;
                    }
                    if (!best.TryGetValue(e.OtherNode, out var prev) || nd < prev)
                    {
                        best[e.OtherNode] = nd;
                        queue.Enqueue((e.OtherNode, cur.Hops + 1, nd, new List<int>(cur.Nodes) { e.OtherNode }));
                    }
                }
            }
            return path != null;
        }

        // --- 2. Unfronted multi-reversal wiggly open-grass connector straightening (#3) ---
        private static void TopoStraightenWigglyConnectors(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads == null || roads.Count == 0) return;
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (TopoIsProtectedRoad(rd) || rd.pointsXZ.Count < 4) continue;
                var pts = rd.pointsXZ;
                var len = TopoPolyLength(pts);
                var chord = Vector2.Distance(pts[0], pts[pts.Count - 1]);
                if (len < TopoMinWiggleLenM || len > TopoMaxWiggleLenM || chord < 45f || len < chord * 1.065f)
                    continue;
                var hw = Mathf.Max(2.4f, rd.widthMeters * 0.5f);
                if (blocks.Count > 0 && TopoHasBlockAlongPolyline(pts, hw + 14f, blocks, blockGrid)) continue;
                if (!TopoHasMultipleWiggles(pts)) continue;

                var straight = TopoBuildStraightConnector(pts[0], pts[pts.Count - 1], chord);
                if (blocks.Count > 0 && TopoHasBlockAlongPolyline(straight, hw + 4f, blocks, blockGrid)) continue;
                if (TopoCrossesOtherRoad(straight, roads, i)) continue;

                rd.pointsXZ = straight;
                if (rd.profileY != null && rd.profileY.Count > 0) rd.profileY.Clear();
            }
        }

        private static bool TopoHasMultipleWiggles(List<Vector2> pts)
        {
            var res = TopoResampleUniform(pts, 8f);
            if (res.Count < 8) return false;
            var reversals = 0;
            var lastSign = 0;
            var totalAbs = 0f;
            var maxDev = 0f;
            var p0 = pts[0];
            var p1 = pts[pts.Count - 1];
            for (var k = 2; k < res.Count - 2; k++)
            {
                var dev = PointSegmentDistance(res[k], p0, p1);
                if (dev > maxDev) maxDev = dev;
                var vIn = res[k] - res[k - 2];
                var vOut = res[k + 2] - res[k];
                if (vIn.sqrMagnitude < 16f || vOut.sqrMagnitude < 16f) continue;
                var ang = Mathf.Atan2(vIn.x * vOut.y - vIn.y * vOut.x, Vector2.Dot(vIn, vOut));
                totalAbs += Mathf.Abs(ang);
                if (Mathf.Abs(ang) < TopoMinWiggleTurnRad) continue;
                var sign = ang > 0f ? 1 : -1;
                if (lastSign != 0 && sign != lastSign) reversals++;
                lastSign = sign;
            }
            return reversals >= 2 && totalAbs >= 2.2f && maxDev >= 8f;
        }

        private static List<Vector2> TopoBuildStraightConnector(Vector2 p0, Vector2 p1, float chord)
        {
            var steps = Mathf.Clamp(Mathf.CeilToInt(chord / 7.5f), 6, 24);
            var outPts = new List<Vector2>(steps + 1);
            for (var s = 0; s <= steps; s++) outPts.Add(Vector2.Lerp(p0, p1, (float)s / steps));
            return outPts;
        }

        private static bool TopoCrossesOtherRoad(List<Vector2> cand, List<RoadPolyline> roads, int selfIdx)
        {
            var a = cand[0];
            var b = cand[cand.Count - 1];
            var minX = Mathf.Min(a.x, b.x) - 6f;
            var maxX = Mathf.Max(a.x, b.x) + 6f;
            var minZ = Mathf.Min(a.y, b.y) - 6f;
            var maxZ = Mathf.Max(a.y, b.y) + 6f;
            for (var i = 0; i < roads.Count; i++)
            {
                if (i == selfIdx) continue;
                var oPts = roads[i].pointsXZ;
                if (oPts == null || oPts.Count < 2) continue;
                for (var s = 1; s < oPts.Count; s++)
                {
                    var c = oPts[s - 1];
                    var d = oPts[s];
                    if (Mathf.Max(c.x, d.x) < minX || Mathf.Min(c.x, d.x) > maxX ||
                        Mathf.Max(c.y, d.y) < minZ || Mathf.Min(c.y, d.y) > maxZ) continue;
                    if (TopoSegIntersectsInterior(a, b, c, d)) return true;
                }
            }
            return false;
        }

        private static bool TopoSegIntersectsInterior(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var r = b - a;
            var s = d - c;
            var denom = r.x * s.y - r.y * s.x;
            if (Mathf.Abs(denom) < 1e-4f) return false;
            var qp = c - a;
            var t = (qp.x * s.y - qp.y * s.x) / denom;
            var u = (qp.x * r.y - qp.y * r.x) / denom;
            return t > 0.06f && t < 0.94f && u > 0.02f && u < 0.98f;
        }
    }
}
