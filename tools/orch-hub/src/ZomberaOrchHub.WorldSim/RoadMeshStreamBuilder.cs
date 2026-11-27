// RoadMeshStreamBuilder.cs — Generates a 1:1 Unity-parity 3D road + trimmed junction apron mesh
// using Zombera's linked RoadMeshBuilder.OffsetPolyline, RoadJunctionGeometry.TryBuildPolygon,
// and RoadJunctionGeometry.ResolveTrimDistance, packed into a compact ZRM1 binary stream.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace ZomberaOrchHub.WorldSim
{
    public static class RoadMeshStreamBuilder
    {
        private const float RoadSurfaceLiftM = 0.24f;
        private const float CurbWidthM = 0.48f;
        private const float StripeHalfWidthM = 0.13f;

        private sealed class JunctionPatch
        {
            public Vector2 Centre;
            public float Y;
            public List<JunctionApproach> Approaches = new();
            public List<Vector2> Polygon;
        }

        public static byte[] BuildBinary(
            LoadedWorldSimScene scene, float focusX, float focusZ, float radiusMeters,
            out int triCount, out int junctionCount, out int roadCount)
        {
            var radius = Math.Clamp(radiusMeters <= 10f ? 850f : radiusMeters, 150f, 2200f);
            var localRoads = scene.QueryPolylinesNear(focusX, focusZ, radius);
            roadCount = localRoads.Count;

            var verts = new List<float>(localRoads.Count * 120);
            var junctions = DetectJunctionPatches(localRoads, scene.Terrain);
            junctionCount = junctions.Count;

            // 1. Paved convex-hull junction polygons (exact RoadJunctionGeometry.TryBuildPolygon!)
            for (var j = 0; j < junctions.Count; j++)
            {
                var jp = junctions[j];
                if (jp.Polygon == null || jp.Polygon.Count < 3) continue;
                EmitConvexPolygonFan(verts, jp.Polygon, jp.Centre, scene.Terrain, jp.Y, 0.18f, 0.20f, 0.24f);
            }

            // 2. Miter-offset road strips trimmed cleanly back to every junction polygon
            for (var i = 0; i < localRoads.Count; i++)
                EmitRoadStrip(verts, localRoads[i], junctions, scene.Terrain);

            triCount = verts.Count / 27; // 3 verts * 9 floats (pos3 + norm3 + col3)
            using var ms = new MemoryStream(16 + verts.Count * 4);
            using var bw = new BinaryWriter(ms);
            bw.Write((byte)'Z'); bw.Write((byte)'R'); bw.Write((byte)'M'); bw.Write((byte)'1');
            bw.Write((uint)triCount);
            bw.Write((uint)junctionCount);
            bw.Write((uint)roadCount);
            for (var i = 0; i < verts.Count; i++) bw.Write(verts[i]);
            return ms.ToArray();
        }

        private static List<JunctionPatch> DetectJunctionPatches(
            List<RoadPolyline> roads, WorldTerrainSampler terrain)
        {
            // Cluster road endpoints within 3.0m into junction centres (same tolerance as JunctionRegistry)
            var patches = new List<JunctionPatch>(128);
            const float weldR2 = 3.0f * 3.0f;

            void AddEndpoint(Vector2 pt, Vector2 dirInto, float halfW, float yVal)
            {
                if (dirInto.sqrMagnitude < 1e-6f) return;
                dirInto.Normalize();
                JunctionPatch found = null;
                for (var i = 0; i < patches.Count; i++)
                {
                    var d = patches[i].Centre - pt;
                    if (d.sqrMagnitude <= weldR2) { found = patches[i]; break; }
                }
                if (found == null)
                {
                    found = new JunctionPatch { Centre = pt, Y = yVal };
                    patches.Add(found);
                }
                // Deduplicate parallel directions within 18 deg
                for (var k = 0; k < found.Approaches.Count; k++)
                {
                    if (Vector2.Dot(found.Approaches[k].ApproachDir, dirInto) > 0.95f)
                    {
                        if (halfW > found.Approaches[k].RoadHalfWidth)
                        {
                            var a = found.Approaches[k];
                            found.Approaches[k] = new JunctionApproach(found.Centre, a.ApproachDir, halfW, halfW + 1.5f);
                        }
                        return;
                    }
                }
                found.Approaches.Add(new JunctionApproach(found.Centre, dirInto, halfW, halfW + 1.5f));
            }

            for (var i = 0; i < roads.Count; i++)
            {
                var rd = roads[i];
                var pts = rd.pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                var hw = MathF.Max(2.5f, rd.widthMeters * 0.5f);
                var hasY = rd.profileY != null && rd.profileY.Count == pts.Count;
                var y0 = hasY ? rd.profileY[0] : terrain.Sample(pts[0].x, pts[0].y);
                var y1 = hasY ? rd.profileY[^1] : terrain.Sample(pts[^1].x, pts[^1].y);

                AddEndpoint(pts[0], pts[0] - pts[1], hw, y0);
                AddEndpoint(pts[^1], pts[^1] - pts[^2], hw, y1);
            }

            var valid = new List<JunctionPatch>(patches.Count);
            for (var i = 0; i < patches.Count; i++)
            {
                var p = patches[i];
                if (p.Approaches.Count < RoadJunctionGeometry.MinimumArms) continue;
                p.Polygon = RoadJunctionGeometry.TryBuildPolygon(p.Centre, p.Approaches);
                if (p.Polygon != null && p.Polygon.Count >= 3) valid.Add(p);
            }
            return valid;
        }

        private static void EmitRoadStrip(
            List<float> verts, RoadPolyline rd, List<JunctionPatch> junctions, WorldTerrainSampler terrain)
        {
            var src = rd.pointsXZ;
            if (src == null || src.Count < 2) return;
            var hasProf = rd.profileY != null && rd.profileY.Count == src.Count;

            // Trim road endpoints cleanly back to any intersecting junction polygon!
            var trimStart = ResolveEndpointTrim(src[0], src[1] - src[0], junctions);
            var trimEnd = ResolveEndpointTrim(src[^1], src[^2] - src[^1], junctions);
            var trimmed = TrimPolyline(src, hasProf ? rd.profileY : null, trimStart, trimEnd, out var trimmedY);
            if (trimmed.Count < 2) return;

            var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
            var left = OffsetPolylineMatched(trimmed, -hw);
            var right = OffsetPolylineMatched(trimmed, hw);
            var count = trimmed.Count;
            if (count < 2) return;

            var (ar, ag, ab) = rd.roadClass switch
            {
                RoadClass.Highway => (0.14f, 0.16f, 0.20f),
                RoadClass.Arterial => (0.18f, 0.20f, 0.24f),
                _ => (0.22f, 0.24f, 0.28f)
            };

            var curbL = OffsetPolylineMatched(trimmed, -(hw + CurbWidthM));
            var curbR = OffsetPolylineMatched(trimmed, hw + CurbWidthM);
            var stripeL = OffsetPolylineMatched(trimmed, -StripeHalfWidthM);
            var stripeR = OffsetPolylineMatched(trimmed, StripeHalfWidthM);

            for (var i = 1; i < count; i++)
            {
                var y0 = (trimmedY != null ? trimmedY[i - 1] : terrain.Sample(trimmed[i - 1].x, trimmed[i - 1].y)) + RoadSurfaceLiftM;
                var y1 = (trimmedY != null ? trimmedY[i] : terrain.Sample(trimmed[i].x, trimmed[i].y)) + RoadSurfaceLiftM;

                // Main asphalt surface
                EmitQuad(verts, left[i - 1], y0, right[i - 1], y0, right[i], y1, left[i], y1, ar, ag, ab);

                // Raised concrete curb shoulders on both sides
                if (i < curbL.Count && i < curbR.Count)
                {
                    EmitQuad(verts, curbL[i - 1], y0 + 0.05f, left[i - 1], y0 + 0.05f, left[i], y1 + 0.05f, curbL[i], y1 + 0.05f, 0.48f, 0.50f, 0.52f);
                    EmitQuad(verts, right[i - 1], y0 + 0.05f, curbR[i - 1], y0 + 0.05f, curbR[i], y1 + 0.05f, right[i], y1 + 0.05f, 0.48f, 0.50f, 0.52f);
                }

                // Centre lane line (yellow on highways/arterials, light grey on local roads)
                if (i < stripeL.Count && i < stripeR.Count && (rd.roadClass != RoadClass.Local || (i & 1) == 0))
                {
                    var (sr, sg, sb2) = rd.roadClass == RoadClass.Highway ? (0.94f, 0.76f, 0.18f) : (0.78f, 0.80f, 0.84f);
                    EmitQuad(verts, stripeL[i - 1], y0 + 0.025f, stripeR[i - 1], y0 + 0.025f, stripeR[i], y1 + 0.025f, stripeL[i], y1 + 0.025f, sr, sg, sb2);
                }
            }
        }

        private static List<Vector2> OffsetPolylineMatched(List<Vector2> pts, float offsetMeters)
        {
            var raw = RoadMeshBuilder.OffsetPolyline(pts, offsetMeters);
            if (raw.Count == pts.Count) return raw;
            // Fallback 1:1 per-vertex miter when bevel/dedup changed vertex count so L/R strips stay aligned
            var outPts = new List<Vector2>(pts.Count);
            for (var i = 0; i < pts.Count; i++)
            {
                var d0 = i > 0 ? (pts[i] - pts[i - 1]).normalized : (pts[1] - pts[0]).normalized;
                var d1 = i < pts.Count - 1 ? (pts[i + 1] - pts[i]).normalized : (pts[^1] - pts[^2]).normalized;
                var n = new Vector2(-d0.y, d0.x) + new Vector2(-d1.y, d1.x);
                if (n.sqrMagnitude < 1e-5f) n = new Vector2(-d0.y, d0.x);
                n.Normalize();
                var dot = MathF.Max(0.45f, Vector2.Dot(new Vector2(-d0.y, d0.x), n));
                outPts.Add(pts[i] + n * (offsetMeters / dot));
            }
            return outPts;
        }

        private static float ResolveEndpointTrim(Vector2 ep, Vector2 outward, List<JunctionPatch> junctions)
        {
            if (outward.sqrMagnitude < 1e-6f) return 0f;
            for (var i = 0; i < junctions.Count; i++)
            {
                var jp = junctions[i];
                if ((jp.Centre - ep).sqrMagnitude > 225f) continue;
                var d = RoadJunctionGeometry.ResolveTerminalTrimDistance(ep, outward, jp.Polygon);
                if (d > 0.01f) return d;
            }
            return 0f;
        }

        private static List<Vector2> TrimPolyline(
            List<Vector2> pts, List<float> ys, float trimStart, float trimEnd, out List<float> outY)
        {
            outY = ys != null ? new List<float>(pts.Count) : null;
            if (trimStart <= 0.01f && trimEnd <= 0.01f)
            {
                if (outY != null) outY.AddRange(ys);
                return new List<Vector2>(pts);
            }
            var cum = new float[pts.Count];
            for (var i = 1; i < pts.Count; i++) cum[i] = cum[i - 1] + Vector2.Distance(pts[i - 1], pts[i]);
            var total = cum[^1];
            var s0 = Math.Clamp(trimStart, 0f, total);
            var s1 = Math.Clamp(total - trimEnd, 0f, total);
            if (s1 - s0 < 0.35f) return new List<Vector2>();

            var res = new List<Vector2>(pts.Count);
            SampleAtDist(pts, ys, cum, s0, out var p0, out var y0);
            res.Add(p0); if (outY != null) outY.Add(y0);
            for (var i = 1; i < pts.Count - 1; i++)
            {
                if (cum[i] > s0 + 0.05f && cum[i] < s1 - 0.05f)
                {
                    res.Add(pts[i]); if (outY != null) outY.Add(ys[i]);
                }
            }
            SampleAtDist(pts, ys, cum, s1, out var p1, out var y1);
            res.Add(p1); if (outY != null) outY.Add(y1);
            return res;
        }

        private static void SampleAtDist(
            List<Vector2> pts, List<float> ys, float[] cum, float d, out Vector2 pt, out float y)
        {
            for (var i = 1; i < pts.Count; i++)
            {
                if (d <= cum[i] || i == pts.Count - 1)
                {
                    var span = MathF.Max(1e-5f, cum[i] - cum[i - 1]);
                    var t = Math.Clamp((d - cum[i - 1]) / span, 0f, 1f);
                    pt = Vector2.Lerp(pts[i - 1], pts[i], t);
                    y = ys != null ? ys[i - 1] + (ys[i] - ys[i - 1]) * t : 0f;
                    return;
                }
            }
            pt = pts[^1]; y = ys != null ? ys[^1] : 0f;
        }

        private static void EmitConvexPolygonFan(
            List<float> verts, List<Vector2> poly, Vector2 centre, WorldTerrainSampler terrain,
            float baseY, float r, float g, float b)
        {
            var cy = (float.IsFinite(baseY) ? baseY : terrain.Sample(centre.x, centre.y)) + RoadSurfaceLiftM;
            for (var i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var c = poly[(i + 1) % poly.Count];
                EmitTri(verts, centre.x, cy, centre.y, a.x, cy, a.y, c.x, cy, c.y, r, g, b);
            }
        }

        private static void EmitQuad(
            List<float> verts, Vector2 a, float ya, Vector2 b, float yb, Vector2 c, float yc, Vector2 d, float yd,
            float r, float g, float bl)
        {
            EmitTri(verts, a.x, ya, a.y, b.x, yb, b.y, c.x, yc, c.y, r, g, bl);
            EmitTri(verts, a.x, ya, a.y, c.x, yc, c.y, d.x, yd, d.y, r, g, bl);
        }

        private static void EmitTri(
            List<float> v,
            float ax, float ay, float az, float bx, float by, float bz, float cx, float cy, float cz,
            float r, float g, float b)
        {
            var ux = bx - ax; var uy = by - ay; var uz = bz - az;
            var vx = cx - ax; var vy = cy - ay; var vz = cz - az;
            var nx = uy * vz - uz * vy;
            var ny = uz * vx - ux * vz;
            var nz = ux * vy - uy * vx;
            if (ny < 0f) { nx = -nx; ny = -ny; nz = -nz; }
            var len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 1e-5f) { nx /= len; ny /= len; nz /= len; } else { nx = 0f; ny = 1f; nz = 0f; }

            v.Add(ax); v.Add(ay); v.Add(az); v.Add(nx); v.Add(ny); v.Add(nz); v.Add(r); v.Add(g); v.Add(b);
            v.Add(bx); v.Add(by); v.Add(bz); v.Add(nx); v.Add(ny); v.Add(nz); v.Add(r); v.Add(g); v.Add(b);
            v.Add(cx); v.Add(cy); v.Add(cz); v.Add(nx); v.Add(ny); v.Add(nz); v.Add(r); v.Add(g); v.Add(b);
        }
    }
}
