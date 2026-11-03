#if UNITY_EDITOR
// UmaBodyHideMask.cs
// The body-hide mask FILE: its model, the BodyHideRequired.txt parser, and the mask reader.
//
// Everything in this file is deliberately free of UnityEngine/UnityEditor types, so the reader can be
// exercised without a Unity editor. The Decide table lives in UmaBodyHideRules.cs and the JSON
// tokenizer in UmaJsonReader.cs; both are pure for the same reason. Reading the file from disk is a
// thin TryRead wrapper so a caller can hand the result to either the new stage or ResolveHides.
//
// The schema is the one ApplyGarmentHide.cs already consumes:
//   {cell, race, params, slots:{<slot>:{triangleCount, hiddenCount, hidden:[...]}}}
// Numbers that name a triangle are parsed as INTEGERS, not as double: a double round-trip is how a
// mask index silently moves by one and hides the wrong triangle.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Zombera.Editor
{
    /// <summary>One body slot's hide, exactly as the offline mask records it.</summary>
    public sealed class UmaBodyHideSlot
    {
        public UmaBodyHideSlot(string slotName, int triangleCount, int[] hidden)
        {
            SlotName = slotName;
            TriangleCount = triangleCount;
            Hidden = hidden ?? Array.Empty<int>();
        }

        public string SlotName { get; }

        public int TriangleCount { get; }

        public int[] Hidden { get; }

        public int HiddenCount => Hidden.Length;
    }

    /// <summary>A parsed <c>&lt;Item&gt;_bodyhide.json</c>.</summary>
    public sealed class UmaBodyHideMask
    {
        public UmaBodyHideMask(string cell, string race, IReadOnlyList<UmaBodyHideSlot> slots)
        {
            Cell = cell;
            Race = race;
            Slots = slots ?? Array.Empty<UmaBodyHideSlot>();
        }

        public string Cell { get; }

        public string Race { get; }

        public IReadOnlyList<UmaBodyHideSlot> Slots { get; }

        public bool IsEmpty => Slots.Count == 0;

        /// <summary>True when the mask has an entry for <paramref name="slotName" />.</summary>
        public bool Covers(string slotName)
        {
            for (var i = 0; i < Slots.Count; i++)
            {
                if (string.Equals(Slots[i].SlotName, slotName, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        /// <summary>Project-relative path of the mask, beside the model the way the textures are.</summary>
        public static string RelativePath(string itemFolder, string itemName)
        {
            var folder = (itemFolder ?? string.Empty).Replace('\\', '/').TrimEnd('/');
            return folder + "/Model/" + itemName + "_bodyhide.json";
        }

        /// <summary>
        ///     Reads <c>BodyHideRequired.txt</c>: one item per line, blank lines and <c>#</c> comments ignored.
        ///     Ordinal comparison, because item names are asset names and case is part of the name.
        /// </summary>
        public static HashSet<string> ParseRequired(IEnumerable<string> lines)
        {
            var items = new HashSet<string>(StringComparer.Ordinal);
            if (lines == null)
                return items;

            foreach (var raw in lines)
            {
                if (raw == null)
                    continue;

                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#')
                    continue;

                items.Add(line);
            }

            return items;
        }

        /// <summary>Reads and parses a mask. A missing file, bad JSON or an invalid index is an error.</summary>
        public static bool TryRead(string absolutePath, out UmaBodyHideMask mask, out string error)
        {
            mask = null;
            if (string.IsNullOrEmpty(absolutePath) || !File.Exists(absolutePath))
            {
                error = "file not found: " + absolutePath;
                return false;
            }

            string text;
            try
            {
                text = File.ReadAllText(absolutePath);
            }
            catch (IOException exception)
            {
                error = "could not read " + absolutePath + ": " + exception.Message;
                return false;
            }
            catch (UnauthorizedAccessException exception)
            {
                error = "could not read " + absolutePath + ": " + exception.Message;
                return false;
            }

            return TryParse(text, out mask, out error);
        }

        /// <summary>Parses the mask schema. Pure: no Unity object is involved.</summary>
        public static bool TryParse(string text, out UmaBodyHideMask mask, out string error)
        {
            mask = null;
            error = null;

            JsonValue root;
            try
            {
                root = new JsonReader(text).Parse();
            }
            catch (FormatException exception)
            {
                error = exception.Message;
                return false;
            }

            if (root.Kind != JsonKind.Object)
            {
                error = "the mask root must be a JSON object";
                return false;
            }

            if (!TryString(root, "cell", out var cell, out error) ||
                !TryString(root, "race", out var race, out error))
                return false;

            if (!root.Object.TryGetValue("slots", out var slotsValue) || slotsValue.Kind != JsonKind.Object)
            {
                error = "'slots' must be a JSON object";
                return false;
            }

            var slots = new List<UmaBodyHideSlot>(slotsValue.Object.Count);
            foreach (var pair in slotsValue.Object)
            {
                if (!TrySlot(pair.Key, pair.Value, out var slot, out error))
                    return false;
                slots.Add(slot);
            }

            mask = new UmaBodyHideMask(cell, race, slots);
            return true;
        }

        private static bool TrySlot(string name, JsonValue value, out UmaBodyHideSlot slot, out string error)
        {
            slot = null;
            if (value.Kind != JsonKind.Object)
            {
                error = "slot '" + name + "' must be a JSON object";
                return false;
            }

            if (!TryInt(value, "triangleCount", out var triangleCount, out error) ||
                !TryInt(value, "hiddenCount", out var hiddenCount, out error))
            {
                error = "slot '" + name + "': " + error;
                return false;
            }

            if (!value.Object.TryGetValue("hidden", out var hiddenValue) || hiddenValue.Kind != JsonKind.Array)
            {
                error = "slot '" + name + "': 'hidden' must be an array";
                return false;
            }

            var hidden = new int[hiddenValue.Array.Count];
            var seen = new HashSet<int>();
            for (var i = 0; i < hidden.Length; i++)
            {
                if (!TryIntElement(hiddenValue.Array[i], out hidden[i], out error))
                {
                    error = "slot '" + name + "': " + error;
                    return false;
                }

                if (hidden[i] < 0 || hidden[i] >= triangleCount)
                {
                    error = "slot '" + name + "': hidden index " + hidden[i] +
                            " is outside 0.." + (triangleCount - 1);
                    return false;
                }

                if (!seen.Add(hidden[i]))
                {
                    error = "slot '" + name + "': hidden index " + hidden[i] + " is repeated";
                    return false;
                }
            }

            if (hiddenCount != hidden.Length)
            {
                error = "slot '" + name + "': hiddenCount " + hiddenCount + " != " +
                        hidden.Length + " listed index(es)";
                return false;
            }

            slot = new UmaBodyHideSlot(name, triangleCount, hidden);
            return true;
        }

        private static bool TryString(JsonValue root, string key, out string value, out string error)
        {
            value = null;
            if (!root.Object.TryGetValue(key, out var node) || node.Kind != JsonKind.String)
            {
                error = "'" + key + "' must be a string";
                return false;
            }

            value = node.Text;
            error = null;
            return true;
        }

        private static bool TryInt(JsonValue root, string key, out int value, out string error)
        {
            value = 0;
            if (!root.Object.TryGetValue(key, out var node))
            {
                error = "'" + key + "' is missing";
                return false;
            }

            return TryIntElement(node, out value, out error, key);
        }

        private static bool TryIntElement(JsonValue node, out int value, out string error, string key = null)
        {
            value = 0;
            error = null;
            if (node.Kind != JsonKind.Number ||
                !int.TryParse(node.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                error = (key == null ? "expected an integer" : "'" + key + "' must be an integer") +
                        ", got " + (node.Text ?? node.Kind.ToString());
                return false;
            }

            return true;
        }
    }
}
#endif
