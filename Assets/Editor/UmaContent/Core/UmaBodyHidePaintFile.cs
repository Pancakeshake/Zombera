#if UNITY_EDITOR
// UmaBodyHidePaintFile.cs
// The record files beside <Item>_bodyhide.json: <Item>_bodyhide.written.json and
// <Item>_bodyhide.user.json. Pure System.IO/JSON code, so the logic harness can exercise it without
// Unity. Both files use one array of slot records and sorted triangle indices, for a stable diff.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Zombera.Editor
{
    /// <summary>Reads and writes the two body-hide paint records.</summary>
    public static class UmaBodyHidePaintFile
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public static string WrittenPath(string maskPath)
        {
            return SiblingPath(maskPath, ".written.json");
        }

        public static string UserPath(string maskPath)
        {
            return SiblingPath(maskPath, ".user.json");
        }

        public static string StaleUserPath(string maskPath)
        {
            return SiblingPath(maskPath, ".user.stale.json");
        }

        // ---------------------------------------------------------------- written record

        public static bool TryReadWritten(
            string path,
            out Dictionary<string, UmaBodyHideWrittenSlot> slots,
            out string error)
        {
            slots = new Dictionary<string, UmaBodyHideWrittenSlot>(StringComparer.Ordinal);
            if (!TryReadSlots(path, out var array, out error))
                return false;
            if (array == null)
                return true;

            for (var i = 0; i < array.Count; i++)
            {
                if (!TryWrittenSlot(array[i], out var slot, out error))
                    return false;
                if (slots.ContainsKey(slot.SlotName))
                {
                    error = "written record repeats slot '" + slot.SlotName + "'";
                    return false;
                }

                slots.Add(slot.SlotName, slot);
            }

            return true;
        }

        public static bool TryWriteWritten(
            string path,
            IEnumerable<UmaBodyHideWrittenSlot> slots,
            out string error)
        {
            try
            {
                File.WriteAllText(path, BuildWritten(slots), Utf8NoBom);
                error = null;
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                error = "could not write " + path + ": " + exception.Message;
                return false;
            }
        }

        // ---------------------------------------------------------------- user record

        public static bool TryReadUser(
            string path,
            out Dictionary<string, UmaBodyHideUserSlot> slots,
            out string error)
        {
            slots = new Dictionary<string, UmaBodyHideUserSlot>(StringComparer.Ordinal);
            if (!TryReadSlots(path, out var array, out error))
                return false;
            if (array == null)
                return true;

            for (var i = 0; i < array.Count; i++)
            {
                if (!TryUserSlot(array[i], out var slot, out error))
                    return false;
                if (slots.ContainsKey(slot.SlotName))
                {
                    error = "user record repeats slot '" + slot.SlotName + "'";
                    return false;
                }

                slots.Add(slot.SlotName, slot);
            }

            return true;
        }

        public static bool TryWriteUser(
            string path,
            IEnumerable<UmaBodyHideUserSlot> slots,
            out string error)
        {
            try
            {
                File.WriteAllText(path, BuildUser(slots), Utf8NoBom);
                error = null;
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                error = "could not write " + path + ": " + exception.Message;
                return false;
            }
        }

        /// <summary>Copies the old user file aside before a triangle-count change discards its delta.</summary>
        public static bool TryArchiveUserFile(string userPath, string stalePath, out bool archived, out string error)
        {
            archived = false;
            error = null;
            if (string.IsNullOrEmpty(userPath) || !File.Exists(userPath))
                return true;

            try
            {
                File.Copy(userPath, stalePath, true);
                archived = true;
                return true;
            }
            catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
            {
                error = "could not keep the old user file at " + stalePath + ": " + exception.Message;
                return false;
            }
        }

        // ---------------------------------------------------------------- parsing

        private static bool TryReadSlots(string path, out List<JsonValue> slots, out string error)
        {
            slots = null;
            error = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return true;

            JsonValue root;
            try
            {
                root = new JsonReader(File.ReadAllText(path)).Parse();
            }
            catch (Exception exception) when (exception is IOException ||
                                               exception is UnauthorizedAccessException ||
                                               exception is FormatException)
            {
                error = "could not read " + path + ": " + exception.Message;
                return false;
            }

            if (root.Kind != JsonKind.Object)
            {
                error = path + ": the root must be a JSON object";
                return false;
            }

            if (!root.Object.TryGetValue("slots", out var value) || value.Kind != JsonKind.Array)
            {
                error = path + ": 'slots' must be an array";
                return false;
            }

            slots = value.Array;
            return true;
        }

        private static bool TryWrittenSlot(JsonValue node, out UmaBodyHideWrittenSlot slot, out string error)
        {
            slot = null;
            if (!TrySlotHeader(node, out var name, out var triangleCount, out error))
                return false;
            if (!TryIndexArray(node, "hidden", triangleCount, out var hidden, out error))
                return false;

            slot = new UmaBodyHideWrittenSlot(name, triangleCount, hidden);
            return true;
        }

        private static bool TryUserSlot(JsonValue node, out UmaBodyHideUserSlot slot, out string error)
        {
            slot = null;
            if (!TrySlotHeader(node, out var name, out var triangleCount, out error))
                return false;
            if (!TryIndexArray(node, "added", triangleCount, out var added, out error) ||
                !TryIndexArray(node, "removed", triangleCount, out var removed, out error))
                return false;

            var addedSet = new HashSet<int>(added);
            for (var i = 0; i < removed.Length; i++)
            {
                if (addedSet.Contains(removed[i]))
                {
                    error = "slot '" + name + "': index " + removed[i] + " is in both added and removed";
                    return false;
                }
            }

            slot = new UmaBodyHideUserSlot(name, triangleCount, added, removed);
            return true;
        }

        private static bool TrySlotHeader(
            JsonValue node,
            out string name,
            out int triangleCount,
            out string error)
        {
            name = null;
            triangleCount = 0;
            if (node.Kind != JsonKind.Object)
            {
                error = "every slot record must be a JSON object";
                return false;
            }

            if (!node.Object.TryGetValue("slotName", out var nameNode) ||
                nameNode.Kind != JsonKind.String || nameNode.Text.Length == 0)
            {
                error = "slot record has no non-empty 'slotName'";
                return false;
            }

            name = nameNode.Text;
            if (!TryInt(node, "triangleCount", out triangleCount, out error))
                return false;
            if (triangleCount < 0)
            {
                error = "slot '" + name + "': triangleCount is negative";
                return false;
            }

            return true;
        }

        private static bool TryIndexArray(
            JsonValue node,
            string key,
            int triangleCount,
            out int[] values,
            out string error)
        {
            values = Array.Empty<int>();
            error = null;
            if (!node.Object.TryGetValue(key, out var array) || array.Kind != JsonKind.Array)
            {
                error = "slot record: '" + key + "' must be an array";
                return false;
            }

            var set = new HashSet<int>();
            for (var i = 0; i < array.Array.Count; i++)
            {
                if (!TryIntElement(array.Array[i], out var value, out error))
                    return false;
                if (value < 0 || value >= triangleCount)
                {
                    error = "'" + key + "' index " + value + " is outside 0.." + (triangleCount - 1);
                    return false;
                }

                if (!set.Add(value))
                {
                    error = "'" + key + "' repeats index " + value;
                    return false;
                }
            }

            values = new int[set.Count];
            set.CopyTo(values);
            Array.Sort(values);
            return true;
        }

        private static bool TryInt(JsonValue node, string key, out int value, out string error)
        {
            if (!node.Object.TryGetValue(key, out var field))
            {
                value = 0;
                error = "'" + key + "' is missing";
                return false;
            }

            return TryIntElement(field, out value, out error);
        }

        private static bool TryIntElement(JsonValue node, out int value, out string error)
        {
            value = 0;
            error = null;
            if (node.Kind != JsonKind.Number ||
                !int.TryParse(node.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                error = "expected an integer, got " + (node.Text ?? node.Kind.ToString());
                return false;
            }

            return true;
        }

        // ---------------------------------------------------------------- writing

        private static string BuildWritten(IEnumerable<UmaBodyHideWrittenSlot> slots)
        {
            var ordered = new List<UmaBodyHideWrittenSlot>(slots ?? Array.Empty<UmaBodyHideWrittenSlot>());
            ordered.Sort((left, right) => string.CompareOrdinal(left.SlotName, right.SlotName));
            var builder = new StringBuilder();
            builder.Append("{\n  \"slots\": [");
            for (var i = 0; i < ordered.Count; i++)
            {
                builder.Append(i == 0 ? "\n" : ",\n");
                builder.Append("    {\n      \"slotName\": ");
                AppendString(builder, ordered[i].SlotName);
                builder.Append(",\n      \"triangleCount\": ");
                builder.Append(ordered[i].TriangleCount.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\n      \"hidden\": ");
                AppendArray(builder, ordered[i].Hidden);
                builder.Append("\n    }");
            }

            builder.Append(ordered.Count == 0 ? "]\n}\n" : "\n  ]\n}\n");
            return builder.ToString();
        }

        private static string BuildUser(IEnumerable<UmaBodyHideUserSlot> slots)
        {
            var ordered = new List<UmaBodyHideUserSlot>(slots ?? Array.Empty<UmaBodyHideUserSlot>());
            ordered.Sort((left, right) => string.CompareOrdinal(left.SlotName, right.SlotName));
            var builder = new StringBuilder();
            builder.Append("{\n  \"slots\": [");
            for (var i = 0; i < ordered.Count; i++)
            {
                builder.Append(i == 0 ? "\n" : ",\n");
                builder.Append("    {\n      \"slotName\": ");
                AppendString(builder, ordered[i].SlotName);
                builder.Append(",\n      \"triangleCount\": ");
                builder.Append(ordered[i].TriangleCount.ToString(CultureInfo.InvariantCulture));
                builder.Append(",\n      \"added\": ");
                AppendArray(builder, ordered[i].Added);
                builder.Append(",\n      \"removed\": ");
                AppendArray(builder, ordered[i].Removed);
                builder.Append("\n    }");
            }

            builder.Append(ordered.Count == 0 ? "]\n}\n" : "\n  ]\n}\n");
            return builder.ToString();
        }

        private static void AppendArray(StringBuilder builder, int[] values)
        {
            builder.Append('[');
            for (var i = 0; i < values.Length; i++)
            {
                if (i > 0)
                    builder.Append(", ");
                builder.Append(values[i].ToString(CultureInfo.InvariantCulture));
            }

            builder.Append(']');
        }

        private static void AppendString(StringBuilder builder, string value)
        {
            builder.Append('"');
            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                switch (c)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\b':
                        builder.Append("\\b");
                        break;
                    case '\f':
                        builder.Append("\\f");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (c < ' ')
                            builder.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            builder.Append(c);
                        break;
                }
            }

            builder.Append('"');
        }

        private static string SiblingPath(string maskPath, string suffix)
        {
            var folder = Path.GetDirectoryName(maskPath);
            var name = Path.GetFileNameWithoutExtension(maskPath);
            return Path.Combine(string.IsNullOrEmpty(folder) ? string.Empty : folder, name + suffix);
        }
    }
}
#endif
