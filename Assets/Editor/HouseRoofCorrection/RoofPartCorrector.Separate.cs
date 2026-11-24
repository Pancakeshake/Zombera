#if UNITY_EDITOR
// Wall and ridge separation: _separate_wall, _trim_wall, _separate_ridge.
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    internal static partial class RoofPartCorrector
    {
        private static void SeparateWall(List<string> cluster,
            Dictionary<string, List<RoofPart>> groups, List<RoofPart> supports)
        {
            var surfaces = new List<RoofPart>();
            foreach (var key in cluster)
                foreach (var part in groups[key])
                    if (ROOF_SURFACE.Contains(part.Family ?? "")) surfaces.Add(part);

            var walls = new List<RoofPart>();
            foreach (var part in supports)
                if ((part.Family ?? "") == "wall_ext" && RoofId(part) == null) walls.Add(part);

            var centre = PlanCentre(surfaces);
            if (centre == null) return;

            foreach (var surface in surfaces)
            {
                var corners = Obb(surface).Corners;
                var top = corners[0][1];
                for (var c = 1; c < corners.Length; c++) top = Math.Max(top, corners[c][1]);
                foreach (var wall in walls)
                {
                    if (WorldBox(wall).Hi[1] - top <= ROOF_SIT_TOL) continue;
                    if (SatDepth(surface, wall) <= ROOF_CLEARANCE) continue;
                    var normal = WallNormal(wall, centre);
                    if (normal != null) TrimWall(surface, wall, normal);
                }
            }
        }

        private static void TrimWall(RoofPart part, RoofPart wall, double[] normal)
        {
            var overlap = AxisOverlap(part, wall, normal);
            if (overlap <= ROOF_CLEARANCE) return;

            var size = part.Box.Size;
            var pivot = part.Box.Pivot;
            var axes = Obb(part).Axes;

            var index = 0;
            var best = size[0] * Math.Abs(axes[0][0] * normal[0]
                + axes[0][1] * normal[1] + axes[0][2] * normal[2]);
            for (var i = 1; i < 3; i++)
            {
                var key = size[i] * Math.Abs(axes[i][0] * normal[0]
                    + axes[i][1] * normal[1] + axes[i][2] * normal[2]);
                if (key > best)
                {
                    index = i;
                    best = key;
                }
            }

            var axis = axes[index];
            var along = axis[0] * normal[0] + axis[1] * normal[1] + axis[2] * normal[2];
            if (Math.Abs(along) <= 1e-9) return;

            var lo = -pivot[index];
            var hi = size[index] - pivot[index];
            var length = hi - lo;
            var cut = (overlap + ROOF_CLEARANCE) / Math.Abs(along);
            if (cut >= length) return;

            var scale = (length - cut) / length;
            var shift = along > 0.0 ? lo + cut - lo * scale : lo - lo * scale;

            part.Scale[index] *= scale;
            part.Box.Size[index] = size[index] * scale;
            part.Box.Pivot[index] = pivot[index] * scale;

            for (var i = 0; i < 3; i++) part.Pos[i] += axis[i] * shift;

            if (part.Bounds != null)
            {
                var corners = Obb(part).Corners;
                var bounds = new double[6];
                for (var i = 0; i < 3; i++)
                {
                    var min = corners[0][i];
                    for (var c = 1; c < corners.Length; c++) min = Math.Min(min, corners[c][i]);
                    bounds[i] = min;
                }
                for (var i = 0; i < 3; i++)
                {
                    var max = corners[0][i];
                    for (var c = 1; c < corners.Length; c++) max = Math.Max(max, corners[c][i]);
                    bounds[i + 3] = max;
                }
                part.Bounds = bounds;
            }
        }

        private static void SeparateRidge(List<string> cluster, Dictionary<string, List<RoofPart>> groups)
        {
            var surfaces = new List<RoofPart>();
            var ridges = new List<RoofPart>();
            foreach (var key in cluster)
                foreach (var part in groups[key])
                {
                    var family = part.Family ?? "";
                    if (ROOF_SURFACE.Contains(family)) surfaces.Add(part);
                    if (family == "roof_ridge") ridges.Add(part);
                }

            var centre = PlanCentre(surfaces);
            if (centre == null) return;

            foreach (var key in cluster)
                foreach (var part in groups[key])
                {
                    if ((part.Family ?? "") != "roof_barge") continue;

                    var axis = OutwardAxis(part, centre);
                    if (axis == null) continue;

                    var hits = new List<RoofPart>();
                    foreach (var ridge in ridges)
                        if (SatDepth(part, ridge) > ROOF_CLEARANCE) hits.Add(ridge);
                    if (hits.Count == 0) continue;

                    var overlap = double.NegativeInfinity;
                    foreach (var ridge in hits)
                        overlap = Math.Max(overlap, AxisOverlap(part, ridge, axis));

                    var panels = new List<BuildingBox>(surfaces.Count);
                    foreach (var surface in surfaces)
                    {
                        var (lo, hi) = WorldBox(surface);
                        panels.Add(new BuildingBox { Part = surface, Lo = lo, Hi = hi });
                    }

                    if (overlap > ROOF_CLEARANCE
                        && !Buries(part, axis, overlap + ROOF_CLEARANCE, panels))
                        Shift(part, axis, overlap + ROOF_CLEARANCE);
                }
        }
    }
}
#endif
