// Lab-side loader for the shipped salvage.json. C0 has a SalvageTable but no JSON reader, so this
// file lives in the lab (not Core) and fills C0's table plus the prop-role metadata the table has no
// room for (workMinutes / noiseRadius / tool tags).
using System;
using System.Collections.Generic;
using Zombera.Crafting;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class SalvageLineSpec
    {
        public string DefId = "";
        public int Min;
        public int Max;

        public SalvageLine ToLine()
        {
            return SalvageLine.Create(DefId, Min, Max);
        }
    }

    public sealed class SalvageEntry
    {
        public string Kind = "";      // defId | tag | role
        public string Key = "";
        public List<SalvageLineSpec> Lines = new List<SalvageLineSpec>();
        public int WorkMinutes;
        public float NoiseRadius;
        public List<string> Tools = new List<string>();
    }

    public sealed class SalvageCatalog
    {
        public List<SalvageEntry> ByDefId { get; private set; }
        public List<SalvageEntry> ByTag { get; private set; }
        public List<SalvageEntry> ByRole { get; private set; }
        public List<string> Errors { get; private set; }
        public SalvageTable Table { get; private set; }

        public int TotalEntries
        {
            get { return ByDefId.Count + ByTag.Count + ByRole.Count; }
        }

        public static SalvageCatalog Load(string path)
        {
            var catalog = new SalvageCatalog
            {
                ByDefId = new List<SalvageEntry>(),
                ByTag = new List<SalvageEntry>(),
                ByRole = new List<SalvageEntry>(),
                Errors = new List<string>()
            };

            string text;
            var readErrors = new List<string>();
            var root = JsonAccess.Object(JsonAccess.ParseFile(path, out readErrors, out text));
            catalog.Errors = readErrors;
            if (root == null)
            {
                return catalog;
            }

            ReadSection(root, "byDefId", "defId", catalog.ByDefId, catalog.Errors);
            ReadSection(root, "byTag", "tag", catalog.ByTag, catalog.Errors);
            ReadRoleSection(root, catalog.ByRole, catalog.Errors);
            catalog.Table = BuildTable(catalog.ByDefId, catalog.ByTag, catalog.ByRole);
            return catalog;
        }

        /// <summary>A fresh table from the shipped entries; callers can doctor their own copy.</summary>
        public SalvageTable FreshTable()
        {
            return BuildTable(ByDefId, ByTag, ByRole);
        }

        public static SalvageTable BuildTable(
            List<SalvageEntry> byDefId,
            List<SalvageEntry> byTag,
            List<SalvageEntry> byRole)
        {
            var table = new SalvageTable();
            for (var i = 0; i < byDefId.Count; i++)
            {
                table.AddDef(byDefId[i].Key, ToLines(byDefId[i]));
            }

            for (var i = 0; i < byTag.Count; i++)
            {
                table.AddTag(byTag[i].Key, ToLines(byTag[i]));
            }

            for (var i = 0; i < byRole.Count; i++)
            {
                table.AddRole(byRole[i].Key, ToLines(byRole[i]));
            }

            return table;
        }

        private static SalvageLine[] ToLines(SalvageEntry entry)
        {
            var lines = new SalvageLine[entry.Lines.Count];
            for (var i = 0; i < entry.Lines.Count; i++)
            {
                lines[i] = entry.Lines[i].ToLine();
            }

            return lines;
        }

        private static void ReadSection(
            Dictionary<string, object> root,
            string arrayKey,
            string keyField,
            List<SalvageEntry> destination,
            List<string> errors)
        {
            var array = JsonAccess.Array(Value(root, arrayKey));
            if (array == null)
            {
                errors.Add("salvage.json: missing '" + arrayKey + "' array");
                return;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var raw = JsonAccess.Object(array[i]);
                if (raw == null)
                {
                    errors.Add("salvage.json: " + arrayKey + "[" + i + "] must be an object");
                    continue;
                }

                var entry = ReadEntry(raw, keyField, arrayKey + "[" + i + "]", errors);
                if (entry != null)
                {
                    destination.Add(entry);
                }
            }
        }

        private static void ReadRoleSection(
            Dictionary<string, object> root,
            List<SalvageEntry> destination,
            List<string> errors)
        {
            var array = JsonAccess.Array(Value(root, "byRole"));
            if (array == null)
            {
                errors.Add("salvage.json: missing 'byRole' array");
                return;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var raw = JsonAccess.Object(array[i]);
                if (raw == null)
                {
                    errors.Add("salvage.json: byRole[" + i + "] must be an object");
                    continue;
                }

                var entry = ReadEntry(raw, "role", "byRole[" + i + "]", errors);
                if (entry == null)
                {
                    continue;
                }

                entry.Kind = "role";
                entry.WorkMinutes = JsonAccess.Int(raw, "workMinutes", 0);
                entry.NoiseRadius = (float)JsonAccess.Number(raw, "noiseRadius", 0d);
                entry.Tools = JsonAccess.Strings(raw, "tools");
                destination.Add(entry);
            }
        }

        private static SalvageEntry ReadEntry(
            Dictionary<string, object> raw,
            string keyField,
            string prefix,
            List<string> errors)
        {
            var key = JsonAccess.String(raw, keyField, "");
            if (string.IsNullOrEmpty(key))
            {
                errors.Add("salvage.json: " + prefix + " has no '" + keyField + "'");
                return null;
            }

            var entry = new SalvageEntry
            {
                Kind = keyField == "defId" ? "defId" : (keyField == "tag" ? "tag" : "role"),
                Key = key
            };

            var array = JsonAccess.Array(Value(raw, "lines"));
            if (array == null)
            {
                errors.Add("salvage.json: " + prefix + " has no 'lines' array");
                return null;
            }

            for (var i = 0; i < array.Count; i++)
            {
                var line = JsonAccess.Object(array[i]);
                if (line == null)
                {
                    errors.Add("salvage.json: " + prefix + ".lines[" + i + "] must be an object");
                    continue;
                }

                var spec = new SalvageLineSpec
                {
                    DefId = JsonAccess.String(line, "defId", ""),
                    Min = JsonAccess.Int(line, "min", 0),
                    Max = JsonAccess.Int(line, "max", 0)
                };

                if (string.IsNullOrEmpty(spec.DefId))
                {
                    errors.Add("salvage.json: " + prefix + ".lines[" + i + "] has no defId");
                    continue;
                }

                if (spec.Min > spec.Max)
                {
                    errors.Add("salvage.json: " + prefix + "." + spec.DefId + " min " + spec.Min + " > max " + spec.Max);
                }

                entry.Lines.Add(spec);
            }

            return entry;
        }

        private static object Value(Dictionary<string, object> obj, string key)
        {
            object raw;
            return obj != null && obj.TryGetValue(key, out raw) ? raw : null;
        }
    }
}
