#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        // The fixed fascia section: its top is flush with the slab top and its height follows the
        // default slab thickness. A canopy that overrides thickness keeps this authored section.
        private const float CanopyFasciaHeight = 0.3f;

        internal sealed class LayoutCanopy
        {
            internal string Id;
            internal LayoutRect Rect;
            internal float LevelY;
            internal float Height;
            internal float Thickness;
            internal bool Posts;
            internal readonly List<LayoutPost> PostPositions = new();
            internal readonly List<LayoutRectEdge> Attached = new();
        }

        private static bool TryReadCanopies(
            LayoutDocument document, LayoutPlan plan, out string error)
        {
            error = null;
            var canopies = LayoutOptionalArray(document.Exterior, "canopies", "$.exterior");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < canopies.Count; i++)
            {
                var field = "$.exterior.canopies[" + i + "]";
                try
                {
                    var canopy = ReadCanopy(canopies[i], field, document, plan);
                    if (!ids.Add(canopy.Id))
                        throw new LayoutException(field + ".id",
                            "duplicate canopy id '" + canopy.Id + "'");
                    plan.Canopies.Add(canopy);
                }
                catch (LayoutException ex)
                {
                    error = ex.Field + ": " + ex.Message;
                    return false;
                }
            }

            return true;
        }

        private static LayoutCanopy ReadCanopy(
            object node, string field, LayoutDocument document, LayoutPlan plan)
        {
            var map = LayoutObject(node, field);
            var canopy = new LayoutCanopy
            {
                Id = LayoutString(map, "id", field),
                Rect = LayoutRectAt(map, "rect", field, plan.Grid),
                LevelY = LayoutOptionalNumber(map, "levelY", field) ?? 0f,
                Height = LayoutFloat(map, "height", field),
                Thickness = LayoutOptionalNumber(map, "thickness", field) ?? plan.CanopyThickness,
                Posts = ReadCanopyPostsFlag(map, field)
            };
            if (canopy.Height <= 0f)
                throw new LayoutException(field + ".height", "must be positive");
            if (canopy.Thickness <= 0f)
                throw new LayoutException(field + ".thickness", "must be positive");
            var level = LayoutDocumentLevelAtFloor(document, canopy.LevelY);
            if (level == null)
                throw new LayoutException(field + ".levelY",
                    "no level has floorY " + canopy.LevelY);
            ReadCanopyPostPositions(map, field, plan.Grid, canopy);
            foreach (var edge in LayoutEdges(canopy.Rect))
                if (IsLayoutEdgeOnOutline(level, edge.Axis, edge.Line, edge.Start, edge.End))
                    canopy.Attached.Add(edge);
            if (canopy.Attached.Count == 0 && !canopy.Posts)
                throw new LayoutException(field, "a free-standing canopy needs posts");
            return canopy;
        }

        private static bool ReadCanopyPostsFlag(Dictionary<string, object> map, string field)
        {
            if (!map.TryGetValue("posts", out var value) || value == null)
                return false;
            if (value is bool enabled)
                return enabled;
            throw new LayoutException(field + ".posts", "must be true or false");
        }

        private static void ReadCanopyPostPositions(
            Dictionary<string, object> map, string field, float grid, LayoutCanopy canopy)
        {
            var positions = LayoutOptionalArray(map, "postPositions", field);
            for (var i = 0; i < positions.Count; i++)
            {
                var pointField = field + ".postPositions[" + i + "]";
                var point = LayoutPointOf(positions[i], pointField);
                CheckGrid(point.X, pointField + ".x", grid);
                CheckGrid(point.Z, pointField + ".z", grid);
                if (!OnCanopyBoundary(canopy.Rect, point.X, point.Z))
                    throw new LayoutException(pointField, "must lie on the rect boundary");
                canopy.PostPositions.Add(new LayoutPost { X = point.X, Z = point.Z });
            }
        }

        private static bool OnCanopyBoundary(LayoutRect rect, float x, float z)
        {
            var onX = (Math.Abs(x - rect.X0) < 1e-4f || Math.Abs(x - rect.X1) < 1e-4f) &&
                      z >= rect.Z0 - 1e-4f && z <= rect.Z1 + 1e-4f;
            var onZ = (Math.Abs(z - rect.Z0) < 1e-4f || Math.Abs(z - rect.Z1) < 1e-4f) &&
                      x >= rect.X0 - 1e-4f && x <= rect.X1 + 1e-4f;
            return onX || onZ;
        }

        private static LayoutLevel LayoutDocumentLevelAtFloor(LayoutDocument document, float floorY)
        {
            foreach (var level in document.Levels)
                if (Math.Abs(level.FloorY - floorY) <= 1e-4f)
                    return level;
            return null;
        }

        private static bool TryBuildLayoutCanopies(LayoutPlan plan, out string error)
        {
            error = null;
            for (var i = 0; i < plan.Canopies.Count; i++)
            {
                var canopy = plan.Canopies[i];
                if (LayoutLevelAtFloor(plan, canopy.LevelY) == null)
                {
                    error = "$.exterior.canopies[" + i + "].levelY: no level has floorY " +
                            canopy.LevelY;
                    return false;
                }

                var slab = CanopySlabRect(canopy);
                var slabTop = plan.FoundationTop + canopy.LevelY + canopy.Height + canopy.Thickness;
                if (!TryFillCanopyDeck(plan, canopy, i, slab, slabTop, out error))
                    return false;
                AddCanopyFascia(plan, canopy, slab, slabTop);
                AddCanopyPosts(plan, canopy);
            }

            return true;
        }

        /// <summary>
        ///     The wall is centred on the outline, so the canopy stops at its outer face: the attached
        ///     rect edge moves half a wall thickness away from the wall line.
        /// </summary>
        private static LayoutRect CanopySlabRect(LayoutCanopy canopy)
        {
            var x0 = canopy.Rect.X0;
            var z0 = canopy.Rect.Z0;
            var x1 = canopy.Rect.X1;
            var z1 = canopy.Rect.Z1;
            var half = WallThickness * 0.5f;
            foreach (var edge in canopy.Attached)
            {
                if (edge.Axis == "x" &&
                    Math.Abs(edge.Line - canopy.Rect.Z0) < 1e-4f)
                    z0 += half;
                else if (edge.Axis == "x" &&
                         Math.Abs(edge.Line - canopy.Rect.Z1) < 1e-4f)
                    z1 -= half;
                else if (Math.Abs(edge.Line - canopy.Rect.X0) < 1e-4f)
                    x0 += half;
                else
                    x1 -= half;
            }

            return new LayoutRect(x0, z0, x1, z1);
        }

        private readonly struct CanopyTile
        {
            internal readonly float X0;
            internal readonly float Z0;
            internal readonly float X1;
            internal readonly float Z1;

            internal CanopyTile(float x0, float z0, float x1, float z1)
            {
                X0 = x0;
                Z0 = z0;
                X1 = x1;
                Z1 = z1;
            }
        }

        private static bool TryFillCanopyDeck(
            LayoutPlan plan, LayoutCanopy canopy, int index, LayoutRect slab, float slabTop,
            out string error)
        {
            error = null;
            var width = Mathf.RoundToInt((canopy.Rect.X1 - canopy.Rect.X0) / plan.Grid);
            var depth = Mathf.RoundToInt((canopy.Rect.Z1 - canopy.Rect.Z0) / plan.Grid);
            var covered = new bool[width, depth];
            var tiles = new List<CanopyTile>(width * depth);
            for (var z = 0; z < depth; z++)
            for (var x = 0; x < width; x++)
            {
                if (covered[x, z])
                    continue;
                var size = LargestFit(plan.WallWidths, plan.Grid, width - x, depth - z);
                if (size <= 0f)
                {
                    error = "$.exterior.canopies[" + index +
                            "].rect: the deck cannot be tiled from the wall width set";
                    return false;
                }

                var cells = Mathf.RoundToInt(size / plan.Grid);
                Mark(covered, x, z, cells, cells);
                var tileX = canopy.Rect.X0 + x * plan.Grid;
                var tileZ = canopy.Rect.Z0 + z * plan.Grid;
                tiles.Add(new CanopyTile(tileX, tileZ, tileX + size, tileZ + size));
            }

            ReflowCanopyAttachedRow(canopy, slab, tiles);
            foreach (var tile in tiles)
                AddCanopyDeckPiece(plan, canopy, Mathf.Max(tile.X0, slab.X0),
                    Mathf.Max(tile.Z0, slab.Z0), Mathf.Min(tile.X1, slab.X1),
                    Mathf.Min(tile.Z1, slab.Z1), slabTop);
            return true;
        }

        /// <summary>
        ///     The attached row is clipped by half a wall; its columns are widened to the tile columns
        ///     of the row beside it so the clipped pieces keep the neighbouring row's widths.
        /// </summary>
        private static void ReflowCanopyAttachedRow(
            LayoutCanopy canopy, LayoutRect slab, List<CanopyTile> tiles)
        {
            if (canopy.Attached.Count != 1)
                return;
            var edge = canopy.Attached[0];
            var horizontal = edge.Axis == "x";
            var high = horizontal
                ? Math.Abs(edge.Line - canopy.Rect.Z1) < 1e-4f
                : Math.Abs(edge.Line - canopy.Rect.X1) < 1e-4f;
            var row = new List<CanopyTile>();
            var beside = new List<CanopyTile>();
            foreach (var tile in tiles)
                if (IsAttachedRowTile(tile, canopy.Rect, horizontal, high))
                    row.Add(tile);
                else
                    beside.Add(tile);
            if (row.Count == 0 || beside.Count == 0)
                return;

            var replaced = new List<CanopyTile>(tiles.Count);
            var used = new bool[row.Count];
            foreach (var source in beside)
            {
                var span = Span(source, horizontal);
                if (!TryRowRange(row, used, horizontal, span, out var normalLow,
                        out var normalHigh))
                    continue;
                for (var i = 0; i < row.Count; i++)
                    if (!used[i] && Overlaps(Span(row[i], horizontal), span))
                        used[i] = true;
                replaced.Add(horizontal
                    ? new CanopyTile(span.Item1, normalLow, span.Item2, normalHigh)
                    : new CanopyTile(normalLow, span.Item1, normalHigh, span.Item2));
            }

            for (var i = 0; i < row.Count; i++)
                if (!used[i])
                    replaced.Add(row[i]);
            tiles.Clear();
            tiles.AddRange(replaced);
            tiles.AddRange(beside);
        }

        private static bool IsAttachedRowTile(
            CanopyTile tile, LayoutRect rect, bool horizontal, bool high)
        {
            if (horizontal)
                return high
                    ? Math.Abs(tile.Z1 - rect.Z1) < 1e-4f
                    : Math.Abs(tile.Z0 - rect.Z0) < 1e-4f;
            return high
                ? Math.Abs(tile.X1 - rect.X1) < 1e-4f
                : Math.Abs(tile.X0 - rect.X0) < 1e-4f;
        }

        private static (float, float) Span(CanopyTile tile, bool horizontal) =>
            horizontal ? (tile.X0, tile.X1) : (tile.Z0, tile.Z1);

        private static (float, float) RowRange(CanopyTile tile, bool horizontal) =>
            horizontal ? (tile.Z0, tile.Z1) : (tile.X0, tile.X1);

        private static bool Overlaps((float, float) a, (float, float) b) =>
            Mathf.Min(a.Item2, b.Item2) > Mathf.Max(a.Item1, b.Item1) + 1e-4f;

        private static bool TryRowRange(
            List<CanopyTile> row, bool[] used, bool horizontal, (float, float) span,
            out float low, out float high)
        {
            low = float.MaxValue;
            high = float.MinValue;
            for (var i = 0; i < row.Count; i++)
            {
                if (used[i] || !Overlaps(Span(row[i], horizontal), span))
                    continue;
                var value = RowRange(row[i], horizontal);
                low = Mathf.Min(low, value.Item1);
                high = Mathf.Max(high, value.Item2);
            }

            return high > low;
        }

        private static void AddCanopyDeckPiece(
            LayoutPlan plan, LayoutCanopy canopy, float x0, float z0, float x1, float z1,
            float slabTop)
        {
            var width = x1 - x0;
            var depth = z1 - z0;
            if (width <= 0.005f || depth <= 0.005f)
                return;
            // The attached edge is clipped by half a wall, so a module tile is named at its
            // module size and scaled down to the clipped one; the outer edge stays put.
            var moduleWidth = LayoutModule(width);
            var moduleDepth = LayoutModule(depth);
            var thicknessCm = LayoutCm(canopy.Thickness);
            plan.ShellPieces.Add(new LayoutKitPlacement
            {
                Group = "Canopy/" + canopy.Id + "/Deck",
                Key = "canopy_w" + LayoutCm(moduleWidth) + "_d" + LayoutCm(moduleDepth) +
                      "_t" + thicknessCm,
                Name = "CanopySlab_" + canopy.Id + "_" + F(x0) + "_" + F(z0),
                Position = new Vector3((x0 + x1) * 0.5f, slabTop - canopy.Thickness,
                    (z0 + z1) * 0.5f),
                Rotation = Quaternion.identity,
                HasBox = true,
                BoxSize = new Vector3(width, canopy.Thickness, depth),
                BoxPivot = new Vector3(width * 0.5f, 0f, depth * 0.5f),
                Scale = new Vector3(width / moduleWidth, 1f, depth / moduleDepth)
            });
        }

        private static float LayoutModule(float metres) =>
            Mathf.CeilToInt(metres / 0.5f - 1e-4f) * 0.5f;

        private static void AddCanopyFascia(LayoutPlan plan, LayoutCanopy canopy, LayoutRect slab,
            float slabTop)
        {
            foreach (var edge in LayoutEdges(slab))
                if (!IsCanopyAttachedEdge(canopy, edge))
                    AddCanopyFasciaRun(plan, canopy, edge, slabTop);
        }

        private static bool IsCanopyAttachedEdge(LayoutCanopy canopy, LayoutRectEdge edge)
        {
            foreach (var attached in canopy.Attached)
                if (attached.Axis == edge.Axis &&
                    Math.Abs(attached.Line - edge.Line) <= WallThickness * 0.5f + 1e-4f)
                    return true;
            return false;
        }

        /// <summary>GO6b trim rules: greedy standard lengths; a remainder snaps to the smallest
        /// standard piece, flush with the run end and over the previous piece.</summary>
        private static void AddCanopyFasciaRun(
            LayoutPlan plan, LayoutCanopy canopy, LayoutRectEdge edge, float slabTop)
        {
            var length = edge.End - edge.Start;
            if (length < 0.005f)
                return;
            var smallest = plan.TrimLengths[plan.TrimLengths.Length - 1];
            if (length < smallest)
            {
                var overhang = (smallest - length) * 0.5f;
                if (overhang <= plan.TrimMinPiece)
                    AddCanopyFasciaPiece(plan, canopy, edge, slabTop, -overhang, smallest);
                else
                    AddCanopyFasciaPiece(plan, canopy, edge, slabTop, 0f, length);
                return;
            }

            var cursor = 0f;
            foreach (var size in plan.TrimLengths)
                while (length - cursor >= size - 0.005f)
                {
                    AddCanopyFasciaPiece(plan, canopy, edge, slabTop, cursor, size);
                    cursor += size;
                }
            if (length - cursor > 0.005f)
                AddCanopyFasciaPiece(plan, canopy, edge, slabTop, length - smallest, smallest);
        }

        private static void AddCanopyFasciaPiece(
            LayoutPlan plan, LayoutCanopy canopy, LayoutRectEdge edge, float slabTop,
            float offset, float length)
        {
            var middle = edge.Start + offset + length * 0.5f;
            var y = slabTop - CanopyFasciaHeight * 0.5f;
            var position = edge.Axis == "x"
                ? new Vector3(middle, y, edge.Line)
                : new Vector3(edge.Line, y, middle);
            AddLayoutPlacement(plan, "Canopy/" + canopy.Id + "/Fascia",
                "canopy_fascia_l" + LayoutCm(length),
                "CanopyFascia_" + canopy.Id + "_" + edge.Axis + "_" + F(edge.Line) + "_" +
                F(edge.Start + offset),
                position, LayoutAxisRotation(edge.Axis));
        }

        private static void AddCanopyPosts(LayoutPlan plan, LayoutCanopy canopy)
        {
            if (!canopy.Posts)
                return;
            var positions = canopy.PostPositions.Count > 0
                ? canopy.PostPositions
                : CanopyFreeCorners(canopy);
            var sectionCm = LayoutCm(plan.PostSize);
            // The porch measures posts from the foundation top (its deck); a canopy runs from the
            // same grade up to its underside.
            var heightCm = LayoutCm(canopy.LevelY + canopy.Height);
            foreach (var post in positions)
                AddLayoutPlacement(plan, "Canopy/" + canopy.Id + "/Posts",
                    "post_w" + sectionCm + "_h" + heightCm,
                    "CanopyPost_" + canopy.Id + "_" + F(post.X) + "_" + F(post.Z),
                    new Vector3(post.X, plan.FoundationTop, post.Z), Quaternion.identity);
        }

        private static List<LayoutPost> CanopyFreeCorners(LayoutCanopy canopy)
        {
            var corners = new List<LayoutPost>();
            AddCanopyFreeCorner(canopy, canopy.Rect.X0, canopy.Rect.Z0, corners);
            AddCanopyFreeCorner(canopy, canopy.Rect.X1, canopy.Rect.Z0, corners);
            AddCanopyFreeCorner(canopy, canopy.Rect.X0, canopy.Rect.Z1, corners);
            AddCanopyFreeCorner(canopy, canopy.Rect.X1, canopy.Rect.Z1, corners);
            return corners;
        }

        private static void AddCanopyFreeCorner(
            LayoutCanopy canopy, float x, float z, List<LayoutPost> corners)
        {
            foreach (var edge in canopy.Attached)
                if (edge.Axis == "x" && Math.Abs(z - edge.Line) < 1e-4f ||
                    edge.Axis == "z" && Math.Abs(x - edge.Line) < 1e-4f)
                    return;
            corners.Add(new LayoutPost { X = x, Z = z });
        }
    }
}
#endif
