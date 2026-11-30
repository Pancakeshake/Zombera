// RoadMeshStreamBuilder.CornerLanding.cs — Harmonizes adjacent junction-arm sidewalk elevations
// and builds unified watertight concrete corner landings clipped cleanly against both arm sidewalks
// so intersecting approaches never pinch into converging tips, green seams, or detached curb slivers.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float CornerLandingMaxGapM = 8.5f;
        private const float CornerLandingRampM = 6.0f;
        private const float CornerLandingMaxRiseM = 0.28f;
        private const float CornerUnpinchReachM = 7.5f;
        private const float CornerMaxArmClipM = 4.5f;

        private struct CornerSideSpec
        {
            public int StartNeighborPlus1, EndNeighborPlus1;
            public float StartClipM, EndClipM;
            public int StartNeighbor => StartNeighborPlus1 - 1;
            public int EndNeighbor => EndNeighborPlus1 - 1;
            public bool HasStart => StartNeighborPlus1 > 0;
            public bool HasEnd => EndNeighborPlus1 > 0;
        }

        private sealed class CornerLandingData
        {
            public bool Active, UsePivotFan, HasSidewalk;
            public Vector2 EdgeACut, SideACut, EdgeBCut, SideBCut, OuterPivot;
            public float YEdgeACut, YSideACut, YEdgeBCut, YSideBCut, YOuter;
            public List<Vector2> InnerPts;
            public List<float> InnerYs;
            public List<Vector2> OuterPts;
            public List<float> OuterYs;
        }

        private static void HarmonizeJunctionCornerSidewalkHeights(List<JunctionPatch> junctions, RoadGeom[] geoms)
        {
            if (junctions == null) return;
            for (var j = 0; j < junctions.Count; j++)
                HarmonizeSingleJunctionCorners(junctions[j], geoms);
        }

        private static void HarmonizeSingleJunctionCorners(JunctionPatch jp, RoadGeom[] geoms)
        {
            for (var fi = 0; fi < jp.Fillets.Count; fi++)
            {
                var f = jp.Fillets[fi];
                if (f.Skip || f.Points.Count < 2) continue;
                var a = jp.Arms[f.ArmA];
                var b = jp.Arms[f.ArmB];
                if (!a.HasSidewalk || !b.HasSidewalk) continue;
                if (Vector2.Distance(a.SideCCW, b.SideCW) > CornerLandingMaxGapM) continue;
                if (MathF.Abs(a.YSideCCW - b.YSideCW) <= 0.012f) continue;

                var yHi = MathF.Max(a.YSideCCW, b.YSideCW);
                var yLo = MathF.Min(a.YSideCCW, b.YSideCW);
                var yShared = MathF.Max(MathF.Min(yHi, yLo + CornerLandingMaxRiseM), MathF.Max(a.YCCW, b.YCW) + CurbLipHeightM);
                RampArmSidewalkToCorner(geoms[a.RoadIdx], a, true, yShared);
                RampArmSidewalkToCorner(geoms[b.RoadIdx], b, false, yShared);
                jp.Arms[f.ArmA] = a with { YSideCCW = yShared };
                jp.Arms[f.ArmB] = b with { YSideCW = yShared };
            }
        }

        private static void RampArmSidewalkToCorner(RoadGeom g, JunctionArmInfo arm, bool isCcwSide, float targetY)
        {
            if (g.Suppressed || g.Sections == null || g.Pts.Count < 2) return;
            var useLeft = IsArmSideLeft(g, arm, isCcwSide);
            var idx = arm.AtEnd ? g.Pts.Count - 1 : 0;
            var delta = targetY - (useLeft ? g.Sections[idx].YSideL : g.Sections[idx].YSideR);
            if (MathF.Abs(delta) < 0.005f) return;

            var endCum = g.Cum[idx];
            for (var i = 0; i < g.Pts.Count; i++)
            {
                var dist = MathF.Abs(g.Cum[i] - endCum);
                if (dist >= CornerLandingRampM) continue;
                var u = 1f - dist / CornerLandingRampM;
                var w = u * u * (3f - 2f * u);
                var s = g.Sections[i];
                if (useLeft) s.YSideL = MathF.Max(s.YLeft + CurbLipHeightM, s.YSideL + delta * w);
                else s.YSideR = MathF.Max(s.YRight + CurbLipHeightM, s.YSideR + delta * w);
                g.Sections[i] = s;
            }
        }

        private static bool IsArmSideLeft(RoadGeom g, JunctionArmInfo arm, bool isCcwSide)
        {
            var idx = arm.AtEnd ? g.Pts.Count - 1 : 0;
            var leftIsCcw = arm.OutDir.x * (g.Left[idx].y - arm.MouthCenter.y) - arm.OutDir.y * (g.Left[idx].x - arm.MouthCenter.x) > 0f;
            return isCcwSide ? leftIsCcw : !leftIsCcw;
        }

        // --- Unified Junction Corner Landing Planner & Emitter (#6) ---
        private static void PlanJunctionCornerLandings(
            List<JunctionPatch> junctions, RoadGeom[] geoms, RoadSegGrid roadGrid, WorldTerrainSampler terrain)
        {
            if (junctions == null) return;
            for (var j = 0; j < junctions.Count; j++)
            {
                var jp = junctions[j];
                if (jp?.Fillets == null) continue;
                for (var fi = 0; fi < jp.Fillets.Count; fi++)
                    PlanSingleCornerLanding(jp, j, jp.Fillets[fi], junctions, geoms, roadGrid, terrain);
            }
        }

        private static void PlanSingleCornerLanding(
            JunctionPatch jp, int selfJuncIdx, CornerFillet fillet, List<JunctionPatch> allJunctions,
            RoadGeom[] geoms, RoadSegGrid roadGrid, WorldTerrainSampler terrain)
        {
            if (fillet.Skip || fillet.Points.Count < 2) return;
            var armA = jp.Arms[fillet.ArmA];
            var armB = jp.Arms[fillet.ArmB];
            if (IsAcuteJunctionFillet(armA, armB)) return;
            if (!armA.HasSidewalk && !armB.HasSidewalk) return;

            var midFillet = fillet.Points[fillet.Points.Count / 2];
            if (ClearanceToOtherRoadEdge(midFillet, armA.RoadIdx, armB.RoadIdx, roadGrid) < MinRaisedCurbClearM) return;
            if (IsPointInsideAnyJunction(midFillet, allJunctions, selfJuncIdx, -1, 0.10f, roadGrid)) return;

            var gA = geoms[armA.RoadIdx]; var gB = geoms[armB.RoadIdx];
            if (gA.Suppressed || gB.Suppressed || gA.Pts.Count < 2 || gB.Pts.Count < 2) return;
            var aLeft = IsArmSideLeft(gA, armA, true);
            var bLeft = IsArmSideLeft(gB, armB, false);

            UnpinchArmSideNearMouth(gA, armA.AtEnd, aLeft, armB.RoadIdx, roadGrid);
            UnpinchArmSideNearMouth(gB, armB.AtEnd, bLeft, armA.RoadIdx, roadGrid);
            var sideAMouth = GetArmSideList(gA, aLeft)[armA.AtEnd ? gA.Pts.Count - 1 : 0];
            var sideBMouth = GetArmSideList(gB, bLeft)[armB.AtEnd ? gB.Pts.Count - 1 : 0];
            armA = armA with { SideCCW = sideAMouth };
            armB = armB with { SideCW = sideBMouth };
            jp.Arms[fillet.ArmA] = armA;
            jp.Arms[fillet.ArmB] = armB;

            var hasPivot = TrySolveCornerOuterIntersection(armA, armB, out var tA, out var tB, out var rawPivot);
            var usePivot = hasPivot && (tA > 0.02f || tB > 0.02f) && tA < 8.5f && tB < 8.5f;
            var clipA = usePivot ? Math.Clamp(tA, 0f, MathF.Min(CornerMaxArmClipM, gA.TotalLen * 0.35f)) : 0f;
            var clipB = usePivot ? Math.Clamp(tB, 0f, MathF.Min(CornerMaxArmClipM, gB.TotalLen * 0.35f)) : 0f;

            RecordArmCornerSpec(gA, armA.AtEnd, aLeft, armB.RoadIdx, clipA);
            RecordArmCornerSpec(gB, armB.AtEnd, bLeft, armA.RoadIdx, clipB);

            var filletYs = ComputeFilletArcYs(fillet.Points, armA, armB, jp, terrain);
            fillet.Landing = usePivot
                ? BuildPivotCornerLanding(fillet.Points, filletYs, armA, armB, gA, gB, aLeft, bLeft, clipA, clipB, rawPivot, terrain)
                : BuildObtuseCornerLanding(fillet.Points, filletYs, armA, armB, jp.Centre, roadGrid, terrain);
        }

        private static void UnpinchArmSideNearMouth(
            RoadGeom g, bool atEnd, bool isLeft, int neighborRoadIdx, RoadSegGrid grid)
        {
            var sidePts = isLeft ? g.SideL : g.SideR;
            var sign = isLeft ? -1f : 1f;
            var n = g.Pts.Count;
            var endCum = atEnd ? g.TotalLen : 0f;
            for (var i = 0; i < n; i++)
            {
                var distFromMouth = MathF.Abs(g.Cum[i] - endCum);
                if (distFromMouth > CornerUnpinchReachM) continue;
                var curbOff = sign * (g.HalfW[i] + CurbWidthM);
                var skipP = GetSeamSkipPartner(g, g.Cum[i]);
                var curbPt = g.Pts[i] + g.Normals[i] * curbOff;
                var clr = ClearanceToOtherRoadEdge3(curbPt, g.RoadIdx, skipP, neighborRoadIdx, grid);
                var avail = clr < g.SwSpan[i] * 2f + CurbWidthM ? (clr - CurbWidthM) * 0.5f : clr - 0.22f;
                sidePts[i] = g.Pts[i] + g.Normals[i] * (curbOff + sign * Math.Clamp(avail, 0.25f, MathF.Max(0.25f, g.SwSpan[i])));
            }
        }

        private static bool TrySolveCornerOuterIntersection(
            JunctionArmInfo a, JunctionArmInfo b, out float tA, out float tB, out Vector2 pt)
        {
            tA = 0f; tB = 0f; pt = 0.5f * (a.SideCCW + b.SideCW);
            var denom = a.OutDir.x * b.OutDir.y - a.OutDir.y * b.OutDir.x;
            if (denom <= 0.20f) return false;
            var w = b.SideCW - a.SideCCW;
            tA = (w.x * b.OutDir.y - w.y * b.OutDir.x) / denom;
            tB = (w.x * a.OutDir.y - w.y * a.OutDir.x) / denom;
            pt = a.SideCCW + a.OutDir * tA;
            return float.IsFinite(pt.x) && float.IsFinite(pt.y);
        }

        private static void RecordArmCornerSpec(RoadGeom g, bool atEnd, bool isLeft, int neighborRoadIdx, float clipM)
        {
            ref var spec = ref (isLeft ? ref g.CornerL : ref g.CornerR);
            if (atEnd) { spec.EndNeighborPlus1 = neighborRoadIdx + 1; spec.EndClipM = MathF.Max(spec.EndClipM, clipM); }
            else { spec.StartNeighborPlus1 = neighborRoadIdx + 1; spec.StartClipM = MathF.Max(spec.StartClipM, clipM); }
        }

        private static CornerLandingData BuildPivotCornerLanding(
            List<Vector2> fPts, float[] fYs, JunctionArmInfo armA, JunctionArmInfo armB,
            RoadGeom gA, RoadGeom gB, bool aLeft, bool bLeft, float clipA, float clipB,
            Vector2 rawPivot, WorldTerrainSampler terrain)
        {
            SampleArmCut(gA, armA.AtEnd, aLeft, clipA, out var edgeA, out var sideA, out var yEdgeA, out var ySideA);
            SampleArmCut(gB, armB.AtEnd, bLeft, clipB, out var edgeB, out var sideB, out var yEdgeB, out var ySideB);

            var innerPts = new List<Vector2>(fPts.Count + 6);
            var innerYs = new List<float>(fPts.Count + 6);
            AppendArmApproachToMouth(gA, armA.AtEnd, aLeft, clipA, edgeA, yEdgeA, innerPts, innerYs);
            for (var i = 0; i < fPts.Count; i++) AppendUniquePt(innerPts, innerYs, fPts[i], fYs[i]);
            AppendMouthToArmCut(gB, armB.AtEnd, bLeft, clipB, edgeB, yEdgeB, innerPts, innerYs);

            var midSide = 0.5f * (sideA + sideB);
            var pivot = Vector2.Distance(rawPivot, midSide) <= 2.2f ? rawPivot : midSide;
            var midEdge = fPts[fPts.Count / 2];
            if (Vector2.Distance(pivot, midEdge) < 0.45f)
            {
                var outDir = (midSide - midEdge).sqrMagnitude > 1e-4f ? (midSide - midEdge).normalized : (armA.OutDir + armB.OutDir).normalized;
                pivot = midEdge + outDir * 0.85f;
            }
            var maxEdgeY = MathF.Max(yEdgeA, yEdgeB);
            for (var i = 0; i < fYs.Length; i++) if (fYs[i] > maxEdgeY) maxEdgeY = fYs[i];
            var yOuter = MathF.Max(MathF.Max(ySideA, ySideB), MathF.Max(maxEdgeY + CurbLipHeightM, terrain.SampleSurfaceMax(pivot.x, pivot.y) + 0.12f));

            return new CornerLandingData
            {
                Active = true, UsePivotFan = true, HasSidewalk = armA.HasSidewalk || armB.HasSidewalk,
                EdgeACut = edgeA, SideACut = sideA, EdgeBCut = edgeB, SideBCut = sideB, OuterPivot = pivot,
                YEdgeACut = yEdgeA, YSideACut = ySideA, YEdgeBCut = yEdgeB, YSideBCut = ySideB, YOuter = yOuter,
                InnerPts = innerPts, InnerYs = innerYs
            };
        }

        private static CornerLandingData BuildObtuseCornerLanding(
            List<Vector2> fPts, float[] fYs, JunctionArmInfo armA, JunctionArmInfo armB,
            Vector2 centre, RoadSegGrid roadGrid, WorldTerrainSampler terrain)
        {
            var n = fPts.Count;
            var hasSw = armA.HasSidewalk || armB.HasSidewalk;
            var swA = MathF.Max(0.25f, Vector2.Distance(armA.CurbCCW, armA.SideCCW));
            var swB = MathF.Max(0.25f, Vector2.Distance(armB.CurbCW, armB.SideCW));
            var outPts = new List<Vector2>(n);
            var outYs = new List<float>(n);
            for (var i = 0; i < n; i++)
            {
                if (i == 0) { outPts.Add(armA.SideCCW); outYs.Add(armA.YSideCCW); continue; }
                if (i == n - 1) { outPts.Add(armB.SideCW); outYs.Add(armB.YSideCW); continue; }
                var t = (float)i / (n - 1);
                var tang = fPts[i + 1] - fPts[i - 1];
                var outN = tang.sqrMagnitude > 1e-5f ? new Vector2(tang.y, -tang.x).normalized : (fPts[i] - centre).normalized;
                var curb = fPts[i] + outN * CurbWidthM;
                var clr = ClearanceToOtherRoadEdge(curb, armA.RoadIdx, armB.RoadIdx, roadGrid);
                var targetSw = swA + (swB - swA) * t;
                var avail = clr < targetSw * 2f + CurbWidthM ? (clr - CurbWidthM) * 0.5f : clr - 0.20f;
                var side = curb + outN * Math.Clamp(avail, 0.25f, MathF.Max(0.25f, targetSw));
                outPts.Add(side);
                outYs.Add(MathF.Max(fYs[i] + (hasSw ? CurbLipHeightM : 0.02f), terrain.SampleSurfaceMax(side.x, side.y) + 0.14f));
            }
            return new CornerLandingData
            {
                Active = true, UsePivotFan = false, HasSidewalk = hasSw,
                InnerPts = fPts, InnerYs = new List<float>(fYs), OuterPts = outPts, OuterYs = outYs
            };
        }

        private static void EmitUnifiedCornerLanding(
            List<float> verts, CornerLandingData ld, int armRoadA, int armRoadB, int selfJuncIdx,
            List<JunctionPatch> allJunctions, RoadSegGrid roadGrid, WorldTerrainSampler terrain)
        {
            if (ld == null || !ld.Active) return;
            var (kr, kg, kb) = ld.HasSidewalk ? (0.46f, 0.45f, 0.43f) : (0.32f, 0.31f, 0.28f);
            var (sr, sg, sb) = ld.HasSidewalk ? (0.53f, 0.52f, 0.49f) : (0.31f, 0.30f, 0.27f);
            var cIn = new Vector3(kr, kg, kb); var cOut = new Vector3(sr, sg, sb);

            if (ld.UsePivotFan)
            {
                var pts = ld.InnerPts; var ys = ld.InnerYs;
                var m = pts.Count;
                for (var i = 0; i < m - 1; i++)
                {
                    var yTopA = MathF.Max(ys[i] + CurbLipHeightM, ld.YOuter);
                    var yTopB = MathF.Max(ys[i + 1] + CurbLipHeightM, ld.YOuter);
                    EmitQuad(verts, pts[i], ys[i], pts[i], yTopA, pts[i + 1], yTopB, pts[i + 1], ys[i + 1], kr * 0.78f, kg * 0.78f, kb * 0.78f);
                    EmitUpwardCornerTri(verts, ld.OuterPivot, ld.YOuter, cOut, pts[i], yTopA, cIn, pts[i + 1], yTopB, cIn);
                }
                if (Vector2.Distance(ld.SideACut, ld.OuterPivot) > 0.03f)
                    EmitUpwardCornerTri(verts, ld.SideACut, ld.YSideACut, cOut, ld.EdgeACut, MathF.Max(ld.YEdgeACut + CurbLipHeightM, ld.YOuter), cIn, ld.OuterPivot, ld.YOuter, cOut);
                if (Vector2.Distance(ld.SideBCut, ld.OuterPivot) > 0.03f)
                    EmitUpwardCornerTri(verts, ld.OuterPivot, ld.YOuter, cOut, ld.EdgeBCut, MathF.Max(ld.YEdgeBCut + CurbLipHeightM, ld.YOuter), cIn, ld.SideBCut, ld.YSideBCut, cOut);
                return;
            }

            var oPts = ld.OuterPts; var oYs = ld.OuterYs;
            var outDirs = new Vector2[ld.InnerPts.Count];
            for (var i = 0; i < ld.InnerPts.Count; i++)
            {
                var d = oPts[i] - ld.InnerPts[i];
                outDirs[i] = d.sqrMagnitude > 1e-5f ? d.normalized : Vector2.right;
            }
            var filletRib = BuildOpenSideStations(oPts.ToArray(), outDirs, oYs.ToArray(), terrain);
            for (var i = 0; i < ld.InnerPts.Count - 1; i++)
            {
                var p0 = ld.InnerPts[i]; var p1 = ld.InnerPts[i + 1];
                var c0 = p0 + outDirs[i] * MathF.Min(CurbWidthM, Vector2.Distance(p0, oPts[i]) * 0.5f);
                var c1 = p1 + outDirs[i + 1] * MathF.Min(CurbWidthM, Vector2.Distance(p1, oPts[i + 1]) * 0.5f);
                EmitQuad(verts, p0, ld.InnerYs[i], p0, oYs[i], p1, oYs[i + 1], p1, ld.InnerYs[i + 1], kr * 0.78f, kg * 0.78f, kb * 0.78f);
                EmitSmoothColoredQuad(verts, p0, oYs[i], Vector3.up, cIn, p1, oYs[i + 1], Vector3.up, cIn,
                    c1, oYs[i + 1], Vector3.up, cIn, c0, oYs[i], Vector3.up, cIn);
                EmitSmoothColoredQuad(verts, c0, oYs[i], Vector3.up, cOut, c1, oYs[i + 1], Vector3.up, cOut,
                    oPts[i + 1], oYs[i + 1], Vector3.up, cOut, oPts[i], oYs[i], Vector3.up, cOut);
                var midS = 0.5f * (oPts[i] + oPts[i + 1]);
                var midOut = (0.5f * (outDirs[i] + outDirs[i + 1])).normalized;
                if (CanEmitBerm(midS, midOut, armRoadA, armRoadB, selfJuncIdx, -1, roadGrid, allJunctions))
                    EmitSideRibbonSpan(verts, filletRib[i], filletRib[i + 1], true);
            }
        }

        private static void EmitUpwardCornerTri(
            List<float> verts, Vector2 a, float ya, Vector3 ca, Vector2 b, float yb, Vector3 cb, Vector2 c, float yc, Vector3 cc)
        {
            var cr = Cross2(a, b, c);
            if (MathF.Abs(cr) < 1e-4f) return;
            if (cr < 0f)
            {
                EmitVert(verts, a.x, ya, a.y, Vector3.up, ca.x, ca.y, ca.z);
                EmitVert(verts, b.x, yb, b.y, Vector3.up, cb.x, cb.y, cb.z);
                EmitVert(verts, c.x, yc, c.y, Vector3.up, cc.x, cc.y, cc.z);
            }
            else
            {
                EmitVert(verts, a.x, ya, a.y, Vector3.up, ca.x, ca.y, ca.z);
                EmitVert(verts, c.x, yc, c.y, Vector3.up, cc.x, cc.y, cc.z);
                EmitVert(verts, b.x, yb, b.y, Vector3.up, cb.x, cb.y, cb.z);
            }
        }

        private static float[] ComputeFilletArcYs(List<Vector2> pts, JunctionArmInfo armA, JunctionArmInfo armB, JunctionPatch jp, WorldTerrainSampler terrain)
        {
            var n = pts.Count;
            var ys = new float[n];
            ys[0] = armA.YCCW; ys[n - 1] = armB.YCW;
            var resA = armA.YCCW - jp.EvalPlane(pts[0]);
            var resB = armB.YCW - jp.EvalPlane(pts[n - 1]);
            for (var i = 1; i < n - 1; i++)
            {
                var t = (float)i / (n - 1);
                var ySmooth = jp.EvalPlane(pts[i]) + resA * (1f - t) + resB * t;
                ys[i] = MathF.Max(ySmooth, terrain.SampleSurfaceMax(pts[i].x, pts[i].y) + 0.16f);
            }
            return ys;
        }

        private static List<Vector2> GetArmSideList(RoadGeom g, bool isLeft) => isLeft ? g.SideL : g.SideR;
        private static List<Vector2> GetArmEdgeList(RoadGeom g, bool isLeft) => isLeft ? g.Left : g.Right;

        private static void SampleArmCut(
            RoadGeom g, bool atEnd, bool isLeft, float distFromMouth,
            out Vector2 edgePt, out Vector2 sidePt, out float yEdge, out float ySide)
        {
            var target = Math.Clamp(atEnd ? (g.TotalLen - distFromMouth) : distFromMouth, 0f, g.TotalLen);
            var edges = GetArmEdgeList(g, isLeft);
            var sides = GetArmSideList(g, isLeft);
            for (var i = 1; i < g.Cum.Length; i++)
            {
                if (target > g.Cum[i] && i < g.Cum.Length - 1) continue;
                var span = MathF.Max(1e-5f, g.Cum[i] - g.Cum[i - 1]);
                var t = Math.Clamp((target - g.Cum[i - 1]) / span, 0f, 1f);
                edgePt = Vector2.Lerp(edges[i - 1], edges[i], t);
                sidePt = Vector2.Lerp(sides[i - 1], sides[i], t);
                var sec = LerpCrossSection(g.Sections[i - 1], g.Sections[i], t);
                yEdge = isLeft ? sec.YLeft : sec.YRight;
                ySide = isLeft ? sec.YSideL : sec.YSideR;
                return;
            }
            var last = g.Pts.Count - 1;
            edgePt = edges[last]; sidePt = sides[last];
            yEdge = isLeft ? g.Sections[last].YLeft : g.Sections[last].YRight;
            ySide = isLeft ? g.Sections[last].YSideL : g.Sections[last].YSideR;
        }

        private static void AppendArmApproachToMouth(
            RoadGeom g, bool atEnd, bool isLeft, float clipM, Vector2 edgeCut, float yCut,
            List<Vector2> pts, List<float> ys)
        {
            AppendUniquePt(pts, ys, edgeCut, yCut);
            if (clipM <= 0.04f) return;
            var edges = GetArmEdgeList(g, isLeft);
            if (atEnd)
            {
                var startD = g.TotalLen - clipM;
                for (var i = 0; i < g.Cum.Length - 1; i++)
                    if (g.Cum[i] > startD + 0.05f) AppendUniquePt(pts, ys, edges[i], isLeft ? g.Sections[i].YLeft : g.Sections[i].YRight);
            }
            else
            {
                for (var i = g.Cum.Length - 1; i >= 1; i--)
                    if (g.Cum[i] < clipM - 0.05f) AppendUniquePt(pts, ys, edges[i], isLeft ? g.Sections[i].YLeft : g.Sections[i].YRight);
            }
        }

        private static void AppendMouthToArmCut(
            RoadGeom g, bool atEnd, bool isLeft, float clipM, Vector2 edgeCut, float yCut,
            List<Vector2> pts, List<float> ys)
        {
            if (clipM <= 0.04f) return;
            var edges = GetArmEdgeList(g, isLeft);
            if (atEnd)
            {
                var cutD = g.TotalLen - clipM;
                for (var i = g.Cum.Length - 2; i >= 0; i--)
                    if (g.Cum[i] > cutD + 0.05f) AppendUniquePt(pts, ys, edges[i], isLeft ? g.Sections[i].YLeft : g.Sections[i].YRight);
            }
            else
            {
                for (var i = 1; i < g.Cum.Length; i++)
                    if (g.Cum[i] < clipM - 0.05f) AppendUniquePt(pts, ys, edges[i], isLeft ? g.Sections[i].YLeft : g.Sections[i].YRight);
            }
            AppendUniquePt(pts, ys, edgeCut, yCut);
        }

        private static void AppendUniquePt(List<Vector2> pts, List<float> ys, Vector2 p, float y)
        {
            if (pts.Count == 0 || (pts[^1] - p).sqrMagnitude > 0.0016f) { pts.Add(p); ys.Add(y); }
        }

        private static float ClearanceToOtherRoadEdge3(Vector2 p, int skipA, int skipB, int skipC, RoadSegGrid grid)
        {
            if (skipC < 0) return ClearanceToOtherRoadEdge(p, skipA, skipB, grid);
            var minClear = 999f;
            var gx = (int)MathF.Floor(p.x / RoadSegGrid.CellSize);
            var gz = (int)MathF.Floor(p.y / RoadSegGrid.CellSize);
            if (!grid.Cells.TryGetValue(RoadSegGrid.Key(gx, gz), out var list)) return minClear;
            for (var i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (e.RoadIdx == skipA || e.RoadIdx == skipB || e.RoadIdx == skipC) continue;
                var ab = e.B - e.A; var l2 = ab.sqrMagnitude;
                var t = l2 > 1e-5f ? Math.Clamp(Vector2.Dot(p - e.A, ab) / l2, 0f, 1f) : 0f;
                var clear = Vector2.Distance(p, e.A + ab * t) - e.HalfW;
                if (clear < minClear) minClear = clear;
            }
            return minClear;
        }
    }
}
