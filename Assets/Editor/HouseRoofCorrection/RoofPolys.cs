#if UNITY_EDITOR
// Convex plan polygons: hull, clip, area, containment and distance, ported from kit_place.py.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private static List<double[]> PlanHull(RoofPart part)
        {
            var (_, hi) = BoxLoHi(part.Box);
            var points = FacePoints(part, hi[1]);
            var plan = new List<double[]>(points.Count);
            foreach (var point in points) plan.Add(new[] { point[0], point[2] });
            return Hull(plan);
        }

        private static List<double[]> PlanPoly(RoofPart part)
        {
            var corners = Obb(part).Corners;
            var plan = new List<double[]>(corners.Length);
            foreach (var corner in corners) plan.Add(new[] { corner[0], corner[2] });
            return Hull(plan);
        }

        private static List<double[]> Hull(List<double[]> points)
        {
            var unique = new List<(double X, double Z)>();
            var seen = new HashSet<(double, double)>();
            foreach (var point in points)
            {
                var key = (Math.Round(point[0], 9, MidpointRounding.ToEven),
                           Math.Round(point[1], 9, MidpointRounding.ToEven));
                if (seen.Add(key)) unique.Add(key);
            }
            unique.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Z.CompareTo(b.Z));
            var result = new List<double[]>();
            if (unique.Count <= 2)
            {
                foreach (var point in unique) result.Add(new[] { point.X, point.Z });
                return result;
            }
            var lower = new List<(double X, double Z)>();
            foreach (var point in unique)
            {
                while (lower.Count >= 2 && Cross(lower[lower.Count - 2], lower[lower.Count - 1], point) <= 0)
                    lower.RemoveAt(lower.Count - 1);
                lower.Add(point);
            }
            var upper = new List<(double X, double Z)>();
            for (var i = unique.Count - 1; i >= 0; i--)
            {
                var point = unique[i];
                while (upper.Count >= 2 && Cross(upper[upper.Count - 2], upper[upper.Count - 1], point) <= 0)
                    upper.RemoveAt(upper.Count - 1);
                upper.Add(point);
            }
            for (var i = 0; i < lower.Count - 1; i++) result.Add(new[] { lower[i].X, lower[i].Z });
            for (var i = 0; i < upper.Count - 1; i++) result.Add(new[] { upper[i].X, upper[i].Z });
            return result;
        }

        private static double Cross((double X, double Z) o, (double X, double Z) a, (double X, double Z) b)
        {
            return (a.X - o.X) * (b.Z - o.Z) - (a.Z - o.Z) * (b.X - o.X);
        }

        private static List<double[]> Clip(List<double[]> subject, List<double[]> clipPoly)
        {
            var output = new List<double[]>(subject);
            for (var i = 0; i < clipPoly.Count; i++)
            {
                var a = clipPoly[i];
                var b = clipPoly[(i + 1) % clipPoly.Count];
                var current = output;
                output = new List<double[]>();
                if (current.Count == 0) break;
                var previous = current[current.Count - 1];
                foreach (var point in current)
                {
                    if (Inside(point, a, b))
                    {
                        if (!Inside(previous, a, b)) output.Add(Crossing(previous, point, a, b));
                        output.Add(point);
                    }
                    else if (Inside(previous, a, b))
                    {
                        output.Add(Crossing(previous, point, a, b));
                    }
                    previous = point;
                }
            }
            return output;
        }

        private static bool Inside(double[] point, double[] a, double[] b)
        {
            return (b[0] - a[0]) * (point[1] - a[1]) - (b[1] - a[1]) * (point[0] - a[0]) >= -1e-12;
        }

        private static double[] Crossing(double[] p, double[] q, double[] a, double[] b)
        {
            double x1 = p[0], y1 = p[1], x2 = q[0], y2 = q[1];
            double x3 = a[0], y3 = a[1], x4 = b[0], y4 = b[1];
            var den = (x1 - x2) * (y3 - y4) - (y1 - y2) * (x3 - x4);
            if (Math.Abs(den) < 1e-15) return p;
            var t = ((x1 - x3) * (y3 - y4) - (y1 - y3) * (x3 - x4)) / den;
            return new[] { x1 + t * (x2 - x1), y1 + t * (y2 - y1) };
        }

        private static double PolyArea(List<double[]> poly)
        {
            var sum = 0.0;
            for (var i = 0; i < poly.Count; i++)
            {
                var next = poly[(i + 1) % poly.Count];
                sum += poly[i][0] * next[1] - next[0] * poly[i][1];
            }
            return Math.Abs(sum) * 0.5;
        }

        private static double PointPolyDistance(double[] point, List<double[]> poly)
        {
            double px = point[0], pz = point[1];
            var best = double.PositiveInfinity;
            for (var i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Count];
                double dx = b[0] - a[0], dz = b[1] - a[1];
                var length2 = dx * dx + dz * dz;
                var t = length2 <= 1e-18 ? 0.0 : Math.Max(0.0, Math.Min(1.0,
                    ((px - a[0]) * dx + (pz - a[1]) * dz) / length2));
                var ex = px - (a[0] + t * dx);
                var ez = pz - (a[1] + t * dz);
                best = Math.Min(best, Math.Sqrt(ex * ex + ez * ez));
            }
            return best;
        }

        private static bool PointInPoly(List<double[]> poly, double[] point)
        {
            double px = point[0], pz = point[1];
            var inside = false;
            for (var i = 0; i < poly.Count; i++)
            {
                var a = poly[i];
                var b = poly[(i + 1) % poly.Count];
                if ((a[1] > pz) != (b[1] > pz))
                    if (px < (b[0] - a[0]) * (pz - a[1]) / (b[1] - a[1]) + a[0])
                        inside = !inside;
            }
            return inside;
        }

        private static bool HullsMeet(List<double[]> first, List<double[]> second, double tol = ROOF_JOIN_TOL)
        {
            if (first.Count < 3 || second.Count < 3) return false;
            if (Max(first, 0) < Min(second, 0) - tol
                || Max(second, 0) < Min(first, 0) - tol
                || Max(first, 1) < Min(second, 1) - tol
                || Max(second, 1) < Min(first, 1) - tol)
                return false;
            if (Clip(first, second).Count >= 3 && PolyArea(Clip(first, second)) > 1e-9) return true;
            return MeetsByPoints(first, second, tol) || MeetsByPoints(second, first, tol);
        }

        private static bool MeetsByPoints(List<double[]> points, List<double[]> poly, double tol)
        {
            foreach (var point in points)
                if (PointInPoly(poly, point) || PointPolyDistance(point, poly) <= tol) return true;
            return false;
        }

        private static double Min(List<double[]> points, int axis)
        {
            var value = double.PositiveInfinity;
            foreach (var point in points) value = Math.Min(value, point[axis]);
            return value;
        }

        private static double Max(List<double[]> points, int axis)
        {
            var value = double.NegativeInfinity;
            foreach (var point in points) value = Math.Max(value, point[axis]);
            return value;
        }

        private static (double Lo, double Hi) AxisSpan(List<double[]> points, double[] axis)
        {
            var lo = double.PositiveInfinity;
            var hi = double.NegativeInfinity;
            foreach (var point in points)
            {
                var value = point[0] * axis[0] + point[1] * axis[1];
                lo = Math.Min(lo, value);
                hi = Math.Max(hi, value);
            }
            return (lo, hi);
        }

        private static double[] PlanCentre(List<RoofPart> surfaces)
        {
            var points = new List<double[]>();
            foreach (var part in surfaces) points.AddRange(PlanHull(part));
            if (points.Count == 0) return null;
            var x = 0.0;
            var z = 0.0;
            foreach (var point in points)
            {
                x += point[0];
                z += point[1];
            }
            return new[] { x / points.Count, z / points.Count };
        }
    }
}
#endif
