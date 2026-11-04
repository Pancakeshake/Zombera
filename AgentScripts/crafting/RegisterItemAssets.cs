// Appends ONLY one member's ItemDefinitions to ItemSaveRegistry - no weapon rebuild, no scene work.
// Crafting = 43 items in 4 folders; Money = 22 items under Consumables (FindAssets also searches subfolders).
// unity command run_script --file <this> --entry Zombera.AgentScripts.RegisterItemAssets.CheckAll
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using Zombera.Inventory;

namespace Zombera.AgentScripts
{
    public static class RegisterItemAssets
    {
        private const string RegistryPath = "Assets/02_Shared/ScriptableObjects/Items/ItemSaveRegistry.asset";

        private sealed class Member
        {
            public string Name;
            public string[] Folders;
            public int Expected;
        }

        private static readonly Member Crafting = new Member
        {
            Name = "Crafting",
            Expected = 43,
            Folders = new[]
            {
                "Assets/02_Shared/ScriptableObjects/Items/Crafting/Materials",
                "Assets/02_Shared/ScriptableObjects/Items/Crafting/Tools",
                "Assets/02_Shared/ScriptableObjects/Items/Crafting/Medical",
                "Assets/02_Shared/ScriptableObjects/Items/Crafting/Traps"
            }
        };

        private static readonly Member Money = new Member
        {
            Name = "Money",
            Expected = 22,
            Folders = new[] { "Assets/02_Shared/ScriptableObjects/Items/Consumables" }
        };

        private sealed class Scan
        {
            public Member Member;
            public ItemSaveRegistry Registry;
            public readonly List<ItemDefinition> Found = new();
            public readonly List<ItemDefinition> Missing = new();
            public readonly List<string> Problems = new();
            public readonly List<string> Collisions = new();
            public int Already;
            public bool Refuse => Problems.Count > 0 || Collisions.Count > 0 || Found.Count != Member.Expected;
        }

        public static string CheckCrafting() => Check(Crafting);

        public static string ApplyCrafting() => Apply(Crafting);

        public static string VerifyCrafting() => Verify(Crafting);

        public static string CheckMoney() => Check(Money);

        public static string ApplyMoney() => Apply(Money);

        public static string VerifyMoney() => Verify(Money);

        public static string CheckAll()
        {
            var crafting = BuildScan(Crafting);
            var money = BuildScan(Money);
            var sb = new StringBuilder();
            sb.Append(FormatCheck(crafting));
            sb.AppendLine();
            sb.Append(FormatCheck(money));
            sb.AppendLine();
            AppendCrossMember(sb, crafting.Found, money.Found);
            return sb.ToString();
        }

        private static string Check(Member member) => FormatCheck(BuildScan(member));

        private static string FormatCheck(Scan scan)
        {
            var sb = new StringBuilder();
            sb.AppendLine("CHECK [" + scan.Member.Name + "] registry=" + RegistryPath);
            sb.AppendLine("found=" + scan.Found.Count + " expected=" + scan.Member.Expected);
            sb.AppendLine("alreadyInRegistry=" + scan.Already + " missing=" + scan.Missing.Count);
            AppendList(sb, "itemIds", Items(scan.Found));
            AppendList(sb, "collisions", scan.Collisions);
            AppendList(sb, "problems", scan.Problems);
            sb.Append("RESULT [").Append(scan.Member.Name).Append("]: ")
                .Append(scan.Refuse ? "PROBLEMS (Apply will refuse)" : "OK");
            return sb.ToString();
        }

        private static string Apply(Member member)
        {
            var scan = BuildScan(member);
            if (scan.Refuse)
            {
                var sb = new StringBuilder("REFUSED [" + member.Name + "]: nothing was written.\n");
                sb.AppendLine("found=" + scan.Found.Count + " expected=" + member.Expected);
                AppendList(sb, "collisions", scan.Collisions);
                AppendList(sb, "problems", scan.Problems);
                return sb.ToString().TrimEnd();
            }

            if (scan.Missing.Count == 0)
                return "APPLY [" + member.Name + "]: nothing to do - all " + scan.Found.Count +
                       " items already registered (no write).";

            foreach (var item in scan.Missing) scan.Registry.items.Add(item);
            scan.Registry.Initialize();
            EditorUtility.SetDirty(scan.Registry);
            AssetDatabase.SaveAssetIfDirty(scan.Registry);
            return "APPLY [" + member.Name + "]: appended=" + scan.Missing.Count + " alreadyPresent=" + scan.Already +
                   " registryTotal=" + scan.Registry.items.Count + "\nsaved=" + RegistryPath;
        }

        private static string Verify(Member member)
        {
            var scan = BuildScan(member);
            var sb = new StringBuilder("VERIFY [" + member.Name + "]\n");
            if (scan.Registry == null) return sb.Append("RESULT [").Append(member.Name)
                .Append("]: FAIL - registry missing").ToString();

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
            sb.AppendLine("resolved=" + passes + "/" + member.Expected + " found=" + scan.Found.Count);
            var pass = passes == member.Expected && scan.Found.Count == member.Expected && duplicates.Count == 0;
            sb.Append("RESULT [").Append(member.Name).Append("]: ").Append(pass ? "PASS" : "FAIL");
            return sb.ToString();
        }

        private static Scan BuildScan(Member member)
        {
            var scan = new Scan { Member = member };
            scan.Registry = AssetDatabase.LoadAssetAtPath<ItemSaveRegistry>(RegistryPath);
            if (scan.Registry == null) scan.Problems.Add("registry missing: " + RegistryPath);

            scan.Found.AddRange(Collect(member, scan));
            scan.Collisions.AddRange(FindCollisions(scan.Found));
            if (scan.Registry == null) return scan;

            foreach (var item in scan.Found)
            {
                if (scan.Registry.items.Contains(item)) scan.Already++;
                else scan.Missing.Add(item);
            }

            return scan;
        }

        private static List<ItemDefinition> Collect(Member member, Scan scan)
        {
            var byPath = new SortedDictionary<string, ItemDefinition>(StringComparer.Ordinal);
            foreach (var folder in member.Folders)
            {
                if (!AssetDatabase.IsValidFolder(folder)) { scan.Problems.Add("folder missing: " + folder); continue; }
                foreach (var guid in AssetDatabase.FindAssets("t:ItemDefinition", new[] { folder }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (byPath.ContainsKey(path)) continue;
                    var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(path);
                    if (item == null) { scan.Problems.Add("load failed: " + path); continue; }
                    if (string.IsNullOrWhiteSpace(item.itemId)) scan.Problems.Add("empty itemId: " + path);
                    byPath[path] = item;
                }
            }

            return new List<ItemDefinition>(byPath.Values);
        }

        private static List<string> FindCollisions(List<ItemDefinition> ours)
        {
            var byId = new Dictionary<string, List<ItemDefinition>>(StringComparer.OrdinalIgnoreCase);
            foreach (var guid in AssetDatabase.FindAssets("t:ItemDefinition"))
            {
                var item = AssetDatabase.LoadAssetAtPath<ItemDefinition>(AssetDatabase.GUIDToAssetPath(guid));
                if (item == null || string.IsNullOrWhiteSpace(item.itemId)) continue;
                if (!byId.TryGetValue(item.itemId, out var list))
                    byId[item.itemId] = list = new List<ItemDefinition>();
                if (!list.Contains(item)) list.Add(item);
            }

            var pairs = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in ours)
            {
                if (string.IsNullOrWhiteSpace(item.itemId) || !byId.TryGetValue(item.itemId, out var list)) continue;
                foreach (var other in list)
                {
                    if (other == item) continue;
                    var a = AssetDatabase.GetAssetPath(item);
                    var b = AssetDatabase.GetAssetPath(other);
                    var lo = string.CompareOrdinal(a, b) <= 0 ? a : b;
                    var hi = lo == a ? b : a;
                    var pair = item.itemId.ToLowerInvariant() + ": " + lo + " <-> " + hi;
                    if (seen.Add(pair)) pairs.Add(pair);
                }
            }

            return pairs;
        }

        private static void AppendCrossMember(
            StringBuilder sb, List<ItemDefinition> crafting, List<ItemDefinition> money)
        {
            var byId = new Dictionary<string, List<ItemDefinition>>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in money)
            {
                if (string.IsNullOrWhiteSpace(item.itemId)) continue;
                if (!byId.TryGetValue(item.itemId, out var list))
                    byId[item.itemId] = list = new List<ItemDefinition>();
                list.Add(item);
            }

            var pairs = new List<string>();
            foreach (var item in crafting)
            {
                if (string.IsNullOrWhiteSpace(item.itemId) || !byId.TryGetValue(item.itemId, out var list)) continue;
                foreach (var other in list)
                {
                    pairs.Add(item.itemId.ToLowerInvariant() + ": crafting " + AssetDatabase.GetAssetPath(item) +
                              " <-> money " + AssetDatabase.GetAssetPath(other));
                }
            }

            sb.AppendLine("CROSS-MEMBER itemId collisions=" + pairs.Count);
            if (pairs.Count == 0) sb.AppendLine("  (none)");
            foreach (var pair in pairs) sb.AppendLine("  " + pair);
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

        private static List<string> Items(List<ItemDefinition> items)
        {
            var lines = new List<string>(items.Count);
            foreach (var item in items) lines.Add(item.itemId + "  " + AssetDatabase.GetAssetPath(item));
            return lines;
        }

        private static void AppendList(StringBuilder sb, string label, List<string> lines)
        {
            sb.AppendLine(label + "=" + lines.Count);
            if (lines.Count == 0) { sb.AppendLine("  (none)"); return; }
            foreach (var line in lines) sb.AppendLine("  " + line);
        }
    }
}
