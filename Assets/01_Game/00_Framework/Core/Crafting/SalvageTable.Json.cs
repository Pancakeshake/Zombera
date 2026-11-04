// C6 shipped-table loader: salvage.json is authored by the lab and shipped under Resources, so the
// runtime needs the same parser the lab uses. Dependency-free (MiniJson) to keep the core engine-free.
using System.Collections.Generic;

namespace Zombera.Crafting
{
    public sealed partial class SalvageTable
    {
        private const string ByDefKey = "byDefId";
        private const string ByTagKey = "byTag";
        private const string ByRoleKey = "byRole";

        /// <summary>Parses the shipped <c>salvage.json</c> into a table; errors are reported, never thrown.</summary>
        public static SalvageTable Parse(string json, out List<string> errors)
        {
            errors = new List<string>();
            var table = new SalvageTable();
            if (string.IsNullOrEmpty(json))
            {
                errors.Add("salvage.json: empty document");
                return table;
            }

            Dictionary<string, object> root;
            try
            {
                root = MiniJson.Parse(json) as Dictionary<string, object>;
            }
            catch (MiniJsonException exception)
            {
                errors.Add("salvage.json: " + exception.Message);
                return table;
            }

            if (root == null)
            {
                errors.Add("salvage.json: root must be an object");
                return table;
            }

            ReadSection(table, root, ByDefKey, "defId", errors);
            ReadSection(table, root, ByTagKey, "tag", errors);
            ReadSection(table, root, ByRoleKey, "role", errors);
            return table;
        }

        private static void ReadSection(
            SalvageTable table,
            Dictionary<string, object> root,
            string arrayKey,
            string keyField,
            List<string> errors)
        {
            object rawArray;
            if (!root.TryGetValue(arrayKey, out rawArray) || rawArray == null)
            {
                errors.Add("salvage.json: missing '" + arrayKey + "' array");
                return;
            }

            var array = rawArray as List<object>;
            if (array == null)
            {
                errors.Add("salvage.json: '" + arrayKey + "' must be an array");
                return;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var entry = array[i] as Dictionary<string, object>;
                if (entry == null)
                {
                    errors.Add("salvage.json: " + arrayKey + "[" + i + "] must be an object");
                    continue;
                }

                var key = ReadString(entry, keyField);
                if (string.IsNullOrEmpty(key))
                {
                    errors.Add("salvage.json: " + arrayKey + "[" + i + "] has no '" + keyField + "'");
                    continue;
                }

                List<SalvageLine> lines;
                if (!ReadLines(entry, arrayKey + "[" + i + "]", errors, out lines))
                {
                    continue;
                }

                AddLines(table, arrayKey, key, lines);
            }
        }

        private static void AddLines(SalvageTable table, string arrayKey, string key, List<SalvageLine> lines)
        {
            var array = lines.ToArray();
            if (string.Equals(arrayKey, ByDefKey, System.StringComparison.Ordinal))
            {
                table.AddDef(key, array);
            }
            else if (string.Equals(arrayKey, ByTagKey, System.StringComparison.Ordinal))
            {
                table.AddTag(key, array);
            }
            else
            {
                table.AddRole(key, array);
            }
        }

        private static bool ReadLines(
            Dictionary<string, object> entry,
            string prefix,
            List<string> errors,
            out List<SalvageLine> lines)
        {
            lines = new List<SalvageLine>();
            object rawLines;
            if (!entry.TryGetValue("lines", out rawLines) || rawLines == null)
            {
                errors.Add("salvage.json: " + prefix + " has no 'lines' array");
                return false;
            }

            var array = rawLines as List<object>;
            if (array == null)
            {
                errors.Add("salvage.json: " + prefix + ".lines must be an array");
                return false;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var line = array[i] as Dictionary<string, object>;
                if (line == null)
                {
                    errors.Add("salvage.json: " + prefix + ".lines[" + i + "] must be an object");
                    continue;
                }

                var defId = ReadString(line, "defId");
                if (string.IsNullOrEmpty(defId))
                {
                    errors.Add("salvage.json: " + prefix + ".lines[" + i + "] has no defId");
                    continue;
                }

                var min = ReadInt(line, "min");
                var max = ReadInt(line, "max");
                if (min > max)
                {
                    errors.Add("salvage.json: " + prefix + "." + defId + " min " + min + " > max " + max);
                }

                lines.Add(SalvageLine.Create(defId, min, max));
            }

            return true;
        }

        private static string ReadString(Dictionary<string, object> obj, string key)
        {
            object raw;
            return obj.TryGetValue(key, out raw) ? raw as string : null;
        }

        private static int ReadInt(Dictionary<string, object> obj, string key)
        {
            object raw;
            if (!obj.TryGetValue(key, out raw) || raw == null)
            {
                return 0;
            }

            if (raw is double)
            {
                return (int)System.Math.Round((double)raw);
            }

            if (raw is long)
            {
                return (int)(long)raw;
            }

            return 0;
        }
    }
}
