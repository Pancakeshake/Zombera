#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static bool TryBuildRoofPanels(LayoutPlan plan, out string error)
        {
            error = null;
            foreach (var roof in plan.Roofs)
            {
                if (!roof.Built)
                    continue;
                if (TryTilesForRoof(plan, roof, out var reason))
                    continue;
                roof.Built = false;
                roof.FailReason = reason;
                plan.NotPlacedRoofs.RemoveAll(item => item.StartsWith("roof " + roof.Id + ":", StringComparison.Ordinal));
                plan.NotPlacedRoofs.Add("roof " + roof.Id + ": " + reason);
            }

            return true;
        }

        private static bool TryTilesForRoof(LayoutPlan plan, LayoutRoof roof, out string reason)
        {
            reason = null;
            var triangles = RoofTriangulate(roof.Expanded);
            if (triangles.Count == 0)
            {
                reason = "expanded outline could not be triangulated";
                return false;
            }

            var facets = new List<List<List<Vector2>>>(roof.Planes.Count);
            for (var i = 0; i < roof.Planes.Count; i++)
                facets.Add(RoofFacetPolygons(roof, i, triangles));
            var local = new RoofLocalFrame[roof.Planes.Count];
            for (var i = 0; i < roof.Planes.Count; i++)
                local[i] = RoofFrame(roof.Planes[i]);

            var whole = new List<HashSet<(int Ls, int Lt)>>(roof.Planes.Count);
            for (var i = 0; i < roof.Planes.Count; i++)
                whole.Add(new HashSet<(int Ls, int Lt)>());
            var cuts = new List<RoofCutPiece>();
            if (!CollectRoofCells(plan, roof, facets, local, whole, cuts, out reason))
                return false;
            EmitRoofCuts(plan, roof, local, cuts, out var placements);

            var sizes = RoofPanelSizePairs(plan);
            for (var i = 0; i < roof.Planes.Count; i++)
                if (!MergeRoofCells(plan, roof, i, local[i], whole[i], sizes, placements, out reason))
                    return false;
            if (placements.Count == 0)
            {
                reason = "roof has no tiled area";
                return false;
            }

            foreach (var placement in placements)
                plan.ShellPieces.Add(placement);
            return true;
        }

        private readonly struct RoofLocalFrame
        {
            internal readonly Vector2 Eave;
            internal readonly Vector2 Up;
            internal readonly float Yaw;
            internal readonly float Slope;

            internal RoofLocalFrame(Vector2 eave, Vector2 up, float yaw, float slope)
            {
                Eave = eave;
                Up = up;
                Yaw = yaw;
                Slope = slope;
            }
        }

        private static RoofLocalFrame RoofFrame(LayoutRoofPlane plane)
        {
            var slope = plane.Gradient.magnitude;
            // A flat roof has no gradient to orient the cell frame; keep +x along the eave.
            var up = slope < 1e-6f ? new Vector2(0f, 1f) : PlanNormalize(plane.Gradient);
            var eave = new Vector2(up.y, -up.x);
            var yaw = Mathf.Atan2(up.x, up.y) * Mathf.Rad2Deg;
            return new RoofLocalFrame(eave, up, yaw, slope);
        }

        /// <summary>Plan depth measured along the slope, i.e. the slab length up the roof.</summary>
        private static float RoofSlopeLength(float planDepth, float slope) =>
            planDepth * Mathf.Sqrt(1f + slope * slope);

        /// <summary>Local x along the eave, local z up the slope; positive tilt lifts +z.</summary>
        private static Quaternion RoofSlabRotation(float yaw, float slope) =>
            Quaternion.Euler(0f, yaw, 0f) *
            Quaternion.Euler(-Mathf.Atan(slope) * Mathf.Rad2Deg, 0f, 0f);

        private static Vector3 RoofEaveDirection(RoofLocalFrame frame) =>
            new(frame.Eave.x, 0f, frame.Eave.y);

        private static bool CollectRoofCells(
            LayoutPlan plan, LayoutRoof roof, List<List<List<Vector2>>> facets,
            RoofLocalFrame[] local, List<HashSet<(int Ls, int Lt)>> whole,
            List<RoofCutPiece> cuts, out string reason)
        {
            reason = null;
            var minX = float.MaxValue;
            var minZ = float.MaxValue;
            var maxX = float.MinValue;
            var maxZ = float.MinValue;
            foreach (var point in roof.Expanded)
            {
                minX = Mathf.Min(minX, point.x);
                minZ = Mathf.Min(minZ, point.y);
                maxX = Mathf.Max(maxX, point.x);
                maxZ = Mathf.Max(maxZ, point.y);
            }

            var ix0 = Mathf.FloorToInt(minX / plan.Grid);
            var iz0 = Mathf.FloorToInt(minZ / plan.Grid);
            var ix1 = Mathf.CeilToInt(maxX / plan.Grid);
            var iz1 = Mathf.CeilToInt(maxZ / plan.Grid);
            var cellArea = plan.Grid * plan.Grid;
            // A cell split by a triangulation diagonal can leave a sub-square-centimetre float sliver;
            // 1e-4 m2 is one square centimetre, the id resolution, and is still one slab.
            var wholeTolerance = 1e-4f;
            for (var ix = ix0; ix < ix1; ix++)
            for (var iz = iz0; iz < iz1; iz++)
            {
                var cell = RoofCellSquare(plan.Grid, ix, iz);
                for (var plane = 0; plane < facets.Count; plane++)
                {
                    var covered = 0f;
                    var pieces = new List<List<Vector2>>();
                    foreach (var facet in facets[plane])
                    {
                        var part = RoofClipConvex(cell, facet);
                        var area = RoofCoveredArea(part);
                        if (area <= 1e-7f)
                            continue;
                        covered += area;
                        pieces.Add(part);
                    }

                    CellLocal(ix, iz, local[plane].Eave, local[plane].Up, plan.Grid,
                        out var ls, out var lt);
                    if (covered >= cellArea - wholeTolerance)
                    {
                        whole[plane].Add((ls, lt));
                        continue;
                    }

                    foreach (var part in pieces)
                        cuts.Add(new RoofCutPiece
                        {
                            Plane = plane,
                            Ls = ls,
                            Lt = lt,
                            Polygon = part
                        });
                }
            }

            return true;
        }

        /// <summary>Area at the kit's 1 cm resolution, so a clipped full cell stays a full cell.</summary>
        private static float RoofCoveredArea(List<Vector2> polygon)
        {
            if (polygon == null || polygon.Count < 3)
                return 0f;
            var sum = 0f;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                var ax = LayoutCm(a.x) / 100f;
                var az = LayoutCm(a.y) / 100f;
                var bx = LayoutCm(b.x) / 100f;
                var bz = LayoutCm(b.y) / 100f;
                sum += ax * bz - bx * az;
            }

            return Mathf.Abs(sum) * 0.5f;
        }

        private static void AddRoofCut(
            LayoutPlan plan, LayoutRoof roof, int plane, RoofLocalFrame frame, int ls, int lt,
            List<Vector2> polygon, List<LayoutKitPlacement> placements)
        {
            var s0 = ls * plan.Grid;
            var t0 = lt * plan.Grid;
            var local = new List<Vector2>(polygon.Count);
            foreach (var point in polygon)
                local.Add(new Vector2(PlanDot(point, frame.Eave) - s0,
                    PlanDot(point, frame.Up) - t0));
            if (!RoofCanonicalClip(local, frame.Slope < 1e-6f, out var clip, out var quarter,
                    out var offset, out var origin))
                return;

            var factor = Mathf.Sqrt(1f + frame.Slope * frame.Slope);
            var slabClip = new List<Vector2>(clip.Count);
            foreach (var point in clip)
                slabClip.Add(new Vector2(point.x, point.y * factor));

            var planOrigin = frame.Eave * (s0 + origin.x + offset.x) +
                             frame.Up * (t0 + origin.y + offset.y);
            var height = roof.Planes[plane].Height(planOrigin) + plan.FoundationTop;
            var position = new Vector3(planOrigin.x, height, planOrigin.y);
            var extent = RoofClipMax(clip);
            var width = extent.x;
            var depth = extent.y;
            var rotation = RoofSlabRotation(frame.Yaw, frame.Slope);
            if (quarter != 0)
                rotation *= Quaternion.Euler(0f, -90f * quarter, 0f);
            var key = RoofClipKey(roof, clip);
            placements.Add(new LayoutKitPlacement
            {
                Group = "Roofs/" + roof.Id + "/Cuts",
                Key = key,
                Name = "RoofCut_" + key + "_" + F(position.x) + "_" + F(position.z),
                Position = position,
                Rotation = rotation,
                Clip = slabClip,
                HasBox = true,
                BoxSize = new Vector3(width, plan.RoofThickness,
                    RoofSlopeLength(depth, frame.Slope)),
                BoxPivot = new Vector3(0f, plan.RoofThickness, 0f),
                HasRoof = true,
                PitchRise = roof.PitchRise,
                PitchRun = roof.PitchRun,
                LowEdgeA = position,
                LowEdgeB = position + rotation * Vector3.right * width
            });
        }

        private static bool MergeRoofCells(
            LayoutPlan plan, LayoutRoof roof, int plane, RoofLocalFrame frame,
            HashSet<(int Ls, int Lt)> whole, List<(float W, float D, int Wc, int Dc)> sizes,
            List<LayoutKitPlacement> placements, out string reason)
        {
            reason = null;
            var cells = new List<(int Ls, int Lt)>(whole);
            cells.Sort((a, b) => a.Lt != b.Lt ? a.Lt.CompareTo(b.Lt) : a.Ls.CompareTo(b.Ls));
            var used = new HashSet<(int Ls, int Lt)>();
            foreach (var cell in cells)
            {
                if (used.Contains(cell))
                    continue;
                var placed = false;
                foreach (var size in sizes)
                {
                    if (!RoofPanelFits(cell, size, whole, used))
                        continue;
                    MarkRoofPanel(cell, size, used);
                    AddRoofPanel(plan, roof, plane, frame, cell.Ls, cell.Lt, size, placements);
                    placed = true;
                    break;
                }

                if (!placed)
                {
                    reason = "a whole cell cannot be tiled from LayoutRoofPanelSizes";
                    return false;
                }
            }

            return true;
        }

        private static bool RoofPanelFits(
            (int Ls, int Lt) origin, (float W, float D, int Wc, int Dc) size,
            HashSet<(int Ls, int Lt)> whole, HashSet<(int Ls, int Lt)> used)
        {
            for (var i = 0; i < size.Wc; i++)
            for (var j = 0; j < size.Dc; j++)
            {
                var key = (origin.Ls + i, origin.Lt + j);
                if (!whole.Contains(key) || used.Contains(key))
                    return false;
            }

            return true;
        }

        private static void MarkRoofPanel(
            (int Ls, int Lt) origin, (float W, float D, int Wc, int Dc) size,
            HashSet<(int Ls, int Lt)> used)
        {
            for (var i = 0; i < size.Wc; i++)
            for (var j = 0; j < size.Dc; j++)
                used.Add((origin.Ls + i, origin.Lt + j));
        }

        private static void AddRoofPanel(
            LayoutPlan plan, LayoutRoof roof, int plane, RoofLocalFrame frame, int ls, int lt,
            (float W, float D, int Wc, int Dc) size, List<LayoutKitPlacement> placements)
        {
            var origin = frame.Eave * (ls * plan.Grid) + frame.Up * (lt * plan.Grid);
            var height = roof.Planes[plane].Height(origin) + plan.FoundationTop;
            var position = new Vector3(origin.x, height, origin.y);
            var rotation = RoofSlabRotation(frame.Yaw, frame.Slope);
            var width = size.W;
            var depth = size.D;
            if (frame.Slope < 1e-6f && width < depth)
            {
                // A flat panel is named long side first; the turn keeps the same footprint.
                rotation *= Quaternion.Euler(0f, -90f, 0f);
                position += new Vector3(frame.Eave.x * width, 0f, frame.Eave.y * width);
                width = size.D;
                depth = size.W;
            }

            var key = "roof_panel_w" + LayoutCm(width) + "_d" + LayoutCm(depth) + "_p" +
                      RoofPitchKey(roof);
            placements.Add(new LayoutKitPlacement
            {
                Group = "Roofs/" + roof.Id + "/Panels",
                Key = key,
                Name = "RoofPanel_" + key + "_" + F(origin.x) + "_" + F(origin.y),
                Position = position,
                Rotation = rotation,
                HasBox = true,
                BoxSize = new Vector3(width, plan.RoofThickness,
                    RoofSlopeLength(depth, frame.Slope)),
                BoxPivot = new Vector3(0f, plan.RoofThickness, 0f),
                HasRoof = true,
                PitchRise = roof.PitchRise,
                PitchRun = roof.PitchRun,
                LowEdgeA = position,
                LowEdgeB = position + rotation * Vector3.right * width
            });
        }

        private static List<(float W, float D, int Wc, int Dc)> RoofPanelSizePairs(LayoutPlan plan)
        {
            var pairs = new List<(float W, float D, int Wc, int Dc)>();
            foreach (var width in plan.RoofPanelSizes)
            foreach (var depth in plan.RoofPanelSizes)
            {
                var wc = Mathf.RoundToInt(width / plan.Grid);
                var dc = Mathf.RoundToInt(depth / plan.Grid);
                if (wc >= 1 && dc >= 1)
                    pairs.Add((width, depth, wc, dc));
            }

            pairs.Sort((a, b) =>
            {
                var area = (b.W * b.D).CompareTo(a.W * a.D);
                if (area != 0)
                    return area;
                var width = b.W.CompareTo(a.W);
                return width != 0 ? width : b.D.CompareTo(a.D);
            });
            return pairs;
        }

    }
}
#endif
