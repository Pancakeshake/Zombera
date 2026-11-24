#if UNITY_EDITOR
// Gable setback and narrowing, ported from kit_place.py lines 862-957 and 1061-1086.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private sealed class GablePlan
        {
            public List<double[]> Hull;
            public List<(Func<double, double, double> Plane, List<double[]> Poly)> Tops;
        }

        private static int SetbackGables(Dictionary<string, List<RoofPart>> groups)
        {
            var plan = BuildGablePlan(groups);
            var moved = 0;
            foreach (var group in groups.Values)
                foreach (var part in group)
                    if ((part.Family ?? "") == "gable_infill" && SetbackGable(part, plan, groups))
                        moved++;
            return moved;
        }

        private static Dictionary<string, GablePlan> BuildGablePlan(
            Dictionary<string, List<RoofPart>> groups)
        {
            var plan = new Dictionary<string, GablePlan>();
            foreach (var pair in groups)
            {
                List<(Func<double, double, double> Plane, List<double[]> Poly)> tops;
                var points = BuildGableTops(pair.Value, out tops);
                var hull = Hull(points);
                if (hull.Count < 3) continue;
                plan[pair.Key] = new GablePlan { Hull = hull, Tops = tops };
            }
            return plan;
        }

        private static List<double[]> BuildGableTops(
            List<RoofPart> group,
            out List<(Func<double, double, double> Plane, List<double[]> Poly)> tops)
        {
            tops = new List<(Func<double, double, double> Plane, List<double[]> Poly)>();
            var points = new List<double[]>();
            foreach (var surface in PitchedSurfaces(group))
            {
                var (_, hi) = BoxLoHi(surface.Box);
                var topPoints = FacePoints(surface, hi[1]);
                var plane = PlaneY(topPoints);
                var poly = Hull(GablePlanProjection(topPoints));
                if (plane == null || poly.Count < 3) continue;
                tops.Add((plane, poly));
                foreach (var point in topPoints) points.Add(new[] { point[0], point[2] });
            }
            return points;
        }

        private static List<double[]> GablePlanProjection(List<double[]> points)
        {
            var result = new List<double[]>(points.Count);
            foreach (var point in points) result.Add(new[] { point[0], point[2] });
            return result;
        }

        private static bool SetbackGable(
            RoofPart gable, Dictionary<string, GablePlan> plan,
            Dictionary<string, List<RoofPart>> groups)
        {
            var own = RoofId(gable);
            var axis = ThinAxis(gable);
            var corners = Project(gable, axis);
            var low = MinOf(corners);
            var high = MaxOf(corners);
            List<double[]> points = null;
            double? bestDistance = null;
            double bestSign = 0.0;
            string bestRoof = null;
            foreach (var pair in plan)
            {
                if (pair.Key == own) continue;
                if (points == null) points = GablePoints(gable);
                if (!GableAbove(points, pair.Value.Tops)) continue;
                ConsiderGableTarget(pair.Value.Hull, pair.Key, axis, low, high,
                    ref bestDistance, ref bestSign, ref bestRoof);
            }
            if (!bestDistance.HasValue) return false;
            var projections = new List<double>();
            foreach (var part in groups[bestRoof])
                projections.AddRange(Project(part, axis));
            var shift = (bestSign > 0.0 ? MaxOf(projections) - low : high - MinOf(projections))
                        + ROOF_CLEARANCE;
            Shift(gable, axis, bestSign * shift);
            return true;
        }

        private static void ConsiderGableTarget(
            List<double[]> hull, string roofId, double[] axis, double low, double high,
            ref double? bestDistance, ref double bestSign, ref string bestRoof)
        {
            var hullProjections = new List<double>(hull.Count);
            foreach (var point in hull)
                hullProjections.Add(point[0] * axis[0] + point[1] * axis[2]);
            var plus = MaxOf(hullProjections) - low + ROOF_CLEARANCE;
            var minus = high - MinOf(hullProjections) + ROOF_CLEARANCE;
            double distance;
            double sign;
            if (plus < minus)
            {
                distance = plus;
                sign = 1.0;
            }
            else
            {
                distance = minus;
                sign = -1.0;
            }
            if (bestDistance.HasValue && !(distance < bestDistance.Value)) return;
            bestDistance = distance;
            bestSign = sign;
            bestRoof = roofId;
        }

        private static List<double[]> GablePoints(RoofPart part)
        {
            var (lo, hi) = BoxLoHi(part.Box);
            var points = new List<double[]>();
            foreach (var z in new[] { lo[2], hi[2] }) AddGableSlice(points, lo, hi, z);
            var mid = (lo[2] + hi[2]) * 0.5;
            points.Add(new[] { (lo[0] + hi[0]) * 0.5, lo[1], mid });
            points.Add(new[] { hi[0], (lo[1] + hi[1]) * 0.5, mid });
            points.Add(new[] { (lo[0] + hi[0]) * 0.5, (lo[1] + hi[1]) * 0.5, mid });
            var result = new List<double[]>(points.Count);
            foreach (var point in points) result.Add(ToWorld(part, point));
            return result;
        }

        private static void AddGableSlice(
            List<double[]> points, double[] lo, double[] hi, double z)
        {
            var triangle = new[]
            {
                new[] { lo[0], lo[1], z },
                new[] { hi[0], lo[1], z },
                new[] { hi[0], hi[1], z },
            };
            var centre = GableTriangleCentre(triangle);
            foreach (var point in triangle) points.Add(point);
            points.Add(centre);
            for (var index = 0; index < triangle.Length; index++)
                AddGableEdgeSample(points, triangle[index],
                    triangle[(index + 1) % triangle.Length], centre);
        }

        private static double[] GableTriangleCentre(double[][] triangle)
        {
            var centre = new double[3];
            foreach (var point in triangle)
                for (var i = 0; i < 3; i++) centre[i] += point[i];
            for (var i = 0; i < 3; i++) centre[i] /= 3.0;
            return centre;
        }

        private static void AddGableEdgeSample(
            List<double[]> points, double[] point, double[] other, double[] centre)
        {
            var midpoint = new double[3];
            for (var i = 0; i < 3; i++) midpoint[i] = (point[i] + other[i]) * 0.5;
            points.Add(midpoint);
            var delta = new double[3];
            for (var i = 0; i < 3; i++) delta[i] = centre[i] - point[i];
            var length = Math.Sqrt(delta[0] * delta[0] + delta[1] * delta[1]
                                   + delta[2] * delta[2]);
            if (length <= 1e-9) return;
            var step = Math.Min(ROOF_ABOVE_INSET, length * 0.5) / length;
            var inset = new double[3];
            for (var i = 0; i < 3; i++) inset[i] = point[i] + delta[i] * step;
            points.Add(inset);
        }

        private static bool GableAbove(
            List<double[]> points,
            List<(Func<double, double, double> Plane, List<double[]> Poly)> tops)
        {
            foreach (var top in tops)
                foreach (var point in points)
                    if (GablePointAbove(point, top.Plane, top.Poly)) return true;
            return false;
        }

        private static bool GablePointAbove(
            double[] point, Func<double, double, double> plane, List<double[]> poly)
        {
            var plan = new[] { point[0], point[2] };
            if (!PointInPoly(poly, plan)) return false;
            if (PointPolyDistance(plan, poly) < ROOF_ABOVE_INSET - 1e-9) return false;
            return point[1] - plane(point[0], point[2]) > ROOF_ABOVE_TOL;
        }

        private static double GableWidth(RoofPart part, double lift, List<RoofPart> parts)
        {
            var (lo, hi) = BoxLoHi(part.Box);
            var grow = (hi[1] - lo[1] + lift) / (hi[1] - lo[1]);
            if (!GablePokes(part, lift, grow, parts)) return double.NaN;
            var low = 1.0;
            var high = grow;
            for (var i = 0; i < 12; i++)
            {
                var mid = (low + high) / 2.0;
                if (GablePokes(part, lift, mid, parts)) high = mid;
                else low = mid;
            }
            return low;
        }

        private static bool GablePokes(
            RoofPart part, double lift, double xFactor, List<RoofPart> parts)
        {
            var grown = part.Clone();
            GrowGable(grown, lift, xFactor);
            var (glo, ghi) = WorldBox(grown);
            foreach (var other in parts)
            {
                if (ReferenceEquals(other, part)) continue;
                if (RoofId(other) != null) continue;
                var (olo, ohi) = WorldBox(other);
                if (GableBoxApart(glo, ghi, olo, ohi)) continue;
                if (SatDepth(grown, other) > SatDepth(part, other) + 1e-6) return true;
            }
            return false;
        }

        private static bool GableBoxApart(double[] glo, double[] ghi, double[] olo, double[] ohi)
        {
            return ghi[0] <= olo[0] || ohi[0] <= glo[0]
                   || ghi[1] <= olo[1] || ohi[1] <= glo[1]
                   || ghi[2] <= olo[2] || ohi[2] <= glo[2];
        }
    }
}
#endif
