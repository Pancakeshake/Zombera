#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>
        ///     One flight per layout stair, plus a guard rail on every floor-hole edge that is neither
        ///     against a wall nor the edge the flight arrives at. Landings must already be floor.
        /// </summary>
        private static bool TryBuildLayoutStairs(LayoutPlan plan, out string error)
        {
            for (var i = 0; i < plan.Stairs.Count; i++)
            {
                var stair = plan.Stairs[i];
                var bottom = plan.Levels[stair.FromLevel];
                var top = plan.Levels[stair.ToLevel];
                if (!LayoutFloorCovers(bottom, stair.BottomLanding, plan.Grid))
                {
                    error = "levels[" + stair.FromLevel + "].stairs[" + i +
                            "].bottomLanding: is not covered by the bottom level's floor";
                    return false;
                }

                if (!LayoutFloorCovers(top, stair.TopLanding, plan.Grid))
                {
                    error = "levels[" + stair.FromLevel + "].stairs[" + i +
                            "].topLanding: is not covered by the target level's floor";
                    return false;
                }

                AddLayoutStairFlight(plan, stair, i);
                AddLayoutStairGuards(plan, stair, top);
            }

            error = null;
            return true;
        }

        private static void AddLayoutStairFlight(LayoutPlan plan, LayoutStair stair, int index)
        {
            var alongX = stair.Up == "E" || stair.Up == "W";
            var run = alongX ? stair.Rect.X1 - stair.Rect.X0 : stair.Rect.Z1 - stair.Rect.Z0;
            LayoutStairClearSpan(plan, stair, alongX, out var low, out var high);
            var width = high - low;
            var key = "stair_w" + LayoutCm(width) + "_r" + LayoutCm(stair.Rise) + "_l" + LayoutCm(run);
            var y = plan.Levels[stair.FromLevel].SurfaceY;
            var position = StairStart(stair, low, high, y);
            var rotation = StairRotation(stair.Up);
            AddLayoutPlacement(plan, "Stairs/Flights", key,
                "Stair_L" + stair.FromLevel + "_to_L" + stair.ToLevel + "_" + index, position, rotation);
        }

        private static Vector3 StairStart(LayoutStair stair, float low, float high, float y)
        {
            var middle = (low + high) * 0.5f;
            switch (stair.Up)
            {
                case "E": return new Vector3(stair.Rect.X0, y, middle);
                case "W": return new Vector3(stair.Rect.X1, y, middle);
                case "N": return new Vector3(middle, y, stair.Rect.Z0);
                default: return new Vector3(middle, y, stair.Rect.Z1);
            }
        }

        /// <summary>Fill a stair's clear width, less half a wall on each long side that carries one.</summary>
        private static void LayoutStairClearSpan(
            LayoutPlan plan, LayoutStair stair, bool alongX, out float low, out float high)
        {
            low = alongX ? stair.Rect.Z0 : stair.Rect.X0;
            high = alongX ? stair.Rect.Z1 : stair.Rect.X1;
            var axis = alongX ? "x" : "z";
            var start = alongX ? stair.Rect.X0 : stair.Rect.Z0;
            var end = alongX ? stair.Rect.X1 : stair.Rect.Z1;
            if (LayoutStairSideHasWall(plan, stair, axis, low, start, end))
                low += WallThickness * 0.5f;
            if (LayoutStairSideHasWall(plan, stair, axis, high, start, end))
                high -= WallThickness * 0.5f;
        }

        /// <summary>A wall on any passage level's long side; the wall's own measured thickness is used.</summary>
        private static bool LayoutStairSideHasWall(
            LayoutPlan plan, LayoutStair stair, string axis, float line, float start, float end)
        {
            foreach (var level in plan.Levels)
            {
                if (level.Level < stair.FromLevel || level.Level > stair.ToLevel)
                    continue;
                foreach (var run in level.Runs)
                    if (run.Axis == axis && Math.Abs(run.Line - line) <= 0.011f &&
                        run.End > start + 0.011f && run.Start < end - 0.011f)
                        return true;
            }

            return false;
        }

        private static LayoutRectEdge LayoutClearStairEdge(
            LayoutRectEdge edge, LayoutRect rect, bool alongX, float low, float high)
        {
            var longAxis = alongX ? "x" : "z";
            if (edge.Axis != longAxis)
                return new LayoutRectEdge(edge.Axis, edge.Line, low, high);
            var rectLow = alongX ? rect.Z0 : rect.X0;
            var line = Math.Abs(edge.Line - rectLow) <= 1e-4f ? low : high;
            return new LayoutRectEdge(edge.Axis, line, edge.Start, edge.End);
        }

        /// <summary>Local +X is the run; yaw turns it to the layout's N (+Z) / S (-Z) / W (-X).</summary>
        private static Quaternion StairRotation(string up) => up switch
        {
            "N" => Quaternion.Euler(0f, -90f, 0f),
            "S" => Quaternion.Euler(0f, 90f, 0f),
            "W" => Quaternion.Euler(0f, 180f, 0f),
            _ => Quaternion.identity
        };

        private static void AddLayoutStairGuards(LayoutPlan plan, LayoutStair stair, LayoutLevelPlan top)
        {
            var heightCm = LayoutCm(plan.GuardHeight);
            var alongX = stair.Up == "E" || stair.Up == "W";
            LayoutStairClearSpan(plan, stair, alongX, out var low, out var high);
            foreach (var edge in LayoutEdges(stair.Rect))
            {
                if (IsLayoutStairArrival(stair, edge) ||
                    IsLayoutEdgeAgainstRun(top, edge.Axis, edge.Line, edge.Start, edge.End))
                    continue;
                var clear = LayoutClearStairEdge(edge, stair.Rect, alongX, low, high);
                var lengthCm = LayoutCm(clear.End - clear.Start);
                var middle = (clear.Start + clear.End) * 0.5f;
                var position = clear.Axis == "x"
                    ? new Vector3(middle, top.SurfaceY, clear.Line)
                    : new Vector3(clear.Line, top.SurfaceY, middle);
                AddLayoutPlacement(plan, "Stairs/GuardRails",
                    "rail_w" + lengthCm + "_h" + heightCm,
                    "Rail_L" + stair.ToLevel + "_" + clear.Axis + "_" + F(clear.Line) + "_" + F(clear.Start),
                    position, LayoutAxisRotation(clear.Axis));
            }
        }

        private static bool IsLayoutStairArrival(LayoutStair stair, LayoutRectEdge edge) =>
            stair.Up switch
            {
                "E" => edge.Axis == "z" && Math.Abs(edge.Line - stair.Rect.X1) < 1e-4f,
                "W" => edge.Axis == "z" && Math.Abs(edge.Line - stair.Rect.X0) < 1e-4f,
                "N" => edge.Axis == "x" && Math.Abs(edge.Line - stair.Rect.Z1) < 1e-4f,
                _ => edge.Axis == "x" && Math.Abs(edge.Line - stair.Rect.Z0) < 1e-4f
            };

        private static bool LayoutFloorCovers(LayoutLevelPlan level, LayoutRect rect, float grid)
        {
            var ix0 = Mathf.RoundToInt((rect.X0 - level.MinX) / grid);
            var ix1 = Mathf.RoundToInt((rect.X1 - level.MinX) / grid);
            var iz0 = Mathf.RoundToInt((rect.Z0 - level.MinZ) / grid);
            var iz1 = Mathf.RoundToInt((rect.Z1 - level.MinZ) / grid);
            if (ix0 < 0 || iz0 < 0 || ix1 > level.CellsX || iz1 > level.CellsZ)
                return false;
            for (var ix = ix0; ix < ix1; ix++)
            for (var iz = iz0; iz < iz1; iz++)
            {
                var x = level.MinX + (ix + 0.5f) * grid;
                var z = level.MinZ + (iz + 0.5f) * grid;
                var found = false;
                foreach (var tile in level.FloorTiles)
                    if (x >= tile.X && x <= tile.X + tile.Width &&
                        z >= tile.Z && z <= tile.Z + tile.Depth)
                    {
                        found = true;
                        break;
                    }

                if (!found)
                    return false;
            }

            return true;
        }
    }
}
#endif
