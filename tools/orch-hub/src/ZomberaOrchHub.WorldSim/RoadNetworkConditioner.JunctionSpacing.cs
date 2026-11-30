// RoadNetworkConditioner.JunctionSpacing.cs — Topology cleanup for cramped multi-junction blobs:
// prunes narrow-wedge redundant micro-triangle bypasses and separates crowded same-side diagonal
// approaches along straight through-corridors so each intersection has clean curb returns and spacing.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private const float MaxMicroTriStubM = 15.5f;
        private const float MaxMicroTriLegM = 36.0f;
        private const float MaxMicroTriGapM = 6.5f;
        private const float MinCrowdedStubM = 5.5f;
        private const float MaxCrowdedStubM = 15.5f;
        private const float TargetCorridorSepM = 23.5f;

        private readonly record struct AdjEdge(int RoadIdx, int OtherNode, bool AtEnd, Vector2 OutDir, float Length);

        private static List<RoadPolyline> SimplifyJunctionTopology(
            List<RoadPolyline> roads, WorldTerrainSampler terrain, List<WorldSimBuildingMeta> buildings)
        {
            roads = SimplifyMacroTopology(roads, terrain, buildings);
            roads = PruneNarrowTriangleBypasses(roads, buildings);
            roads = MergeSameClassDeg2Chains(roads);
            if (buildings != null && buildings.Count > 0)
            {
                roads = PruneUnservedDeadEndSpurs(roads, buildings);
                roads = MergeSameClassDeg2Chains(roads);
            }
            roads = SeparateCrowdedJunctionPairs(roads, terrain, buildings);
            return roads;
        }

        private static List<RoadPolyline> PruneNarrowTriangleBypasses(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads == null || roads.Count < 4) return roads;
            var clusters = BuildEndpointClusters(roads, 1.5f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var deg = new int[clusters.Count];
            for (var n = 0; n < clusters.Count; n++) deg[n] = inc[n]?.Count ?? 0;

            var bGrid = BuildBuildingGrid(buildings);
            var removed = new bool[roads.Count];
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i]) continue;
                var nA = sNode[i]; var nB = eNode[i];
                if (nA == nB || deg[nA] < 3 || deg[nB] < 3) continue;
                var lenAB = TotalLength(roads[i].pointsXZ);
                if (lenAB > MaxMicroTriStubM) continue;
                if (TryPruneOneMicroTriangle(roads, clusters, inc, deg, removed, bGrid, i, nA, nB))
                    any = true;
            }
            if (!any) return roads;
            var kept = new List<RoadPolyline>(roads.Count);
            for (var i = 0; i < roads.Count; i++) if (!removed[i]) kept.Add(roads[i]);
            return kept;
        }

        private static bool TryPruneOneMicroTriangle(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            List<AdjEdge>[] inc, int[] deg, bool[] removed,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, int stubIdx, int nA, int nB)
        {
            var edgesA = inc[nA]; var edgesB = inc[nB];
            if (edgesA == null || edgesB == null) return false;
            for (var a = 0; a < edgesA.Count; a++)
            {
                var ea = edgesA[a];
                if (ea.RoadIdx == stubIdx || removed[ea.RoadIdx] || ea.Length > MaxMicroTriLegM) continue;
                var nC = ea.OtherNode;
                if (nC == nA || nC == nB || deg[nC] < 3) continue;
                if (!TryFindSharedEdge(edgesB, nC, stubIdx, ea.RoadIdx, removed, out var eb)) continue;
                if (eb.Length > MaxMicroTriLegM) continue;
                if (!IsNarrowTriangleWedge(clusters[nA].Pos, clusters[nB].Pos, clusters[nC].Pos, roads[ea.RoadIdx].widthMeters, roads[eb.RoadIdx].widthMeters))
                    continue;
                var dropIdx = PickWeakerTriangleLeg(roads, ea, eb, nA, nB, deg, bGrid);
                if (dropIdx < 0) continue;
                removed[dropIdx] = true;
                deg[nC]--;
                deg[dropIdx == ea.RoadIdx ? nA : nB]--;
                return true;
            }
            return false;
        }

        private static bool TryFindSharedEdge(
            List<AdjEdge> edges, int targetNode, int skipA, int skipB, bool[] removed, out AdjEdge match)
        {
            for (var i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.OtherNode == targetNode && e.RoadIdx != skipA && e.RoadIdx != skipB && !removed[e.RoadIdx])
                { match = e; return true; }
            }
            match = default;
            return false;
        }

        private static bool IsNarrowTriangleWedge(Vector2 pA, Vector2 pB, Vector2 pC, float wAC, float wBC)
        {
            var vA = pA - pC; var vB = pB - pC;
            var area2 = MathF.Abs(vA.x * vB.y - vA.y * vB.x);
            var longest = MathF.Max(1f, MathF.Max(vA.magnitude, vB.magnitude));
            var altitude = area2 / longest;
            return altitude - 0.5f * (wAC + wBC) < MaxMicroTriGapM;
        }

        private static int PickWeakerTriangleLeg(
            List<RoadPolyline> roads, AdjEdge ea, AdjEdge eb, int nA, int nB, int[] deg,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            var canA = CanDropTriangleLeg(roads[ea.RoadIdx], deg[nA], bGrid);
            var canB = CanDropTriangleLeg(roads[eb.RoadIdx], deg[nB], bGrid);
            if (!canA && !canB) return -1;
            if (canA && !canB) return ea.RoadIdx;
            if (canB && !canA) return eb.RoadIdx;
            var wDiff = roads[ea.RoadIdx].widthMeters - roads[eb.RoadIdx].widthMeters;
            if (MathF.Abs(wDiff) > 0.45f) return wDiff < 0f ? ea.RoadIdx : eb.RoadIdx;
            return ea.Length >= eb.Length ? ea.RoadIdx : eb.RoadIdx;
        }

        private static bool CanDropTriangleLeg(
            RoadPolyline rd, int otherEndDeg, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (otherEndDeg < 3 || rd.roadClass != RoadClass.Local) return false;
            var pts = rd.pointsXZ;
            if (pts == null || pts.Count < 2 || bGrid.Count == 0) return true;
            var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
            for (var i = 1; i < pts.Count - 1; i++)
                if (HasBuildingNearPoint(pts[i], hw, bGrid, 8.0f)) return false;
            return !HasBuildingNearPoint(0.5f * (pts[0] + pts[^1]), hw, bGrid, 8.0f);
        }

        private static List<RoadPolyline> SeparateCrowdedJunctionPairs(
            List<RoadPolyline> roads, WorldTerrainSampler terrain, List<WorldSimBuildingMeta> buildings)
        {
            if (roads == null || roads.Count < 5) return roads;
            var clusters = BuildEndpointClusters(roads, 1.5f, out var sNode, out var eNode);
            var inc = BuildAdjacency(roads, clusters.Count, sNode, eNode);
            var bGrid = BuildBuildingGrid(buildings);
            var touched = new bool[roads.Count];

            for (var i = 0; i < roads.Count; i++)
            {
                if (touched[i]) continue;
                var nA = sNode[i]; var nB = eNode[i];
                if (nA == nB || inc[nA] == null || inc[nB] == null || inc[nA].Count < 3 || inc[nB].Count < 3) continue;
                var lenAB = TotalLength(roads[i].pointsXZ);
                if (lenAB < MinCrowdedStubM || lenAB > MaxCrowdedStubM) continue;
                TrySeparateCorridorStub(roads, clusters, inc, bGrid, terrain, touched, i, nA, nB, lenAB);
            }
            return roads;
        }

        private static void TrySeparateCorridorStub(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            List<AdjEdge>[] inc, Dictionary<long, List<WorldSimBuildingMeta>> bGrid,
            WorldTerrainSampler terrain, bool[] touched, int stubIdx, int nA, int nB, float lenAB)
        {
            var corVec = clusters[nB].Pos - clusters[nA].Pos;
            if (corVec.sqrMagnitude < 4f) return;
            var corDir = corVec.normalized;
            if (!TryFindThroughArm(roads, inc[nA], stubIdx, -corDir, touched, out var outA)) return;
            if (!TryFindThroughArm(roads, inc[nB], stubIdx, corDir, touched, out var outB)) return;
            if (!HasSameSideCrowdedApproaches(inc[nA], inc[nB], stubIdx, outA.RoadIdx, outB.RoadIdx, corDir)) return;

            var need = MathF.Min(13.5f, TargetCorridorSepM - lenAB);
            if (need < 5.0f) return;

            var okA = TryPlanHubSlide(roads, clusters, inc, bGrid, terrain, touched, nA, nB, stubIdx, outA, -corDir, need, out var shiftA, out var scoreA, out var replA);
            var okB = TryPlanHubSlide(roads, clusters, inc, bGrid, terrain, touched, nB, nA, stubIdx, outB, corDir, need, out var shiftB, out var scoreB, out var replB);
            if (!okA && !okB) return;

            if (okB && (!okA || scoreB >= scoreA))
                ApplyHubSlide(roads, touched, stubIdx, stubAtEnd: true, outB, shiftB, replB);
            else
                ApplyHubSlide(roads, touched, stubIdx, stubAtEnd: false, outA, shiftA, replA);
        }

        private static bool TryFindThroughArm(
            List<RoadPolyline> roads, List<AdjEdge> edges, int stubIdx, Vector2 wantDir, bool[] touched, out AdjEdge match)
        {
            match = default;
            var stub = roads[stubIdx];
            var bestDot = 0.78f;
            for (var i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.RoadIdx == stubIdx || touched[e.RoadIdx] || e.Length < 24.0f) continue;
                var rd = roads[e.RoadIdx];
                if (rd.roadClass != stub.roadClass || MathF.Abs(rd.widthMeters - stub.widthMeters) > 1.6f) continue;
                var dot = Vector2.Dot(e.OutDir, wantDir);
                if (dot > bestDot) { bestDot = dot; match = e; }
            }
            return match.Length > 0f;
        }

        private static bool HasSameSideCrowdedApproaches(
            List<AdjEdge> edgesA, List<AdjEdge> edgesB, int stubIdx, int outAIdx, int outBIdx, Vector2 corDir)
        {
            for (var a = 0; a < edgesA.Count; a++)
            {
                var ea = edgesA[a];
                if (ea.RoadIdx == stubIdx || ea.RoadIdx == outAIdx) continue;
                var sideA = corDir.x * ea.OutDir.y - corDir.y * ea.OutDir.x;
                if (MathF.Abs(sideA) < 0.20f) continue;
                for (var b = 0; b < edgesB.Count; b++)
                {
                    var eb = edgesB[b];
                    if (eb.RoadIdx == stubIdx || eb.RoadIdx == outBIdx) continue;
                    var sideB = corDir.x * eb.OutDir.y - corDir.y * eb.OutDir.x;
                    if (sideA * sideB > 0.04f) return true;
                }
            }
            return false;
        }

        private static bool TryPlanHubSlide(
            List<RoadPolyline> roads, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            List<AdjEdge>[] inc, Dictionary<long, List<WorldSimBuildingMeta>> bGrid,
            WorldTerrainSampler terrain, bool[] touched, int hubNode, int otherNode, int stubIdx,
            AdjEdge outEdge, Vector2 corDir, float maxShift, out float bestShift, out float bestScore,
            out List<(int RoadIdx, List<Vector2> NewPts)> bestRepl)
        {
            bestShift = 0f; bestScore = -1e9f; bestRepl = null;
            var sideArms = CollectSlideSideArms(inc[hubNode], stubIdx, outEdge.RoadIdx, touched);
            if (sideArms == null || sideArms.Count == 0) return false;

            var outPts = roads[outEdge.RoadIdx].pointsXZ;
            var outLen = outEdge.Length;
            var limShift = MathF.Min(maxShift, outLen - 16.0f);
            for (var shift = limShift; shift >= 6.0f; shift -= 2.0f)
            {
                var newPos = SampleFromEndpoint(outPts, outEdge.AtEnd, shift);
                if (!IsNewHubPositionClear(newPos, hubNode, otherNode, clusters, bGrid, roads[stubIdx].widthMeters * 0.5f))
                    continue;
                if (!TryBuildRelocatedSideArms(roads, sideArms, newPos, corDir, bGrid, terrain, out var repl, out var score))
                    continue;
                bestShift = shift; bestScore = score; bestRepl = repl;
                return true;
            }
            return false;
        }

        private static List<AdjEdge> CollectSlideSideArms(List<AdjEdge> edges, int stubIdx, int outIdx, bool[] touched)
        {
            var list = new List<AdjEdge>(edges.Count);
            for (var i = 0; i < edges.Count; i++)
            {
                var e = edges[i];
                if (e.RoadIdx == stubIdx || e.RoadIdx == outIdx) continue;
                if (touched[e.RoadIdx] || e.Length < 16.0f) return null;
                list.Add(e);
            }
            return list;
        }

        private static bool IsNewHubPositionClear(
            Vector2 pos, int skipA, int skipB, List<(Vector2 Pos, int Deg, float Weight)> clusters,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float hw)
        {
            if (HasBuildingNearPoint(pos, hw, bGrid, 3.0f)) return false;
            for (var n = 0; n < clusters.Count; n++)
            {
                if (n == skipA || n == skipB || clusters[n].Deg < 3) continue;
                if ((clusters[n].Pos - pos).sqrMagnitude < 16.0f * 16.0f) return false;
            }
            return true;
        }

        private static bool TryBuildRelocatedSideArms(
            List<RoadPolyline> roads, List<AdjEdge> sideArms, Vector2 newPos, Vector2 corDir,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, WorldTerrainSampler terrain,
            out List<(int RoadIdx, List<Vector2> NewPts)> repl, out float score)
        {
            repl = new List<(int, List<Vector2>)>(sideArms.Count);
            score = 0f;
            for (var i = 0; i < sideArms.Count; i++)
            {
                var e = sideArms[i];
                var rd = roads[e.RoadIdx];
                var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
                var oldAlign = MathF.Abs(Vector2.Dot(e.OutDir, corDir));
                var newPts = RebuildArmPrefix(rd.pointsXZ, e.AtEnd, newPos, out var newDir);
                if (newPts == null) return false;
                var newAlign = MathF.Abs(Vector2.Dot(newDir, corDir));
                if (newAlign > 0.68f && newAlign > oldAlign + 0.08f) return false;
                if (!ValidateRelocatedPrefix(newPts, e.AtEnd, hw, bGrid, terrain)) return false;
                score += (oldAlign - newAlign) * 2.0f + (1f - newAlign);
                repl.Add((e.RoadIdx, newPts));
            }
            return true;
        }

        private static List<Vector2> RebuildArmPrefix(List<Vector2> src, bool atEnd, Vector2 newPos, out Vector2 newOutDir)
        {
            newOutDir = Vector2.right;
            var ord = new List<Vector2>(src);
            if (atEnd) ord.Reverse();
            var total = TotalLength(ord);
            var blendDist = Math.Clamp(total * 0.45f, 15.0f, 24.0f);

            var acc = 0f;
            var keepFrom = ord.Count - 1;
            var anchor = ord[^1];
            for (var k = 1; k < ord.Count; k++)
            {
                var d = Vector2.Distance(ord[k - 1], ord[k]);
                if (acc + d >= blendDist)
                {
                    var t = Math.Clamp((blendDist - acc) / MathF.Max(1e-4f, d), 0f, 1f);
                    anchor = Vector2.Lerp(ord[k - 1], ord[k], t);
                    keepFrom = k;
                    break;
                }
                acc += d;
            }
            var span = anchor - newPos;
            var spanLen = span.magnitude;
            if (spanLen < 6.0f) return null;
            newOutDir = span / spanLen;

            var rebuilt = new List<Vector2>(ord.Count + 6) { newPos };
            var steps = Math.Max(3, (int)MathF.Ceiling(spanLen / 3.5f));
            for (var s = 1; s <= steps; s++)
                rebuilt.Add(Vector2.Lerp(newPos, anchor, (float)s / steps));
            for (var k = keepFrom; k < ord.Count; k++)
                if ((ord[k] - rebuilt[^1]).sqrMagnitude > 0.25f) rebuilt.Add(ord[k]);
            if (atEnd) rebuilt.Reverse();
            return rebuilt;
        }

        private static bool ValidateRelocatedPrefix(
            List<Vector2> pts, bool atEnd, float hw,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid, WorldTerrainSampler terrain)
        {
            var n = pts.Count;
            var checkSteps = Math.Min(n, 9);
            for (var k = 0; k < checkSteps; k++)
            {
                var idx = atEnd ? (n - 1 - k) : k;
                if (HasBuildingNearPoint(pts[idx], hw, bGrid, 2.5f)) return false;
                if (terrain != null && k > 0)
                {
                    var prev = atEnd ? (n - k) : (k - 1);
                    var horiz = Vector2.Distance(pts[idx], pts[prev]);
                    if (horiz > 0.5f && MathF.Abs(terrain.Sample(pts[idx].x, pts[idx].y) - terrain.Sample(pts[prev].x, pts[prev].y)) / horiz > 0.165f)
                        return false;
                }
            }
            return true;
        }

        private static void ApplyHubSlide(
            List<RoadPolyline> roads, bool[] touched, int stubIdx, bool stubAtEnd,
            AdjEdge outEdge, float shiftM, List<(int RoadIdx, List<Vector2> NewPts)> repl)
        {
            var outRd = roads[outEdge.RoadIdx];
            var cutSeg = ExtractAndTrimPrefix(outRd.pointsXZ, outEdge.AtEnd, shiftM);
            AppendStubExtension(roads[stubIdx].pointsXZ, stubAtEnd, cutSeg);
            touched[stubIdx] = true;
            touched[outEdge.RoadIdx] = true;
            for (var i = 0; i < repl.Count; i++)
            {
                roads[repl[i].RoadIdx].pointsXZ = repl[i].NewPts;
                touched[repl[i].RoadIdx] = true;
            }
        }

        private static List<Vector2> ExtractAndTrimPrefix(List<Vector2> pts, bool atEnd, float distM)
        {
            var ord = new List<Vector2>(pts);
            if (atEnd) ord.Reverse();
            var cut = new List<Vector2>(8) { ord[0] };
            var rest = new List<Vector2>(ord.Count);
            var acc = 0f;
            var splitDone = false;
            for (var k = 1; k < ord.Count; k++)
            {
                var d = Vector2.Distance(ord[k - 1], ord[k]);
                if (!splitDone && acc + d >= distM)
                {
                    var t = Math.Clamp((distM - acc) / MathF.Max(1e-4f, d), 0f, 1f);
                    var sp = Vector2.Lerp(ord[k - 1], ord[k], t);
                    if ((sp - cut[^1]).sqrMagnitude > 0.04f) cut.Add(sp);
                    rest.Add(sp);
                    if ((ord[k] - sp).sqrMagnitude > 0.04f) rest.Add(ord[k]);
                    splitDone = true;
                }
                else if (!splitDone) cut.Add(ord[k]);
                else rest.Add(ord[k]);
                acc += d;
            }
            if (atEnd) rest.Reverse();
            pts.Clear();
            pts.AddRange(rest);
            return cut;
        }

        private static void AppendStubExtension(List<Vector2> stubPts, bool atEnd, List<Vector2> extFromOldHub)
        {
            if (atEnd)
            {
                for (var k = 1; k < extFromOldHub.Count; k++)
                    if ((extFromOldHub[k] - stubPts[^1]).sqrMagnitude > 0.04f) stubPts.Add(extFromOldHub[k]);
                return;
            }
            stubPts.Reverse();
            for (var k = 1; k < extFromOldHub.Count; k++)
                if ((extFromOldHub[k] - stubPts[^1]).sqrMagnitude > 0.04f) stubPts.Add(extFromOldHub[k]);
            stubPts.Reverse();
        }

        private static Vector2 SampleFromEndpoint(List<Vector2> pts, bool atEnd, float distM)
        {
            var acc = 0f;
            for (var step = 1; step < pts.Count; step++)
            {
                var i0 = atEnd ? pts.Count - step : step - 1;
                var i1 = atEnd ? pts.Count - 1 - step : step;
                var d = Vector2.Distance(pts[i0], pts[i1]);
                if (acc + d >= distM)
                    return Vector2.Lerp(pts[i0], pts[i1], Math.Clamp((distM - acc) / MathF.Max(1e-4f, d), 0f, 1f));
                acc += d;
            }
            return atEnd ? pts[0] : pts[^1];
        }

        private static List<AdjEdge>[] BuildAdjacency(List<RoadPolyline> roads, int nodeCount, int[] sNode, int[] eNode)
        {
            var inc = new List<AdjEdge>[nodeCount];
            for (var i = 0; i < roads.Count; i++)
            {
                var pts = roads[i].pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                var len = TotalLength(pts);
                var look = MathF.Min(4.5f, len * 0.5f);
                var pStart = SampleFromEndpoint(pts, false, look) - pts[0];
                var pEnd = SampleFromEndpoint(pts, true, look) - pts[^1];
                var dStart = pStart.sqrMagnitude > 1e-4f ? pStart.normalized : Vector2.right;
                var dEnd = pEnd.sqrMagnitude > 1e-4f ? pEnd.normalized : Vector2.left;
                (inc[sNode[i]] ??= new List<AdjEdge>(4)).Add(new AdjEdge(i, eNode[i], false, dStart, len));
                (inc[eNode[i]] ??= new List<AdjEdge>(4)).Add(new AdjEdge(i, sNode[i], true, dEnd, len));
            }
            return inc;
        }
    }
}
