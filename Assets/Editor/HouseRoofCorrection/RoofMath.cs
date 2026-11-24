#if UNITY_EDITOR
// Core transforms, face sampling and in-place part motion, ported from kit_place.py.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private static double[][] QuatMatrix3(double[] q)
        {
            if (q == null || q.Length < 4) q = new[] { 0.0, 0.0, 0.0, 1.0 };
            double x = q[0], y = q[1], z = q[2], w = q[3];
            return new[]
            {
                new[] { 1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w) },
                new[] { 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w) },
                new[] { 2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y) },
            };
        }

        private static (double[] Lo, double[] Hi) BoxLoHi(RoofBox box)
        {
            var size = box.Size;
            var pivot = box.Pivot;
            return (new[] { -pivot[0], -pivot[1], -pivot[2] },
                    new[] { size[0] - pivot[0], size[1] - pivot[1], size[2] - pivot[2] });
        }

        private static double[] ToWorld(RoofPart part, double[] local)
        {
            var rotation = QuatMatrix3(part.Rot);
            var result = new double[3];
            for (var i = 0; i < 3; i++)
                result[i] = rotation[i][0] * local[0] + rotation[i][1] * local[1]
                            + rotation[i][2] * local[2] + part.Pos[i];
            return result;
        }

        private static List<double[]> PlanPoints(RoofPart part)
        {
            var (lo, hi) = BoxLoHi(part.Box);
            if (part.Clip != null && part.Clip.Count > 0)
            {
                var clipped = new List<double[]>(part.Clip.Count);
                foreach (var point in part.Clip) clipped.Add(new[] { point[0], point[1] });
                return clipped;
            }
            return new List<double[]>
            {
                new[] { lo[0], lo[2] }, new[] { hi[0], lo[2] },
                new[] { hi[0], hi[2] }, new[] { lo[0], hi[2] },
            };
        }

        private static List<double[]> FacePoints(RoofPart part, double localY)
        {
            var points = new List<double[]>();
            foreach (var plan in PlanPoints(part))
                points.Add(ToWorld(part, new[] { plan[0], localY, plan[1] }));
            return points;
        }

        private static Func<double, double, double> PlaneY(List<double[]> points)
        {
            if (points.Count < 3) return null;
            var a = points[0];
            for (var i = 1; i < points.Count - 1; i++)
            {
                var b = points[i];
                var c = points[i + 1];
                var u0 = b[0] - a[0];
                var u1 = b[1] - a[1];
                var u2 = b[2] - a[2];
                var v0 = c[0] - a[0];
                var v1 = c[1] - a[1];
                var v2 = c[2] - a[2];
                var n0 = u1 * v2 - u2 * v1;
                var n1 = u2 * v0 - u0 * v2;
                var n2 = u0 * v1 - u1 * v0;
                if (Math.Abs(n1) > 1e-12)
                {
                    var a0 = a[0];
                    var a1 = a[1];
                    var a2 = a[2];
                    return (x, z) => a1 - (n0 * (x - a0) + n2 * (z - a2)) / n1;
                }
            }
            return null;
        }

        private static void Move(RoofPart part, double shift)
        {
            if (Math.Abs(shift) <= 1e-9) return;
            part.Pos[1] += shift;
            if (part.Bounds != null)
            {
                part.Bounds[1] += shift;
                part.Bounds[4] += shift;
            }
            if (part.Roof != null && part.Roof.LowEdge != null)
                foreach (var edge in part.Roof.LowEdge)
                    if (edge.Length == 3) edge[1] += shift;
        }

        private static void Shift(RoofPart part, double[] axis, double distance)
        {
            for (var i = 0; i < 3; i++) part.Pos[i] += axis[i] * distance;
            if (part.Bounds != null)
                for (var i = 0; i < 3; i++)
                {
                    part.Bounds[i] += axis[i] * distance;
                    part.Bounds[i + 3] += axis[i] * distance;
                }
            if (part.Roof != null && part.Roof.LowEdge != null)
                foreach (var edge in part.Roof.LowEdge)
                    if (edge.Length == 3)
                        for (var i = 0; i < 3; i++) edge[i] += axis[i] * distance;
        }

        private static void PlanShift(RoofPart part, double dx, double dz)
        {
            if (Math.Abs(dx) <= 1e-9 && Math.Abs(dz) <= 1e-9) return;
            part.Pos[0] += dx;
            part.Pos[2] += dz;
            if (part.Bounds != null)
            {
                part.Bounds[0] += dx;
                part.Bounds[2] += dz;
                part.Bounds[3] += dx;
                part.Bounds[5] += dz;
            }
            if (part.Roof != null && part.Roof.LowEdge != null)
                foreach (var edge in part.Roof.LowEdge)
                    if (edge.Length == 3)
                    {
                        edge[0] += dx;
                        edge[2] += dz;
                    }
        }

        private static void GrowGable(RoofPart part, double lift, double? xFactor)
        {
            if (lift <= 1e-9) return;
            var (lo, hi) = BoxLoHi(part.Box);
            var grow = (hi[1] - lo[1] + lift) / (hi[1] - lo[1]);
            var corner = new[] { hi[0], lo[1], 0.0 };
            var rotation = QuatMatrix3(part.Rot);
            var factors = new[] { xFactor ?? grow, grow, 1.0 };
            for (var i = 0; i < 3; i++)
                part.Pos[i] += rotation[i][0] * corner[0] * (1.0 - factors[0])
                               + rotation[i][1] * corner[1] * (1.0 - factors[1])
                               + rotation[i][2] * corner[2] * (1.0 - factors[2]);
            for (var i = 0; i < 3; i++)
            {
                part.Scale[i] *= factors[i];
                part.Box.Size[i] *= factors[i];
                part.Box.Pivot[i] *= factors[i];
            }
            if (part.Bounds == null) return;
            var (newLo, newHi) = BoxLoHi(part.Box);
            var min = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
            var max = new[] { double.MinValue, double.MinValue, double.MinValue };
            for (var xi = 0; xi < 2; xi++)
                for (var yi = 0; yi < 2; yi++)
                    for (var zi = 0; zi < 2; zi++)
                    {
                        var point = ToWorld(part, new[] { xi == 0 ? newLo[0] : newHi[0],
                            yi == 0 ? newLo[1] : newHi[1], zi == 0 ? newLo[2] : newHi[2] });
                        for (var i = 0; i < 3; i++)
                        {
                            min[i] = Math.Min(min[i], point[i]);
                            max[i] = Math.Max(max[i], point[i]);
                        }
                    }
            part.Bounds = new[] { min[0], min[1], min[2], max[0], max[1], max[2] };
        }
    }
}
#endif
