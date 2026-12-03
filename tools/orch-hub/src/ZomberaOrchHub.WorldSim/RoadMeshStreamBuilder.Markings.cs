// RoadMeshStreamBuilder.Markings.cs — Lane markings (with clean parallel double-yellow
// and degree-2 class-transition setbacks), crosswalks, stop bars, end features, and cul-de-sac caps.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float DoubleYellowSeamSetbackM = 2.0f;
        private const float WhiteDashSeamSetbackM = 2.5f;
        private const float MaxDoubleYellowApproachLenM = 45.0f;

        private static bool IsDoubleYellowClass(RoadClass cls) =>
            cls == RoadClass.Highway || cls == RoadClass.Arterial;

        private static void PropagateDoubleYellowApproaches(RoadGeom[] geoms)
        {
            for (var i = 0; i < geoms.Length; i++)
                geoms[i].UseDoubleYellow = !geoms[i].Suppressed && IsDoubleYellowClass(geoms[i].Road.roadClass);

            for (var pass = 0; pass < 3; pass++)
            {
                var changed = false;
                for (var i = 0; i < geoms.Length; i++)
                {
                    var g = geoms[i];
                    if (g.Suppressed || g.UseDoubleYellow) continue;
                    if (ShouldInheritDoubleYellow(g, g.StartSeam, geoms) || ShouldInheritDoubleYellow(g, g.EndSeam, geoms))
                    { g.UseDoubleYellow = true; changed = true; }
                }
                if (!changed) break;
            }

            for (var i = 0; i < geoms.Length; i++)
            {
                var g = geoms[i];
                if (g.Suppressed) continue;
                if (g.StartSeam != null && g.StartSeam.Active) g.StartSeam.PartnerUseDoubleYellow = geoms[g.StartSeam.PartnerRoadIdx].UseDoubleYellow;
                if (g.EndSeam != null && g.EndSeam.Active) g.EndSeam.PartnerUseDoubleYellow = geoms[g.EndSeam.PartnerRoadIdx].UseDoubleYellow;
            }
        }

        private static bool ShouldInheritDoubleYellow(RoadGeom g, Deg2Seam seam, RoadGeom[] geoms)
        {
            if (seam == null || !seam.Active) return false;
            var partner = geoms[seam.PartnerRoadIdx];
            if (partner.Suppressed || !partner.UseDoubleYellow) return false;
            if (g.TotalLen <= MaxDoubleYellowApproachLenM) return true;
            return seam.HasWidthStep && seam.TargetHw > g.BaseHalfW + 0.12f
                && (g.TotalLen <= 65.0f || seam.TaperLen >= g.TotalLen * 0.30f);
        }

        private static void ComputeCenterlineClip(
            RoadGeom g, float d0, float d1, CrosswalkPlan cwPlan, out float t0, out float t1)
        {
            t0 = 0f; t1 = 1f;
            var segLen = d1 - d0;
            if (segLen < 1e-4f) { t1 = 0f; return; }
            var selfDy = g.UseDoubleYellow;
            var setback = selfDy ? DoubleYellowSeamSetbackM : WhiteDashSeamSetbackM;

            if (g.StartSeam != null && g.StartSeam.Active && selfDy != g.StartSeam.PartnerUseDoubleYellow)
                t0 = MathF.Max(t0, Math.Clamp((setback - d0) / segLen, 0f, 1f));
            if (g.EndSeam != null && g.EndSeam.Active && selfDy != g.EndSeam.PartnerUseDoubleYellow)
                t1 = MathF.Min(t1, Math.Clamp((g.TotalLen - setback - d0) / segLen, 0f, 1f));
            if (cwPlan.HasStart)
                t0 = MathF.Max(t0, Math.Clamp((cwPlan.StartOff + 3.65f - d0) / segLen, 0f, 1f));
            if (cwPlan.HasEnd)
                t1 = MathF.Min(t1, Math.Clamp((g.TotalLen - cwPlan.EndOff - 3.65f - d0) / segLen, 0f, 1f));
        }

        private static void EmitLaneMarkings(
            List<float> verts, bool useDoubleYellow, float cumDist,
            Vector2 c0, Vector2 c1, Vector2 l0, Vector2 l1, Vector2 r0, Vector2 r1,
            CrossSection s0, CrossSection s1, float clT0, float clT1, bool suppressEdgeL = false, bool suppressEdgeR = false)
        {
            var dir = c1 - c0;
            if (dir.sqrMagnitude < 1e-4f) return;
            dir.Normalize();
            var right = new Vector2(-dir.y, dir.x);
            var hasCenter = clT1 > clT0 + 0.04f;

            if (useDoubleYellow)
            {
                if (hasCenter)
                {
                    var ca = Vector2.Lerp(c0, c1, clT0); var cb = Vector2.Lerp(c0, c1, clT1);
                    var ya = s0.YCenter + (s1.YCenter - s0.YCenter) * clT0 + 0.024f;
                    var yb = s0.YCenter + (s1.YCenter - s0.YCenter) * clT1 + 0.024f;
                    const float sep = 0.16f;
                    EmitStripeRibbon(verts, ca - right * sep, cb - right * sep, right, 0.068f, ya, yb, 0.92f, 0.74f, 0.18f);
                    EmitStripeRibbon(verts, ca + right * sep, cb + right * sep, right, 0.068f, ya, yb, 0.92f, 0.74f, 0.18f);
                }
                var el0 = Vector2.Lerp(l0, c0, 0.08f); var el1 = Vector2.Lerp(l1, c1, 0.08f);
                var er0 = Vector2.Lerp(r0, c0, 0.08f); var er1 = Vector2.Lerp(r1, c1, 0.08f);
                if (!suppressEdgeL) EmitStripeRibbon(verts, el0, el1, right, 0.065f, s0.YLeft + 0.024f, s1.YLeft + 0.024f, 0.84f, 0.85f, 0.86f);
                if (!suppressEdgeR) EmitStripeRibbon(verts, er0, er1, right, 0.065f, s0.YRight + 0.024f, s1.YRight + 0.024f, 0.84f, 0.85f, 0.86f);
            }
            else if (hasCenter && (((int)(cumDist / 3.4f) & 1) == 0))
            {
                var ca = Vector2.Lerp(c0, c1, clT0); var cb = Vector2.Lerp(c0, c1, clT1);
                var ya = s0.YCenter + (s1.YCenter - s0.YCenter) * clT0 + 0.024f;
                var yb = s0.YCenter + (s1.YCenter - s0.YCenter) * clT1 + 0.024f;
                EmitStripeRibbon(verts, ca, cb, right, 0.075f, ya, yb, 0.82f, 0.83f, 0.85f);
            }
        }

        private static void EvalDeckSurface(
            Vector2 pL, Vector2 pC, Vector2 pR, CrossSection s, float u, float lift, out Vector2 pt, out float y)
        {
            if (u <= 0f) { var t = u + 1f; pt = Vector2.Lerp(pL, pC, t); y = s.YLeft + (s.YCenter - s.YLeft) * t + lift; }
            else { pt = Vector2.Lerp(pC, pR, u); y = s.YCenter + (s.YRight - s.YCenter) * u + lift; }
        }

        private static void EmitCrosswalkAndStopBar(
            List<float> verts, RoadGeom g, float distAlong, bool fromStart, float halfW, bool isHighway)
        {
            if (isHighway || halfW < 2.2f) return;
            SampleRoadStation(g, StepInward(distAlong, fromStart, 1.00f), fromStart, out var lA, out var cA, out var rA, out _, out _, out var sA, out var hwA, out _);
            SampleRoadStation(g, StepInward(distAlong, fromStart, 2.75f), fromStart, out var lB, out var cB, out var rB, out _, out _, out var sB, out var hwB, out _);

            var hw = MathF.Min(hwA, hwB);
            var uMax = Math.Clamp((hw - 0.45f) / MathF.Max(1.0f, hw), 0.65f, 0.92f);
            var barCount = hw >= 4.5f ? 5 : 4;
            var pitch = (2f * uMax) / barCount;
            var uHalf = pitch * 0.28f;
            for (var k = 0; k < barCount; k++)
            {
                var uc = -uMax + (k + 0.5f) * pitch;
                var u0 = Math.Clamp(uc - uHalf, -uMax, uMax); var u1 = Math.Clamp(uc + uHalf, -uMax, uMax);
                EvalDeckSurface(lA, cA, rA, sA, u0, 0.036f, out var a0, out var ya0); EvalDeckSurface(lA, cA, rA, sA, u1, 0.036f, out var a1, out var ya1);
                EvalDeckSurface(lB, cB, rB, sB, u0, 0.036f, out var b0, out var yb0); EvalDeckSurface(lB, cB, rB, sB, u1, 0.036f, out var b1, out var yb1);
                EmitQuad(verts, a0, ya0, a1, ya1, b1, yb1, b0, yb0, 0.88f, 0.89f, 0.90f);
            }

            SampleRoadStation(g, StepInward(distAlong, fromStart, 3.15f), fromStart, out var sl0, out var sc0, out var sr0, out _, out _, out var ss0, out _, out _);
            SampleRoadStation(g, StepInward(distAlong, fromStart, 3.60f), fromStart, out var sl1, out var sc1, out var sr1, out _, out _, out var ss1, out _, out _);
            EvalDeckSurface(sl0, sc0, sr0, ss0, 0.06f, 0.036f, out var stA0, out var yStA0); EvalDeckSurface(sl0, sc0, sr0, ss0, uMax, 0.036f, out var stB0, out var yStB0);
            EvalDeckSurface(sl1, sc1, sr1, ss1, 0.06f, 0.036f, out var stA1, out var yStA1); EvalDeckSurface(sl1, sc1, sr1, ss1, uMax, 0.036f, out var stB1, out var yStB1);
            EmitQuad(verts, stA0, yStA0, stB0, yStB0, stB1, yStB1, stA1, yStA1, 0.90f, 0.90f, 0.90f);
        }

        private const float BaseCrosswalkOffM = 0.25f;
        private const float MaxCrosswalkPushM = 5.5f;
        private const float MinCrosswalkRefugeClearM = 1.8f;
        private const float MinTwinCrosswalkSpanM = 24.0f;
        private const float MinCrosswalkRoadLenM = 14.0f;

        private readonly record struct CrosswalkPlan(bool HasStart, float StartOff, bool HasEnd, float EndOff);

        private static CrosswalkPlan PlanApproachCrosswalks(
            RoadGeom g, List<JunctionPatch> junctions, RoadSegGrid roadGrid)
        {
            if (!g.HasSidewalk || g.Road.roadClass == RoadClass.Highway || g.TotalLen < MinCrosswalkRoadLenM)
                return default;
            float sOff = BaseCrosswalkOffM, eOff = BaseCrosswalkOffM;
            var hasStart = g.StartJunc >= 0 && TryFindSafeCrosswalkOffset(g, true, junctions, roadGrid, out sOff);
            var hasEnd = g.EndJunc >= 0 && TryFindSafeCrosswalkOffset(g, false, junctions, roadGrid, out eOff);
            if (!hasStart && !hasEnd) return default;
            if (hasStart && hasEnd)
            {
                var usableSpan = g.TotalLen - sOff - eOff - 3.76f;
                if (usableSpan < MinTwinCrosswalkSpanM)
                {
                    if (StartWinsCrosswalkPriority(g, sOff, eOff, junctions)) hasEnd = false;
                    else hasStart = false;
                }
            }
            return new CrosswalkPlan(hasStart, sOff, hasEnd, eOff);
        }

        private static bool TryFindSafeCrosswalkOffset(
            RoadGeom g, bool fromStart, List<JunctionPatch> junctions, RoadSegGrid roadGrid, out float bestOff)
        {
            bestOff = BaseCrosswalkOffM;
            for (var step = 0; step <= 11; step++)
            {
                var off = BaseCrosswalkOffM + step * 0.5f;
                if (off > BaseCrosswalkOffM + MaxCrosswalkPushM || off + 5.5f > g.TotalLen) break;
                var d0 = fromStart ? off : g.TotalLen - off;
                if (!IsCrosswalkStationSafe(g, d0, fromStart, junctions, roadGrid)) continue;
                bestOff = off;
                return true;
            }
            return false;
        }

        private static bool IsCrosswalkStationSafe(
            RoadGeom g, float d0, bool fromStart, List<JunctionPatch> junctions, RoadSegGrid roadGrid)
        {
            SampleRoadStation(g, StepInward(d0, fromStart, 1.00f), fromStart,
                out var pLF, out _, out var pRF, out var sLF, out var sRF, out _, out _, out _);
            SampleRoadStation(g, StepInward(d0, fromStart, 1.88f), fromStart,
                out var pLM, out var cwCenter, out var pRM, out var sLM, out var sRM, out _, out var hw, out _);
            if (hw < 2.2f) return false;
            if (IsPointInsideAnyJunction(cwCenter, junctions, g.StartJunc, g.EndJunc, 0.10f, roadGrid)
                || IsPointInsideOtherRoad(cwCenter, g.RoadIdx, -1, roadGrid, 0.25f)) return false;
            if (IsPointInsideAnyJunction(sLM, junctions, g.StartJunc, g.EndJunc, 0.15f, roadGrid)
                || IsPointInsideAnyJunction(sRM, junctions, g.StartJunc, g.EndJunc, 0.15f, roadGrid)) return false;
            var minClrF = MathF.Min(ClearanceToOtherRoadEdge(sLF, g.RoadIdx, -1, roadGrid), ClearanceToOtherRoadEdge(sRF, g.RoadIdx, -1, roadGrid));
            var minClrM = MathF.Min(ClearanceToOtherRoadEdge(sLM, g.RoadIdx, -1, roadGrid), ClearanceToOtherRoadEdge(sRM, g.RoadIdx, -1, roadGrid));
            return MathF.Min(minClrF, minClrM) >= MinCrosswalkRefugeClearM
                && AreCrosswalkLandingsClearOfSplitters(pLF, sLF, pRF, sRF, pLM, sLM, pRM, sRM, g.RoadIdx, roadGrid);
        }

        private static bool StartWinsCrosswalkPriority(RoadGeom g, float sOff, float eOff, List<JunctionPatch> junctions)
        {
            var js = g.StartJunc >= 0 && g.StartJunc < junctions.Count ? junctions[g.StartJunc] : null;
            var je = g.EndJunc >= 0 && g.EndJunc < junctions.Count ? junctions[g.EndJunc] : null;
            var valS = js?.Arms.Count ?? 0; var valE = je?.Arms.Count ?? 0;
            if (valS != valE) return valS > valE;
            var wS = MaxJunctionArmHalfW(js); var wE = MaxJunctionArmHalfW(je);
            if (MathF.Abs(wS - wE) > 0.25f) return wS > wE;
            if (MathF.Abs(sOff - eOff) > 0.4f) return sOff < eOff;
            var acuteS = MaxJunctionAcuteDot(js); var acuteE = MaxJunctionAcuteDot(je);
            if (MathF.Abs(acuteS - acuteE) > 0.08f) return acuteS < acuteE;
            return true;
        }

        private static float MaxJunctionArmHalfW(JunctionPatch jp)
        {
            if (jp == null) return 0f;
            var max = 0f;
            for (var i = 0; i < jp.Arms.Count; i++) if (jp.Arms[i].HalfW > max) max = jp.Arms[i].HalfW;
            return max;
        }

        private static float MaxJunctionAcuteDot(JunctionPatch jp)
        {
            if (jp == null || jp.Arms.Count < 2) return -1f;
            var maxDot = -1f;
            for (var i = 0; i < jp.Arms.Count; i++)
            for (var j = i + 1; j < jp.Arms.Count; j++)
            {
                var d = Vector2.Dot(jp.Arms[i].OutDir, jp.Arms[j].OutDir);
                if (d > maxDot) maxDot = d;
            }
            return maxDot;
        }

        private static void EmitEndFeatures(
            List<float> verts, RoadGeom g, bool startDead, bool endDead, CrosswalkPlan cwPlan,
            List<JunctionPatch> junctions, RoadSegGrid roadGrid, WorldTerrainSampler terrain)
        {
            if (cwPlan.HasStart)
                TryEmitApproachMarkings(verts, g, cwPlan.StartOff, true, junctions, roadGrid);
            else if (startDead)
                EmitCulDeSacCap(verts, g.Pts[0], g.Pts[0] - g.Pts[1], g.HalfW[0], g.Sections[0], g.HasSidewalk,
                    ClearanceToOtherRoadEdge(g.Pts[0], g.RoadIdx, -1, roadGrid), g.RoadIdx, roadGrid, terrain,
                    g.DeckNormC != null ? g.DeckNormC[0] : Vector3.up);

            if (cwPlan.HasEnd)
                TryEmitApproachMarkings(verts, g, g.TotalLen - cwPlan.EndOff, false, junctions, roadGrid);
            else if (endDead)
                EmitCulDeSacCap(verts, g.Pts[^1], g.Pts[^1] - g.Pts[^2], g.HalfW[^1], g.Sections[^1], g.HasSidewalk,
                    ClearanceToOtherRoadEdge(g.Pts[^1], g.RoadIdx, -1, roadGrid), g.RoadIdx, roadGrid, terrain,
                    g.DeckNormC != null ? g.DeckNormC[^1] : Vector3.up);
        }

        private static float StepInward(float distAlong, bool fromStart, float offset) =>
            fromStart ? distAlong + offset : distAlong - offset;

        private static void TryEmitApproachMarkings(
            List<float> verts, RoadGeom g, float distAlong, bool fromStart,
            List<JunctionPatch> junctions, RoadSegGrid roadGrid)
        {
            SampleRoadStation(g, StepInward(distAlong, fromStart, 1.9f), fromStart,
                out var pL, out var cwCenter, out var pR, out var sL, out var sR, out _, out var hw, out _);
            if (IsPointInsideAnyJunction(cwCenter, junctions, g.StartJunc, g.EndJunc, 0.10f, roadGrid)
                || IsPointInsideOtherRoad(cwCenter, g.RoadIdx, -1, roadGrid, 0.25f)) return;
            var emitPadL = ClearanceToOtherRoadEdge(Vector2.Lerp(pL, sL, 0.25f), g.RoadIdx, -1, roadGrid) >= MinRaisedCurbClearM
                && !IsPointInsideOtherRoad(sL, g.RoadIdx, -1, roadGrid, 0.22f) && !IsPointInsideAnyJunction(sL, junctions, g.StartJunc, g.EndJunc, 0.15f, roadGrid);
            var emitPadR = ClearanceToOtherRoadEdge(Vector2.Lerp(pR, sR, 0.25f), g.RoadIdx, -1, roadGrid) >= MinRaisedCurbClearM
                && !IsPointInsideOtherRoad(sR, g.RoadIdx, -1, roadGrid, 0.22f) && !IsPointInsideAnyJunction(sR, junctions, g.StartJunc, g.EndJunc, 0.15f, roadGrid);
            var juncIdx = fromStart ? g.StartJunc : g.EndJunc;
            var recvJunc = juncIdx >= 0 && juncIdx < junctions.Count ? junctions[juncIdx] : null;
            EmitCrosswalkAndStopBar(verts, g, distAlong, fromStart, hw, g.Road.roadClass == RoadClass.Highway);
            EmitIntersectionStreetFurnitureDetails(verts, g, distAlong, fromStart, hw, g.Road.roadClass, emitPadL, emitPadR, recvJunc);
        }

        private static void SampleRoadStation(
            RoadGeom g, float d, bool fromStart, out Vector2 pL, out Vector2 pC, out Vector2 pR,
            out Vector2 sL, out Vector2 sR, out CrossSection sec, out float hw, out Vector2 inwardDir)
        {
            var pts = g.Pts; var cum = g.Cum; var clamped = Math.Clamp(d, 0f, cum[^1]);
            int idx = pts.Count - 1; float t = 1f;
            for (var i = 1; i < pts.Count; i++)
            {
                if (clamped > cum[i] && i < pts.Count - 1) continue;
                idx = i; t = Math.Clamp((clamped - cum[i - 1]) / MathF.Max(1e-5f, cum[i] - cum[i - 1]), 0f, 1f); break;
            }
            pC = Vector2.Lerp(pts[idx - 1], pts[idx], t);
            var segDir = (pts[idx] - pts[idx - 1]).normalized; inwardDir = fromStart ? segDir : -segDir;
            hw = g.HalfW[idx - 1] + (g.HalfW[idx] - g.HalfW[idx - 1]) * t;
            var rawSec = LerpCrossSection(g.Sections[idx - 1], g.Sections[idx], t);
            var rawL = Vector2.Lerp(g.Left[idx - 1], g.Left[idx], t); var rawR = Vector2.Lerp(g.Right[idx - 1], g.Right[idx], t);
            var rawSL = Vector2.Lerp(g.SideL[idx - 1], g.SideL[idx], t); var rawSR = Vector2.Lerp(g.SideR[idx - 1], g.SideR[idx], t);
            if (fromStart) { pL = rawL; pR = rawR; sL = rawSL; sR = rawSR; sec = rawSec; return; }
            pL = rawR; pR = rawL; sL = rawSR; sR = rawSL;
            sec = new CrossSection { YCenter = rawSec.YCenter, YLeft = rawSec.YRight, YRight = rawSec.YLeft, YSideL = rawSec.YSideR, YSideR = rawSec.YSideL, YGroundBermL = rawSec.YGroundBermR, YGroundBermR = rawSec.YGroundBermL };
        }

        private static void EmitCulDeSacCap(
            List<float> verts, Vector2 endPt, Vector2 outDir, float hw, CrossSection sec,
            bool hasSw, float clearToOther, int selfIdx, RoadSegGrid roadGrid, WorldTerrainSampler terrain, Vector3 endNorm)
        {
            if (outDir.sqrMagnitude < 1e-4f) return;
            outDir.Normalize();
            var right = new Vector2(-outDir.y, outDir.x);
            var fullBulb = hasSw && clearToOther > hw + 3.5f;
            var rad = fullBulb ? MathF.Max(hw + 0.8f, hw * 1.25f) : hw;
            var ctr = fullBulb ? endPt + outDir * (rad * 0.28f) : endPt;
            var cy = MathF.Max(sec.YCenter, terrain.SampleSurfaceMax(ctr.x, ctr.y) + 0.20f);
            var swSpan = hasSw ? SidewalkWidthM : ShoulderWidthM;
            var curbLift = hasSw ? CurbLipHeightM : 0.02f;
            var (sr, sg, sb) = hasSw ? (0.52f, 0.51f, 0.48f) : (0.31f, 0.30f, 0.27f);
            var capN = SafeNorm(endNorm);
            var capCol = new Vector3(0.22f, 0.23f, 0.26f);
            if (fullBulb)
            {
                var pFirst = ctr - right * rad; var pLast = ctr + right * rad;
                var yFirst = MathF.Max(cy - 0.04f, terrain.SampleSurfaceMax(pFirst.x, pFirst.y) + 0.17f);
                var yLast = MathF.Max(cy - 0.04f, terrain.SampleSurfaceMax(pLast.x, pLast.y) + 0.17f);
                EmitSmoothDeckQuad(verts, endPt - right * hw, sec.YLeft, capN, pFirst, yFirst, capN, ctr, cy + 0.02f, capN, endPt, sec.YCenter, capN, capCol);
                EmitSmoothDeckQuad(verts, endPt, sec.YCenter, capN, ctr, cy + 0.02f, capN, pLast, yLast, capN, endPt + right * hw, sec.YRight, capN, capCol);
            }
            const int segs = 8;
            for (var i = 0; i < segs; i++)
            {
                var a0 = -MathF.PI * 0.5f + MathF.PI * i / segs;
                var a1 = -MathF.PI * 0.5f + MathF.PI * (i + 1) / segs;
                var dir0 = outDir * MathF.Cos(a0) + right * MathF.Sin(a0);
                var dir1 = outDir * MathF.Cos(a1) + right * MathF.Sin(a1);
                var p0 = ctr + dir0 * rad; var p1 = ctr + dir1 * rad;
                var y0 = MathF.Max(cy - 0.04f, terrain.SampleSurfaceMax(p0.x, p0.y) + 0.17f);
                var y1 = MathF.Max(cy - 0.04f, terrain.SampleSurfaceMax(p1.x, p1.y) + 0.17f);
                EmitTriNormal(verts, ctr.x, cy + 0.02f, ctr.y, p0.x, y0, p0.y, p1.x, y1, p1.y, capN.x, capN.y, capN.z, 0.22f, 0.23f, 0.26f);

                var c0 = p0 + dir0 * CurbWidthM; var c1 = p1 + dir1 * CurbWidthM;
                if (ClearanceToOtherRoadEdge(0.5f * (c0 + c1), selfIdx, -1, roadGrid) < MinRaisedCurbClearM) continue;
                var sw0 = c0 + dir0 * swSpan; var sw1 = c1 + dir1 * swSpan;
                var ySw0 = MathF.Max(y0 + curbLift, terrain.SampleSurfaceMax(sw0.x, sw0.y) + 0.14f);
                var ySw1 = MathF.Max(y1 + curbLift, terrain.SampleSurfaceMax(sw1.x, sw1.y) + 0.14f);
                EmitQuad(verts, p0, y0, p0, ySw0, p1, ySw1, p1, y1, 0.36f, 0.35f, 0.33f);
                EmitQuad(verts, p0, ySw0, p1, ySw1, c1, ySw1, c0, ySw0, 0.45f, 0.44f, 0.42f);
                EmitQuad(verts, c0, ySw0, c1, ySw1, sw1, ySw1, sw0, ySw0, sr, sg, sb);

                var bm0 = sw0 + dir0 * EmbankmentReachM; var bm1 = sw1 + dir1 * EmbankmentReachM;
                if (ClearanceToOtherRoadEdge(0.5f * (sw0 + sw1), selfIdx, -1, roadGrid) >= MinRaisedCurbClearM
                    && !IsPointInsideOtherRoad(0.5f * (bm0 + bm1), selfIdx, -1, roadGrid, 0.25f))
                {
                    var st0 = BuildSingleSideStation(sw0, dir0, ySw0, terrain);
                    var st1 = BuildSingleSideStation(sw1, dir1, ySw1, terrain);
                    EmitSideRibbonSpan(verts, st0, st1, false);
                }
            }
        }

        private static void EmitStripeRibbon(
            List<float> verts, Vector2 a, Vector2 b, Vector2 perp, float halfW,
            float ya, float yb, float r, float g, float bl)
        {
            var off = perp * halfW;
            EmitQuad(verts, a - off, ya, a + off, ya, b + off, yb, b - off, yb, r, g, bl);
        }

        private static void EmitIntersectionStreetFurnitureDetails(
            List<float> verts, RoadGeom g, float distAlong, bool fromStart, float halfW,
            RoadClass cls, bool emitLeftPad, bool emitRightPad, JunctionPatch recvJunc)
        {
            if (cls == RoadClass.Highway || halfW < 2.2f) return;
            SampleRoadStation(g, StepInward(distAlong, fromStart, 1.00f), fromStart, out var lA, out _, out var rA, out var sLA, out var sRA, out var secA, out _, out var dirA);
            SampleRoadStation(g, StepInward(distAlong, fromStart, 2.75f), fromStart, out var lB, out _, out var rB, out var sLB, out var sRB, out var secB, out _, out _);
            var right = new Vector2(-dirA.y, dirA.x);
            var pLA0 = Vector2.Lerp(lA, sLA, 0.35f); var pLB0 = Vector2.Lerp(lB, sLB, 0.35f);
            var pRA0 = Vector2.Lerp(rA, sRA, 0.35f); var pRB0 = Vector2.Lerp(rB, sRB, 0.35f);
            if (emitLeftPad) EmitStripeRibbon(verts, Vector2.Lerp(pLA0, pLB0, 0.22f), Vector2.Lerp(pLA0, pLB0, 0.78f), right, 0.30f, secA.YSideL + 0.028f, secB.YSideL + 0.028f, 0.85f, 0.69f, 0.21f);
            if (emitRightPad) EmitStripeRibbon(verts, Vector2.Lerp(pRA0, pRB0, 0.22f), Vector2.Lerp(pRA0, pRB0, 0.78f), right, 0.30f, secA.YSideR + 0.028f, secB.YSideR + 0.028f, 0.85f, 0.69f, 0.21f);

            SampleRoadStation(g, StepInward(distAlong, fromStart, 4.25f), fromStart, out var dl0, out var dc0, out var dr0, out _, out _, out var ds0, out _, out var dDir);
            SampleRoadStation(g, StepInward(distAlong, fromStart, 5.05f), fromStart, out var dl1, out var dc1, out var dr1, out _, out _, out var ds1, out _, out _);
            var dRight = new Vector2(-dDir.y, dDir.x);
            EvalDeckSurface(dl0, dc0, dr0, ds0, 0.92f, 0.026f, out var gR0, out var ygR0); EvalDeckSurface(dl1, dc1, dr1, ds1, 0.92f, 0.026f, out var gR1, out var ygR1);
            EmitStripeRibbon(verts, gR0, gR1, dRight, 0.17f, ygR0, ygR1, 0.11f, 0.12f, 0.14f);

            EmitLaneArrow(verts, g, distAlong, fromStart, recvJunc);
        }

        private static void ClassifyApproachTurns(
            JunctionPatch junc, int selfRoadIdx, bool selfAtEnd, Vector2 fallbackFwd,
            out bool hasStraight, out bool hasLeft, out bool hasRight)
        {
            hasStraight = false; hasLeft = false; hasRight = false;
            if (junc == null || junc.Arms == null || junc.Arms.Count < 2) { hasStraight = true; return; }
            var fwd = fallbackFwd;
            for (var i = 0; i < junc.Arms.Count; i++)
            {
                var a = junc.Arms[i];
                if (a.RoadIdx == selfRoadIdx && a.AtEnd == selfAtEnd && a.OutDir.sqrMagnitude > 1e-4f)
                { fwd = -a.OutDir.normalized; break; }
            }
            for (var i = 0; i < junc.Arms.Count; i++)
            {
                var a = junc.Arms[i];
                if (a.RoadIdx == selfRoadIdx && a.AtEnd == selfAtEnd) continue;
                var outDir = a.OutDir.normalized;
                // Three.js RH XZ (+Y up): right = (-fwd.y, fwd.x), so cross = fwd.x*outDir.y - fwd.y*outDir.x > 0 is RIGHT, < 0 is LEFT.
                var angDeg = MathF.Atan2(fwd.x * outDir.y - fwd.y * outDir.x, Vector2.Dot(fwd, outDir)) * (180f / MathF.PI);
                if (MathF.Abs(angDeg) <= 38f) hasStraight = true;
                else if (angDeg < -38f && angDeg >= -150f) hasLeft = true;
                else if (angDeg > 38f && angDeg <= 150f) hasRight = true;
            }
        }

        private static void EmitLaneArrow(
            List<float> verts, RoadGeom g, float distAlong, bool fromStart, JunctionPatch recvJunc)
        {
            var remArrow = fromStart ? g.TotalLen - distAlong : distAlong;
            // Local two-lane streets have a shared approach lane, without a dedicated turn lane.
            bool signedApproach = g.Road.roadClass != RoadClass.Local || g.UseDoubleYellow || g.Road.widthMeters >= 9.6f;
            if (!signedApproach || g.TotalLen < 16f || remArrow < 11.5f) return;
            SampleRoadStation(g, StepInward(distAlong, fromStart, 6.55f), fromStart, out var alN, out var acN, out var arN, out _, out _, out var asN, out var hwN, out var aDir);
            ClassifyApproachTurns(recvJunc, g.RoadIdx, !fromStart, -aDir, out var hasStraight, out var hasLeft, out var hasRight);
            if (!hasStraight && !hasLeft && !hasRight) return;

            if (hasStraight)
            {
                SampleRoadStation(g, StepInward(distAlong, fromStart, 5.60f), fromStart, out var alT, out var acT, out var arT, out _, out _, out var asT, out _, out _);
                SampleRoadStation(g, StepInward(distAlong, fromStart, 8.40f), fromStart, out var alB, out var acB, out var arB, out _, out _, out var asB, out _, out _);
                EvalDeckSurface(alT, acT, arT, asT, 0.52f, 0.034f, out var tip, out var yTip);
                EvalDeckSurface(alN, acN, arN, asN, 0.52f, 0.034f, out var neck, out var yNeck);
                EvalDeckSurface(alB, acB, arB, asB, 0.52f, 0.034f, out var aBase, out var yBase);
                var uWing = Math.Clamp(0.42f / MathF.Max(1.0f, hwN), 0.06f, 0.25f);
                EvalDeckSurface(alN, acN, arN, asN, 0.52f - uWing, 0.034f, out var wL, out var yWL);
                EvalDeckSurface(alN, acN, arN, asN, 0.52f + uWing, 0.034f, out var wR, out var yWR);
                EmitStripeRibbon(verts, aBase, neck, new Vector2(-aDir.y, aDir.x), 0.13f, yBase, yNeck, 0.88f, 0.89f, 0.90f);
                EmitTri(verts, tip.x, yTip, tip.y, wL.x, yWL, wL.y, wR.x, yWR, wR.y, 0.88f, 0.89f, 0.90f);
                return;
            }
            EmitTurnLaneArrow(verts, g, distAlong, fromStart, hwN, hasLeft, hasRight);
        }

        private static void EmitTurnLaneArrow(
            List<float> verts, RoadGeom g, float distAlong, bool fromStart, float hw, bool hasLeft, bool hasRight)
        {
            // In SampleRoadStation's deck basis, +u moves toward pR = driver's LEFT and -u moves toward pC = driver's RIGHT.
            var invHw = 1f / MathF.Max(1.0f, hw);
            var uStem = hasLeft && hasRight ? 0.52f : (hasLeft ? 0.38f : 0.66f);
            var uHalf = Math.Clamp(0.135f * invHw, 0.026f, 0.065f);
            var uSpan = Math.Clamp((hasLeft && hasRight ? 1.02f : 1.15f) * invHw, 0.20f, hasLeft && hasRight ? 0.37f : 0.44f);
            var uTipL = MathF.Min(0.89f, uStem + uSpan);
            var uTipR = MathF.Max(0.14f, uStem - uSpan);
            var uNeckL = uStem + (uTipL - uStem) * 0.52f;
            var uNeckR = uStem - (uStem - uTipR) * 0.52f;

            EmitDeckMarkBar(verts, g, distAlong, fromStart, 6.26f, 8.45f, uStem - uHalf, uStem + uHalf);
            var barMin = hasRight ? uNeckR : uStem - uHalf;
            var barMax = hasLeft ? uNeckL : uStem + uHalf;
            EmitDeckMarkBar(verts, g, distAlong, fromStart, 6.26f, 6.54f, barMin, barMax);
            if (hasLeft) EmitDeckArrowHead(verts, g, distAlong, fromStart, 6.40f, uTipL, 6.00f, 6.80f, uNeckL);
            if (hasRight) EmitDeckArrowHead(verts, g, distAlong, fromStart, 6.40f, uTipR, 6.00f, 6.80f, uNeckR);
        }

        private static void EmitDeckMarkBar(
            List<float> verts, RoadGeom g, float distAlong, bool fromStart, float dA, float dB, float u0, float u1)
        {
            SampleRoadStation(g, StepInward(distAlong, fromStart, dA), fromStart, out var lA, out var cA, out var rA, out _, out _, out var sA, out _, out _);
            SampleRoadStation(g, StepInward(distAlong, fromStart, dB), fromStart, out var lB, out var cB, out var rB, out _, out _, out var sB, out _, out _);
            EvalDeckSurface(lA, cA, rA, sA, u0, 0.034f, out var a0, out var ya0); EvalDeckSurface(lA, cA, rA, sA, u1, 0.034f, out var a1, out var ya1);
            EvalDeckSurface(lB, cB, rB, sB, u0, 0.034f, out var b0, out var yb0); EvalDeckSurface(lB, cB, rB, sB, u1, 0.034f, out var b1, out var yb1);
            EmitQuad(verts, a0, ya0, a1, ya1, b1, yb1, b0, yb0, 0.88f, 0.89f, 0.90f);
        }

        private static void EmitDeckArrowHead(
            List<float> verts, RoadGeom g, float distAlong, bool fromStart, float dTip, float uTip, float dW0, float dW1, float uBase)
        {
            SampleRoadStation(g, StepInward(distAlong, fromStart, dTip), fromStart, out var lT, out var cT, out var rT, out _, out _, out var sT, out _, out _);
            SampleRoadStation(g, StepInward(distAlong, fromStart, dW0), fromStart, out var l0, out var c0, out var r0, out _, out _, out var s0, out _, out _);
            SampleRoadStation(g, StepInward(distAlong, fromStart, dW1), fromStart, out var l1, out var c1, out var r1, out _, out _, out var s1, out _, out _);
            EvalDeckSurface(lT, cT, rT, sT, uTip, 0.034f, out var tip, out var yTip);
            EvalDeckSurface(l0, c0, r0, s0, uBase, 0.034f, out var w0, out var y0);
            EvalDeckSurface(l1, c1, r1, s1, uBase, 0.034f, out var w1, out var y1);
            EmitTri(verts, tip.x, yTip, tip.y, w0.x, y0, w0.y, w1.x, y1, w1.y, 0.88f, 0.89f, 0.90f);
        }
    }
}
