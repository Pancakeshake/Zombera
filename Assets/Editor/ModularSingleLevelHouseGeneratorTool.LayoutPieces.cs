#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static bool TryAttachOpenings(
            LayoutLevelPlan levelPlan, LayoutLevel level, float grid, out string error)
        {
            error = null;
            for (var i = 0; i < level.Openings.Count; i++)
            {
                var opening = level.Openings[i];
                var field = "levels[" + level.Level + "].openings[" + i + "]";
                var end = opening.Start + opening.Width;
                LayoutRunPlan match = null;
                var count = 0;
                foreach (var run in levelPlan.Runs)
                {
                    if (run.Axis != opening.Axis || Math.Abs(run.Line - opening.Line) > 0.011f)
                        continue;
                    if (opening.Start < run.Start - 0.011f || end > run.End + 0.011f)
                        continue;
                    match = run;
                    count++;
                }

                if (count != 1)
                {
                    error = field + ": expected one wall run at axis " + opening.Axis + " line " +
                            opening.Line + ", found " + count;
                    return false;
                }

                if (!TryValidateOpeningRooms(levelPlan, level, opening, grid, field, out error))
                    return false;
                if (!TryResolveOpeningHeights(levelPlan.Plan, opening, field, out var sill,
                        out var head, out error))
                    return false;
                if (opening.Kind == "storefront" &&
                    !TryValidateStorefront(match, opening, head, levelPlan.Plan, field, out error))
                    return false;

                var openingPlan = new LayoutOpeningPlan
                {
                    Kind = opening.Kind == "window" ? "window" :
                        opening.Kind == "arch" ? "arch" :
                        opening.Kind == "storefront" ? "storefront" : "door",
                    From = opening.From,
                    To = opening.To,
                    Start = opening.Start,
                    Width = opening.Width,
                    Sill = sill,
                    Head = head,
                    Bay = opening.Bay
                };
                foreach (var door in opening.Doors)
                    openingPlan.Doors.Add(door);
                match.Openings.Add(openingPlan);
            }

            return true;
        }

        private static bool TryResolveOpeningHeights(
            LayoutPlan plan, LayoutOpening opening, string field, out float sill, out float head,
            out string error)
        {
            error = null;
            var window = opening.Kind == "window";
            var storefront = opening.Kind == "storefront";
            sill = window ? (opening.Sill ?? plan.WindowSill) :
                storefront ? (opening.Sill ?? plan.StorefrontSill) : 0f;
            var fallback = window ? plan.WindowHead :
                storefront ? plan.StorefrontHead :
                opening.Kind == "arch" ? plan.ArchHead : plan.DoorHead;
            head = opening.Head ?? fallback;
            if (sill < -1e-4f)
            {
                error = field + ".sill: " + sill + " is negative";
                return false;
            }

            if (head <= sill + 0.005f)
            {
                error = field + ".head: " + head + " is not above the sill " + sill;
                return false;
            }

            if (head > plan.StoreyHeight + 0.005f)
            {
                error = field + ".head: " + head + " exceeds storeyHeight " + plan.StoreyHeight;
                return false;
            }

            return true;
        }

        private static bool TryValidateOpeningRooms(
            LayoutLevelPlan levelPlan, LayoutLevel level, LayoutOpening opening, float grid,
            string field, out string error)
        {
            error = null;
            var mid = opening.Start + opening.Width * 0.5f;
            var a = OwnerAt(levelPlan, opening.Axis, opening.Line, mid, -grid * 0.5f, grid);
            var b = OwnerAt(levelPlan, opening.Axis, opening.Line, mid, grid * 0.5f, grid);
            var idA = a >= 0 ? level.Rooms[a].Id : "outside";
            var idB = b >= 0 ? level.Rooms[b].Id : "outside";
            if (PairKey(opening.From, opening.To) == PairKey(idA, idB))
                return true;

            error = field + ": from/to '" + opening.From + "'|'" + opening.To +
                    "' does not match the rooms on the run ('" + idA + "'|'" + idB + "')";
            return false;
        }

        private static int OwnerAt(
            LayoutLevelPlan levelPlan, string axis, float line, float mid, float offset, float grid)
        {
            var x = axis == "x" ? mid : line + offset;
            var z = axis == "x" ? line + offset : mid;
            var ix = Mathf.FloorToInt((x - levelPlan.MinX) / grid);
            var iz = Mathf.FloorToInt((z - levelPlan.MinZ) / grid);
            if (ix < 0 || iz < 0 || ix >= levelPlan.CellsX || iz >= levelPlan.CellsZ)
                return -1;
            return levelPlan.Owner[ix, iz];
        }

        private static string PairKey(string a, string b) =>
            string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;
        private static bool TrySplitRuns(LayoutLevelPlan levelPlan, LayoutPlan plan, out string error)
        {
            error = null;
            foreach (var run in levelPlan.Runs)
            {
                run.Openings.Sort((a, b) => a.Start.CompareTo(b.Start));
                for (var i = 1; i < run.Openings.Count; i++)
                    if (run.Openings[i].Start <
                        run.Openings[i - 1].Start + run.Openings[i - 1].Width - 0.005f)
                    {
                        error = "levels[" + levelPlan.Level + "]: overlapping openings on " +
                                run.Axis + "=" + run.Line;
                        return false;
                    }

                if (!TrySplitRun(levelPlan, run, plan, out error))
                    return false;
            }

            return true;
        }

        private static bool TrySplitRun(
            LayoutLevelPlan levelPlan, LayoutRunPlan run, LayoutPlan plan, out string error)
        {
            error = null;
            var cursor = run.Start;
            foreach (var opening in run.Openings)
            {
                if (!AddSolid(levelPlan, run, plan, cursor, opening.Start, out error))
                    return false;
                AddOpeningPieces(plan, run, opening);
                cursor = opening.Start + opening.Width;
            }

            return AddSolid(levelPlan, run, plan, cursor, run.End, out error);
        }

        private static void AddOpeningPieces(
            LayoutPlan plan, LayoutRunPlan run, LayoutOpeningPlan opening)
        {
            if (opening.Kind == "storefront")
            {
                AddStorefrontPieces(plan, run, opening);
                return;
            }

            var height = opening.Head - opening.Sill;
            run.Pieces.Add(new LayoutPiecePlan
            {
                IsOpening = true,
                Prefix = opening.Kind,
                Start = opening.Start,
                Width = opening.Width,
                Bottom = opening.Sill,
                Height = height,
                Key = opening.Kind + "_w" + LayoutCm(opening.Width) + "_h" + LayoutCm(height)
            });
            var wall = run.Exterior ? "wall_ext" : "wall_int";
            AddWallGap(plan, run, opening, opening.Head, plan.StoreyHeight - opening.Head, wall,
                "above");
            if (opening.Kind == "window")
                AddWallGap(plan, run, opening, 0f, opening.Sill, wall, "below");
        }

        private static void AddWallGap(
            LayoutPlan plan, LayoutRunPlan run, LayoutOpeningPlan opening, float bottom, float gap,
            string prefix, string suffix)
        {
            if (gap <= 0f)
                return;
            if (gap < 0.01f)
            {
                plan.SkippedWallGaps.Add(run.Axis + "@" + F(run.Line) + " " + F(opening.Start) +
                                         ".." + F(opening.Start + opening.Width) + " " + suffix +
                                         " gap=" + gap.ToString("0.####"));
                return;
            }

            AddWallTiledSpan(plan, run, opening.Start, opening.Width, bottom, gap, prefix, suffix);
        }

        /// <summary>A filler over a wide opening tiles like a solid wall run, longest width first.</summary>
        private static void AddWallTiledSpan(
            LayoutPlan plan, LayoutRunPlan run, float start, float width, float bottom, float gap,
            string prefix, string suffix)
        {
            var cursor = start;
            var remaining = width;
            foreach (var size in plan.WallWidths)
            {
                while (remaining >= size - 0.005f)
                {
                    AddWallSpan(plan, run, cursor, size, bottom, gap, prefix, suffix);
                    cursor += size;
                    remaining -= size;
                }
            }

            if (remaining > 0.005f)
                AddWallSpan(plan, run, cursor, remaining, bottom, gap, prefix, suffix);
        }

        private const float WallCourseHeight = 3f;

        /// <summary>One wall span, cut at every 3 m course line strictly inside it.</summary>
        private static void AddWallSpan(
            LayoutPlan plan, LayoutRunPlan run, float start, float width, float bottom, float gap,
            string prefix, string suffix)
        {
            if (gap <= 0f)
                return;
            if (gap < 0.01f)
            {
                plan.SkippedWallGaps.Add(run.Axis + "@" + F(run.Line) + " " + F(start) +
                                         ".." + F(start + width) + " " + suffix +
                                         " gap=" + gap.ToString("0.####"));
                return;
            }

            var top = bottom + gap;
            var course = (Mathf.Floor(bottom / WallCourseHeight) + 1f) * WallCourseHeight;
            while (course < top - 0.005f)
            {
                if (course > bottom + 0.005f)
                    AddWallPiece(plan, run, start, width, bottom, course - bottom, prefix, suffix);
                bottom = course;
                course += WallCourseHeight;
            }

            if (top - bottom >= 0.005f)
                AddWallPiece(plan, run, start, width, bottom, top - bottom, prefix, suffix);
        }

        private static void AddWallPiece(
            LayoutPlan plan, LayoutRunPlan run, float start, float width, float bottom, float height,
            string prefix, string suffix)
        {
            run.Pieces.Add(new LayoutPiecePlan
            {
                IsOpening = false,
                Prefix = prefix,
                Start = start,
                Width = width,
                Bottom = bottom,
                Height = height,
                Suffix = suffix,
                Key = prefix + "_w" + LayoutCm(width) + "_h" + LayoutCm(height)
            });
        }

        private static bool AddSolid(
            LayoutLevelPlan levelPlan, LayoutRunPlan run, LayoutPlan plan,
            float start, float end, out string error)
        {
            error = null;
            var remaining = end - start;
            if (remaining <= 0.005f)
                return true;
            var prefix = run.Exterior ? "wall_ext" : "wall_int";
            var cursor = start;
            foreach (var size in plan.WallWidths)
            {
                while (remaining >= size - 0.005f)
                {
                    AddWallSpan(plan, run, cursor, size, 0f, plan.StoreyHeight, prefix, null);
                    cursor += size;
                    remaining -= size;
                }
            }

            if (remaining > 0.005f)
            {
                error = "levels[" + levelPlan.Level + "]: cannot tile a " +
                        remaining.ToString("0.###") + " m wall gap on " + run.Axis + "=" + run.Line +
                        " from the declared width set";
                return false;
            }

            return true;
        }

        /// <summary>
        ///     Floor tiles skip the stair flight holes in this level; ceiling tiles skip the holes of the
        ///     stairs leaving this level. A hole is never crossed by a tile. A part of the level with no
        ///     floor above gets its ceiling at the wall top rather than under the next floor slab.
        /// </summary>
        private static bool TryBuildTiles(LayoutLevelPlan levelPlan, LayoutPlan plan, out string error)
        {
            if (!TryFillLevelTiles(levelPlan, plan, true, null, levelPlan.FloorTiles, "floor",
                    out error))
                return false;
            var covered = CoveredByLevelAbove(levelPlan, plan);
            if (!TryFillLevelTiles(levelPlan, plan, false, covered, levelPlan.CeilingTiles,
                    "ceiling", out error))
                return false;
            SetCeilingY(levelPlan.CeilingTiles, 0,
                levelPlan.SurfaceY + plan.StoreyHeight - LayoutCeilingThickness);
            var start = levelPlan.CeilingTiles.Count;
            if (!TryFillLevelTiles(levelPlan, plan, false, InvertCells(covered),
                    levelPlan.CeilingTiles, "ceiling", out error))
                return false;
            SetCeilingY(levelPlan.CeilingTiles, start,
                levelPlan.SurfaceY + plan.StoreyHeight - FloorSlabTopAboveRoot -
                LayoutCeilingThickness);
            return true;
        }

        /// <summary>Cells of this level whose floor is covered by the next level's floor.</summary>
        private static bool[,] CoveredByLevelAbove(LayoutLevelPlan levelPlan, LayoutPlan plan)
        {
            var covered = new bool[levelPlan.CellsX, levelPlan.CellsZ];
            var index = levelPlan.Level + 1;
            if (index >= plan.Document.Levels.Count)
                return covered;
            var above = plan.Document.Levels[index];
            for (var ix = 0; ix < levelPlan.CellsX; ix++)
            for (var iz = 0; iz < levelPlan.CellsZ; iz++)
            {
                var x = levelPlan.MinX + (ix + 0.5f) * plan.Grid;
                var z = levelPlan.MinZ + (iz + 0.5f) * plan.Grid;
                covered[ix, iz] = PointInPolygon(above.Outline, x, z) &&
                                  !InHole(above.Holes, x, z);
            }

            return covered;
        }

        private static bool[,] InvertCells(bool[,] cells)
        {
            var inverted = new bool[cells.GetLength(0), cells.GetLength(1)];
            for (var ix = 0; ix < cells.GetLength(0); ix++)
            for (var iz = 0; iz < cells.GetLength(1); iz++)
                inverted[ix, iz] = !cells[ix, iz];
            return inverted;
        }

        private static void SetCeilingY(List<LayoutTilePlan> tiles, int start, float y)
        {
            for (var i = start; i < tiles.Count; i++)
                tiles[i].Y = y;
        }

        private static bool TryFillLevelTiles(
            LayoutLevelPlan levelPlan, LayoutPlan plan, bool target, bool[,] skip,
            List<LayoutTilePlan> tiles, string prefix, out string error)
        {
            error = null;
            var blocked = StairBlocked(levelPlan, plan, target);
            if (skip != null)
                for (var ix = 0; ix < levelPlan.CellsX; ix++)
                for (var iz = 0; iz < levelPlan.CellsZ; iz++)
                    blocked[ix, iz] |= skip[ix, iz];
            var visited = new bool[levelPlan.CellsX, levelPlan.CellsZ];
            for (var ix = 0; ix < levelPlan.CellsX; ix++)
            for (var iz = 0; iz < levelPlan.CellsZ; iz++)
            {
                if (visited[ix, iz] || blocked[ix, iz] || levelPlan.Owner[ix, iz] < 0)
                    continue;
                var width = RunWidth(levelPlan, visited, blocked, ix, iz);
                var depth = RunDepth(levelPlan, visited, blocked, ix, iz, width);
                if (!TileRect(levelPlan, plan, ix, iz, width, depth, prefix, tiles, out error))
                    return false;
                Mark(visited, ix, iz, width, depth);
            }

            return true;
        }

        private static bool[,] StairBlocked(LayoutLevelPlan levelPlan, LayoutPlan plan, bool target)
        {
            var blocked = new bool[levelPlan.CellsX, levelPlan.CellsZ];
            foreach (var stair in plan.Stairs)
            {
                if ((target ? stair.ToLevel : stair.FromLevel) != levelPlan.Level)
                    continue;
                for (var ix = 0; ix < levelPlan.CellsX; ix++)
                for (var iz = 0; iz < levelPlan.CellsZ; iz++)
                {
                    var x = levelPlan.MinX + (ix + 0.5f) * plan.Grid;
                    var z = levelPlan.MinZ + (iz + 0.5f) * plan.Grid;
                    if (x >= stair.Rect.X0 - 1e-4f && x <= stair.Rect.X1 + 1e-4f &&
                        z >= stair.Rect.Z0 - 1e-4f && z <= stair.Rect.Z1 + 1e-4f)
                        blocked[ix, iz] = true;
                }
            }

            return blocked;
        }

        private static int RunWidth(
            LayoutLevelPlan levelPlan, bool[,] visited, bool[,] blocked, int ix, int iz)
        {
            var width = 0;
            while (ix + width < levelPlan.CellsX && !visited[ix + width, iz] &&
                   !blocked[ix + width, iz] && levelPlan.Owner[ix + width, iz] >= 0)
                width++;
            return width;
        }

        private static int RunDepth(
            LayoutLevelPlan levelPlan, bool[,] visited, bool[,] blocked, int ix, int iz, int width)
        {
            var depth = 1;
            while (iz + depth < levelPlan.CellsZ)
            {
                for (var x = ix; x < ix + width; x++)
                    if (visited[x, iz + depth] || blocked[x, iz + depth] ||
                        levelPlan.Owner[x, iz + depth] < 0)
                        return depth;
                depth++;
            }

            return depth;
        }

        private static bool TileRect(
            LayoutLevelPlan levelPlan, LayoutPlan plan, int ix, int iz, int width, int depth,
            string prefix, List<LayoutTilePlan> tiles, out string error)
        {
            error = null;
            var covered = new bool[width, depth];
            for (var z = 0; z < depth; z++)
            for (var x = 0; x < width; x++)
            {
                if (covered[x, z])
                    continue;
                var size = LargestFit(plan.FloorSizes, plan.Grid, width - x, depth - z);
                if (size <= 0f)
                {
                    error = "levels[" + levelPlan.Level +
                            "]: cells cannot be tiled from the declared size set";
                    return false;
                }

                var cells = Mathf.RoundToInt(size / plan.Grid);
                for (var dz = 0; dz < cells; dz++)
                for (var dx = 0; dx < cells; dx++)
                    covered[x + dx, z + dz] = true;
                tiles.Add(new LayoutTilePlan
                {
                    X = levelPlan.MinX + (ix + x) * plan.Grid,
                    Z = levelPlan.MinZ + (iz + z) * plan.Grid,
                    Width = size,
                    Depth = size,
                    Key = prefix + "_w" + LayoutTie.Cm(size) + "_d" + LayoutTie.Cm(size)
                });
            }

            return true;
        }

        private static float LargestFit(float[] sizes, float grid, int cellsX, int cellsZ)
        {
            var limit = Mathf.Min(cellsX, cellsZ);
            var best = 0f;
            foreach (var size in sizes)
            {
                var cells = Mathf.RoundToInt(size / grid);
                if (cells >= 1 && cells <= limit && size > best)
                    best = size;
            }

            return best;
        }

        private static void Mark(bool[,] visited, int ix, int iz, int width, int depth)
        {
            for (var x = ix; x < ix + width; x++)
            for (var z = iz; z < iz + depth; z++)
                visited[x, z] = true;
        }
    }
}
#endif
