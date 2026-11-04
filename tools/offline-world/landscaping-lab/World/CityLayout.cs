// Reads the recorded city-layout JSON (streets / lots / buildings) with System.Text.Json.
// Coordinates in the files are (x, y) where y is world z; the lab keeps them as (X, Z).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;

namespace Zombera.LandscapingLab.World
{
    internal sealed class StreetSegment
    {
        public string Kind;
        public int SiteIndex;
        public float Position;
        public float Min;
        public float Max;
        public float HalfWidth;

        public bool IsColumn => Kind != null && Kind.IndexOf("column", StringComparison.Ordinal) >= 0;

        public float StartX => IsColumn ? Position : Min;
        public float StartZ => IsColumn ? Min : Position;
        public float EndX => IsColumn ? Position : Max;
        public float EndZ => IsColumn ? Max : Position;
    }

    internal sealed class LotRecord
    {
        public int Id;
        public int SiteIndex;
        public float X;
        public float Z;
        public float Width;
        public float Height;
        public string District;

        public bool Contains(float x, float z)
        {
            return x >= X && z >= Z && x <= X + Width && z <= Z + Height;
        }

        public bool Intersects(float minX, float minZ, float maxX, float maxZ)
        {
            return X <= maxX && X + Width >= minX && Z <= maxZ && Z + Height >= minZ;
        }
    }

    internal sealed class BuildingRecord
    {
        public int SiteIndex;
        public int LotIndex;
        public float X;
        public float Z;
        public float Width;
        public float Height;
    }

    internal static class CityLayout
    {
        public static List<StreetSegment> LoadStreets(string path)
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            var list = new List<StreetSegment>();
            foreach (JsonElement item in Row(document.RootElement, "streets"))
            {
                var street = new StreetSegment
                {
                    Kind = Text(item, "kind"),
                    SiteIndex = Integer(item, "siteIndex"),
                    Position = Single(item, "position"),
                    Min = Single(item, "min"),
                    Max = Single(item, "max"),
                    HalfWidth = Single(item, "halfWidth"),
                };
                if (street.HalfWidth <= 0f) street.HalfWidth = 5f;
                list.Add(street);
            }

            return list;
        }

        public static List<LotRecord> LoadLots(string path)
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            var list = new List<LotRecord>();
            int id = 0;
            foreach (JsonElement item in Row(document.RootElement, "lots"))
            {
                JsonElement rect = Object(item, "lotRect");
                list.Add(new LotRecord
                {
                    Id = id++,
                    SiteIndex = Integer(item, "siteIndex"),
                    X = Single(rect, "x"),
                    Z = Single(rect, "y"),
                    Width = Single(rect, "width"),
                    Height = Single(rect, "height"),
                    District = Text(item, "districtType"),
                });
            }

            return list;
        }

        public static List<BuildingRecord> LoadBuildings(string path)
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            var list = new List<BuildingRecord>();
            foreach (JsonElement item in Row(document.RootElement, "buildings"))
            {
                JsonElement bounds = Object(item, "placedBounds");
                list.Add(new BuildingRecord
                {
                    SiteIndex = Integer(item, "siteIndex"),
                    LotIndex = Integer(item, "lotIndex"),
                    X = Single(bounds, "x"),
                    Z = Single(bounds, "y"),
                    Width = Single(bounds, "width"),
                    Height = Single(bounds, "height"),
                });
            }

            return list;
        }

        public static bool TryParseRoadside(string value, out int count, out float level)
        {
            count = 0;
            level = 0f;
            if (string.IsNullOrEmpty(value)) return false;
            string[] parts = value.Split('×');
            if (parts.Length < 3) return false;
            if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count))
                return false;
            string last = parts[parts.Length - 1].Replace("¹", string.Empty).Trim();
            return float.TryParse(last, NumberStyles.Float, CultureInfo.InvariantCulture, out level);
        }

        private static IEnumerable<JsonElement> Row(JsonElement root, string property)
        {
            if (!root.TryGetProperty(property, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("layout is missing array '" + property + "'");
            return array.EnumerateArray();
        }

        private static JsonElement Object(JsonElement parent, string property)
        {
            if (parent.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Object)
                return value;
            throw new InvalidDataException("layout is missing object '" + property + "'");
        }

        private static string Text(JsonElement parent, string property)
        {
            if (parent.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String)
                return value.GetString();
            return null;
        }

        private static int Integer(JsonElement parent, string property)
        {
            if (parent.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Number)
                return value.GetInt32();
            return 0;
        }

        private static float Single(JsonElement parent, string property)
        {
            if (parent.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.Number)
                return value.GetSingle();
            throw new InvalidDataException("layout is missing number '" + property + "'");
        }
    }
}
