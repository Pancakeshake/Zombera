#if UNITY_EDITOR
// Oriented boxes, SAT/penetration depth, wall normals and bury tests, ported from kit_place.py.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private static (double[][] Corners, double[][] Axes) Obb(RoofPart part)
        {
            var (lo, hi) = BoxLoHi(part.Box);
            var rotation = QuatMatrix3(part.Rot);
            var corners = new double[8][];
            var index = 0;
            foreach (var x in new[] { lo[0], hi[0] })
                foreach (var y in new[] { lo[1], hi[1] })
                    foreach (var z in new[] { lo[2], hi[2] })
                    {
                        corners[index++] = new[]
                        {
                            rotation[0][0] * x + rotation[0][1] * y + rotation[0][2] * z + part.Pos[0],
                            rotation[1][0] * x + rotation[1][1] * y + rotation[1][2] * z + part.Pos[1],
                            rotation[2][0] * x + rotation[2][1] * y + rotation[2][2] * z + part.Pos[2],
                        };
                    }
            var axes = new double[3][];
            for (var k = 0; k < 3; k++)
                axes[k] = new[] { rotation[0][k], rotation[1][k], rotation[2][k] };
            return (corners, axes);
        }

        private static (double[] Lo, double[] Hi) WorldBox(RoofPart part)
        {
            var corners = Obb(part).Corners;
            var lo = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
            var hi = new[] { double.MinValue, double.MinValue, double.MinValue };
            foreach (var corner in corners)
                for (var i = 0; i < 3; i++)
                {
                    lo[i] = Math.Min(lo[i], corner[i]);
                    hi[i] = Math.Max(hi[i], corner[i]);
                }
            return (lo, hi);
        }

        private static (double[] Lo, double[] Hi) PlacedAabb(RoofPart part, RoofBox box)
        {
            var (lo, hi) = BoxLoHi(box);
            var rotation = QuatMatrix3(part.Rot);
            var resultLo = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
            var resultHi = new[] { double.MinValue, double.MinValue, double.MinValue };
            foreach (var x in new[] { lo[0], hi[0] })
                foreach (var y in new[] { lo[1], hi[1] })
                    foreach (var z in new[] { lo[2], hi[2] })
                    {
                        var local = new[] { x * part.Scale[0], y * part.Scale[1], z * part.Scale[2] };
                        for (var i = 0; i < 3; i++)
                        {
                            var world = rotation[i][0] * local[0] + rotation[i][1] * local[1]
                                        + rotation[i][2] * local[2] + part.Pos[i];
                            resultLo[i] = Math.Min(resultLo[i], world);
                            resultHi[i] = Math.Max(resultHi[i], world);
                        }
                    }
            return (resultLo, resultHi);
        }

        private static double SatDepth(RoofPart first, RoofPart second)
        {
            var (ca, aa) = Obb(first);
            var (cb, ab) = Obb(second);
            var axes = new List<double[]>(15);
            axes.AddRange(aa);
            axes.AddRange(ab);
            for (var i = 0; i < 3; i++)
                for (var j = 0; j < 3; j++)
                {
                    var cross = new[]
                    {
                        aa[i][1] * ab[j][2] - aa[i][2] * ab[j][1],
                        aa[i][2] * ab[j][0] - aa[i][0] * ab[j][2],
                        aa[i][0] * ab[j][1] - aa[i][1] * ab[j][0],
                    };
                    var length = Math.Sqrt(cross[0] * cross[0] + cross[1] * cross[1] + cross[2] * cross[2]);
                    if (length > 1e-9) axes.Add(new[] { cross[0] / length, cross[1] / length, cross[2] / length });
                }
            var depth = double.PositiveInfinity;
            foreach (var axis in axes)
            {
                double paMin = double.PositiveInfinity, paMax = double.NegativeInfinity;
                double pbMin = double.PositiveInfinity, pbMax = double.NegativeInfinity;
                foreach (var corner in ca)
                {
                    var value = corner[0] * axis[0] + corner[1] * axis[1] + corner[2] * axis[2];
                    paMin = Math.Min(paMin, value);
                    paMax = Math.Max(paMax, value);
                }
                foreach (var corner in cb)
                {
                    var value = corner[0] * axis[0] + corner[1] * axis[1] + corner[2] * axis[2];
                    pbMin = Math.Min(pbMin, value);
                    pbMax = Math.Max(pbMax, value);
                }
                var overlap = Math.Min(paMax, pbMax) - Math.Max(paMin, pbMin);
                if (overlap <= 0.0) return 0.0;
                depth = Math.Min(depth, overlap);
            }
            return depth;
        }

        private static double PointDepth(RoofPart first, RoofPart second)
        {
            var (la, ha) = BoxLoHi(first.Box);
            var (lb, hb) = BoxLoHi(second.Box);
            var ra = QuatMatrix3(first.Rot);
            var rb = QuatMatrix3(second.Rot);
            var depth = 0.0;
            foreach (var point in Samples(la, ha, ra, first.Pos))
            {
                var d = InsideDepth(point, lb, hb, rb, second.Pos);
                if (!double.IsNaN(d)) depth = Math.Max(depth, d);
            }
            foreach (var point in Samples(lb, hb, rb, second.Pos))
            {
                var d = InsideDepth(point, la, ha, ra, first.Pos);
                if (!double.IsNaN(d)) depth = Math.Max(depth, d);
            }
            return depth;
        }

        private static List<double[]> Samples(double[] lo, double[] hi, double[][] rot, double[] pos)
        {
            var result = new List<double[]>(14);
            foreach (var x in new[] { lo[0], hi[0] })
                foreach (var y in new[] { lo[1], hi[1] })
                    foreach (var z in new[] { lo[2], hi[2] })
                        result.Add(Rotate(rot, x, y, z, pos));
            for (var axis = 0; axis < 3; axis++)
                foreach (var value in new[] { lo[axis], hi[axis] })
                {
                    var centre = new[] { 0.0, 0.0, 0.0 };
                    for (var other = 0; other < 3; other++)
                        if (other != axis) centre[other] = (lo[other] + hi[other]) * 0.5;
                    centre[axis] = value;
                    result.Add(Rotate(rot, centre[0], centre[1], centre[2], pos));
                }
            return result;
        }

        private static double[] Rotate(double[][] rot, double x, double y, double z, double[] pos)
        {
            return new[]
            {
                rot[0][0] * x + rot[0][1] * y + rot[0][2] * z + pos[0],
                rot[1][0] * x + rot[1][1] * y + rot[1][2] * z + pos[1],
                rot[2][0] * x + rot[2][1] * y + rot[2][2] * z + pos[2],
            };
        }

        private static double InsideDepth(double[] point, double[] lo, double[] hi, double[][] rot, double[] pos)
        {
            var delta0 = point[0] - pos[0];
            var delta1 = point[1] - pos[1];
            var delta2 = point[2] - pos[2];
            var local0 = rot[0][0] * delta0 + rot[1][0] * delta1 + rot[2][0] * delta2;
            var local1 = rot[0][1] * delta0 + rot[1][1] * delta1 + rot[2][1] * delta2;
            var local2 = rot[0][2] * delta0 + rot[1][2] * delta1 + rot[2][2] * delta2;
            if (local0 < lo[0] || local0 > hi[0] || local1 < lo[1] || local1 > hi[1]
                || local2 < lo[2] || local2 > hi[2]) return double.NaN;
            var d0 = Math.Min(local0 - lo[0], hi[0] - local0);
            var d1 = Math.Min(local1 - lo[1], hi[1] - local1);
            var d2 = Math.Min(local2 - lo[2], hi[2] - local2);
            return Math.Min(d0, Math.Min(d1, d2));
        }

        private static List<double> Project(RoofPart part, double[] axis)
        {
            var result = new List<double>();
            foreach (var corner in Obb(part).Corners)
                result.Add(corner[0] * axis[0] + corner[1] * axis[1] + corner[2] * axis[2]);
            return result;
        }

        private static double AxisOverlap(RoofPart first, RoofPart second, double[] axis)
        {
            var a = Project(first, axis);
            var b = Project(second, axis);
            return Math.Max(0.0, Math.Min(MaxOf(a), MaxOf(b)) - Math.Max(MinOf(a), MinOf(b)));
        }

        private static double YOverlap(RoofPart first, RoofPart second)
        {
            var ya = Obb(first).Corners;
            var yb = Obb(second).Corners;
            var aMin = double.PositiveInfinity;
            var aMax = double.NegativeInfinity;
            foreach (var corner in ya)
            {
                aMin = Math.Min(aMin, corner[1]);
                aMax = Math.Max(aMax, corner[1]);
            }
            var bMin = double.PositiveInfinity;
            var bMax = double.NegativeInfinity;
            foreach (var corner in yb)
            {
                bMin = Math.Min(bMin, corner[1]);
                bMax = Math.Max(bMax, corner[1]);
            }
            return Math.Max(0.0, Math.Min(aMax, bMax) - Math.Max(aMin, bMin));
        }

        private static double MinOf(List<double> values)
        {
            var min = double.PositiveInfinity;
            foreach (var value in values) min = Math.Min(min, value);
            return min;
        }

        private static double MaxOf(List<double> values)
        {
            var max = double.NegativeInfinity;
            foreach (var value in values) max = Math.Max(max, value);
            return max;
        }

        private static double[] ThinAxis(RoofPart part)
        {
            var rot = QuatMatrix3(part.Rot);
            var axis = new[] { rot[0][2], rot[1][2], rot[2][2] };
            var length = Math.Sqrt(axis[0] * axis[0] + axis[1] * axis[1] + axis[2] * axis[2]);
            return new[] { axis[0] / length, axis[1] / length, axis[2] / length };
        }

        private static int? RoofAxis(RoofPart part, out double sign, out double value)
        {
            var rot = QuatMatrix3(part.Rot);
            var column = new[] { rot[0][0], rot[1][0], rot[2][0] };
            var axis = Math.Abs(column[0]) >= Math.Abs(column[2]) ? 0 : 2;
            sign = 0.0;
            value = column[axis];
            if (Math.Abs(column[axis]) < 0.9) return null;
            sign = column[axis] > 0 ? 1.0 : -1.0;
            return axis;
        }

        private static bool BoxesOverlap((double[] Lo, double[] Hi) first, (double[] Lo, double[] Hi) second)
        {
            for (var i = 0; i < 3; i++)
                if (Math.Min(first.Hi[i], second.Hi[i]) - Math.Max(first.Lo[i], second.Lo[i]) <= 0.0)
                    return false;
            return true;
        }

        private static double[] ObbCentre(RoofPart part)
        {
            var corners = Obb(part).Corners;
            var centre = new double[3];
            foreach (var corner in corners)
                for (var i = 0; i < 3; i++) centre[i] += corner[i];
            for (var i = 0; i < 3; i++) centre[i] /= corners.Length;
            return centre;
        }

        private static double[] OutwardAxis(RoofPart part, double[] centre)
        {
            var point = ObbCentre(part);
            double dx = point[0] - centre[0], dz = point[2] - centre[1];
            var length = Math.Sqrt(dx * dx + dz * dz);
            if (length <= 1e-9) return null;
            return new[] { dx / length, 0.0, dz / length };
        }

        private static double[] WallNormal(RoofPart wall, double[] towards)
        {
            var size = wall.Box.Size;
            var index = 0;
            for (var i = 1; i < 3; i++) if (size[i] < size[index]) index = i;
            var raw = Obb(wall).Axes[index];
            var length = Math.Sqrt(raw[0] * raw[0] + raw[2] * raw[2]);
            if (length <= 1e-9) return null;
            var axis = new[] { raw[0] / length, 0.0, raw[2] / length };
            var centre = ObbCentre(wall);
            if ((towards[0] - centre[0]) * axis[0] + (towards[1] - centre[2]) * axis[2] < 0.0)
                axis = new[] { -axis[0], -axis[1], -axis[2] };
            return axis;
        }

        private sealed class BuildingBox
        {
            public RoofPart Part;
            public double[] Lo;
            public double[] Hi;
        }

        private static bool Buries(RoofPart part, double[] axis, double shift, List<BuildingBox> building)
        {
            var moved = part.Clone();
            Shift(moved, axis, shift);
            var (lo, hi) = WorldBox(moved);
            foreach (var other in building)
            {
                var skip = false;
                for (var i = 0; i < 3; i++)
                    if (hi[i] <= other.Lo[i] || other.Hi[i] <= lo[i]) skip = true;
                if (skip) continue;
                if (SatDepth(moved, other.Part) > SatDepth(part, other.Part) + 1e-6) return true;
            }
            return false;
        }
    }
}
#endif
