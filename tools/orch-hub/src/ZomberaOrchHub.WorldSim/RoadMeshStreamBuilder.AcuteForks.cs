// RoadMeshStreamBuilder.AcuteForks.cs — Acute-fork (<58 deg) sidewalk bullnose trimming,
// unified C1-tangent rounded concrete divider bullnose caps, and painted white V-gore markings.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float AcuteForkCosMin = 0.53f; // angle < ~58 deg
        private const float MinAcuteDividerGapM = 5.35f; // trim median once grass narrows below ~0.9m
        private const float MaxAcuteForkTrimReachM = 28.0f;
        private const float MaxAcuteForkBridgeM = 6.40f;
        private const float MinAcuteBullnoseSpanM = 1.40f;
        private const float TargetIslandNoseWidthM = 2.40f; // ~1.85m clear concrete width before broad rounded curb nose
        private const float MaxSplitterBodyLenM = 1.25f;
        private const float MinGoreChevronWidthM = 0.98f;
        private const float GoreEdgeInsetM = 0.24f;
        private const float GoreChevronPitchM = 1.45f;

        private readonly record struct AcuteForkSideSpec(int StartPartner, int EndPartner)
        {
            public bool Any => StartPartner >= 0 || EndPartner >= 0;
        }

        private static bool IsAcuteJunctionFillet(JunctionArmInfo armA, JunctionArmInfo armB) =>
            Vector2.Dot(armA.OutDir, armB.OutDir) >= AcuteForkCosMin;

        private static void ResolveRoadAcuteForkSides(
            RoadGeom g, List<JunctionPatch> junctions, out AcuteForkSideSpec leftSpec, out AcuteForkSideSpec rightSpec)
        {
            int startL = -1, startR = -1, endL = -1, endR = -1;
            ScanJunctionAcutePartners(g, g.StartJunc, false, junctions, ref startL, ref startR);
            ScanJunctionAcutePartners(g, g.EndJunc, true, junctions, ref endL, ref endR);
            leftSpec = new AcuteForkSideSpec(startL, endL); rightSpec = new AcuteForkSideSpec(startR, endR);
        }

        private static void ScanJunctionAcutePartners(
            RoadGeom g, int juncIdx, bool atEnd, List<JunctionPatch> junctions, ref int leftPartner, ref int rightPartner)
        {
            if (juncIdx < 0 || juncIdx >= junctions.Count) return;
            var jp = junctions[juncIdx];
            if (jp?.Arms == null || jp.Arms.Count < 2) return;
            var selfArmIdx = -1;
            for (var i = 0; i < jp.Arms.Count; i++)
                if (jp.Arms[i].RoadIdx == g.RoadIdx && jp.Arms[i].AtEnd == atEnd) { selfArmIdx = i; break; }
            if (selfArmIdx < 0) return;

            var selfArm = jp.Arms[selfArmIdx];
            var idx = atEnd ? g.Pts.Count - 1 : 0;
            Vector2 leftDir = (-g.Normals[idx]).normalized, rightDir = g.Normals[idx].normalized;
            float bestDotL = AcuteForkCosMin, bestDotR = AcuteForkCosMin;
            for (var i = 0; i < jp.Arms.Count; i++)
            {
                if (i == selfArmIdx) continue;
                var other = jp.Arms[i];
                if (other.RoadIdx == g.RoadIdx) continue;
                var dot = Vector2.Dot(selfArm.OutDir, other.OutDir);
                if (dot < AcuteForkCosMin) continue;
                var lateral = other.OutDir - selfArm.OutDir * dot;
                if (Vector2.Dot(lateral, leftDir) > 0f && dot >= bestDotL) { bestDotL = dot; leftPartner = other.RoadIdx; }
                else if (Vector2.Dot(lateral, rightDir) > 0f && dot >= bestDotR) { bestDotR = dot; rightPartner = other.RoadIdx; }
            }
        }

        private static bool IsInAcuteForkTrimZone(
            Vector2 edgePt, float distAlong, float totalLen, AcuteForkSideSpec spec, RoadSegGrid grid) =>
            spec.Any
            && ((spec.StartPartner >= 0 && distAlong <= MaxAcuteForkTrimReachM
                 && ClearanceToSpecificRoadEdge(edgePt, spec.StartPartner, grid) < MinAcuteDividerGapM)
             || (spec.EndPartner >= 0 && totalLen - distAlong <= MaxAcuteForkTrimReachM
                 && ClearanceToSpecificRoadEdge(edgePt, spec.EndPartner, grid) < MinAcuteDividerGapM));

        private static float ClearanceToSpecificRoadEdge(Vector2 p, int targetRoadIdx, RoadSegGrid grid)
        {
            var minClear = 999f;
            int gx0 = (int)MathF.Floor((p.x - 8f) / RoadSegGrid.CellSize), gx1 = (int)MathF.Floor((p.x + 8f) / RoadSegGrid.CellSize);
            int gz0 = (int)MathF.Floor((p.y - 8f) / RoadSegGrid.CellSize), gz1 = (int)MathF.Floor((p.y + 8f) / RoadSegGrid.CellSize);
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
            {
                if (!grid.Cells.TryGetValue(RoadSegGrid.Key(gx, gz), out var list)) continue;
                for (var i = 0; i < list.Count; i++)
                {
                    var e = list[i];
                    if (e.RoadIdx != targetRoadIdx) continue;
                    var ab = e.B - e.A; var l2 = ab.sqrMagnitude;
                    var t = l2 > 1e-5f ? Math.Clamp(Vector2.Dot(p - e.A, ab) / l2, 0f, 1f) : 0f;
                    var clear = Vector2.Distance(p, e.A + ab * t) - e.HalfW;
                    if (clear < minClear) minClear = clear;
                }
            }
            return minClear;
        }

        private static bool TryEmitAcuteForkSplitterIsland(
            List<float> verts, List<AcuteStation> run, bool startNose, bool endNose,
            RoadGeom g, RoadGeom[] geoms, RoadSidePlan[] allPlans, out float tipArcDist)
        {
            tipArcDist = 0f;
            var ordered = BuildOrderedPrimaryForkRun(run, startNose, endNose);
            if (ordered.Count < 2 || ordered[0].SignedGap < MinAcuteBullnoseSpanM || ordered[0].SignedGap > MaxAcuteForkBridgeM + 0.65f)
                return false;

            var totalLen = MeasureStationSpineLen(ordered);
            var goreReserve = MathF.Min(totalLen * 0.62f, MathF.Max(4.20f, totalLen * 0.55f));
            var maxBodyLen = MathF.Min(MaxSplitterBodyLenM, MathF.Max(0.55f, totalLen - goreReserve));
            var body = CollectSplitterBodyStations(ordered, maxBodyLen);
            if (body.Count < 1) return false;

            var oppIdx = ordered[0].OppRoadIdx;
            var oppG = oppIdx >= 0 && oppIdx < geoms.Length ? geoms[oppIdx] : null;
            var liftA = g.HasSidewalk ? CurbLipHeightM : 0.03f;
            var liftB = (oppG?.HasSidewalk ?? g.HasSidewalk) ? CurbLipHeightM : 0.03f;
            var spineFwd = ComputeSpineDir(ordered[0], ordered[1]);

            var bridged = EmitOpposingBackSeamBridge(verts, body[0], spineFwd, oppG, allPlans, liftA, liftB, out var backOpp, out var backYOpp);
            var backSt = body[0];
            if (bridged) { backSt.OppPt = backOpp; backSt.YOpp = backYOpp; }
            EmitSplitterBackCap(verts, backSt, -spineFwd, liftA, liftB);
            EmitSplitterBodySpans(verts, body, liftA, liftB);
            var tipFwd = body.Count >= 2 ? ComputeSpineDir(body[^2], body[^1]) : spineFwd;
            var sinAlpha = body.Count >= 2 ? EstimateTaperSinAlpha(body[^2], body[^1]) : 0.22f;
            var noseReach = EmitRoundedSplitterNose(verts, body[^1], tipFwd, sinAlpha, liftA, liftB);
            tipArcDist = MeasureStationSpineLen(body) + noseReach;
            return true;
        }

        private static float EstimateTaperSinAlpha(AcuteStation prev, AcuteStation tip)
        {
            var step = Vector2.Distance(0.5f * (prev.SelfPt + prev.OppPt), 0.5f * (tip.SelfPt + tip.OppPt));
            if (step < 0.25f) return 0.22f;
            var dw = Vector2.Distance(prev.SelfPt, prev.OppPt) - Vector2.Distance(tip.SelfPt, tip.OppPt);
            return Math.Clamp(dw / (2f * step), 0.08f, 0.44f);
        }

        private static List<AcuteStation> BuildOrderedPrimaryForkRun(List<AcuteStation> run, bool startNose, bool endNose)
        {
            var rev = (endNose && !startNose) || (!startNose && !endNose && run[^1].SignedGap > run[0].SignedGap);
            var list = new List<AcuteStation>(run.Count);
            for (var k = 0; k < run.Count; k++)
            {
                var st = run[rev ? (run.Count - 1 - k) : k];
                if (!st.OppIsRoad || !st.IsPrimaryTaper)
                {
                    if (list.Count > 0) break;
                    continue;
                }
                list.Add(st);
            }
            return list;
        }

        private static float MeasureStationSpineLen(List<AcuteStation> sts)
        {
            var sum = 0f;
            for (var k = 1; k < sts.Count; k++)
                sum += Vector2.Distance(0.5f * (sts[k - 1].SelfPt + sts[k - 1].OppPt), 0.5f * (sts[k].SelfPt + sts[k].OppPt));
            return sum;
        }

        private static Vector2 ComputeSpineDir(AcuteStation a, AcuteStation b)
        {
            var d = 0.5f * (b.SelfPt + b.OppPt) - 0.5f * (a.SelfPt + a.OppPt);
            if (d.sqrMagnitude > 1e-4f) return d.normalized;
            return a.SegDir.sqrMagnitude > 1e-4f ? a.SegDir : Vector2.right;
        }

        private static List<AcuteStation> CollectSplitterBodyStations(List<AcuteStation> ordered, float maxBodyLen)
        {
            var body = new List<AcuteStation>(ordered.Count + 1) { ordered[0] };
            if (Vector2.Distance(ordered[0].SelfPt, ordered[0].OppPt) <= TargetIslandNoseWidthM + 0.15f)
                return body;

            var acc = 0f;
            for (var k = 1; k < ordered.Count; k++)
            {
                var prev = ordered[k - 1]; var cur = ordered[k];
                var step = Vector2.Distance(0.5f * (prev.SelfPt + prev.OppPt), 0.5f * (cur.SelfPt + cur.OppPt));
                var wPrev = Vector2.Distance(prev.SelfPt, prev.OppPt);
                var wCur = Vector2.Distance(cur.SelfPt, cur.OppPt);
                var hitLen = acc + step >= maxBodyLen;
                var hitW = wCur <= TargetIslandNoseWidthM;
                if (hitLen || hitW)
                {
                    var tLen = hitLen && step > 1e-4f ? Math.Clamp((maxBodyLen - acc) / step, 0f, 1f) : 1f;
                    var tW = hitW && wPrev > wCur + 1e-4f ? Math.Clamp((wPrev - TargetIslandNoseWidthM) / (wPrev - wCur), 0f, 1f) : 1f;
                    var t = MathF.Min(tLen, tW);
                    var cut = LerpAcuteStation(prev, cur, t);
                    if (Vector2.Distance(0.5f * (cut.SelfPt + cut.OppPt), 0.5f * (body[^1].SelfPt + body[^1].OppPt)) > 0.15f)
                        body.Add(cut);
                    break;
                }
                if (step > 0.12f) body.Add(cur);
                acc += step;
            }
            return body;
        }

        private static void EmitUpTri(List<float> v, Vector2 a, float ya, Vector2 b, float yb, Vector2 c, float yc, float r, float g, float bl)
        {
            if (Cross2(a, b, c) > 0f) EmitTri(v, a.x, ya, a.y, c.x, yc, c.y, b.x, yb, b.y, r, g, bl);
            else EmitTri(v, a.x, ya, a.y, b.x, yb, b.y, c.x, yc, c.y, r, g, bl);
        }

        private static void EmitUpQuad(
            List<float> v, Vector2 a, float ya, Vector2 b, float yb, Vector2 c, float yc, Vector2 d, float yd, float r, float g, float bl)
        {
            EmitUpTri(v, a, ya, b, yb, c, yc, r, g, bl);
            EmitUpTri(v, a, ya, c, yc, d, yd, r, g, bl);
        }

        private static bool EmitOpposingBackSeamBridge(
            List<float> verts, AcuteStation back, Vector2 fwd, RoadGeom oppG, RoadSidePlan[] allPlans,
            float liftA, float liftB, out Vector2 snapB, out float snapY)
        {
            snapB = back.OppPt; snapY = back.YOpp;
            if (oppG == null || allPlans == null) return false;
            if (!TryFindOpposingCapAnchor(oppG, allPlans[oppG.RoadIdx], back.OppPt, out snapB, out snapY))
                return false;
            var delta = snapB - back.OppPt;
            var dist = delta.magnitude;
            if (dist < 0.18f || dist > 2.80f || Vector2.Dot(delta, fwd) > -0.10f) return false;
            float yTA = back.YSelf + liftA, yTB = back.YOpp + liftB, yTS = snapY + liftB;
            var u = (back.SelfPt - snapB).normalized;
            var cw = MathF.Min(CurbWidthM, Vector2.Distance(back.SelfPt, snapB) * 0.16f);
            var inS = snapB + u * cw; var inO = back.OppPt + (back.SelfPt - back.OppPt).normalized * cw;
            EmitQuad(verts, snapB, snapY, snapB, yTS, back.OppPt, yTB, back.OppPt, back.YOpp, 0.35f, 0.34f, 0.32f);
            EmitUpQuad(verts, snapB, yTS, inS, yTS, inO, yTB, back.OppPt, yTB, 0.45f, 0.44f, 0.42f);
            EmitUpTri(verts, back.SelfPt, yTA, inS, yTS, inO, yTB, 0.53f, 0.52f, 0.49f);
            EmitUpTri(verts, back.SelfPt, yTA, inO, yTB, back.OppPt, yTB, 0.53f, 0.52f, 0.49f);
            return true;
        }

        private static void EmitSplitterBackCap(List<float> verts, AcuteStation back, Vector2 backDir, float liftA, float liftB)
        {
            var a = back.SelfPt; var b = back.OppPt;
            if (Vector2.Distance(a, b) < 0.5f) return;
            float yA = back.YSelf + liftA, yB = back.YOpp + liftB;
            var edge = backDir * 0.12f;
            EmitUpQuad(verts, a, yA, b, yB, b + edge, yB, a + edge, yA, 0.45f, 0.44f, 0.42f);
            EmitQuad(verts, a + edge, back.YSelf - 0.05f, a + edge, yA, b + edge, yB, b + edge, back.YOpp - 0.05f, 0.35f, 0.34f, 0.32f);
        }

        private static void EmitSplitterBodySpans(List<float> verts, List<AcuteStation> body, float liftA, float liftB)
        {
            for (var k = 0; k < body.Count - 1; k++)
            {
                var s0 = body[k]; var s1 = body[k + 1];
                Vector2 a0 = s0.SelfPt, b0 = s0.OppPt, a1 = s1.SelfPt, b1 = s1.OppPt;
                float w0 = MathF.Max(0.4f, Vector2.Distance(a0, b0)), w1 = MathF.Max(0.4f, Vector2.Distance(a1, b1));
                Vector2 u0 = (b0 - a0) / w0, u1 = (b1 - a1) / w1;
                float cw0 = MathF.Min(CurbWidthM, w0 * 0.18f), cw1 = MathF.Min(CurbWidthM, w1 * 0.18f);
                Vector2 inA0 = a0 + u0 * cw0, inB0 = b0 - u0 * cw0, inA1 = a1 + u1 * cw1, inB1 = b1 - u1 * cw1;
                float yDA0 = s0.YSelf, yDA1 = s1.YSelf, yDB0 = s0.YOpp, yDB1 = s1.YOpp;
                float yTA0 = yDA0 + liftA, yTA1 = yDA1 + liftA, yTB0 = yDB0 + liftB, yTB1 = yDB1 + liftB;
                EmitQuad(verts, a0, yDA0, a0, yTA0, a1, yTA1, a1, yDA1, 0.35f, 0.34f, 0.32f);
                EmitQuad(verts, b1, yDB1, b1, yTB1, b0, yTB0, b0, yDB0, 0.35f, 0.34f, 0.32f);
                EmitUpQuad(verts, a0, yTA0, inA0, yTA0, inA1, yTA1, a1, yTA1, 0.45f, 0.44f, 0.42f);
                EmitUpQuad(verts, inB0, yTB0, b0, yTB0, b1, yTB1, inB1, yTB1, 0.45f, 0.44f, 0.42f);
                EmitUpQuad(verts, inA0, yTA0, inB0, yTB0, inB1, yTB1, inA1, yTA1, 0.53f, 0.52f, 0.49f);
            }
        }

        private static float EmitRoundedSplitterNose(
            List<float> verts, AcuteStation tip, Vector2 rawFwd, float sinAlpha, float liftA, float liftB)
        {
            Vector2 pA = tip.SelfPt, pB = tip.OppPt, mid = 0.5f * (pA + pB);
            var w = Vector2.Distance(pA, pB);
            if (w < 0.4f) return 0f;
            var across = (pB - pA) / w;
            var fwd = rawFwd - across * Vector2.Dot(rawFwd, across);
            fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : new Vector2(-across.y, across.x);
            if (Vector2.Dot(fwd, rawFwd) < 0f) fwd = -fwd;

            // Inscribed C1-tangent circular arc between the two converging curb edges (broad, clearly rounded curb nose)
            var halfW = w * 0.5f;
            var sA = Math.Clamp(sinAlpha, 0.06f, 0.34f);
            var cA = MathF.Sqrt(1f - sA * sA);
            var alpha = MathF.Asin(sA);
            var rad = halfW / cA;
            var rawReach = rad * (1f - sA);
            var reach = MathF.Min(rawReach, 0.98f);
            var reachScale = rawReach > 1e-4f ? reach / rawReach : 1f;
            var inset = MathF.Min(CurbWidthM, halfW * 0.30f);
            var inRad = MathF.Max(0.12f, rad - inset);
            const int segs = 10;
            float yDA = tip.YSelf, yDB = tip.YOpp, yTA = yDA + liftA, yTB = yDB + liftB, yMid = 0.5f * (yTA + yTB);
            Span<Vector2> outPts = stackalloc Vector2[segs + 1]; Span<Vector2> inPts = stackalloc Vector2[segs + 1];
            Span<float> yD = stackalloc float[segs + 1]; Span<float> yT = stackalloc float[segs + 1];
            for (var i = 0; i <= segs; i++)
            {
                var ang = alpha + (MathF.PI - 2f * alpha) * i / segs;
                float c = MathF.Cos(ang), s = MathF.Sin(ang), f = 0.5f * (1f - c / cA);
                outPts[i] = mid - across * (c * rad) + fwd * ((s - sA) * rad * reachScale);
                inPts[i] = mid - across * (c * inRad) + fwd * MathF.Max(0f, (s - sA) * inRad * reachScale);
                yD[i] = yDA + (yDB - yDA) * f; yT[i] = yTA + (yTB - yTA) * f;
            }
            for (var i = 0; i < segs; i++)
            {
                EmitQuad(verts, outPts[i], yD[i], outPts[i], yT[i], outPts[i + 1], yT[i + 1], outPts[i + 1], yD[i + 1], 0.35f, 0.34f, 0.32f);
                EmitUpQuad(verts, outPts[i], yT[i], inPts[i], yT[i], inPts[i + 1], yT[i + 1], outPts[i + 1], yT[i + 1], 0.45f, 0.44f, 0.42f);
                EmitUpTri(verts, mid, yMid, inPts[i], yT[i], inPts[i + 1], yT[i + 1], 0.53f, 0.52f, 0.49f);
            }
            return reach;
        }

        private static bool TryFindOpposingCapAnchor(
            RoadGeom opp, RoadSidePlan oppPlan, Vector2 approxPt, out Vector2 bestPt, out float bestY)
        {
            bestPt = approxPt; bestY = 0f;
            if (opp.Suppressed || opp.Pts == null || oppPlan.ClipL == null) return false;
            var bestScore = 5.5f * 5.5f; var found = false;
            ScanSideCapAnchor(opp, oppPlan.ClipL, true, approxPt, ref bestScore, ref bestPt, ref bestY, ref found);
            ScanSideCapAnchor(opp, oppPlan.ClipR, false, approxPt, ref bestScore, ref bestPt, ref bestY, ref found);
            return found;
        }

        private static void ScanSideCapAnchor(
            RoadGeom g, SideClipInfo[] clips, bool isLeft, Vector2 approxPt,
            ref float bestScore, ref Vector2 bestPt, ref float bestY, ref bool found)
        {
            var edges = isLeft ? g.Left : g.Right;
            for (var i = 1; i < clips.Length; i++)
            {
                var c = clips[i];
                if (!c.Emit) continue;
                var capA = c.CapAtA || (c.TA <= 0.001f && i > 1 && !clips[i - 1].Emit && clips[i - 1].HasAcute);
                var capB = c.CapAtB || (c.TB >= 0.999f && i + 1 < clips.Length && !clips[i + 1].Emit && clips[i + 1].HasAcute);
                if (!capA && !capB) continue;
                var pen = (c.AcuteFork || (i > 1 && clips[i - 1].AcuteFork) || (i + 1 < clips.Length && clips[i + 1].AcuteFork)) ? 0f : 9.0f;
                if (capA) TestCapCand(g, edges, i, c.TA, isLeft, approxPt, pen, ref bestScore, ref bestPt, ref bestY, ref found);
                if (capB) TestCapCand(g, edges, i, c.TB, isLeft, approxPt, pen, ref bestScore, ref bestPt, ref bestY, ref found);
            }
        }

        private static void TestCapCand(
            RoadGeom g, List<Vector2> edges, int segIdx, float t, bool isLeft, Vector2 approxPt, float pen,
            ref float bestScore, ref Vector2 bestPt, ref float bestY, ref bool found)
        {
            var pt = Vector2.Lerp(edges[segIdx - 1], edges[segIdx], t);
            var score = (pt - approxPt).sqrMagnitude + pen;
            if (score >= bestScore) return;
            var s0 = g.Sections[segIdx - 1]; var s1 = g.Sections[segIdx];
            bestScore = score; bestPt = pt; found = true;
            bestY = isLeft ? s0.YLeft + (s1.YLeft - s0.YLeft) * t : s0.YRight + (s1.YRight - s0.YRight) * t;
        }

        private static bool TryEmitPaintedGoreV(
            List<float> verts, List<AcuteStation> run, bool startAtNose, bool endAtNose, bool hasIsland, float tipArcDist)
        {
            var ordered = BuildOrderedPrimaryForkRun(run, startAtNose, endAtNose);
            if (ordered.Count < 2) return false;
            var maxGap = 0f;
            for (var k = 0; k < ordered.Count; k++) if (ordered[k].SignedGap > maxGap) maxGap = ordered[k].SignedGap;
            if (maxGap < GoreEdgeInsetM * 2f + 0.45f) return false;

            var trimmed = TrimGoreAheadOfBullnose(ordered, hasIsland, tipArcDist);
            if (trimmed.Count < 2) return false;

            BuildCleanGoreOutline(trimmed, out var sideA, out var sideB, out var sts);
            if (sideA.Count < 2) return false;
            var closedApex = (sideA[^1] - sideB[^1]).sqrMagnitude < 0.01f;
            EmitGoreBorderRibbon(verts, sideA, sts, closedApex);
            EmitGoreBorderRibbon(verts, sideB, sts, closedApex);
            EmitGoreChevrons(verts, sideA, sideB, sts);
            return true;
        }

        private static List<AcuteStation> TrimGoreAheadOfBullnose(List<AcuteStation> ordered, bool hasIsland, float tipArcDist)
        {
            if (!hasIsland || tipArcDist <= 0.05f) return new List<AcuteStation>(ordered);
            var trimmed = new List<AcuteStation>(ordered.Count);
            var cutDist = tipArcDist + 0.14f;
            var acc = 0f; var started = false;
            for (var k = 1; k < ordered.Count; k++)
            {
                var step = Vector2.Distance(0.5f * (ordered[k - 1].SelfPt + ordered[k - 1].OppPt), 0.5f * (ordered[k].SelfPt + ordered[k].OppPt));
                if (!started && acc + step >= cutDist)
                {
                    trimmed.Add(LerpAcuteStation(ordered[k - 1], ordered[k], step > 1e-4f ? Math.Clamp((cutDist - acc) / step, 0f, 1f) : 0f));
                    started = true;
                }
                if (started) trimmed.Add(ordered[k]);
                acc += step;
            }
            return trimmed;
        }

        private static void BuildCleanGoreOutline(
            List<AcuteStation> trimmed, out List<Vector2> sideA, out List<Vector2> sideB, out List<AcuteStation> sts)
        {
            sideA = new List<Vector2>(trimmed.Count + 1); sideB = new List<Vector2>(trimmed.Count + 1);
            sts = new List<AcuteStation>(trimmed.Count + 1);
            var prevHalf = -1f;
            for (var k = 0; k < trimmed.Count; k++)
            {
                var s = trimmed[k]; var mid = 0.5f * (s.SelfPt + s.OppPt); var across = s.OppPt - s.SelfPt;
                var w = across.magnitude; var halfGore = w * 0.5f - GoreEdgeInsetM;
                if (halfGore <= 0.04f)
                {
                    if (k > 0 && prevHalf > 0.04f)
                    {
                        var apexSt = LerpAcuteStation(trimmed[k - 1], s, Math.Clamp(prevHalf / MathF.Max(1e-4f, prevHalf - halfGore), 0f, 1f));
                        var apex = 0.5f * (apexSt.SelfPt + apexSt.OppPt);
                        sideA.Add(apex); sideB.Add(apex); sts.Add(apexSt);
                    }
                    break;
                }
                var u = w > 1e-4f ? across / w : s.OutN;
                sideA.Add(mid - u * halfGore); sideB.Add(mid + u * halfGore); sts.Add(s); prevHalf = halfGore;
            }
            if (sideA.Count >= 2 && prevHalf > 0.05f && prevHalf <= 1.25f)
            {
                var fwd = 0.5f * (sideA[^1] + sideB[^1]) - 0.5f * (sideA[^2] + sideB[^2]);
                if (fwd.sqrMagnitude > 1e-4f)
                {
                    var apex = 0.5f * (sideA[^1] + sideB[^1]) + fwd.normalized * Math.Clamp(prevHalf * 1.45f, 0.55f, 1.85f);
                    sideA.Add(apex); sideB.Add(apex); sts.Add(sts[^1]);
                }
            }
            SmoothPolylineInterior(sideA); SmoothPolylineInterior(sideB);
        }

        private static void SmoothPolylineInterior(List<Vector2> pts)
        {
            if (pts.Count < 3) return;
            Span<Vector2> tmp = stackalloc Vector2[pts.Count];
            for (var k = 1; k < pts.Count - 1; k++) tmp[k] = 0.25f * pts[k - 1] + 0.50f * pts[k] + 0.25f * pts[k + 1];
            for (var k = 1; k < pts.Count - 1; k++) pts[k] = tmp[k];
        }

        private static AcuteStation LerpAcuteStation(AcuteStation a, AcuteStation b, float t) => new()
        {
            SelfPt = Vector2.Lerp(a.SelfPt, b.SelfPt, t), OppPt = Vector2.Lerp(a.OppPt, b.OppPt, t),
            OutN = Vector2.Lerp(a.OutN, b.OutN, t).normalized, SegDir = Vector2.Lerp(a.SegDir, b.SegDir, t).normalized,
            YSelf = a.YSelf + (b.YSelf - a.YSelf) * t, YOpp = a.YOpp + (b.YOpp - a.YOpp) * t,
            SignedGap = a.SignedGap + (b.SignedGap - a.SignedGap) * t, AbsDot = a.AbsDot + (b.AbsDot - a.AbsDot) * t,
            OppRoadIdx = a.OppRoadIdx, OppIsRoad = a.OppIsRoad && b.OppIsRoad, IsPrimaryTaper = a.IsPrimaryTaper || b.IsPrimaryTaper
        };

        private static void EmitGoreBorderRibbon(List<float> verts, List<Vector2> pts, List<AcuteStation> sts, bool taperTip)
        {
            if (pts.Count < 2) return;
            var miters = ComputeClampedMiterOffsets(pts);
            const float halfW = 0.105f;
            for (var k = 0; k < pts.Count - 1; k++)
            {
                if ((pts[k + 1] - pts[k]).sqrMagnitude < 0.01f) continue;
                var hw1 = (taperTip && k == pts.Count - 2) ? 0.02f : halfW;
                var off0 = miters[k] * halfW; var off1 = miters[k + 1] * hw1;
                Vector2 aL = pts[k] - off0, aR = pts[k] + off0, bL = pts[k + 1] - off1, bR = pts[k + 1] + off1;
                EmitUpQuad(verts, aL, EvalTaperSurfaceY(sts[k], aL), aR, EvalTaperSurfaceY(sts[k], aR),
                    bR, EvalTaperSurfaceY(sts[k + 1], bR), bL, EvalTaperSurfaceY(sts[k + 1], bL), 0.89f, 0.90f, 0.91f);
            }
        }

        private static void EmitGoreChevrons(
            List<float> verts, List<Vector2> sideA, List<Vector2> sideB, List<AcuteStation> sts)
        {
            var cum = 0f; var nextBar = 0.65f;
            for (var k = 0; k < sideA.Count - 1; k++)
            {
                var seg = 0.5f * (sideA[k + 1] + sideB[k + 1]) - 0.5f * (sideA[k] + sideB[k]);
                var segLen = seg.magnitude;
                if (segLen < 0.05f) continue;
                var fwd = seg / segLen;
                while (nextBar <= cum + segLen)
                {
                    var t = Math.Clamp((nextBar - cum) / segLen, 0f, 1f);
                    var a = Vector2.Lerp(sideA[k], sideA[k + 1], t); var b = Vector2.Lerp(sideB[k], sideB[k + 1], t);
                    var span = Vector2.Distance(a, b);
                    if (span >= MinGoreChevronWidthM)
                    {
                        var st = t < 0.5f ? sts[k] : sts[k + 1];
                        var mid = 0.5f * (a + b) + fwd * MathF.Min(0.32f, span * 0.22f);
                        EmitGoreBar(verts, Vector2.Lerp(a, b, 0.14f), mid, st);
                        EmitGoreBar(verts, mid, Vector2.Lerp(b, a, 0.14f), st);
                    }
                    nextBar += GoreChevronPitchM;
                }
                cum += segLen;
            }
        }

        private static void EmitGoreBar(List<float> verts, Vector2 p0, Vector2 p1, AcuteStation st)
        {
            var d = p1 - p0;
            if (d.sqrMagnitude < 0.04f) return;
            var perp = new Vector2(-d.y, d.x).normalized * 0.115f;
            Vector2 aL = p0 - perp, aR = p0 + perp, bL = p1 - perp, bR = p1 + perp;
            EmitUpQuad(verts, aL, EvalTaperSurfaceY(st, aL), aR, EvalTaperSurfaceY(st, aR),
                bR, EvalTaperSurfaceY(st, bR), bL, EvalTaperSurfaceY(st, bL), 0.89f, 0.90f, 0.91f);
        }
    }
}
