using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Upstream iter44 #2 macro topology pass (mirroring RoadNetworkConditioner.ForkConsolidation):
    // consolidates micro-spaced 2-hub (4-arm) and 3-hub (5-arm) coastal/urban fork clusters
    // separated by short <= 25m wedge stubs into one clean main junction plus a relocated T-junction.
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float TopoMaxMicroClusterEdgeM = 25f;
        private const float TopoMaxMicroClusterDiamM = 28f;

        private readonly struct TopoClusterArm
        {
            public readonly int RoadIdx;
            public readonly bool AtEnd;
            public readonly Vector2 OutDir;
            public TopoClusterArm(int r, bool end, Vector2 dir) { RoadIdx = r; AtEnd = end; OutDir = dir; }
        }

        private static List<RoadPolyline> TopoConsolidateMicroForkClusters(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 5) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var visited = new bool[nodes.Count];
            var removed = new bool[roads.Count];
            var extraSplits = new List<RoadPolyline>();
            var any = false;

            for (var n = 0; n < nodes.Count; n++)
            {
                if (visited[n] || deg[n] < 3) continue;
                var comp = TopoCollectMicroHubCluster(n, inc, deg, visited, out var internalEdges);
                if (comp.Count < 2 || comp.Count > 3 || internalEdges.Count < 1) continue;
                if (TopoTryConsolidateCluster(roads, nodes, inc, comp, internalEdges, blocks, blockGrid, removed, extraSplits))
                    any = true;
            }
            if (!any) return roads;
            var kept = TopoFilterRemoved(roads, removed);
            if (extraSplits.Count > 0) kept.AddRange(extraSplits);
            return kept;
        }

        private static List<int> TopoCollectMicroHubCluster(
            int start, List<TopoAdjEdge>[] inc, int[] deg, bool[] visited, out HashSet<int> internalEdges)
        {
            var comp = new List<int>(4) { start };
            internalEdges = new HashSet<int>();
            visited[start] = true;
            var q = new Queue<int>();
            q.Enqueue(start);
            while (q.Count > 0)
            {
                var u = q.Dequeue();
                var es = inc[u];
                if (es == null) continue;
                for (var k = 0; k < es.Count; k++)
                {
                    var e = es[k];
                    if (e.Length > TopoMaxMicroClusterEdgeM || deg[e.OtherNode] < 3) continue;
                    if (!visited[e.OtherNode] && comp.Count < 5)
                    { visited[e.OtherNode] = true; comp.Add(e.OtherNode); q.Enqueue(e.OtherNode); }
                }
            }
            var compSet = new HashSet<int>(comp);
            for (var i = 0; i < comp.Count; i++)
            {
                var es = inc[comp[i]];
                if (es == null) continue;
                for (var k = 0; k < es.Count; k++)
                    if (compSet.Contains(es[k].OtherNode)) internalEdges.Add(es[k].RoadIdx);
            }
            return comp;
        }

        private static bool TopoTryConsolidateCluster(
            List<RoadPolyline> roads, List<Vector2> nodes, List<TopoAdjEdge>[] inc, List<int> comp,
            HashSet<int> internalEdges, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid,
            bool[] removed, List<RoadPolyline> extraSplits)
        {
            if (!TopoComputeClusterMetrics(nodes, comp, blocks, blockGrid, out var ctr)) return false;
            var arms = TopoGatherExternalClusterArms(roads, nodes, inc, comp, internalEdges, removed);
            if (arms == null) return false;

            int[] mainIdx; int obliqueIdx; int forcedHost = -1;
            if (arms.Count == 5 && comp.Count == 3)
            {
                if (!TopoPickFourWayAndOblique(roads, arms, out mainIdx, out obliqueIdx)) return false;
            }
            else if (arms.Count == 4 && comp.Count == 2)
            {
                if (!TopoPickThreeWayAndAcuteOblique(roads, arms, out mainIdx, out obliqueIdx, out forcedHost)) return false;
            }
            else return false;

            var pHub = TopoSolveClusterHub(roads, arms, mainIdx, ctr);
            if (Vector2.Distance(pHub, ctr) > 14f || TopoHasBlockNearPoint(pHub, 7.5f, blocks, blockGrid)) return false;

            var newMainPts = new List<Vector2>[mainIdx.Length];
            for (var c = 0; c < mainIdx.Length; c++)
            {
                var a = arms[mainIdx[c]];
                var built = TopoBuildSmoothHubReentry(roads[a.RoadIdx], a.AtEnd, pHub, blocks, blockGrid);
                if (built == null) return false;
                newMainPts[c] = built;
            }

            var ob = arms[obliqueIdx];
            if (!TopoPlanObliqueRelocation(roads, arms, mainIdx, newMainPts, ob, forcedHost, pHub, blocks, blockGrid,
                    out var obNewPts, out var hostIdx, out var hostSeg, out var hostHit))
                return false;

            foreach (var rIdx in internalEdges) removed[rIdx] = true;
            for (var c = 0; c < mainIdx.Length; c++)
            {
                var a = arms[mainIdx[c]];
                roads[a.RoadIdx].pointsXZ = newMainPts[c];
                if (roads[a.RoadIdx].profileY != null && roads[a.RoadIdx].profileY.Count > 0) roads[a.RoadIdx].profileY.Clear();
            }
            roads[ob.RoadIdx].pointsXZ = obNewPts;
            if (roads[ob.RoadIdx].profileY != null && roads[ob.RoadIdx].profileY.Count > 0) roads[ob.RoadIdx].profileY.Clear();
            TopoSplitRoadAtSegment(roads[hostIdx], hostSeg, hostHit, extraSplits);
            return true;
        }

        private static bool TopoComputeClusterMetrics(
            List<Vector2> nodes, List<int> comp, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid, out Vector2 ctr)
        {
            var maxDiam = 0f; ctr = Vector2.zero;
            for (var i = 0; i < comp.Count; i++)
            {
                ctr += nodes[comp[i]];
                for (var j = i + 1; j < comp.Count; j++)
                    maxDiam = Mathf.Max(maxDiam, Vector2.Distance(nodes[comp[i]], nodes[comp[j]]));
            }
            ctr /= comp.Count;
            return maxDiam <= TopoMaxMicroClusterDiamM && !TopoHasBlockNearPoint(ctr, 8f, blocks, grid);
        }

        private static List<TopoClusterArm> TopoGatherExternalClusterArms(
            List<RoadPolyline> roads, List<Vector2> nodes, List<TopoAdjEdge>[] inc,
            List<int> comp, HashSet<int> internalEdges, bool[] removed)
        {
            var compSet = new HashSet<int>(comp);
            var arms = new List<TopoClusterArm>(6);
            for (var i = 0; i < comp.Count; i++)
            {
                var es = inc[comp[i]];
                if (es == null) continue;
                for (var k = 0; k < es.Count; k++)
                {
                    var e = es[k];
                    if (internalEdges.Contains(e.RoadIdx) || compSet.Contains(e.OtherNode) || removed[e.RoadIdx]) continue;
                    var rd = roads[e.RoadIdx];
                    var len = TopoPolyLength(rd.pointsXZ);
                    if (TopoIsProtectedRoad(rd) || len < 42f) return null;
                    var jPos = nodes[comp[i]];
                    var atEnd = Vector2.Distance(rd.pointsXZ[rd.pointsXZ.Count - 1], jPos) <= Vector2.Distance(rd.pointsXZ[0], jPos);
                    var farPt = TopoSampleArmAway(rd.pointsXZ, atEnd, 26f);
                    arms.Add(new TopoClusterArm(e.RoadIdx, atEnd, (farPt - jPos).normalized));
                }
            }
            return arms;
        }

        private static bool TopoPickThreeWayAndAcuteOblique(
            List<RoadPolyline> roads, List<TopoClusterArm> arms, out int[] mainIdx, out int obliqueIdx, out int hostArmIdx)
        {
            mainIdx = System.Array.Empty<int>(); obliqueIdx = -1; hostArmIdx = -1;
            var bestDot = 0.62f;
            for (var i = 0; i < 4; i++)
            for (var j = 0; j < 4; j++)
            {
                if (i == j) continue;
                var wOb = roads[arms[i].RoadIdx].widthMeters;
                var wHost = roads[arms[j].RoadIdx].widthMeters;
                if (wOb > 6.5f || wHost < wOb + 2.0f) continue;
                var dot = Vector2.Dot(arms[i].OutDir, arms[j].OutDir);
                if (dot <= bestDot) continue;
                bestDot = dot; obliqueIdx = i; hostArmIdx = j;
            }
            if (obliqueIdx < 0) return false;
            var rem = new List<int>(3);
            for (var k = 0; k < 4; k++) if (k != obliqueIdx) rem.Add(k);
            int pA = 0, pB = 1; var minDot = 1f;
            for (var a = 0; a < 3; a++)
            for (var b = a + 1; b < 3; b++)
            {
                var d = Vector2.Dot(arms[rem[a]].OutDir, arms[rem[b]].OutDir);
                if (d < minDot) { minDot = d; pA = a; pB = b; }
            }
            if (minDot > -0.45f) return false;
            mainIdx = new[] { rem[pA], rem[pB], rem[3 - pA - pB] };
            return true;
        }

        private static bool TopoPickFourWayAndOblique(
            List<RoadPolyline> roads, List<TopoClusterArm> arms, out int[] crossIdx, out int obliqueIdx)
        {
            crossIdx = System.Array.Empty<int>(); obliqueIdx = -1;
            var bestScore = -1e9f;
            var pairs = new[] { (0, 1, 2, 3), (0, 2, 1, 3), (0, 3, 1, 2) };
            for (var ob = 0; ob < 5; ob++)
            {
                var rem = new int[4]; var ri = 0;
                for (var k = 0; k < 5; k++) if (k != ob) rem[ri++] = k;
                for (var p = 0; p < pairs.Length; p++)
                {
                    int a1 = rem[pairs[p].Item1], a2 = rem[pairs[p].Item2], b1 = rem[pairs[p].Item3], b2 = rem[pairs[p].Item4];
                    var d1 = Vector2.Dot(arms[a1].OutDir, arms[a2].OutDir);
                    var d2 = Vector2.Dot(arms[b1].OutDir, arms[b2].OutDir);
                    if (d1 > -0.45f || d2 > -0.45f) continue;
                    var wBonus = (Mathf.Abs(roads[arms[a1].RoadIdx].widthMeters - roads[arms[a2].RoadIdx].widthMeters) <= 1.2f ? 0.35f : 0f)
                        + (Mathf.Abs(roads[arms[b1].RoadIdx].widthMeters - roads[arms[b2].RoadIdx].widthMeters) <= 1.2f ? 0.35f : 0f)
                        + (roads[arms[ob].RoadIdx].widthMeters <= 6.5f ? 0.30f : 0f);
                    var score = (-d1) + (-d2) + wBonus;
                    if (score > bestScore) { bestScore = score; obliqueIdx = ob; crossIdx = new[] { a1, a2, b1, b2 }; }
                }
            }
            return obliqueIdx >= 0;
        }

        private static Vector2 TopoSolveClusterHub(List<RoadPolyline> roads, List<TopoClusterArm> arms, int[] m, Vector2 fallback)
        {
            var pA1 = TopoSampleArmAway(roads[arms[m[0]].RoadIdx].pointsXZ, arms[m[0]].AtEnd, 28f);
            var pA2 = TopoSampleArmAway(roads[arms[m[1]].RoadIdx].pointsXZ, arms[m[1]].AtEnd, 28f);
            if (m.Length == 3)
            {
                var pC = TopoSampleArmAway(roads[arms[m[2]].RoadIdx].pointsXZ, arms[m[2]].AtEnd, 28f);
                var proj = TopoProjectOnSeg(pC, pA1, pA2, out _);
                return Vector2.Distance(proj, fallback) <= 12f ? proj : fallback;
            }
            var pB1 = TopoSampleArmAway(roads[arms[m[2]].RoadIdx].pointsXZ, arms[m[2]].AtEnd, 28f);
            var pB2 = TopoSampleArmAway(roads[arms[m[3]].RoadIdx].pointsXZ, arms[m[3]].AtEnd, 28f);
            Vector2 dA = pA2 - pA1, dB = pB2 - pB1;
            var det = dA.x * dB.y - dA.y * dB.x;
            if (Mathf.Abs(det) < 1e-3f) return fallback;
            var w = pB1 - pA1;
            var hit = pA1 + dA * ((w.x * dB.y - w.y * dB.x) / det);
            return Vector2.Distance(hit, fallback) <= 12f ? hit : fallback;
        }

        private static List<Vector2> TopoBuildSmoothHubReentry(
            RoadPolyline rd, bool atEnd, Vector2 pHub, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid)
        {
            var pts = new List<Vector2>(rd.pointsXZ);
            if (!atEnd) pts.Reverse();
            var total = TopoPolyLength(pts);
            var kept = TopoTrimSpurPoints(pts, false, total - Mathf.Min(26f, total * 0.44f));
            if (kept.Count < 2) return null;
            var endTan = (kept[kept.Count - 1] - kept[kept.Count - 2]).normalized;
            var span = Vector2.Distance(kept[kept.Count - 1], pHub);
            var ctrl = kept[kept.Count - 1] + endTan * (span * 0.42f);
            var arc = TopoBuildQuadArc(kept[kept.Count - 1], ctrl, pHub, Mathf.Clamp(Mathf.CeilToInt(span / 4f), 4, 10));
            var hw = Mathf.Max(2.5f, rd.widthMeters * 0.5f);
            for (var s = 0; s < arc.Count - 1; s++)
                if (TopoHasBlockNearPoint(arc[s], hw + 2f, blocks, grid)) return null;
            kept.AddRange(arc);
            if (!atEnd) kept.Reverse();
            return kept;
        }

        private static bool TopoPlanObliqueRelocation(
            List<RoadPolyline> roads, List<TopoClusterArm> arms, int[] mainIdx, List<Vector2>[] newMainPts,
            TopoClusterArm ob, int forcedHost, Vector2 pHub,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> grid,
            out List<Vector2> newObPts, out int hostIdx, out int hostSeg, out Vector2 hostHit)
        {
            newObPts = null; hostIdx = -1; hostSeg = -1; hostHit = default;
            var obRd = roads[ob.RoadIdx];
            var obPts = new List<Vector2>(obRd.pointsXZ);
            if (!ob.AtEnd) obPts.Reverse();
            var obLen = TopoPolyLength(obPts);
            var hw = Mathf.Max(2.5f, obRd.widthMeters * 0.5f);

            var hosts = new List<(int mainPos, int rIdx, float dot)>(4);
            for (var c = 0; c < mainIdx.Length; c++)
            {
                if (forcedHost >= 0 && mainIdx[c] != forcedHost) continue;
                var d = Vector2.Dot(ob.OutDir, arms[mainIdx[c]].OutDir);
                if (d > 0.25f) hosts.Add((c, arms[mainIdx[c]].RoadIdx, d));
            }
            hosts.Sort((a, b) => b.dot.CompareTo(a.dot));

            var cutDists = new[] { 46f, 52f, 40f, 58f, 34f };
            for (var h = 0; h < hosts.Count; h++)
            {
                var hIdx = hosts[h].rIdx;
                var hPts = newMainPts[hosts[h].mainPos];
                var hLen = TopoPolyLength(hPts);
                for (var ci = 0; ci < cutDists.Length; ci++)
                {
                    var dCut = cutDists[ci];
                    if (dCut >= obLen - 22f) continue;
                    var pTurn = TopoSampleAtFrac(obPts, Mathf.Clamp01(1f - dCut / obLen));
                    if (!TopoProjectOnPolyline(pTurn, hPts, out var seg, out var pHit, out var along)) continue;
                    if (Vector2.Distance(pHit, pHub) < 30f || along < 18f || hLen - along < 18f) continue;
                    var app = pHit - pTurn;
                    if (app.magnitude < 10f || app.magnitude > 46f) continue;
                    var hTan = (hPts[seg + 1] - hPts[seg]).normalized;
                    if (Mathf.Abs(Vector2.Dot(app.normalized, hTan)) > 0.55f) continue;

                    var kept = TopoTrimSpurPoints(obPts, false, obLen - (dCut + 6f));
                    if (kept.Count < 2) continue;
                    var endTan = (kept[kept.Count - 1] - kept[kept.Count - 2]).normalized;
                    var ctrl = pTurn + endTan * Mathf.Min(5f, app.magnitude * 0.25f);
                    var arc = TopoBuildQuadArc(kept[kept.Count - 1], ctrl, pHit, 7);
                    var blocked = false;
                    for (var s = 0; s < arc.Count - 1; s++)
                        if (TopoHasBlockNearPoint(arc[s], hw + 2.2f, blocks, grid)) { blocked = true; break; }
                    if (blocked || TopoArcCrossesOther(arc, roads, ob.RoadIdx, hIdx)) continue;
                    kept.AddRange(arc);
                    if (!ob.AtEnd) kept.Reverse();
                    newObPts = kept; hostIdx = hIdx; hostSeg = seg; hostHit = pHit;
                    return true;
                }
            }
            return false;
        }

        private static bool TopoArcCrossesOther(List<Vector2> cand, List<RoadPolyline> roads, int skipA, int skipB)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                if (r == skipA || r == skipB) continue;
                var o = roads[r].pointsXZ;
                if (o == null || o.Count < 2) continue;
                for (var i = 1; i < cand.Count; i++)
                    for (var j = 1; j < o.Count; j++)
                        if (TopoSegIntersectsInterior(cand[i - 1], cand[i], o[j - 1], o[j])) return true;
            }
            return false;
        }

        private static Vector2 TopoSampleArmAway(List<Vector2> pts, bool atEnd, float dist)
        {
            var len = Mathf.Max(1f, TopoPolyLength(pts));
            return TopoSampleAtFrac(pts, atEnd ? Mathf.Clamp01(1f - dist / len) : Mathf.Clamp01(dist / len));
        }
    }
}
