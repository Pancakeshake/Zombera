using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     R101: a building is a rectangle inside its lot, also when the lot is a triangle, a
    ///     trapezoid or a skewed piece. A rectangle lot keeps the old shrink byte for byte.
    /// </summary>
    public static partial class CityGroundModel
    {
        private const float MinBuildingSideMeters = 6f;
        private const int FitRowSteps = 12;
        private const int FitDepthSteps = 12;
        private const int FitWidthSteps = 16;
        private const int FitWidthIterations = 10;

        private struct Fit
        {
            public readonly float CentreU;
            public readonly float CentreV;
            public readonly float HalfWidth;
            public readonly float HalfDepth;
            public readonly float Area;

            public Fit(float centreU, float centreV, float halfWidth, float halfDepth, float area)
            {
                CentreU = centreU;
                CentreV = centreV;
                HalfWidth = halfWidth;
                HalfDepth = halfDepth;
                Area = area;
            }
        }

        // R32 (P15): a house keeps a house-sized depth a fixed setback off its street edge, whatever the lot depth
        private const float HouseSetbackMeters = 5f;
        private const float HouseDepthMeters = 12f;
        // a retried house keeps its house-sized depth but drops the front anchor
        private static bool IsHouseFront(CityGroundLot lot) => !lot.Centred && IsHouseLot(lot);
        private static bool IsHouseLot(CityGroundLot lot) => lot.Street != null && lot.Street.Length == 2
            && (lot.DistrictType == CityDistrictType.Residential || lot.DistrictType == CityDistrictType.Mixed);
        private static bool UsesFittedRectangle(CityGroundLot lot) => !IsRectangleOutline(lot.Outline) || IsHouseLot(lot);
        private static float FrontInset(bool house, float inset) => house ? HouseSetbackMeters : inset;
        private static int RowSteps(bool house) => house ? 0 : FitRowSteps;
        private static float DepthCap(bool house) => house ? HouseDepthMeters : float.MaxValue;
        // a capped house shrinks back from its front line, not about its centre
        private static float ScaledCentreV(Fit fit, float scale, bool house) => house ? fit.CentreV - fit.HalfDepth * (1f - scale) : fit.CentreV;
        // the chooser slides a house about its own front-anchored spot, not the lot centre
        private static Vector2 FootprintAnchor(CityGroundLot lot, Rect lotBounds, Rect baseBounds) => IsHouseLot(lot) ? baseBounds.center : lotBounds.center;

        private static bool IsRectangleOutline(float[][] outline)
        {
            if (outline == null || outline.Length != 4)
                return false;
            for (var i = 0; i < 4; i++)
            {
                var prev = new Vector2(outline[(i + 3) % 4][0] - outline[i][0],
                    outline[(i + 3) % 4][1] - outline[i][1]);
                var next = new Vector2(outline[(i + 1) % 4][0] - outline[i][0],
                    outline[(i + 1) % 4][1] - outline[i][1]);
                if (prev.sqrMagnitude <= 1e-12f || next.sqrMagnitude <= 1e-12f)
                    return false;
                // One degree of slack: float lot data can be a hair off square.
                if (Mathf.Abs(Vector2.Angle(prev, next) - 90f) > 1f)
                    return false;
            }

            return true;
        }

        // A rectangle turned with its block: the axis-aligned chooser would square its building to the world.
        private static bool IsTurned(float[][] outline)
        {
            var dx = Mathf.Abs(outline[1][0] - outline[0][0]);
            var dz = Mathf.Abs(outline[1][1] - outline[0][1]);
            return Mathf.Min(dx, dz) > 0.035f * Mathf.Max(dx, dz);
        }

        private static List<Vector2> FittedRectangle(CityGroundLot lot)
        {
            var result = new List<Vector2>(4);
            var outline = Points(lot.Outline);
            var inset = InsetOf(outline);
            var house = IsHouseFront(lot);
            if (!Frame(outline, lot.Street, out var origin, out var axisU, out var axisV))
                return result;
            var uMin = float.MaxValue;
            var uMax = float.MinValue;
            var vMin = float.MaxValue;
            var vMax = float.MinValue;
            foreach (var point in outline)
            {
                var u = Vector2.Dot(point - origin, axisU);
                var v = Vector2.Dot(point - origin, axisV);
                uMin = Mathf.Min(uMin, u);
                uMax = Mathf.Max(uMax, u);
                vMin = Mathf.Min(vMin, v);
                vMax = Mathf.Max(vMax, v);
            }

            // The near side is set back from the street edge by at least one inset; every corner
            // keeps that inset from every lot edge. Sliding the near side inland lets a lot that
            // opens up away from the street still hold a full-size rectangle.
            var vStart = vMin + FrontInset(house, inset);
            var vEnd = vMax - inset;
            var u0 = uMin + inset;
            var u1 = uMax - inset;
            if (vEnd - vStart < MinBuildingSideMeters || u1 - u0 < MinBuildingSideMeters)
                return result;
            var best = default(Fit);
            for (var iv = 0; iv <= RowSteps(house); iv++)
            {
                var vNear = vStart + (vEnd - vStart - MinBuildingSideMeters) * iv / FitRowSteps;
                var maxDepth = Mathf.Min(vEnd - vNear, DepthCap(IsHouseLot(lot)));
                for (var ih = 0; ih <= FitDepthSteps; ih++)
                {
                    var depth = MinBuildingSideMeters +
                                (maxDepth - MinBuildingSideMeters) * ih / FitDepthSteps;
                    var halfDepth = depth * 0.5f;
                    var centreV = vNear + halfDepth;
                    for (var iu = 0; iu <= FitWidthSteps; iu++)
                    {
                        var centreU = u0 + (u1 - u0) * iu / FitWidthSteps;
                        var limit = Mathf.Min(centreU - u0, u1 - centreU);
                        if (limit < MinBuildingSideMeters * 0.5f)
                            continue;
                        var halfWidth = WidestFit(outline, origin, axisU, axisV, centreU, centreV,
                            halfDepth, limit, inset);
                        var area = halfWidth * halfDepth;
                        if (halfWidth >= MinBuildingSideMeters * 0.5f && area > best.Area)
                            best = new Fit(centreU, centreV, halfWidth, halfDepth, area);
                    }
                }
            }

            if (best.Area <= 0f)
                return result;
            var cap = AreaCap(outline, inset);
            var fullArea = 4f * best.HalfWidth * best.HalfDepth;
            if (fullArea > cap)
            {
                var capScale = Mathf.Sqrt(cap / fullArea);
                var minScale = MinBuildingSideMeters /
                               (2f * Mathf.Min(best.HalfWidth, best.HalfDepth));
                var scale = WidestScale(outline, origin, axisU, axisV, best.CentreU,
                    best.CentreV, best.HalfDepth, best.HalfWidth, capScale, inset);
                if (scale < minScale)
                    return result;
                best = new Fit(best.CentreU, ScaledCentreV(best, scale, house), best.HalfWidth * scale,
                    best.HalfDepth * scale, cap);
            }

            result.Add(origin + axisU * (best.CentreU - best.HalfWidth) +
                       axisV * (best.CentreV - best.HalfDepth));
            result.Add(origin + axisU * (best.CentreU + best.HalfWidth) +
                       axisV * (best.CentreV - best.HalfDepth));
            result.Add(origin + axisU * (best.CentreU + best.HalfWidth) +
                       axisV * (best.CentreV + best.HalfDepth));
            result.Add(origin + axisU * (best.CentreU - best.HalfWidth) +
                       axisV * (best.CentreV + best.HalfDepth));
            return result;
        }

        private static float WidestFit(List<Vector2> outline, Vector2 origin, Vector2 axisU,
            Vector2 axisV, float centreU, float centreV, float halfDepth, float limit, float inset)
        {
            if (FitsBox(outline, origin, axisU, axisV, centreU, centreV, halfDepth, limit, inset))
                return limit;
            var low = 0f;
            var high = limit;
            for (var i = 0; i < FitWidthIterations; i++)
            {
                var mid = (low + high) * 0.5f;
                if (FitsBox(outline, origin, axisU, axisV, centreU, centreV, halfDepth, mid, inset))
                    low = mid;
                else
                    high = mid;
            }

            return low;
        }

        private static float WidestScale(List<Vector2> outline, Vector2 origin, Vector2 axisU,
            Vector2 axisV, float centreU, float centreV, float halfDepth, float halfWidth,
            float limit, float inset)
        {
            if (FitsBox(outline, origin, axisU, axisV, centreU, centreV,
                    halfDepth * limit, halfWidth * limit, inset))
                return limit;
            var low = 0f;
            var high = limit;
            for (var i = 0; i < FitWidthIterations; i++)
            {
                var mid = (low + high) * 0.5f;
                if (FitsBox(outline, origin, axisU, axisV, centreU, centreV,
                        halfDepth * mid, halfWidth * mid, inset))
                    low = mid;
                else
                    high = mid;
            }

            return low;
        }

        private static bool FitsBox(List<Vector2> outline, Vector2 origin, Vector2 axisU,
            Vector2 axisV, float centreU, float centreV, float halfDepth, float halfWidth,
            float inset)
        {
            for (var i = 0; i < 4; i++)
            {
                var du = (i == 0 || i == 3 ? -1f : 1f) * halfWidth;
                var dv = (i < 2 ? -1f : 1f) * halfDepth;
                var point = origin + axisU * (centreU + du) + axisV * (centreV + dv);
                if (!InsideWithMargin(outline, point, inset))
                    return false;
            }

            return true;
        }

        private static bool InsideWithMargin(List<Vector2> outline, Vector2 point, float margin)
        {
            if (!Inside(point, outline))
                return false;
            var j = outline.Count - 1;
            for (var i = 0; i < outline.Count; i++)
            {
                if (DistanceToSegment(point, outline[i], outline[j]) < margin)
                    return false;
                j = i;
            }

            return true;
        }

        private static bool Frame(List<Vector2> outline, float[][] street, out Vector2 origin,
            out Vector2 axisU, out Vector2 axisV)
        {
            origin = outline[0];
            axisU = Vector2.zero;
            axisV = Vector2.zero;
            var a = outline[0];
            var b = outline[1];
            if (street != null && street.Length >= 2)
            {
                a = new Vector2(street[0][0], street[0][1]);
                b = new Vector2(street[1][0], street[1][1]);
            }
            else
            {
                var longest = -1f;
                for (var i = 0; i < outline.Count; i++)
                {
                    var p = outline[i];
                    var q = outline[(i + 1) % outline.Count];
                    var length = (q - p).sqrMagnitude;
                    if (length > longest)
                    {
                        longest = length;
                        a = p;
                        b = q;
                    }
                }
            }

            var delta = b - a;
            if (delta.sqrMagnitude <= 1e-9f)
                return false;
            origin = a;
            axisU = delta.normalized;
            axisV = new Vector2(-axisU.y, axisU.x);
            var centre = Vector2.zero;
            foreach (var point in outline)
                centre += point;
            centre /= outline.Count;
            if (Vector2.Dot(centre - (a + b) * 0.5f, axisV) < 0f)
                axisV = -axisV;
            return true;
        }

        private static List<Vector2> Points(float[][] outline)
        {
            var points = new List<Vector2>(outline.Length);
            foreach (var point in outline)
                points.Add(new Vector2(point[0], point[1]));
            return points;
        }

        private static float InsetOf(List<Vector2> outline)
        {
            var min = outline[0];
            var max = outline[0];
            for (var i = 1; i < outline.Count; i++)
            {
                min = Vector2.Min(min, outline[i]);
                max = Vector2.Max(max, outline[i]);
            }

            return Mathf.Min(3f, Mathf.Min(max.x - min.x, max.y - min.y) * 0.12f);
        }

        private static float AreaCap(List<Vector2> outline, float inset)
        {
            var area = 0f;
            var j = outline.Count - 1;
            for (var i = 0; i < outline.Count; i++)
            {
                area += outline[j].x * outline[i].y - outline[i].x * outline[j].y;
                j = i;
            }

            area = Mathf.Abs(area) * 0.5f;
            var side = Mathf.Sqrt(Mathf.Max(1f, area));
            var factor = Mathf.Max(0.4f, 1f - 2f * inset / Mathf.Max(1f, side));
            return area * factor * factor;
        }
    }
}
