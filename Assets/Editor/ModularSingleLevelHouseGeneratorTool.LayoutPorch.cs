#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static bool TryBuildLayoutPorches(LayoutPlan plan, out string error)
        {
            for (var i = 0; i < plan.Porches.Count; i++)
            {
                var porch = plan.Porches[i];
                var level = LayoutLevelAtFloor(plan, porch.FloorY);
                if (level == null)
                {
                    error = "$.exterior.porches[" + i + "].floorY: no level has floorY " + porch.FloorY;
                    return false;
                }

                var deckTop = plan.FoundationTop + porch.FloorY;
                if (!TryFillPorchDeck(plan, porch, deckTop, out error))
                    return false;
                var source = plan.Document.Levels[level.Level];
                var steps = new List<LayoutStep>();
                if (!TryCollectPorchSteps(porch, source, steps, out error))
                    return false;
                var openEdges = OpenPorchEdges(source, porch);
                if (!TryAddPorchSkirt(plan, openEdges, steps, deckTop, out error))
                    return false;
                AddPorchPosts(plan, porch, deckTop);
                AddPorchRails(plan, porch, openEdges, steps, deckTop);
                AddPorchSteps(plan, porch, steps, deckTop);
            }

            error = null;
            return true;
        }

        private static LayoutLevelPlan LayoutLevelAtFloor(LayoutPlan plan, float floorY)
        {
            foreach (var level in plan.Levels)
                if (Math.Abs(level.FloorY - floorY) <= 1e-4f)
                    return level;
            return null;
        }

        private static bool TryFillPorchDeck(
            LayoutPlan plan, LayoutPorch porch, float deckTop, out string error)
        {
            error = null;
            var width = Mathf.RoundToInt((porch.Rect.X1 - porch.Rect.X0) / plan.Grid);
            var depth = Mathf.RoundToInt((porch.Rect.Z1 - porch.Rect.Z0) / plan.Grid);
            var covered = new bool[width, depth];
            for (var z = 0; z < depth; z++)
            for (var x = 0; x < width; x++)
            {
                if (covered[x, z])
                    continue;
                var size = LargestFit(plan.FloorSizes, plan.Grid, width - x, depth - z);
                if (size <= 0f)
                {
                    error = "porch deck cannot be tiled from the declared floor size set";
                    return false;
                }

                Mark(covered, x, z, Mathf.RoundToInt(size / plan.Grid), Mathf.RoundToInt(size / plan.Grid));
                var deckX = porch.Rect.X0 + x * plan.Grid;
                var deckZ = porch.Rect.Z0 + z * plan.Grid;
                var sizeCm = LayoutCm(size);
                AddLayoutPlacement(plan, "Porch/Deck", "deck_w" + sizeCm + "_d" + sizeCm,
                    "Deck_" + F(deckX) + "_" + F(deckZ) + "_" + F(size),
                    new Vector3(deckX + size * 0.5f, deckTop - FloorSlabTopAboveRoot, deckZ + size * 0.5f),
                    Quaternion.identity);
            }

            return true;
        }

        private static bool TryCollectPorchSteps(
            LayoutPorch porch, LayoutLevel source, List<LayoutStep> steps, out string error)
        {
            error = null;
            foreach (var opening in source.Openings)
            {
                if (opening.Kind != "door" && opening.Kind != "front_door")
                    continue;
                if (opening.From != "outside" && opening.To != "outside")
                    continue;
                var edge = PorchEdgeFor(porch, opening);
                if (edge == null || !IsLayoutEdgeOnOutline(source, edge.Value.Axis,
                        edge.Value.Line, edge.Value.Start, edge.Value.End))
                    continue;
                var outer = OppositePorchEdge(porch, edge.Value);
                if (IsLayoutEdgeOnOutline(source, outer.Axis, outer.Line, outer.Start, outer.End))
                {
                    error = "exterior door at " + opening.Axis + "=" + opening.Line +
                            " opens onto a porch side that is against the house";
                    return false;
                }

                steps.Add(new LayoutStep
                {
                    Axis = outer.Axis,
                    Line = outer.Line,
                    Start = opening.Start,
                    End = opening.Start + opening.Width
                });
            }

            return true;
        }

        private static LayoutRectEdge? PorchEdgeFor(LayoutPorch porch, LayoutOpening opening)
        {
            var end = opening.Start + opening.Width;
            foreach (var edge in LayoutEdges(porch.Rect))
                if (edge.Axis == opening.Axis && Math.Abs(edge.Line - opening.Line) <= 1e-4f &&
                    edge.Start <= opening.Start + 1e-4f && edge.End >= end - 1e-4f)
                    return edge;
            return null;
        }

        private static LayoutRectEdge OppositePorchEdge(LayoutPorch porch, LayoutRectEdge edge)
        {
            if (edge.Axis == "x")
                return new LayoutRectEdge("x",
                    Math.Abs(edge.Line - porch.Rect.Z0) < 1e-4f ? porch.Rect.Z1 : porch.Rect.Z0,
                    porch.Rect.X0, porch.Rect.X1);
            return new LayoutRectEdge("z",
                Math.Abs(edge.Line - porch.Rect.X0) < 1e-4f ? porch.Rect.X1 : porch.Rect.X0,
                porch.Rect.Z0, porch.Rect.Z1);
        }

        private static List<LayoutRectEdge> OpenPorchEdges(LayoutLevel level, LayoutPorch porch)
        {
            var open = new List<LayoutRectEdge>();
            foreach (var edge in LayoutEdges(porch.Rect))
                if (!IsLayoutEdgeOnOutline(level, edge.Axis, edge.Line, edge.Start, edge.End))
                    open.Add(edge);
            return open;
        }

        private static bool TryAddPorchSkirt(
            LayoutPlan plan, List<LayoutRectEdge> openEdges, List<LayoutStep> steps,
            float deckTop, out string error)
        {
            foreach (var edge in openEdges)
            {
                var excluded = new List<(float A, float B)>();
                foreach (var step in steps)
                    if (step.Axis == edge.Axis && Math.Abs(step.Line - edge.Line) <= 1e-4f)
                        excluded.Add((step.Start, step.End));
                foreach (var span in SubtractLayoutSpans(edge.Start, edge.End, excluded))
                    if (!TryAddLayoutPlinthRun(plan, "Porch/Skirt", "Foundation", edge.Axis,
                            edge.Line, span.A, span.B, deckTop, out error))
                        return false;
            }

            error = null;
            return true;
        }

        private static void AddPorchPosts(LayoutPlan plan, LayoutPorch porch, float deckTop)
        {
            if (!porch.Posts)
                return;
            var sectionCm = LayoutCm(plan.PostSize);
            var heightCm = LayoutCm(porch.PostHeight);
            var roof = PitchingPorchRoof(plan, porch);
            foreach (var post in porch.PostPositions)
            {
                var postHeightCm = heightCm;
                var underside = roof == null ? float.MaxValue : PorchPostUnderside(plan, roof, post);
                if (underside < float.MaxValue && deckTop + porch.PostHeight > underside)
                    postHeightCm = Mathf.FloorToInt((underside - deckTop) * 100f + 1e-4f);
                AddLayoutPlacement(plan, "Porch/Posts",
                    "post_w" + sectionCm + "_h" + postHeightCm,
                    "Post_" + F(post.X) + "_" + F(post.Z),
                    new Vector3(post.X, deckTop, post.Z), Quaternion.identity);
            }
        }

        /// <summary>
        ///     The porch's own roof, rebuilt from the layout because porches precede roofs.
        ///     Flat or missing roofs return null so the post stays unchanged.
        /// </summary>
        private static LayoutRoof PitchingPorchRoof(LayoutPlan plan, LayoutPorch porch)
        {
            for (var i = 0; i < plan.Document.Roofs.Count; i++)
            {
                var map = plan.Document.Roofs[i];
                var field = "roofs[" + i + "]";
                var overPorch = LayoutOptionalString(map, "overPorch", field);
                var id = LayoutOptionalString(map, "id", field);
                var linked = overPorch != null && overPorch == porch.Id ||
                             porch.RoofId != null && id == porch.RoofId;
                if (!linked)
                    continue;
                try
                {
                    var roof = ReadLayoutRoof(map, i, plan.Grid);
                    if (!TryBuildRoofPlanes(roof, out _) || !TryBuildExpandedRoof(roof, out _))
                        return null;
                    foreach (var plane in roof.Planes)
                        if (plane.Gradient.magnitude > 1e-6f)
                            return roof;
                }
                catch (LayoutException)
                {
                    return null;
                }

                return null;
            }

            return null;
        }

        /// <summary>
        ///     The lowest slab underside over the post's footprint corners; the low eave
        ///     corner governs because the underside falls across the post.
        /// </summary>
        private static float PorchPostUnderside(LayoutPlan plan, LayoutRoof roof, LayoutPost post)
        {
            var half = plan.PostSize * 0.5f;
            var underside = float.MaxValue;
            for (var i = 0; i < 4; i++)
            {
                var corner = new Vector2(
                    post.X + ((i & 1) == 0 ? -half : half),
                    post.Z + ((i & 2) == 0 ? -half : half));
                if (!PlanPointInPolygon(roof.Expanded, corner))
                    continue;
                foreach (var plane in roof.Planes)
                {
                    var slope = plane.Gradient.magnitude;
                    var bottom = plane.Height(corner) + plan.FoundationTop -
                                 plan.RoofThickness * Mathf.Sqrt(1f + slope * slope);
                    underside = Mathf.Min(underside, bottom);
                }
            }

            return underside;
        }

        private static void AddPorchRails(
            LayoutPlan plan, LayoutPorch porch, List<LayoutRectEdge> openEdges,
            List<LayoutStep> steps, float deckTop)
        {
            var heightCm = LayoutCm(plan.PorchRailHeight);
            var half = plan.PostSize * 0.5f;
            foreach (var edge in openEdges)
            {
                var excluded = new List<(float A, float B)>();
                if (porch.Posts)
                    foreach (var post in porch.PostPositions)
                    {
                        var value = edge.Axis == "x" ? post.X : post.Z;
                        var normal = edge.Axis == "x" ? post.Z : post.X;
                        if (Math.Abs(normal - edge.Line) <= 0.011f &&
                            value >= edge.Start - 1e-4f && value <= edge.End + 1e-4f)
                            excluded.Add((value - half, value + half));
                    }

                foreach (var step in steps)
                    if (step.Axis == edge.Axis && Math.Abs(step.Line - edge.Line) <= 1e-4f)
                        excluded.Add((step.Start, step.End));
                foreach (var span in SubtractLayoutSpans(edge.Start, edge.End, excluded))
                {
                    var lengthCm = LayoutCm(span.B - span.A);
                    if (lengthCm <= 0)
                        continue;
                    AddLayoutRailRun(plan, "Porch/Rails",
                        "Rail_Porch_" + edge.Axis + "_" + F(edge.Line), edge.Axis, edge.Line,
                        span.A, span.B, deckTop, heightCm);
                }
            }
        }

        /// <summary>
        ///     A rail run from the shared trim lengths. The open span is exact, so an off-module
        ///     remainder is one piece of its own rather than the trims' overlapping end snap.
        /// </summary>
        private static void AddLayoutRailRun(
            LayoutPlan plan, string group, string namePrefix, string axis, float line, float start,
            float end, float bottomY, int heightCm, bool allowOverhang = false)
        {
            var length = end - start;
            if (length <= 0.005f)
                return;
            if (allowOverhang)
            {
                var module = 0f;
                foreach (var size in plan.TrimLengths)
                    if (size >= length - 0.005f && (module <= 0f || size < module))
                        module = size;
                if (module > 0f && (module - length) * 0.5f <= plan.TrimMinPiece)
                {
                    AddLayoutRailPiece(plan, group, namePrefix, axis, line,
                        start - (module - length) * 0.5f, module, bottomY, heightCm);
                    return;
                }
            }

            var remaining = length;
            var cursor = start;
            foreach (var size in plan.TrimLengths)
            {
                while (remaining >= size - 0.005f)
                {
                    AddLayoutRailPiece(plan, group, namePrefix, axis, line, cursor, size, bottomY,
                        heightCm);
                    cursor += size;
                    remaining -= size;
                }
            }

            if (remaining > 0.005f)
                AddLayoutRailPiece(plan, group, namePrefix, axis, line, cursor, remaining, bottomY,
                    heightCm);
        }

        private static void AddLayoutRailPiece(
            LayoutPlan plan, string group, string namePrefix, string axis, float line, float start,
            float length, float bottomY, int heightCm)
        {
            var middle = start + length * 0.5f;
            var position = axis == "x"
                ? new Vector3(middle, bottomY, line)
                : new Vector3(line, bottomY, middle);
            AddLayoutPlacement(plan, group, "rail_w" + LayoutCm(length) + "_h" + heightCm,
                namePrefix + "_" + F(start), position, LayoutAxisRotation(axis));
        }

        private static void AddPorchSteps(
            LayoutPlan plan, LayoutPorch porch, List<LayoutStep> steps, float deckTop)
        {
            var maxRiser = plan.MaxRiser > 0.01f ? plan.MaxRiser : 0.18f;
            var risers = Mathf.Max(1, Mathf.CeilToInt(plan.FoundationTop / maxRiser - 1e-4f));
            foreach (var step in steps)
            {
                var widthCm = LayoutCm(step.End - step.Start);
                var mid = (step.Start + step.End) * 0.5f;
                var outward = step.Axis == "x"
                    ? step.Line - (porch.Rect.Z0 + porch.Rect.Z1) * 0.5f
                    : step.Line - (porch.Rect.X0 + porch.Rect.X1) * 0.5f;
                var rotation = StepRotation(step.Axis, outward);
                var position = step.Axis == "x"
                    ? new Vector3(mid, deckTop, step.Line)
                    : new Vector3(step.Line, deckTop, mid);
                AddLayoutPlacement(plan, "Porch/Steps",
                    "steps_w" + widthCm + "_r" + risers,
                    "Steps_" + step.Axis + "_" + F(step.Line) + "_" + F(step.Start),
                    position, rotation);
            }
        }

        /// <summary>Local +Z is the descending direction; yaw turns it away from the porch.</summary>
        private static Quaternion StepRotation(string axis, float outward)
        {
            if (axis == "x")
                return outward > 0f ? Quaternion.identity : Quaternion.Euler(0f, 180f, 0f);
            return outward > 0f ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.Euler(0f, -90f, 0f);
        }
    }
}
#endif
