#if UNITY_EDITOR
// Support table, penetration, wall coverage and flat-cut lifts, ported from kit_place.py.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private sealed class SupportInfo
        {
            public double Top;
            public List<double[]> Poly;
            public double[] AabbLo;
            public double[] AabbHi;
        }

        private static List<SupportInfo> SupportTable(List<RoofPart> supports)
        {
            var table = new List<SupportInfo>(supports.Count);
            foreach (var part in supports)
            {
                var (top, poly) = SupportTop(part);
                if (poly.Count < 3)
                {
                    table.Add(null);
                    continue;
                }
                var (lo, hi) = WorldBox(part);
                table.Add(new SupportInfo { Top = top, Poly = poly, AabbLo = lo, AabbHi = hi });
            }
            return table;
        }

        private static (double Top, List<double[]> Poly) SupportTop(RoofPart part)
        {
            var (_, hi) = BoxLoHi(part.Box);
            var points = FacePoints(part, hi[1]);
            var top = double.NegativeInfinity;
            foreach (var point in points) top = Math.Max(top, point[1]);
            var plan = new List<double[]>(points.Count);
            foreach (var point in points) plan.Add(new[] { point[0], point[2] });
            return (top, Hull(plan));
        }

        private static HashSet<RoofPart> CoveredWalls(List<RoofPart> supports)
        {
            var walls = new List<(RoofPart Wall, double[] Lo, double[] Hi)>();
            foreach (var wall in supports)
                if ((wall.Family ?? "").StartsWith("wall_", StringComparison.Ordinal))
                {
                    var (lo, hi) = WorldBox(wall);
                    walls.Add((wall, lo, hi));
                }
            var covered = new HashSet<RoofPart>();
            foreach (var (wall, lo, hi) in walls)
            {
                foreach (var (upper, upperLo, upperHi) in walls)
                {
                    if (upper == wall || Math.Abs(upperLo[1] - hi[1]) > 0.05) continue;
                    if (Math.Min(hi[0], upperHi[0]) - Math.Max(lo[0], upperLo[0]) > 0.01
                        && Math.Min(hi[2], upperHi[2]) - Math.Max(lo[2], upperLo[2]) > 0.01)
                    {
                        covered.Add(wall);
                        break;
                    }
                }
            }
            return covered;
        }

        private static double Penetration(RoofPart surface, RoofPart support, SupportInfo info)
        {
            var (surfaceLo, surfaceHi) = BoxLoHi(surface.Box);
            var bottom = FacePoints(surface, surfaceLo[1]);
            var plane = PlaneY(bottom);
            if (plane == null) return 0.0;
            double top;
            List<double[]> topPoly;
            if (info == null)
            {
                var fallback = SupportTop(support);
                top = fallback.Top;
                topPoly = fallback.Poly;
            }
            else
            {
                top = info.Top;
                topPoly = info.Poly;
            }
            if (topPoly.Count < 3) return 0.0;
            var topPoints = FacePoints(surface, surfaceHi[1]);
            var roofLow = double.PositiveInfinity;
            foreach (var point in topPoints) roofLow = Math.Min(roofLow, point[1]);
            if (top > roofLow + ROOF_SIT_TOL) return 0.0;
            var bottomLow = double.PositiveInfinity;
            foreach (var point in bottom) bottomLow = Math.Min(bottomLow, point[1]);
            if (top <= bottomLow) return 0.0;
            var low = new List<double[]>(bottom.Count);
            foreach (var point in bottom) low.Add(new[] { point[0], point[2] });
            low = Hull(low);
            if (PenetrationAabbMiss(low, topPoly)) return 0.0;
            var overlap = Clip(low, topPoly);
            if (overlap.Count < 3 || PolyArea(overlap) < ROOF_OVERLAP_MIN) return 0.0;
            var best = double.NegativeInfinity;
            foreach (var point in overlap) best = Math.Max(best, top - plane(point[0], point[1]));
            return Math.Max(0.0, best);
        }

        private static bool PenetrationAabbMiss(List<double[]> low, List<double[]> top)
        {
            return Max(low, 0) < Min(top, 0)
                   || Max(top, 0) < Min(low, 0)
                   || Max(low, 1) < Min(top, 1)
                   || Max(top, 1) < Min(low, 1);
        }

        private static double SliverLift(RoofPart cut, RoofPart support, double top,
            double bottom, double cutTop, double allowed)
        {
            if (!(bottom < top && top <= cutTop + 1e-6)) return 0.0;
            var (lo, hi) = BoxLoHi(cut.Box);
            var poly = new List<double[]>(cut.Clip.Count);
            foreach (var point in cut.Clip) poly.Add(new[] { point[0], point[1] });
            var rotation = QuatMatrix3(cut.Rot);
            var (supportLo, supportHi) = BoxLoHi(support.Box);
            var gap = 0.0;
            foreach (var fx in new[] { 1.0 / 3.0, 2.0 / 3.0 })
                foreach (var fz in new[] { 1.0 / 3.0, 2.0 / 3.0 })
                {
                    var world = ToWorld(support, new[]
                    {
                        supportLo[0] + fx * (supportHi[0] - supportLo[0]),
                        supportHi[1],
                        supportLo[2] + fz * (supportHi[2] - supportLo[2]),
                    });
                    var delta = new[]
                    {
                        world[0] - cut.Pos[0], world[1] - cut.Pos[1], world[2] - cut.Pos[2],
                    };
                    var local = new double[3];
                    for (var i = 0; i < 3; i++)
                        local[i] = rotation[0][i] * delta[0] + rotation[1][i] * delta[1]
                                   + rotation[2][i] * delta[2];
                    if (!(lo[0] <= local[0] && local[0] <= hi[0]
                          && lo[2] <= local[2] && local[2] <= hi[2])) continue;
                    var planPoint = new[] { local[0], local[2] };
                    if (PointInPoly(poly, planPoint)) continue;
                    gap = Math.Max(gap, PointPolyDistance(planPoint, poly));
                }
            return gap > allowed ? top - bottom + ROOF_CLEARANCE : 0.0;
        }

        private static double FlatCutLift(List<RoofPart> group, List<RoofPart> supports,
            List<SupportInfo> table, Dictionary<(string, string), GateRow> gate)
        {
            var cuts = new List<RoofPart>();
            foreach (var part in group)
                if ((part.Family ?? "") == "roof_cut") cuts.Add(part);
            if (cuts.Count == 0) return 0.0;
            var lift = 0.0;
            foreach (var cut in cuts)
            {
                var (caLo, caHi) = WorldBox(cut);
                var bottom = caLo[1];
                var cutTop = caHi[1];
                var (lo, hi) = BoxLoHi(cut.Box);
                var chamfered = SupportsChamfered(cut, lo, hi);
                for (var i = 0; i < supports.Count && i < table.Count; i++)
                {
                    var support = supports[i];
                    var info = table[i];
                    if (info == null || SupportsAabbMiss(caLo, caHi, info)) continue;
                    var allowed = SupportsGateAllowed(cut, support, info, cutTop, gate);
                    var depth = PointDepth(cut, support);
                    if (depth - allowed > GATE_TOL) lift = Math.Max(lift, depth);
                    if (chamfered && (support.Family ?? "") == "ceiling")
                        lift = Math.Max(lift,
                            SliverLift(cut, support, info.Top, bottom, cutTop, allowed));
                }
            }
            return lift > 0.0 ? lift + ROOF_CLEARANCE : 0.0;
        }

        private static bool SupportsChamfered(RoofPart cut, double[] lo, double[] hi)
        {
            if (cut.Clip == null || cut.Clip.Count == 0) return false;
            var clip = new List<double[]>(cut.Clip.Count);
            foreach (var point in cut.Clip) clip.Add(new[] { point[0], point[1] });
            return PolyArea(clip) < (hi[0] - lo[0]) * (hi[2] - lo[2]) - 1e-6;
        }

        private static bool SupportsAabbMiss(double[] lo, double[] hi, SupportInfo info)
        {
            for (var i = 0; i < 3; i++)
                if (lo[i] > info.AabbHi[i] || info.AabbLo[i] > hi[i]) return true;
            return false;
        }

        private static double SupportsGateAllowed(RoofPart cut, RoofPart support,
            SupportInfo info, double cutTop, Dictionary<(string, string), GateRow> gate)
        {
            GateRow row;
            gate.TryGetValue(SortedPair(cut.Id ?? "", support.Id ?? ""), out row);
            var allowed = row == null ? 0.0 : row.Depth;
            if (row != null && !GATE_CLASSES.Contains(row.Class)) allowed = 0.0;
            if (info.AabbHi[1] >= cutTop - ROOF_CLEARANCE) allowed = 0.0;
            return allowed;
        }

        private static double SurfaceTopAt(List<RoofPart> surfaces, double x, double z)
        {
            var bestDistance = double.PositiveInfinity;
            var bestTop = double.NaN;
            var found = false;
            foreach (var surface in surfaces)
            {
                var (_, hi) = BoxLoHi(surface.Box);
                var topPoints = FacePoints(surface, hi[1]);
                var plane = PlaneY(topPoints);
                var plan = new List<double[]>(topPoints.Count);
                foreach (var point in topPoints) plan.Add(new[] { point[0], point[2] });
                var poly = Hull(plan);
                if (plane == null || poly.Count < 3) continue;
                var planPoint = new[] { x, z };
                var distance = PointPolyDistance(planPoint, poly);
                if (!found || distance < bestDistance)
                {
                    found = true;
                    bestDistance = distance;
                    bestTop = plane(x, z);
                }
            }
            return bestTop;
        }

        private static double TrimGap(RoofPart trim, List<RoofPart> surfaces)
        {
            var (trimLo, trimHi) = BoxLoHi(trim.Box);
            var corners = new List<double[]>();
            corners.AddRange(FacePoints(trim, trimLo[1]));
            corners.AddRange(FacePoints(trim, trimHi[1]));
            var needed = 0.0;
            foreach (var surface in surfaces)
            {
                var (_, hi) = BoxLoHi(surface.Box);
                var topPoints = FacePoints(surface, hi[1]);
                var top = PlaneY(topPoints);
                var plan = new List<double[]>(topPoints.Count);
                foreach (var point in topPoints) plan.Add(new[] { point[0], point[2] });
                var poly = Hull(plan);
                if (top == null || poly.Count < 3) continue;
                foreach (var point in corners)
                {
                    var planPoint = new[] { point[0], point[2] };
                    if (PointInPoly(poly, planPoint)
                        || PointPolyDistance(planPoint, poly) <= ROOF_JOIN_TOL)
                        needed = Math.Max(needed, top(point[0], point[2]) - point[1]);
                }
            }
            return Math.Max(0.0, needed);
        }
    }
}
#endif
