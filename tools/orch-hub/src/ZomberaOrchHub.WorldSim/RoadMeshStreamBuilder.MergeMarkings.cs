// RoadMeshStreamBuilder.MergeMarkings.cs — Acute-junction merge lane-marking clipping,
// primary/secondary arm prioritization, height-stitched asphalt gore gap sealing, and
// single continuous solid-white island-nose channelizing tapers.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float AcuteConvergeDotMin = 0.42f; // angle < ~65 deg
        private const float MergeCenterlineEdgeClearM = 1.48f;
        private const float JunctionDashSetbackM = 1.00f;
        private const float MinInterJunctionStubLenM = 4.50f;
        private const float MinGoreTaperLenM = 1.15f;
        private const float MaxAcuteGapBridgeM = 2.35f;

        private struct MergeCenterlinePlan
        {
            public bool[] SuppressSeg;
            public float[] MinT;
            public float[] MaxT;
            public bool[] SuppressEdgeL;
            public bool[] SuppressEdgeR;
        }

        private struct AcuteStation
        {
            public Vector2 SelfPt, OppPt, OutN, SegDir;
            public float YSelf, YOpp, SignedGap, AbsDot;
            public int OppRoadIdx;
            public bool OppIsRoad, IsPrimaryTaper;
        }

        private static MergeCenterlinePlan ComputeMergeCenterlinePlan(
            RoadGeom g, RoadGeom[] geoms, List<JunctionPatch> junctions, RoadSegGrid roadGrid, RoadSidePlan sidePlan)
        {
            var n = g.Pts.Count;
            var plan = new MergeCenterlinePlan
            {
                SuppressSeg = new bool[n], MinT = new float[n], MaxT = new float[n],
                SuppressEdgeL = new bool[n], SuppressEdgeR = new bool[n]
            };
            for (var i = 0; i < n; i++) plan.MaxT[i] = 1f;

            var isTinyStub = g.StartJunc >= 0 && g.EndJunc >= 0 && g.TotalLen < MinInterJunctionStubLenM;
            for (var i = 1; i < n; i++)
            {
                if (isTinyStub) { plan.SuppressSeg[i] = true; continue; }
                EvaluateSegmentMergeClip(g, i, geoms, junctions, roadGrid, sidePlan, ref plan);
            }
            return plan;
        }

        private static void EvaluateSegmentMergeClip(
            RoadGeom g, int i, RoadGeom[] geoms, List<JunctionPatch> junctions,
            RoadSegGrid roadGrid, RoadSidePlan sidePlan, ref MergeCenterlinePlan plan)
        {
            var p0 = g.Pts[i - 1]; var p1 = g.Pts[i];
            var seg = p1 - p0;
            if (seg.sqrMagnitude < 1e-4f) return;
            var dir = seg.normalized;
            var hw = 0.5f * (g.HalfW[i - 1] + g.HalfW[i]);
            var skipP = GetSeamSkipPartner(g, 0.5f * (g.Cum[i - 1] + g.Cum[i]));

            var cL = sidePlan.ClipL[i]; var cR = sidePlan.ClipR[i];
            if (cL.HasAcute) plan.SuppressEdgeL[i] = true;
            if (cR.HasAcute) plan.SuppressEdgeR[i] = true;

            var stA = ScanMergeCenterlineConflict(g, Vector2.Lerp(p0, p1, 0.15f), dir, hw, skipP, cL, cR, geoms, junctions, roadGrid);
            var stM = ScanMergeCenterlineConflict(g, Vector2.Lerp(p0, p1, 0.50f), dir, hw, skipP, cL, cR, geoms, junctions, roadGrid);
            var stB = ScanMergeCenterlineConflict(g, Vector2.Lerp(p0, p1, 0.85f), dir, hw, skipP, cL, cR, geoms, junctions, roadGrid);
            if (stM == 1 || (stA == 1 && stB == 1)) { plan.SuppressSeg[i] = true; return; }
            if (stA == 1) plan.MinT[i] = MathF.Max(plan.MinT[i], 0.50f);
            if (stB == 1) plan.MaxT[i] = MathF.Min(plan.MaxT[i], 0.50f);

            var part = stA | stM | stB;
            if ((part & 2) != 0) ClipIntervalAtCurbNose(cL, ref plan.MinT[i], ref plan.MaxT[i]);
            if ((part & 4) != 0) ClipIntervalAtCurbNose(cR, ref plan.MinT[i], ref plan.MaxT[i]);
        }

        private static void ClipIntervalAtCurbNose(SideClipInfo clip, ref float minT, ref float maxT)
        {
            if (!clip.Emit) { maxT = 0f; return; }
            minT = MathF.Max(minT, clip.TA);
            maxT = MathF.Min(maxT, clip.TB);
        }

        // Returns 0=none, 1=full suppress, bit 2=partial clip on L, bit 4=partial clip on R
        private static int ScanMergeCenterlineConflict(
            RoadGeom g, Vector2 pt, Vector2 dir, float hw, int skipP, SideClipInfo cL, SideClipInfo cR,
            RoadGeom[] geoms, List<JunctionPatch> junctions, RoadSegGrid roadGrid)
        {
            var rightN = new Vector2(-dir.y, dir.x);
            var pad = hw + 3.0f;
            var gx0 = (int)MathF.Floor((pt.x - pad) / RoadSegGrid.CellSize);
            var gx1 = (int)MathF.Floor((pt.x + pad) / RoadSegGrid.CellSize);
            var gz0 = (int)MathF.Floor((pt.y - pad) / RoadSegGrid.CellSize);
            var gz1 = (int)MathF.Floor((pt.y + pad) / RoadSegGrid.CellSize);

            var mask = 0;
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
            {
                if (!roadGrid.Cells.TryGetValue(RoadSegGrid.Key(gx, gz), out var list)) continue;
                for (var k = 0; k < list.Count; k++)
                {
                    var res = ClassifySegCenterlineConflict(g, list[k], pt, dir, rightN, hw, skipP, cL, cR, geoms, junctions);
                    if (res == 1) return 1;
                    mask |= res;
                }
            }
            return mask;
        }

        private static int ClassifySegCenterlineConflict(
            RoadGeom g, SegEntry e, Vector2 pt, Vector2 dir, Vector2 rightN, float hw, int skipP,
            SideClipInfo cL, SideClipInfo cR, RoadGeom[] geoms, List<JunctionPatch> junctions)
        {
            if (e.RoadIdx == g.RoadIdx || e.RoadIdx == skipP) return 0;
            var ab = e.B - e.A; var l2 = ab.sqrMagnitude;
            if (l2 < 1e-4f) return 0;
            var oPt = e.A + ab * Math.Clamp(Vector2.Dot(pt - e.A, ab) / l2, 0f, 1f);
            var dCenter = Vector2.Distance(pt, oPt);
            var edgeGap = dCenter - hw - e.HalfW;
            if (edgeGap > 2.25f) return 0;

            var selfPrimary = IsPrimaryOver(g, geoms[e.RoadIdx], junctions);
            if (dCenter < e.HalfW + 0.45f && (!selfPrimary || dCenter < e.HalfW - 0.35f)) return 1;
            if (g.UseDoubleYellow || selfPrimary) return 0;
            if (MathF.Abs(Vector2.Dot(dir, ab / MathF.Sqrt(l2))) < AcuteConvergeDotMin) return 0;

            var onRight = Vector2.Dot(oPt - pt, rightN) >= 0f;
            var faceClip = onRight ? cR : cL;
            if (edgeGap < MergeCenterlineEdgeClearM || !faceClip.Emit) return 1;
            return faceClip.HasAcute ? (onRight ? 4 : 2) : 0;
        }

        private static void ApplyMergeCenterlineClip(
            RoadGeom g, int segIdx, float d0, float d1, MergeCenterlinePlan mergePlan, ref float clT0, ref float clT1)
        {
            if (mergePlan.SuppressSeg[segIdx]) { clT1 = 0f; return; }
            clT0 = MathF.Max(clT0, mergePlan.MinT[segIdx]);
            clT1 = MathF.Min(clT1, mergePlan.MaxT[segIdx]);
            var segLen = d1 - d0;
            if (g.UseDoubleYellow || segLen < 1e-4f) return;
            if (g.StartJunc >= 0) clT0 = MathF.Max(clT0, Math.Clamp((JunctionDashSetbackM - d0) / segLen, 0f, 1f));
            if (g.EndJunc >= 0) clT1 = MathF.Min(clT1, Math.Clamp((g.TotalLen - JunctionDashSetbackM - d0) / segLen, 0f, 1f));
        }

        private static bool IsPrimaryOver(RoadGeom a, RoadGeom b, List<JunctionPatch> junctions)
        {
            if (a.RoadIdx == b.RoadIdx) return false;
            if (a.UseDoubleYellow != b.UseDoubleYellow) return a.UseDoubleYellow;
            var rankA = RoadClassPriority(a.Road.roadClass); var rankB = RoadClassPriority(b.Road.roadClass);
            if (rankA != rankB) return rankA > rankB;
            if (MathF.Abs(a.BaseHalfW - b.BaseHalfW) > 0.25f) return a.BaseHalfW > b.BaseHalfW;

            var thruDiff = CompareSharedJunctionThroughAlignment(a, b, junctions);
            if (MathF.Abs(thruDiff) > 0.08f) return thruDiff > 0f;
            if (MathF.Abs(a.TotalLen - b.TotalLen) > 4.0f) return a.TotalLen > b.TotalLen;
            return a.RoadIdx < b.RoadIdx;
        }

        private static int RoadClassPriority(RoadClass cls) => cls switch
        {
            RoadClass.Highway => 3,
            RoadClass.Arterial => 2,
            _ => 1
        };

        private static float CompareSharedJunctionThroughAlignment(RoadGeom a, RoadGeom b, List<JunctionPatch> junctions)
        {
            var diff = 0f;
            if (a.StartJunc >= 0 && (a.StartJunc == b.StartJunc || a.StartJunc == b.EndJunc))
                diff += BestArmThroughDot(junctions[a.StartJunc], a.RoadIdx) - BestArmThroughDot(junctions[a.StartJunc], b.RoadIdx);
            if (a.EndJunc >= 0 && a.EndJunc != a.StartJunc && (a.EndJunc == b.StartJunc || a.EndJunc == b.EndJunc))
                diff += BestArmThroughDot(junctions[a.EndJunc], a.RoadIdx) - BestArmThroughDot(junctions[a.EndJunc], b.RoadIdx);
            return diff;
        }

        private static float BestArmThroughDot(JunctionPatch jp, int roadIdx)
        {
            if (jp == null || jp.Arms == null || jp.Arms.Count < 2) return 0f;
            var selfIdx = -1;
            for (var i = 0; i < jp.Arms.Count; i++) if (jp.Arms[i].RoadIdx == roadIdx) { selfIdx = i; break; }
            if (selfIdx < 0) return 0f;
            var selfDir = jp.Arms[selfIdx].OutDir;
            var best = -1f;
            for (var i = 0; i < jp.Arms.Count; i++)
            {
                if (i == selfIdx) continue;
                var d = -Vector2.Dot(selfDir, jp.Arms[i].OutDir);
                if (d > best) best = d;
            }
            return best;
        }

        private static void EmitRoadAcuteMergeTransitions(
            List<float> verts, RoadGeom g, RoadGeom[] geoms, List<JunctionPatch> junctions,
            RoadSegGrid roadGrid, RoadSidePlan sidePlan, RoadSidePlan[] allPlans)
        {
            EmitSideAcuteRuns(verts, g, true, sidePlan.ClipL, geoms, junctions, roadGrid, allPlans);
            EmitSideAcuteRuns(verts, g, false, sidePlan.ClipR, geoms, junctions, roadGrid, allPlans);
        }

        private static void EmitSideAcuteRuns(
            List<float> verts, RoadGeom g, bool isLeft, SideClipInfo[] clips,
            RoadGeom[] geoms, List<JunctionPatch> junctions, RoadSegGrid roadGrid, RoadSidePlan[] allPlans)
        {
            var run = new List<AcuteStation>(16);
            var startNose = false;

            void Flush(bool endNose)
            {
                if (run.Count >= 2)
                {
                    EmitStitchedAcuteGapFill(verts, run, g, geoms, junctions, startNose, endNose);
                    var tipArc = 0f;
                    var hasIsland = (startNose || endNose) && TryEmitAcuteForkSplitterIsland(
                        verts, run, startNose, endNose, g, geoms, allPlans, out tipArc);
                    if (!TryEmitPaintedGoreV(verts, run, startNose, endNose, hasIsland, tipArc))
                        EmitUnifiedGoreTaper(verts, run, startNose, endNose);
                }
                run.Clear(); startNose = false;
            }

            for (var i = 1; i < g.Pts.Count; i++)
            {
                var c = clips[i];
                if (!c.HasAcute || (c.Emit && c.CapAtA && c.CapAtB) || c.AcuteB <= c.AcuteA + 0.01f)
                { Flush(c.Emit); continue; }

                if (run.Count > 0 && c.AcuteA > 0.01f) Flush(c.Emit && c.CapAtB);
                if (run.Count == 0)
                {
                    startNose = (c.Emit && c.CapAtB) || (i > 1 && clips[i - 1].Emit);
                    run.Add(BuildAcuteStation(g, i, c.AcuteA, isLeft, geoms, junctions, roadGrid));
                }
                run.Add(BuildAcuteStation(g, i, c.AcuteB, isLeft, geoms, junctions, roadGrid));
                if (c.AcuteB < 0.99f) Flush((c.Emit && c.CapAtA) || (i + 1 < clips.Length && clips[i + 1].Emit));
            }
            Flush(false);
        }

        private static AcuteStation BuildAcuteStation(
            RoadGeom g, int segIdx, float t, bool isLeft,
            RoadGeom[] geoms, List<JunctionPatch> junctions, RoadSegGrid roadGrid)
        {
            var edges = isLeft ? g.Left : g.Right;
            var pSelf = Vector2.Lerp(edges[segIdx - 1], edges[segIdx], t);
            var s0 = g.Sections[segIdx - 1]; var s1 = g.Sections[segIdx];
            var ySelf = isLeft ? s0.YLeft + (s1.YLeft - s0.YLeft) * t : s0.YRight + (s1.YRight - s0.YRight) * t;
            var rawN = Vector2.Lerp(g.Normals[segIdx - 1], g.Normals[segIdx], t);
            var outN = (isLeft ? -rawN : rawN).normalized;
            var segDir = g.Pts[segIdx] - g.Pts[segIdx - 1];
            segDir = segDir.sqrMagnitude > 1e-5f ? segDir.normalized : Vector2.right;
            var dist = g.Cum[segIdx - 1] + (g.Cum[segIdx] - g.Cum[segIdx - 1]) * t;

            var st = new AcuteStation
            {
                SelfPt = pSelf, OppPt = pSelf, OutN = outN, SegDir = segDir,
                YSelf = ySelf, YOpp = ySelf, SignedGap = -1f, OppRoadIdx = -1
            };
            SampleOpposingSurface(g, ref st, GetSeamSkipPartner(g, dist), geoms, junctions, roadGrid);
            return st;
        }

        private static void SampleOpposingSurface(
            RoadGeom g, ref AcuteStation st, int skipP,
            RoadGeom[] geoms, List<JunctionPatch> junctions, RoadSegGrid roadGrid)
        {
            var bestIdx = FindBestOpposingRoad(g.RoadIdx, skipP, st.SelfPt, st.OutN, roadGrid);
            Vector2 rPt = st.SelfPt; float rY = st.YSelf, rGap = -1f, rDot = 0f;
            var hasRoad = bestIdx >= 0 && TryProjectOntoRoadFacingEdge(
                st.SelfPt, st.OutN, st.SegDir, geoms[bestIdx], out rPt, out rY, out rGap, out rDot);
            var hasJunc = TryFindJunctionBoundaryHit(g, st.SelfPt, st.OutN, junctions, out var jPt, out var jY, out var jGap);

            if (hasJunc && (!hasRoad || (rGap > 0.10f && jGap < rGap - 0.15f)))
            {
                st.OppPt = jPt; st.YOpp = jY; st.SignedGap = jGap; st.OppIsRoad = false;
                return;
            }
            if (!hasRoad) return;

            st.OppPt = rPt; st.YOpp = rY; st.SignedGap = rGap; st.AbsDot = rDot;
            st.OppRoadIdx = bestIdx; st.OppIsRoad = true;
            st.IsPrimaryTaper = rDot >= AcuteConvergeDotMin && IsPrimaryOver(g, geoms[bestIdx], junctions);
        }

        private static int FindBestOpposingRoad(int selfIdx, int skipP, Vector2 p, Vector2 outN, RoadSegGrid roadGrid)
        {
            var bestScore = float.MaxValue; var bestIdx = -1;
            var gx0 = (int)MathF.Floor((p.x - 8.5f) / RoadSegGrid.CellSize);
            var gx1 = (int)MathF.Floor((p.x + 8.5f) / RoadSegGrid.CellSize);
            var gz0 = (int)MathF.Floor((p.y - 8.5f) / RoadSegGrid.CellSize);
            var gz1 = (int)MathF.Floor((p.y + 8.5f) / RoadSegGrid.CellSize);

            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
            {
                if (!roadGrid.Cells.TryGetValue(RoadSegGrid.Key(gx, gz), out var list)) continue;
                for (var k = 0; k < list.Count; k++)
                {
                    var e = list[k];
                    if (e.RoadIdx == selfIdx || e.RoadIdx == skipP) continue;
                    var ab = e.B - e.A; var l2 = ab.sqrMagnitude;
                    if (l2 < 1e-4f) continue;
                    var oPt = e.A + ab * Math.Clamp(Vector2.Dot(p - e.A, ab) / l2, 0f, 1f);
                    var clr = Vector2.Distance(p, oPt) - e.HalfW;
                    if (clr > MaxAcuteForkBridgeM + 0.35f || Vector2.Dot(oPt - p, outN) < -e.HalfW * 0.65f) continue;
                    var score = MathF.Abs(clr);
                    if (score < bestScore) { bestScore = score; bestIdx = e.RoadIdx; }
                }
            }
            return bestIdx;
        }

        private static bool TryProjectOntoRoadFacingEdge(
            Vector2 pSelf, Vector2 outN, Vector2 selfDir, RoadGeom other,
            out Vector2 edgePt, out float yEdge, out float signedGap, out float absDot)
        {
            edgePt = pSelf; yEdge = 0f; signedGap = -1f; absDot = 0f;
            if (other.Suppressed || other.Pts == null || other.Pts.Count < 2) return false;
            FindClosestPolylinePoint(pSelf, other.Pts, 1, other.Pts.Count - 1, out var bestSeg, out var bestT, out var bestD2);

            var oC = Vector2.Lerp(other.Pts[bestSeg - 1], other.Pts[bestSeg], bestT);
            var oN = Vector2.Lerp(other.Normals[bestSeg - 1], other.Normals[bestSeg], bestT);
            var oDir = (other.Pts[bestSeg] - other.Pts[bestSeg - 1]).normalized;
            absDot = MathF.Abs(Vector2.Dot(selfDir, oDir));
            var useRight = Vector2.Dot(pSelf - oC, oN) >= 0f;
            var edges = useRight ? other.Right : other.Left;

            FindClosestPolylinePoint(pSelf, edges, Math.Max(1, bestSeg - 1), Math.Min(other.Pts.Count - 1, bestSeg + 1),
                out var eSeg, out var eT, out _);
            edgePt = Vector2.Lerp(edges[eSeg - 1], edges[eSeg], eT);
            var secA = other.Sections[eSeg - 1]; var secB = other.Sections[eSeg];
            yEdge = useRight ? secA.YRight + (secB.YRight - secA.YRight) * eT : secA.YLeft + (secB.YLeft - secA.YLeft) * eT;

            var oHw = other.HalfW[bestSeg - 1] + (other.HalfW[bestSeg] - other.HalfW[bestSeg - 1]) * bestT;
            var dCenter = MathF.Sqrt(bestD2);
            signedGap = dCenter < oHw ? dCenter - oHw : Vector2.Dot(edgePt - pSelf, outN);
            var maxBridge = absDot >= AcuteConvergeDotMin ? MaxAcuteForkBridgeM : MaxAcuteGapBridgeM;
            var ratioLim = absDot >= AcuteConvergeDotMin ? 1.95f : 1.55f;
            if (signedGap > 0.20f && Vector2.Distance(edgePt, pSelf) > signedGap * ratioLim + 0.40f) return false;
            return signedGap <= maxBridge;
        }

        private static void FindClosestPolylinePoint(
            Vector2 p, List<Vector2> pts, int sMin, int sMax, out int bestSeg, out float bestT, out float bestD2)
        {
            bestSeg = sMin; bestT = 0f; bestD2 = float.MaxValue;
            for (var s = sMin; s <= sMax; s++)
            {
                var ab = pts[s] - pts[s - 1]; var l2 = ab.sqrMagnitude;
                var t = l2 > 1e-5f ? Math.Clamp(Vector2.Dot(p - pts[s - 1], ab) / l2, 0f, 1f) : 0f;
                var d2 = (p - (pts[s - 1] + ab * t)).sqrMagnitude;
                if (d2 < bestD2) { bestD2 = d2; bestSeg = s; bestT = t; }
            }
        }

        private static bool TryFindJunctionBoundaryHit(
            RoadGeom g, Vector2 pSelf, Vector2 outN, List<JunctionPatch> junctions,
            out Vector2 hitPt, out float hitY, out float hitDist)
        {
            hitPt = pSelf; hitY = 0f; hitDist = MaxAcuteGapBridgeM;
            var found = false;
            for (var pass = 0; pass < 2; pass++)
            {
                var jIdx = pass == 0 ? g.StartJunc : g.EndJunc;
                if (jIdx < 0 || jIdx >= junctions.Count) continue;
                var jp = junctions[jIdx];
                if (jp.Polygon == null || jp.Polygon.Count < 3) continue;
                for (var k = 0; k < jp.Polygon.Count; k++)
                {
                    var a = jp.Polygon[k]; var b = jp.Polygon[(k + 1) % jp.Polygon.Count];
                    var ab = b - a; var l2 = ab.sqrMagnitude;
                    var pt = a + ab * (l2 > 1e-5f ? Math.Clamp(Vector2.Dot(pSelf - a, ab) / l2, 0f, 1f) : 0f);
                    var delta = pt - pSelf; var d = delta.magnitude;
                    if (d < 0.02f || d >= hitDist || Vector2.Dot(delta / d, outN) < 0.55f) continue;
                    hitDist = d; hitPt = pt; hitY = jp.EvalPlane(pt); found = true;
                }
            }
            return found;
        }

        private static void EmitStitchedAcuteGapFill(
            List<float> verts, List<AcuteStation> run, RoadGeom g, RoadGeom[] geoms,
            List<JunctionPatch> junctions, bool startAtCurbNose, bool endAtCurbNose)
        {
            for (var k = 0; k < run.Count - 1; k++)
            {
                var a = run[k]; var b = run[k + 1];
                var limA = a.OppIsRoad && a.AbsDot >= AcuteConvergeDotMin ? MaxAcuteForkBridgeM : MaxAcuteGapBridgeM;
                var limB = b.OppIsRoad && b.AbsDot >= AcuteConvergeDotMin ? MaxAcuteForkBridgeM : MaxAcuteGapBridgeM;
                if ((a.SignedGap <= 0.02f && b.SignedGap <= 0.02f) || a.SignedGap > limA || b.SignedGap > limB)
                    continue;
                var skipA = a.OppIsRoad && a.AbsDot >= AcuteConvergeDotMin && !IsPrimaryOver(g, geoms[a.OppRoadIdx], junctions);
                var skipB = b.OppIsRoad && b.AbsDot >= AcuteConvergeDotMin && !IsPrimaryOver(g, geoms[b.OppRoadIdx], junctions);
                if (skipA && skipB) continue;

                var aIn = a.SelfPt - a.OutN * 0.14f; var bIn = b.SelfPt - b.OutN * 0.14f;
                var aOut = a.SignedGap > 0.02f ? a.OppPt + a.OutN * 0.22f : a.SelfPt + a.OutN * 0.06f;
                var bOut = b.SignedGap > 0.02f ? b.OppPt + b.OutN * 0.22f : b.SelfPt + b.OutN * 0.06f;
                var yInA = a.YSelf - 0.008f; var yInB = b.YSelf - 0.008f;
                var yOutA = a.SignedGap > 0.02f ? a.YOpp - 0.010f : yInA;
                var yOutB = b.SignedGap > 0.02f ? b.YOpp - 0.010f : yInB;
                EmitQuad(verts, aIn, yInA, aOut, yOutA, bOut, yOutB, bIn, yInB, 0.21f, 0.22f, 0.25f);

                // Seal island nose wedges cleanly beneath the raised concrete bullnose without protruding behind the back cap
                if (k == 0 && startAtCurbNose && a.SignedGap > 0.08f)
                {
                    var ext = -a.SegDir * 0.22f;
                    EmitQuad(verts, aIn + ext, yInA - 0.014f, aOut + ext, yOutA - 0.014f, aOut, yOutA, aIn, yInA, 0.21f, 0.22f, 0.25f);
                }
                if (k == run.Count - 2 && endAtCurbNose && b.SignedGap > 0.08f)
                {
                    var ext = b.SegDir * 0.22f;
                    EmitQuad(verts, bIn, yInB, bOut, yOutB, bOut + ext, yOutB - 0.014f, bIn + ext, yInB - 0.014f, 0.21f, 0.22f, 0.25f);
                }
            }
        }

        private static void EmitUnifiedGoreTaper(
            List<float> verts, List<AcuteStation> run, bool startAtCurbNose, bool endAtCurbNose)
        {
            var firstPrim = -1; var lastPrim = -1;
            for (var k = 0; k < run.Count; k++)
            {
                if (!run[k].IsPrimaryTaper) continue;
                if (firstPrim < 0) firstPrim = k;
                lastPrim = k;
            }
            if (firstPrim < 0 || lastPrim <= firstPrim) return;

            var pts = new List<Vector2>(lastPrim - firstPrim + 1);
            var stIdx = new List<int>(lastPrim - firstPrim + 1);
            for (var k = firstPrim; k <= lastPrim; k++)
            {
                var s = run[k];
                var pt = s.OppIsRoad && s.SignedGap > 0.02f
                    ? 0.5f * (s.SelfPt + s.OppPt)
                    : s.SelfPt + s.OutN * (0.5f * Math.Clamp(s.SignedGap, -0.35f, 0.02f));
                if (pts.Count == 0 || (pt - pts[^1]).sqrMagnitude > 0.01f) { pts.Add(pt); stIdx.Add(k); }
            }
            if (pts.Count < 2 || PolylineLength(pts) < MinGoreTaperLenM) return;

            for (var pass = 0; pass < 2; pass++)
            for (var k = 1; k < pts.Count - 1; k++)
                pts[k] = 0.25f * pts[k - 1] + 0.50f * pts[k] + 0.25f * pts[k + 1];

            if (startAtCurbNose && firstPrim == 0) pts[0] += (pts[0] - pts[1]).normalized * 0.40f;
            if (endAtCurbNose && lastPrim == run.Count - 1) pts[^1] += (pts[^1] - pts[^2]).normalized * 0.40f;

            var miters = ComputeClampedMiterOffsets(pts);
            const float halfW = 0.095f;
            for (var k = 0; k < pts.Count - 1; k++)
            {
                var off0 = miters[k] * halfW; var off1 = miters[k + 1] * halfW;
                var p0L = pts[k] - off0; var p0R = pts[k] + off0;
                var p1L = pts[k + 1] - off1; var p1R = pts[k + 1] + off1;
                var sA = run[stIdx[k]]; var sB = run[stIdx[k + 1]];
                EmitQuad(verts, p0L, EvalTaperSurfaceY(sA, p0L), p0R, EvalTaperSurfaceY(sA, p0R),
                    p1R, EvalTaperSurfaceY(sB, p1R), p1L, EvalTaperSurfaceY(sB, p1L), 0.89f, 0.90f, 0.91f);
            }
        }

        private static float EvalTaperSurfaceY(AcuteStation s, Vector2 pt)
        {
            const float lift = 0.038f;
            var across = s.OppPt - s.SelfPt;
            var len2 = across.sqrMagnitude;
            if (!s.OppIsRoad || s.SignedGap <= 0.08f || len2 < 0.04f)
                return MathF.Max(s.YSelf, s.YOpp) + lift;
            var u = Math.Clamp(Vector2.Dot(pt - s.SelfPt, across) / len2, 0f, 1f);
            var yInterp = s.YSelf + (s.YOpp - s.YSelf) * u;
            return (s.SignedGap < 0.22f ? MathF.Max(yInterp, MathF.Max(s.YSelf, s.YOpp)) : yInterp) + lift;
        }
    }
}
