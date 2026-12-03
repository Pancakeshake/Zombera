// RoadMeshStreamBuilder.Junctions.cs — Tight overlapping-hub clustering (<= 5.5m),
// polyline-exact arm trim solver (<= min(0.44*len, 10.5m)), degree-2 width-taper seam solver,
// and star-ordered quadratic-Bezier curb-return junction geometry builder.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float MaxHubMergeDistM = 5.5f;
        private const float MaxHubGroupSpanM = 6.0f;
        private const float HardTrimCapM = 10.5f;
        private const float MaxArmTrimFrac = 0.44f;
        private const float Deg2ContinueDot = -0.20f; // >= 101.5 deg
        private const float TaperLengthM = 13.0f;

        private sealed class JunctionPatch
        {
            public Vector2 Centre;
            public float Y, BoundRadius;
            public float PlaneC0, PlaneGx, PlaneGz, PlaneNx, PlaneNy, PlaneNz;
            public bool IsMerged, DirtOnly;
            public List<JunctionArmInfo> Arms = new();
            public List<CornerFillet> Fillets = new();
            public List<Vector2> Polygon = new();
            public float EvalPlane(Vector2 p) => PlaneC0 + PlaneGx * (p.x - Centre.x) + PlaneGz * (p.y - Centre.y);
        }

        private sealed class CornerFillet { public int ArmA, ArmB; public bool Skip; public List<Vector2> Points = new(); public CornerLandingData Landing; }

        private readonly record struct JunctionArmInfo(
            int RoadIdx, bool AtEnd, Vector2 OutDir, float HalfW, float TrimDist, float Angle,
            Vector2 MouthCenter, Vector2 MouthCW, Vector2 MouthCCW, float YCenter, float YCW, float YCCW,
            Vector2 CurbCW, Vector2 CurbCCW, Vector2 SideCW, Vector2 SideCCW, float YSideCW, float YSideCCW, bool HasSidewalk);

        private sealed class Deg2Seam
        {
            public bool Active, HasWidthStep, PartnerAtEnd, PartnerUseDoubleYellow;
            public float TargetHw, TargetSwSpan, TaperLen, SharedY;
            public Vector2 SharedPos, SharedNormal;
            public RoadClass PartnerClass;
            public int PartnerRoadIdx;
        }

        private sealed class RoadGeom
        {
            public int RoadIdx, StartJunc = -1, EndJunc = -1;
            public RoadPolyline Road;
            public bool Suppressed, HasSidewalk, UseDoubleYellow;
            public float TrimStart, TrimEnd, BaseHalfW, BaseSwSpan, TotalLen;
            public Deg2Seam StartSeam, EndSeam; public CornerSideSpec CornerL, CornerR;
            public List<Vector2> Pts, Normals, Left, Right, CurbL, CurbR, SideL, SideR, BermL, BermR;
            public List<float> Ys;
            public float[] HalfW, SwSpan, Cum;
            public CrossSection[] Sections;
            public Vector3[] DeckNormL, DeckNormC, DeckNormR;
        }

        private sealed class RawHub
        {
            public Vector2 SumPos; public float SumY, MaxHalfW; public int Count;
            public List<HubArmSeed> Arms = new();
            public Vector2 Centre => Count > 0 ? SumPos / Count : Vector2.zero;
            public float AvgY => Count > 0 ? SumY / Count : 0f;
        }

        private readonly record struct HubArmSeed(int RoadIdx, bool AtEnd, Vector2 Anchor, Vector2 OutDir, float HalfW, float RoadLen);

        private sealed class HubGroupSpec
        {
            public Vector2 Centre; public float AvgY; public bool IsMerged;
            public List<(int RoadIdx, bool AtEnd, float TrimDist)> ExternalArms = new();
            public List<int> CandidateInternals = new();
        }

        private struct SideClipInfo { public bool Emit, HasAcute, AcuteFork, CapAtA, CapAtB; public float TA, TB, AcuteA, AcuteB, AcuteFill; }
        private struct RoadSidePlan { public SideClipInfo[] ClipL, ClipR; public bool[] BermL, BermR, RailL, RailR, NoVergeL, NoVergeR; public Vector2[] BarL, BarR; public SideRibStation[] RibL, RibR; }

        private static void PlanRoadNetwork(
            List<RoadPolyline> roads, WorldTerrainSampler terrain,
            out List<JunctionPatch> junctions, out RoadGeom[] geoms, out RoadSegGrid roadGrid)
        {
            var hubs = ClusterRawHubs(roads, terrain, out var startHub, out var endHub, out var roadLens);
            var activeHubs = new List<int>(hubs.Count);
            var activeHubSet = new HashSet<int>();
            for (var i = 0; i < hubs.Count; i++)
                if (hubs[i].Arms.Count >= RoadJunctionGeometry.MinimumArms) { activeHubs.Add(i); activeHubSet.Add(i); }

            var groups = MergeCloseHubs(hubs, activeHubs);
            geoms = InitRoadGeoms(roads);
            var specs = PrepareHubGroups(groups, hubs, startHub, endHub, roadLens, geoms);
            DetectDeg2Seams(hubs, activeHubSet, geoms, terrain);
            for (var i = 0; i < geoms.Length; i++)
                if (!geoms[i].Suppressed) BuildRoadGeomBase(geoms[i]);
            PropagateDoubleYellowApproaches(geoms);

            roadGrid = BuildTrimmedRoadSegGrid(geoms);
            for (var i = 0; i < geoms.Length; i++)
                if (!geoms[i].Suppressed) FinalizeRoadGeomSides(geoms[i], roadGrid, terrain);
            SyncDeg2SeamCrossSections(geoms);

            junctions = new List<JunctionPatch>(specs.Count);
            var patchBySpec = new JunctionPatch[specs.Count];
            for (var s = 0; s < specs.Count; s++)
            {
                var patch = BuildJunctionPatchFromGeoms(specs[s], geoms);
                patchBySpec[s] = patch;
                if (patch != null) junctions.Add(patch);
            }
            IndexJunctionsInGrid(roadGrid, junctions);
            ValidateInternalRoads(specs, patchBySpec, geoms, roadGrid, terrain);
            ComputeAllRoadDeckNormals(geoms, junctions);
        }

        private static RoadGeom[] InitRoadGeoms(List<RoadPolyline> roads)
        {
            var geoms = new RoadGeom[roads.Count];
            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                var hasSw = !rd.isDirtTrack && rd.roadClass != RoadClass.Highway;
                var hw = MathF.Max(rd.isDirtTrack ? 1f : 2.4f, rd.widthMeters * 0.5f);
                var sw = hasSw && rd.roadClass == RoadClass.Local ? (SidewalkWidthM + VergeWidthM * 0.65f) : (hasSw ? SidewalkWidthM : ShoulderWidthM);
                geoms[i] = new RoadGeom { RoadIdx = i, Road = rd, BaseHalfW = hw, BaseSwSpan = sw, HasSidewalk = hasSw };
            }
            return geoms;
        }

        private static List<RawHub> ClusterRawHubs(
            List<RoadPolyline> roads, WorldTerrainSampler terrain, out int[] startHub, out int[] endHub, out float[] roadLens)
        {
            startHub = new int[roads.Count];
            endHub = new int[roads.Count];
            roadLens = new float[roads.Count];
            var hubs = new List<RawHub>(128);
            var grid = new Dictionary<long, List<int>>(256);
            const float weld2 = 2.8f * 2.8f;

            int Register(int rIdx, bool atEnd, Vector2 pt, Vector2 outDir, float hw, float yVal, float rLen)
            {
                if (outDir.sqrMagnitude < 1e-6f) return -1;
                outDir.Normalize();
                var gx = (int)MathF.Floor(pt.x / 10f); var gz = (int)MathF.Floor(pt.y / 10f);
                var best = FindNearestHub(hubs, grid, gx, gz, pt, weld2);
                if (best < 0)
                {
                    best = hubs.Count; hubs.Add(new RawHub());
                    var key = RoadSegGrid.Key(gx, gz);
                    if (!grid.TryGetValue(key, out var list)) { list = new List<int>(4); grid[key] = list; }
                    list.Add(best);
                }
                var h = hubs[best];
                h.SumPos += pt; h.SumY += yVal; h.Count++;
                if (hw > h.MaxHalfW) h.MaxHalfW = hw;
                h.Arms.Add(new HubArmSeed(rIdx, atEnd, pt, outDir, hw, rLen));
                return best;
            }

            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i]; var pts = rd.pointsXZ;
                if (pts == null || pts.Count < 2) { startHub[i] = -1; endHub[i] = -1; continue; }
                var rLen = PolylineLength(pts); roadLens[i] = rLen;
                var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
                var hasY = rd.profileY != null && rd.profileY.Count == pts.Count;
                var y0 = hasY ? rd.profileY[0] : terrain.Sample(pts[0].x, pts[0].y);
                var y1 = hasY ? rd.profileY[^1] : terrain.Sample(pts[^1].x, pts[^1].y);
                startHub[i] = Register(i, false, pts[0], pts[1] - pts[0], hw, y0, rLen);
                endHub[i] = Register(i, true, pts[^1], pts[^2] - pts[^1], hw, y1, rLen);
            }
            return hubs;
        }

        private static int FindNearestHub(
            List<RawHub> hubs, Dictionary<long, List<int>> grid, int gx, int gz, Vector2 pt, float bestD2)
        {
            var best = -1;
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!grid.TryGetValue(RoadSegGrid.Key(gx + ox, gz + oz), out var list)) continue;
                for (var k = 0; k < list.Count; k++)
                {
                    var d2 = (hubs[list[k]].Centre - pt).sqrMagnitude;
                    if (d2 < bestD2) { bestD2 = d2; best = list[k]; }
                }
            }
            return best;
        }

        private static List<List<int>> MergeCloseHubs(List<RawHub> hubs, List<int> activeHubs)
        {
            var n = activeHubs.Count;
            var parent = new int[n];
            var minB = new Vector2[n]; var maxB = new Vector2[n];
            for (var i = 0; i < n; i++) { parent[i] = i; minB[i] = hubs[activeHubs[i]].Centre; maxB[i] = minB[i]; }
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }

            const float lim2 = MaxHubMergeDistM * MaxHubMergeDistM;
            for (var i = 0; i < n; i++)
            for (var j = i + 1; j < n; j++)
            {
                if ((hubs[activeHubs[i]].Centre - hubs[activeHubs[j]].Centre).sqrMagnitude > lim2) continue;
                var ra = Find(i); var rb = Find(j);
                if (ra == rb) continue;
                var lo = new Vector2(MathF.Min(minB[ra].x, minB[rb].x), MathF.Min(minB[ra].y, minB[rb].y));
                var hi = new Vector2(MathF.Max(maxB[ra].x, maxB[rb].x), MathF.Max(maxB[ra].y, maxB[rb].y));
                if (Vector2.Distance(lo, hi) > MaxHubGroupSpanM) continue;
                parent[rb] = ra; minB[ra] = lo; maxB[ra] = hi;
            }

            var map = new Dictionary<int, List<int>>(n);
            for (var i = 0; i < n; i++)
            {
                var r = Find(i);
                if (!map.TryGetValue(r, out var list)) { list = new List<int>(2); map[r] = list; }
                list.Add(activeHubs[i]);
            }
            return new List<List<int>>(map.Values);
        }

        private static List<HubGroupSpec> PrepareHubGroups(
            List<List<int>> groups, List<RawHub> hubs, int[] startHub, int[] endHub, float[] roadLens, RoadGeom[] geoms)
        {
            var specs = new List<HubGroupSpec>(groups.Count);
            for (var g = 0; g < groups.Count; g++)
            {
                var spec = BuildHubGroupSpec(groups[g], hubs, startHub, endHub, roadLens, specs.Count, geoms);
                if (spec != null) specs.Add(spec);
            }
            return specs;
        }

        private static HubGroupSpec BuildHubGroupSpec(
            List<int> hubIds, List<RawHub> hubs, int[] startHub, int[] endHub, float[] roadLens, int specIdx, RoadGeom[] geoms)
        {
            var hubSet = new HashSet<int>(hubIds);
            var sumPos = Vector2.zero; var sumY = 0f; var cnt = 0;
            var seeds = new List<HubArmSeed>(8);
            var candInternals = new List<int>(2);
            var seenInternal = new HashSet<int>();

            for (var i = 0; i < hubIds.Count; i++)
            {
                var h = hubs[hubIds[i]];
                sumPos += h.SumPos; sumY += h.SumY; cnt += h.Count;
                for (var a = 0; a < h.Arms.Count; a++)
                {
                    var arm = h.Arms[a];
                    var other = arm.AtEnd ? startHub[arm.RoadIdx] : endHub[arm.RoadIdx];
                    if (hubSet.Contains(other) && roadLens[arm.RoadIdx] <= MaxHubMergeDistM + 1.2f)
                    {
                        if (seenInternal.Add(arm.RoadIdx)) candInternals.Add(arm.RoadIdx);
                        continue;
                    }
                    seeds.Add(arm);
                }
            }
            if (seeds.Count < RoadJunctionGeometry.MinimumArms) return null;

            var centre = sumPos / Math.Max(1, cnt);
            var maxHw = 2.4f; var maxOff = 0f;
            for (var i = 0; i < seeds.Count; i++)
            {
                if (seeds[i].HalfW > maxHw) maxHw = seeds[i].HalfW;
                var off = Vector2.Distance(seeds[i].Anchor, centre);
                if (off > maxOff) maxOff = off;
            }
            var hubR = maxHw + maxOff * 0.5f;
            var spec = new HubGroupSpec { Centre = centre, AvgY = sumY / Math.Max(1, cnt), IsMerged = hubIds.Count > 1, CandidateInternals = candInternals };

            for (var i = 0; i < candInternals.Count; i++) geoms[candInternals[i]].Suppressed = true;
            for (var i = 0; i < seeds.Count; i++)
            {
                var s = seeds[i];
                var trim = ComputeArmTrimDist(seeds, i, s.RoadLen, hubR);
                spec.ExternalArms.Add((s.RoadIdx, s.AtEnd, trim));
                var rg = geoms[s.RoadIdx];
                if (s.AtEnd) { rg.TrimEnd = MathF.Max(rg.TrimEnd, trim); rg.EndJunc = specIdx; }
                else { rg.TrimStart = MathF.Max(rg.TrimStart, trim); rg.StartJunc = specIdx; }
            }
            return spec;
        }

        private static float ComputeArmTrimDist(List<HubArmSeed> arms, int idx, float armLen, float hubR)
        {
            var a = arms[idx];
            var baseCap = MathF.Max(hubR + 1.0f, a.HalfW * 1.15f);
            var reach = baseCap;
            var hasAcute = false;
            for (var j = 0; j < arms.Count; j++)
            {
                if (j == idx) continue;
                var b = arms[j];
                var cosA = Math.Clamp(Vector2.Dot(a.OutDir, b.OutDir), -1f, 1f);
                if (cosA <= -0.72f) continue;
                if (cosA > 0.17f) hasAcute = true;
                var sinA = MathF.Sqrt(MathF.Max(0.14f, 1f - cosA * cosA));
                var needed = (b.HalfW + a.HalfW * cosA) / sinA + 0.35f + MathF.Max(0f, Vector2.Dot(b.Anchor - a.Anchor, a.OutDir)) * 0.45f;
                if (needed > reach) reach = needed;
            }
            var hardLim = hasAcute ? HardTrimCapM : MathF.Min(HardTrimCapM, baseCap);
            var cap = MathF.Min(armLen * MaxArmTrimFrac, hardLim);
            return Math.Clamp(reach, MathF.Min(1.2f, cap), cap);
        }

        private static void DetectDeg2Seams(
            List<RawHub> hubs, HashSet<int> activeHubSet, RoadGeom[] geoms, WorldTerrainSampler terrain)
        {
            for (var h = 0; h < hubs.Count; h++)
            {
                if (activeHubSet.Contains(h) || hubs[h].Arms.Count != 2) continue;
                var a = hubs[h].Arms[0]; var b = hubs[h].Arms[1];
                if (a.RoadIdx == b.RoadIdx || geoms[a.RoadIdx].Suppressed || geoms[b.RoadIdx].Suppressed) continue;
                if (Vector2.Dot(a.OutDir, b.OutDir) > Deg2ContinueDot) continue;

                var ga = geoms[a.RoadIdx]; var gb = geoms[b.RoadIdx];
                var fracA = (a.AtEnd ? ga.StartJunc >= 0 : ga.EndJunc >= 0) ? 0.76f : 0.48f;
                var fracB = (b.AtEnd ? gb.StartJunc >= 0 : gb.EndJunc >= 0) ? 0.76f : 0.48f;
                var availA = MathF.Min(TaperLengthM, MathF.Max(0f, a.RoadLen - ga.TrimStart - ga.TrimEnd) * fracA);
                var availB = MathF.Min(TaperLengthM, MathF.Max(0f, b.RoadLen - gb.TrimStart - gb.TrimEnd) * fracB);
                var sumAvail = availA + availB;
                var wFrac = sumAvail > 0.2f ? availA / sumAvail : 0.5f;
                var hasStep = MathF.Abs(ga.BaseHalfW - gb.BaseHalfW) > 0.125f || ga.Road.roadClass != gb.Road.roadClass;
                var seamHw = ga.BaseHalfW + (gb.BaseHalfW - ga.BaseHalfW) * wFrac;
                var seamSw = MathF.Min(ga.BaseSwSpan, gb.BaseSwSpan);

                var sharedPos = 0.5f * (a.Anchor + b.Anchor);
                var thru = (b.OutDir - a.OutDir).normalized;
                var sharedN = new Vector2(-thru.y, thru.x);
                var sharedY = float.IsFinite(hubs[h].AvgY) ? hubs[h].AvgY : terrain.Sample(sharedPos.x, sharedPos.y);

                AssignDeg2Seam(ga, a.AtEnd, a.OutDir, gb, b.AtEnd, seamHw, seamSw, availA, sharedPos, sharedN, sharedY, hasStep);
                AssignDeg2Seam(gb, b.AtEnd, b.OutDir, ga, a.AtEnd, seamHw, seamSw, availB, sharedPos, sharedN, sharedY, hasStep);
            }
        }

        private static void AssignDeg2Seam(
            RoadGeom self, bool atEnd, Vector2 outDir, RoadGeom partner, bool partnerAtEnd,
            float seamHw, float seamSw, float taperLen, Vector2 sharedPos, Vector2 sharedN, float sharedY, bool hasStep)
        {
            var travel = atEnd ? -outDir : outDir;
            var natN = new Vector2(-travel.y, travel.x);
            var alignedN = Vector2.Dot(natN, sharedN) >= 0f ? sharedN : -sharedN;
            var miterScale = 1f / MathF.Max(0.75f, MathF.Abs(Vector2.Dot(natN, alignedN)));
            var seam = new Deg2Seam
            {
                Active = true, HasWidthStep = hasStep, TargetHw = seamHw, TargetSwSpan = seamSw,
                TaperLen = hasStep ? taperLen : 0f, SharedPos = sharedPos, SharedNormal = alignedN * miterScale,
                SharedY = sharedY, PartnerClass = partner.Road.roadClass,
                PartnerRoadIdx = partner.RoadIdx, PartnerAtEnd = partnerAtEnd
            };
            if (atEnd) self.EndSeam = seam; else self.StartSeam = seam;
        }

        private static JunctionPatch BuildJunctionPatchFromGeoms(HubGroupSpec spec, RoadGeom[] geoms)
        {
            var arms = new List<JunctionArmInfo>(spec.ExternalArms.Count);
            var sumY = 0f;
            for (var i = 0; i < spec.ExternalArms.Count; i++)
            {
                var (rIdx, atEnd, trim) = spec.ExternalArms[i];
                var g = geoms[rIdx];
                if (g.Suppressed || g.Pts == null || g.Pts.Count < 2) continue;
                var arm = ExtractArmMouth(g, atEnd, trim, spec.Centre);
                arms.Add(arm);
                sumY += arm.YCenter;
            }
            if (arms.Count < RoadJunctionGeometry.MinimumArms) return null;

            arms.Sort((a, b) => a.Angle.CompareTo(b.Angle));
            var patch = new JunctionPatch { Centre = spec.Centre, Y = sumY / arms.Count, IsMerged = spec.IsMerged, Arms = arms, DirtOnly = arms.TrueForAll(a => geoms[a.RoadIdx].Road.isDirtTrack) };
            var boundR = 0f;
            for (var k = 0; k < arms.Count; k++)
            {
                var a = arms[k]; var b = arms[(k + 1) % arms.Count];
                AddPolyPt(patch.Polygon, a.MouthCW, spec.Centre, ref boundR);
                AddPolyPt(patch.Polygon, a.MouthCenter, spec.Centre, ref boundR);
                AddPolyPt(patch.Polygon, a.MouthCCW, spec.Centre, ref boundR);
                var fillet = BuildCornerFillet(k, (k + 1) % arms.Count, a, b, spec.Centre);
                patch.Fillets.Add(fillet);
                if (!fillet.Skip)
                    for (var p = 1; p < fillet.Points.Count - 1; p++) AddPolyPt(patch.Polygon, fillet.Points[p], spec.Centre, ref boundR);
            }
            patch.BoundRadius = boundR;
            if (patch.Polygon.Count < 3) return null;
            FitJunctionPlane(patch);
            return patch;
        }

        private static void FitJunctionPlane(JunctionPatch patch)
        {
            var arms = patch.Arms;
            var mouthAvg = Vector2.zero;
            for (var i = 0; i < arms.Count; i++) mouthAvg += arms[i].MouthCenter;
            mouthAvg /= arms.Count;
            if (!PointInPolygon(patch.Centre, patch.Polygon) && PointInPolygon(mouthAvg, patch.Polygon))
                patch.Centre = mouthAvg;

            int m = arms.Count * 3;
            float sx = 0f, sz = 0f, sy = 0f;
            for (var i = 0; i < arms.Count; i++)
            {
                var a = arms[i];
                sx += a.MouthCW.x + a.MouthCenter.x + a.MouthCCW.x;
                sz += a.MouthCW.y + a.MouthCenter.y + a.MouthCCW.y;
                sy += a.YCW + a.YCenter + a.YCCW;
            }
            float mx = sx / m, mz = sz / m, my = sy / m;
            float sxx = 0f, sxz = 0f, szz = 0f, sxy = 0f, szy = 0f;
            void Acc(Vector2 p, float y)
            {
                float ux = p.x - mx, uz = p.y - mz, uy = y - my;
                sxx += ux * ux; sxz += ux * uz; szz += uz * uz; sxy += ux * uy; szy += uz * uy;
            }
            for (var i = 0; i < arms.Count; i++)
            {
                var a = arms[i];
                Acc(a.MouthCW, a.YCW); Acc(a.MouthCenter, a.YCenter); Acc(a.MouthCCW, a.YCCW);
            }
            var det = sxx * szz - sxz * sxz;
            float gx = 0f, gz = 0f;
            if (det > 1e-4f)
            {
                gx = Math.Clamp((szz * sxy - sxz * szy) / det, -0.25f, 0.25f);
                gz = Math.Clamp((sxx * szy - sxz * sxy) / det, -0.25f, 0.25f);
            }
            var nLen = MathF.Sqrt(gx * gx + 1f + gz * gz);
            patch.PlaneGx = gx; patch.PlaneGz = gz;
            patch.PlaneC0 = my + gx * (patch.Centre.x - mx) + gz * (patch.Centre.y - mz);
            patch.PlaneNx = -gx / nLen; patch.PlaneNy = 1f / nLen; patch.PlaneNz = -gz / nLen;
        }

        private static JunctionArmInfo ExtractArmMouth(RoadGeom g, bool atEnd, float trim, Vector2 centre)
        {
            var idx = atEnd ? g.Pts.Count - 1 : 0;
            var adj = atEnd ? g.Pts.Count - 2 : 1;
            var mouthC = g.Pts[idx];
            var outDir = (g.Pts[adj] - mouthC).normalized;
            var sec = g.Sections[idx];
            var relL = g.Left[idx] - mouthC;
            var leftIsCcw = outDir.x * relL.y - outDir.y * relL.x > 0f;

            var rel = mouthC - centre;
            var angle = rel.sqrMagnitude > 0.04f ? MathF.Atan2(rel.y, rel.x) : MathF.Atan2(outDir.y, outDir.x);
            return new JunctionArmInfo(
                g.RoadIdx, atEnd, outDir, g.HalfW[idx], trim, angle, mouthC,
                leftIsCcw ? g.Right[idx] : g.Left[idx], leftIsCcw ? g.Left[idx] : g.Right[idx],
                sec.YCenter, leftIsCcw ? sec.YRight : sec.YLeft, leftIsCcw ? sec.YLeft : sec.YRight,
                leftIsCcw ? g.CurbR[idx] : g.CurbL[idx], leftIsCcw ? g.CurbL[idx] : g.CurbR[idx],
                leftIsCcw ? g.SideR[idx] : g.SideL[idx], leftIsCcw ? g.SideL[idx] : g.SideR[idx],
                leftIsCcw ? sec.YSideR : sec.YSideL, leftIsCcw ? sec.YSideL : sec.YSideR, g.HasSidewalk);
        }

        private static void ValidateInternalRoads(
            List<HubGroupSpec> specs, JunctionPatch[] patches, RoadGeom[] geoms, RoadSegGrid roadGrid, WorldTerrainSampler terrain)
        {
            for (var s = 0; s < specs.Count; s++)
            {
                var patch = patches[s];
                var cands = specs[s].CandidateInternals;
                for (var c = 0; c < cands.Count; c++)
                {
                    var g = geoms[cands[c]];
                    if (patch != null && IsRoadFullyInsidePoly(g.Road.pointsXZ, patch.Polygon)) continue;
                    g.Suppressed = false; g.TrimStart = 0f; g.TrimEnd = 0f; g.StartJunc = -1; g.EndJunc = -1;
                    BuildRoadGeomBase(g);
                    FinalizeRoadGeomSides(g, roadGrid, terrain);
                }
            }
        }

        private static bool IsRoadFullyInsidePoly(List<Vector2> pts, List<Vector2> poly)
        {
            if (pts == null || poly == null || poly.Count < 3) return false;
            for (var i = 0; i < pts.Count; i++)
            {
                if (!PointInPolygon(pts[i], poly) && DistanceToPolyBoundary(pts[i], poly) > 0.35f) return false;
                if (i > 0)
                {
                    var mid = 0.5f * (pts[i - 1] + pts[i]);
                    if (!PointInPolygon(mid, poly) && DistanceToPolyBoundary(mid, poly) > 0.35f) return false;
                }
            }
            return true;
        }

        private static void AddPolyPt(List<Vector2> poly, Vector2 pt, Vector2 centre, ref float boundR)
        {
            if (poly.Count == 0 || (poly[^1] - pt).sqrMagnitude > 1e-4f) poly.Add(pt);
            var d = Vector2.Distance(pt, centre);
            if (d > boundR) boundR = d;
        }
    }
}
