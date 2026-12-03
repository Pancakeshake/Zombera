// RoadMeshStreamBuilder.Details.cs — Realistic street geometry helpers for RoadMeshStreamBuilder:
// cross-slope crowned road decks, vertical 3D curbs, raised concrete sidewalks with expansion joints,
// exact mouth-locked junction aprons with Bezier curb-return collars, lane markings, and crosswalks.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float CurbLipHeightM = 0.13f;
        private const float SidewalkWidthM = 1.45f;
        private const float ShoulderWidthM = 1.05f;
        private const float EmbankmentReachM = 2.60f;
        private const float EmbankmentDropM = 0.85f;

        private struct CrossSection
        {
            public float YCenter, YLeft, YRight, YSideL, YSideR, YGroundBermL, YGroundBermR;
        }

        private static CrossSection LerpCrossSection(CrossSection a, CrossSection b, float t) => new()
        {
            YCenter = a.YCenter + (b.YCenter - a.YCenter) * t, YLeft = a.YLeft + (b.YLeft - a.YLeft) * t,
            YRight = a.YRight + (b.YRight - a.YRight) * t, YSideL = a.YSideL + (b.YSideL - a.YSideL) * t,
            YSideR = a.YSideR + (b.YSideR - a.YSideR) * t, YGroundBermL = a.YGroundBermL + (b.YGroundBermL - a.YGroundBermL) * t,
            YGroundBermR = a.YGroundBermR + (b.YGroundBermR - a.YGroundBermR) * t
        };

        private static CrossSection SampleCrossSection(
            Vector2 ctr, Vector2 left, Vector2 right, Vector2 sideL, Vector2 sideR, Vector2 bermL, Vector2 bermR,
            float baseProfileY, WorldTerrainSampler terrain, bool hasSidewalk)
        {
            var tyC = terrain.SampleSurfaceMax(ctr.x, ctr.y);
            var tyL = terrain.SampleSurfaceMax(left.x, left.y);
            var tyR = terrain.SampleSurfaceMax(right.x, right.y);
            var tySL = terrain.SampleSurfaceMax(sideL.x, sideL.y);
            var tySR = terrain.SampleSurfaceMax(sideR.x, sideR.y);
            var tyBL = terrain.Sample(bermL.x, bermL.y);
            var tyBR = terrain.Sample(bermR.x, bermR.y);

            var avgLR = 0.5f * (tyL + tyR);
            var terrainDeck = MathF.Max(tyC, avgLR) + 0.14f;
            var deck = MathF.Max(MathF.Min(baseProfileY + 0.06f, terrainDeck + 0.14f), terrainDeck);
            var halfSpan = MathF.Max(2.2f, Vector2.Distance(left, right) * 0.5f);
            var maxTilt = halfSpan * 0.125f;
            var tilt = Math.Clamp((tyR - tyL) * 0.48f, -maxTilt, maxTilt);

            var yL = MathF.Max(deck - tilt, tyL + 0.12f);
            var yR = MathF.Max(deck + tilt, tyR + 0.12f);
            var maxCrossDiff = 2f * maxTilt;
            if (yR - yL > maxCrossDiff) yL = yR - maxCrossDiff;
            else if (yL - yR > maxCrossDiff) yR = yL - maxCrossDiff;
            var yC = MathF.Max(0.5f * (yL + yR) + 0.04f, tyC + 0.16f);

            var curbLift = hasSidewalk ? CurbLipHeightM : 0.02f;
            var ySL = MathF.Max(yL + curbLift, tySL + 0.10f);
            var ySR = MathF.Max(yR + curbLift, tySR + 0.10f);

            return new CrossSection
            {
                YCenter = yC, YLeft = yL, YRight = yR, YSideL = ySL, YSideR = ySR,
                YGroundBermL = tyBL, YGroundBermR = tyBR
            };
        }

        private const float GuardrailJuncSetbackM = 6.5f;
        private const float GuardrailCrosswalkBufferM = 3.2f;
        private const float MinGuardrailMedianClearM = 2.2f;

        private static bool IsSegmentClearForGuardrail(
            RoadGeom g, float dA, float dB, Vector2 midC, CrosswalkPlan cwPlan, List<JunctionPatch> junctions, RoadSegGrid roadGrid)
        {
            if (IsPointInsideAnyJunction(midC, junctions, g.StartJunc, g.EndJunc, 0.35f, roadGrid)) return false;
            if (g.StartJunc >= 0 && dA < GuardrailJuncSetbackM) return false;
            if (g.EndJunc >= 0 && g.TotalLen - dB < GuardrailJuncSetbackM) return false;
            if (cwPlan.HasStart && dA < cwPlan.StartOff + 3.6f + GuardrailCrosswalkBufferM && dB > cwPlan.StartOff - GuardrailCrosswalkBufferM)
                return false;
            if (cwPlan.HasEnd && g.TotalLen - dB < cwPlan.EndOff + 3.6f + GuardrailCrosswalkBufferM && g.TotalLen - dA > cwPlan.EndOff - GuardrailCrosswalkBufferM)
                return false;
            return true;
        }

        private static bool IsSideClearOfMedianForGuardrail(
            float clrMidS, Vector2 midS, Vector2 outDir, int selfIdx, int skipP, RoadSegGrid roadGrid) =>
            clrMidS >= MinGuardrailMedianClearM
            && !IsPointInsideOtherRoad(midS + outDir * 3.5f, selfIdx, skipP, roadGrid, 0.25f);

        private static RoadSidePlan ComputeRoadSidePlan(
            RoadGeom g, List<JunctionPatch> junctions, RoadSegGrid roadGrid, WorldTerrainSampler terrain, CrosswalkPlan cwPlan) =>
            ComputeRoadSidePlanCore(g, junctions, roadGrid, terrain, cwPlan, finalizeBarrier: true);

        private static RoadSidePlan ComputeRoadSidePlanCore(
            RoadGeom g, List<JunctionPatch> junctions, RoadSegGrid roadGrid, WorldTerrainSampler terrain,
            CrosswalkPlan cwPlan, bool finalizeBarrier)
        {
            var n = g.Pts.Count;
            var clipL = new SideClipInfo[n]; var clipR = new SideClipInfo[n];
            var bermL = new bool[n]; var bermR = new bool[n];
            var railL = new bool[n]; var railR = new bool[n];
            var brL = new bool[n]; var brR = new bool[n];
            ResolveRoadAcuteForkSides(g, junctions, out var forkL, out var forkR);
            for (var i = 1; i < n; i++)
            {
                var dA = g.Cum[i - 1]; var dB = g.Cum[i]; var midDist = 0.5f * (dA + dB);
                var midC = 0.5f * (g.Pts[i - 1] + g.Pts[i]);
                var skipP = GetSeamSkipPartner(g, midDist);
                var railOk = IsSegmentClearForGuardrail(g, dA, dB, midC, cwPlan, junctions, roadGrid);
                clipL[i] = TryClipSideInterval(g.Left[i - 1], g.Left[i], g.CurbL[i - 1], g.CurbL[i], g.SideL[i - 1], g.SideL[i],
                    dA, dB, g.TotalLen, forkL, g.CornerL, g.RoadIdx, skipP, g.StartJunc, g.EndJunc, roadGrid, junctions);
                clipR[i] = TryClipSideInterval(g.Right[i - 1], g.Right[i], g.CurbR[i - 1], g.CurbR[i], g.SideR[i - 1], g.SideR[i],
                    dA, dB, g.TotalLen, forkR, g.CornerR, g.RoadIdx, skipP, g.StartJunc, g.EndJunc, roadGrid, junctions);
                var outL = (-0.5f * (g.Normals[i - 1] + g.Normals[i])).normalized;
                var midSL = 0.5f * (g.SideL[i - 1] + g.SideL[i]); var midSR = 0.5f * (g.SideR[i - 1] + g.SideR[i]);
                var clrSL = clipL[i].Emit ? ClearanceToOtherRoadEdge(midSL, g.RoadIdx, skipP, roadGrid) : -1f;
                var clrSR = clipR[i].Emit ? ClearanceToOtherRoadEdge(midSR, g.RoadIdx, skipP, roadGrid) : -1f;
                bermL[i] = clipL[i].Emit && CanEmitBermWithClear(clrSL, midSL, outL, g.RoadIdx, skipP, g.StartJunc, g.EndJunc, roadGrid, junctions);
                bermR[i] = clipR[i].Emit && CanEmitBermWithClear(clrSR, midSR, -outL, g.RoadIdx, skipP, g.StartJunc, g.EndJunc, roadGrid, junctions);
                var okL = railOk && bermL[i] && IsSideClearOfMedianForGuardrail(clrSL, midSL, outL, g.RoadIdx, skipP, roadGrid);
                var okR = railOk && bermR[i] && IsSideClearOfMedianForGuardrail(clrSR, midSR, -outL, g.RoadIdx, skipP, roadGrid);
                EvalRailDrop(okL, g.SideL[i - 1], g.SideL[i], outL, g.Sections[i - 1].YSideL, g.Sections[i].YSideL,
                    g.Sections[i - 1].YGroundBermL, g.Sections[i].YGroundBermL, terrain, out railL[i], out brL[i]);
                EvalRailDrop(okR, g.SideR[i - 1], g.SideR[i], -outL, g.Sections[i - 1].YSideR, g.Sections[i].YSideR,
                    g.Sections[i - 1].YGroundBermR, g.Sections[i].YGroundBermR, terrain, out railR[i], out brR[i]);
            }
            BridgeGuardrailGaps(railL, brL);
            BridgeGuardrailGaps(railR, brR);
            var plan = new RoadSidePlan { ClipL = clipL, ClipR = clipR, BermL = bermL, BermR = bermR, RailL = railL, RailR = railR };
            if (finalizeBarrier) FinalizeGuardrailBarrierLayout(g, ref plan, terrain);
            return plan;
        }

        private static bool CanEmitBerm(
            Vector2 midS, Vector2 outDir, int selfIdx, int skipP, int jA, int jB, RoadSegGrid grid, List<JunctionPatch> juncs) =>
            CanEmitBermWithClear(ClearanceToOtherRoadEdge(midS, selfIdx, skipP, grid), midS, outDir, selfIdx, skipP, jA, jB, grid, juncs);

        private static bool CanEmitBermWithClear(
            float clrMidS, Vector2 midS, Vector2 outDir, int selfIdx, int skipP, int jA, int jB, RoadSegGrid grid, List<JunctionPatch> juncs)
        {
            if (clrMidS < MinRaisedCurbClearM) return false;
            var nearOut = midS + outDir * 1.15f; var farOut = midS + outDir * 2.40f;
            if (IsPointInsideOtherRoad(nearOut, selfIdx, skipP, grid, 0.35f) || IsPointInsideOtherRoad(farOut, selfIdx, skipP, grid, 0.25f)) return false;
            return !IsPointInsideAnyJunction(nearOut, juncs, jA, jB, 0.05f, grid);
        }

        private static void EvalRailDrop(
            bool eligible, Vector2 s0, Vector2 s1, Vector2 outDir, float yS0, float yS1, float yB0, float yB1,
            WorldTerrainSampler terrain, out bool trigger, out bool canBridge)
        {
            if (!eligible) { trigger = false; canBridge = false; return; }
            var localDrop = MathF.Max(MathF.Max(0f, yS0 - yB0), MathF.Max(0f, yS1 - yB1));
            var midS = 0.5f * (s0 + s1);
            var midY = 0.5f * (yS0 + yS1);
            var edgeDrop = MathF.Max(MathF.Max(0f, yS0 - terrain.Sample(s0.x, s0.y)), MathF.Max(0f, yS1 - terrain.Sample(s1.x, s1.y)));
            var drop15 = SampleOutDrop(midS, outDir, 1.5f, midY, terrain);
            var drop35 = SampleOutDrop(midS, outDir, 3.5f, midY, terrain);
            var drop55 = SampleOutDrop(midS, outDir, 5.5f, midY, terrain);
            var drop90 = SampleOutDrop(midS, outDir, 9.0f, midY, terrain);
            var drop140 = SampleOutDrop(midS, outDir, 14.0f, midY, terrain);
            var drop185 = SampleOutDrop(midS, outDir, 18.5f, midY, terrain);
            var drop240 = SampleOutDrop(midS, outDir, 24.0f, midY, terrain);
            var steepLocal = localDrop > 0.78f || edgeDrop > 0.68f || drop15 > 0.78f || drop35 > 1.05f || drop55 > 1.10f || drop90 > 2.15f;
            var hillDrop = drop55 > 0.60f && drop90 > 0.92f && drop140 > 1.75f;
            var benchHillDrop = (drop140 > 0.90f && drop185 > 1.38f && drop240 > 1.98f && drop240 - drop90 > 1.45f)
                || (drop185 > 1.75f && drop185 - drop90 > 1.15f && drop240 > 2.65f);
            trigger = steepLocal || hillDrop || benchHillDrop;
            canBridge = trigger || localDrop > 0.55f || drop35 > 0.65f || drop55 > 0.75f || drop90 > 1.50f
                || (drop140 > 1.00f && drop185 > 1.55f && drop240 > 2.20f);
        }

        private static float SampleOutDrop(Vector2 midS, Vector2 outDir, float dist, float midY, WorldTerrainSampler terrain)
        {
            var p = midS + outDir * dist;
            return midY - terrain.Sample(p.x, p.y);
        }

        private static void BridgeGuardrailGaps(bool[] rail, bool[] canBridge)
        {
            var orig = (bool[])rail.Clone();
            for (var i = 2; i < rail.Length - 1; i++)
            {
                if (orig[i] || !canBridge[i]) continue;
                var prev = orig[i - 1] || (i >= 3 && orig[i - 2]);
                var next = orig[i + 1] || (i + 2 < rail.Length && orig[i + 2]);
                if (prev && next) rail[i] = true;
            }
        }

        private static void EmitJunctionCurbApron(
            List<float> verts, JunctionPatch jp, int selfJuncIdx,
            List<JunctionPatch> allJunctions, RoadSegGrid roadGrid, WorldTerrainSampler terrain)
        {
            var centre = jp.Centre;
            var tyC = terrain.SampleSurfaceMax(centre.x, centre.y);
            var cyPlane = float.IsFinite(jp.PlaneC0) ? jp.PlaneC0 : (float.IsFinite(jp.Y) ? jp.Y : tyC + 0.18f);
            var cy = MathF.Max(cyPlane, tyC + 0.16f);
            var planeLift = MathF.Max(0f, cy - cyPlane);
            if (jp.DirtOnly)
            {
                EmitDirtJunction(verts, jp, cy, terrain);
                return;
            }

            // 1. Exact plane-fitted arm-mouth fan triangles with shared upward normal — 0mm seam gap, zero shading ridges!
            for (var k = 0; k < jp.Arms.Count; k++)
            {
                var arm = jp.Arms[k];
                if (MathF.Abs(Cross2(centre, arm.MouthCW, arm.MouthCenter)) > 1e-4f)
                    EmitTriNormal(verts, centre.x, cy, centre.y, arm.MouthCW.x, arm.YCW, arm.MouthCW.y,
                        arm.MouthCenter.x, arm.YCenter, arm.MouthCenter.y, jp.PlaneNx, jp.PlaneNy, jp.PlaneNz, 0.21f, 0.22f, 0.25f);
                if (MathF.Abs(Cross2(centre, arm.MouthCenter, arm.MouthCCW)) > 1e-4f)
                    EmitTriNormal(verts, centre.x, cy, centre.y, arm.MouthCenter.x, arm.YCenter, arm.MouthCenter.y,
                        arm.MouthCCW.x, arm.YCCW, arm.MouthCCW.y, jp.PlaneNx, jp.PlaneNy, jp.PlaneNz, 0.21f, 0.22f, 0.25f);
            }
            EmitManholeCover(verts, centre + new Vector2(0.75f, -0.65f), jp, planeLift + 0.025f);

            // 2. Smooth quadratic-Bezier corner fillets + unified watertight concrete corner landings (#6)
            for (var f = 0; f < jp.Fillets.Count; f++)
            {
                var fillet = jp.Fillets[f];
                if (fillet.Skip || fillet.Points.Count < 2) continue;
                EmitFilletFanAndCollar(verts, fillet, jp.Arms[fillet.ArmA], jp.Arms[fillet.ArmB],
                    jp, cy, selfJuncIdx, allJunctions, roadGrid, terrain);
            }
            EmitJunctionThroughLaneGuides(verts, jp, planeLift + 0.028f);
        }

        private static CornerFillet BuildCornerFillet(int idxA, int idxB, JunctionArmInfo a, JunctionArmInfo b, Vector2 centre)
        {
            var fillet = new CornerFillet { ArmA = idxA, ArmB = idxB };
            var p0 = a.MouthCCW; var p1 = b.MouthCW;
            var dAngle = b.Angle - a.Angle;
            if (dAngle <= 0f) dAngle += MathF.PI * 2f;

            var chordLen = Vector2.Distance(p0, p1);
            if (chordLen < 0.22f || (dAngle < MathF.PI * 0.95f && Cross2(centre, p0, p1) <= 0.02f))
            {
                fillet.Skip = true;
                return fillet;
            }

            Vector2 ctrl;
            if (dAngle > 3.55f)
            {
                var midAng = a.Angle + dAngle * 0.5f;
                ctrl = centre + new Vector2(MathF.Cos(midAng), MathF.Sin(midAng)) * (MathF.Max(a.HalfW, b.HalfW) * 1.10f);
            }
            else
            {
                ctrl = SolveFilletControlPoint(p0, -a.OutDir, p1, -b.OutDir, centre, chordLen, MathF.Min(a.TrimDist, b.TrimDist));
            }

            var steps = chordLen < 2.0f ? 2 : 3;
            for (var s = 0; s <= steps; s++)
            {
                var t = (float)s / steps; var inv = 1f - t;
                fillet.Points.Add(inv * inv * p0 + 2f * inv * t * ctrl + t * t * p1);
            }
            return fillet;
        }

        private static Vector2 SolveFilletControlPoint(
            Vector2 p0, Vector2 t0, Vector2 p1, Vector2 t1, Vector2 centre, float chordLen, float minTrim)
        {
            var mid = 0.5f * (p0 + p1);
            var denom = t0.x * t1.y - t0.y * t1.x;
            if (MathF.Abs(denom) < 0.14f) return mid;
            var w = p1 - p0;
            var s = (w.x * t1.y - w.y * t1.x) / denom;
            var u = (w.x * t0.y - w.y * t0.x) / denom;
            if (s <= 0.05f || u <= 0.05f) return mid;

            var lim = MathF.Min(chordLen * 0.80f, MathF.Max(1.0f, minTrim * 0.90f));
            var q = (s <= lim && u <= lim)
                ? p0 + t0 * s
                : 0.5f * (p0 + t0 * MathF.Min(s, chordLen * 0.38f) + p1 + t1 * MathF.Min(u, chordLen * 0.38f));

            if (Cross2(centre, p0, q) < -0.05f || Cross2(centre, q, p1) < -0.05f || (q - centre).sqrMagnitude < 0.25f)
                return mid;
            return q;
        }

        private static void EmitFilletFanAndCollar(
            List<float> verts, CornerFillet fillet, JunctionArmInfo armA, JunctionArmInfo armB,
            JunctionPatch jp, float cy, int selfJuncIdx,
            List<JunctionPatch> allJunctions, RoadSegGrid roadGrid, WorldTerrainSampler terrain)
        {
            var pts = fillet.Points;
            var centre = jp.Centre;
            var ys = ComputeFilletArcYs(pts, armA, armB, jp, terrain);

            // Smooth plane-fitted asphalt fan filling the exact Bezier fillet arc with shared upward normal
            for (var i = 0; i < pts.Count - 1; i++)
                if (MathF.Abs(Cross2(centre, pts[i], pts[i + 1])) > 1e-4f)
                    EmitTriNormal(verts, centre.x, cy, centre.y, pts[i].x, ys[i], pts[i].y,
                        pts[i + 1].x, ys[i + 1], pts[i + 1].y, jp.PlaneNx, jp.PlaneNy, jp.PlaneNz, 0.21f, 0.22f, 0.25f);

            if (!IsAcuteJunctionFillet(armA, armB) && fillet.Landing != null && fillet.Landing.Active)
                EmitUnifiedCornerLanding(verts, fillet.Landing, armA.RoadIdx, armB.RoadIdx, selfJuncIdx, allJunctions, roadGrid, terrain);
        }

        private static void EmitManholeCover(List<float> verts, Vector2 center, JunctionPatch jp, float lift)
        {
            const float r = 0.42f;
            var p0 = new Vector2(center.x - r, center.y - r);
            var p1 = new Vector2(center.x + r, center.y - r);
            var p2 = new Vector2(center.x + r, center.y + r);
            var p3 = new Vector2(center.x - r, center.y + r);
            EmitTriNormal(verts, p0.x, jp.EvalPlane(p0) + lift, p0.y, p1.x, jp.EvalPlane(p1) + lift, p1.y,
                p2.x, jp.EvalPlane(p2) + lift, p2.y, jp.PlaneNx, jp.PlaneNy, jp.PlaneNz, 0.15f, 0.16f, 0.18f);
            EmitTriNormal(verts, p0.x, jp.EvalPlane(p0) + lift, p0.y, p2.x, jp.EvalPlane(p2) + lift, p2.y,
                p3.x, jp.EvalPlane(p3) + lift, p3.y, jp.PlaneNx, jp.PlaneNy, jp.PlaneNz, 0.15f, 0.16f, 0.18f);
        }

        private static void EmitJunctionThroughLaneGuides(List<float> verts, JunctionPatch jp, float lift)
        {
            if ((jp.Arms.Count < 4 && jp.BoundRadius < 9.0f) || !TryFindThroughArmPair(jp.Arms, out var a, out var b)) return;
            var span = Vector2.Distance(a.MouthCenter, b.MouthCenter);
            if (span < 13.5f) return;
            var segs = Math.Clamp((int)MathF.Floor(span / 2.6f), 4, 10);
            for (var k = 1; k < segs; k++)
            {
                var p0 = Vector2.Lerp(a.MouthCenter, b.MouthCenter, (k - 0.24f) / segs);
                var p1 = Vector2.Lerp(a.MouthCenter, b.MouthCenter, (k + 0.24f) / segs);
                var d = p1 - p0;
                if (d.sqrMagnitude < 0.04f) continue;
                var right = new Vector2(-d.y, d.x).normalized;
                EmitStripeRibbon(verts, p0, p1, right, 0.062f, jp.EvalPlane(p0) + lift, jp.EvalPlane(p1) + lift, 0.78f, 0.80f, 0.82f);
            }
        }

        private static bool TryFindThroughArmPair(List<JunctionArmInfo> arms, out JunctionArmInfo bestA, out JunctionArmInfo bestB)
        {
            bestA = default; bestB = default;
            var bestScore = -1e9f;
            for (var i = 0; i < arms.Count; i++)
            for (var j = i + 1; j < arms.Count; j++)
            {
                var dot = Vector2.Dot(arms[i].OutDir, arms[j].OutDir);
                if (dot > -0.82f || MathF.Abs(arms[i].HalfW - arms[j].HalfW) > 1.2f) continue;
                var score = (arms[i].HalfW + arms[j].HalfW) - dot * 4.0f;
                if (score > bestScore) { bestScore = score; bestA = arms[i]; bestB = arms[j]; }
            }
            return bestScore > -1e8f;
        }

        private static bool IsCrosswalkBackedByValidPedestrianRoutes(
            RoadGeom g, float distAlong, bool fromStart, RoadGeom[] geoms, List<JunctionPatch> junctions,
            RoadSidePlan[] sidePlans, BuildingGuardGrid bldgGrid, WorldTerrainSampler terrain)
        {
            if (!HasBothSidewalksAtCrosswalk(g, distAlong, fromStart, sidePlans[g.RoadIdx])) return false;
            var jIdx = fromStart ? g.StartJunc : g.EndJunc;
            if (jIdx < 0 || jIdx >= junctions.Count) return true;
            var jp = junctions[jIdx];
            if (jp == null || jp.Arms.Count != 3 || !TryClassifyTJunction(jp, g.RoadIdx, !fromStart, out var isThroughArm, out var backDir)) return true;
            if (!isThroughArm || !IsRuralHillsideBackSide(jp, backDir, geoms, sidePlans, terrain)) return true;
            return HasBuildingOnBackHalfPlane(jp.Centre, backDir, bldgGrid, 52.0f);
        }

        private static bool HasBothSidewalksAtCrosswalk(RoadGeom g, float distAlong, bool fromStart, RoadSidePlan sp)
        {
            if (!g.HasSidewalk || sp.ClipL == null || sp.ClipR == null) return false;
            var dMid = Math.Clamp(StepInward(distAlong, fromStart, 1.88f), 0f, g.TotalLen);
            var seg = 1;
            for (var i = 1; i < g.Cum.Length; i++) { seg = i; if (dMid <= g.Cum[i]) break; }
            var distFromEnd = fromStart ? dMid : (g.TotalLen - dMid);
            var okL = sp.ClipL[seg].Emit || (fromStart ? (g.CornerL.HasStart && distFromEnd <= g.CornerL.StartClipM + 0.5f) : (g.CornerL.HasEnd && distFromEnd <= g.CornerL.EndClipM + 0.5f));
            var okR = sp.ClipR[seg].Emit || (fromStart ? (g.CornerR.HasStart && distFromEnd <= g.CornerR.StartClipM + 0.5f) : (g.CornerR.HasEnd && distFromEnd <= g.CornerR.EndClipM + 0.5f));
            return okL && okR;
        }

        private static bool TryClassifyTJunction(
            JunctionPatch jp, int roadIdx, bool atEnd, out bool isThroughArm, out Vector2 backDir)
        {
            isThroughArm = false; backDir = Vector2.zero;
            int thruA = -1, thruB = -1;
            var minDot = -0.72f;
            for (var i = 0; i < 3; i++)
            for (var j = i + 1; j < 3; j++)
            {
                var dot = Vector2.Dot(jp.Arms[i].OutDir, jp.Arms[j].OutDir);
                if (dot < minDot) { minDot = dot; thruA = i; thruB = j; }
            }
            if (thruA < 0) return false;
            backDir = -jp.Arms[3 - thruA - thruB].OutDir;
            var a = jp.Arms[thruA]; var b = jp.Arms[thruB];
            isThroughArm = (a.RoadIdx == roadIdx && a.AtEnd == atEnd) || (b.RoadIdx == roadIdx && b.AtEnd == atEnd);
            return true;
        }

        private static bool IsRuralHillsideBackSide(
            JunctionPatch jp, Vector2 backDir, RoadGeom[] geoms, RoadSidePlan[] sidePlans, WorldTerrainSampler terrain)
        {
            for (var i = 0; i < jp.Arms.Count; i++)
            {
                var arm = jp.Arms[i];
                if (HasGuardrailNearEnd(geoms[arm.RoadIdx], sidePlans[arm.RoadIdx], arm.AtEnd, 28.0f)) return true;
            }
            var probe = jp.Centre + backDir * 16.0f;
            return MathF.Abs(terrain.Sample(probe.x, probe.y) - jp.Y) >= 3.2f;
        }

        private static bool HasGuardrailNearEnd(RoadGeom g, RoadSidePlan sp, bool atEnd, float reachM)
        {
            if (g.Cum == null || g.Cum.Length < 2) return false;
            for (var i = 1; i < g.Cum.Length; i++)
            {
                var d = atEnd ? (g.TotalLen - g.Cum[i - 1]) : g.Cum[i];
                if (d > reachM) continue;
                if ((sp.RailL != null && sp.RailL[i]) || (sp.RailR != null && sp.RailR[i])) return true;
            }
            return false;
        }

        private static bool HasBuildingOnBackHalfPlane(Vector2 centre, Vector2 backDir, BuildingGuardGrid grid, float radiusM)
        {
            if (grid == null) return false;
            var r2 = radiusM * radiusM;
            var span = (int)MathF.Ceiling(radiusM / BldgGuardCellM);
            var gx0 = (int)MathF.Floor(centre.x / BldgGuardCellM);
            var gz0 = (int)MathF.Floor(centre.y / BldgGuardCellM);
            for (var ox = -span; ox <= span; ox++)
            for (var oz = -span; oz <= span; oz++)
                if (grid.Cells.TryGetValue(BuildingGuardGrid.Key(gx0 + ox, gz0 + oz), out var list))
                    for (var i = 0; i < list.Count; i++)
                    {
                        var dx = list[i].X - centre.x; var dz = list[i].Z - centre.y;
                        if (dx * dx + dz * dz <= r2 && dx * backDir.x + dz * backDir.y >= -4.0f) return true;
                    }
            return false;
        }
    }
}
