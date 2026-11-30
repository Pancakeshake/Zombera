// WorldSimMutationBridge.cs — Non-mutated partial test hooks inside tools/orch-mutation/worldsim/sut/.

using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class TerrainRoadLotGrader
    {
        public static void MutationSmoothGradedBoundaryAndSpires(
            JsonElement root, float[] heights, float[] rawHeights, float[] roadWeight, float[] urbanWeight,
            int w, int h, float cell, float ox, float oz) =>
            SmoothGradedBoundaryAndSpires(root, heights, rawHeights, roadWeight, urbanWeight, w, h, cell, ox, oz);

        public static bool[] MutationBuildLockedRoadAndPadMask(
            JsonElement root, float[] roadWeight, int w, int h, float cell, float ox, float oz) =>
            BuildLockedRoadAndPadMask(root, roadWeight, w, h, cell, ox, oz);

        public static sbyte[] MutationBuildGradedHaloDistance(
            float[] heights, float[] rawHeights, float[] urbanWeight, int w, int h) =>
            BuildGradedHaloDistance(heights, rawHeights, urbanWeight, w, h);

        public static float MutationComputeHaloBlendWeight(sbyte hd) => ComputeHaloBlendWeight(hd);

        public static float MutationEvaluateSmoothHaloCell(
            float[] heights, sbyte[] haloDist, int k, float baseW, int w, float maxStep) =>
            EvaluateSmoothHaloCell(heights, haloDist, k, baseW, w, maxStep);
    }

    public static partial class RoadNetworkConditioner
    {
        public static List<RoadPolyline> MutationDeduplicateParallelOverlaps(List<RoadPolyline> roads) =>
            DeduplicateParallelOverlaps(roads);

        public static List<RoadPolyline> MutationSplitMidSpanCrossings(List<RoadPolyline> roads) =>
            SplitMidSpanCrossings(roads);

        public static bool MutationTryIntersect2D(
            Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1, out float t, out float u, out Vector2 hit) =>
            TryIntersect2D(a0, a1, b0, b1, out t, out u, out hit);

        public static List<RoadPolyline> MutationRemoveDuplicateAndLoopEdges(
            List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings) =>
            RemoveDuplicateAndLoopEdges(roads, buildings);

        public static List<RoadPolyline> MutationDeduplicateShortVertices(List<RoadPolyline> roads, float minDistM) =>
            DeduplicateShortVertices(roads, minDistM);

        public static List<RoadPolyline> MutationSubdivideRoads(List<RoadPolyline> roads, float maxStepM) =>
            SubdivideRoads(roads, maxStepM);

        public static void MutationPushClearOfBuildings(List<RoadPolyline> roads, List<WorldSimBuildingMeta> buildings) =>
            PushClearOfBuildings(roads, buildings);

        public static void MutationSolveTerrainConformingGrades(List<RoadPolyline> roads, WorldTerrainSampler terrain) =>
            SolveTerrainConformingGrades(roads, terrain);

        public static float MutationClampEndpointGrade(Vector2 ep, Vector2 adj, float yEp, float yAdj, float tyEp) =>
            ClampEndpointGrade(ep, adj, yEp, yAdj, tyEp);
    }

    public sealed class AcuteStationSpec
    {
        public Vector2 SelfPt, OppPt, OutN, SegDir;
        public float YSelf, YOpp, SignedGap, AbsDot;
        public int OppRoadIdx;
        public bool OppIsRoad, IsPrimaryTaper;
    }

    public static partial class RoadMeshStreamBuilder
    {
        public static bool MutationIsAcuteJunctionFillet(Vector2 outDirA, Vector2 outDirB)
        {
            var a = new JunctionArmInfo(0, false, outDirA, 4f, 2f, 0f, Vector2.zero, Vector2.zero, Vector2.zero, 0f, 0f, 0f, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero, 0f, 0f, true);
            var b = new JunctionArmInfo(1, false, outDirB, 4f, 2f, 0f, Vector2.zero, Vector2.zero, Vector2.zero, 0f, 0f, 0f, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero, 0f, 0f, true);
            return IsAcuteJunctionFillet(a, b);
        }

        public static (int LeftStart, int LeftEnd, int RightStart, int RightEnd) MutationResolveRoadAcuteForkSides(
            Vector2 roadStart, Vector2 roadEnd, Vector2[] startPartners, Vector2[] endPartners,
            int startJunc = 0, int endJunc = 1, bool includeSelfArm = true)
        {
            var dir = (roadEnd - roadStart).normalized;
            var rightN = new Vector2(dir.y, -dir.x);
            var g = new RoadGeom
            {
                RoadIdx = 0, StartJunc = startJunc, EndJunc = endJunc,
                Pts = new List<Vector2> { roadStart, roadEnd },
                Normals = new List<Vector2> { rightN, rightN }
            };
            var j0 = new JunctionPatch();
            if (includeSelfArm)
                j0.Arms.Add(new JunctionArmInfo(0, false, dir, 4f, 2f, 0f, roadStart, roadStart, roadStart, 0f, 0f, 0f, roadStart, roadStart, roadStart, roadStart, 0f, 0f, true));
            for (var i = 0; i < startPartners.Length; i++)
                j0.Arms.Add(new JunctionArmInfo(10 + i, false, startPartners[i].normalized, 4f, 2f, 0f, roadStart, roadStart, roadStart, 0f, 0f, 0f, roadStart, roadStart, roadStart, roadStart, 0f, 0f, true));

            var j1 = new JunctionPatch();
            if (includeSelfArm)
                j1.Arms.Add(new JunctionArmInfo(0, true, -dir, 4f, 2f, 0f, roadEnd, roadEnd, roadEnd, 0f, 0f, 0f, roadEnd, roadEnd, roadEnd, roadEnd, 0f, 0f, true));
            for (var i = 0; i < endPartners.Length; i++)
                j1.Arms.Add(new JunctionArmInfo(20 + i, false, endPartners[i].normalized, 4f, 2f, 0f, roadEnd, roadEnd, roadEnd, 0f, 0f, 0f, roadEnd, roadEnd, roadEnd, roadEnd, 0f, 0f, true));

            ResolveRoadAcuteForkSides(g, new List<JunctionPatch> { j0, j1 }, out var lSpec, out var rSpec);
            return (lSpec.StartPartner, lSpec.EndPartner, rSpec.StartPartner, rSpec.EndPartner);
        }

        public static bool MutationIsInAcuteForkTrimZone(
            Vector2 edgePt, float distAlong, float totalLen, int startPartner, int endPartner,
            (int RoadIdx, Vector2 A, Vector2 B, float HalfW)[] segs)
        {
            var grid = new RoadSegGrid();
            foreach (var s in segs)
            {
                var entry = new SegEntry(s.RoadIdx, s.A, s.B, s.HalfW);
                var gx0 = (int)MathF.Floor((MathF.Min(s.A.x, s.B.x) - 8f) / RoadSegGrid.CellSize);
                var gx1 = (int)MathF.Floor((MathF.Max(s.A.x, s.B.x) + 8f) / RoadSegGrid.CellSize);
                var gz0 = (int)MathF.Floor((MathF.Min(s.A.y, s.B.y) - 8f) / RoadSegGrid.CellSize);
                var gz1 = (int)MathF.Floor((MathF.Max(s.A.y, s.B.y) + 8f) / RoadSegGrid.CellSize);
                for (var gx = gx0; gx <= gx1; gx++)
                for (var gz = gz0; gz <= gz1; gz++)
                {
                    var key = RoadSegGrid.Key(gx, gz);
                    if (!grid.Cells.TryGetValue(key, out var list)) { list = new List<SegEntry>(); grid.Cells[key] = list; }
                    list.Add(entry);
                }
            }
            return IsInAcuteForkTrimZone(edgePt, distAlong, totalLen, new AcuteForkSideSpec(startPartner, endPartner), grid);
        }

        public static List<float> MutationEmitAcuteForkBullnose(
            AcuteStationSpec nose, AcuteStationSpec nextSt, bool selfHasSidewalk,
            bool oppHasSidewalk, Vector2? oppSnapPt, float oppSnapY0, float oppSnapY1,
            bool snapOnRightSide, bool capAtB, bool oppSuppressed, out Vector2 noseTip, float snapT = 1f,
            Vector2? snapEdgeDir = null, float selfBaseSwSpan = 0f)
        {
            var verts = new List<float>();
            var g0 = new RoadGeom { RoadIdx = 0, HasSidewalk = selfHasSidewalk, BaseSwSpan = selfBaseSwSpan };
            RoadGeom[] geoms;
            RoadSidePlan[] plans;
            if (oppSnapPt.HasValue)
            {
                var pt = oppSnapPt.Value;
                var dir = snapEdgeDir ?? Vector2.right;
                var far = pt + new Vector2(0f, 20f);
                var g1 = new RoadGeom
                {
                    RoadIdx = 1, HasSidewalk = oppHasSidewalk, Suppressed = oppSuppressed,
                    Pts = new List<Vector2> { pt, pt + new Vector2(2f, 0f) },
                    Left = snapOnRightSide ? new List<Vector2> { far, far + Vector2.right } : new List<Vector2> { pt - dir * snapT, pt + dir * (1f - snapT) },
                    Right = snapOnRightSide ? new List<Vector2> { pt - dir * snapT, pt + dir * (1f - snapT) } : new List<Vector2> { far, far + Vector2.right },
                    SideL = snapOnRightSide ? new List<Vector2> { far + Vector2.up, far + new Vector2(1f, 1f) } : new List<Vector2> { pt - dir * snapT + Vector2.up, pt + dir * (1f - snapT) + Vector2.up },
                    SideR = snapOnRightSide ? new List<Vector2> { pt - dir * snapT - Vector2.up, pt + dir * (1f - snapT) - Vector2.up } : new List<Vector2> { far - Vector2.up, far + new Vector2(1f, -1f) },
                    Sections = new[]
                    {
                        new CrossSection { YLeft = oppSnapY0, YRight = oppSnapY0 },
                        new CrossSection { YLeft = oppSnapY1, YRight = oppSnapY1 }
                    }
                };
                var activeClip = capAtB
                    ? new SideClipInfo { Emit = true, CapAtB = true, TB = snapT }
                    : new SideClipInfo { Emit = true, CapAtA = true, TA = snapT };
                var inactive = new SideClipInfo { Emit = false };
                geoms = new[] { g0, g1 };
                plans = new[]
                {
                    new RoadSidePlan(),
                    new RoadSidePlan
                    {
                        ClipL = new[] { default, snapOnRightSide ? inactive : activeClip },
                        ClipR = new[] { default, snapOnRightSide ? activeClip : inactive }
                    }
                };
            }
            else
            {
                geoms = new[] { g0 };
                plans = null;
            }
            EmitAcuteForkBullnose(verts, ToStation(nose), ToStation(nextSt), g0, geoms, plans, out noseTip);
            return verts;
        }

        public static bool MutationTryEmitPaintedGoreV(
            List<AcuteStationSpec> specs, bool startAtNose, bool endAtNose, Vector2 noseTip, out List<float> verts)
        {
            verts = new List<float>();
            var run = new List<AcuteStation>(specs.Count);
            foreach (var s in specs) run.Add(ToStation(s));
            return TryEmitPaintedGoreV(verts, run, startAtNose, endAtNose, noseTip);
        }

        public static void MutationBuildSplitterIslandOutline(
            Vector2 pA, Vector2 dirA, Vector2 inA, Vector2 pB, Vector2 dirB, Vector2 inB, float span,
            out List<Vector2> outline, out List<float> uFrac, out Vector2 noseTip) =>
            BuildSplitterIslandOutline(pA, dirA, inA, pB, dirB, inB, span, out outline, out uFrac, out noseTip);

        public static void MutationAppendNoseCircularArc(
            List<Vector2> outline, List<float> uFrac, Vector2 center, Vector2 tA, Vector2 tB,
            Vector2 bisFwd, float radius, int segs) =>
            AppendNoseCircularArc(outline, uFrac, center, tA, tB, bisFwd, radius, segs);

        public static AcuteStationSpec MutationLerpAcuteStation(AcuteStationSpec a, AcuteStationSpec b, float t)
        {
            var r = LerpAcuteStation(ToStation(a), ToStation(b), t);
            return new AcuteStationSpec
            {
                SelfPt = r.SelfPt, OppPt = r.OppPt, OutN = r.OutN, SegDir = r.SegDir,
                YSelf = r.YSelf, YOpp = r.YOpp, SignedGap = r.SignedGap, AbsDot = r.AbsDot,
                OppRoadIdx = r.OppRoadIdx, OppIsRoad = r.OppIsRoad, IsPrimaryTaper = r.IsPrimaryTaper
            };
        }

        public static List<float> MutationEmitSplitterIslandMesh(
            List<Vector2> outline, List<float> uFrac,
            Vector2 pA, Vector2 sideA, Vector2 dirA, Vector2 pB, Vector2 sideB, Vector2 dirB,
            float yDeckA, float yDeckB, float yTopA, float yTopB, float span)
        {
            var verts = new List<float>();
            EmitSplitterIslandMesh(verts, outline, uFrac, pA, sideA, dirA, pB, sideB, dirB, yDeckA, yDeckB, yTopA, yTopB, span);
            return verts;
        }

        public struct SideClipSpec
        {
            public bool Emit;
            public bool CapAtA;
            public bool CapAtB;
            public bool AcuteFork;
            public bool HasAcute;
            public float TA;
            public float TB;
        }

        public static bool MutationScanOpposingNose(
            List<Vector2> leftEdges, List<Vector2> rightEdges, List<Vector2> sideL, List<Vector2> sideR,
            float[] yL, float[] yR, SideClipSpec[] clipL, SideClipSpec[] clipR, Vector2 approxPt,
            out Vector2 bestPt, out Vector2 bestSide, out Vector2 bestDir, out float bestY)
        {
            var n = leftEdges.Count;
            var secs = new CrossSection[n];
            for (var i = 0; i < n; i++) secs[i] = new CrossSection { YLeft = yL[i], YRight = yR[i] };
            var g = new RoadGeom
            {
                RoadIdx = 0, HasSidewalk = true, Suppressed = false,
                Pts = new List<Vector2>(leftEdges), Left = leftEdges, Right = rightEdges,
                SideL = sideL, SideR = sideR, Sections = secs
            };
            SideClipInfo ToClip(SideClipSpec s) => new()
            {
                Emit = s.Emit, CapAtA = s.CapAtA, CapAtB = s.CapAtB,
                AcuteFork = s.AcuteFork, HasAcute = s.HasAcute, TA = s.TA, TB = s.TB
            };
            var plan = new RoadSidePlan
            {
                ClipL = Array.ConvertAll(clipL, ToClip),
                ClipR = Array.ConvertAll(clipR, ToClip)
            };
            return TryFindOpposingNoseAnchor(g, plan, approxPt, out bestPt, out bestSide, out bestDir, out bestY);
        }

        private static AcuteStation ToStation(AcuteStationSpec s) => new()
        {
            SelfPt = s.SelfPt, OppPt = s.OppPt, OutN = s.OutN, SegDir = s.SegDir,
            YSelf = s.YSelf, YOpp = s.YOpp, SignedGap = s.SignedGap, AbsDot = s.AbsDot,
            OppRoadIdx = s.OppRoadIdx, OppIsRoad = s.OppIsRoad, IsPrimaryTaper = s.IsPrimaryTaper
        };
    }
}
