// RoadMeshStreamBuilder.Coalesce.cs — Radius-culled, independent per-channel coplanar span coalescing
// for road decks, lane markings, curbs/sidewalks, side ribbons, and continuous guardrail runs.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float MaxDeckSpanM = 48.0f;
        private const float MaxBarrierSideSpanM = 18.0f;
        private const float MaxFlatRibSpanM = 48.0f;
        private const float DeckXzTolM = 0.30f;
        private const float DeckYSinkTolM = 0.075f;
        private const float DeckYFloatTolM = 0.16f;
        private const float DeckNormDotMin = 0.988f;

        private struct SegEvalFlags
        {
            public bool Skip, EmitMark, NoPark, SuppressVerge, SuppEdgeL, SuppEdgeR;
            public float LocalBlend, ClT0, ClT1;
            public SideClipInfo EffClipL, EffClipR;
        }

        private static bool IsPointInEmitRadius(Vector2 p, float fx, float fz, float emitR2)
        {
            if (float.IsPositiveInfinity(emitR2)) return true;
            var dx = p.x - fx; var dz = p.y - fz;
            return dx * dx + dz * dz <= emitR2;
        }

        private static bool IsSegInEmitRadius(Vector2 a, Vector2 b, float fx, float fz, float emitR2) =>
            IsPointInEmitRadius(a, fx, fz, emitR2) || IsPointInEmitRadius(b, fx, fz, emitR2);

        private static void EmitRoadStripCoalesced(
            List<float> verts, RoadGeom g, RoadGeom[] allGeoms, List<JunctionPatch> junctions,
            RoadSegGrid roadGrid, Dictionary<long, int> epCounts, CrosswalkPlan cwPlan,
            RoadSidePlan plan, RoadSidePlan[] allPlans, WorldTerrainSampler terrain,
            float focusX, float focusZ, float emitR2, BuildingGuardGrid bldgGrid = null)
        {
            var count = g.Pts.Count;
            var src = g.Road.pointsXZ;
            var startDead = g.StartJunc < 0 && (g.StartSeam == null || !g.StartSeam.Active) && IsDeadEndValence(src[0], epCounts);
            var endDead = g.EndJunc < 0 && (g.EndSeam == null || !g.EndSeam.Active) && IsDeadEndValence(src[^1], epCounts);
            var mergePlan = ComputeMergeCenterlinePlan(g, allGeoms, junctions, roadGrid, plan);
            var segs = BuildSegEvalFlags(g, junctions, roadGrid, cwPlan, plan, mergePlan, startDead, endDead, focusX, focusZ, emitR2);

            EmitCoalescedDeckAndMarkings(verts, g, segs);
            EmitCoalescedSideCurbsAndWalks(verts, g, true, plan, segs);
            EmitCoalescedSideCurbsAndWalks(verts, g, false, plan, segs);
            EmitCoalescedSideRibbons(verts, g, true, plan, segs);
            EmitCoalescedSideRibbons(verts, g, false, plan, segs);
            EmitCoalescedGuardrailRuns(verts, g, true, plan, segs, bldgGrid, terrain);
            EmitCoalescedGuardrailRuns(verts, g, false, plan, segs, bldgGrid, terrain);

            if (AnyPointInEmitRadius(g.Pts, focusX, focusZ, emitR2))
                EmitRoadAcuteMergeTransitions(verts, g, allGeoms, junctions, roadGrid, plan, allPlans);
            EmitEndFeaturesCulled(verts, g, startDead, endDead, cwPlan, junctions, roadGrid, terrain, focusX, focusZ, emitR2);
        }

        private static bool AnyPointInEmitRadius(List<Vector2> pts, float fx, float fz, float emitR2)
        {
            if (float.IsPositiveInfinity(emitR2)) return true;
            for (var i = 0; i < pts.Count; i++)
                if (IsPointInEmitRadius(pts[i], fx, fz, emitR2)) return true;
            return false;
        }

        private static void EmitEndFeaturesCulled(
            List<float> verts, RoadGeom g, bool startDead, bool endDead, CrosswalkPlan cwPlan,
            List<JunctionPatch> junctions, RoadSegGrid roadGrid, WorldTerrainSampler terrain,
            float fx, float fz, float emitR2)
        {
            var allowStart = IsPointInEmitRadius(g.Pts[0], fx, fz, emitR2);
            var allowEnd = IsPointInEmitRadius(g.Pts[^1], fx, fz, emitR2);
            if (!allowStart && !allowEnd) return;
            var filteredCw = new CrosswalkPlan(allowStart && cwPlan.HasStart, cwPlan.StartOff, allowEnd && cwPlan.HasEnd, cwPlan.EndOff);
            EmitEndFeatures(verts, g, allowStart && startDead, allowEnd && endDead, filteredCw, junctions, roadGrid, terrain);
        }

        private static SegEvalFlags[] BuildSegEvalFlags(
            RoadGeom g, List<JunctionPatch> junctions, RoadSegGrid roadGrid, CrosswalkPlan cwPlan,
            RoadSidePlan plan, MergeCenterlinePlan mergePlan, bool startDead, bool endDead,
            float focusX, float focusZ, float emitR2)
        {
            var count = g.Pts.Count;
            var totalLen = g.TotalLen;
            var segs = new SegEvalFlags[count];
            for (var i = 1; i < count; i++)
            {
                if (!IsSegInEmitRadius(g.Pts[i - 1], g.Pts[i], focusX, focusZ, emitR2))
                { segs[i].Skip = true; continue; }
                var d0 = g.Cum[i - 1]; var d1 = g.Cum[i]; var midDist = 0.5f * (d0 + d1);
                var midC = 0.5f * (g.Pts[i - 1] + g.Pts[i]);
                var inOther = IsPointInsideAnyJunction(midC, junctions, g.StartJunc, g.EndJunc, 0.35f, roadGrid);
                if (inOther && IsPointInsideAnyJunction(g.Pts[i - 1], junctions, g.StartJunc, g.EndJunc, 0.15f, roadGrid)
                    && IsPointInsideAnyJunction(g.Pts[i], junctions, g.StartJunc, g.EndJunc, 0.15f, roadGrid))
                { segs[i].Skip = true; continue; }

                var inCw = (cwPlan.HasStart && midDist >= cwPlan.StartOff - 0.1f && midDist <= cwPlan.StartOff + 3.7f)
                    || (cwPlan.HasEnd && totalLen - midDist >= cwPlan.EndOff - 0.1f && totalLen - midDist <= cwPlan.EndOff + 3.7f);
                var segOverlapsCw = SegmentOverlapsCrosswalkLanding(g, d0, d1, cwPlan);
                var nearDead = (startDead && midDist < 7.5f) || (endDead && totalLen - midDist < 7.5f);
                ComputeTransitionFactors(g, midDist, out var localBlend, out var suppressVerge);
                ComputeCenterlineClip(g, d0, d1, cwPlan, out var clT0, out var clT1);
                ApplyMergeCenterlineClip(g, i, d0, d1, mergePlan, ref clT0, ref clT1);

                segs[i] = new SegEvalFlags
                {
                    EmitMark = !inCw && !inOther && !nearDead,
                    NoPark = g.HasSidewalk && (segOverlapsCw || inOther || nearDead),
                    SuppressVerge = suppressVerge || segOverlapsCw,
                    LocalBlend = localBlend, ClT0 = clT0, ClT1 = clT1,
                    SuppEdgeL = mergePlan.SuppressEdgeL[i], SuppEdgeR = mergePlan.SuppressEdgeR[i],
                    EffClipL = PromoteClipBoundaryCaps(plan.ClipL, i, count),
                    EffClipR = PromoteClipBoundaryCaps(plan.ClipR, i, count)
                };
            }
            return segs;
        }

        private static SideClipInfo PromoteClipBoundaryCaps(SideClipInfo[] clips, int i, int count)
        {
            var c = clips[i];
            if (!c.Emit) return c;
            if (c.TA <= 0.01f && i > 1 && !clips[i - 1].Emit && clips[i - 1].HasAcute)
            { c.CapAtA = true; if (clips[i - 1].AcuteFork) c.AcuteFork = true; }
            if (c.TB >= 0.99f && i < count - 1 && !clips[i + 1].Emit && clips[i + 1].HasAcute)
            { c.CapAtB = true; if (clips[i + 1].AcuteFork) c.AcuteFork = true; }
            return c;
        }

        private static bool IsFullSimpleClip(SideClipInfo c) =>
            c.Emit && c.TA <= 0.001f && c.TB >= 0.999f && !c.CapAtA && !c.CapAtB;

        private static DeckNormalSpan GetDeckNormalSpanRange(RoadGeom g, int s, int e)
        {
            if (g.DeckNormC == null || s < 0 || e >= g.DeckNormC.Length)
                return new DeckNormalSpan(Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.up);
            return new DeckNormalSpan(g.DeckNormL[s], g.DeckNormL[e], g.DeckNormC[s], g.DeckNormC[e], g.DeckNormR[s], g.DeckNormR[e]);
        }

        private static void EmitCoalescedDeckAndMarkings(List<float> verts, RoadGeom g, SegEvalFlags[] segs)
        {
            EmitCoalescedDecksOnly(verts, g, segs);
            EmitCoalescedMarkingsOnly(verts, g, segs);
        }

        private static void EmitCoalescedDecksOnly(List<float> verts, RoadGeom g, SegEvalFlags[] segs)
        {
            var n = g.Pts.Count;
            var deckCls = g.UseDoubleYellow && g.Road.roadClass == RoadClass.Local ? RoadClass.Arterial : g.Road.roadClass;
            var k = 1;
            while (k < n)
            {
                if (segs[k].Skip) { k++; continue; }
                var s = k - 1; var e = k;
                var blend0 = segs[k].LocalBlend;
                while (e + 1 < n && CanMergeDeckOnlySeg(g, segs, s, e + 1, blend0)) e++;
                var dn = GetDeckNormalSpanRange(g, s, e);
                EmitRoadDeckWithGutters(verts, deckCls, g.Pts[s], g.Pts[e], g.Left[s], g.Left[e], g.Right[s], g.Right[e],
                    g.Sections[s], g.Sections[e], dn, blend0);
                k = e + 1;
            }
        }

        private static bool CanMergeDeckOnlySeg(RoadGeom g, SegEvalFlags[] segs, int s, int nx, float blend0)
        {
            var fn = segs[nx];
            if (fn.Skip || g.Cum[nx] - g.Cum[s] > MaxDeckSpanM) return false;
            if (MathF.Abs(fn.LocalBlend - blend0) > 0.05f) return false;
            if (g.DeckNormC != null && Vector3.Dot(g.DeckNormC[s], g.DeckNormC[nx]) < DeckNormDotMin) return false;
            return IsDeckSpanLinear(g, s, nx);
        }

        private static void EmitCoalescedMarkingsOnly(List<float> verts, RoadGeom g, SegEvalFlags[] segs)
        {
            var n = g.Pts.Count;
            var k = 1;
            while (k < n)
            {
                var f0 = segs[k];
                if (f0.Skip || !f0.EmitMark) { k++; continue; }
                var s = k - 1; var e = k;
                var clMode0 = ClassifyCenterlineMode(f0);
                while (e + 1 < n && CanMergeMarkSeg(g, segs, s, e + 1, f0, clMode0)) e++;
                EmitCoalescedSpanMarkings(verts, g, s, e, f0, clMode0);
                k = e + 1;
            }
        }

        // 0=none, 1=full [0..1], 2=partial (do not coalesce)
        private static int ClassifyCenterlineMode(SegEvalFlags f)
        {
            if (!f.EmitMark || f.ClT1 <= f.ClT0 + 0.04f) return 0;
            return (f.ClT0 <= 0.001f && f.ClT1 >= 0.999f) ? 1 : 2;
        }

        private static bool CanMergeMarkSeg(
            RoadGeom g, SegEvalFlags[] segs, int s, int nx, SegEvalFlags f0, int clMode0)
        {
            var fn = segs[nx];
            if (fn.Skip || !fn.EmitMark || g.Cum[nx] - g.Cum[s] > MaxDeckSpanM) return false;
            if (fn.SuppEdgeL != f0.SuppEdgeL || fn.SuppEdgeR != f0.SuppEdgeR) return false;
            if (clMode0 == 2 || ClassifyCenterlineMode(fn) != clMode0) return false;
            return IsDeckSpanLinear(g, s, nx);
        }

        private static bool IsYWithinTol(float actual, float chord)
        {
            var diff = chord - actual;
            return diff >= -DeckYSinkTolM && diff <= DeckYFloatTolM;
        }

        private static bool IsDeckSpanLinear(RoadGeom g, int s, int e)
        {
            var span = MathF.Max(1e-4f, g.Cum[e] - g.Cum[s]);
            var s0 = g.Sections[s]; var s1 = g.Sections[e];
            for (var m = s + 1; m < e; m++)
            {
                var t = (g.Cum[m] - g.Cum[s]) / span;
                if (Vector2.Distance(g.Pts[m], Vector2.Lerp(g.Pts[s], g.Pts[e], t)) > DeckXzTolM) return false;
                if (MathF.Abs(g.HalfW[m] - (g.HalfW[s] + (g.HalfW[e] - g.HalfW[s]) * t)) > 0.03f) return false;
                var sm = g.Sections[m];
                if (!IsYWithinTol(sm.YCenter, s0.YCenter + (s1.YCenter - s0.YCenter) * t)
                    || !IsYWithinTol(sm.YLeft, s0.YLeft + (s1.YLeft - s0.YLeft) * t)
                    || !IsYWithinTol(sm.YRight, s0.YRight + (s1.YRight - s0.YRight) * t))
                    return false;
            }
            return true;
        }

        private static void EmitCoalescedSpanMarkings(
            List<float> verts, RoadGeom g, int s, int e, SegEvalFlags f0, int clMode)
        {
            if (g.UseDoubleYellow || e == s + 1)
            {
                var t0 = clMode == 1 ? 0f : f0.ClT0;
                var t1 = clMode == 1 ? 1f : (clMode == 0 ? 0f : f0.ClT1);
                EmitLaneMarkings(verts, g.UseDoubleYellow, g.Cum[s], g.Pts[s], g.Pts[e],
                    g.Left[s], g.Left[e], g.Right[s], g.Right[e], g.Sections[s], g.Sections[e],
                    t0, t1, f0.SuppEdgeL, f0.SuppEdgeR);
                return;
            }
            if (clMode == 0) return;
            EmitLocalDashedCenterlineSpan(verts, g.Pts[s], g.Pts[e], g.Sections[s].YCenter, g.Sections[e].YCenter, g.Cum[s], g.Cum[e]);
        }

        private static void EmitLocalDashedCenterlineSpan(
            List<float> verts, Vector2 c0, Vector2 c1, float y0, float y1, float d0, float d1)
        {
            var span = d1 - d0;
            var dir = c1 - c0;
            if (span < 0.25f || dir.sqrMagnitude < 1e-4f) return;
            dir.Normalize();
            var right = new Vector2(-dir.y, dir.x);
            const float dashLen = 3.4f;
            var idx = (int)MathF.Floor(d0 / dashLen);
            if ((idx & 1) != 0) idx++;
            while (idx * dashLen < d1)
            {
                var aD = MathF.Max(d0, idx * dashLen);
                var bD = MathF.Min(d1, (idx + 1) * dashLen);
                if (bD - aD >= 0.45f)
                {
                    var ta = (aD - d0) / span; var tb = (bD - d0) / span;
                    var ca = Vector2.Lerp(c0, c1, ta); var cb = Vector2.Lerp(c0, c1, tb);
                    var ya = y0 + (y1 - y0) * ta + 0.024f; var yb = y0 + (y1 - y0) * tb + 0.024f;
                    EmitStripeRibbon(verts, ca, cb, right, 0.075f, ya, yb, 0.82f, 0.83f, 0.85f);
                }
                idx += 2;
            }
        }

        private static void EmitCoalescedSideCurbsAndWalks(
            List<float> verts, RoadGeom g, bool isLeft, RoadSidePlan plan, SegEvalFlags[] segs)
        {
            var n = g.Pts.Count;
            var edges = isLeft ? g.Left : g.Right;
            var curbs = isLeft ? g.CurbL : g.CurbR;
            var bars = isLeft ? plan.BarL : plan.BarR;
            var rails = isLeft ? plan.RailL : plan.RailR;
            var noVerge = isLeft ? plan.NoVergeL : plan.NoVergeR;

            var k = 1;
            while (k < n)
            {
                var f0 = segs[k];
                var c0 = isLeft ? f0.EffClipL : f0.EffClipR;
                if (f0.Skip || !c0.Emit) { k++; continue; }

                var s = k - 1; var e = k;
                var noPark0 = f0.NoPark;
                var noVerge0 = f0.SuppressVerge || noVerge[k];
                var rail0 = rails[k];
                var maxSpan = rail0 ? MaxBarrierSideSpanM : MaxDeckSpanM;

                if (IsFullSimpleClip(c0))
                {
                    while (e + 1 < n && CanMergeSideSeg(g, isLeft, segs, rails, noVerge, edges, bars,
                        s, e + 1, noPark0, noVerge0, rail0, maxSpan)) e++;
                }

                EmitSideCurbAndWalkSpan(verts, g, isLeft, s, e, c0, noPark0, noVerge0, rail0, edges, curbs, bars);
                k = e + 1;
            }
        }

        private static bool CanMergeSideSeg(
            RoadGeom g, bool isLeft, SegEvalFlags[] segs, bool[] rails, bool[] noVerge,
            List<Vector2> edges, Vector2[] bars, int s, int nx, bool noPark0, bool noVerge0, bool rail0, float maxSpan)
        {
            var fn = segs[nx];
            if (fn.Skip || g.Cum[nx] - g.Cum[s] > maxSpan) return false;
            var cn = isLeft ? fn.EffClipL : fn.EffClipR;
            if (!IsFullSimpleClip(cn)) return false;
            if (fn.NoPark != noPark0 || (fn.SuppressVerge || noVerge[nx]) != noVerge0 || rails[nx] != rail0) return false;
            return IsSideSpanLinear(g, isLeft, edges, bars, s, nx, rail0 ? 0.14f : DeckXzTolM);
        }

        private static bool IsSideSpanLinear(
            RoadGeom g, bool isLeft, List<Vector2> edges, Vector2[] bars, int s, int e, float xzTol)
        {
            var span = MathF.Max(1e-4f, g.Cum[e] - g.Cum[s]);
            var yE0 = isLeft ? g.Sections[s].YLeft : g.Sections[s].YRight;
            var yE1 = isLeft ? g.Sections[e].YLeft : g.Sections[e].YRight;
            var yS0 = isLeft ? g.Sections[s].YSideL : g.Sections[s].YSideR;
            var yS1 = isLeft ? g.Sections[e].YSideL : g.Sections[e].YSideR;
            for (var m = s + 1; m < e; m++)
            {
                var t = (g.Cum[m] - g.Cum[s]) / span;
                if (Vector2.Distance(edges[m], Vector2.Lerp(edges[s], edges[e], t)) > xzTol) return false;
                if (Vector2.Distance(bars[m], Vector2.Lerp(bars[s], bars[e], t)) > xzTol * 1.45f) return false;
                var sm = g.Sections[m];
                var yEm = isLeft ? sm.YLeft : sm.YRight;
                var ySm = isLeft ? sm.YSideL : sm.YSideR;
                if (!IsYWithinTol(yEm, yE0 + (yE1 - yE0) * t) || !IsYWithinTol(ySm, yS0 + (yS1 - yS0) * t))
                    return false;
            }
            return true;
        }

        private static void EmitSideCurbAndWalkSpan(
            List<float> verts, RoadGeom g, bool isLeft, int s, int e, SideClipInfo clip,
            bool isNoParkZone, bool suppressVerge, bool emitRail,
            List<Vector2> edges, List<Vector2> curbs, Vector2[] bars)
        {
            var ta = e > s + 1 ? 0f : clip.TA;
            var tb = e > s + 1 ? 1f : clip.TB;
            var secA = LerpCrossSection(g.Sections[s], g.Sections[e], ta);
            var secB = LerpCrossSection(g.Sections[s], g.Sections[e], tb);
            var p0 = Vector2.Lerp(edges[s], edges[e], ta); var p1 = Vector2.Lerp(edges[s], edges[e], tb);
            var c0 = Vector2.Lerp(curbs[s], curbs[e], ta); var c1 = Vector2.Lerp(curbs[s], curbs[e], tb);
            var b0 = Vector2.Lerp(bars[s], bars[e], ta); var b1 = Vector2.Lerp(bars[s], bars[e], tb);
            var n0 = Vector2.Lerp(g.Normals[s], g.Normals[e], ta); var n1 = Vector2.Lerp(g.Normals[s], g.Normals[e], tb);
            var out0 = (isLeft ? -n0 : n0).normalized; var out1 = (isLeft ? -n1 : n1).normalized;
            var yE0 = isLeft ? secA.YLeft : secA.YRight; var yE1 = isLeft ? secB.YLeft : secB.YRight;
            var yS0 = isLeft ? secA.YSideL : secA.YSideR; var yS1 = isLeft ? secB.YSideL : secB.YSideR;

            var (kr, kg, kb) = !g.HasSidewalk ? (0.32f, 0.31f, 0.28f)
                : isNoParkZone ? (0.80f, 0.62f, 0.17f) : (0.45f, 0.44f, 0.42f);
            EmitQuad(verts, p0, yE0, p0, yS0, p1, yS1, p1, yE1, kr * 0.76f, kg * 0.76f, kb * 0.76f);

            var d0 = g.Cum[s] + (g.Cum[e] - g.Cum[s]) * ta;
            var d1 = g.Cum[s] + (g.Cum[e] - g.Cum[s]) * tb;
            var slabShade = (((int)(0.5f * (d0 + d1) / 6.4f)) & 1) == 0 ? 1.0f : 0.945f;
            var (sr, sg, sb) = g.HasSidewalk ? (0.54f * slabShade, 0.53f * slabShade, 0.50f * slabShade) : (0.31f, 0.30f, 0.27f);
            var hasRailBar = g.HasSidewalk && emitRail && (b0 - c0).sqrMagnitude > 1.0f;
            var hasVerge = !suppressVerge && g.Road.roadClass == RoadClass.Local && (b0 - c0).sqrMagnitude >= 0.81f;
            var cIn = new Vector3(kr, kg, kb); var cOut = new Vector3(sr, sg, sb);

            if (!isNoParkZone && hasRailBar)
            {
                var w0 = b0 - out0 * GuardrailBarrierStripM; var w1 = b1 - out1 * GuardrailBarrierStripM;
                EmitSmoothColoredOrientedQuad(verts, p0, yS0, Vector3.up, cIn, w0, yS0, Vector3.up, cOut,
                    w1, yS1, Vector3.up, cOut, p1, yS1, Vector3.up, cIn, isLeft);
                var yb0 = yS0 + GuardrailBarrierLipM; var yb1 = yS1 + GuardrailBarrierLipM;
                EmitQuad(verts, w0, yS0, w0, yb0, w1, yb1, w1, yS1, 0.31f, 0.31f, 0.30f);
                EmitOrientedStripQuad(verts, w0, w1, b0, b1, yb0, yb1, isLeft, 0.38f, 0.38f, 0.37f);
            }
            else if (!isNoParkZone && !hasVerge)
            {
                EmitSmoothColoredOrientedQuad(verts, p0, yS0, Vector3.up, cIn, b0, yS0, Vector3.up, cOut,
                    b1, yS1, Vector3.up, cOut, p1, yS1, Vector3.up, cIn, isLeft);
            }
            else
            {
                EmitOrientedStripQuad(verts, p0, p1, c0, c1, yS0, yS1, isLeft, kr, kg, kb);
                var turfShade = (((int)(0.5f * (d0 + d1) / 8.0f)) & 1) == 0 ? 1.0f : 0.94f;
                EmitSingleSidewalkOrBarrier(verts, g.Road.roadClass, g.HasSidewalk, isLeft, suppressVerge, emitRail,
                    c0, c1, b0, b1, out0, out1, yS0, yS1, sr, sg, sb, 0.24f * turfShade, 0.36f * turfShade, 0.17f * turfShade);
            }

            if (e == s + 1 && !clip.AcuteFork && (clip.CapAtA || clip.CapAtB))
            {
                var segDir = (g.Pts[e] - g.Pts[s]).sqrMagnitude > 1e-4f ? (g.Pts[e] - g.Pts[s]).normalized : Vector2.right;
                if (clip.CapAtA) EmitBullnoseCurbCap(verts, p0, b0, -segDir, yE0, yS0);
                if (clip.CapAtB) EmitBullnoseCurbCap(verts, p1, b1, segDir, yE1, yS1);
            }
        }

        private static void EmitCoalescedSideRibbons(
            List<float> verts, RoadGeom g, bool isLeft, RoadSidePlan plan, SegEvalFlags[] segs)
        {
            var n = g.Pts.Count;
            var berms = isLeft ? plan.BermL : plan.BermR;
            var ribs = isLeft ? plan.RibL : plan.RibR;
            var k = 1;
            while (k < n)
            {
                var f0 = segs[k];
                var c0 = isLeft ? f0.EffClipL : f0.EffClipR;
                if (f0.Skip || !c0.Emit || !berms[k]) { k++; continue; }

                if (c0.TA > 0.001f || c0.TB < 0.999f)
                {
                    EmitSideRibbonSpan(verts, LerpSideRibStation(ribs[k - 1], ribs[k], c0.TA),
                        LerpSideRibStation(ribs[k - 1], ribs[k], c0.TB), isLeft);
                    k++;
                    continue;
                }

                var s = k - 1; var e = k;
                var tier = Math.Max(GetRibTier(ribs[s]), GetRibTier(ribs[e]));
                var minFootY = MathF.Min(ribs[s].YFootBot, ribs[e].YFootBot);
                while (e + 1 < n && CanMergeRibSeg(g, isLeft, segs, berms, ribs, s, e + 1, tier))
                {
                    e++;
                    minFootY = MathF.Min(minFootY, ribs[e].YFootBot);
                }
                var stA = ribs[s]; var stB = ribs[e];
                if (tier < 2 && e > s + 1)
                {
                    stA = stA with { YFootBot = MathF.Min(stA.YFootBot, minFootY) };
                    stB = stB with { YFootBot = MathF.Min(stB.YFootBot, minFootY) };
                }
                EmitSideRibbonSpan(verts, stA, stB, isLeft);
                k = e + 1;
            }
        }

        private static bool CanMergeRibSeg(
            RoadGeom g, bool isLeft, SegEvalFlags[] segs, bool[] berms, SideRibStation[] ribs, int s, int nx, int tier)
        {
            var fn = segs[nx];
            if (fn.Skip || !berms[nx]) return false;
            var cn = isLeft ? fn.EffClipL : fn.EffClipR;
            if (!cn.Emit || cn.TA > 0.001f || cn.TB < 0.999f) return false;
            var maxSpan = tier == 0 ? MaxFlatRibSpanM : tier == 1 ? 16.0f : MaxBarrierSideSpanM;
            if (g.Cum[nx] - g.Cum[s] > maxSpan) return false;
            if (GetRibTier(ribs[nx]) != tier) return false;
            return IsRibSpanLinear(g.Cum, ribs, s, nx, tier);
        }

        private static bool IsRibSpanLinear(float[] cum, SideRibStation[] ribs, int s, int e, int tier)
        {
            var span = MathF.Max(1e-4f, cum[e] - cum[s]);
            var xzTol = tier == 0 ? 0.24f : tier == 1 ? 0.16f : 0.08f;
            var yTol = tier == 0 ? 0.12f : tier == 1 ? 0.08f : 0.05f;
            var a = ribs[s]; var b = ribs[e];
            for (var m = s + 1; m < e; m++)
            {
                var t = (cum[m] - cum[s]) / span;
                var rm = ribs[m];
                if (Vector2.Distance(rm.Edge, Vector2.Lerp(a.Edge, b.Edge, t)) > xzTol) return false;
                if (MathF.Abs(rm.YTop - (a.YTop + (b.YTop - a.YTop) * t)) > yTol) return false;
                if (tier == 2 && (MathF.Abs(rm.WallW - (a.WallW + (b.WallW - a.WallW) * t)) > 0.08f
                    || MathF.Abs(rm.YBase - (a.YBase + (b.YBase - a.YBase) * t)) > yTol))
                    return false;
            }
            return true;
        }
    }
}
