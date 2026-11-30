// RoadNetworkConditioner.ForkConsolidation.cs — Consolidates micro-spaced 2-hub (4-arm)
// and 3-hub (5-arm) coastal/urban fork clusters separated by short <= 25m wedge stubs (#2)
// into one smooth main junction plus a well-spaced relocated T-junction for the oblique branch.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MaxMicroClusterEdgeM = 25.0f;
        private const float MaxMicroClusterDiamM = 28.0f;

        private readonly struct ClusterArm
        {
            public readonly int RoadIdx;
            public readonly bool AtEnd;
            public readonly Vector2 OutDir;
            public readonly Vector2 Anchor;
            public ClusterArm(int r, bool end, Vector2 dir, Vector2 anc) { RoadIdx = r; AtEnd = end; OutDir = dir; Anchor = anc; }
        }

        private static List<RoadPolyline> ConsolidateMicroSpacedForkClusters(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads.Count < 5) return roads;
            var clusters = BuildEndpointClusters(roads, 1.8f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = ComputeNodeDegrees(inc);
            var bGrid = BuildBuildingGrid(buildings ?? new List<WorldSimBuildingMeta>());
            var rGrid = BuildSegmentGrid(roads);
            var visitedHub = new bool[clusters.Count];
            var removed = new bool[roads.Count];
            var splits = new Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>>();
            var any = false;

            for (var n = 0; n < clusters.Count; n++)
            {
                if (visitedHub[n] || deg[n] < 3) continue;
                var comp = CollectMicroHubCluster(n, inc, deg, visitedHub, out var internalEdges);
                if (comp.Count < 2 || comp.Count > 3 || internalEdges.Count < 1) continue;
                if (TryConsolidateMicroForkCluster(roads, clusters, inc, comp, internalEdges, bGrid, rGrid, removed, splits))
                    any = true;
            }
            if (!any) return roads;
            var splitRoads = splits.Count > 0 ? ApplySplits(roads, splits) : roads;
            if (splitRoads.Count == roads.Count) return FilterRemoved(splitRoads, removed);
            var keep = new List<RoadPolyline>(splitRoads.Count);
            var removedIds = new HashSet<int>();
            for (var i = 0; i < removed.Length; i++) if (removed[i]) removedIds.Add(roads[i].id);
            for (var i = 0; i < splitRoads.Count; i++) if (!removedIds.Contains(splitRoads[i].id)) keep.Add(splitRoads[i]);
            return keep;
        }

        private static List<int> CollectMicroHubCluster(
            int start, List<AdjEdge>[] inc, int[] deg, bool[] visited, out HashSet<int> internalEdges)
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
                    if (e.Length > MaxMicroClusterEdgeM || deg[e.OtherNode] < 3) continue;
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

        private static bool TryConsolidateMicroForkCluster(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters, List<AdjEdge>[] inc,
            List<int> comp, HashSet<int> internalEdges, Dictionary<long, List<WorldSimBuildingMeta>> bGrid,
            Dictionary<long, List<int>> rGrid, bool[] removed,
            Dictionary<int, List<(int SegIdx, float T, Vector2 Pt)>> splits)
        {
            if (!ComputeClusterMetrics(clusters, comp, bGrid, out var ctr)) return false;
            var arms = GatherExternalClusterArms(roads, clusters, inc, comp, internalEdges, removed);
            if (arms == null) return false;

            int[] mainIdx; int obliqueIdx; int forcedHostArm = -1;
            if (arms.Count == 5 && comp.Count == 3)
            {
                if (!TryPickFourWayAndOblique(roads, arms, out mainIdx, out obliqueIdx)) return false;
            }
            else if (arms.Count == 4 && comp.Count == 2)
            {
                if (!TryPickThreeWayAndAcuteOblique(roads, arms, out mainIdx, out obliqueIdx, out forcedHostArm)) return false;
            }
            else return false;

            var pHub = SolveClusterHub(roads, arms, mainIdx, ctr);
            if (Vector2.Distance(pHub, ctr) > 14f || HasBuildingNearPoint(pHub, 5.2f, bGrid, 2.5f)) return false;

            var newMainPts = new List<Vector2>[mainIdx.Length];
            for (var c = 0; c < mainIdx.Length; c++)
            {
                var a = arms[mainIdx[c]];
                var built = BuildSmoothHubReentry(roads[a.RoadIdx], a.AtEnd, pHub, bGrid);
                if (built == null) return false;
                newMainPts[c] = built;
            }

            var ob = arms[obliqueIdx];
            if (!TryPlanObliqueArmRelocation(roads, arms, mainIdx, newMainPts, ob, forcedHostArm, pHub, bGrid, rGrid,
                    out var obNewPts, out var hostRoadIdx, out var hostSeg, out var hostT, out var hostHit))
                return false;

            foreach (var rIdx in internalEdges) removed[rIdx] = true;
            for (var c = 0; c < mainIdx.Length; c++)
            {
                var a = arms[mainIdx[c]];
                roads[a.RoadIdx].pointsXZ = newMainPts[c];
                roads[a.RoadIdx].profileY = new List<float>(newMainPts[c].Count);
            }
            roads[ob.RoadIdx].pointsXZ = obNewPts;
            roads[ob.RoadIdx].profileY = new List<float>(obNewPts.Count);
            AddSplit(splits, hostRoadIdx, hostSeg, hostT, hostHit);
            return true;
        }

        private static bool ComputeClusterMetrics(
            List<(Vector2 Pos, int Deg, float Weight)> clusters, List<int> comp,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, out Vector2 ctr)
        {
            float maxDiam = 0f; ctr = Vector2.zero;
            for (var i = 0; i < comp.Count; i++)
            {
                ctr += clusters[comp[i]].Pos;
                for (var j = i + 1; j < comp.Count; j++)
                    maxDiam = MathF.Max(maxDiam, Vector2.Distance(clusters[comp[i]].Pos, clusters[comp[j]].Pos));
            }
            ctr /= comp.Count;
            return maxDiam <= MaxMicroClusterDiamM && !HasBuildingNearPoint(ctr, 6.0f, bGrid, 2.0f);
        }

        private static List<ClusterArm> GatherExternalClusterArms(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters, List<AdjEdge>[] inc,
            List<int> comp, HashSet<int> internalEdges, bool[] removed)
        {
            var compSet = new HashSet<int>(comp);
            var arms = new List<ClusterArm>(6);
            for (var i = 0; i < comp.Count; i++)
            {
                var es = inc[comp[i]];
                if (es == null) continue;
                for (var k = 0; k < es.Count; k++)
                {
                    var e = es[k];
                    if (internalEdges.Contains(e.RoadIdx) || compSet.Contains(e.OtherNode) || removed[e.RoadIdx]) continue;
                    var rd = roads[e.RoadIdx];
                    if (rd.roadClass != RoadClass.Local || TotalLength(rd.pointsXZ) < 42f) return null;
                    var jPos = clusters[comp[i]].Pos;
                    var farPt = SampleArmAway(rd.pointsXZ, e.AtEnd, 26f);
                    arms.Add(new ClusterArm(e.RoadIdx, e.AtEnd, (farPt - jPos).normalized, jPos));
                }
            }
            return arms;
        }

        private static bool TryPickThreeWayAndAcuteOblique(
            List<RoadPolyline> roads, List<ClusterArm> arms, out int[] mainIdx, out int obliqueIdx, out int hostArmIdx)
        {
            mainIdx = Array.Empty<int>(); obliqueIdx = -1; hostArmIdx = -1;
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
            // Put the straightest opposing pair first for hub solving
            int pA = 0, pB = 1; float minDot = 1f;
            for (var a = 0; a < 3; a++)
            for (var b = a + 1; b < 3; b++)
            {
                var d = Vector2.Dot(arms[rem[a]].OutDir, arms[rem[b]].OutDir);
                if (d < minDot) { minDot = d; pA = a; pB = b; }
            }
            if (minDot > -0.45f) return false;
            var pC = 3 - pA - pB;
            mainIdx = new[] { rem[pA], rem[pB], rem[pC] };
            return true;
        }

        private static bool TryPickFourWayAndOblique(
            List<RoadPolyline> roads, List<ClusterArm> arms, out int[] crossIdx, out int obliqueIdx)
        {
            crossIdx = Array.Empty<int>(); obliqueIdx = -1;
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
                    var wBonus = (MathF.Abs(roads[arms[a1].RoadIdx].widthMeters - roads[arms[a2].RoadIdx].widthMeters) <= 1.2f ? 0.35f : 0f)
                        + (MathF.Abs(roads[arms[b1].RoadIdx].widthMeters - roads[arms[b2].RoadIdx].widthMeters) <= 1.2f ? 0.35f : 0f)
                        + (roads[arms[ob].RoadIdx].widthMeters <= 6.5f ? 0.30f : 0f);
                    var score = (-d1) + (-d2) + wBonus;
                    if (score > bestScore) { bestScore = score; obliqueIdx = ob; crossIdx = new[] { a1, a2, b1, b2 }; }
                }
            }
            return obliqueIdx >= 0;
        }

        private static Vector2 SolveClusterHub(List<RoadPolyline> roads, List<ClusterArm> arms, int[] m, Vector2 fallback)
        {
            var pA1 = SampleArmAway(roads[arms[m[0]].RoadIdx].pointsXZ, arms[m[0]].AtEnd, 28f);
            var pA2 = SampleArmAway(roads[arms[m[1]].RoadIdx].pointsXZ, arms[m[1]].AtEnd, 28f);
            if (m.Length == 3)
            {
                var pC = SampleArmAway(roads[arms[m[2]].RoadIdx].pointsXZ, arms[m[2]].AtEnd, 28f);
                var proj = ProjectPointOnSegment(pC, pA1, pA2, out _);
                return Vector2.Distance(proj, fallback) <= 12f ? proj : fallback;
            }
            var pB1 = SampleArmAway(roads[arms[m[2]].RoadIdx].pointsXZ, arms[m[2]].AtEnd, 28f);
            var pB2 = SampleArmAway(roads[arms[m[3]].RoadIdx].pointsXZ, arms[m[3]].AtEnd, 28f);
            Vector2 dA = pA2 - pA1, dB = pB2 - pB1;
            var det = dA.x * dB.y - dA.y * dB.x;
            if (MathF.Abs(det) < 1e-3f) return fallback;
            var w = pB1 - pA1;
            var hit = pA1 + dA * ((w.x * dB.y - w.y * dB.x) / det);
            return Vector2.Distance(hit, fallback) <= 12f ? hit : fallback;
        }

        private static List<Vector2> BuildSmoothHubReentry(
            RoadPolyline rd, bool atEnd, Vector2 pHub, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var pts = new List<Vector2>(rd.pointsXZ);
            if (!atEnd) pts.Reverse();
            var total = TotalLength(pts);
            var cutBack = MathF.Min(26f, total * 0.44f);
            var kept = TruncatePolylineFromStart(pts, total - cutBack, out var endTan);
            if (kept.Count < 2) return null;
            var span = Vector2.Distance(kept[^1], pHub);
            var ctrl = kept[^1] + endTan * (span * 0.42f);
            var arc = BuildQuadArc(kept[^1], ctrl, pHub, Math.Clamp((int)MathF.Ceiling(span / 4.0f), 4, 10));
            if (HasBuildingOnArc(arc, MathF.Max(2.5f, rd.widthMeters * 0.5f), bGrid, 2.0f)) return null;
            kept.AddRange(arc);
            if (!atEnd) kept.Reverse();
            return kept;
        }

        private static bool TryPlanObliqueArmRelocation(
            List<RoadPolyline> roads, List<ClusterArm> arms, int[] mainIdx, List<Vector2>[] newMainPts,
            ClusterArm ob, int forcedHostArm, Vector2 pHub,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, Dictionary<long, List<int>> rGrid,
            out List<Vector2> newObPts, out int hostIdx, out int hostSeg, out float hostT, out Vector2 hostHit)
        {
            newObPts = null; hostIdx = -1; hostSeg = -1; hostT = 0f; hostHit = default;
            var obRd = roads[ob.RoadIdx];
            var obPts = new List<Vector2>(obRd.pointsXZ);
            if (!ob.AtEnd) obPts.Reverse();
            var obLen = TotalLength(obPts);
            var hw = MathF.Max(2.5f, obRd.widthMeters * 0.5f);

            var hosts = new List<(int mainPos, int rIdx, float dot)>(4);
            for (var c = 0; c < mainIdx.Length; c++)
            {
                if (forcedHostArm >= 0 && mainIdx[c] != forcedHostArm) continue;
                var d = Vector2.Dot(ob.OutDir, arms[mainIdx[c]].OutDir);
                if (d > 0.25f) hosts.Add((c, arms[mainIdx[c]].RoadIdx, d));
            }
            hosts.Sort((a, b) => b.dot.CompareTo(a.dot));

            var cutDists = new[] { 46f, 52f, 40f, 58f, 34f };
            for (var h = 0; h < hosts.Count; h++)
            {
                var hIdx = hosts[h].rIdx;
                var hPts = newMainPts[hosts[h].mainPos];
                var hLen = TotalLength(hPts);
                for (var ci = 0; ci < cutDists.Length; ci++)
                {
                    var dCut = cutDists[ci];
                    if (dCut >= obLen - 22f) continue;
                    var pTurn = SampleFromEnd(obPts, dCut);
                    if (!ProjectOntoPolyline(pTurn, hPts, out var seg, out var t, out var pHit, out var along)) continue;
                    if (Vector2.Distance(pHit, pHub) < 30f || along < 18f || hLen - along < 18f) continue;
                    var app = pHit - pTurn;
                    if (app.magnitude < 10f || app.magnitude > 46f) continue;
                    var hTan = (hPts[seg + 1] - hPts[seg]).normalized;
                    if (MathF.Abs(Vector2.Dot(app.normalized, hTan)) > 0.55f) continue;

                    var kept = TruncatePolylineFromStart(obPts, obLen - (dCut + 6f), out var endTan);
                    if (kept.Count < 2) continue;
                    var ctrl = pTurn + endTan * MathF.Min(5f, app.magnitude * 0.25f);
                    var arc = BuildQuadArc(kept[^1], ctrl, pHit, 7);
                    if (HasBuildingOnArc(arc, hw, bGrid, 2.2f)) continue;
                    if (CrossesAnyOtherRoadMultiSeg(arc, roads, rGrid, ob.RoadIdx, hIdx)) continue;
                    kept.AddRange(arc);
                    if (!ob.AtEnd) kept.Reverse();
                    newObPts = kept; hostIdx = hIdx; hostSeg = seg; hostT = t; hostHit = pHit;
                    return true;
                }
            }
            return false;
        }

        private static Vector2 SampleArmAway(List<Vector2> pts, bool atEnd, float dist) =>
            atEnd ? SampleFromEnd(pts, dist) : SampleFromStart(pts, dist);
    }
}
