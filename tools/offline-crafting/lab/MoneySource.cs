// Read-only view of Money's 22 ItemDefinitions at LabPaths.MoneySnapshot. M3 checks h-j compare
// Crafting's documents against this snapshot; nothing is copied and nothing is written.
using System;
using System.Collections.Generic;

namespace Zombera.OfflineCrafting.Lab
{
    public sealed class MoneyItemAsset
    {
        public string Path;
        public string ItemId;
        public string Guid;
    }

    public sealed class MoneySource
    {
        public readonly List<string> Files = new List<string>();
        public readonly List<MoneyItemAsset> Items = new List<MoneyItemAsset>();
        public readonly List<KeyValuePair<string, string>> MetaGuids =
            new List<KeyValuePair<string, string>>();
        public readonly List<string> Errors = new List<string>();

        public int AssetCount
        {
            get
            {
                var count = 0;
                foreach (var file in Files)
                {
                    if (file.EndsWith(".asset", StringComparison.Ordinal))
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public static MoneySource Load()
        {
            var source = new MoneySource();
            var roots = new[] { LabPaths.MoneyItemRoot, LabPaths.MoneyItemRoot + ".meta" };
            List<string> files;
            string error;
            if (!LabGit.TryListTreeAt(
                    LabPaths.MoneyWorktree, LabPaths.MoneySnapshot, roots, out files, out error))
            {
                source.Errors.Add(error);
                return source;
            }

            source.Files.AddRange(files);
            var ids = GrepMap(source, "^  itemId:", "itemId:", roots);
            var guids = GrepMap(source, "^guid:", "guid:", roots);
            foreach (var pair in guids)
            {
                if (pair.Key.EndsWith(".meta", StringComparison.Ordinal))
                {
                    source.MetaGuids.Add(pair);
                }
            }

            foreach (var file in files)
            {
                if (!file.EndsWith(".asset", StringComparison.Ordinal))
                {
                    continue;
                }

                string id;
                if (!ids.TryGetValue(file, out id))
                {
                    source.Errors.Add("money asset has no itemId: " + file);
                    continue;
                }

                string guid;
                if (!guids.TryGetValue(file + ".meta", out guid))
                {
                    source.Errors.Add("money asset has no .meta guid: " + file);
                }

                source.Items.Add(new MoneyItemAsset { Path = file, ItemId = id, Guid = guid ?? "" });
            }

            return source;
        }

        private static Dictionary<string, string> GrepMap(
            MoneySource source, string pattern, string key, string[] roots)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            List<string> lines;
            string error;
            if (!LabGit.TryGrepAt(
                    LabPaths.MoneyWorktree, LabPaths.MoneySnapshot, pattern, roots, out lines, out error))
            {
                source.Errors.Add(error);
                return map;
            }

            foreach (var line in lines)
            {
                string path;
                string content;
                if (!TryParse(line, out path, out content))
                {
                    continue;
                }

                var index = content.IndexOf(key, StringComparison.Ordinal);
                if (index < 0)
                {
                    continue;
                }

                var value = content.Substring(index + key.Length).Trim();
                if (value.Length > 0)
                {
                    map[path] = value;
                }
            }

            return map;
        }

        // git grep with a revision prints "<rev>:<path>:<line>:<content>"; asset paths contain no ':'.
        private static bool TryParse(string line, out string path, out string content)
        {
            path = null;
            content = null;
            var prefix = LabPaths.MoneySnapshot + ":";
            if (!line.StartsWith(prefix, StringComparison.Ordinal))
            {
                return false;
            }

            var rest = line.Substring(prefix.Length);
            var first = rest.IndexOf(':');
            if (first < 0)
            {
                return false;
            }

            path = rest.Substring(0, first);
            var second = rest.IndexOf(':', first + 1);
            if (second < 0)
            {
                return false;
            }

            content = rest.Substring(second + 1);
            return true;
        }
    }
}
