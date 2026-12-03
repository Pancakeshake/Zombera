// RoadMeshStreamBuilder.cs — Generates a 1:1 Unity-parity 3D road + unified junction apron mesh
// packed into a compact ZRM1 binary stream, with exact polyline-coupled junction mouths,
// smooth degree-2 width/sidewalk transitions, curbs, embankments, crosswalks, and cul-de-sac caps.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float CurbWidthM = 0.28f;
        private const float MinRaisedCurbClearM = 1.35f;

        public static byte[] BuildBinary(
            LoadedWorldSimScene scene, float focusX, float focusZ, float radiusMeters,
            out int triCount, out int junctionCount, out int roadCount) =>
            BuildBinary(scene, focusX, focusZ, radiusMeters, out triCount, out junctionCount, out roadCount, null);

        public static byte[] BuildBinary(
            LoadedWorldSimScene scene, float focusX, float focusZ, float radiusMeters,
            out int triCount, out int junctionCount, out int roadCount, ShoulderSurface contact) =>
            BuildBinary(scene, focusX, focusZ, radiusMeters, out triCount, out junctionCount, out roadCount, contact, null);

        public static byte[] BuildBinary(LoadedWorldSimScene scene, float focusX, float focusZ, float radiusMeters,
            out int triCount, out int junctionCount, out int roadCount, ShoulderSurface contact, DrivewayFrontages frontages)
        {
            var radius = Math.Clamp(radiusMeters <= 10f ? 850f : radiusMeters, 150f, 2200f);
            var emitR2 = (radius + 6f) * (radius + 6f);
            var localRoads = scene.QueryPolylinesNear(focusX, focusZ, radius);
            roadCount = localRoads.Count;

            var verts = new RoadVertexBuffer(localRoads.Count * 160, contact, frontages);
            PlanRoadNetwork(localRoads, scene.Terrain, out var junctions, out var geoms, out var roadGrid);
            PlanJunctionCornerLandings(junctions, geoms, roadGrid, scene.Terrain);
            var epCounts = CountEndpointValence(scene.Polylines ?? localRoads);
            var bldgGrid = BuildBuildingGuardGrid(scene.Buildings);

            junctionCount = 0;
            for (var j = 0; j < junctions.Count; j++)
            {
                var jp = junctions[j];
                if (jp.Polygon == null || jp.Polygon.Count < 3) continue;
                if (!IsPointInEmitRadius(jp.Centre, focusX, focusZ, emitR2)) continue;
                junctionCount++;
                EmitJunctionCurbApron(verts, jp, j, junctions, roadGrid, scene.Terrain);
            }

            BuildAndFilterRoadPlans(geoms, junctions, roadGrid, bldgGrid, scene.Terrain, out var cwPlans, out var sidePlans);

            for (var i = 0; i < geoms.Length; i++)
                if (!geoms[i].Suppressed && geoms[i].Pts != null && geoms[i].Pts.Count >= 2)
                    EmitRoadStripCoalesced(verts, geoms[i], geoms, junctions, roadGrid, epCounts, cwPlans[i], sidePlans[i], sidePlans, scene.Terrain, focusX, focusZ, emitR2, bldgGrid);

            triCount = verts.Count / 27;
            var bytes = new byte[16 + verts.Count * 4];
            bytes[0] = (byte)'Z'; bytes[1] = (byte)'R'; bytes[2] = (byte)'M'; bytes[3] = (byte)'1';
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), (uint)triCount);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8, 4), (uint)junctionCount);
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12, 4), (uint)roadCount);
            MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(verts)).CopyTo(bytes.AsSpan(16));
            return bytes;
        }

        private static void BuildRoadGeomBase(RoadGeom g)
        {
            var src = g.Road.pointsXZ;
            if (src == null || src.Count < 2) return;
            var hasProf = g.Road.profileY != null && g.Road.profileY.Count == src.Count;
            var trimmed = TrimPolyline(src, hasProf ? g.Road.profileY : null, g.TrimStart, g.TrimEnd, out var trimmedY);
            if (trimmed.Count < 2) return;

            if (g.StartSeam != null && g.StartSeam.Active)
            {
                trimmed[0] = g.StartSeam.SharedPos;
                if (trimmedY != null) trimmedY[0] = g.StartSeam.SharedY;
            }
            if (g.EndSeam != null && g.EndSeam.Active)
            {
                trimmed[^1] = g.EndSeam.SharedPos;
                if (trimmedY != null) trimmedY[^1] = g.EndSeam.SharedY;
            }

            var stTaper = g.StartSeam != null ? g.StartSeam.TaperLen : 0f;
            var enTaper = g.EndSeam != null ? g.EndSeam.TaperLen : 0f;
            if (stTaper > 0.5f || enTaper > 0.5f)
                trimmed = DensifyTaperEnds(trimmed, trimmedY, stTaper, enTaper, out trimmedY);

            var count = trimmed.Count;
            var cum = new float[count];
            for (var i = 1; i < count; i++) cum[i] = cum[i - 1] + Vector2.Distance(trimmed[i - 1], trimmed[i]);
            var totalLen = cum[^1];

            var hwArr = new float[count]; var swArr = new float[count];
            for (var i = 0; i < count; i++)
            {
                hwArr[i] = EvaluateTaperValue(g.BaseHalfW, g.StartSeam, g.EndSeam, cum[i], totalLen, true);
                swArr[i] = EvaluateTaperValue(g.BaseSwSpan, g.StartSeam, g.EndSeam, cum[i], totalLen, false);
            }

            var normals = ComputeClampedMiterOffsets(trimmed);
            if (g.StartSeam != null && g.StartSeam.Active) normals[0] = g.StartSeam.SharedNormal;
            if (g.EndSeam != null && g.EndSeam.Active) normals[^1] = g.EndSeam.SharedNormal;

            g.Pts = trimmed; g.Ys = trimmedY; g.Cum = cum; g.TotalLen = totalLen;
            g.HalfW = hwArr; g.SwSpan = swArr; g.Normals = normals;
            g.Left = ApplyPerVertexOffset(trimmed, normals, hwArr, -1f, 0f);
            g.Right = ApplyPerVertexOffset(trimmed, normals, hwArr, 1f, 0f);
            g.CurbL = ApplyPerVertexOffset(trimmed, normals, hwArr, -1f, -CurbWidthM);
            g.CurbR = ApplyPerVertexOffset(trimmed, normals, hwArr, 1f, CurbWidthM);
            SanitizeRoadBaseOffsets(g);
        }

        private static float EvaluateTaperValue(
            float baseVal, Deg2Seam startSeam, Deg2Seam endSeam, float dist, float totalLen, bool isHalfW)
        {
            var val = baseVal;
            val = ApplyOneTaper(val, baseVal, startSeam, dist, isHalfW);
            val = ApplyOneTaper(val, baseVal, endSeam, totalLen - dist, isHalfW);
            return val;
        }

        private static float ApplyOneTaper(float cur, float baseVal, Deg2Seam seam, float d, bool isHalfW)
        {
            if (seam == null || !seam.Active || !seam.HasWidthStep) return cur;
            var target = isHalfW ? seam.TargetHw : seam.TargetSwSpan;
            if (seam.TaperLen > 0.25f && d < seam.TaperLen) return cur + (target - baseVal) * SmoothStep(1f - d / seam.TaperLen);
            return d <= 0.01f ? target : cur;
        }

        private static float SmoothStep(float x) { var t = Math.Clamp(x, 0f, 1f); return t * t * (3f - 2f * t); }

        private static int GetSeamSkipPartner(RoadGeom g, float dist)
        {
            var rem = g.TotalLen - dist;
            var hasS = g.StartSeam != null && g.StartSeam.Active && dist <= 18.0f;
            var hasE = g.EndSeam != null && g.EndSeam.Active && rem <= 18.0f;
            if (hasS && (!hasE || dist <= rem)) return g.StartSeam.PartnerRoadIdx;
            return hasE ? g.EndSeam.PartnerRoadIdx : -1;
        }

        private static void FinalizeRoadGeomSides(RoadGeom g, RoadSegGrid roadGrid, WorldTerrainSampler terrain)
        {
            var count = g.Pts.Count;
            g.SideL = BuildClampedSideOffset(g, -1f, roadGrid);
            g.SideR = BuildClampedSideOffset(g, 1f, roadGrid);
            SanitizeRoadSideOffsets(g);
            g.BermL = BuildBermOffset(g.Pts, g.Normals, g.HalfW, g.SwSpan, -1f);
            g.BermR = BuildBermOffset(g.Pts, g.Normals, g.HalfW, g.SwSpan, 1f);

            var sections = new CrossSection[count];
            for (var i = 0; i < count; i++)
            {
                var baseY = g.Ys != null ? g.Ys[i] : terrain.Sample(g.Pts[i].x, g.Pts[i].y);
                sections[i] = SampleCrossSection(
                    g.Pts[i], g.Left[i], g.Right[i], g.SideL[i], g.SideR[i], g.BermL[i], g.BermR[i],
                    baseY, terrain, g.HasSidewalk);
            }
            g.Sections = sections;
            SmoothCrossSectionsLongitudinal(g);
        }

        private static void SyncDeg2SeamCrossSections(RoadGeom[] geoms)
        {
            for (var i = 0; i < geoms.Length; i++)
                if (!geoms[i].Suppressed && geoms[i].Sections != null)
                { TrySyncSeamPair(geoms[i], false, geoms[i].StartSeam, geoms); TrySyncSeamPair(geoms[i], true, geoms[i].EndSeam, geoms); }
        }

        private static void SnapSeamVecPair(List<Vector2> aL, List<Vector2> aR, int ia, List<Vector2> bL, List<Vector2> bR, int ib, bool same)
        {
            var mL = 0.5f * (aL[ia] + (same ? bL[ib] : bR[ib])); var mR = 0.5f * (aR[ia] + (same ? bR[ib] : bL[ib]));
            aL[ia] = mL; aR[ia] = mR; bL[ib] = same ? mL : mR; bR[ib] = same ? mR : mL;
        }

        private static void TrySyncSeamPair(RoadGeom a, bool aAtEnd, Deg2Seam seam, RoadGeom[] geoms)
        {
            if (seam == null || !seam.Active || seam.PartnerRoadIdx <= a.RoadIdx) return;
            var b = geoms[seam.PartnerRoadIdx];
            if (b.Suppressed || b.Sections == null) return;
            var ia = aAtEnd ? a.Pts.Count - 1 : 0; var ib = seam.PartnerAtEnd ? b.Pts.Count - 1 : 0;
            var same = Vector2.Dot(a.Normals[ia], b.Normals[ib]) >= 0f;
            var sa = a.Sections[ia]; var sb = b.Sections[ib];
            float yc = MathF.Max(sa.YCenter, sb.YCenter), yL = MathF.Max(sa.YLeft, same ? sb.YLeft : sb.YRight),
                yR = MathF.Max(sa.YRight, same ? sb.YRight : sb.YLeft), ySL = MathF.Max(sa.YSideL, same ? sb.YSideL : sb.YSideR),
                ySR = MathF.Max(sa.YSideR, same ? sb.YSideR : sb.YSideL),
                yBL = 0.5f * (sa.YGroundBermL + (same ? sb.YGroundBermL : sb.YGroundBermR)),
                yBR = 0.5f * (sa.YGroundBermR + (same ? sb.YGroundBermR : sb.YGroundBermL));
            a.Sections[ia] = new CrossSection { YCenter = yc, YLeft = yL, YRight = yR, YSideL = ySL, YSideR = ySR, YGroundBermL = yBL, YGroundBermR = yBR };
            b.Sections[ib] = new CrossSection { YCenter = yc, YLeft = same ? yL : yR, YRight = same ? yR : yL, YSideL = same ? ySL : ySR, YSideR = same ? ySR : ySL, YGroundBermL = same ? yBL : yBR, YGroundBermR = same ? yBR : yBL };
            SnapSeamVecPair(a.Left, a.Right, ia, b.Left, b.Right, ib, same);
            SnapSeamVecPair(a.CurbL, a.CurbR, ia, b.CurbL, b.CurbR, ib, same);
            SnapSeamVecPair(a.SideL, a.SideR, ia, b.SideL, b.SideR, ib, same);
            SnapSeamVecPair(a.BermL, a.BermR, ia, b.BermL, b.BermR, ib, same);
        }

        private static void EmitRoadStrip(
            List<float> verts, RoadGeom g, RoadGeom[] allGeoms, List<RoadPolyline> allRoads,
            List<JunctionPatch> junctions, RoadSegGrid roadGrid, Dictionary<long, int> epCounts,
            CrosswalkPlan cwPlan, RoadSidePlan plan, RoadSidePlan[] allPlans, WorldTerrainSampler terrain) =>
            EmitRoadStripCoalesced(verts, g, allGeoms, junctions, roadGrid, epCounts, cwPlan, plan, allPlans, terrain, 0f, 0f, float.PositiveInfinity);

        private static bool SegmentOverlapsCrosswalkLanding(RoadGeom g, float d0, float d1, CrosswalkPlan cwPlan)
        {
            var totalLen = g.TotalLen;
            if (cwPlan.HasStart && d1 >= MathF.Max(0f, cwPlan.StartOff - 1.0f) && d0 <= cwPlan.StartOff + 5.25f) return true;
            if (cwPlan.HasEnd && totalLen - d0 >= MathF.Max(0f, cwPlan.EndOff - 1.0f) && totalLen - d1 <= cwPlan.EndOff + 5.25f) return true;
            return (g.StartJunc >= 0 && d0 < 2.2f) || (g.EndJunc >= 0 && totalLen - d1 < 2.2f);
        }

        private static void ComputeTransitionFactors(
            RoadGeom g, float midDist, out float localBlend, out bool suppressVerge)
        {
            localBlend = 0f; suppressVerge = g.UseDoubleYellow;
            ApplySeamVisuals(g, g.StartSeam, midDist, ref localBlend, ref suppressVerge);
            ApplySeamVisuals(g, g.EndSeam, g.TotalLen - midDist, ref localBlend, ref suppressVerge);
        }

        private static void ApplySeamVisuals(
            RoadGeom g, Deg2Seam seam, float distFromSeam, ref float localBlend, ref bool suppressVerge)
        {
            if (seam == null || !seam.Active) return;
            var selfCls = g.Road.roadClass;
            var classStep = selfCls != seam.PartnerClass;
            if (classStep && (distFromSeam < MathF.Max(seam.TaperLen, TaperLengthM) || g.TotalLen <= MaxDoubleYellowApproachLenM))
                suppressVerge = true;
            if (seam.TaperLen <= 0.25f || distFromSeam >= seam.TaperLen) return;
            var u = SmoothStep(1f - distFromSeam / seam.TaperLen);
            if (g.UseDoubleYellow != seam.PartnerUseDoubleYellow)
                localBlend = MathF.Max(localBlend, u * 0.5f);
        }

        private static Dictionary<long, int> CountEndpointValence(List<RoadPolyline> roads)
        {
            var map = new Dictionary<long, int>(roads.Count * 2);
            for (var i = 0; i < roads.Count; i++)
            {
                var pts = roads[i].pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                var k0 = EpKey(pts[0]); map[k0] = map.TryGetValue(k0, out var v0) ? v0 + 1 : 1;
                var k1 = EpKey(pts[^1]); map[k1] = map.TryGetValue(k1, out var v1) ? v1 + 1 : 1;
            }
            return map;
        }

        private static long EpKey(Vector2 p) => (((long)(int)MathF.Round(p.x / 2.8f)) << 32) | (uint)(int)MathF.Round(p.y / 2.8f);

        private static List<Vector2> BuildClampedSideOffset(RoadGeom g, float sign, RoadSegGrid grid)
        {
            var pts = g.Pts; var miterVecs = g.Normals; var hwArr = g.HalfW; var swArr = g.SwSpan;
            var res = new List<Vector2>(pts.Count);
            for (var i = 0; i < pts.Count; i++)
            {
                var curbOff = sign * (hwArr[i] + CurbWidthM);
                var skipP = GetSeamSkipPartner(g, g.Cum[i]);
                var clr = ClearanceToOtherRoadEdge(pts[i] + miterVecs[i] * curbOff, g.RoadIdx, skipP, grid);
                var avail = clr < swArr[i] * 2f + CurbWidthM ? (clr - CurbWidthM) * 0.5f : clr - 0.22f;
                res.Add(pts[i] + miterVecs[i] * (curbOff + sign * Math.Clamp(avail, 0.25f, MathF.Max(0.25f, swArr[i]))));
            }
            return res;
        }

        private static List<Vector2> BuildBermOffset(
            List<Vector2> pts, List<Vector2> miterVecs, float[] hwArr, float[] swArr, float sign)
        {
            var res = new List<Vector2>(pts.Count);
            for (var i = 0; i < pts.Count; i++)
                res.Add(pts[i] + miterVecs[i] * (sign * (hwArr[i] + CurbWidthM + swArr[i] + EmbankmentReachM)));
            return res;
        }

        private static bool IsSegmentFastFullClear(
            Vector2 c0, Vector2 c1, Vector2 s0, Vector2 s1, float d0, float d1, float totalLen,
            AcuteForkSideSpec forkSpec, int selfIdx, int skipPartner, int skipJuncA, int skipJuncB,
            RoadSegGrid grid, List<JunctionPatch> junctions)
        {
            var halfLen = 0.5f * Vector2.Distance(c0, c1);
            if (halfLen > 2.4f) return false;
            if (forkSpec.Any && ((forkSpec.StartPartner >= 0 && d0 <= MaxAcuteForkTrimReachM)
                || (forkSpec.EndPartner >= 0 && totalLen - d1 <= MaxAcuteForkTrimReachM)))
                return false;
            var cMid = 0.5f * (c0 + c1); var sMid = 0.5f * (s0 + s1);
            return !IsPointNearAnyJunction(cMid, junctions, skipJuncA, skipJuncB, halfLen + 0.20f, grid)
                && !IsPointNearAnyJunction(sMid, junctions, skipJuncA, skipJuncB, halfLen + 0.32f, grid)
                && ClearanceToOtherRoadEdge(cMid, selfIdx, skipPartner, grid) >= MinRaisedCurbClearM + halfLen
                && ClearanceToOtherRoadEdge(sMid, selfIdx, skipPartner, grid) >= 0.70f + halfLen;
        }

        private static SideClipInfo TryClipSideInterval(
            Vector2 e0, Vector2 e1, Vector2 c0, Vector2 c1, Vector2 s0, Vector2 s1,
            float d0, float d1, float totalLen, AcuteForkSideSpec forkSpec, CornerSideSpec corner,
            int selfIdx, int skipPartner, int skipJuncA, int skipJuncB,
            RoadSegGrid grid, List<JunctionPatch> junctions)
        {
            var nearCorner = (corner.HasStart && d0 <= corner.StartClipM + 4.5f)
                || (corner.HasEnd && totalLen - d1 <= corner.EndClipM + 4.5f);
            if (!nearCorner && IsSegmentFastFullClear(c0, c1, s0, s1, d0, d1, totalLen, forkSpec, selfIdx, skipPartner, skipJuncA, skipJuncB, grid, junctions))
                return new SideClipInfo { Emit = true, TA = 0f, TB = 1f };

            const int steps = 6;
            int firstClr = -1, lastClr = -1, firstAc = -1, lastAc = -1;
            var maxAcClr = 0f; var anyAcuteFork = false;
            var span = MathF.Max(1e-4f, d1 - d0);
            var minT = corner.HasStart && corner.StartClipM > 0.01f ? Math.Clamp((corner.StartClipM - d0) / span, 0f, 1f) : 0f;
            var maxT = corner.HasEnd && corner.EndClipM > 0.01f ? Math.Clamp((totalLen - corner.EndClipM - d0) / span, 0f, 1f) : 1f;
            if (maxT <= minT + 0.01f) return default;

            Span<bool> isAc = stackalloc bool[steps + 1];
            for (var k = 0; k <= steps; k++)
            {
                var t = minT + (maxT - minT) * ((float)k / steps);
                var dist = d0 + span * t;
                var e = Vector2.Lerp(e0, e1, t); var c = Vector2.Lerp(c0, c1, t); var s = Vector2.Lerp(s0, s1, t);
                var inJ = IsPointInsideAnyJunction(c, junctions, skipJuncA, skipJuncB, 0.16f, grid)
                    || IsPointInsideAnyJunction(s, junctions, skipJuncA, skipJuncB, 0.28f, grid);
                if (inJ) continue;
                var skipN = (corner.HasStart && dist <= corner.StartClipM + 4.5f) ? corner.StartNeighbor
                    : ((corner.HasEnd && totalLen - dist <= corner.EndClipM + 4.5f) ? corner.EndNeighbor : -1);
                var clr = ClearanceToOtherRoadEdge3(c, selfIdx, skipPartner, skipN, grid);
                var clrS = ClearanceToOtherRoadEdge3(s, selfIdx, skipPartner, skipN, grid);
                var inFork = IsInAcuteForkTrimZone(e, dist, totalLen, forkSpec, grid);
                if (!inFork && clr >= MinRaisedCurbClearM && clrS >= 0.70f) { if (firstClr < 0) firstClr = k; lastClr = k; }
                else if (inFork || clr >= -0.18f) { isAc[k] = true; if (inFork) anyAcuteFork = true; if (firstAc < 0) firstAc = k; lastAc = k; if (clr > maxAcClr) maxAcClr = clr; }
            }
            var emit = firstClr >= 0 && lastClr > firstClr;
            var capA = emit && firstClr > 0 && isAc[firstClr - 1];
            var capB = emit && lastClr < steps && isAc[lastClr + 1];
            if (emit && capA && capB && Vector2.Distance(c0, c1) * (maxT - minT) * (lastClr - firstClr) / steps < 1.45f)
            {
                emit = false; capA = false; capB = false;
                if (firstAc < 0 || firstClr < firstAc) firstAc = firstClr;
                if (lastClr > lastAc) lastAc = lastClr;
            }
            if (emit && capA && lastAc < firstClr) lastAc = firstClr;
            if (emit && capB && (firstAc < 0 || firstAc > lastClr)) firstAc = lastClr;
            if (!emit && firstClr == steps && lastAc == steps - 1) lastAc = steps;
            if (!emit && firstClr == 0 && lastClr == 0 && firstAc == 1) firstAc = 0;
            var hasAcute = firstAc >= 0 && lastAc > firstAc;
            float MapT(int idx) => minT + (maxT - minT) * ((float)idx / steps);
            return new SideClipInfo
            {
                Emit = emit, TA = emit ? MapT(firstClr) : 0f, TB = emit ? MapT(lastClr) : 0f,
                HasAcute = hasAcute, AcuteFork = anyAcuteFork && hasAcute,
                AcuteA = hasAcute ? MapT(firstAc) : 0f, AcuteB = hasAcute ? MapT(lastAc) : 0f,
                AcuteFill = hasAcute ? Math.Clamp(maxAcClr + CurbWidthM + 0.30f, 0.45f, 1.85f) : 0f,
                CapAtA = capA, CapAtB = capB
            };
        }

        private static bool IsDeadEndValence(Vector2 ep, Dictionary<long, int> epCounts) =>
            !epCounts.TryGetValue(EpKey(ep), out var d) || d <= 1;

        private static List<Vector2> ComputeClampedMiterOffsets(List<Vector2> pts)
        {
            var n = pts.Count; var outVec = new List<Vector2>(n);
            for (var i = 0; i < n; i++)
            {
                var d0 = i > 0 ? (pts[i] - pts[i - 1]) : (pts[1] - pts[0]);
                var d1 = i < n - 1 ? (pts[i + 1] - pts[i]) : (pts[^1] - pts[^2]);
                d0 = d0.sqrMagnitude > 1e-6f ? d0.normalized : Vector2.right;
                d1 = d1.sqrMagnitude > 1e-6f ? d1.normalized : d0;
                var n0 = new Vector2(-d0.y, d0.x); var n1 = new Vector2(-d1.y, d1.x);
                var m = n0 + n1;
                if (m.sqrMagnitude < 1e-4f) m = n0; else m.Normalize();
                outVec.Add(m * (1f / MathF.Max(0.75f, Vector2.Dot(n0, m))));
            }
            return outVec;
        }

        private static List<Vector2> ApplyPerVertexOffset(
            List<Vector2> pts, List<Vector2> miterVecs, float[] hwArr, float sign, float extra)
        {
            var res = new List<Vector2>(pts.Count);
            for (var i = 0; i < pts.Count; i++) res.Add(pts[i] + miterVecs[i] * (sign * hwArr[i] + extra));
            return res;
        }

        private static List<Vector2> TrimPolyline(
            List<Vector2> pts, List<float> ys, float trimStart, float trimEnd, out List<float> outY)
        {
            outY = ys != null ? new List<float>(pts.Count) : null;
            if (trimStart <= 0.01f && trimEnd <= 0.01f) { if (outY != null) outY.AddRange(ys); return new List<Vector2>(pts); }
            var cum = new float[pts.Count];
            for (var i = 1; i < pts.Count; i++) cum[i] = cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
            var total = cum[^1];
            var s0 = Math.Clamp(trimStart, 0f, total); var s1 = Math.Clamp(total - trimEnd, 0f, total);
            if (s1 - s0 < 0.25f) return new List<Vector2>();

            var res = new List<Vector2>(pts.Count);
            SampleAtDist(pts, ys, cum, s0, out var p0, out var y0);
            res.Add(p0); if (outY != null) outY.Add(y0);
            for (var i = 1; i < pts.Count - 1; i++)
                if (cum[i] > s0 + 0.15f && cum[i] < s1 - 0.15f) { res.Add(pts[i]); if (outY != null) outY.Add(ys[i]); }
            SampleAtDist(pts, ys, cum, s1, out var p1, out var y1);
            res.Add(p1); if (outY != null) outY.Add(y1);
            return res;
        }

        private static List<Vector2> DensifyTaperEnds(
            List<Vector2> pts, List<float> ys, float stTaper, float enTaper, out List<float> outY)
        {
            var cum = new float[pts.Count];
            for (var i = 1; i < pts.Count; i++) cum[i] = cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
            var total = cum[^1];
            var res = new List<Vector2>(pts.Count + 8) { pts[0] };
            outY = ys != null ? new List<float>(pts.Count + 8) { ys[0] } : null;
            for (var i = 1; i < pts.Count; i++)
            {
                var d0 = cum[i - 1]; var d1 = cum[i]; var segLen = d1 - d0;
                var inTaper = (stTaper > 0.5f && d0 < stTaper) || (enTaper > 0.5f && d1 > total - enTaper);
                var steps = (inTaper && segLen > 2.4f) ? Math.Min(8, (int)MathF.Ceiling(segLen / 2.2f)) : 1;
                for (var s = 1; s <= steps; s++)
                {
                    var t = (float)s / steps;
                    res.Add(Vector2.Lerp(pts[i - 1], pts[i], t));
                    if (outY != null) outY.Add(ys[i - 1] + (ys[i] - ys[i - 1]) * t);
                }
            }
            return res;
        }

        private static void SampleAtDist(List<Vector2> pts, List<float> ys, float[] cum, float d, out Vector2 pt, out float y)
        {
            for (var i = 1; i < pts.Count; i++)
            {
                if (d > cum[i] && i < pts.Count - 1) continue;
                var t = Math.Clamp((d - cum[i - 1]) / MathF.Max(1e-5f, cum[i] - cum[i - 1]), 0f, 1f);
                pt = Vector2.Lerp(pts[i - 1], pts[i], t);
                y = ys != null ? ys[i - 1] + (ys[i] - ys[i - 1]) * t : 0f;
                return;
            }
            pt = pts[^1]; y = ys != null ? ys[^1] : 0f;
        }

        private static void EmitQuad(
            List<float> verts, Vector2 a, float ya, Vector2 b, float yb, Vector2 c, float yc, Vector2 d, float yd,
            float r, float g, float bl)
        {
            EmitTri(verts, a.x, ya, a.y, b.x, yb, b.y, c.x, yc, c.y, r, g, bl);
            EmitTri(verts, a.x, ya, a.y, c.x, yc, c.y, d.x, yd, d.y, r, g, bl);
        }

        private static void EmitTri(
            List<float> v, float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz,
            float r, float g, float b)
        {
            var ux = bx - ax; var uy = by - ay; var uz = bz - az;
            var vx = cx - ax; var vy = cy - ay; var vz = cz - az;
            var nx = uy * vz - uz * vy; var ny = uz * vx - ux * vz; var nz = ux * vy - uy * vx;
            if (ny < 0f) { nx = -nx; ny = -ny; nz = -nz; }
            var len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 1e-5f) { nx /= len; ny /= len; nz /= len; } else { nx = 0f; ny = 1f; nz = 0f; }
            EmitTriNormal(v, ax, ay, az, bx, by, bz, cx, cy, cz, nx, ny, nz, r, g, b);
        }

        private static void EmitTriNormal(
            List<float> v, float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz,
            float nx, float ny, float nz, float r, float g, float b)
        {
            var n = new Vector3(nx, ny, nz);
            EmitVert(v, ax, ay, az, n, r, g, b);
            EmitVert(v, bx, by, bz, n, r, g, b);
            EmitVert(v, cx, cy, cz, n, r, g, b);
        }

        private static float DistanceToPolyBoundary(Vector2 p, List<Vector2> poly)
        {
            var minD2 = float.MaxValue;
            for (var i = 0; i < poly.Count; i++)
            {
                var a = poly[i]; var b = poly[(i + 1) % poly.Count];
                var ab = b - a; var l2 = ab.sqrMagnitude;
                var t = l2 > 1e-5f ? Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f) : 0f;
                var d2 = (p - (a + ab * t)).sqrMagnitude;
                if (d2 < minD2) minD2 = d2;
            }
            return MathF.Sqrt(minD2);
        }

        private static bool PointInPolygon(Vector2 p, List<Vector2> poly)
        {
            var inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            {
                var a = poly[i]; var b = poly[j];
                if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        private static float PolylineLength(List<Vector2> pts)
        {
            var sum = 0f;
            for (var i = 1; i < pts.Count; i++) sum += Vector2.Distance(pts[i - 1], pts[i]);
            return sum;
        }

        private static float Cross2(Vector2 o, Vector2 a, Vector2 b) =>
            (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
    }
}
