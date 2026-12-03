// RoadMeshStreamBuilder.StreetCraft.cs — High-craft urban & highway street details:
// dark rain-gutter edge channels, suburban grassy boulevard verges on local streets,
// ADA yellow tactile crosswalk warning pads, cast-iron storm drains & manhole covers,
// painted lane arrows, W-beam guardrails, and continuous hillside retaining walls and shoulders.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float VergeWidthM = 0.88f;
        private const float FootingEmbedM = 1.35f;

        private static void EmitSingleSidewalkOrBarrier(
            List<float> verts, RoadClass cls, bool hasSidewalk, bool isLeft, bool suppressVerge, bool emitRail,
            Vector2 c0, Vector2 c1, Vector2 s0, Vector2 s1, Vector2 out0, Vector2 out1,
            float y0, float y1, float sr, float sg, float sb, float tr, float tg, float tb)
        {
            if (hasSidewalk && emitRail && (s0 - c0).sqrMagnitude > 1.0f)
            {
                var w0 = s0 - out0 * GuardrailBarrierStripM;
                var w1 = s1 - out1 * GuardrailBarrierStripM;
                EmitOrientedStripQuad(verts, c0, c1, w0, w1, y0, y1, isLeft, sr, sg, sb);
                var yb0 = y0 + GuardrailBarrierLipM; var yb1 = y1 + GuardrailBarrierLipM;
                EmitQuad(verts, w0, y0, w0, yb0, w1, yb1, w1, y1, 0.31f, 0.31f, 0.30f);
                EmitOrientedStripQuad(verts, w0, w1, s0, s1, yb0, yb1, isLeft, 0.38f, 0.38f, 0.37f);
                return;
            }
            var wideVerge = !suppressVerge && cls == RoadClass.Local && (s0 - c0).sqrMagnitude >= 0.81f;
            if (wideVerge)
            {
                var v0 = Vector2.Lerp(c0, s0, 0.40f); var v1 = Vector2.Lerp(c1, s1, 0.40f);
                EmitOrientedStripQuad(verts, c0, c1, v0, v1, y0 - 0.01f, y1 - 0.01f, isLeft, tr, tg, tb);
                EmitOrientedStripQuad(verts, v0, v1, s0, s1, y0, y1, isLeft, sr, sg, sb);
                return;
            }
            EmitOrientedStripQuad(verts, c0, c1, s0, s1, y0, y1, isLeft, sr, sg, sb);
        }

        private static void EmitOrientedStripQuad(
            List<float> verts, Vector2 in0, Vector2 in1, Vector2 out0, Vector2 out1,
            float y0, float y1, bool isLeft, float r, float g, float b)
        {
            if (isLeft) EmitQuad(verts, out0, y0, in0, y0, in1, y1, out1, y1, r, g, b);
            else EmitQuad(verts, in0, y0, out0, y0, out1, y1, in1, y1, r, g, b);
        }

        private static void EmitBullnoseCurbCap(
            List<float> verts, Vector2 edgePt, Vector2 sidePt, Vector2 capDir, float yDeck, float yTop)
        {
            var across = sidePt - edgePt; var span = across.magnitude;
            if (span < 0.35f || capDir.sqrMagnitude < 1e-4f) return;
            var uAxis = across / span; var vAxis = capDir.normalized;
            var rad = Math.Clamp(span * 0.45f, 0.18f, 0.45f);
            var ctr = 0.5f * (edgePt + sidePt);
            const int segs = 2;
            for (var i = 0; i < segs; i++)
            {
                var a0 = MathF.PI * i / segs; var a1 = MathF.PI * (i + 1) / segs;
                var p0 = ctr - uAxis * (MathF.Cos(a0) * rad) + vAxis * (MathF.Sin(a0) * rad);
                var p1 = ctr - uAxis * (MathF.Cos(a1) * rad) + vAxis * (MathF.Sin(a1) * rad);
                EmitTri(verts, ctr.x, yTop, ctr.y, p0.x, yTop, p0.y, p1.x, yTop, p1.y, 0.50f, 0.49f, 0.46f);
                EmitQuad(verts, p0, yDeck, p0, yTop, p1, yTop, p1, yDeck, 0.44f, 0.43f, 0.41f);
            }
        }

        private readonly record struct SideRibStation(
            Vector2 Edge, Vector2 Cop, Vector2 CopBot, Vector2 Mid, Vector2 Base, Vector2 FootToe,
            float YTop, float YCop, float YMid, float YBase, float YFootBot, float WallW,
            Vector3 NUp, Vector3 NCop, Vector3 NWall, Vector3 NPlinth)
        {
            internal float YSkirtToe { get; init; }
        }

        private static SideRibStation[] BuildRoadSideStations(
            RoadGeom g, bool[] berm, bool isLeft, WorldTerrainSampler terrain) =>
            BuildRoadSideStationsWithEdges(g, berm, isLeft, isLeft ? g.SideL : g.SideR, null, terrain);

        private static SideRibStation[] BuildRoadSideStationsWithEdges(
            RoadGeom g, bool[] berm, bool isLeft, IReadOnlyList<Vector2> edges, float[] yLift, WorldTerrainSampler terrain)
        {
            var n = g.Pts.Count;
            var outDirs = new Vector2[n]; var yEdges = new float[n]; var rawSev = new float[n];
            for (var i = 0; i < n; i++)
            {
                outDirs[i] = (isLeft ? -g.Normals[i] : g.Normals[i]).normalized;
                yEdges[i] = (isLeft ? g.Sections[i].YSideL : g.Sections[i].YSideR) + (yLift != null ? yLift[i] : 0f);
                var yBerm = isLeft ? g.Sections[i].YGroundBermL : g.Sections[i].YGroundBermR;
                rawSev[i] = MathF.Max(SampleStationSeverity(edges[i], outDirs[i], yEdges[i], terrain), MathF.Max(0f, yEdges[i] - yBerm) * 0.90f);
            }
            var wallW = ComputeSmoothedWallWeights(rawSev, berm, g.StartSeam is { Active: true }, g.EndSeam is { Active: true });
            return FinalizeSideStations(edges, outDirs, yEdges, wallW, terrain);
        }

        private static SideRibStation[] BuildOpenSideStations(
            Vector2[] edges, Vector2[] outDirs, float[] yEdges, WorldTerrainSampler terrain)
        {
            var n = edges.Length;
            var rawSev = new float[n];
            for (var i = 0; i < n; i++) rawSev[i] = SampleStationSeverity(edges[i], outDirs[i], yEdges[i], terrain);
            SmoothValues(rawSev, 3);
            var wallW = new float[n];
            for (var i = 0; i < n; i++) wallW[i] = SmoothStep((rawSev[i] - 0.50f) / 0.75f);
            return FinalizeSideStations(edges, outDirs, yEdges, wallW, terrain);
        }

        private static SideRibStation BuildSingleSideStation(
            Vector2 edge, Vector2 outDir, float yEdge, WorldTerrainSampler terrain)
        {
            var wallW = SmoothStep((SampleStationSeverity(edge, outDir, yEdge, terrain) - 0.50f) / 0.75f);
            ComputeStationProfile(edge, outDir, yEdge, wallW, terrain,
                out var cop, out var copBot, out var mid, out var basePt, out var footToe,
                out var yTop, out var yCop, out var yBase, out var yFootBot);
            return PackSideStation(edge, outDir, cop, copBot, mid, basePt, footToe, yTop, yCop, yBase, yFootBot, wallW, terrain);
        }

        private static float SampleStationSeverity(Vector2 edge, Vector2 outDir, float yEdge, WorldTerrainSampler terrain)
        {
            var eDrop = MathF.Max(0f, yEdge - terrain.Sample(edge.x, edge.y));
            var pOut = edge + outDir * 2.40f;
            var tDrop = MathF.Max(0f, yEdge - terrain.Sample(pOut.x, pOut.y));
            return MathF.Max(eDrop, tDrop * 0.85f);
        }

        private static float[] ComputeSmoothedWallWeights(
            float[] rawSev, bool[] berm, bool hasSeamStart, bool hasSeamEnd)
        {
            var n = rawSev.Length;
            var sev = (float[])rawSev.Clone();
            SmoothValues(sev, 4);
            var w = new float[n];
            for (var i = 0; i < n; i++) w[i] = SmoothStep((sev[i] - 0.50f) / 0.75f);
            for (var i = 1; i < n - 1; i++) if (berm[i] != berm[i + 1]) w[i] *= 0.25f;
            if (!hasSeamStart && n > 1 && !berm[1]) w[0] = 0f;
            if (!hasSeamEnd && n > 1 && !berm[n - 1]) w[n - 1] = 0f;
            SmoothValues(w, 2);
            return w;
        }

        private static void SmoothValues(float[] vals, int passes, bool lowerEnvelope = false)
        {
            var n = vals.Length;
            if (n < 3) return;
            var tmp = new float[n];
            for (var p = 0; p < passes; p++)
            {
                var s0 = 0.75f * vals[0] + 0.25f * vals[1];
                var sN = 0.75f * vals[n - 1] + 0.25f * vals[n - 2];
                tmp[0] = lowerEnvelope ? MathF.Min(vals[0], s0) : s0;
                tmp[n - 1] = lowerEnvelope ? MathF.Min(vals[n - 1], sN) : sN;
                for (var i = 1; i < n - 1; i++)
                {
                    var s = 0.25f * vals[i - 1] + 0.50f * vals[i] + 0.25f * vals[i + 1];
                    tmp[i] = lowerEnvelope ? MathF.Min(vals[i], s) : s;
                }
                Array.Copy(tmp, vals, n);
            }
        }

        private static SideRibStation[] FinalizeSideStations(
            IReadOnlyList<Vector2> edges, Vector2[] outDirs, float[] yEdges, float[] wallW, WorldTerrainSampler terrain)
        {
            var n = edges.Count;
            var cop = new Vector2[n]; var copBot = new Vector2[n]; var mid = new Vector2[n];
            var basePt = new Vector2[n]; var footToe = new Vector2[n];
            var yTop = new float[n]; var yCop = new float[n]; var yBase = new float[n]; var yFoot = new float[n];
            for (var i = 0; i < n; i++)
                ComputeStationProfile(edges[i], outDirs[i], yEdges[i], wallW[i], terrain,
                    out cop[i], out copBot[i], out mid[i], out basePt[i], out footToe[i],
                    out yTop[i], out yCop[i], out yBase[i], out yFoot[i]);
            SmoothValues(yBase, 2, lowerEnvelope: true);
            SmoothValues(yFoot, 2, lowerEnvelope: true);
            var res = new SideRibStation[n];
            for (var i = 0; i < n; i++)
                res[i] = PackSideStation(edges[i], outDirs[i], cop[i], copBot[i], mid[i], basePt[i], footToe[i],
                    yTop[i], yCop[i], Math.Clamp(yBase[i], yFoot[i] + 0.30f, yCop[i] - 0.12f), yFoot[i], wallW[i], terrain);
            return res;
        }

        private const float DeepOuterDropThreshM = 0.35f;

        private static float ComputeRetainBlend(SideRibStation st)
        {
            var exposedDrop = MathF.Max(0f, st.YTop - st.YBase - 0.10f);
            var dropW = SmoothStep((exposedDrop - 0.28f) / 0.26f);
            return MathF.Max(Math.Clamp(st.WallW, 0f, 1f), dropW);
        }

        private static int GetRibTier(SideRibStation st) =>
            st.WallW >= 0.25f ? 2 : (st.YTop - st.YBase) > DeepOuterDropThreshM + 0.10f ? 1 : 0;

        private static bool IsSimpleSkirtStation(SideRibStation st) => GetRibTier(st) == 0;

        private static void ComputeStationProfile(
            Vector2 edge, Vector2 outDir, float yEdge, float wallW, WorldTerrainSampler terrain,
            out Vector2 cop, out Vector2 copBot, out Vector2 mid, out Vector2 basePt, out Vector2 footToe,
            out float yTop, out float yCop, out float yBase, out float yFootBot)
        {
            var w = Math.Clamp(wallW, 0f, 1f);
            var gEdge = terrain.Sample(edge.x, edge.y);
            var dropW = SmoothStep((MathF.Max(0f, yEdge - gEdge) - 0.30f) / 0.32f) * 0.65f;
            var profW = MathF.Max(w, dropW);
            yTop = yEdge + 0.010f * w;
            cop = edge + outDir * (0.05f + 0.08f * profW);
            copBot = cop + outDir * (0.02f + 0.02f * profW);
            yCop = yEdge - (0.11f + 0.03f * profW);
            var batter = 0.20f + 0.34f * profW;
            basePt = copBot + outDir * batter;
            mid = Vector2.Lerp(copBot, basePt, 0.50f);
            footToe = basePt + outDir * (0.18f + 0.24f * profW);

            var gBase = terrain.Sample(basePt.x, basePt.y);
            var gFoot = terrain.Sample(footToe.x, footToe.y);
            var pOut = footToe + outDir * 0.65f;
            var gOut = terrain.Sample(pOut.x, pOut.y);
            var gMin = MathF.Min(MathF.Min(gEdge, gBase), MathF.Min(gFoot, gOut));
            yFootBot = MathF.Min(gMin - FootingEmbedM, yCop - 0.75f);
            var gContact = MathF.Min(MathF.Min(gEdge, gBase), gFoot);
            yBase = Math.Clamp(gContact - 0.10f, yFootBot + 0.35f, yCop - 0.14f);
        }

        private static SideRibStation PackSideStation(
            Vector2 edge, Vector2 outDir, Vector2 cop, Vector2 copBot, Vector2 mid, Vector2 basePt, Vector2 footToe,
            float yTop, float yCop, float yBase, float yFootBot, float wallW, WorldTerrainSampler terrain)
        {
            var yMid = 0.5f * (yCop + yBase);
            var batter = Vector2.Distance(copBot, basePt);
            var wallH = MathF.Max(0.14f, yCop - yBase);
            var footH = MathF.Max(0.24f, yBase - yFootBot);
            var nUp = BatterNormal(outDir, 1.0f, 0.06f);
            var nCop = BatterNormal(outDir, 0.08f, 0.16f);
            var nWall = BatterNormal(outDir, MathF.Max(0.14f, batter), wallH);
            var nPlinth = BatterNormal(outDir, MathF.Max(0.14f, Vector2.Distance(basePt, footToe)), footH);
            var station = new SideRibStation(edge, cop, copBot, mid, basePt, footToe,
                yTop, yCop, yMid, yBase, yFootBot, wallW, nUp, nCop, nWall, nPlinth) { YSkirtToe = yFootBot };
            if (GetRibTier(station) != 0) return station;

            // Shallow fills grade into the verge. Stay within the 1.15 m strip reserved by the junction planner.
            const float maxRun = 1.15f;
            var probe = edge + outDir * maxRun;
            var run = Math.Clamp(0.45f + 2f * (yTop - terrain.Sample(probe.x, probe.y)), 0.45f, maxRun);
            var toe = edge + outDir * run;
            var toeGround = terrain.Sample(toe.x, toe.y);
            var toeY = MathF.Min(yBase - 0.04f, toeGround - 0.24f);
            return station with { FootToe = toe, YSkirtToe = toeY, YFootBot = MathF.Min(yFootBot, toeGround - FootingEmbedM),
                NPlinth = BatterNormal(outDir, run, yTop - toeY) };
        }

        private static SideRibStation LerpSideRibStation(SideRibStation a, SideRibStation b, float t)
        {
            if (t <= 0.001f) return a;
            if (t >= 0.999f) return b;
            return new SideRibStation(
                Vector2.Lerp(a.Edge, b.Edge, t), Vector2.Lerp(a.Cop, b.Cop, t), Vector2.Lerp(a.CopBot, b.CopBot, t),
                Vector2.Lerp(a.Mid, b.Mid, t), Vector2.Lerp(a.Base, b.Base, t), Vector2.Lerp(a.FootToe, b.FootToe, t),
                a.YTop + (b.YTop - a.YTop) * t, a.YCop + (b.YCop - a.YCop) * t, a.YMid + (b.YMid - a.YMid) * t,
                a.YBase + (b.YBase - a.YBase) * t, a.YFootBot + (b.YFootBot - a.YFootBot) * t,
                a.WallW + (b.WallW - a.WallW) * t,
                Vector3.Lerp(a.NUp, b.NUp, t).normalized, Vector3.Lerp(a.NCop, b.NCop, t).normalized,
                Vector3.Lerp(a.NWall, b.NWall, t).normalized, Vector3.Lerp(a.NPlinth, b.NPlinth, t).normalized)
                { YSkirtToe = a.YSkirtToe + (b.YSkirtToe - a.YSkirtToe) * t };
        }

        private static void EmitSideRibbonSpan(List<float> verts, SideRibStation a, SideRibStation b, bool isLeft)
        {
            var ra = ComputeRetainBlend(a);
            var rb = ComputeRetainBlend(b);
            var cFtA = LerpCol(0.24f, 0.24f, 0.22f, 0.18f, 0.18f, 0.17f, ra);
            var cFtB = LerpCol(0.24f, 0.24f, 0.22f, 0.18f, 0.18f, 0.17f, rb);

            if (verts is RoadVertexBuffer buffer && buffer.Surface != null)
                buffer.Surface.ExtendFoot(verts, a.FootToe, a.YFootBot, b.FootToe, b.YFootBot, a.FootToe - a.Edge, cFtA, cFtB);

            if (a.YSkirtToe > a.YFootBot || b.YSkirtToe > b.YFootBot)
                EmitBuriedToe(verts, a, b, cFtA, cFtB, isLeft);

            var tier = Math.Max(GetRibTier(a), GetRibTier(b));
            // A shallow fill keeps its graded slope and continues vertically below ground at the toe.
            if (tier == 0)
            {
                var cSkA = LerpCol(0.40f, 0.35f, 0.28f, 0.34f, 0.31f, 0.25f, ra);
                var cSkB = LerpCol(0.40f, 0.35f, 0.28f, 0.34f, 0.31f, 0.25f, rb);
                EmitSmoothColoredOrientedQuad(verts, a.Edge, a.YTop, a.NPlinth, cSkA, a.FootToe, a.YSkirtToe, a.NPlinth, cFtA,
                    b.FootToe, b.YSkirtToe, b.NPlinth, cFtB, b.Edge, b.YTop, b.NPlinth, cSkB, isLeft);
                return;
            }

            var cTopA = LerpCol(0.36f, 0.35f, 0.33f, 0.33f, 0.32f, 0.30f, ra);
            var cTopB = LerpCol(0.36f, 0.35f, 0.33f, 0.33f, 0.32f, 0.30f, rb);
            var cCopA = LerpCol(0.30f, 0.29f, 0.27f, 0.24f, 0.24f, 0.23f, ra);
            var cCopB = LerpCol(0.30f, 0.29f, 0.27f, 0.24f, 0.24f, 0.23f, rb);
            var cUpA = LerpCol(0.30f, 0.29f, 0.28f, 0.26f, 0.26f, 0.25f, ra);
            var cUpB = LerpCol(0.30f, 0.29f, 0.28f, 0.26f, 0.26f, 0.25f, rb);

            // Tier 1 (> 0.35m urban drop, WallW < 0.25): compact 4-tri stepped curb-bevel + dark retaining concrete skirt
            if (tier == 1)
            {
                EmitSmoothColoredOrientedQuad(verts, a.Edge, a.YTop, a.NCop, cTopA, a.CopBot, a.YCop, a.NCop, cCopA,
                    b.CopBot, b.YCop, b.NCop, cCopB, b.Edge, b.YTop, b.NCop, cTopB, isLeft);
                EmitSmoothColoredOrientedQuad(verts, a.CopBot, a.YCop, a.NWall, cUpA, a.FootToe, a.YSkirtToe, a.NPlinth, cFtA,
                    b.FootToe, b.YSkirtToe, b.NPlinth, cFtB, b.CopBot, b.YCop, b.NWall, cUpB, isLeft);
                return;
            }

            // Tier 2 (WallW >= 0.25 hillside wall): coping cap + shadowed reveal + battered dark concrete + buried plinth (8 tris)
            var cLoA = LerpCol(0.24f, 0.24f, 0.22f, 0.19f, 0.19f, 0.18f, ra);
            var cLoB = LerpCol(0.24f, 0.24f, 0.22f, 0.19f, 0.19f, 0.18f, rb);
            EmitSmoothColoredOrientedQuad(verts, a.Edge, a.YTop, a.NUp, cTopA, a.Cop, a.YTop, a.NUp, cTopA, b.Cop, b.YTop, b.NUp, cTopB, b.Edge, b.YTop, b.NUp, cTopB, isLeft);
            EmitSmoothColoredOrientedQuad(verts, a.Cop, a.YTop, a.NCop, cCopA, a.CopBot, a.YCop, a.NCop, cCopA, b.CopBot, b.YCop, b.NCop, cCopB, b.Cop, b.YTop, b.NCop, cCopB, isLeft);
            EmitSmoothColoredOrientedQuad(verts, a.CopBot, a.YCop, a.NWall, cUpA, a.Base, a.YBase, a.NWall, cLoA, b.Base, b.YBase, b.NWall, cLoB, b.CopBot, b.YCop, b.NWall, cUpB, isLeft);
            EmitSmoothColoredOrientedQuad(verts, a.Base, a.YBase, a.NPlinth, cFtA, a.FootToe, a.YSkirtToe, a.NPlinth, cFtA, b.FootToe, b.YSkirtToe, b.NPlinth, cFtB, b.Base, b.YBase, b.NPlinth, cFtB, isLeft);
        }

        private static void EmitBuriedToe(List<float> verts, SideRibStation a, SideRibStation b, Vector3 ca, Vector3 cb, bool isLeft)
        {
            var faceA = FootingNormal(a);
            var faceB = FootingNormal(b);
            EmitSmoothColoredOrientedQuad(verts, a.FootToe, a.YSkirtToe, faceA, ca, a.FootToe, a.YFootBot, faceA, ca,
                b.FootToe, b.YFootBot, faceB, cb, b.FootToe, b.YSkirtToe, faceB, cb, isLeft);
        }

        private static Vector3 FootingNormal(SideRibStation station)
        {
            var outDir = (station.FootToe - station.Edge).normalized;
            return new Vector3(outDir.x, 0f, outDir.y);
        }

        private static Vector3 LerpCol(float r0, float g0, float b0, float r1, float g1, float b1, float t) =>
            new(r0 + (r1 - r0) * t, g0 + (g1 - g0) * t, b0 + (b1 - b0) * t);

        private static Vector3 BatterNormal(Vector2 outDir, float run, float rise)
        {
            var n = new Vector3(outDir.x * rise, MathF.Max(0.05f, run), outDir.y * rise);
            var len = n.magnitude;
            return len > 1e-5f ? n / len : Vector3.up;
        }

        private static void EmitSmoothColoredOrientedQuad(
            List<float> verts, Vector2 a, float ya, Vector3 na, Vector3 ca, Vector2 b, float yb, Vector3 nb, Vector3 cb,
            Vector2 c, float yc, Vector3 nc, Vector3 cc, Vector2 d, float yd, Vector3 nd, Vector3 cd, bool flip)
        {
            if (flip) EmitSmoothColoredQuad(verts, b, yb, nb, cb, a, ya, na, ca, d, yd, nd, cd, c, yc, nc, cc);
            else EmitSmoothColoredQuad(verts, a, ya, na, ca, b, yb, nb, cb, c, yc, nc, cc, d, yd, nd, cd);
        }

        private static void EmitSmoothColoredQuad(
            List<float> v, Vector2 a, float ya, Vector3 na, Vector3 ca, Vector2 b, float yb, Vector3 nb, Vector3 cb,
            Vector2 c, float yc, Vector3 nc, Vector3 cc, Vector2 d, float yd, Vector3 nd, Vector3 cd)
        {
            EmitVert(v, a.x, ya, a.y, na, ca.x, ca.y, ca.z); EmitVert(v, b.x, yb, b.y, nb, cb.x, cb.y, cb.z); EmitVert(v, c.x, yc, c.y, nc, cc.x, cc.y, cc.z);
            EmitVert(v, a.x, ya, a.y, na, ca.x, ca.y, ca.z); EmitVert(v, c.x, yc, c.y, nc, cc.x, cc.y, cc.z); EmitVert(v, d.x, yd, d.y, nd, cd.x, cd.y, cd.z);
        }

        private static void EmitVert(List<float> v, float x, float y, float z, Vector3 n, float r, float g, float b)
        {
            v.Add(x); v.Add(y); v.Add(z); v.Add(n.x); v.Add(n.y); v.Add(n.z); v.Add(r); v.Add(g); v.Add(b);
        }

        private readonly record struct SegEntry(int RoadIdx, Vector2 A, Vector2 B, float HalfW);

        private sealed class RoadSegGrid
        {
            public const float CellSize = 32f;
            public readonly Dictionary<long, List<SegEntry>> Cells = new(1024);
            public Dictionary<long, List<int>> JuncCells;
            public static long Key(int gx, int gz) => ((long)gx << 32) | (uint)gz;
        }

        private static void IndexJunctionsInGrid(RoadSegGrid grid, List<JunctionPatch> junctions)
        {
            var jCells = new Dictionary<long, List<int>>(Math.Max(64, junctions.Count * 2));
            for (var i = 0; i < junctions.Count; i++)
            {
                var jp = junctions[i];
                if (jp?.Polygon == null || jp.Polygon.Count < 3) continue;
                var r = jp.BoundRadius + 0.6f;
                var gx0 = (int)MathF.Floor((jp.Centre.x - r) / RoadSegGrid.CellSize);
                var gx1 = (int)MathF.Floor((jp.Centre.x + r) / RoadSegGrid.CellSize);
                var gz0 = (int)MathF.Floor((jp.Centre.y - r) / RoadSegGrid.CellSize);
                var gz1 = (int)MathF.Floor((jp.Centre.y + r) / RoadSegGrid.CellSize);
                for (var gx = gx0; gx <= gx1; gx++)
                for (var gz = gz0; gz <= gz1; gz++)
                {
                    var k = RoadSegGrid.Key(gx, gz);
                    if (!jCells.TryGetValue(k, out var list)) { list = new List<int>(4); jCells[k] = list; }
                    list.Add(i);
                }
            }
            grid.JuncCells = jCells;
        }

        private static RoadSegGrid BuildTrimmedRoadSegGrid(RoadGeom[] geoms)
        {
            var grid = new RoadSegGrid();
            for (var r = 0; r < geoms.Length; r++)
            {
                var g = geoms[r];
                if (g.Suppressed || g.Pts == null || g.Pts.Count < 2) continue;
                var pts = g.Pts;
                for (var s = 1; s < pts.Count; s++)
                {
                    var hw = MathF.Max(g.HalfW[s - 1], g.HalfW[s]);
                    var a = pts[s - 1]; var b = pts[s];
                    var entry = new SegEntry(r, a, b, hw);
                    var pad = hw + 3.5f;
                    var gx0 = (int)MathF.Floor((MathF.Min(a.x, b.x) - pad) / RoadSegGrid.CellSize);
                    var gx1 = (int)MathF.Floor((MathF.Max(a.x, b.x) + pad) / RoadSegGrid.CellSize);
                    var gz0 = (int)MathF.Floor((MathF.Min(a.y, b.y) - pad) / RoadSegGrid.CellSize);
                    var gz1 = (int)MathF.Floor((MathF.Max(a.y, b.y) + pad) / RoadSegGrid.CellSize);
                    for (var gx = gx0; gx <= gx1; gx++)
                    for (var gz = gz0; gz <= gz1; gz++)
                    {
                        var k = RoadSegGrid.Key(gx, gz);
                        if (!grid.Cells.TryGetValue(k, out var list)) { list = new List<SegEntry>(8); grid.Cells[k] = list; }
                        list.Add(entry);
                    }
                }
            }
            return grid;
        }

        private static float ClearanceToOtherRoadEdge(Vector2 p, int skipA, int skipB, RoadSegGrid grid)
        {
            var minClear = 999f;
            var gx = (int)MathF.Floor(p.x / RoadSegGrid.CellSize);
            var gz = (int)MathF.Floor(p.y / RoadSegGrid.CellSize);
            if (!grid.Cells.TryGetValue(RoadSegGrid.Key(gx, gz), out var list)) return minClear;
            for (var i = 0; i < list.Count; i++)
            {
                var e = list[i];
                if (e.RoadIdx == skipA || e.RoadIdx == skipB) continue;
                var ab = e.B - e.A; var l2 = ab.sqrMagnitude;
                var t = l2 > 1e-5f ? Math.Clamp(Vector2.Dot(p - e.A, ab) / l2, 0f, 1f) : 0f;
                var clear = Vector2.Distance(p, e.A + ab * t) - e.HalfW;
                if (clear < minClear) minClear = clear;
            }
            return minClear;
        }

        private static bool IsPointInsideOtherRoad(Vector2 p, int skipA, int skipB, RoadSegGrid grid, float padM) =>
            ClearanceToOtherRoadEdge(p, skipA, skipB, grid) < padM;

        private static bool IsPointInsideAnyJunction(
            Vector2 p, List<JunctionPatch> junctions, int skipIdxA, int skipIdxB, float insetM, RoadSegGrid roadGrid = null)
        {
            if (roadGrid?.JuncCells != null)
            {
                var gx = (int)MathF.Floor(p.x / RoadSegGrid.CellSize);
                var gz = (int)MathF.Floor(p.y / RoadSegGrid.CellSize);
                if (!roadGrid.JuncCells.TryGetValue(RoadSegGrid.Key(gx, gz), out var cands)) return false;
                for (var k = 0; k < cands.Count; k++)
                    if (IsPointInsideSingleJunction(p, junctions, cands[k], skipIdxA, skipIdxB, insetM)) return true;
                return false;
            }
            for (var i = 0; i < junctions.Count; i++)
                if (IsPointInsideSingleJunction(p, junctions, i, skipIdxA, skipIdxB, insetM)) return true;
            return false;
        }

        private static bool IsPointNearAnyJunction(
            Vector2 p, List<JunctionPatch> junctions, int skipIdxA, int skipIdxB, float padM, RoadSegGrid roadGrid)
        {
            if (roadGrid?.JuncCells == null) return true;
            var gx0 = (int)MathF.Floor((p.x - padM) / RoadSegGrid.CellSize);
            var gx1 = (int)MathF.Floor((p.x + padM) / RoadSegGrid.CellSize);
            var gz0 = (int)MathF.Floor((p.y - padM) / RoadSegGrid.CellSize);
            var gz1 = (int)MathF.Floor((p.y + padM) / RoadSegGrid.CellSize);
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
            {
                if (!roadGrid.JuncCells.TryGetValue(RoadSegGrid.Key(gx, gz), out var cands)) continue;
                for (var k = 0; k < cands.Count; k++)
                {
                    var idx = cands[k];
                    if (idx == skipIdxA || idx == skipIdxB) continue;
                    var jp = junctions[idx];
                    var r = jp.BoundRadius + 0.5f + padM;
                    if ((p - jp.Centre).sqrMagnitude <= r * r) return true;
                }
            }
            return false;
        }

        private static bool IsPointInsideSingleJunction(
            Vector2 p, List<JunctionPatch> junctions, int idx, int skipIdxA, int skipIdxB, float insetM)
        {
            if (idx == skipIdxA || idx == skipIdxB) return false;
            var jp = junctions[idx];
            var r = jp.BoundRadius + 0.5f;
            if ((p - jp.Centre).sqrMagnitude > r * r) return false;
            if (!PointInPolygon(p, jp.Polygon)) return false;
            return insetM <= 0.01f || DistanceToPolyBoundary(p, jp.Polygon) > insetM;
        }
    }
}
