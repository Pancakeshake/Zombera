using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Builds XZ outlines for city blocks with optional corner fillets that trim the block rect
    ///     to match rounded arterial road corners.
    /// </summary>
    public static class CityNamedAreaOutlineBuilder
    {
        public const int ArcSegments = 8;
        public const float MeshArcSegmentLengthMeters = 1.25f;
        public const int MeshArcSegmentMin = 12;
        public const int MeshArcSegmentMax = 48;

        public static int ResolveArcSegmentCount(
            float arcLengthMeters,
            float segmentLengthMeters = MeshArcSegmentLengthMeters)
        {
            return Mathf.Clamp(
                Mathf.CeilToInt(arcLengthMeters / Mathf.Max(0.5f, segmentLengthMeters)),
                MeshArcSegmentMin,
                MeshArcSegmentMax);
        }

        public static List<Vector2> BuildOutline(
            Rect rect,
            CityBlockCornerMask corners,
            float arterialCornerRadius,
            float inset)
        {
            if (corners == CityBlockCornerMask.None || arterialCornerRadius < 0.5f)
                return RectOutline(rect);

            var filletRadius = ResolveFilletRadius(rect, arterialCornerRadius, inset);
            return BuildRoundedRectOutline(rect, corners, filletRadius, ArcSegments);
        }

        /// <summary>
        ///     Higher-density outline for procedural sidewalk/footpath meshes along filleted corners.
        /// </summary>
        public static List<Vector2> BuildMeshOutline(
            Rect rect,
            CityBlockCornerMask corners,
            float arterialCornerRadius,
            float inset)
        {
            if (corners == CityBlockCornerMask.None || arterialCornerRadius < 0.5f)
                return RectOutline(rect);

            var filletRadius = ResolveFilletRadius(rect, arterialCornerRadius, inset);
            var arcSegments = ResolveArcSegmentCount(Mathf.PI * 0.5f * filletRadius);
            return BuildRoundedRectOutline(rect, corners, filletRadius, arcSegments);
        }

        /// <summary>
        ///     Builds an outline whose corner fillets sit on the ROAD's corner arcs rather than on the
        ///     largest fillet the block rect could hold.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         <see cref="BuildOutline"/> derives each fillet from one radius clamped to half the rect's
        ///         smaller span, so a block narrower than <c>2 * fillet</c> gets a smaller fillet AND, because
        ///         the arc centre is the rect corner pulled in by that radius, an arc centre that has slid
        ///         away from the road's. Both faults leave the corner not following the road.
        ///     </para>
        ///     <para>
        ///         Passing explicit centres breaks that coupling: the radius becomes the full
        ///         <c>arterialCornerRadius - inset</c>, and each centre is taken from the rect corner the
        ///         fillet belongs to. The tangent points — <c>centre ± radius</c> — then land on the rect's own
        ///         edge lines, so the block's straight edges stay exactly where the street grid put them and
        ///         only the corner arc changes.
        ///     </para>
        /// </remarks>
        public static List<Vector2> BuildRingCornerOutline(
            Rect rect,
            CityBlockCornerMask corners,
            float arterialCornerRadius,
            float inset,
            int arcSegments)
        {
            if (corners == CityBlockCornerMask.None || arterialCornerRadius < 0.5f)
                return RectOutline(rect);

            var fillet = Mathf.Max(0.25f, arterialCornerRadius - inset);
            var centres = new[]
            {
                new Vector2(rect.xMin + fillet, rect.yMax - fillet),
                new Vector2(rect.xMax - fillet, rect.yMax - fillet),
                new Vector2(rect.xMax - fillet, rect.yMin + fillet),
                new Vector2(rect.xMin + fillet, rect.yMin + fillet)
            };

            return BuildRoundedRectOutline(rect, corners, fillet, Mathf.Max(2, arcSegments), centres);
        }

        /// <summary>
        ///     Grows a rect on the sides OPPOSITE the corners that are rounded, so that a fillet of
        ///     <paramref name="requiredFilletRadius" /> is no longer clamped, without moving those corners.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         <see cref="ResolveFilletRadius" /> clamps to half the rect's smaller span, and the arc
        ///         centre is the rect corner pulled in by that radius. So a rect that is too narrow gets a
        ///         smaller fillet AND an arc centre that has slid away from the road's — both faults at once,
        ///         which is what leaves a ring corner not following its road.
        ///     </para>
        ///     <para>
        ///         Growing the FAR sides raises the clamp and leaves the corner where it was, so the arc
        ///         centre stays on the road's and the tangent points stay on the rect's own edge lines.
        ///         Growing the corner's own sides is the trap: it moves the corner, and with it the arc
        ///         centre, by exactly the amount that was wrong to begin with.
        ///     </para>
        /// </remarks>
        public static Rect ExpandRectForRoundedCorners(
            Rect rect,
            CityBlockCornerMask roundedCorners,
            float requiredFilletRadius)
        {
            if (roundedCorners == CityBlockCornerMask.None || requiredFilletRadius <= 0f)
                return rect;

            var xMin = (roundedCorners & (CityBlockCornerMask.BottomRight | CityBlockCornerMask.TopRight)) != 0
                ? rect.xMax - requiredFilletRadius
                : rect.xMin;
            var xMax = (roundedCorners & (CityBlockCornerMask.BottomLeft | CityBlockCornerMask.TopLeft)) != 0
                ? rect.xMin + requiredFilletRadius
                : rect.xMax;
            var zMin = (roundedCorners & (CityBlockCornerMask.TopLeft | CityBlockCornerMask.TopRight)) != 0
                ? rect.yMax - requiredFilletRadius
                : rect.yMin;
            var zMax = (roundedCorners & (CityBlockCornerMask.BottomLeft | CityBlockCornerMask.BottomRight)) != 0
                ? rect.yMin + requiredFilletRadius
                : rect.yMax;

            return Rect.MinMaxRect(
                Mathf.Min(xMin, rect.xMin),
                Mathf.Min(zMin, rect.yMin),
                Mathf.Max(xMax, rect.xMax),
                Mathf.Max(zMax, rect.yMax));
        }

        public static float ResolveFilletRadius(Rect rect, float arterialCornerRadius, float inset)
        {
            var target = Mathf.Max(0.25f, arterialCornerRadius - inset);
            return Mathf.Min(target, rect.width * 0.5f - 0.05f, rect.height * 0.5f - 0.05f);
        }


        /// </summary>
        public static List<Vector2> OffsetOutlineUniform(IReadOnlyList<Vector2> outline, float signedMeters)
        {
            var count = outline?.Count ?? 0;
            var result = new List<Vector2>(count);
            if (count < 3 || Mathf.Abs(signedMeters) < 0.0001f)
            {
                if (outline != null)
                    result.AddRange(outline);
                return result;
            }

            var centroid = CityPolygonMath.ComputePolygonCentroid(outline);
            var outwardOffsets = new Vector2[count];
            for (var e = 0; e < count; e++)
            {
                var a = outline[e];
                var b = outline[(e + 1) % count];
                outwardOffsets[e] = ResolveOutwardNormal(a, b, centroid) * signedMeters;
            }

            const float miterLimit = 2.5f;
            var expandMeters = signedMeters;

            for (var i = 0; i < count; i++)
            {
                var prevEdge = (i - 1 + count) % count;
                var point = outline[i];
                var prevTangent = (point - outline[prevEdge]).normalized;
                var currTangent = (outline[(i + 1) % count] - point).normalized;
                var offsetPrev = point + outwardOffsets[prevEdge];
                var offsetCurr = point + outwardOffsets[i];

                if (TryMiterPoint(offsetPrev, prevTangent, offsetCurr, currTangent, point, expandMeters, miterLimit,
                        out var miter))
                    result.Add(miter);
                else
                    result.Add(offsetPrev);
            }

            for (var i = result.Count - 1; i > 0; i--)
            {
                if ((result[i] - result[i - 1]).sqrMagnitude < 0.0001f)
                    result.RemoveAt(i);
            }

            return result;
        }

        public static List<Vector2> InsetOutlineUniform(IReadOnlyList<Vector2> outline, float insetMeters) =>
            OffsetOutlineUniform(outline, -Mathf.Abs(insetMeters));


        private static Vector3 ToLocal(Vector2 worldXZ, Vector3 parentWorldPosition, float localYOffset)
        {
            return new Vector3(
                worldXZ.x - parentWorldPosition.x,
                localYOffset,
                worldXZ.y - parentWorldPosition.z);
        }

        private static List<Vector2> BuildRoundedRectOutline(
            Rect rect,
            CityBlockCornerMask corners,
            float filletRadius,
            int arcSegments,
            Vector2[] cornerCentres = null)
        {
            var x0 = rect.xMin;
            var x1 = rect.xMax;
            var z0 = rect.yMin;
            var z1 = rect.yMax;
            var points = new List<Vector2>(32);

            // Centres default to the corner-fillet convention; an explicit set is supplied when the corners
            // must follow the ROAD's arcs instead (see TryBuildRoadAlignedBandRings).
            var tl = cornerCentres != null ? cornerCentres[0] : new Vector2(x0 + filletRadius, z1 - filletRadius);
            var tr = cornerCentres != null ? cornerCentres[1] : new Vector2(x1 - filletRadius, z1 - filletRadius);
            var br = cornerCentres != null ? cornerCentres[2] : new Vector2(x1 - filletRadius, z0 + filletRadius);
            var bl = cornerCentres != null ? cornerCentres[3] : new Vector2(x0 + filletRadius, z0 + filletRadius);

            // Tangent points are one radius perpendicular from the centre, which is what keeps the arc on the
            // same edges the straight runs use.
            if (Has(corners, CityBlockCornerMask.TopLeft))
                AddPoint(points, new Vector2(x0, tl.y));
            else
                AddPoint(points, new Vector2(x0, z1));

            if (Has(corners, CityBlockCornerMask.TopLeft))
                AppendArc(points, tl.x, tl.y, filletRadius, Mathf.PI, Mathf.PI * 0.5f, arcSegments);

            if (Has(corners, CityBlockCornerMask.TopRight))
                AddPoint(points, new Vector2(tr.x, z1));
            else
                AddPoint(points, new Vector2(x1, z1));

            if (Has(corners, CityBlockCornerMask.TopRight))
                AppendArc(points, tr.x, tr.y, filletRadius, Mathf.PI * 0.5f, 0f, arcSegments);

            if (Has(corners, CityBlockCornerMask.BottomRight))
                AddPoint(points, new Vector2(x1, br.y));
            else
                AddPoint(points, new Vector2(x1, z0));

            if (Has(corners, CityBlockCornerMask.BottomRight))
                AppendArc(points, br.x, br.y, filletRadius, 0f, -Mathf.PI * 0.5f, arcSegments);

            if (Has(corners, CityBlockCornerMask.BottomLeft))
                AddPoint(points, new Vector2(bl.x, z0));
            else
                AddPoint(points, new Vector2(x0, z0));

            if (Has(corners, CityBlockCornerMask.BottomLeft))
                AppendArc(points, bl.x, bl.y, filletRadius, -Mathf.PI * 0.5f, -Mathf.PI, arcSegments);

            return points;
        }

        private static Vector2 ResolveOutwardNormal(Vector2 edgeStart, Vector2 edgeEnd, Vector2 centroid)
        {
            var tangent = (edgeEnd - edgeStart).normalized;
            if (tangent.sqrMagnitude < 0.0001f)
                return Vector2.up;

            var left = new Vector2(-tangent.y, tangent.x);
            var right = new Vector2(tangent.y, -tangent.x);
            var mid = (edgeStart + edgeEnd) * 0.5f;
            var toCentroid = centroid - mid;
            if (toCentroid.sqrMagnitude < 0.0001f)
                return -left;

            var inward = Vector2.Dot(left, toCentroid) >= Vector2.Dot(right, toCentroid) ? left : right;
            return -inward;
        }

        private static bool TryMiterPoint(
            Vector2 offsetPrev,
            Vector2 prevTangent,
            Vector2 offsetCurr,
            Vector2 currTangent,
            Vector2 corner,
            float expandMeters,
            float miterLimit,
            out Vector2 miterPoint)
        {
            miterPoint = corner;
            if (prevTangent.sqrMagnitude < 0.0001f || currTangent.sqrMagnitude < 0.0001f)
                return false;

            if (Vector2.Dot(prevTangent, currTangent) > 0.999f)
            {
                miterPoint = (offsetPrev + offsetCurr) * 0.5f;
                return true;
            }

            if (!CityPolygonMath.LineIntersection2D(offsetPrev, prevTangent, offsetCurr, currTangent, out miterPoint))
                return false;

            var miterLen = (miterPoint - corner).magnitude;
            var maxMiter = Mathf.Abs(expandMeters) * miterLimit;
            if (miterLen > maxMiter)
            {
                miterPoint = offsetPrev;
                return true;
            }

            return true;
        }

        private static List<Vector2> RectOutline(Rect rect)
        {
            return new List<Vector2>(4)
            {
                new(rect.xMin, rect.yMax),
                new(rect.xMax, rect.yMax),
                new(rect.xMax, rect.yMin),
                new(rect.xMin, rect.yMin)
            };
        }

        private static bool Has(CityBlockCornerMask mask, CityBlockCornerMask flag)
        {
            return (mask & flag) != 0;
        }

        private static void AddPoint(List<Vector2> points, Vector2 point)
        {
            if (points.Count == 0 || (points[points.Count - 1] - point).sqrMagnitude > 0.0001f)
                points.Add(point);
        }

        private static void AppendArc(
            List<Vector2> points,
            float centerX,
            float centerZ,
            float radius,
            float startAngle,
            float endAngle,
            int arcSegments)
        {
            radius = Mathf.Max(0.25f, radius);
            arcSegments = Mathf.Max(2, arcSegments);
            for (var i = 1; i <= arcSegments; i++)
            {
                var t = i / (float)arcSegments;
                var angle = Mathf.Lerp(startAngle, endAngle, t);
                AddPoint(points, new Vector2(
                    centerX + Mathf.Cos(angle) * radius,
                    centerZ + Mathf.Sin(angle) * radius));
            }
        }

        private static void AppendArc(
            List<Vector2> points,
            float centerX,
            float centerZ,
            float radius,
            float startAngle,
            float endAngle)
        {
            AppendArc(points, centerX, centerZ, radius, startAngle, endAngle, ArcSegments);
        }
    }
}
