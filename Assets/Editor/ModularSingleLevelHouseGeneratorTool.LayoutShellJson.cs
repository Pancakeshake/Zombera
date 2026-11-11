#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static float ResolveLayoutFoundationTop(LayoutDocument document, GeneratorSettings settings)
        {
            if (document.Foundation.HasValue)
                return document.Foundation.Value;
            var fallback = settings != null ? settings.LayoutFoundationHeight : 0.5f;
            return fallback >= 0f ? fallback : 0.5f;
        }

        private static bool TryReadLayoutShell(
            LayoutDocument document, LayoutPlan plan, out string error)
        {
            error = null;
            foreach (var level in document.Levels)
                if (!TryReadStairs(level, plan, out error))
                    return false;
            if (!TryReadPorches(document, plan, out error))
                return false;
            if (!TryReadCanopies(document, plan, out error))
                return false;
            return TryReadSignBands(document, plan, out error);
        }

        private static bool TryReadStairs(LayoutLevel level, LayoutPlan plan, out string error)
        {
            error = null;
            for (var i = 0; i < level.Stairs.Count; i++)
            {
                var field = "levels[" + level.Level + "].stairs[" + i + "]";
                try
                {
                    var stair = ReadStair(level, level.Stairs[i], field, plan.Grid);
                    if (stair.ToLevel <= level.Level || stair.ToLevel >= plan.Document.Levels.Count)
                    {
                        error = field + ".toLevel: " + stair.ToLevel + " is not a later level";
                        return false;
                    }

                    var target = plan.Document.Levels[stair.ToLevel];
                    if (Math.Abs(target.FloorY - level.FloorY - stair.Rise) > 1e-4f)
                    {
                        error = field + ".rise: " + stair.Rise +
                                " does not span " + level.FloorY + " -> " + target.FloorY;
                        return false;
                    }

                    plan.Stairs.Add(stair);
                }
                catch (LayoutException ex)
                {
                    error = ex.Field + ": " + ex.Message;
                    return false;
                }
            }

            return true;
        }

        private static LayoutStair ReadStair(
            LayoutLevel level, Dictionary<string, object> map, string field, float grid)
        {
            var stair = new LayoutStair
            {
                FromLevel = level.Level,
                Rect = LayoutRectAt(map, "rect", field, grid),
                Up = LayoutString(map, "up", field),
                ToLevel = LayoutInt(map, "toLevel", field),
                Rise = LayoutFloat(map, "rise", field),
                BottomLanding = LayoutRectAt(map, "bottomLanding", field, grid),
                TopLanding = LayoutRectAt(map, "topLanding", field, grid)
            };
            if (stair.Up != "N" && stair.Up != "E" && stair.Up != "S" && stair.Up != "W")
                throw new LayoutException(field + ".up", "must be one of N, E, S, W");
            if (stair.Rise <= 0f)
                throw new LayoutException(field + ".rise", "must be positive");
            return stair;
        }

        private static LayoutRect LayoutRectAt(
            Dictionary<string, object> map, string name, string field, float grid)
        {
            if (!map.TryGetValue(name, out var node) || node == null)
                throw new LayoutException(field + "." + name, "is required");
            var rect = LayoutRectOf(node, field + "." + name);
            CheckRect(rect, field + "." + name, grid);
            return rect;
        }

        private static bool TryReadPorches(
            LayoutDocument document, LayoutPlan plan, out string error)
        {
            error = null;
            var porches = LayoutOptionalArray(document.Exterior, "porches", "$.exterior");
            for (var i = 0; i < porches.Count; i++)
            {
                var field = "$.exterior.porches[" + i + "]";
                try
                {
                    plan.Porches.Add(ReadPorch(porches[i], field, document.Grid));
                }
                catch (LayoutException ex)
                {
                    error = ex.Field + ": " + ex.Message;
                    return false;
                }
            }

            return true;
        }

        private static LayoutPorch ReadPorch(object node, string field, float grid)
        {
            var map = LayoutObject(node, field);
            var porch = new LayoutPorch
            {
                Id = LayoutOptionalString(map, "id", field) ?? ("P" + field),
                RoofId = LayoutOptionalString(map, "roof", field),
                Rect = LayoutRectAt(map, "rect", field, grid),
                FloorY = LayoutFloat(map, "floorY", field),
                PostHeight = LayoutOptionalFloat(map, "postHeight", field)
            };
            if (map.TryGetValue("posts", out var posts) && posts is bool enabled)
                porch.Posts = enabled;
            else
                porch.Posts = true;
            ReadPostPositions(map, field, grid, porch);
            if (porch.Posts && porch.PostHeight <= 0f)
                throw new LayoutException(field + ".postHeight", "must be positive when posts is true");
            return porch;
        }

        private static void ReadPostPositions(
            Dictionary<string, object> map, string field, float grid, LayoutPorch porch)
        {
            var positions = LayoutOptionalArray(map, "postPositions", field);
            for (var i = 0; i < positions.Count; i++)
            {
                var pointField = field + ".postPositions[" + i + "]";
                var point = LayoutPoint3Of(positions[i], pointField);
                CheckGrid(point.X, pointField + ".x", grid);
                CheckGrid(point.Z, pointField + ".z", grid);
                porch.PostPositions.Add(new LayoutPost { X = point.X, Z = point.Z });
            }
        }

        private static (float X, float Z) LayoutPoint3Of(object node, string field)
        {
            if (node is List<object> list && list.Count == 3 &&
                list[0] is double x && list[2] is double z)
                return ((float)x, (float)z);
            throw new LayoutException(field, "must be [x, y, z]");
        }

        private static float LayoutOptionalFloat(
            Dictionary<string, object> map, string name, string field)
        {
            if (!map.TryGetValue(name, out var node) || node == null)
                return 0f;
            if (node is double value)
                return (float)value;
            throw new LayoutException(field + "." + name, "must be a number");
        }
    }
}
#endif
