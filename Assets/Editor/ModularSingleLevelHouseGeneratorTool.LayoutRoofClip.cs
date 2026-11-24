#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static List<List<Vector2>> RoofFacetPolygons(
            LayoutRoof roof, int plane, List<Vector2[]> triangles)
        {
            var polygons = new List<List<Vector2>>();
            foreach (var triangle in triangles)
            {
                var polygon = new List<Vector2>(triangle);
                for (var other = 0; other < roof.Planes.Count; other++)
                {
                    if (other == plane)
                        continue;
                    var a = roof.Planes[plane];
                    var b = roof.Planes[other];
                    var normal = a.Gradient - b.Gradient;
                    var offset = 1e-5f - (a.Offset - b.Offset);
                    if (!RoofClipPlane(polygon, normal, offset))
                    {
                        polygon.Clear();
                        break;
                    }

                    if (polygon.Count < 3)
                        break;
                }

                if (polygon.Count >= 3 && RoofPolygonArea(polygon) > 1e-7f)
                    polygons.Add(polygon);
            }

            return polygons;
        }

        private static List<Vector2[]> RoofTriangulate(List<Vector2> polygon)
        {
            var result = new List<Vector2[]>();
            if (polygon == null || polygon.Count < 3)
                return result;
            var points = new List<Vector2>(polygon);
            if (RoofSignedArea(points) < 0f)
                points.Reverse();
            var indices = new List<int>(points.Count);
            for (var i = 0; i < points.Count; i++)
                indices.Add(i);
            var guard = points.Count * points.Count;
            while (indices.Count > 3 && guard-- > 0)
            {
                var ear = -1;
                for (var i = 0; i < indices.Count; i++)
                {
                    var prev = indices[(i + indices.Count - 1) % indices.Count];
                    var current = indices[i];
                    var next = indices[(i + 1) % indices.Count];
                    if (PlanCross(points[current] - points[prev], points[next] - points[current]) <=
                        1e-9f)
                        continue;
                    var blocked = false;
                    foreach (var index in indices)
                    {
                        if (index == prev || index == current || index == next)
                            continue;
                        if (RoofPointInTriangle(points[index], points[prev], points[current],
                                points[next]))
                        {
                            blocked = true;
                            break;
                        }
                    }

                    if (blocked)
                        continue;
                    result.Add(new[] { points[prev], points[current], points[next] });
                    indices.RemoveAt(i);
                    ear = i;
                    break;
                }

                if (ear < 0)
                    return new List<Vector2[]>();
            }

            if (indices.Count == 3)
                result.Add(new[] { points[indices[0]], points[indices[1]], points[indices[2]] });
            return result;
        }

        private static bool RoofPointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            var ab = PlanCross(b - a, p - a);
            var bc = PlanCross(c - b, p - b);
            var ca = PlanCross(a - c, p - c);
            return (ab >= -1e-9f && bc >= -1e-9f && ca >= -1e-9f) ||
                   (ab <= 1e-9f && bc <= 1e-9f && ca <= 1e-9f);
        }

        private static bool RoofClipPlane(List<Vector2> polygon, Vector2 normal, float offset)
        {
            var result = new List<Vector2>(polygon.Count + 2);
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                var da = PlanDot(normal, a) - offset;
                var db = PlanDot(normal, b) - offset;
                if (da <= 1e-9f)
                {
                    if (db <= 1e-9f)
                        result.Add(b);
                    else
                        result.Add(RoofPlaneIntersection(a, b, da, db));
                }
                else if (db <= 1e-9f)
                {
                    result.Add(RoofPlaneIntersection(a, b, da, db));
                    result.Add(b);
                }
            }

            polygon.Clear();
            polygon.AddRange(result);
            return polygon.Count >= 3;
        }

        private static Vector2 RoofPlaneIntersection(Vector2 a, Vector2 b, float da, float db)
        {
            var denominator = da - db;
            if (Math.Abs(denominator) < 1e-12f)
                return b;
            return a + (b - a) * (da / denominator);
        }

        private static List<Vector2> RoofClipConvex(List<Vector2> subject, List<Vector2> clip)
        {
            var polygon = new List<Vector2>(subject);
            for (var i = 0; i < clip.Count && polygon.Count >= 3; i++)
            {
                var a = clip[i];
                var b = clip[(i + 1) % clip.Count];
                var edge = b - a;
                var result = new List<Vector2>(polygon.Count + 2);
                for (var j = 0; j < polygon.Count; j++)
                {
                    var p = polygon[j];
                    var q = polygon[(j + 1) % polygon.Count];
                    var dp = PlanCross(edge, p - a);
                    var dq = PlanCross(edge, q - a);
                    if (dp >= -1e-9f)
                    {
                        if (dq >= -1e-9f)
                            result.Add(q);
                        else
                            result.Add(RoofEdgeIntersection(p, q, dp, dq));
                    }
                    else if (dq >= -1e-9f)
                    {
                        result.Add(RoofEdgeIntersection(p, q, dp, dq));
                        result.Add(q);
                    }
                }

                polygon = result;
            }

            return polygon;
        }

        private static Vector2 RoofEdgeIntersection(Vector2 p, Vector2 q, float dp, float dq)
        {
            var denominator = dp - dq;
            if (Math.Abs(denominator) < 1e-12f)
                return q;
            return p + (q - p) * (dp / denominator);
        }

        private static List<Vector2> RoofCellSquare(float grid, int ix, int iz)
        {
            var x0 = ix * grid;
            var z0 = iz * grid;
            var x1 = x0 + grid;
            var z1 = z0 + grid;
            return new List<Vector2>
            {
                new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1)
            };
        }

        private static void CellLocal(
            int ix, int iz, Vector2 eave, Vector2 up, float grid, out int ls, out int lt)
        {
            var x0 = ix * grid;
            var z0 = iz * grid;
            var x1 = x0 + grid;
            var z1 = z0 + grid;
            var s0 = Mathf.Min(Mathf.Min(x0 * eave.x + z0 * eave.y, x1 * eave.x + z0 * eave.y),
                Mathf.Min(x0 * eave.x + z1 * eave.y, x1 * eave.x + z1 * eave.y));
            var t0 = Mathf.Min(Mathf.Min(x0 * up.x + z0 * up.y, x1 * up.x + z0 * up.y),
                Mathf.Min(x0 * up.x + z1 * up.y, x1 * up.x + z1 * up.y));
            ls = Mathf.RoundToInt(s0 / grid);
            lt = Mathf.RoundToInt(t0 / grid);
        }

        private static float RoofPolygonArea(List<Vector2> polygon)
        {
            if (polygon == null || polygon.Count < 3)
                return 0f;
            var sum = 0f;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                sum += a.x * b.y - b.x * a.y;
            }

            return Mathf.Abs(sum) * 0.5f;
        }

        /// <summary>
        ///     Canonical cut key: the clipped plan polygon at 1 cm, translated to its own min corner,
        ///     CCW, starting at its lexicographically smallest vertex. A flat piece also takes the
        ///     smallest of its four quarter turns. Pitch stays in the key, so slope is identity.
        ///     <paramref name="quarter" /> and <paramref name="offset" /> place the canonical shape
        ///     back on the real one; <paramref name="origin" /> is the real min corner in the cell.
        /// </summary>
        private static bool RoofCanonicalClip(
            List<Vector2> local, bool flat, out List<Vector2> clip, out int quarter,
            out Vector2 offset, out Vector2 origin)
        {
            quarter = 0;
            offset = Vector2.zero;
            origin = Vector2.zero;
            if (!RoofRoundedClip(local, out clip, out origin))
                return false;
            // shortcut: a mirror needs a negative scale the placement has none; for a symmetric
            // shape a quarter turn already covers it, so only the four turns are canonical here.
            // A pitched cut also keeps its orientation: a fall-line mirror needs the same scale.
            if (!flat)
                return true;
            var actual = clip;
            for (var turn = 1; turn < 4; turn++)
            {
                var candidate = RoofTurnedClip(actual, turn);
                if (!RoofClipBefore(candidate, clip))
                    continue;
                clip = candidate;
                quarter = turn;
            }

            // canonical = turn(real) - min, so real = -turn(canonical turn) + turn(min).
            if (quarter != 0)
                offset = -RoofClipMin(RoofTurnPoints(clip, -quarter));
            return true;
        }

        private static bool RoofRoundedClip(
            List<Vector2> local, out List<Vector2> clip, out Vector2 origin)
        {
            clip = new List<Vector2>(local.Count);
            foreach (var point in local)
            {
                var rounded = new Vector2(LayoutCm(point.x) / 100f, LayoutCm(point.y) / 100f);
                if (clip.Count == 0 || PlanDistance(clip[clip.Count - 1], rounded) > 1e-6f)
                    clip.Add(rounded);
            }

            if (clip.Count > 1 && PlanDistance(clip[0], clip[clip.Count - 1]) < 1e-6f)
                clip.RemoveAt(clip.Count - 1);
            RemoveRoofCollinear(clip);
            if (clip.Count < 3 || RoofPolygonArea(clip) < 1e-6f)
            {
                clip = null;
                origin = Vector2.zero;
                return false;
            }

            origin = RoofClipMin(clip);
            for (var i = 0; i < clip.Count; i++)
                clip[i] -= origin;
            return RoofNormalizeClip(clip);
        }

        private static List<Vector2> RoofTurnedClip(List<Vector2> clip, int quarter)
        {
            var turned = RoofTurnPoints(clip, quarter);
            RemoveRoofCollinear(turned);
            var min = RoofClipMin(turned);
            for (var i = 0; i < turned.Count; i++)
                turned[i] -= min;
            RoofNormalizeClip(turned);
            return turned;
        }

        private static bool RoofNormalizeClip(List<Vector2> clip)
        {
            if (clip.Count < 3 || RoofPolygonArea(clip) < 1e-6f)
                return false;
            if (RoofSignedArea(clip) < 0f)
                clip.Reverse();
            var start = 0;
            for (var i = 1; i < clip.Count; i++)
                if (clip[i].x < clip[start].x - 1e-9f ||
                    Math.Abs(clip[i].x - clip[start].x) < 1e-9f && clip[i].y < clip[start].y - 1e-9f)
                    start = i;
            if (start == 0)
                return true;
            var rotated = new List<Vector2>(clip.Count);
            for (var i = 0; i < clip.Count; i++)
                rotated.Add(clip[(start + i) % clip.Count]);
            clip.Clear();
            clip.AddRange(rotated);
            return true;
        }

        private static List<Vector2> RoofTurnPoints(List<Vector2> points, int quarter)
        {
            var steps = ((quarter % 4) + 4) % 4;
            var result = new List<Vector2>(points.Count);
            foreach (var point in points)
            {
                var x = point.x;
                var z = point.y;
                for (var step = 0; step < steps; step++)
                {
                    var next = x;
                    x = z;
                    z = -next;
                }

                result.Add(new Vector2(x, z));
            }

            return result;
        }

        private static Vector2 RoofClipMin(List<Vector2> clip)
        {
            var min = clip[0];
            foreach (var point in clip)
            {
                min.x = Mathf.Min(min.x, point.x);
                min.y = Mathf.Min(min.y, point.y);
            }

            return min;
        }

        private static Vector2 RoofClipMax(List<Vector2> clip)
        {
            var max = clip[0];
            foreach (var point in clip)
            {
                max.x = Mathf.Max(max.x, point.x);
                max.y = Mathf.Max(max.y, point.y);
            }

            return max;
        }

        private static bool RoofClipBefore(List<Vector2> first, List<Vector2> second)
        {
            for (var i = 0; i < first.Count && i < second.Count; i++)
            {
                if (first[i].x < second[i].x - 1e-9f)
                    return true;
                if (first[i].x > second[i].x + 1e-9f)
                    return false;
                if (first[i].y < second[i].y - 1e-9f)
                    return true;
                if (first[i].y > second[i].y + 1e-9f)
                    return false;
            }

            return first.Count < second.Count;
        }

        private static void RemoveRoofCollinear(List<Vector2> clip)
        {
            var changed = true;
            while (changed && clip.Count > 3)
            {
                changed = false;
                for (var i = 0; i < clip.Count; i++)
                {
                    var a = clip[(i + clip.Count - 1) % clip.Count];
                    var b = clip[i];
                    var c = clip[(i + 1) % clip.Count];
                    if (Math.Abs(PlanCross(b - a, c - b)) > 1e-9f ||
                        PlanDot(b - a, c - b) < 0f)
                        continue;
                    clip.RemoveAt(i);
                    changed = true;
                    break;
                }
            }
        }

        private static string RoofClipKey(LayoutRoof roof, List<Vector2> clip)
        {
            var builder = new System.Text.StringBuilder("roof_cut_p");
            builder.Append(RoofPitchKey(roof));
            foreach (var point in clip)
            {
                builder.Append("_x").Append(LayoutCm(point.x));
                builder.Append("_z").Append(LayoutCm(point.y));
            }

            return builder.ToString();
        }
    }
}
#endif
