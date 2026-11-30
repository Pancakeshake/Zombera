// RoadNetworkConditioner.Cleanup.cs — Dead-end spur pruning (building-aware) and
// arc-length-aware sharp corner rounding so mountain switchbacks and urban bends
// curve smoothly without 90-degree square kinks or buildingless acute micro-spurs.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadNetworkConditioner
    {
        private static List<RoadPolyline> PruneShortDeadEndStubs(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings, float maxStubLenM)
        {
            var bGrid = BuildBuildingGrid(buildings);
            var cur = roads;
            for (var pass = 0; pass < 3; pass++)
            {
                var clusters = BuildEndpointClusters(cur, 1.8f, out var sNode, out var eNode);
                var next = new List<RoadPolyline>(cur.Count);
                for (var i = 0; i < cur.Count; i++)
                {
                    var rd = cur[i]; var d0 = clusters[sNode[i]].Deg; var d1 = clusters[eNode[i]].Deg;
                    var len = TotalLength(rd.pointsXZ);
                    var canPruneClass = rd.roadClass != RoadClass.Highway && rd.roadClass != RoadClass.Arterial;
                    var isDangling = canPruneClass && ((d0 == 1 && d1 >= 3) || (d1 == 1 && d0 >= 3)) && len <= maxStubLenM;
                    var hasBldg = isDangling && len > 14.5f
                        && HasFrontingBuildingOnDeadSpur(rd.pointsXZ, d0 == 1, MathF.Max(2.4f, rd.widthMeters * 0.5f), bGrid);
                    var isStub = (isDangling && !hasBldg) || (canPruneClass && d0 == 1 && d1 == 1 && len <= 28.0f);
                    if (!isStub) next.Add(rd);
                }
                if (next.Count == cur.Count || next.Count == 0) break;
                cur = next;
            }
            return cur;
        }

        private static Dictionary<long, List<WorldSimBuildingMeta>> BuildBuildingGrid(List<WorldSimBuildingMeta> buildings)
        {
            var grid = new Dictionary<long, List<WorldSimBuildingMeta>>(buildings?.Count ?? 0);
            if (buildings == null) return grid;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var k = CellKey((int)MathF.Floor(b.X / 32f), (int)MathF.Floor(b.Z / 32f));
                if (!grid.TryGetValue(k, out var list)) { list = new List<WorldSimBuildingMeta>(4); grid[k] = list; }
                list.Add(b);
            }
            return grid;
        }

        private static bool HasFrontingBuildingOnDeadSpur(
            List<Vector2> pts, bool deadAtStart, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (bGrid.Count == 0 || pts.Count < 2) return false;
            var total = TotalLength(pts);
            var juncSkip = MathF.Min(total * 0.35f, 8.0f);
            var acc = 0f;
            for (var i = 0; i < pts.Count; i++)
            {
                if (i > 0) acc += Vector2.Distance(pts[i - 1], pts[i]);
                var distFromJunc = deadAtStart ? (total - acc) : acc;
                if (distFromJunc >= juncSkip && HasBuildingNearPoint(pts[i], hw, bGrid, 6.5f)) return true;
            }
            return false;
        }

        private static bool HasBuildingAlongPolyline(
            List<Vector2> pts, int i0, int i1, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float marginM)
        {
            if (bGrid.Count == 0) return false;
            for (var i = i0; i <= i1 && i < pts.Count; i++)
                if (HasBuildingNearPoint(pts[i], hw, bGrid, marginM)) return true;
            return false;
        }

        private static List<RoadPolyline> FinalizeBuildingClearanceAndSpurs(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (buildings == null || buildings.Count == 0) return roads;
            PushClearOfBuildings(roads, buildings);
            roads = SplitMidSpanCrossings(roads);
            roads = RemoveDuplicateAndLoopEdges(roads, buildings);
            roads = PruneUnservedDeadEndSpurs(roads, buildings);
            roads = MergeSameClassDeg2Chains(roads);
            return roads;
        }

        private static bool HasBuildingNearPoint(
            Vector2 p, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid, float marginM)
        {
            if (bGrid.Count == 0) return false;
            var gx = (int)MathF.Floor(p.x / 32f); var gz = (int)MathF.Floor(p.y / 32f);
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
                if (bGrid.TryGetValue(CellKey(gx + ox, gz + oz), out var list))
                    for (var k = 0; k < list.Count; k++)
                    {
                        var b = list[k];
                        var lim = hw + MathF.Max(b.Width, b.Depth) * 0.5f + marginM;
                        var dx = p.x - b.X; var dz = p.y - b.Z;
                        if (dx * dx + dz * dz <= lim * lim) return true;
                    }
            return false;
        }

        private static List<RoadPolyline> SmoothSharpKinks(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            var bGrid = BuildBuildingGrid(buildings);
            for (var i = 0; i < roads.Count; i++)
            {
                var hw = MathF.Max(2.4f, roads[i].widthMeters * 0.5f);
                roads[i].pointsXZ = RoundPolylineSharpCorners(roads[i].pointsXZ, hw, bGrid);
            }
            return roads;
        }

        private static List<Vector2> RoundPolylineSharpCorners(
            List<Vector2> src, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (src == null || src.Count < 3) return src;
            var n = src.Count;
            var cum = new float[n];
            for (var i = 1; i < n; i++) cum[i] = cum[i - 1] + Vector2.Distance(src[i - 1], src[i]);
            var totalLen = cum[^1];
            if (totalLen < 12f) return src;

            var dst = new List<Vector2>(n + 12) { src[0] };
            var dstS = new List<float>(n + 12) { 0f };
            var lastArcEndS = 0f;
            for (var p = 1; p < n - 1; p++)
            {
                if (cum[p] <= lastArcEndS + 0.15f) continue;
                if (!TryDetectSharpCorner(src, cum, p, totalLen, lastArcEndS, hw, bGrid, out var sIn, out var sOut, out var pIn, out var pOut))
                {
                    if ((src[p] - dst[^1]).sqrMagnitude > 0.04f) { dst.Add(src[p]); dstS.Add(cum[p]); }
                    continue;
                }
                while (dst.Count > 1 && dstS[^1] >= sIn - 0.15f)
                {
                    dst.RemoveAt(dst.Count - 1);
                    dstS.RemoveAt(dstS.Count - 1);
                }
                EmitCircularFilletArc(dst, dstS, pIn, src[p], pOut, sIn, sOut);
                lastArcEndS = sOut;
            }
            if ((src[^1] - dst[^1]).sqrMagnitude > 0.04f) { dst.Add(src[^1]); dstS.Add(totalLen); }
            else dst[^1] = src[^1];
            return dst;
        }

        private static bool TryDetectSharpCorner(
            List<Vector2> src, float[] cum, int p, float totalLen, float cursorS, float hw,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid,
            out float sIn, out float sOut, out Vector2 pIn, out Vector2 pOut)
        {
            sIn = sOut = 0f; pIn = pOut = default;
            var d0 = src[p] - src[p - 1]; var d1 = src[p + 1] - src[p];
            if (d0.sqrMagnitude < 0.04f || d1.sqrMagnitude < 0.04f) return false;
            var u = d0.normalized; var v = d1.normalized;
            var dot = Math.Clamp(Vector2.Dot(u, v), -1f, 1f);
            if (dot >= 0.88f) return false;

            var turnRad = MathF.Acos(dot);
            var endGuard = turnRad > 0.78f ? 3.0f : 4.0f;
            var sCorner = cum[p];
            if (sCorner < endGuard + 2.2f || totalLen - sCorner < endGuard + 2.2f) return false;

            var backLim = MeasureStraightReach(src, cum, p, -1, u, MathF.Max(endGuard, cursorS));
            var fwdLim = MeasureStraightReach(src, cum, p, 1, v, totalLen - endGuard);
            var halfTurn = MathF.Min(turnRad, 2.27f) * 0.5f;
            var isOpenSharp = turnRad > 0.61f && !HasBuildingNearPoint(src[p], hw, bGrid, 5.5f);
            var desired = isOpenSharp
                ? Math.Clamp((hw + 5.5f) * MathF.Tan(halfTurn), 3.0f, 16.5f)
                : Math.Clamp((hw + 3.8f) * MathF.Tan(halfTurn), 2.6f, 12.5f);
            var cut = MathF.Min(desired, MathF.Min(backLim, fwdLim));
            if (cut < 2.2f) return false;

            var cornerHadBldg = HasBuildingNearPoint(src[p], hw, bGrid, 1.0f);
            for (var attempt = 0; attempt < 4; attempt++)
            {
                sIn = sCorner - cut; sOut = sCorner + cut;
                pIn = SamplePolylineDist(src, cum, sIn);
                pOut = SamplePolylineDist(src, cum, sOut);
                if (cornerHadBldg || IsArcClearOfBuildings(pIn, src[p], pOut, hw, bGrid)) return true;
                cut *= 0.65f;
                if (cut < 2.2f) return false;
            }
            return false;
        }

        private static float MeasureStraightReach(
            List<Vector2> src, float[] cum, int cornerIdx, int step, Vector2 refDir, float stopS)
        {
            var sCorner = cum[cornerIdx];
            var cur = cornerIdx;
            while (true)
            {
                var next = cur + step;
                if (next < 0 || next >= src.Count) break;
                var seg = step < 0 ? (src[cur] - src[next]) : (src[next] - src[cur]);
                if (seg.sqrMagnitude > 0.04f && Vector2.Dot(seg.normalized, refDir) < 0.92f) break;
                cur = next;
                if ((step < 0 && cum[cur] <= stopS) || (step > 0 && cum[cur] >= stopS)) break;
            }
            var rawReach = step < 0 ? (sCorner - MathF.Max(cum[cur], stopS)) : (MathF.Min(cum[cur], stopS) - sCorner);
            var hitsStop = (step < 0 && (cur == 0 || cum[cur] <= stopS + 0.05f))
                || (step > 0 && (cur == src.Count - 1 || cum[cur] >= stopS - 0.05f));
            return MathF.Max(0f, hitsStop ? rawReach : rawReach * 0.48f);
        }

        private static bool TryBuildCircularArc(
            Vector2 pIn, Vector2 ctrl, Vector2 pOut, out Vector2 center, out float r0, out float r1, out float startAng, out float sweep)
        {
            center = default; r0 = 0f; r1 = 0f; startAng = 0f; sweep = 0f;
            var dIn = ctrl - pIn; var dOut = pOut - ctrl;
            var lenIn = dIn.magnitude; var lenOut = dOut.magnitude;
            if (lenIn < 0.4f || lenOut < 0.4f) return false;
            var u = dIn / lenIn; var v = dOut / lenOut;
            var cross = u.x * v.y - u.y * v.x;
            if (MathF.Abs(cross) < 0.08f) return false;
            var turnRad = MathF.Acos(Math.Clamp(Vector2.Dot(u, v), -1f, 1f));
            var tanHalf = MathF.Tan(turnRad * 0.5f);
            if (tanHalf < 0.06f) return false;

            var arm = 0.5f * (lenIn + lenOut);
            var estR = arm / tanHalf;
            var inN = cross > 0f ? new Vector2(-u.y, u.x) : new Vector2(u.y, -u.x);
            var outN = cross > 0f ? new Vector2(-v.y, v.x) : new Vector2(v.y, -v.x);
            center = 0.5f * ((pIn + inN * estR) + (pOut + outN * estR));
            var v0 = pIn - center; var v1 = pOut - center;
            r0 = v0.magnitude; r1 = v1.magnitude;
            if (r0 < 0.5f || r1 < 0.5f) return false;
            startAng = MathF.Atan2(v0.y, v0.x);
            var endAng = MathF.Atan2(v1.y, v1.x);
            sweep = endAng - startAng;
            while (sweep > MathF.PI) sweep -= MathF.PI * 2f;
            while (sweep < -MathF.PI) sweep += MathF.PI * 2f;
            if (cross * sweep < 0f) sweep += cross > 0f ? MathF.PI * 2f : -MathF.PI * 2f;
            return MathF.Abs(sweep) <= MathF.PI * 1.15f;
        }

        private static Vector2 EvalFilletPoint(
            Vector2 pIn, Vector2 ctrl, Vector2 pOut, bool isArc, Vector2 center, float r0, float r1, float startAng, float sweep, float t)
        {
            if (t <= 0f) return pIn;
            if (t >= 1f) return pOut;
            if (isArc)
            {
                var ang = startAng + sweep * t;
                var rad = r0 + (r1 - r0) * t;
                return center + new Vector2(MathF.Cos(ang), MathF.Sin(ang)) * rad;
            }
            var inv = 1f - t;
            return inv * inv * pIn + 2f * inv * t * ctrl + t * t * pOut;
        }

        private static bool IsArcClearOfBuildings(
            Vector2 pIn, Vector2 ctrl, Vector2 pOut, float hw, Dictionary<long, List<WorldSimBuildingMeta>> bGrid)
        {
            if (bGrid.Count == 0) return true;
            var isArc = TryBuildCircularArc(pIn, ctrl, pOut, out var ctr, out var r0, out var r1, out var a0, out var sw);
            for (var k = 1; k <= 5; k++)
            {
                var pt = EvalFilletPoint(pIn, ctrl, pOut, isArc, ctr, r0, r1, a0, sw, k / 6f);
                if (HasBuildingNearPoint(pt, hw, bGrid, 1.0f)) return false;
            }
            return true;
        }

        private static void EmitCircularFilletArc(
            List<Vector2> dst, List<float> dstS, Vector2 pIn, Vector2 ctrl, Vector2 pOut, float sIn, float sOut)
        {
            var isArc = TryBuildCircularArc(pIn, ctrl, pOut, out var ctr, out var r0, out var r1, out var a0, out var sw);
            var arcLen = isArc ? 0.5f * (r0 + r1) * MathF.Abs(sw) : (sOut - sIn);
            var steps = Math.Clamp((int)MathF.Ceiling(arcLen / 1.9f), 5, 14);
            for (var k = 0; k <= steps; k++)
            {
                var t = (float)k / steps;
                var pt = EvalFilletPoint(pIn, ctrl, pOut, isArc, ctr, r0, r1, a0, sw, t);
                if ((pt - dst[^1]).sqrMagnitude > 0.04f)
                {
                    dst.Add(pt);
                    dstS.Add(sIn + (sOut - sIn) * t);
                }
            }
        }

        private static void FairOpenCurves(List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings)
        {
            if (roads == null || roads.Count == 0) return;
            var candidates = new List<int>(roads.Count / 4);
            for (var r = 0; r < roads.Count; r++)
                if (roads[r].pointsXZ != null && roads[r].pointsXZ.Count >= 7 && HasBendWorthFairing(roads[r].pointsXZ))
                    candidates.Add(r);
            if (candidates.Count == 0) return;

            var bGrid = BuildBuildingGrid(buildings);
            var roadPtGrid = BuildRoadVertexGrid(roads);
            for (var c = 0; c < candidates.Count; c++)
                FairSingleOpenCurve(roads[candidates[c]], candidates[c], bGrid, roadPtGrid);
        }

        private static Dictionary<long, List<(Vector2 Pt, int RoadIdx, float HalfW)>> BuildRoadVertexGrid(List<RoadPolyline> roads)
        {
            var grid = new Dictionary<long, List<(Vector2, int, float)>>(roads.Count * 2);
            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r].pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                var hw = MathF.Max(2.4f, roads[r].widthMeters * 0.5f);
                for (var i = 0; i < pts.Count; i += 3)
                    AddGridPt(grid, pts[i], r, hw);
                if ((pts.Count - 1) % 3 != 0) AddGridPt(grid, pts[^1], r, hw);
            }
            return grid;
        }

        private static void AddGridPt(
            Dictionary<long, List<(Vector2 Pt, int RoadIdx, float HalfW)>> grid, Vector2 p, int roadIdx, float hw)
        {
            var k = CellKey((int)MathF.Floor(p.x / 24f), (int)MathF.Floor(p.y / 24f));
            if (!grid.TryGetValue(k, out var list)) { list = new List<(Vector2, int, float)>(8); grid[k] = list; }
            list.Add((p, roadIdx, hw));
        }

        private static bool IsNearOtherRoadVertex(
            Vector2 p, int selfRoad, float selfHw, float marginM,
            Dictionary<long, List<(Vector2 Pt, int RoadIdx, float HalfW)>> grid)
        {
            var gx = (int)MathF.Floor(p.x / 24f); var gz = (int)MathF.Floor(p.y / 24f);
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
                if (grid.TryGetValue(CellKey(gx + ox, gz + oz), out var list))
                    for (var k = 0; k < list.Count; k++)
                    {
                        var e = list[k];
                        if (e.RoadIdx == selfRoad) continue;
                        var lim = selfHw + e.HalfW + marginM;
                        var dx = p.x - e.Pt.x; var dz = p.y - e.Pt.y;
                        if (dx * dx + dz * dz < lim * lim) return true;
                    }
            return false;
        }

        private static void FairSingleOpenCurve(
            RoadPolyline rd, int roadIdx, Dictionary<long, List<WorldSimBuildingMeta>> bGrid,
            Dictionary<long, List<(Vector2 Pt, int RoadIdx, float HalfW)>> roadPtGrid)
        {
            var pts = rd.pointsXZ;
            var n = pts.Count;
            var cum = new float[n];
            for (var i = 1; i < n; i++) cum[i] = cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
            var totalLen = cum[^1];
            if (totalLen < 22f) return;

            var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
            var maxShift = MathF.Min(1.85f, hw * 0.45f);
            var freeW = ComputeFairingWeights(pts, cum, totalLen, roadIdx, hw, maxShift, bGrid, roadPtGrid);
            if (freeW.Length == 0) return;

            var orig = pts.ToArray();
            var next = new Vector2[n];
            for (var pass = 0; pass < 16; pass++)
                RunFairingPass(pts, orig, freeW, next, maxShift);
            ResubdivideStretchedSegments(pts, MaxSegmentLenM);
        }

        private static float[] ComputeFairingWeights(
            List<Vector2> pts, float[] cum, float totalLen, int roadIdx, float hw, float maxShift,
            Dictionary<long, List<WorldSimBuildingMeta>> bGrid,
            Dictionary<long, List<(Vector2 Pt, int RoadIdx, float HalfW)>> roadPtGrid)
        {
            var n = pts.Count;
            var freeW = new float[n];
            var anyFree = false;
            for (var i = 0; i < n; i++)
            {
                var endDist = MathF.Min(cum[i], totalLen - cum[i]);
                if (endDist < 7.5f || HasBuildingNearPoint(pts[i], hw, bGrid, maxShift + 2.2f)
                    || IsNearOtherRoadVertex(pts[i], roadIdx, hw, maxShift + 7.0f, roadPtGrid))
                    continue;
                freeW[i] = Math.Clamp((endDist - 7.5f) / 6.0f, 0f, 1f);
                if (freeW[i] > 0.01f) anyFree = true;
            }
            if (!anyFree) return Array.Empty<float>();
            // Exact 5-step C1 quadratic displacement envelope off every pinned vertex (zero hinge kinks)
            for (var i = 1; i < n; i++) freeW[i] = MathF.Min(freeW[i], freeW[i - 1] + 0.20f);
            for (var i = n - 2; i >= 0; i--) freeW[i] = MathF.Min(freeW[i], freeW[i + 1] + 0.20f);
            return freeW;
        }

        private static void RunFairingPass(List<Vector2> pts, Vector2[] orig, float[] freeW, Vector2[] next, float maxShift)
        {
            var n = pts.Count;
            next[0] = pts[0]; next[n - 1] = pts[n - 1];
            for (var i = 1; i < n - 1; i++)
            {
                var w = freeW[i];
                if (w <= 0.01f) { next[i] = pts[i]; continue; }
                var avg = 0.25f * pts[i - 1] + 0.50f * pts[i] + 0.25f * pts[i + 1];
                var cand = Vector2.Lerp(pts[i], avg, 0.65f);
                var lim = maxShift * w * w;
                var delta = cand - orig[i];
                var d2 = delta.sqrMagnitude;
                next[i] = d2 <= lim * lim ? cand : orig[i] + delta * (lim / MathF.Sqrt(d2));
            }
            for (var i = 1; i < n - 1; i++) pts[i] = next[i];
        }

        private static void ResubdivideStretchedSegments(List<Vector2> pts, float maxStepM)
        {
            var need = false;
            for (var i = 1; i < pts.Count; i++)
                if (Vector2.Distance(pts[i - 1], pts[i]) > maxStepM) { need = true; break; }
            if (!need) return;
            var res = new List<Vector2>(pts.Count + 8) { pts[0] };
            for (var i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1]; var b = pts[i];
                var d = Vector2.Distance(a, b);
                var steps = Math.Max(1, (int)MathF.Ceiling(d / maxStepM));
                for (var s = 1; s <= steps; s++) res.Add(Vector2.Lerp(a, b, (float)s / steps));
            }
            pts.Clear();
            pts.AddRange(res);
        }

        private static bool HasBendWorthFairing(List<Vector2> pts)
        {
            for (var i = 1; i < pts.Count - 1; i++)
            {
                var d0 = pts[i] - pts[i - 1]; var d1 = pts[i + 1] - pts[i];
                if (d0.sqrMagnitude > 0.04f && d1.sqrMagnitude > 0.04f && Vector2.Dot(d0.normalized, d1.normalized) < 0.985f)
                    return true;
            }
            return false;
        }

        private static Vector2 SamplePolylineDist(List<Vector2> pts, float[] cum, float dist)
        {
            var d = Math.Clamp(dist, 0f, cum[^1]);
            for (var i = 1; i < pts.Count; i++)
            {
                if (d > cum[i] && i < pts.Count - 1) continue;
                var t = Math.Clamp((d - cum[i - 1]) / MathF.Max(1e-5f, cum[i] - cum[i - 1]), 0f, 1f);
                return Vector2.Lerp(pts[i - 1], pts[i], t);
            }
            return pts[^1];
        }
    }
}
