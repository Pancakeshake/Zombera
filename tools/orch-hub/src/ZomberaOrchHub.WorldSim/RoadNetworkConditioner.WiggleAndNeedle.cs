// RoadNetworkConditioner.WiggleAndNeedle.cs — Macro topology passes for iter42:
// 1. Prunes short acute-tip needle-triangle chords enclosing unbuildable pointed strips (#2)
// 2. Simplifies unfronted multi-reversal wiggly connectors across open grass into one clean curve (#3).

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MaxNeedleChordLenM = 74.0f;
        private const float MinNeedleTipDot = 0.74f; // <= 42 deg sharp needle tip
        private const float MaxNeedlePerpClearM = 32.5f;
        private const float MinWiggleLenM = 65.0f;
        private const float MaxWiggleLenM = 280.0f;
        private const float MinWiggleTurnRad = 0.28f; // ~16 deg per bend

        // --- 1. Acute-tip needle triangle chord pruning (#2) ---
        private static List<RoadPolyline> PruneAcuteNeedleTriangleChords(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 5 || buildings == null || buildings.Count == 0) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || roads[i].roadClass != RoadClass.Local) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var len = TotalLength(roads[i].pointsXZ);
                if (len < 22f || len > MaxNeedleChordLenM) continue;
                if (!FormsAcuteNeedleWithShortAlt(roads, clusters, inc, removed, i, nA, nB, len)) continue;
                if (HasUniquelyServedBldgOnDetour(roads, removed, i, bGrid, 22.0f)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? FilterRemoved(roads, removed) : roads;
        }

        private static bool FormsAcuteNeedleWithShortAlt(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            List<AdjEdge>[] inc, bool[] removed, int selfIdx, int nA, int nB, float selfLen)
        {
            var selfRd = roads[selfIdx];
            var pA = clusters[nA].Pos; var pB = clusters[nB].Pos;
            var dirAB = (pB - pA).normalized;
            var sharpAtA = HasAcutePartnerEdge(roads, inc[nA], removed, selfIdx, selfRd.widthMeters, dirAB);
            var sharpAtB = HasAcutePartnerEdge(roads, inc[nB], removed, selfIdx, selfRd.widthMeters, -dirAB);
            if (!sharpAtA && !sharpAtB) return false;

            if (!TryFindShortestAltNodes(inc, removed, selfIdx, nA, nB, maxHops: 3, maxDist: selfLen * 1.72f, out var pathNodes))
                return false;
            var maxClear = 0f;
            for (var k = 1; k < pathNodes.Count - 1; k++)
            {
                var d = DistPointToSeg2D(clusters[pathNodes[k]].Pos, pA, pB) - 0.5f * selfRd.widthMeters - 3.5f;
                if (d > maxClear) maxClear = d;
            }
            return maxClear <= MaxNeedlePerpClearM;
        }

        private static bool HasAcutePartnerEdge(
            List<RoadPolyline> roads, List<AdjEdge> edges, bool[] removed, int selfIdx, float selfW, Vector2 selfOutDir)
        {
            if (edges == null) return false;
            for (var i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.RoadIdx == selfIdx || removed[e.RoadIdx]) continue;
                if (roads[e.RoadIdx].widthMeters < selfW - 0.25f) continue;
                if (Vector2.Dot(selfOutDir, e.OutDir) >= MinNeedleTipDot) return true;
            }
            return false;
        }

        private static bool TryFindShortestAltNodes(
            List<AdjEdge>[] inc, bool[] removed, int skipIdx, int start, int target,
            int maxHops, float maxDist, out List<int> pathNodes)
        {
            pathNodes = null;
            var queue = new Queue<(int Node, int Hops, float Dist, List<int> Path)>(16);
            var best = new Dictionary<int, float>(16) { [start] = 0f };
            queue.Enqueue((start, 0, 0f, new List<int> { start }));
            var bestTargetDist = maxDist + 1f;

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
                    if (nd > maxDist || nd >= bestTargetDist) continue;
                    if (e.OtherNode == target)
                    {
                        bestTargetDist = nd;
                        pathNodes = new List<int>(cur.Path) { target };
                        continue;
                    }
                    if (!best.TryGetValue(e.OtherNode, out var prev) || nd < prev)
                    {
                        best[e.OtherNode] = nd;
                        queue.Enqueue((e.OtherNode, cur.Hops + 1, nd, new List<int>(cur.Path) { e.OtherNode }));
                    }
                }
            }
            return pathNodes != null;
        }

        // --- 2. Unfronted multi-reversal wiggly open-grass connector straightening (#3) ---
        private static void StraightenWigglyOpenConnectors(
            List<RoadPolyline> roads, WorldTerrainSampler terrain, List<WorldSimBuildingMeta> buildings)
        {
            if (roads == null || roads.Count == 0) return;
            var bGrid = BuildBuildingGrid(buildings);
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (rd.roadClass != RoadClass.Local || rd.pointsXZ == null || rd.pointsXZ.Count < 4) continue;
                var pts = rd.pointsXZ;
                var len = TotalLength(pts);
                var chord = Vector2.Distance(pts[0], pts[^1]);
                if (len < MinWiggleLenM || len > MaxWiggleLenM || chord < 45f || len < chord * 1.065f) continue;
                var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
                if (bGrid.Count > 0 && HasBuildingBoxNearPolyline(pts, hw, bGrid, 14.0f)) continue;
                if (!HasMultipleInflectionWiggles(pts)) continue;

                var straight = BuildCleanStraightConnector(pts[0], pts[^1], chord);
                if (bGrid.Count > 0 && HasBuildingBoxNearPolyline(straight, hw, bGrid, 4.0f)) continue;
                if (terrain != null && !HasCleanConnectorTerrain(straight, terrain)) continue;
                if (CrossesAnyOtherRoad(straight, roads, i)) continue;

                rd.pointsXZ = straight;
                rd.profileY = new List<float>(straight.Count);
            }
        }

        private static bool HasMultipleInflectionWiggles(List<Vector2> pts)
        {
            var res = ResampleUniform(pts, 8.0f);
            if (res.Count < 8) return false;
            var reversals = 0;
            var lastSign = 0;
            var totalAbsTurn = 0f;
            var maxDev = 0f;
            for (var k = 2; k < res.Count - 2; k++)
            {
                var dev = DistPointToSeg2D(res[k], pts[0], pts[^1]);
                if (dev > maxDev) maxDev = dev;
                var vIn = res[k] - res[k - 2]; var vOut = res[k + 2] - res[k];
                if (vIn.sqrMagnitude < 16f || vOut.sqrMagnitude < 16f) continue;
                var ang = MathF.Atan2(vIn.x * vOut.y - vIn.y * vOut.x, Vector2.Dot(vIn, vOut));
                totalAbsTurn += MathF.Abs(ang);
                if (MathF.Abs(ang) < MinWiggleTurnRad) continue;
                var sign = ang > 0f ? 1 : -1;
                if (lastSign != 0 && sign != lastSign) reversals++;
                lastSign = sign;
            }
            return reversals >= 2 && totalAbsTurn >= 2.2f && maxDev >= 8.0f;
        }

        private static List<Vector2> BuildCleanStraightConnector(Vector2 p0, Vector2 p1, float chord)
        {
            var steps = Math.Clamp((int)MathF.Ceiling(chord / 7.5f), 6, 24);
            var outPts = new List<Vector2>(steps + 1);
            for (var s = 0; s <= steps; s++)
                outPts.Add(Vector2.Lerp(p0, p1, (float)s / steps));
            return outPts;
        }

        private static bool HasCleanConnectorTerrain(List<Vector2> pts, WorldTerrainSampler terrain)
        {
            var y0 = terrain.Sample(pts[0].x, pts[0].y);
            var y1 = terrain.Sample(pts[^1].x, pts[^1].y);
            var prevY = y0;
            for (var i = 1; i < pts.Count; i++)
            {
                var y = terrain.Sample(pts[i].x, pts[i].y);
                var step = MathF.Max(0.5f, Vector2.Distance(pts[i - 1], pts[i]));
                if (MathF.Abs(y - prevY) / step > 0.16f) return false;
                var t = (float)i / (pts.Count - 1);
                if (MathF.Abs(y - (y0 + (y1 - y0) * t)) > 4.5f) return false;
                prevY = y;
            }
            return true;
        }

        private static bool CrossesAnyOtherRoad(List<Vector2> cand, List<RoadPolyline> roads, int selfIdx)
        {
            var a = cand[0]; var b = cand[^1];
            var minX = MathF.Min(a.x, b.x) - 6f; var maxX = MathF.Max(a.x, b.x) + 6f;
            var minZ = MathF.Min(a.y, b.y) - 6f; var maxZ = MathF.Max(a.y, b.y) + 6f;
            for (var i = 0; i < roads.Count; i++)
            {
                if (i == selfIdx) continue;
                var oPts = roads[i].pointsXZ;
                if (oPts == null || oPts.Count < 2) continue;
                for (var s = 1; s < oPts.Count; s++)
                {
                    var c = oPts[s - 1]; var d = oPts[s];
                    if (MathF.Max(c.x, d.x) < minX || MathF.Min(c.x, d.x) > maxX ||
                        MathF.Max(c.y, d.y) < minZ || MathF.Min(c.y, d.y) > maxZ) continue;
                    if (SegIntersectsInterior(a, b, c, d)) return true;
                }
            }
            return false;
        }

        private static bool SegIntersectsInterior(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            var r = b - a; var s = d - c;
            var denom = r.x * s.y - r.y * s.x;
            if (MathF.Abs(denom) < 1e-4f) return false;
            var qp = c - a;
            var t = (qp.x * s.y - qp.y * s.x) / denom;
            var u = (qp.x * r.y - qp.y * r.x) / denom;
            return t > 0.06f && t < 0.94f && u > 0.02f && u < 0.98f;
        }
    }
}
