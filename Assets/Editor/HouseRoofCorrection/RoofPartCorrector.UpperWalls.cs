#if UNITY_EDITOR
// Upper-wall settling, slab planes and raised-wall drops, ported from kit_place.py.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private sealed class SlabPlane
        {
            public double LoX, LoZ, HiX, HiZ;
            public Func<double, double, double> Top;
            public Func<double, double, double> Bottom;
        }

        private static List<SlabPlane> SlabIndex(List<RoofPart> surfaces)
        {
            var index = new List<SlabPlane>();
            foreach (var surface in surfaces)
            {
                var (lo, hi) = BoxLoHi(surface.Box);
                var topPoints = FacePoints(surface, hi[1]);
                var bottomPoints = FacePoints(surface, lo[1]);
                var top = PlaneY(topPoints);
                var bottom = PlaneY(bottomPoints);
                var poly = Hull(SettlePlan2D(topPoints));
                if (top == null || bottom == null || poly.Count < 3) continue;
                var loX = double.PositiveInfinity;
                var loZ = double.PositiveInfinity;
                var hiX = double.NegativeInfinity;
                var hiZ = double.NegativeInfinity;
                foreach (var point in poly)
                {
                    loX = Math.Min(loX, point[0]);
                    loZ = Math.Min(loZ, point[1]);
                    hiX = Math.Max(hiX, point[0]);
                    hiZ = Math.Max(hiZ, point[1]);
                }
                index.Add(new SlabPlane
                {
                    LoX = loX, LoZ = loZ, HiX = hiX, HiZ = hiZ,
                    Top = top, Bottom = bottom,
                });
            }
            return index;
        }

        private static (double Top, double Bottom)? SlabPlanesAt(List<SlabPlane> index, double x, double z)
        {
            (double Top, double Bottom)? best = null;
            var bestDistance = 0.0;
            foreach (var slab in index)
            {
                var dx = Math.Max(slab.LoX - x, Math.Max(0.0, x - slab.HiX));
                var dz = Math.Max(slab.LoZ - z, Math.Max(0.0, z - slab.HiZ));
                var distance = dx * dx + dz * dz;
                if (best != null && !(distance < bestDistance)) continue;
                bestDistance = distance;
                best = (slab.Top(x, z), slab.Bottom(x, z));
            }
            return best;
        }

        private static void ReseatTrims(List<RoofPart> group, List<RoofPart> surfaces)
        {
            foreach (var part in group)
            {
                var family = part.Family ?? "";
                if (!ROOF_CAP.Contains(family) && !ROOF_BOARD.Contains(family)) continue;
                var top = SurfaceTopAt(surfaces, part.Pos[0], part.Pos[2]);
                if (double.IsNaN(top)) continue;
                var size = part.Box.Size;
                var pivot = part.Box.Pivot;
                if (ROOF_CAP.Contains(family))
                    Move(part, top + pivot[1] - part.Pos[1]);
                else
                    Move(part, top - (size[1] - pivot[1]) - part.Pos[1]);
            }
        }

        private static void SettleUpperWalls(List<RoofPart> parts, Dictionary<string, List<RoofPart>> groups)
        {
            var walls = new List<RoofPart>();
            foreach (var part in parts)
                if (ROOF_WALLS.Contains(part.Family ?? "")) walls.Add(part);
            foreach (var pair in groups) SettleGroup(pair.Key, pair.Value, walls);
        }

        private static void SettleGroup(string roofId, List<RoofPart> group, List<RoofPart> walls)
        {
            var surfaces = new List<RoofPart>();
            var pitched = new List<RoofPart>();
            SettleSplitGroup(group, surfaces, pitched);
            if (pitched.Count == 0) return;
            var index = SettleGroupIndex(pitched, surfaces);
            if (index.Hull.Count < 3) return;
            var votes = SettleCollectVotes(roofId, walls, index.Hull, index.PanelHull,
                                           index.Boxes, index.Points, index.Slabs);
            if (votes.Order.Count == 0) return;
            SettleApplyVotes(group, pitched, votes.Order, votes.Votes);
        }

        private static void SettleSplitGroup(List<RoofPart> group, List<RoofPart> surfaces,
            List<RoofPart> pitched)
        {
            foreach (var part in group)
            {
                if (!ROOF_SURFACE.Contains(part.Family ?? "")) continue;
                surfaces.Add(part);
                if (PitchRise(part) > 1e-9) pitched.Add(part);
            }
        }

        private static (List<double[]> Hull, List<double[]> PanelHull,
            List<(double[] Lo, double[] Hi)> Boxes, List<double[]> Points,
            List<SlabPlane> Slabs) SettleGroupIndex(List<RoofPart> pitched,
            List<RoofPart> surfaces)
        {
            var boxes = new List<(double[] Lo, double[] Hi)>();
            var points = new List<double[]>();
            var planPoints = new List<double[]>();
            var panelPoints = new List<double[]>();
            foreach (var part in pitched)
            {
                boxes.Add(WorldBox(part));
                foreach (var corner in Obb(part).Corners)
                    points.Add(new[] { corner[0], corner[2] });
                var plan = PlanPoly(part);
                planPoints.AddRange(plan);
                if ((part.Family ?? "") == "roof_panel") panelPoints.AddRange(plan);
            }
            return (Hull(planPoints), Hull(panelPoints), boxes, points, SlabIndex(surfaces));
        }

        private static (List<(double X, double Z)> Order,
            Dictionary<(double, double), (int Count, double Most)> Votes) SettleCollectVotes(
            string roofId, List<RoofPart> walls, List<double[]> hull, List<double[]> panelHull,
            List<(double[] Lo, double[] Hi)> boxes, List<double[]> points,
            List<SlabPlane> slabs)
        {
            var order = new List<(double X, double Z)>();
            var votes = new Dictionary<(double, double), (int Count, double Most)>();
            var centre = SettlePolyCentre(hull);
            foreach (var wall in walls)
            {
                var vote = SettleVoteWall(roofId, wall, hull, panelHull, boxes, points, slabs, centre);
                if (vote == null) continue;
                SettleAddVote(order, votes, vote.Value.Key, vote.Value.Amount);
            }
            return (order, votes);
        }

        private static void SettleApplyVotes(List<RoofPart> group, List<RoofPart> pitched,
            List<(double X, double Z)> order,
            Dictionary<(double, double), (int Count, double Most)> votes)
        {
            var direction = order[0];
            var best = votes[direction];
            var amount = best.Most;
            for (var i = 1; i < order.Count; i++)
            {
                var candidate = votes[order[i]];
                if (candidate.Count < best.Count) continue;
                if (candidate.Count == best.Count && candidate.Most <= best.Most) continue;
                direction = order[i];
                best = candidate;
                amount = candidate.Most;
            }
            foreach (var part in group)
                PlanShift(part, direction.X * amount, direction.Z * amount);
            ReseatTrims(group, pitched);
        }

        private static ((double X, double Z) Key, double Amount)? SettleVoteWall(
            string roofId, RoofPart wall, List<double[]> hull, List<double[]> panelHull,
            List<(double[] Lo, double[] Hi)> pitchedBoxes, List<double[]> pitchedPoints,
            List<SlabPlane> slabs, double[] centre)
        {
            if (!SettleWallCandidate(wall, hull, panelHull)) return null;
            if (!SettleAnyBoxOverlaps(WorldBox(wall), pitchedBoxes)) return null;
            var poly = PlanPoly(wall);
            var corners = Obb(wall).Corners;
            var top = SettleMaxY(corners);
            var bottom = SettleMinY(corners);
            var planes = SettleSlabPlanesFor(slabs, poly);
            if (planes.Count == 0) return null;
            if (RoofId(wall) == roofId)
            {
                SettleOwnGroupDrop(wall, top, planes);
                return null;
            }
            if (!SettleSlabCrossesWall(top, bottom, planes)) return null;
            var axis = Obb(wall).Axes[2];
            var length = Math.Sqrt(axis[0] * axis[0] + axis[2] * axis[2]);
            var ax = axis[0] / length;
            var az = axis[2] / length;
            var hullSpan = AxisSpan(hull, new[] { ax, az });
            var wallSpan = AxisSpan(poly, new[] { ax, az });
            var overlap = Math.Min(hullSpan.Hi, wallSpan.Hi) - Math.Max(hullSpan.Lo, wallSpan.Lo);
            if (overlap <= 1e-6) return null;
            var pitchedSpan = AxisSpan(pitchedPoints, new[] { ax, az });
            var amount = overlap + SettleOverhang(wallSpan, hullSpan, pitchedSpan) + ROOF_JOIN_GAP;
            var sign = SettleWallSide(poly, centre, ax, az) >= 0.0 ? 1.0 : -1.0;
            var key = (Math.Round(ax * sign, 6, MidpointRounding.ToEven),
                       Math.Round(az * sign, 6, MidpointRounding.ToEven));
            return (key, amount);
        }

        private static bool SettleWallCandidate(RoofPart wall, List<double[]> hull,
            List<double[]> panelHull)
        {
            var size = wall.Box.Size;
            var axis = Obb(wall).Axes[2];
            var length = Math.Sqrt(axis[0] * axis[0] + axis[2] * axis[2]);
            if (Math.Abs(axis[1]) > 0.5 || size[2] > 0.5 || length < 1e-9) return false;
            var poly = PlanPoly(wall);
            if (poly.Count < 3 || !HullsMeet(hull, poly, 0.0)) return false;
            return !SettlePanelHullHolds(panelHull, poly);
        }

        private static bool SettleSlabCrossesWall(double top, double bottom,
            List<(double Top, double Bottom)> planes)
        {
            return top > planes[0].Bottom + ROOF_WALL_POKE
                && bottom < planes[0].Top + ROOF_SEAT_WALL_TOL;
        }

        private static double SettleWallSide(List<double[]> poly, double[] centre,
            double ax, double az)
        {
            var wx = 0.0;
            var wz = 0.0;
            foreach (var point in poly)
            {
                wx += point[0];
                wz += point[1];
            }
            wx /= poly.Count;
            wz /= poly.Count;
            return (centre[0] - wx) * ax + (centre[1] - wz) * az;
        }

        private static double SettleOverhang((double Lo, double Hi) own,
            (double Lo, double Hi) hull, (double Lo, double Hi) pitched)
        {
            if (own.Lo + own.Hi < hull.Lo + hull.Hi) return Math.Max(0.0, hull.Lo - pitched.Lo);
            return Math.Max(0.0, pitched.Hi - hull.Hi);
        }

        private static double SettleMaxY(double[][] corners)
        {
            var value = double.NegativeInfinity;
            foreach (var corner in corners) value = Math.Max(value, corner[1]);
            return value;
        }

        private static double SettleMinY(double[][] corners)
        {
            var value = double.PositiveInfinity;
            foreach (var corner in corners) value = Math.Min(value, corner[1]);
            return value;
        }

        private static void SettleAddVote(List<(double X, double Z)> order,
            Dictionary<(double, double), (int Count, double Most)> votes,
            (double X, double Z) key, double amount)
        {
            (int Count, double Most) vote;
            if (!votes.TryGetValue(key, out vote)) order.Add(key);
            votes[key] = (vote.Count + 1, Math.Max(vote.Most, amount));
        }

        private static void SettleOwnGroupDrop(RoofPart wall, double top,
            List<(double Top, double Bottom)> planes)
        {
            var maxTop = double.NegativeInfinity;
            var minBottom = double.PositiveInfinity;
            foreach (var plane in planes)
            {
                maxTop = Math.Max(maxTop, plane.Top);
                minBottom = Math.Min(minBottom, plane.Bottom);
            }
            if (top > maxTop + ROOF_SEAT_WALL_TOL) return;
            var poke = top - (minBottom - ROOF_JOIN_GAP);
            Move(wall, -Math.Max(poke, 0.1));
        }

        private static List<(double Top, double Bottom)> SettleSlabPlanesFor(
            List<SlabPlane> slabs, List<double[]> poly)
        {
            var planes = new List<(double Top, double Bottom)>();
            foreach (var point in poly)
            {
                var plane = SlabPlanesAt(slabs, point[0], point[1]);
                if (plane != null) planes.Add((plane.Value.Top, plane.Value.Bottom));
            }
            return planes;
        }

        private static bool SettlePanelHullHolds(List<double[]> panelHull, List<double[]> poly)
        {
            if (panelHull.Count < 3) return false;
            foreach (var point in poly)
                if (!PointInPoly(panelHull, point)
                    && PointPolyDistance(point, panelHull) > 1e-6)
                    return false;
            return true;
        }

        private static bool SettleAnyBoxOverlaps((double[] Lo, double[] Hi) box,
            List<(double[] Lo, double[] Hi)> others)
        {
            foreach (var other in others)
                if (BoxesOverlap(box, other)) return true;
            return false;
        }

        private static double[] SettlePolyCentre(List<double[]> poly)
        {
            var x = 0.0;
            var z = 0.0;
            foreach (var point in poly)
            {
                x += point[0];
                z += point[1];
            }
            return new[] { x / poly.Count, z / poly.Count };
        }

        private static List<double[]> SettlePlan2D(List<double[]> points)
        {
            var plan = new List<double[]>(points.Count);
            foreach (var point in points) plan.Add(new[] { point[0], point[2] });
            return plan;
        }

        private static void DropRaisedWalls(List<RoofPart> parts, Dictionary<string, double> templateY)
        {
            var roofs = new List<RoofPart>();
            foreach (var part in parts)
                if (ROOF_SURFACE.Contains(part.Family ?? "")) roofs.Add(part);
            foreach (var wall in parts)
            {
                if ((wall.Family ?? "") != "wall_ext" || RoofId(wall) == null) continue;
                var need = SettleWallDropNeed(wall, roofs, templateY);
                if (need > ROOF_JOIN_GAP) Move(wall, -need);
            }
        }

        private static double SettleWallDropNeed(RoofPart wall, List<RoofPart> roofs,
            Dictionary<string, double> templateY)
        {
            var box = WorldBox(wall);
            var bottoms = new List<double>();
            var lifts = new List<double> { 0.0 };
            foreach (var roof in roofs)
            {
                var other = WorldBox(roof);
                if (SettleRoofMissesWall(box, other)) continue;
                bottoms.Add(other.Lo[1]);
                if (RoofId(roof) != RoofId(wall))
                    lifts.Add(roof.Pos[1] - SettleTemplateY(templateY, roof));
            }
            if (bottoms.Count == 0) return 0.0;
            var need = box.Hi[1] - SettleMinValue(bottoms) + ROOF_JOIN_GAP;
            return Math.Min(need, wall.Pos[1] - SettleTemplateY(templateY, wall)
                                  - SettleMaxValue(lifts));
        }

        private static bool SettleRoofMissesWall((double[] Lo, double[] Hi) box,
            (double[] Lo, double[] Hi) other)
        {
            return box.Hi[0] <= other.Lo[0] || other.Hi[0] <= box.Lo[0]
                || box.Hi[2] <= other.Lo[2] || other.Hi[2] <= box.Lo[2];
        }

        private static double SettleMinValue(List<double> values)
        {
            var result = double.PositiveInfinity;
            foreach (var value in values) result = Math.Min(result, value);
            return result;
        }

        private static double SettleMaxValue(List<double> values)
        {
            var result = double.NegativeInfinity;
            foreach (var value in values) result = Math.Max(result, value);
            return result;
        }

        private static double SettleTemplateY(Dictionary<string, double> templateY, RoofPart part)
        {
            double y;
            return templateY.TryGetValue(part.Id, out y) ? y : part.Pos[1];
        }
    }
}
#endif
