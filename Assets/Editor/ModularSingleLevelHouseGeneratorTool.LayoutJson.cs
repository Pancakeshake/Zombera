#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Zombera.Crafting;
using Zombera.Data;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        // Layout-file input. This path is inert until GeneratorSettings.LayoutJsonPath is set.
        // The file is R1e's schema: metres, X/Z grid, one entry per storey.

        internal sealed class LayoutDocument
        {
            internal string Id = "Layout";
            internal string Spec;
            internal string Street;
            internal int Storeys;
            internal float Grid;
            internal float StoreyHeight;
            internal float? Foundation;
            internal readonly List<LayoutLevel> Levels = new();
            internal Dictionary<string, object> Exterior;
            internal readonly List<Dictionary<string, object>> Roofs = new();
        }

        internal sealed class LayoutLevel
        {
            internal int Level;
            internal float FloorY;
            internal readonly List<LayoutPoint> Outline = new();
            internal readonly List<LayoutRect> Holes = new();
            internal readonly List<LayoutRoom> Rooms = new();
            internal readonly List<LayoutOpening> Openings = new();
            internal readonly List<Dictionary<string, object>> Stairs = new();
        }

        internal sealed class LayoutRoom
        {
            internal string Id;
            internal string TypeName;
            internal string Label;
            internal RoomType Type;
            internal readonly List<LayoutRect> Rects = new();
        }

        internal sealed class LayoutOpening
        {
            internal string Kind;
            internal string From;
            internal string To;
            internal string Axis;
            internal float Line;
            internal float Start;
            internal float Width;
            internal float? Sill;
            internal float? Head;
            internal float? Bay;
            internal readonly List<LayoutStorefrontDoor> Doors = new();
        }

        internal readonly struct LayoutPoint
        {
            internal readonly float X;
            internal readonly float Z;

            internal LayoutPoint(float x, float z)
            {
                X = x;
                Z = z;
            }
        }

        internal readonly struct LayoutRect
        {
            internal readonly float X0;
            internal readonly float Z0;
            internal readonly float X1;
            internal readonly float Z1;

            internal LayoutRect(float x0, float z0, float x1, float z1)
            {
                X0 = x0;
                Z0 = z0;
                X1 = x1;
                Z1 = z1;
            }
        }

        internal sealed class LayoutException : Exception
        {
            internal readonly string Field;

            internal LayoutException(string field, string message) : base(message)
            {
                Field = field;
            }
        }

        private static bool TryReadLayout(string path, out LayoutDocument document, out string error)
        {
            document = null;
            error = null;
            try
            {
                var absolute = path.StartsWith("Assets/", StringComparison.Ordinal)
                    ? AssetPathToAbsolute(path)
                    : Path.GetFullPath(path);
                if (!File.Exists(absolute))
                {
                    error = "layout file not found: " + absolute;
                    return false;
                }

                document = ReadLayout(MiniJson.Parse(File.ReadAllText(absolute)));
                return true;
            }
            catch (LayoutException ex)
            {
                error = ex.Field + ": " + ex.Message;
                return false;
            }
            catch (Exception ex)
            {
                error = "layout: " + ex.Message;
                return false;
            }
        }

        private static LayoutDocument ReadLayout(object parsed)
        {
            var root = LayoutObject(parsed, "$");
            var document = new LayoutDocument
            {
                Id = LayoutOptionalString(root, "id", "$") ?? "Layout",
                Spec = LayoutOptionalString(root, "spec", "$"),
                Street = LayoutOptionalString(root, "street", "$"),
                Storeys = LayoutInt(root, "storeys", "$"),
                Grid = LayoutFloat(root, "grid", "$"),
                StoreyHeight = LayoutFloat(root, "storeyHeight", "$")
            };
            if (document.Grid <= 0f)
                throw new LayoutException("grid", "must be positive");
            if (document.StoreyHeight <= 0f)
                throw new LayoutException("storeyHeight", "must be positive");

            var levels = LayoutArray(root, "levels", "$");
            if (levels.Count == 0)
                throw new LayoutException("levels", "must not be empty");
            if (document.Storeys != levels.Count)
                throw new LayoutException("storeys",
                    "is " + document.Storeys + " but levels has " + levels.Count + " entries");

            for (var i = 0; i < levels.Count; i++)
                document.Levels.Add(ReadLevel(levels[i], i, document.Grid));

            if (root.TryGetValue("foundation", out var foundation))
                document.Foundation = ReadLayoutFoundation(foundation);
            if (root.TryGetValue("exterior", out var exterior))
                document.Exterior = LayoutObject(exterior, "$.exterior");
            else
                document.Exterior = new Dictionary<string, object>();
            var roofs = LayoutOptionalArray(root, "roofs", "$");
            for (var i = 0; i < roofs.Count; i++)
            {
                var roof = LayoutObject(roofs[i], "roofs[" + i + "]");
                LayoutOptionalString(roof, "id", "roofs[" + i + "]");
                document.Roofs.Add(roof);
            }

            return document;
        }

        private static float ReadLayoutFoundation(object node)
        {
            var metres = float.NaN;
            if (node is double value)
                metres = (float)value;
            else if (node is Dictionary<string, object> map &&
                     map.TryGetValue("height", out var height) && height is double number)
                metres = (float)number;
            if (float.IsNaN(metres))
                throw new LayoutException("foundation", "must be metres or an object with a numeric height");
            if (metres < 0f)
                throw new LayoutException("foundation", "must not be negative");
            return metres;
        }

        private static LayoutLevel ReadLevel(object node, int index, float grid)
        {
            var field = "levels[" + index + "]";
            var map = LayoutObject(node, field);
            var level = new LayoutLevel
            {
                Level = LayoutInt(map, "level", field),
                FloorY = LayoutFloat(map, "floorY", field)
            };
            if (level.Level != index)
                throw new LayoutException(field + ".level", "must equal its array index " + index);

            ReadOutline(LayoutArray(map, "outline", field), level, field, grid);
            ReadHoles(LayoutOptionalArray(map, "holes", field), level, field, grid);
            ReadRooms(LayoutArray(map, "rooms", field), level, field, grid);
            ReadOpenings(LayoutOptionalArray(map, "openings", field), level, field, grid);
            ReadStairs(LayoutOptionalArray(map, "stairs", field), level, field);
            return level;
        }

        private static void ReadOutline(List<object> points, LayoutLevel level, string field, float grid)
        {
            for (var i = 0; i < points.Count; i++)
            {
                var point = LayoutPointOf(points[i], field + ".outline[" + i + "]");
                CheckGrid(point.X, field + ".outline[" + i + "].x", grid);
                CheckGrid(point.Z, field + ".outline[" + i + "].z", grid);
                level.Outline.Add(point);
            }

            if (level.Outline.Count > 1 &&
                SamePoint(level.Outline[0], level.Outline[level.Outline.Count - 1]))
                level.Outline.RemoveAt(level.Outline.Count - 1);
            if (level.Outline.Count < 3)
                throw new LayoutException(field + ".outline", "needs at least 3 distinct vertices");
            if (PolygonArea(level.Outline) < 1e-6f)
                throw new LayoutException(field + ".outline", "has zero area");
        }

        private static void ReadHoles(List<object> holes, LayoutLevel level, string field, float grid)
        {
            for (var i = 0; i < holes.Count; i++)
            {
                var holeField = field + ".holes[" + i + "]";
                var rect = LayoutRectOf(holes[i], holeField);
                CheckRect(rect, holeField, grid);
                level.Holes.Add(rect);
            }
        }

        private static void ReadRooms(List<object> rooms, LayoutLevel level, string field, float grid)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < rooms.Count; i++)
            {
                var roomField = field + ".rooms[" + i + "]";
                var map = LayoutObject(rooms[i], roomField);
                var room = new LayoutRoom
                {
                    Id = LayoutString(map, "id", roomField),
                    TypeName = LayoutString(map, "type", roomField),
                    Label = LayoutOptionalString(map, "label", roomField)
                };
                if (!ids.Add(room.Id))
                    throw new LayoutException(roomField + ".id", "duplicate room id '" + room.Id + "'");
                if (!Enum.TryParse(room.TypeName, true, out room.Type))
                    throw new LayoutException(roomField + ".type",
                        "unknown room type '" + room.TypeName + "'");

                var rects = LayoutArray(map, "rects", roomField);
                if (rects.Count == 0)
                    throw new LayoutException(roomField + ".rects", "must not be empty");
                for (var r = 0; r < rects.Count; r++)
                {
                    var rectField = roomField + ".rects[" + r + "]";
                    var rect = LayoutRectOf(rects[r], rectField);
                    CheckRect(rect, rectField, grid);
                    room.Rects.Add(rect);
                }

                level.Rooms.Add(room);
            }
        }

        private static void ReadOpenings(List<object> openings, LayoutLevel level, string field, float grid)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var room in level.Rooms)
                ids.Add(room.Id);
            for (var i = 0; i < openings.Count; i++)
            {
                var openingField = field + ".openings[" + i + "]";
                var map = LayoutObject(openings[i], openingField);
                var opening = new LayoutOpening
                {
                    Kind = LayoutString(map, "kind", openingField),
                    From = LayoutString(map, "from", openingField),
                    To = LayoutString(map, "to", openingField),
                    Axis = LayoutString(map, "axis", openingField),
                    Line = LayoutFloat(map, "line", openingField),
                    Start = LayoutFloat(map, "start", openingField),
                    Width = LayoutFloat(map, "width", openingField),
                    Sill = LayoutOptionalNumber(map, "sill", openingField),
                    Head = LayoutOptionalNumber(map, "head", openingField)
                };
                if (opening.Kind != "window" && opening.Kind != "door" &&
                    opening.Kind != "front_door" && opening.Kind != "double_door" &&
                    opening.Kind != "arch" && opening.Kind != "storefront")
                    throw new LayoutException(openingField + ".kind",
                        "unknown opening kind '" + opening.Kind + "'");
                if (opening.Axis != "x" && opening.Axis != "z")
                    throw new LayoutException(openingField + ".axis", "must be 'x' or 'z'");
                if (opening.Width <= 0f)
                    throw new LayoutException(openingField + ".width", "must be positive");
                if (opening.Sill.HasValue && opening.Sill.Value < 0f)
                    throw new LayoutException(openingField + ".sill", "must not be negative");
                if (opening.Head.HasValue && opening.Head.Value <= 0f)
                    throw new LayoutException(openingField + ".head", "must be positive");
                CheckOpeningRoom(opening.From, ids, openingField + ".from");
                CheckOpeningRoom(opening.To, ids, openingField + ".to");
                if (opening.Kind == "storefront")
                    ReadStorefrontFields(map, opening, openingField, grid);
                level.Openings.Add(opening);
            }
        }

        private static void CheckOpeningRoom(string id, HashSet<string> rooms, string field)
        {
            if (id == "outside" || rooms.Contains(id))
                return;
            throw new LayoutException(field, "unknown room id '" + id + "'");
        }

        private static void ReadStairs(List<object> stairs, LayoutLevel level, string field)
        {
            for (var i = 0; i < stairs.Count; i++)
                level.Stairs.Add(LayoutObject(stairs[i], field + ".stairs[" + i + "]"));
        }

        private static Dictionary<string, object> LayoutObject(object node, string field)
        {
            if (node is Dictionary<string, object> map)
                return map;
            throw new LayoutException(field, "must be an object");
        }

        private static List<object> LayoutArray(Dictionary<string, object> map, string name, string field)
        {
            if (map.TryGetValue(name, out var value) && value is List<object> list)
                return list;
            throw new LayoutException(field + "." + name, "must be an array");
        }

        private static List<object> LayoutOptionalArray(
            Dictionary<string, object> map, string name, string field)
        {
            if (!map.TryGetValue(name, out var value) || value == null)
                return new List<object>();
            if (value is List<object> list)
                return list;
            throw new LayoutException(field + "." + name, "must be an array");
        }

        private static string LayoutString(Dictionary<string, object> map, string name, string field)
        {
            var value = LayoutOptionalString(map, name, field);
            if (string.IsNullOrEmpty(value))
                throw new LayoutException(field + "." + name, "must be a non-empty string");
            return value;
        }

        private static string LayoutOptionalString(Dictionary<string, object> map, string name, string field)
        {
            if (!map.TryGetValue(name, out var value) || value == null)
                return null;
            if (value is string text)
                return text;
            throw new LayoutException(field + "." + name, "must be a string");
        }

        private static int LayoutInt(Dictionary<string, object> map, string name, string field)
        {
            var value = LayoutFloat(map, name, field);
            var rounded = (int)Math.Round(value);
            if (Math.Abs(value - rounded) > 1e-4)
                throw new LayoutException(field + "." + name, "must be an integer");
            return rounded;
        }

        private static float LayoutFloat(Dictionary<string, object> map, string name, string field)
        {
            if (map.TryGetValue(name, out var value) && value is double number)
                return (float)number;
            throw new LayoutException(field + "." + name, "must be a number");
        }

        private static bool LayoutOptionalBool(
            Dictionary<string, object> map, string name, string field)
        {
            if (!map.TryGetValue(name, out var value) || value == null)
                return false;
            if (value is bool flag)
                return flag;
            throw new LayoutException(field + "." + name, "must be true or false");
        }

        private static float? LayoutOptionalNumber(
            Dictionary<string, object> map, string name, string field)
        {
            if (!map.TryGetValue(name, out var value) || value == null)
                return null;
            if (value is double number)
                return (float)number;
            throw new LayoutException(field + "." + name, "must be a number");
        }

        private static LayoutPoint LayoutPointOf(object node, string field)
        {
            if (node is List<object> list && list.Count == 2 &&
                list[0] is double x && list[1] is double z)
                return new LayoutPoint((float)x, (float)z);
            throw new LayoutException(field, "must be [x, z]");
        }

        private static LayoutRect LayoutRectOf(object node, string field)
        {
            if (node is List<object> list && list.Count == 4 &&
                list[0] is double x0 && list[1] is double z0 &&
                list[2] is double x1 && list[3] is double z1)
                return new LayoutRect((float)x0, (float)z0, (float)x1, (float)z1);
            throw new LayoutException(field, "must be [x0, z0, x1, z1]");
        }

        private static void CheckRect(LayoutRect rect, string field, float grid)
        {
            if (rect.X1 <= rect.X0 || rect.Z1 <= rect.Z0)
                throw new LayoutException(field, "must have x1 > x0 and z1 > z0");
            CheckGrid(rect.X0, field + ".x0", grid);
            CheckGrid(rect.Z0, field + ".z0", grid);
            CheckGrid(rect.X1, field + ".x1", grid);
            CheckGrid(rect.Z1, field + ".z1", grid);
        }

        private static void CheckGrid(float value, string field, float grid)
        {
            var units = value / grid;
            if (Math.Abs(units - Math.Round(units)) > 1e-4)
                throw new LayoutException(field,
                    "is not on the " + grid.ToString(CultureInfo.InvariantCulture) + " m grid");
        }

        private static bool SamePoint(LayoutPoint a, LayoutPoint b) =>
            Math.Abs(a.X - b.X) < 1e-5f && Math.Abs(a.Z - b.Z) < 1e-5f;

        private static float PolygonArea(List<LayoutPoint> points)
        {
            var sum = 0f;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                sum += a.X * b.Z - b.X * a.Z;
            }

            return Math.Abs(sum) * 0.5f;
        }

        private static bool PointInPolygon(List<LayoutPoint> polygon, float x, float z)
        {
            var inside = false;
            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                if ((a.Z > z) == (b.Z > z))
                    continue;
                var crossingX = a.X + (z - a.Z) * (b.X - a.X) / (b.Z - a.Z);
                if (x < crossingX)
                    inside = !inside;
            }

            return inside;
        }
    }
}
#endif
