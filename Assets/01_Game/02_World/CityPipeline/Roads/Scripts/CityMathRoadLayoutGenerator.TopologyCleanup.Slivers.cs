using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Upstream iter45 macro topology cleanup (mirroring RoadNetworkConditioner.SliverAndCollectorCleanup):
    // 1. Merges tangential dual approaches pinching a tapering empty strip into an upstream T-junction (#5)
    // 2. Prunes redundant residential pocket zigzag links, collapses <= 20.5m collector micro-stems into
    //    crisp 4-way hubs, and smooths collector bend bulges (#4)
    // 3. Collapses twin side-by-side parallel dual-mouth arms enclosing needle slivers into one spine (#3).
    public static partial class CityMathRoadLayoutGenerator
    {
        private const float TopoMaxTwinArmLenM = 72f;
        private const float TopoMaxTwinEndGapM = 18f;
        private const float TopoMaxTwinMidSepM = 19.5f;
        private const float TopoMaxPinchStubM = 24f;
        private const float TopoMaxMicroStemM = 20.5f;
        private const float TopoMaxPocketZigzagM = 72f;

        private static List<RoadPolyline> TopoRunPostForkAndSliverPasses(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads == null || roads.Count < 4) return roads;
            var cur = TopoMergePinchedDualApproaches(roads, blocks, blockGrid);
            cur = TopoPrunePocketZigzagLinks(cur, blocks, blockGrid);
            cur = TopoCollapseCollectorMicroStems(cur, blocks, blockGrid);
            TopoSmoothCollectorBendBulges(cur, blocks, blockGrid);
            cur = TopoFixNearParallelSideMerges(cur, blocks, blockGrid);
            TopoRelaxSharpApproachHooks(cur, blocks, blockGrid);
            cur = TopoSmoothReverseSHooks(cur, blocks, blockGrid);
            TopoSmoothResidentialHairpins(cur, blocks, blockGrid);
            cur = TopoPruneUnservedSpurs(cur, blocks, blockGrid);
            cur = TopoCollapseTwinParallelArms(cur, blocks, blockGrid);
            cur = TopoCleanArterialKinksAndCrossings(cur, blocks, blockGrid);
            return cur;
        }

        // --- 1. Twin parallel dual-mouth arm collapse (#3) ---
        private static List<RoadPolyline> TopoCollapseTwinParallelArms(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var cur = roads;
            for (var pass = 0; pass < 3; pass++)
            {
                if (!TopoCollapseTwinArmPass(cur, blocks, blockGrid, out var next)) break;
                cur = next;
            }
            return cur;
        }

        private static bool TopoCollapseTwinArmPass(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid,
            out List<RoadPolyline> result)
        {
            result = roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out _);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var lens = new float[roads.Count];
            for (var k = 0; k < roads.Count; k++)
                lens[k] = roads[k].pointsXZ != null && roads[k].pointsXZ.Count >= 2 ? TopoPolyLength(roads[k].pointsXZ) : 0f;
            var removed = new bool[roads.Count];
            var touched = new HashSet<int>();
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || lens[i] < 22f || lens[i] > TopoMaxTwinArmLenM) continue;
                int nA0 = sNode[i], nA1 = eNode[i];
                if (touched.Contains(nA0) || touched.Contains(nA1)) continue;
                var ptsA = roads[i].pointsXZ;
                Vector2 a0 = ptsA[0], a1 = ptsA[ptsA.Count - 1];
                var dA = (a1 - a0).normalized;

                for (var j = i + 1; j < roads.Count; j++)
                {
                    if (removed[j] || TopoIsProtectedRoad(roads[j]) || lens[j] < 22f || lens[j] > TopoMaxTwinArmLenM) continue;
                    if (Mathf.Abs(lens[i] - lens[j]) > 18f) continue;
                    var ptsB = roads[j].pointsXZ;
                    if (!TopoMatchParallelTwinEnds(ptsB, a0, a1, dA, out var b0, out var b1, out var bRev)) continue;
                    int nB0 = bRev ? eNode[j] : sNode[j], nB1 = bRev ? sNode[j] : eNode[j];
                    if (nA0 == nB0 || nA1 == nB1 || nA0 == nB1 || nA1 == nB0) continue;
                    if (touched.Contains(nB0) || touched.Contains(nB1)) continue;
                    if (Vector2.Distance(TopoSampleAtFrac(ptsA, 0.5f), TopoSampleAtFrac(ptsB, 0.5f)) > TopoMaxTwinMidSepM) continue;
                    if (TopoHasBlockInsidePolygon(new List<Vector2> { a0, a1, b1, b0 }, blocks, blockGrid)) continue;

                    var has0 = TopoHasCrossStub(inc, nA0, nB0, out var stub0);
                    var has1 = TopoHasCrossStub(inc, nA1, nB1, out var stub1);
                    if (!has0 && !has1) continue;

                    var p0 = TopoPickSpineAnchor(roads, inc, nodes, nA0, nB0, i, j, stub0, dA, blocks, blockGrid);
                    var p1 = TopoPickSpineAnchor(roads, inc, nodes, nA1, nB1, i, j, stub1, -dA, blocks, blockGrid);
                    if (TopoHasBlockNearPoint(0.5f * (p0 + p1), Mathf.Max(roads[i].widthMeters, roads[j].widthMeters) * 0.5f + 1.5f, blocks, blockGrid))
                        continue;

                    TopoApplyTwinCollapse(roads, removed, i, j, stub0, stub1, sNode, eNode, nA0, nB0, nA1, nB1, p0, p1);
                    touched.Add(nA0); touched.Add(nA1); touched.Add(nB0); touched.Add(nB1);
                    any = true;
                    break;
                }
            }
            if (!any) return false;
            result = TopoFilterRemoved(roads, removed);
            return true;
        }

        private static bool TopoMatchParallelTwinEnds(
            List<Vector2> bPts, Vector2 a0, Vector2 a1, Vector2 dA, out Vector2 b0, out Vector2 b1, out bool bRev)
        {
            b0 = bPts[0]; b1 = bPts[bPts.Count - 1]; bRev = false;
            var dB = (b1 - b0).normalized;
            var dot = Vector2.Dot(dA, dB);
            if (Mathf.Abs(dot) < 0.85f) return false;
            if (dot < 0f) { var tmp = b0; b0 = b1; b1 = tmp; bRev = true; }
            var g0 = Vector2.Distance(a0, b0);
            var g1 = Vector2.Distance(a1, b1);
            return g0 >= 3f && g0 <= TopoMaxTwinEndGapM && g1 >= 3f && g1 <= TopoMaxTwinEndGapM;
        }

        private static bool TopoHasCrossStub(List<TopoAdjEdge>[] inc, int nA, int nB, out int stubIdx)
        {
            stubIdx = -1;
            var es = inc[nA];
            if (es == null) return false;
            for (var k = 0; k < es.Count; k++)
                if (es[k].OtherNode == nB && es[k].Length <= TopoMaxTwinEndGapM + 2f) { stubIdx = es[k].RoadIdx; return true; }
            return false;
        }

        private static Vector2 TopoPickSpineAnchor(
            List<RoadPolyline> roads, List<TopoAdjEdge>[] inc, List<Vector2> nodes,
            int nA, int nB, int rA, int rB, int stubIdx, Vector2 spineDir,
            List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var sA = TopoContAlignScore(roads, inc[nA], rA, rB, stubIdx, spineDir);
            var sB = TopoContAlignScore(roads, inc[nB], rA, rB, stubIdx, spineDir);
            var pos = sA > sB + 0.25f ? nodes[nA] : (sB > sA + 0.25f ? nodes[nB] : 0.5f * (nodes[nA] + nodes[nB]));
            return TopoHasBlockNearPoint(pos, 6f, blocks, blockGrid) ? 0.5f * (nodes[nA] + nodes[nB]) : pos;
        }

        private static float TopoContAlignScore(
            List<RoadPolyline> roads, List<TopoAdjEdge> es, int rA, int rB, int stubIdx, Vector2 spineDir)
        {
            if (es == null) return 0f;
            var best = 0f;
            for (var k = 0; k < es.Count; k++)
            {
                var r = es[k].RoadIdx;
                if (r == rA || r == rB || r == stubIdx) continue;
                var sc = Mathf.Abs(Vector2.Dot(es[k].OutDir, spineDir)) + (roads[r].widthMeters >= 8.5f ? 0.4f : 0f);
                if (sc > best) best = sc;
            }
            return best;
        }

        private static void TopoApplyTwinCollapse(
            List<RoadPolyline> roads, bool[] removed, int keepIdx, int dropIdx, int stub0, int stub1,
            int[] sNode, int[] eNode, int nA0, int nB0, int nA1, int nB1, Vector2 p0, Vector2 p1)
        {
            removed[dropIdx] = true;
            if (stub0 >= 0) removed[stub0] = true;
            if (stub1 >= 0) removed[stub1] = true;

            var spine = roads[keepIdx];
            spine.widthMeters = Mathf.Max(spine.widthMeters, roads[dropIdx].widthMeters);
            spine.pointsXZ = TopoBuildLinearPts(p0, p1, 4f);
            if (spine.profileY != null && spine.profileY.Count > 0) spine.profileY.Clear();

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || i == keepIdx) continue;
                var s0 = sNode[i] == nA0 || sNode[i] == nB0;
                var e0 = eNode[i] == nA0 || eNode[i] == nB0;
                var s1 = sNode[i] == nA1 || sNode[i] == nB1;
                var e1 = eNode[i] == nA1 || eNode[i] == nB1;
                if ((s0 && e0) || (s1 && e1)) { removed[i] = true; continue; }
                if (s0) TopoReattachEndSmooth(roads[i], false, p0);
                if (e0) TopoReattachEndSmooth(roads[i], true, p0);
                if (s1) TopoReattachEndSmooth(roads[i], false, p1);
                if (e1) TopoReattachEndSmooth(roads[i], true, p1);
            }
        }

        private static void TopoReattachEndSmooth(RoadPolyline rd, bool atEnd, Vector2 target)
        {
            var pts = new List<Vector2>(rd.pointsXZ);
            if (!atEnd) pts.Reverse();
            var last = pts[pts.Count - 1];
            if (Vector2.Distance(last, target) < 0.25f) pts[pts.Count - 1] = target;
            else
            {
                var total = TopoPolyLength(pts);
                var kept = TopoTrimSpurPoints(pts, false, total - Mathf.Min(24f, total * 0.38f));
                if (kept.Count >= 2)
                {
                    var kEnd = kept[kept.Count - 1];
                    var tan = (kEnd - kept[kept.Count - 2]).normalized;
                    var span = Vector2.Distance(kEnd, target);
                    var ctrl = Vector2.Lerp(kEnd + tan * (span * 0.35f), 0.5f * (kEnd + target), 0.45f);
                    kept.AddRange(TopoBuildQuadArc(kEnd, ctrl, target, Mathf.Clamp(Mathf.CeilToInt(span / 4.5f), 2, 7)));
                    pts = kept;
                }
                else pts.Add(target);
            }
            if (!atEnd) pts.Reverse();
            rd.pointsXZ = pts;
            if (rd.profileY != null && rd.profileY.Count > 0) rd.profileY.Clear();
        }

        private static List<Vector2> TopoBuildLinearPts(Vector2 a, Vector2 b, float stepM)
        {
            var steps = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(a, b) / stepM), 2, 24);
            var pts = new List<Vector2>(steps + 1);
            for (var s = 0; s <= steps; s++) pts.Add(Vector2.Lerp(a, b, (float)s / steps));
            return pts;
        }

        // --- 2. Tangential pinched dual-approach upstream merge (#5) ---
        private static List<RoadPolyline> TopoMergePinchedDualApproaches(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (roads.Count < 5) return roads;
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var extra = new List<RoadPolyline>();
            var touched = new HashSet<int>();

            for (var i = 0; i < roads.Count; i++)
            {
                var len = TopoPolyLength(roads[i].pointsXZ);
                if (len < 6f || len > TopoMaxPinchStubM) continue;
                int n1 = sNode[i], n2 = eNode[i];
                if (n1 == n2 || deg[n1] < 3 || deg[n2] < 3) continue;
                TopoTryMergePinchedStub(roads, inc, nodes, eNode, i, n1, n2, blocks, blockGrid, touched, extra);
            }
            if (extra.Count == 0) return roads;
            var next = new List<RoadPolyline>(roads.Count + extra.Count);
            next.AddRange(roads);
            next.AddRange(extra);
            return next;
        }

        private static void TopoTryMergePinchedStub(
            List<RoadPolyline> roads, List<TopoAdjEdge>[] inc, List<Vector2> nodes, int[] eNode,
            int stubIdx, int n1, int n2, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid,
            HashSet<int> touched, List<RoadPolyline> extra)
        {
            var es1 = inc[n1]; var es2 = inc[n2];
            if (es1 == null || es2 == null) return;
            for (var a = 0; a < es1.Count; a++)
            for (var b = 0; b < es2.Count; b++)
            {
                var e1 = es1[a]; var e2 = es2[b];
                if (e1.RoadIdx == stubIdx || e2.RoadIdx == stubIdx || e1.RoadIdx == e2.RoadIdx) continue;
                if (touched.Contains(e1.RoadIdx) || touched.Contains(e2.RoadIdx)) continue;
                var end1 = eNode[e1.RoadIdx] == n1;
                var end2 = eNode[e2.RoadIdx] == n2;
                if (TopoTryRelocatePinchArm(roads, e1, end1, e2, end2, nodes[n1], nodes[n2], blocks, blockGrid, extra))
                { touched.Add(e1.RoadIdx); touched.Add(e2.RoadIdx); return; }
                if (TopoTryRelocatePinchArm(roads, e2, end2, e1, end1, nodes[n2], nodes[n1], blocks, blockGrid, extra))
                { touched.Add(e1.RoadIdx); touched.Add(e2.RoadIdx); return; }
            }
        }

        private static bool TopoTryRelocatePinchArm(
            List<RoadPolyline> roads, TopoAdjEdge minorE, bool minorAtEnd, TopoAdjEdge mainE, bool mainAtEnd,
            Vector2 jMinor, Vector2 jMain, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid,
            List<RoadPolyline> extra)
        {
            var minorRd = roads[minorE.RoadIdx]; var mainRd = roads[mainE.RoadIdx];
            if (TopoIsProtectedRoad(minorRd) || minorRd.widthMeters > 7f) return false;
            if (mainRd.widthMeters < minorRd.widthMeters + 1.5f && mainRd.roadClass == RoadClass.Local) return false;
            if (minorE.Length < 55f || mainE.Length < 45f) return false;

            var minorPts = new List<Vector2>(minorRd.pointsXZ);
            if (!minorAtEnd) minorPts.Reverse();
            var mainPts = new List<Vector2>(mainRd.pointsXZ);
            if (mainAtEnd) mainPts.Reverse();

            var dMinor = (TopoSampleAtFrac(minorPts, Mathf.Clamp01(1f - 32f / minorE.Length)) - jMinor).normalized;
            var dMain = (TopoSampleAtFrac(mainPts, Mathf.Clamp01(32f / mainE.Length)) - jMain).normalized;
            if (Vector2.Dot(dMinor, dMain) < 0.72f) return false;

            var clr20 = TopoDistToPolyline(TopoSampleAtFrac(minorPts, Mathf.Clamp01(1f - 20f / minorE.Length)), mainPts)
                - 0.5f * (minorRd.widthMeters + mainRd.widthMeters);
            if (clr20 > 14f) return false;

            var hw = Mathf.Max(2.5f, minorRd.widthMeters * 0.5f);
            var backDists = new[] { 46f, 54f, 38f, 62f, 32f };
            var mainTot = TopoPolyLength(mainRd.pointsXZ);
            for (var k = 0; k < backDists.Length; k++)
            {
                var bd = backDists[k];
                if (bd >= minorE.Length - 22f) continue;
                var pTurn = TopoSampleAtFrac(minorPts, Mathf.Clamp01(1f - bd / minorE.Length));
                if (!TopoProjectOnPolyline(pTurn, mainRd.pointsXZ, out var seg, out var pHit, out var along)) continue;
                if (Vector2.Distance(pHit, jMain) < 34f || along < 20f || mainTot - along < 20f) continue;
                var app = pHit - pTurn;
                if (app.magnitude < 8f || app.magnitude > 36f) continue;
                var mainTan = (mainRd.pointsXZ[seg + 1] - mainRd.pointsXZ[seg]).normalized;
                if (Mathf.Abs(Vector2.Dot(app.normalized, mainTan)) > 0.52f) continue;

                var kept = TopoTrimSpurPoints(minorPts, false, minorE.Length - (bd + 8f));
                if (kept.Count < 2) continue;
                var kEnd = kept[kept.Count - 1];
                var endTan = (kEnd - kept[kept.Count - 2]).normalized;
                var arc = TopoBuildQuadArc(kEnd, pTurn + endTan * Mathf.Min(4.5f, app.magnitude * 0.25f), pHit, 6);
                var blocked = false;
                for (var s = 0; s < arc.Count - 1; s++)
                    if (TopoHasBlockNearPoint(arc[s], hw + 2.2f, blocks, blockGrid)) { blocked = true; break; }
                if (blocked || TopoArcCrossesOther(arc, roads, minorE.RoadIdx, mainE.RoadIdx)) continue;

                kept.AddRange(arc);
                if (!minorAtEnd) kept.Reverse();
                minorRd.pointsXZ = kept;
                if (minorRd.profileY != null && minorRd.profileY.Count > 0) minorRd.profileY.Clear();
                TopoSplitRoadAtSegment(mainRd, seg, pHit, extra);
                return true;
            }
            return false;
        }

        // --- 3. Pocket zigzag pruning, collector micro-stem collapse & bulge smoothing (#4) ---
        private static List<RoadPolyline> TopoPrunePocketZigzagLinks(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            if (blocks.Count == 0) return roads;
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
                if (len < 34f || len > TopoMaxPocketZigzagM || chord < 22f || len < chord * 1.15f) continue;
                if (TopoMaxOffsetFromChord(pts) < 12f) continue;
                if (!TopoFindShortAltRoadSet(inc, removed, i, nA, nB, 4, 215f, out var altRoads)) continue;
                if (!TopoHasWiderRoad(roads, altRoads, roads[i].widthMeters + 0.5f)) continue;
                if (TopoMaxClearToSet(roads, i, altRoads) > 38f) continue;
                if (TopoHasUniquelyServedBlock(roads, removed, i, blocks, blockGrid)) continue;
                removed[i] = true; deg[nA]--; deg[nB]--; any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static List<RoadPolyline> TopoCollapseCollectorMicroStems(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            var nodes = TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            var inc = TopoBuildAdjacency(roads, nodes.Count, sNode, eNode);
            var removed = new bool[roads.Count];
            var touched = new HashSet<int>();
            var any = false;

            for (var i = 0; i < roads.Count; i++)
            {
                if (removed[i] || TopoIsProtectedRoad(roads[i]) || roads[i].widthMeters > 6.5f) continue;
                var len = TopoPolyLength(roads[i].pointsXZ);
                if (len < 6f || len > TopoMaxMicroStemM) continue;
                int nA = sNode[i], nB = eNode[i];
                if (nA == nB || deg[nA] != 3 || deg[nB] != 3 || touched.Contains(nA) || touched.Contains(nB)) continue;
                var aColl = TopoHasCollectorAtNode(roads, inc[nA], i);
                var bColl = TopoHasCollectorAtNode(roads, inc[nB], i);
                if (aColl == bColl) continue;
                int hubNode = aColl ? nA : nB, sideNode = aColl ? nB : nA;
                var hubPos = nodes[hubNode];
                var sideEs = inc[sideNode];
                var ok = true;
                for (var k = 0; k < sideEs.Count; k++)
                {
                    var oIdx = sideEs[k].RoadIdx;
                    if (oIdx == i) continue;
                    var oRd = roads[oIdx];
                    if (sideEs[k].OtherNode == hubNode || sNode[oIdx] == eNode[oIdx] || oRd.widthMeters > 6.5f || TopoPolyLength(oRd.pointsXZ) < 35f)
                    { ok = false; break; }
                    if (TopoHasBlockNearPoint(0.5f * (nodes[sideNode] + hubPos), oRd.widthMeters * 0.5f + 2f, blocks, blockGrid))
                    { ok = false; break; }
                }
                if (!ok) continue;
                removed[i] = true;
                touched.Add(hubNode); touched.Add(sideNode);
                for (var k = 0; k < sideEs.Count; k++)
                {
                    var oIdx = sideEs[k].RoadIdx;
                    if (oIdx != i) TopoReattachEndSmooth(roads[oIdx], eNode[oIdx] == sideNode, hubPos);
                }
                any = true;
            }
            return any ? TopoFilterRemoved(roads, removed) : roads;
        }

        private static bool TopoHasCollectorAtNode(List<RoadPolyline> roads, List<TopoAdjEdge> es, int skipIdx)
        {
            var cnt = 0;
            for (var k = 0; k < es.Count; k++)
                if (es[k].RoadIdx != skipIdx && (roads[es[k].RoadIdx].widthMeters >= 8.5f || roads[es[k].RoadIdx].roadClass != RoadClass.Local)) cnt++;
            return cnt >= 2;
        }

        private static void TopoSmoothCollectorBendBulges(
            List<RoadPolyline> roads, List<TopoBlockEntry> blocks, Dictionary<long, List<int>> blockGrid)
        {
            TopoClusterEndpoints(roads, out var sNode, out var eNode, out var deg);
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                if (TopoIsProtectedRoad(rd) || rd.widthMeters < 8.5f || rd.pointsXZ.Count < 5) continue;
                if (deg[sNode[i]] < 3 || deg[eNode[i]] < 3) continue;
                var len = TopoPolyLength(rd.pointsXZ);
                if (len < 22f || len > 140f) continue;
                var res = TopoResampleUniform(rd.pointsXZ, 4f);
                if (res.Count < 6 || !TopoHasCollectorBulge(res)) continue;
                var relaxed = new List<Vector2>(res);
                var hw = rd.widthMeters * 0.5f;
                for (var it = 0; it < 36; it++)
                {
                    var maxMv = 0f;
                    for (var k = 1; k < relaxed.Count - 1; k++)
                    {
                        var cand = Vector2.Lerp(relaxed[k], 0.5f * (relaxed[k - 1] + relaxed[k + 1]), 0.42f);
                        if (TopoHasBlockNearPoint(cand, hw + 1.6f, blocks, blockGrid)) continue;
                        var mv = Vector2.Distance(relaxed[k], cand);
                        if (mv > maxMv) maxMv = mv;
                        relaxed[k] = cand;
                    }
                    if (maxMv < 0.02f) break;
                }
                if (TopoCrossesOtherRoad(relaxed, roads, i)) continue;
                rd.pointsXZ = relaxed;
                if (rd.profileY != null && rd.profileY.Count > 0) rd.profileY.Clear();
            }
        }

        private static bool TopoHasCollectorBulge(List<Vector2> res)
        {
            var chord = Vector2.Distance(res[0], res[res.Count - 1]);
            if (chord < 18f) return false;
            var maxOff = TopoMaxOffsetFromChord(res);
            if (res.Count <= 12 && maxOff >= 4f) return true;
            var maxAbs = 0f; int pos = 0, neg = 0;
            for (var k = 2; k < res.Count - 2; k++)
            {
                var a = (res[k] - res[k - 2]).normalized;
                var b = (res[k + 2] - res[k]).normalized;
                var ang = Mathf.Atan2(a.x * b.y - a.y * b.x, Vector2.Dot(a, b));
                if (Mathf.Abs(ang) > maxAbs) maxAbs = Mathf.Abs(ang);
                if (ang > 0.25f) pos++; else if (ang < -0.25f) neg++;
            }
            return maxAbs >= 0.72f || (maxOff >= 8.5f && pos > 0 && neg > 0 && res.Count <= 28);
        }
    }
}
