// Appends ONLY the two Money medical ItemDefinitions to ItemSaveRegistry. Append-only, idempotent.
// unity command run_script --file AgentScripts/money/RegisterMedicalItems.cs --entry Zombera.AgentScripts.RegisterMedicalItems.Check
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using Zombera.Inventory;

namespace Zombera.AgentScripts
{
    public static class RegisterMedicalItems
    {
        private const string RegistryPath = "Assets/02_Shared/ScriptableObjects/Items/ItemSaveRegistry.asset";
        private const string MedicalRoot = "Assets/02_Shared/ScriptableObjects/Items/Consumables/Medical";
        private const int Expected = 2;

        private static readonly string[] Ids = { "med_medkit", "med_splint" };

        private sealed class Scan
        {
            public ItemSaveRegistry Registry;
            public readonly List<ItemDefinition> Found = new();
            public readonly List<ItemDefinition> Missing = new();
            public readonly List<string> Problems = new();
            public readonly List<string> Collisions = new();
            public int Already;
            public bool Refuse => Problems.Count > 0 || Collisions.Count > 0 || Found.Count != Expected;
        }

        public static string Check() => FormatCheck(BuildScan());

        public static string Apply()
        {
            var scan = BuildScan();
            if (scan.Refuse)
            {
                var refused = new StringBuilder("REFUSED [Medical]: nothing was written.\n");
                refused.AppendLine("found=" + scan.Found.Count + " expected=" + Expected);
                AppendList(refused, "collisions", scan.Collisions);
                AppendList(refused, "problems", scan.Problems);
                return refused.ToString().TrimEnd();
            }

            if (scan.Missing.Count == 0)
                return "APPLY [Medical]: nothing to do - both items already registered (no write).";

            foreach (var item in scan.Missing) scan.Registry.items.Add(item);
            scan.Registry.Initialize();
            EditorUtility.SetDirty(scan.Registry);
            AssetDatabase.SaveAssetIfDirty(scan.Registry);
            return "APPLY [Medical]: appended=" + scan.Missing.Count + " alreadyPresent=" + scan.Already
                   + " registryTotal=" + scan.Registry.items.Count + "\nsaved=" + RegistryPath;
        }

        public static string Verify()
        {
            var scan = BuildScan();
            var sb = new StringBuilder("VERIFY [Medical]\n");
            if (scan.Registry == null) return sb.Append("RESULT [Medical]: FAIL - registry missing").ToString();
            if (scan.Refuse)
            {
                AppendList(sb, "collisions", scan.Collisions);
                AppendList(sb, "problems", scan.Problems);
                return sb.Append("RESULT [Medical]: FAIL - found=").Append(scan.Found.Count)
                    .Append(" expected=").Append(Expected).ToString();
            }

            scan.Registry.Initialize();
            var passes = 0;
            foreach (var item in scan.Found)
            {
                var resolved = scan.Registry.GetItem(item.itemId);
                var actual = resolved == null ? "<null>" : AssetDatabase.GetAssetPath(resolved);
                var ok = actual == AssetDatabase.GetAssetPath(item);
                if (ok) passes++;
                sb.AppendLine((ok ? "PASS " : "FAIL ") + item.itemId + " -> " + actual);
            }

            var duplicates = Duplicates(scan.Registry);
            AppendList(sb, "duplicateEntries", duplicates);
            sb.AppendLine("resolved=" + passes + "/" + Expected + " found=" + scan.Found.Count
                          + " alreadyInRegistry=" + scan.Already);
            var pass = passes == Expected && scan.Found.Count == Expected && duplicates.Count == 0;
            sb.Append("RESULT [Medical]: ").Append(pass ? "PASS" : "FAIL");
            return sb.ToString();
        }

        private static Scan BuildScan()
        {
            var scan = new Scan
            {
                Registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(RegistryPath)
            };
            if (scan.Registry == null) scan.Problems.Add("registry missing: " + RegistryPath);

            foreach (var id in Ids)
            {
                var path = MedicalRoot + "/" + id + ".asset";
                var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
                if (item == null)
                {
                    scan.Problems.Add("asset missing: " + path);
                    continue;
                }

                if (!string.Equals(item.itemId, id, StringComparison.Ordinal))
                    scan.Problems.Add("itemId mismatch at " + path + ": " + item.itemId);
                scan.Found.Add(item);
            }

            scan.Collisions.AddRange(FindCollisions(scan.Found));
            if (scan.Registry == null) return scan;

            foreach (var item in scan.Found)
            {
                if (scan.Registry.items.Contains(item)) scan.Already++;
                else scan.Missing.Add(item);
            }

            return scan;
        }

        private static List<string> FindCollisions(List<ItemDefinition> ours)
        {
            var wanted = new HashSet<string>(Ids, StringComparer.OrdinalIgnoreCase);
            var byId = new Dictionary<string, List<ItemDefinition>>(StringComparer.OrdinalIgnoreCase);
            foreach (var guid in AssetDatabase.FindAssets("t:ItemDefinition"))
            {
                var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (item == null || string.IsNullOrWhiteSpace(item.itemId) || !wanted.Contains(item.itemId)) continue;
                if (!byId.TryGetValue(item.itemId, out var list))
                    byId[item.itemId] = list = new List<ItemDefinition>();
                if (!list.Contains(item)) list.Add(item);
            }

            var pairs = new List<string>();
            foreach (var item in ours)
            {
                if (!byId.TryGetValue(item.itemId, out var list)) continue;
                foreach (var other in list)
                {
                    if (other == item) continue;
                    var a = AssetDatabase.GetAssetPath(item);
                    var b = AssetDatabase.GetAssetPath(other);
                    var lo = string.CompareOrdinal(a, b) <= 0 ? a : b;
                    var hi = lo == a ? b : a;
                    var pair = item.itemId.ToLowerInvariant() + ": " + lo + " <-> " + hi;
                    if (!pairs.Contains(pair)) pairs.Add(pair);
                }
            }

            return pairs;
        }

        private static List<string> Duplicates(ItemSaveRegistry registry)
        {
            var lines = new List<string>();
            var seen = new HashSet<ItemDefinition>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in registry.items)
            {
                if (item == null) { lines.Add("null entry"); continue; }
                if (!seen.Add(item)) lines.Add("duplicate reference: " + AssetDatabase.GetAssetPath(item));
                else if (!string.IsNullOrWhiteSpace(item.itemId) && !ids.Add(item.itemId))
                    lines.Add("duplicate itemId: " + item.itemId);
            }

            return lines;
        }

        private static string FormatCheck(Scan scan)
        {
            var sb = new StringBuilder();
            sb.AppendLine("CHECK [Medical] registry=" + RegistryPath);
            sb.AppendLine("found=" + scan.Found.Count + " expected=" + Expected);
            sb.AppendLine("alreadyInRegistry=" + scan.Already + " missing=" + scan.Missing.Count);
            AppendList(sb, "collisions", scan.Collisions);
            AppendList(sb, "problems", scan.Problems);
            sb.Append("RESULT [Medical]: ").Append(scan.Refuse ? "PROBLEMS (Apply will refuse)" : "OK");
            return sb.ToString();
        }

        private static void AppendList(StringBuilder sb, string label, List<string> lines)
        {
            sb.AppendLine(label + "=" + lines.Count);
            if (lines.Count == 0) { sb.AppendLine("  (none)"); return; }
            foreach (var line in lines) sb.AppendLine("  " + line);
        }
    }
}
