// RoadMeshStreamBuilder.DeckSmoothing.cs — Longitudinal cross-slope tilt & elevation smoothing,
// shared smooth per-vertex deck normals (synced across junction mouths & deg-2 seams), and
// symmetric bilinear subdivision for twisted curved road deck quads with zero diagonal shading seams.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace ZomberaOrchHub.WorldSim
{
    public static partial class RoadMeshStreamBuilder
    {
        private const float MaxDeckTiltRatePerM = 0.068f;
        private const float BaseDeckEdgeLiftM = 0.10f;
        private const float MaxDeckEdgeLiftM = 0.36f;
        private const float MinTwistSubdivM = 0.075f;

        private readonly record struct DeckNormalSpan(
            Vector3 L0, Vector3 L1, Vector3 C0, Vector3 C1, Vector3 R0, Vector3 R1);

        private static void SmoothCrossSectionsLongitudinal(RoadGeom g)
        {
            var secs = g.Sections;
            if (secs == null || secs.Length < 4) return;
            var n = secs.Length;
            var minSec = (CrossSection[])secs.Clone();
            var curbLift = g.HasSidewalk ? CurbLipHeightM : 0.02f;

            var tilt = BuildSmoothedTiltProfile(g, minSec);
            var liftCaps = ComputeAdaptiveEdgeLiftCaps(minSec, tilt);
            var mid = BuildSmoothedMidlineProfile(minSec, tilt, liftCaps);
            for (var i = 0; i < n; i++)
            {
                var lo = minSec[i];
                var halfT = 0.5f * tilt[i];
                var cap = liftCaps[i];
                var yL = Math.Clamp(mid[i] - halfT, lo.YLeft, lo.YLeft + cap);
                var yR = Math.Clamp(mid[i] + halfT, lo.YRight, lo.YRight + cap);
                var yC = MathF.Max(lo.YCenter, 0.5f * (yL + yR) + 0.035f);
                yC = MathF.Min(yC, lo.YCenter + cap);
                secs[i] = new CrossSection
                {
                    YCenter = yC, YLeft = yL, YRight = yR,
                    YSideL = MathF.Max(lo.YSideL, yL + curbLift),
                    YSideR = MathF.Max(lo.YSideR, yR + curbLift),
                    YGroundBermL = lo.YGroundBermL, YGroundBermR = lo.YGroundBermR
                };
            }
            SmoothSidewalkHeights(secs, minSec, curbLift);
        }

        private static float[] ComputeAdaptiveEdgeLiftCaps(CrossSection[] minSec, float[] tilt)
        {
            var n = minSec.Length;
            var caps = new float[n];
            for (var i = 0; i < n; i++)
            {
                var twistDelta = MathF.Abs(tilt[i] - (minSec[i].YRight - minSec[i].YLeft));
                caps[i] = MathF.Min(MaxDeckEdgeLiftM, BaseDeckEdgeLiftM + twistDelta * 0.65f);
            }
            return caps;
        }

        private static float[] BuildSmoothedTiltProfile(RoadGeom g, CrossSection[] minSec)
        {
            var n = minSec.Length;
            var tilt = new float[n];
            for (var i = 0; i < n; i++) tilt[i] = minSec[i].YRight - minSec[i].YLeft;

            // 1. Enforce highway superelevation twist rate-limit bidirectionally (leaves smooth hillside bends untouched)
            for (var iter = 0; iter < 10; iter++)
            {
                for (var i = 1; i < n; i++) ClampTiltPair(tilt, i - 1, i, g.Cum[i] - g.Cum[i - 1]);
                for (var i = n - 2; i >= 0; i--) ClampTiltPair(tilt, i, i + 1, g.Cum[i + 1] - g.Cum[i]);
            }

            // 2. Round only sharp local tilt kinks (2nd difference > 3.5cm) without eroding broad hillside cross-slopes
            var tmp = new float[n];
            for (var pass = 0; pass < 6; pass++)
            {
                tmp[0] = tilt[0];
                tmp[n - 1] = tilt[n - 1];
                for (var i = 1; i < n - 1; i++)
                {
                    var avg = 0.5f * (tilt[i - 1] + tilt[i + 1]);
                    var kink = MathF.Abs(avg - tilt[i]);
                    var w = kink > 0.035f ? Math.Clamp((kink - 0.035f) / 0.06f, 0f, 0.50f) : 0f;
                    tmp[i] = tilt[i] + (avg - tilt[i]) * w;
                }
                Array.Copy(tmp, tilt, n);
            }

            // Keep every station's tilt feasible within the allowed max edge lift above raw terrain
            for (var i = 0; i < n; i++)
            {
                var rawTilt = minSec[i].YRight - minSec[i].YLeft;
                tilt[i] = Math.Clamp(tilt[i], rawTilt - MaxDeckEdgeLiftM, rawTilt + MaxDeckEdgeLiftM);
            }
            return tilt;
        }

        private static void ClampTiltPair(float[] tilt, int a, int b, float segLen)
        {
            var maxDelta = MathF.Max(0.055f, MathF.Max(0.5f, segLen) * MaxDeckTiltRatePerM);
            var diff = tilt[b] - tilt[a];
            if (MathF.Abs(diff) <= maxDelta) return;
            var excess = (MathF.Abs(diff) - maxDelta) * 0.5f;
            var sgn = diff > 0f ? 1f : -1f;
            tilt[a] += sgn * excess;
            tilt[b] -= sgn * excess;
        }

        private static float[] BuildSmoothedMidlineProfile(CrossSection[] minSec, float[] tilt, float[] liftCaps)
        {
            var n = minSec.Length;
            var floorMid = new float[n];
            var capMid = new float[n];
            var mid = new float[n];
            for (var i = 0; i < n; i++)
            {
                var lo = minSec[i];
                var halfT = 0.5f * tilt[i];
                var cap = liftCaps[i];
                var fL = lo.YLeft + halfT;
                var fR = lo.YRight - halfT;
                floorMid[i] = MathF.Max(fL, fR);
                var cL = lo.YLeft + cap + halfT;
                var cR = lo.YRight + cap - halfT;
                capMid[i] = MathF.Max(floorMid[i], MathF.Min(cL, cR));
                mid[i] = floorMid[i];
            }

            var tmp = new float[n];
            for (var pass = 0; pass < 10; pass++)
            {
                tmp[0] = mid[0];
                tmp[n - 1] = mid[n - 1];
                for (var i = 1; i < n - 1; i++)
                    tmp[i] = Math.Clamp(0.25f * mid[i - 1] + 0.50f * mid[i] + 0.25f * mid[i + 1], floorMid[i], capMid[i]);
                Array.Copy(tmp, mid, n);
            }
            return mid;
        }

        private static void SmoothSidewalkHeights(CrossSection[] secs, CrossSection[] minSec, float curbLift)
        {
            var n = secs.Length;
            var tmpL = new float[n];
            var tmpR = new float[n];
            for (var pass = 0; pass < 6; pass++)
            {
                tmpL[0] = secs[0].YSideL; tmpL[n - 1] = secs[n - 1].YSideL;
                tmpR[0] = secs[0].YSideR; tmpR[n - 1] = secs[n - 1].YSideR;
                for (var i = 1; i < n - 1; i++)
                {
                    var loL = MathF.Max(minSec[i].YSideL, secs[i].YLeft + curbLift);
                    var loR = MathF.Max(minSec[i].YSideR, secs[i].YRight + curbLift);
                    var hiL = MathF.Max(loL, minSec[i].YSideL + 0.10f);
                    var hiR = MathF.Max(loR, minSec[i].YSideR + 0.10f);
                    tmpL[i] = Math.Clamp(0.25f * secs[i - 1].YSideL + 0.50f * secs[i].YSideL + 0.25f * secs[i + 1].YSideL, loL, hiL);
                    tmpR[i] = Math.Clamp(0.25f * secs[i - 1].YSideR + 0.50f * secs[i].YSideR + 0.25f * secs[i + 1].YSideR, loR, hiR);
                }
                for (var i = 1; i < n - 1; i++)
                {
                    var s = secs[i];
                    s.YSideL = tmpL[i];
                    s.YSideR = tmpR[i];
                    secs[i] = s;
                }
            }
        }

        private static void ComputeAllRoadDeckNormals(RoadGeom[] geoms, List<JunctionPatch> junctions)
        {
            HarmonizeJunctionCornerSidewalkHeights(junctions, geoms);
            for (var i = 0; i < geoms.Length; i++)
                if (!geoms[i].Suppressed && geoms[i].Pts != null && geoms[i].Pts.Count >= 2 && geoms[i].Sections != null)
                    ComputeRoadDeckNormals(geoms[i], junctions);

            for (var i = 0; i < geoms.Length; i++)
                if (!geoms[i].Suppressed && geoms[i].DeckNormC != null)
                {
                    SyncDeg2SeamDeckNormals(geoms[i], false, geoms[i].StartSeam, geoms);
                    SyncDeg2SeamDeckNormals(geoms[i], true, geoms[i].EndSeam, geoms);
                }
        }

        private static void ComputeRoadDeckNormals(RoadGeom g, List<JunctionPatch> junctions)
        {
            var n = g.Pts.Count;
            var accL = new Vector3[n];
            var accC = new Vector3[n];
            var accR = new Vector3[n];
            for (var i = 1; i < n; i++)
            {
                var s0 = g.Sections[i - 1]; var s1 = g.Sections[i];
                var nL = QuadAreaNormal(g.Left[i - 1], s0.YLeft, g.Pts[i - 1], s0.YCenter, g.Pts[i], s1.YCenter, g.Left[i], s1.YLeft);
                var nR = QuadAreaNormal(g.Pts[i - 1], s0.YCenter, g.Right[i - 1], s0.YRight, g.Right[i], s1.YRight, g.Pts[i], s1.YCenter);
                accL[i - 1] += nL; accL[i] += nL;
                accC[i - 1] += nL + nR; accC[i] += nL + nR;
                accR[i - 1] += nR; accR[i] += nR;
            }

            var normL = NormalizeStationArray(accL);
            var normC = NormalizeStationArray(accC);
            var normR = NormalizeStationArray(accR);
            SmoothNormalArray(normL);
            SmoothNormalArray(normC);
            SmoothNormalArray(normR);

            LockEndpointNormalToJunction(g.StartJunc, junctions, normL, normC, normR, 0);
            LockEndpointNormalToJunction(g.EndJunc, junctions, normL, normC, normR, n - 1);
            g.DeckNormL = normL;
            g.DeckNormC = normC;
            g.DeckNormR = normR;
        }

        private static Vector3 QuadAreaNormal(
            Vector2 a, float ya, Vector2 b, float yb, Vector2 c, float yc, Vector2 d, float yd)
        {
            var n1 = UpwardTriCross(a, ya, b, yb, c, yc);
            var n2 = UpwardTriCross(a, ya, c, yc, d, yd);
            var sum = n1 + n2;
            return sum.sqrMagnitude > 1e-8f ? sum : Vector3.up * 0.01f;
        }

        private static Vector3 UpwardTriCross(Vector2 a, float ya, Vector2 b, float yb, Vector2 c, float yc)
        {
            var u = new Vector3(b.x - a.x, yb - ya, b.y - a.y);
            var v = new Vector3(c.x - a.x, yc - ya, c.y - a.y);
            var n = Vector3.Cross(u, v);
            return n.y < 0f ? -n : n;
        }

        private static Vector3[] NormalizeStationArray(Vector3[] acc)
        {
            var res = new Vector3[acc.Length];
            for (var i = 0; i < acc.Length; i++)
            {
                var v = acc[i];
                res[i] = v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.up;
            }
            return res;
        }

        private static void SmoothNormalArray(Vector3[] arr)
        {
            var n = arr.Length;
            if (n < 3) return;
            var tmp = new Vector3[n];
            tmp[0] = arr[0]; tmp[n - 1] = arr[n - 1];
            for (var i = 1; i < n - 1; i++)
            {
                var s = arr[i - 1] * 0.22f + arr[i] * 0.56f + arr[i + 1] * 0.22f;
                tmp[i] = s.sqrMagnitude > 1e-8f ? s.normalized : arr[i];
            }
            Array.Copy(tmp, arr, n);
        }

        private static void LockEndpointNormalToJunction(
            int juncIdx, List<JunctionPatch> junctions, Vector3[] nL, Vector3[] nC, Vector3[] nR, int idx)
        {
            if (juncIdx < 0 || junctions == null || juncIdx >= junctions.Count) return;
            var jp = junctions[juncIdx];
            var jn = new Vector3(jp.PlaneNx, jp.PlaneNy, jp.PlaneNz);
            if (jn.sqrMagnitude < 1e-6f) return;
            jn.Normalize();
            nL[idx] = jn; nC[idx] = jn; nR[idx] = jn;
        }

        private static void SyncDeg2SeamDeckNormals(RoadGeom a, bool aAtEnd, Deg2Seam seam, RoadGeom[] geoms)
        {
            if (seam == null || !seam.Active || seam.PartnerRoadIdx <= a.RoadIdx) return;
            var b = geoms[seam.PartnerRoadIdx];
            if (b.Suppressed || b.DeckNormC == null) return;
            var ia = aAtEnd ? a.Pts.Count - 1 : 0;
            var ib = seam.PartnerAtEnd ? b.Pts.Count - 1 : 0;
            var same = Vector2.Dot(a.Normals[ia], b.Normals[ib]) >= 0f;
            var nC = SafeNorm(a.DeckNormC[ia] + b.DeckNormC[ib]);
            var nL = SafeNorm(a.DeckNormL[ia] + (same ? b.DeckNormL[ib] : b.DeckNormR[ib]));
            var nR = SafeNorm(a.DeckNormR[ia] + (same ? b.DeckNormR[ib] : b.DeckNormL[ib]));
            a.DeckNormC[ia] = nC; a.DeckNormL[ia] = nL; a.DeckNormR[ia] = nR;
            b.DeckNormC[ib] = nC; b.DeckNormL[ib] = same ? nL : nR; b.DeckNormR[ib] = same ? nR : nL;
        }

        private static Vector3 SafeNorm(Vector3 v) => v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.up;

        private static DeckNormalSpan GetDeckNormalSpan(RoadGeom g, int segIdx)
        {
            if (g.DeckNormC == null || segIdx <= 0 || segIdx >= g.DeckNormC.Length)
                return new DeckNormalSpan(Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.up);
            return new DeckNormalSpan(
                g.DeckNormL[segIdx - 1], g.DeckNormL[segIdx],
                g.DeckNormC[segIdx - 1], g.DeckNormC[segIdx],
                g.DeckNormR[segIdx - 1], g.DeckNormR[segIdx]);
        }

        private static void EmitRoadDeckWithGutters(
            List<float> verts, RoadClass cls,
            Vector2 c0, Vector2 c1, Vector2 l0, Vector2 l1, Vector2 r0, Vector2 r1,
            CrossSection s0, CrossSection s1, DeckNormalSpan dn, float localToneBlend = 0f)
        {
            var (ar, ag, ab) = cls switch
            {
                RoadClass.Highway => (0.16f, 0.17f, 0.19f),
                RoadClass.Arterial => (0.19f, 0.20f, 0.23f),
                _ => (0.23f, 0.24f, 0.27f)
            };
            if (localToneBlend > 0.001f)
            {
                var (tr, tg, tb) = cls == RoadClass.Local ? (0.19f, 0.20f, 0.23f) : (0.23f, 0.24f, 0.27f);
                ar += (tr - ar) * localToneBlend;
                ag += (tg - ag) * localToneBlend;
                ab += (tb - ab) * localToneBlend;
            }
            var deckCol = new Vector3(ar, ag, ab);
            if (cls == RoadClass.Highway || cls == RoadClass.Arterial)
            {
                var gl0 = Vector2.Lerp(l0, c0, 0.13f); var gl1 = Vector2.Lerp(l1, c1, 0.13f);
                var gr0 = Vector2.Lerp(r0, c0, 0.13f); var gr1 = Vector2.Lerp(r1, c1, 0.13f);
                var yGl0 = s0.YLeft + (s0.YCenter - s0.YLeft) * 0.13f;
                var yGl1 = s1.YLeft + (s1.YCenter - s1.YLeft) * 0.13f;
                var yGr0 = s0.YRight + (s0.YCenter - s0.YRight) * 0.13f;
                var yGr1 = s1.YRight + (s1.YCenter - s1.YRight) * 0.13f;
                var nGl0 = SafeNorm(Vector3.Lerp(dn.L0, dn.C0, 0.13f));
                var nGl1 = SafeNorm(Vector3.Lerp(dn.L1, dn.C1, 0.13f));
                var nGr0 = SafeNorm(Vector3.Lerp(dn.R0, dn.C0, 0.13f));
                var nGr1 = SafeNorm(Vector3.Lerp(dn.R1, dn.C1, 0.13f));
                var gutCol = new Vector3(ar * 0.78f, ag * 0.78f, ab * 0.80f);
                EmitSmoothDeckQuad(verts, l0, s0.YLeft, dn.L0, gl0, yGl0, nGl0, gl1, yGl1, nGl1, l1, s1.YLeft, dn.L1, gutCol);
                EmitSmoothDeckQuad(verts, gl0, yGl0, nGl0, c0, s0.YCenter, dn.C0, c1, s1.YCenter, dn.C1, gl1, yGl1, nGl1, deckCol);
                EmitSmoothDeckQuad(verts, c0, s0.YCenter, dn.C0, gr0, yGr0, nGr0, gr1, yGr1, nGr1, c1, s1.YCenter, dn.C1, deckCol);
                EmitSmoothDeckQuad(verts, gr0, yGr0, nGr0, r0, s0.YRight, dn.R0, r1, s1.YRight, dn.R1, gr1, yGr1, nGr1, gutCol);
                return;
            }

            // Local streets: 2 vertex-colored smooth quads (darker curb-edge gutter tone shading smoothly to crown)
            var edgeCol = new Vector3(ar * 0.84f, ag * 0.84f, ab * 0.86f);
            EmitSmoothColoredDeckQuad(verts, l0, s0.YLeft, dn.L0, edgeCol, c0, s0.YCenter, dn.C0, deckCol, c1, s1.YCenter, dn.C1, deckCol, l1, s1.YLeft, dn.L1, edgeCol);
            EmitSmoothColoredDeckQuad(verts, c0, s0.YCenter, dn.C0, deckCol, r0, s0.YRight, dn.R0, edgeCol, r1, s1.YRight, dn.R1, edgeCol, c1, s1.YCenter, dn.C1, deckCol);
        }

        private static void EmitSmoothColoredDeckQuad(
            List<float> v,
            Vector2 a, float ya, Vector3 na, Vector3 ca, Vector2 b, float yb, Vector3 nb, Vector3 cb,
            Vector2 c, float yc, Vector3 nc, Vector3 cc, Vector2 d, float yd, Vector3 nd, Vector3 cd)
        {
            var warp = MathF.Abs((ya + yc) - (yb + yd));
            var nSpread = MathF.Min(Vector3.Dot(na, nc), Vector3.Dot(nb, nd));
            if (warp > MinTwistSubdivM || nSpread < 0.996f)
            {
                var m = 0.25f * (a + b + c + d); var ym = 0.25f * (ya + yb + yc + yd);
                var nm = SafeNorm(na + nb + nc + nd); var cm = 0.25f * (ca + cb + cc + cd);
                EmitSmoothColoredTri(v, a, ya, na, ca, b, yb, nb, cb, m, ym, nm, cm);
                EmitSmoothColoredTri(v, b, yb, nb, cb, c, yc, nc, cc, m, ym, nm, cm);
                EmitSmoothColoredTri(v, c, yc, nc, cc, d, yd, nd, cd, m, ym, nm, cm);
                EmitSmoothColoredTri(v, d, yd, nd, cd, a, ya, na, ca, m, ym, nm, cm);
                return;
            }
            EmitSmoothColoredQuad(v, a, ya, na, ca, b, yb, nb, cb, c, yc, nc, cc, d, yd, nd, cd);
        }

        private static void EmitSmoothColoredTri(
            List<float> v, Vector2 a, float ya, Vector3 na, Vector3 ca, Vector2 b, float yb, Vector3 nb, Vector3 cb,
            Vector2 c, float yc, Vector3 nc, Vector3 cc)
        {
            EmitVert(v, a.x, ya, a.y, na, ca.x, ca.y, ca.z);
            EmitVert(v, b.x, yb, b.y, nb, cb.x, cb.y, cb.z);
            EmitVert(v, c.x, yc, c.y, nc, cc.x, cc.y, cc.z);
        }

        private static void EmitSmoothDeckQuad(
            List<float> v,
            Vector2 a, float ya, Vector3 na, Vector2 b, float yb, Vector3 nb,
            Vector2 c, float yc, Vector3 nc, Vector2 d, float yd, Vector3 nd, Vector3 col)
        {
            var warp = MathF.Abs((ya + yc) - (yb + yd));
            var nSpread = MathF.Min(Vector3.Dot(na, nc), Vector3.Dot(nb, nd));
            if (warp > MinTwistSubdivM || nSpread < 0.996f)
            {
                var m = 0.25f * (a + b + c + d);
                var ym = 0.25f * (ya + yb + yc + yd);
                var nm = SafeNorm(na + nb + nc + nd);
                EmitSmoothDeckTri(v, a, ya, na, b, yb, nb, m, ym, nm, col);
                EmitSmoothDeckTri(v, b, yb, nb, c, yc, nc, m, ym, nm, col);
                EmitSmoothDeckTri(v, c, yc, nc, d, yd, nd, m, ym, nm, col);
                EmitSmoothDeckTri(v, d, yd, nd, a, ya, na, m, ym, nm, col);
                return;
            }
            EmitSmoothDeckTri(v, a, ya, na, b, yb, nb, c, yc, nc, col);
            EmitSmoothDeckTri(v, a, ya, na, c, yc, nc, d, yd, nd, col);
        }

        private static void EmitSmoothDeckTri(
            List<float> v, Vector2 a, float ya, Vector3 na, Vector2 b, float yb, Vector3 nb,
            Vector2 c, float yc, Vector3 nc, Vector3 col)
        {
            EmitVert(v, a.x, ya, a.y, na, col.x, col.y, col.z);
            EmitVert(v, b.x, yb, b.y, nb, col.x, col.y, col.z);
            EmitVert(v, c.x, yc, c.y, nc, col.x, col.y, col.z);
        }

        // Unfolds backward-doubling inside road/curb/sidewalk offset loops where tight curve radius < offset.
        private static void SanitizeRoadBaseOffsets(RoadGeom g)
        {
            SanitizeOffsetCurve(g.Pts, g.Cum, g.Left, g.Pts, g.Normals, -1f, 0.35f);
            SanitizeOffsetCurve(g.Pts, g.Cum, g.Right, g.Pts, g.Normals, 1f, 0.35f);
            SanitizeOffsetCurve(g.Pts, g.Cum, g.CurbL, g.Left, g.Normals, -1f, 0.14f);
            SanitizeOffsetCurve(g.Pts, g.Cum, g.CurbR, g.Right, g.Normals, 1f, 0.14f);
        }

        private static void SanitizeRoadSideOffsets(RoadGeom g)
        {
            SanitizeOffsetCurve(g.Pts, g.Cum, g.SideL, g.CurbL, g.Normals, -1f, 0.20f);
            SanitizeOffsetCurve(g.Pts, g.Cum, g.SideR, g.CurbR, g.Normals, 1f, 0.20f);
        }

        private static void SanitizeOffsetCurve(
            List<Vector2> pts, float[] cum, List<Vector2> offsets, List<Vector2> innerRef,
            List<Vector2> normals, float sideSign, float minClearM)
        {
            var n = pts.Count;
            if (n < 4 || offsets == null || offsets.Count != n) return;
            var i = 1;
            while (i < n)
            {
                if (!IsOffsetSegmentFolded(pts[i - 1], pts[i], offsets[i - 1], offsets[i])) { i++; continue; }
                var a = Math.Max(0, i - 2);
                var b = i;
                while (b + 1 < n && IsOffsetSegmentFolded(pts[b], pts[b + 1], offsets[b], offsets[b + 1])) b++;
                b = Math.Min(n - 1, b + 1);
                while (b + 1 < n && Vector2.Dot(offsets[b] - offsets[a], pts[b] - pts[a]) <= 0.1f) b++;
                UnfoldOffsetRun(cum, offsets, innerRef, normals, sideSign, minClearM, a, b);
                i = b + 1;
            }
        }

        private static bool IsOffsetSegmentFolded(Vector2 p0, Vector2 p1, Vector2 o0, Vector2 o1)
        {
            var seg = p1 - p0;
            var len2 = seg.sqrMagnitude;
            if (len2 < 1e-4f) return false;
            return Vector2.Dot(o1 - o0, seg) < 0.04f * len2;
        }

        private static void UnfoldOffsetRun(
            float[] cum, List<Vector2> offsets, List<Vector2> innerRef, List<Vector2> normals,
            float sideSign, float minClearM, int a, int b)
        {
            var span = MathF.Max(1e-4f, cum[b] - cum[a]);
            var startPt = offsets[a];
            var endPt = offsets[b];
            for (var k = a + 1; k < b; k++)
            {
                var t = (cum[k] - cum[a]) / span;
                var cand = Vector2.Lerp(startPt, endPt, t);
                var outDir = (normals[k] * sideSign).normalized;
                var clearance = Vector2.Dot(cand - innerRef[k], outDir);
                if (clearance < minClearM) cand += outDir * (minClearM - clearance);
                offsets[k] = cand;
            }
            for (var k = a + 1; k < b; k++)
                offsets[k] = 0.25f * offsets[k - 1] + 0.50f * offsets[k] + 0.25f * offsets[k + 1];
        }
    }
}
