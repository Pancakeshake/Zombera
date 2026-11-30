// RoadMeshStreamBuilder.Guardrails.cs — Building/driveway-aware guardrail clearance,
// short-run pruning, and tangent-aligned galvanized W-beam guardrail + terminal emission.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using Zombera.World.Population;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float BldgGuardCellM = 32f;
        private const float MaxSafeBldgCurbDropM = 1.15f;
        private const float MaxBldgFrontSetbackM = 9.5f;
        private const float BldgDrivewayAlongPadM = 4.6f;
        private const float SteepWallBldgAlongPadM = 1.6f;
        private const float ExposedWallGuardDropM = 0.65f;
        private const float MinGuardrailRunLenM = 4.5f;
        private const float MinGuardrailWalkWidthM = 1.76f;
        private const float GuardrailBarrierStripM = 0.42f;
        private const float GuardrailPostOffsetFromWalkM = 0.22f;
        private const float GuardrailBarrierLipM = 0.025f;

        private readonly record struct BuildingGuardEntry(
            float X, float Z, float HalfW, float HalfD, float Cos, float Sin, bool IsCommercial);

        private sealed class BuildingGuardGrid
        {
            public readonly Dictionary<long, List<BuildingGuardEntry>> Cells = new(256);
            public static long Key(int gx, int gz) => ((long)gx << 32) | (uint)gz;
        }

        private static BuildingGuardGrid BuildBuildingGuardGrid(List<WorldSimBuildingMeta> buildings)
        {
            if (buildings == null || buildings.Count == 0) return null;
            var grid = new BuildingGuardGrid();
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                if (b == null || b.Width <= 0.1f || b.Depth <= 0.1f) continue;
                var hw = b.Width * 0.5f;
                var hd = b.Depth * 0.5f;
                var isComm = b.Kind != HouseKind.Residential && !string.Equals(b.Use, "house", StringComparison.OrdinalIgnoreCase);
                var entry = new BuildingGuardEntry(b.X, b.Z, hw, hd, MathF.Cos(b.YawRad), MathF.Sin(b.YawRad), isComm);
                var rad = MathF.Sqrt(hw * hw + hd * hd) + MaxEntranceBldgDistM + BldgDrivewayAlongPadM;
                var gx0 = (int)MathF.Floor((b.X - rad) / BldgGuardCellM);
                var gx1 = (int)MathF.Floor((b.X + rad) / BldgGuardCellM);
                var gz0 = (int)MathF.Floor((b.Z - rad) / BldgGuardCellM);
                var gz1 = (int)MathF.Floor((b.Z + rad) / BldgGuardCellM);
                for (var gx = gx0; gx <= gx1; gx++)
                for (var gz = gz0; gz <= gz1; gz++)
                {
                    var key = BuildingGuardGrid.Key(gx, gz);
                    if (!grid.Cells.TryGetValue(key, out var list))
                    {
                        list = new List<BuildingGuardEntry>(4);
                        grid.Cells[key] = list;
                    }
                    list.Add(entry);
                }
            }
            return grid.Cells.Count > 0 ? grid : null;
        }

        private static void ApplyBuildingGuardrailClearance(
            RoadGeom g, RoadSidePlan plan, BuildingGuardGrid bldgGrid, WorldTerrainSampler terrain)
        {
            if (bldgGrid != null)
            {
                ClearSideGuardrailsForBuildings(g, plan.RailL, true, bldgGrid, terrain);
                ClearSideGuardrailsForBuildings(g, plan.RailR, false, bldgGrid, terrain);
            }
            PruneShortGuardrailRuns(plan.RailL, g.Cum, g, true, terrain);
            PruneShortGuardrailRuns(plan.RailR, g.Cum, g, false, terrain);
        }

        private static void ClearSideGuardrailsForBuildings(
            RoadGeom g, bool[] rail, bool isLeft, BuildingGuardGrid bldgGrid, WorldTerrainSampler terrain)
        {
            var sides = isLeft ? g.SideL : g.SideR;
            for (var i = 1; i < rail.Length; i++)
            {
                if (!rail[i]) continue;
                var s0 = sides[i - 1]; var s1 = sides[i];
                var midS = 0.5f * (s0 + s1);
                var outDir = (isLeft ? -0.5f * (g.Normals[i - 1] + g.Normals[i]) : 0.5f * (g.Normals[i - 1] + g.Normals[i])).normalized;
                var yS = isLeft ? 0.5f * (g.Sections[i - 1].YSideL + g.Sections[i].YSideL) : 0.5f * (g.Sections[i - 1].YSideR + g.Sections[i].YSideR);
                var dropEdge = MathF.Max(0f, yS - terrain.Sample(midS.x, midS.y));
                if (dropEdge > MaxSafeBldgCurbDropM) continue;
                var drop15 = MathF.Max(0f, yS - terrain.Sample(midS.x + outDir.x * 1.5f, midS.y + outDir.y * 1.5f));
                var clear = MathF.Max(dropEdge, drop15) > ExposedWallGuardDropM
                    ? IsFrontingRoadsideBuilding(midS, outDir, bldgGrid, SteepWallBldgAlongPadM)
                    : IsFrontingRoadsideBuilding(midS, outDir, bldgGrid) || IsFrontingRoadsideBuilding(s0, outDir, bldgGrid) || IsFrontingRoadsideBuilding(s1, outDir, bldgGrid);
                if (clear) rail[i] = false;
            }
        }

        private static bool IsFrontingRoadsideBuilding(
            Vector2 midS, Vector2 outDir, BuildingGuardGrid grid, float alongPad = BldgDrivewayAlongPadM)
        {
            var gx = (int)MathF.Floor(midS.x / BldgGuardCellM);
            var gz = (int)MathF.Floor(midS.y / BldgGuardCellM);
            if (!grid.Cells.TryGetValue(BuildingGuardGrid.Key(gx, gz), out var list)) return false;
            for (var i = 0; i < list.Count; i++)
            {
                var b = list[i];
                var dx = b.X - midS.x; var dz = b.Z - midS.y;
                if (dx * outDir.x + dz * outDir.y <= 0.5f) continue;
                var uxX = b.Cos; var uxZ = -b.Sin;
                var uzX = b.Sin; var uzZ = b.Cos;
                var locX = MathF.Abs(dx * uxX + dz * uxZ);
                var locZ = MathF.Abs(dx * uzX + dz * uzZ);
                var extOut = b.HalfW * MathF.Abs(uxX * outDir.x + uxZ * outDir.y)
                           + b.HalfD * MathF.Abs(uzX * outDir.x + uzZ * outDir.y);
                var setback = (dx * outDir.x + dz * outDir.y) - extOut;
                if (setback < -1.5f || setback > MaxBldgFrontSetbackM) continue;
                var outOnX = MathF.Abs(uxX * outDir.x + uxZ * outDir.y) >= MathF.Abs(uzX * outDir.x + uzZ * outDir.y);
                var alongClear = outOnX ? (locZ - b.HalfD) : (locX - b.HalfW);
                if (alongClear <= alongPad) return true;
            }
            return false;
        }

        private static void PruneShortGuardrailRuns(
            bool[] rail, float[] cum, RoadGeom g, bool isLeft, WorldTerrainSampler terrain)
        {
            var sides = isLeft ? g.SideL : g.SideR;
            var i = 1;
            while (i < rail.Length)
            {
                if (!rail[i]) { i++; continue; }
                var start = i;
                var maxDrop = 0f;
                while (i < rail.Length && rail[i])
                {
                    var midS = 0.5f * (sides[i - 1] + sides[i]);
                    var yS = isLeft
                        ? 0.5f * (g.Sections[i - 1].YSideL + g.Sections[i].YSideL)
                        : 0.5f * (g.Sections[i - 1].YSideR + g.Sections[i].YSideR);
                    var drop = yS - terrain.Sample(midS.x, midS.y);
                    if (drop > maxDrop) maxDrop = drop;
                    i++;
                }
                if (cum[i - 1] - cum[start - 1] < MinGuardrailRunLenM && maxDrop <= 1.25f)
                    for (var k = start; k < i; k++) rail[k] = false;
            }
        }

        private static void FinalizeGuardrailBarrierLayout(RoadGeom g, ref RoadSidePlan plan, WorldTerrainSampler terrain)
        {
            BuildSideBarrierLayout(g, plan.RailL, plan.BermL, true, terrain, out plan.BarL, out plan.NoVergeL, out plan.RibL);
            BuildSideBarrierLayout(g, plan.RailR, plan.BermR, false, terrain, out plan.BarR, out plan.NoVergeR, out plan.RibR);
        }

        private static void BuildSideBarrierLayout(
            RoadGeom g, bool[] rail, bool[] berm, bool isLeft, WorldTerrainSampler terrain,
            out Vector2[] barEdges, out bool[] noVerge, out SideRibStation[] rib)
        {
            var n = g.Pts.Count;
            var curbs = isLeft ? g.CurbL : g.CurbR;
            var sides = isLeft ? g.SideL : g.SideR;
            barEdges = new Vector2[n];
            noVerge = new bool[n];
            var yLift = new float[n];
            var minTotal = MinGuardrailWalkWidthM + GuardrailBarrierStripM;
            for (var i = 0; i < n; i++)
            {
                var prevRail = i > 0 && rail[i];
                var nextRail = i + 1 < n && rail[i + 1];
                if (g.HasSidewalk && (prevRail || nextRail))
                {
                    var outDir = (isLeft ? -g.Normals[i] : g.Normals[i]).normalized;
                    var curSw = Vector2.Distance(curbs[i], sides[i]);
                    var extra = MathF.Max(0f, minTotal - curSw);
                    var bothRail = prevRail && nextRail;
                    barEdges[i] = sides[i] + outDir * (bothRail ? extra : extra * 0.15f);
                    yLift[i] = bothRail ? GuardrailBarrierLipM : 0f;
                }
                else barEdges[i] = sides[i];
                if (i > 0)
                    noVerge[i] = g.HasSidewalk && (rail[i] || (i > 1 && rail[i - 1]) || (i + 1 < n && rail[i + 1]));
            }
            rib = BuildRoadSideStationsWithEdges(g, berm, isLeft, barEdges, yLift, terrain);
        }

        private static void EmitGuardrailBeamSpan(
            List<float> verts, Vector2 a, Vector2 b, Vector2 n, float aBot, float aTop, float bBot, float bTop)
        {
            // Smooth-shaded corrugated W-beam front (bright upper flange -> shadowed groove) + back + bright top (3 quads = 6 tris)
            var nf = new Vector3(-n.x, 0.12f, -n.y).normalized;
            var cHi = new Vector3(0.70f, 0.74f, 0.79f);
            var cLo = new Vector3(0.46f, 0.50f, 0.56f);
            EmitSmoothColoredQuad(verts, a - n, aTop, nf, cHi, b - n, bTop, nf, cHi, b - n, bBot, nf, cLo, a - n, aBot, nf, cLo);
            EmitQuad(verts, a + n, aTop, a + n, aBot, b + n, bBot, b + n, bTop, 0.54f, 0.58f, 0.63f);
            EmitQuad(verts, a - n, aTop, a + n, aTop, b + n, bTop, b - n, bTop, 0.80f, 0.83f, 0.87f);
        }

        private static void EmitGuardrailPostPrism(
            List<float> verts, Vector2 c, Vector2 dp, Vector2 dn, float yBot, float yTop, float r, float g, float bl)
        {
            // Closed 3-sided steel post prism (6 tris vs 10 tris box, zero backface holes)
            var p0 = c - dp - dn; var p1 = c + dp - dn; var p2 = c + dn;
            EmitQuad(verts, p0, yBot, p0, yTop, p1, yTop, p1, yBot, r, g, bl);
            EmitQuad(verts, p1, yBot, p1, yTop, p2, yTop, p2, yBot, r * 0.90f, g * 0.90f, bl * 0.90f);
            EmitQuad(verts, p2, yBot, p2, yTop, p0, yTop, p0, yBot, r * 0.90f, g * 0.90f, bl * 0.90f);
        }

        private static void EmitGuardrailReflectorTab(
            List<float> verts, Vector2 c, Vector2 dp, Vector2 dn, float yBot, float yTop)
        {
            var fl = c - dp - dn; var fr = c + dp - dn;
            var bl = c - dp + dn; var br = c + dp + dn;
            EmitQuad(verts, fl, yBot, fl, yTop, fr, yTop, fr, yBot, 0.98f, 0.74f, 0.10f);
            EmitQuad(verts, br, yBot, br, yTop, bl, yTop, bl, yBot, 0.92f, 0.69f, 0.09f);
        }

        private const float MinSplitterClearOutM = 3.5f;
        private const float MinGuardrailLandingClearM = 3.6f;
        private const float SplitterRailBarrierReachM = 9.5f;

        private readonly record struct GuardrailSegEntry(int RoadIdx, Vector2 A, Vector2 B, Vector2 Dir);

        private sealed class GuardrailSegGrid
        {
            public const float CellSize = 32f;
            public readonly Dictionary<long, List<GuardrailSegEntry>> Cells = new(256);
            public static long Key(int gx, int gz) => ((long)gx << 32) | (uint)gz;
        }

        private static bool AreCrosswalkLandingsClearOfSplitters(
            Vector2 pLF, Vector2 sLF, Vector2 pRF, Vector2 sRF,
            Vector2 pLM, Vector2 sLM, Vector2 pRM, Vector2 sRM, int selfIdx, RoadSegGrid roadGrid) =>
            IsLandingClearOfNarrowSplitter(pLF, sLF, selfIdx, roadGrid)
            && IsLandingClearOfNarrowSplitter(pRF, sRF, selfIdx, roadGrid)
            && IsLandingClearOfNarrowSplitter(pLM, sLM, selfIdx, roadGrid)
            && IsLandingClearOfNarrowSplitter(pRM, sRM, selfIdx, roadGrid);

        private static bool IsLandingClearOfNarrowSplitter(Vector2 pEdge, Vector2 sLand, int selfIdx, RoadSegGrid roadGrid)
        {
            var delta = sLand - pEdge;
            if (delta.sqrMagnitude < 1e-4f) return true;
            var outDir = delta.normalized;
            for (var step = 0.75f; step <= MinSplitterClearOutM + 0.01f; step += 0.75f)
                if (ClearanceToOtherRoadEdge(sLand + outDir * step, selfIdx, -1, roadGrid) <= 0.25f)
                    return false;
            return true;
        }

        private static void BuildAndFilterRoadPlans(
            RoadGeom[] geoms, List<JunctionPatch> junctions, RoadSegGrid roadGrid,
            BuildingGuardGrid bldgGrid, WorldTerrainSampler terrain,
            out CrosswalkPlan[] cwPlans, out RoadSidePlan[] sidePlans)
        {
            var n = geoms.Length;
            var cwArr = new CrosswalkPlan[n];
            var spArr = new RoadSidePlan[n];
            void PlanOne(int i)
            {
                var g = geoms[i];
                if (g.Suppressed || g.Pts == null || g.Pts.Count < 2) return;
                cwArr[i] = PlanApproachCrosswalks(g, junctions, roadGrid);
                spArr[i] = ComputeRoadSidePlanCore(g, junctions, roadGrid, terrain, cwArr[i], finalizeBarrier: false);
                ApplyBuildingGuardrailClearance(g, spArr[i], bldgGrid, terrain);
                FinalizeGuardrailBarrierLayout(g, ref spArr[i], terrain);
            }
            if (n >= 48) Parallel.For(0, n, PlanOne);
            else for (var i = 0; i < n; i++) PlanOne(i);
            cwPlans = cwArr; sidePlans = spArr;
            var railGrid = BuildGuardrailSegGrid(geoms, sidePlans);
            for (var i = 0; i < n; i++)
            {
                var g = geoms[i];
                var cw = cwPlans[i];
                if (g.Suppressed || (!cw.HasStart && !cw.HasEnd)) continue;
                var keepStart = cw.HasStart
                    && (railGrid == null || IsCrosswalkClearOfGuardrailLandings(g, cw.StartOff, true, railGrid))
                    && IsCrosswalkBackedByValidPedestrianRoutes(g, cw.StartOff, true, geoms, junctions, sidePlans, bldgGrid, terrain);
                var keepEnd = cw.HasEnd
                    && (railGrid == null || IsCrosswalkClearOfGuardrailLandings(g, g.TotalLen - cw.EndOff, false, railGrid))
                    && IsCrosswalkBackedByValidPedestrianRoutes(g, g.TotalLen - cw.EndOff, false, geoms, junctions, sidePlans, bldgGrid, terrain);
                if (keepStart == cw.HasStart && keepEnd == cw.HasEnd) continue;
                cwPlans[i] = new CrosswalkPlan(keepStart, cw.StartOff, keepEnd, cw.EndOff);
                sidePlans[i] = ComputeRoadSidePlanCore(g, junctions, roadGrid, terrain, cwPlans[i], finalizeBarrier: false);
                ApplyBuildingGuardrailClearance(g, sidePlans[i], bldgGrid, terrain);
                FinalizeGuardrailBarrierLayout(g, ref sidePlans[i], terrain);
            }
        }

        private static GuardrailSegGrid BuildGuardrailSegGrid(RoadGeom[] geoms, RoadSidePlan[] sidePlans)
        {
            var grid = new GuardrailSegGrid();
            for (var i = 0; i < geoms.Length; i++)
            {
                var g = geoms[i]; var p = sidePlans[i];
                if (g.Suppressed || p.RailL == null || g.Pts == null) continue;
                IndexGuardrailSide(grid, i, (IReadOnlyList<Vector2>)p.BarL ?? g.SideL, p.RailL);
                IndexGuardrailSide(grid, i, (IReadOnlyList<Vector2>)p.BarR ?? g.SideR, p.RailR);
            }
            return grid.Cells.Count > 0 ? grid : null;
        }

        private static void IndexGuardrailSide(GuardrailSegGrid grid, int roadIdx, IReadOnlyList<Vector2> sides, bool[] rail)
        {
            for (var k = 1; k < rail.Length; k++)
            {
                if (!rail[k]) continue;
                var a = sides[k - 1]; var b = sides[k];
                var d = b - a;
                if (d.sqrMagnitude < 1e-4f) continue;
                AddGuardrailEntryToGrid(grid, new GuardrailSegEntry(roadIdx, a, b, d.normalized));
            }
        }

        private static void AddGuardrailEntryToGrid(GuardrailSegGrid grid, GuardrailSegEntry entry)
        {
            const float pad = SplitterRailBarrierReachM + 2.5f;
            var gx0 = (int)MathF.Floor((MathF.Min(entry.A.x, entry.B.x) - pad) / GuardrailSegGrid.CellSize);
            var gx1 = (int)MathF.Floor((MathF.Max(entry.A.x, entry.B.x) + pad) / GuardrailSegGrid.CellSize);
            var gz0 = (int)MathF.Floor((MathF.Min(entry.A.y, entry.B.y) - pad) / GuardrailSegGrid.CellSize);
            var gz1 = (int)MathF.Floor((MathF.Max(entry.A.y, entry.B.y) + pad) / GuardrailSegGrid.CellSize);
            for (var gx = gx0; gx <= gx1; gx++)
            for (var gz = gz0; gz <= gz1; gz++)
            {
                var key = GuardrailSegGrid.Key(gx, gz);
                if (!grid.Cells.TryGetValue(key, out var list)) { list = new List<GuardrailSegEntry>(6); grid.Cells[key] = list; }
                list.Add(entry);
            }
        }

        private static bool IsCrosswalkClearOfGuardrailLandings(RoadGeom g, float distAlong, bool fromStart, GuardrailSegGrid railGrid)
        {
            SampleRoadStation(g, StepInward(distAlong, fromStart, 1.88f), fromStart,
                out var pL, out _, out var pR, out var sL, out var sR, out _, out _, out _);
            return !IsLandingBlockedByGuardrail(pL, sL, g.RoadIdx, railGrid)
                && !IsLandingBlockedByGuardrail(pR, sR, g.RoadIdx, railGrid);
        }

        private static bool IsLandingBlockedByGuardrail(Vector2 pEdge, Vector2 sLand, int selfIdx, GuardrailSegGrid grid)
        {
            var gx = (int)MathF.Floor(sLand.x / GuardrailSegGrid.CellSize);
            var gz = (int)MathF.Floor(sLand.y / GuardrailSegGrid.CellSize);
            if (!grid.Cells.TryGetValue(GuardrailSegGrid.Key(gx, gz), out var list)) return false;
            var outDir = (sLand - pEdge).sqrMagnitude > 1e-4f ? (sLand - pEdge).normalized : Vector2.right;
            for (var i = 0; i < list.Count; i++)
            {
                var r = list[i];
                if (DistPointToSeg2D(sLand, r.A, r.B) <= MinGuardrailLandingClearM) return true;
                if (r.RoadIdx == selfIdx || MathF.Abs(Vector2.Dot(outDir, r.Dir)) > 0.75f) continue;
                for (var step = 1.5f; step <= SplitterRailBarrierReachM + 0.01f; step += 1.0f)
                    if (DistPointToSeg2D(sLand + outDir * step, r.A, r.B) <= 1.6f) return true;
            }
            return false;
        }

        private const float MaxRailSpanM = 28.0f;
        private const float GuardrailPostPitchM = 6.5f;

        private static void EmitCoalescedGuardrailRuns(
            List<float> verts, RoadGeom g, bool isLeft, RoadSidePlan plan, SegEvalFlags[] segs,
            BuildingGuardGrid bldgGrid = null, WorldTerrainSampler terrain = null)
        {
            EmitGuardrailRunsWithEntranceClearance(verts, g, isLeft, plan, segs, bldgGrid, terrain);
        }

        private static void EmitSingleGuardrailRun(
            List<float> verts, RoadGeom g, bool isLeft, Vector2[] bars, SegEvalFlags[] segs,
            int runFirstSeg, int runLastSeg, float inset, float lift)
        {
            var nextPostDist = 0f;
            var postIdx = 0;
            var runDist = 0f;
            var cur = runFirstSeg;

            while (cur <= runLastSeg)
            {
                var cCur = isLeft ? segs[cur].EffClipL : segs[cur].EffClipR;
                var isPartial = cCur.TA > 0.001f || cCur.TB < 0.999f;
                var s = cur - 1; var e = cur;
                if (!isPartial)
                    while (e < runLastSeg && CanMergeRailSeg(g, isLeft, bars, segs, s, e + 1)) e++;

                var ta = isPartial ? cCur.TA : 0f;
                var tb = isPartial ? cCur.TB : 1f;
                EvalGuardrailEndpoint(g, isLeft, bars, s, e, ta, inset, lift, out var p0, out var y0);
                EvalGuardrailEndpoint(g, isLeft, bars, s, e, tb, inset, lift, out var p1, out var y1);
                EmitGuardrailRunSpan(verts, p0, p1, y0, y1, cur == runFirstSeg, e == runLastSeg, ref runDist, ref nextPostDist, ref postIdx);
                cur = e + 1;
            }
        }

        private static bool CanMergeRailSeg(
            RoadGeom g, bool isLeft, Vector2[] bars, SegEvalFlags[] segs, int s, int nx)
        {
            var cn = isLeft ? segs[nx].EffClipL : segs[nx].EffClipR;
            if (cn.TA > 0.001f || cn.TB < 0.999f || g.Cum[nx] - g.Cum[s] > MaxRailSpanM) return false;
            var span = MathF.Max(1e-4f, g.Cum[nx] - g.Cum[s]);
            var y0 = isLeft ? g.Sections[s].YSideL : g.Sections[s].YSideR;
            var y1 = isLeft ? g.Sections[nx].YSideL : g.Sections[nx].YSideR;
            for (var m = s + 1; m < nx; m++)
            {
                var t = (g.Cum[m] - g.Cum[s]) / span;
                if (Vector2.Distance(bars[m], Vector2.Lerp(bars[s], bars[nx], t)) > 0.16f) return false;
                var ym = isLeft ? g.Sections[m].YSideL : g.Sections[m].YSideR;
                if (MathF.Abs(ym - (y0 + (y1 - y0) * t)) > 0.10f) return false;
            }
            return true;
        }

        private static void EvalGuardrailEndpoint(
            RoadGeom g, bool isLeft, Vector2[] bars, int s, int e, float t, float inset, float lift,
            out Vector2 pos, out float y)
        {
            var edge = Vector2.Lerp(bars[s], bars[e], t);
            var nrm = Vector2.Lerp(g.Normals[s], g.Normals[e], t);
            pos = edge - (isLeft ? -nrm : nrm).normalized * inset;
            var y0 = isLeft ? g.Sections[s].YSideL : g.Sections[s].YSideR;
            var y1 = isLeft ? g.Sections[e].YSideL : g.Sections[e].YSideR;
            y = y0 + (y1 - y0) * t + lift;
        }

        private static void EmitGuardrailRunSpan(
            List<float> verts, Vector2 p0, Vector2 p1, float y0, float y1, bool startWing, bool endWing,
            ref float runDist, ref float nextPostDist, ref int postIdx)
        {
            var seg = p1 - p0; var segLen = seg.magnitude;
            if (segLen < 0.35f) return;
            var dir = seg / segLen;
            var n = new Vector2(-dir.y, dir.x) * 0.082f;
            var wingLen = MathF.Min(2.35f, segLen * ((startWing && endWing) ? 0.42f : 0.48f));
            var tA = startWing ? wingLen / segLen : 0f;
            var tB = endWing ? 1f - wingLen / segLen : 1f;
            EmitGuardrailRunBeams(verts, p0, p1, n, y0, y1, startWing, endWing, tA, tB);
            EmitGuardrailRunPosts(verts, p0, p1, dir, n, segLen, y0, y1, startWing, endWing, tA, tB, runDist, ref nextPostDist, ref postIdx);
            runDist += segLen;
        }

        private static void EmitGuardrailRunBeams(
            List<float> verts, Vector2 p0, Vector2 p1, Vector2 n, float y0, float y1,
            bool startWing, bool endWing, float tA, float tB)
        {
            var q0 = Vector2.Lerp(p0, p1, tA); var q1 = Vector2.Lerp(p0, p1, tB);
            var yq0 = y0 + (y1 - y0) * tA; var yq1 = y0 + (y1 - y0) * tB;
            if (startWing) EmitGuardrailBeamSpan(verts, p0, q0, n, y0 - 0.04f, y0 + 0.04f, yq0 + 0.62f, yq0 + 0.88f);
            if (tB > tA + 0.02f) EmitGuardrailBeamSpan(verts, q0, q1, n, yq0 + 0.62f, yq0 + 0.88f, yq1 + 0.62f, yq1 + 0.88f);
            if (endWing) EmitGuardrailBeamSpan(verts, q1, p1, n, yq1 + 0.62f, yq1 + 0.88f, y1 - 0.04f, y1 + 0.04f);
        }

        private static void EmitGuardrailRunPosts(
            List<float> verts, Vector2 p0, Vector2 p1, Vector2 dir, Vector2 n, float segLen, float y0, float y1,
            bool startWing, bool endWing, float tA, float tB, float runDist, ref float nextPostDist, ref int postIdx)
        {
            var dp = dir * 0.062f; var dn = n * 0.84f;
            while (nextPostDist <= runDist + segLen - 0.15f)
            {
                var t = Math.Clamp((nextPostDist - runDist) / segLen, 0f, 1f);
                var pp = Vector2.Lerp(p0, p1, t);
                var yp = y0 + (y1 - y0) * t;
                var topH = EvalGuardrailPostTopHeight(t, startWing, endWing, tA, tB);
                if (topH > 0.24f)
                    EmitGuardrailPostPrism(verts, pp, dp, dn, yp - 0.06f, yp + topH, 0.24f, 0.27f, 0.31f);
                if (topH > 0.80f && (postIdx & 1) == 0)
                    EmitGuardrailReflectorTab(verts, pp, dp * 1.15f, dn * 0.95f, yp + 0.84f, yp + 0.98f);
                postIdx++;
                nextPostDist += GuardrailPostPitchM;
            }
        }

        private static float EvalGuardrailPostTopHeight(float t, bool startWing, bool endWing, float tA, float tB)
        {
            if (startWing && t < tA) return 0.04f + 0.88f * (t / MathF.Max(0.01f, tA));
            if (endWing && t > tB) return 0.04f + 0.88f * ((1f - t) / MathF.Max(0.01f, 1f - tB));
            return 0.92f;
        }

        private static float DistPointToSeg2D(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; var l2 = ab.sqrMagnitude;
            var t = l2 > 1e-5f ? Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f) : 0f;
            return Vector2.Distance(p, a + ab * t);
        }
    }
}
