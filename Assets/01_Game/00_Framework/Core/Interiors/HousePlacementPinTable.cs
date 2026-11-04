// Pure pin-table model for house placement: parse/format the JSON, look a prefab up by source or
// proxy name, and validate that regenerate will not start with a partial table. No UnityEngine
// dependency, so the offline house tests can link this file without a Unity host.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Interiors
{
    /// <summary>One prefab's pinned XZ footprint: width, depth and the bounds centre in root-local space.</summary>
    public sealed class HousePlacementPinFootprint
    {
        public float WidthMeters;
        public float DepthMeters;
        public float CenterOffsetX;
        public float CenterOffsetZ;

        public HousePlacementPinFootprint Clone() => new()
        {
            WidthMeters = WidthMeters,
            DepthMeters = DepthMeters,
            CenterOffsetX = CenterOffsetX,
            CenterOffsetZ = CenterOffsetZ
        };
    }

    /// <summary>A source house prefab and its proxy, both pinned before regeneration rewrites them.</summary>
    public sealed class HousePlacementPin
    {
        public string Name = string.Empty;
        public string ProxyName = string.Empty;
        public float DoorYawDegrees;
        public HousePlacementPinFootprint Source = new();
        public HousePlacementPinFootprint Proxy = new();

        public HousePlacementPin Clone() => new()
        {
            Name = Name,
            ProxyName = ProxyName,
            DoorYawDegrees = DoorYawDegrees,
            Source = Source.Clone(),
            Proxy = Proxy.Clone()
        };
    }

    /// <summary>
    ///     The pin table. The JSON stores every float as the hex of its IEEE-754 bits plus a readable
    ///     decimal; the hex is authoritative, so a value survives a capture -> file -> placement round
    ///     trip without a 1e-6 drift. Entries are keyed by source prefab name; a proxy name resolves
    ///     through <see cref="HousePlacementPin.ProxyName" />.
    /// </summary>
    public sealed class HousePlacementPinTable
    {
        public const string PinRelativePath = "02_Shared/Prefabs/Building/house-placement-pins.json";
        public const int ExpectedEntryCount = 39;
        public const int SchemaVersion = 1;

        private readonly List<HousePlacementPin> _entries = new();
        private readonly Dictionary<string, HousePlacementPin> _bySource =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, HousePlacementPin> _byProxy =
            new(StringComparer.OrdinalIgnoreCase);

        public string BaseSha = string.Empty;
        public string CaptureSource = string.Empty;
        public int Version = SchemaVersion;
        public IReadOnlyList<HousePlacementPin> Entries => _entries;

        public HousePlacementPinTable Add(HousePlacementPin pin)
        {
            if (pin == null || string.IsNullOrWhiteSpace(pin.Name))
                throw new ArgumentException("pin must have a name", nameof(pin));
            if (_bySource.ContainsKey(pin.Name))
                throw new InvalidOperationException("duplicate pin entry: " + pin.Name);

            _entries.Add(pin);
            _bySource[pin.Name] = pin;
            if (!string.IsNullOrWhiteSpace(pin.ProxyName))
                _byProxy[pin.ProxyName] = pin;
            return this;
        }

        public bool TryGet(string sourceName, out HousePlacementPin pin) =>
            _bySource.TryGetValue(sourceName ?? string.Empty, out pin);

        /// <summary>Source name first, then proxy name; <paramref name="isProxy" /> says which matched.</summary>
        public bool TryGetForPrefab(string prefabName, out HousePlacementPin pin, out bool isProxy)
        {
            isProxy = false;
            if (TryGet(prefabName, out pin))
                return true;

            if (_byProxy.TryGetValue(prefabName ?? string.Empty, out pin))
            {
                isProxy = true;
                return true;
            }

            return false;
        }

        public bool TryGetByProxyName(string proxyName, out HousePlacementPin pin) =>
            _byProxy.TryGetValue(proxyName ?? string.Empty, out pin);

        /// <summary>
        ///     The prefab name behind a placed instance. Unity's Object.Instantiate appends "(Clone)" (and a clone
        ///     of a clone appends it again), so a placed "Residential_x(Clone)" must resolve the same pin as
        ///     "Residential_x". Names are otherwise untouched: renames still fail the pin lookup loudly.
        /// </summary>
        public static string NormalizePlacedName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return string.Empty;

            var text = name.Trim();
            while (text.EndsWith("(Clone)", StringComparison.Ordinal))
                text = text[..^"(Clone)".Length].Trim();
            return text;
        }

        public static bool IsModularHouseName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return false;

            return name.StartsWith("Residential_", StringComparison.OrdinalIgnoreCase)
                   || name.StartsWith("Commercial_", StringComparison.OrdinalIgnoreCase)
                   || name.StartsWith("CityCore_", StringComparison.OrdinalIgnoreCase)
                   || name.StartsWith("Hospital_", StringComparison.OrdinalIgnoreCase)
                   || name.StartsWith("Industrial_", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Names in <paramref name="expected" /> that have no pin, in input order.</summary>
        public List<string> MissingNames(IEnumerable<string> expected)
        {
            var missing = new List<string>();
            if (expected == null)
                return missing;

            foreach (var name in expected)
            {
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                if (!_bySource.ContainsKey(name))
                    missing.Add(name);
            }

            return missing;
        }

        /// <summary>Regenerate gate: the table must exist and cover every expected house name.</summary>
        public static bool TryValidateForRegenerate(
            HousePlacementPinTable table, IReadOnlyList<string> expectedNames, out string error)
        {
            if (table == null)
            {
                error = "pin table missing";
                return false;
            }

            var missing = table.MissingNames(expectedNames);
            if (missing.Count > 0)
            {
                var preview = missing.Count <= 5
                    ? string.Join(", ", missing)
                    : string.Join(", ", missing.GetRange(0, 5)) + ", +" + (missing.Count - 5);
                error = "pin table lacks " + missing.Count + " of " + expectedNames.Count
                        + " houses: " + preview;
                return false;
            }

            error = null;
            return true;
        }

        // ── JSON ────────────────────────────────────────────────────────

        public static HousePlacementPinTable Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new FormatException("pin table is empty");

            if (!(MiniJson.Parse(json) is Dictionary<string, object> root))
                throw new FormatException("pin table root is not an object");

            var table = new HousePlacementPinTable
            {
                Version = ReadInt(root, "schemaVersion", 0),
                BaseSha = ReadString(root, "baseSha"),
                CaptureSource = ReadString(root, "captureSource")
            };

            if (table.Version != SchemaVersion)
                throw new FormatException("unsupported pin schemaVersion " + table.Version);

            if (!(ReadValue(root, "entries") is List<object> entries))
                throw new FormatException("pin table has no entries array");

            for (var i = 0; i < entries.Count; i++)
            {
                if (!(entries[i] is Dictionary<string, object> item))
                    throw new FormatException("entry " + i + " is not an object");

                var pin = new HousePlacementPin
                {
                    Name = ReadString(item, "name"),
                    ProxyName = ReadString(item, "proxyName"),
                    DoorYawDegrees = ReadFloat(item, "doorYawDegrees"),
                    Source = ReadFootprint(item, "source"),
                    Proxy = ReadFootprint(item, "proxy")
                };
                table.Add(pin);
            }

            return table;
        }

        public string ToJson()
        {
            var sb = new StringBuilder(8192);
            sb.Append("{\n");
            sb.Append("  \"schemaVersion\": ").Append(Version).Append(",\n");
            sb.Append("  \"baseSha\": ").Append(JsonString(BaseSha)).Append(",\n");
            sb.Append("  \"captureSource\": ").Append(JsonString(CaptureSource)).Append(",\n");
            sb.Append("  \"entries\": [\n");
            for (var i = 0; i < _entries.Count; i++)
            {
                AppendEntry(sb, _entries[i]);
                sb.Append(i + 1 < _entries.Count ? ",\n" : "\n");
            }

            sb.Append("  ]\n}\n");
            return sb.ToString();
        }

        private static void AppendEntry(StringBuilder sb, HousePlacementPin pin)
        {
            sb.Append("    {\n");
            sb.Append("      \"name\": ").Append(JsonString(pin.Name)).Append(",\n");
            sb.Append("      \"proxyName\": ").Append(JsonString(pin.ProxyName)).Append(",\n");
            sb.Append("      \"doorYawDegrees\": ").Append(FloatJson(pin.DoorYawDegrees)).Append(",\n");
            AppendFootprint(sb, "source", pin.Source, true);
            AppendFootprint(sb, "proxy", pin.Proxy, false);
            sb.Append("    }");
        }

        private static void AppendFootprint(
            StringBuilder sb, string key, HousePlacementPinFootprint footprint, bool comma)
        {
            sb.Append("      \"").Append(key).Append("\": {\n");
            AppendFloatField(sb, "widthMeters", footprint.WidthMeters, true);
            AppendFloatField(sb, "depthMeters", footprint.DepthMeters, true);
            AppendFloatField(sb, "centerOffsetX", footprint.CenterOffsetX, true);
            AppendFloatField(sb, "centerOffsetZ", footprint.CenterOffsetZ, false);
            sb.Append("      }").Append(comma ? ",\n" : "\n");
        }

        private static void AppendFloatField(StringBuilder sb, string key, float value, bool comma)
        {
            sb.Append("        \"").Append(key).Append("\": ").Append(FloatJson(value))
              .Append(comma ? ",\n" : "\n");
        }

        private static string FloatJson(float value) =>
            "{\"hex\": \"" + HousePlacementPinFloats.ToHex(value) + "\", \"value\": "
            + value.ToString("R", CultureInfo.InvariantCulture) + "}";

        private static HousePlacementPinFootprint ReadFootprint(
            Dictionary<string, object> item, string key)
        {
            if (!(ReadValue(item, key) is Dictionary<string, object> footprint))
                throw new FormatException("entry lacks " + key + " footprint");

            return new HousePlacementPinFootprint
            {
                WidthMeters = ReadFloat(footprint, "widthMeters"),
                DepthMeters = ReadFloat(footprint, "depthMeters"),
                CenterOffsetX = ReadFloat(footprint, "centerOffsetX"),
                CenterOffsetZ = ReadFloat(footprint, "centerOffsetZ")
            };
        }

        private static object ReadValue(Dictionary<string, object> item, string key) =>
            item.TryGetValue(key, out var value) ? value : null;

        private static string ReadString(Dictionary<string, object> item, string key) =>
            ReadValue(item, key) as string ?? string.Empty;

        private static int ReadInt(Dictionary<string, object> item, string key, int fallback)
        {
            var value = ReadValue(item, key);
            return value is double number ? (int)number : fallback;
        }

        /// <summary>Hex of the IEEE bits wins; the readable decimal is a fallback only.</summary>
        private static float ReadFloat(Dictionary<string, object> container, string key)
        {
            if (!(ReadValue(container, key) is Dictionary<string, object> field))
                throw new FormatException("missing float field " + key);

            if (field.TryGetValue("hex", out var hexValue) &&
                hexValue is string hex &&
                HousePlacementPinFloats.TryFromHex(hex, out var fromHex))
                return fromHex;

            if (field.TryGetValue("value", out var decimalValue) && decimalValue is double number)
                return (float)number;

            throw new FormatException("float field " + key + " has neither a valid hex nor a value");
        }

        private static string JsonString(string value) =>
            "\"" + (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }

    /// <summary>IANA-754 bit helpers: the table's only authority for a float is its 8 hex digits.</summary>
    public static class HousePlacementPinFloats
    {
        public static string ToHex(float value) =>
            "0x" + BitConverter.SingleToInt32Bits(value).ToString("X8", CultureInfo.InvariantCulture);

        public static bool TryFromHex(string hex, out float value)
        {
            value = 0f;
            var text = hex ?? string.Empty;
            if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                text = text.Substring(2);
            if (text.Length != 8 ||
                !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits))
                return false;

            value = BitConverter.Int32BitsToSingle(unchecked((int)bits));
            return true;
        }

        public static float FromHex(string hex) =>
            TryFromHex(hex, out var value)
                ? value
                : throw new FormatException("not an 8-digit float hex: " + hex);
    }

    /// <summary>Small pure decisions the editor capture and regenerate report share with the tests.</summary>
    public static class HousePlacementPinPolicy
    {
        public const float DoorYawToleranceDegrees = 0.01f;

        /// <summary>Capture must not overwrite a slot table unless the caller explicitly forces it.</summary>
        public static bool ShouldRefuseCapture(bool fileExists, bool force) => fileExists && !force;

        /// <summary>Null when the door still matches the pin, otherwise the report's failure reason.</summary>
        public static string DoorYawMismatchReason(bool hasAnchor, float anchorYaw, float pinnedYaw)
        {
            if (!hasAnchor)
                return "door-yaw-changed anchor=missing pinned=" + Format(pinnedYaw);

            if (Math.Abs(anchorYaw - pinnedYaw) <= DoorYawToleranceDegrees)
                return null;

            return "door-yaw-changed anchor=" + Format(anchorYaw) + " pinned=" + Format(pinnedYaw);
        }

        /// <summary>Null when the overwritten prefab still carries the path stem, otherwise the reason.</summary>
        public static string NameMismatchReason(string expected, string actual) =>
            string.Equals(expected, actual, StringComparison.Ordinal)
                ? null
                : "name-changed expected=" + expected + " actual=" + actual;

        private static string Format(float value) =>
            value.ToString("0.###", CultureInfo.InvariantCulture);
    }
}
