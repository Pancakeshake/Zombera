using System;
using System.Collections.Generic;
using System.IO;
using Zombera.Inventory;
using Zombera.Props;

namespace Zombera.InventoryLab
{
    /// <summary>
    ///     Writes the I4 container-kind coverage report from the REAL prefab file names.
    /// </summary>
    /// <remarks>
    ///     The table is pure, so this runner is the only place that needs the asset tree. It reports, per room
    ///     folder, how many prefabs each kind matched and which unmatched prefabs still LOOK like storage, so a
    ///     human can extend the table from evidence instead of guessing.
    /// </remarks>
    internal static class KindCoverage
    {
        /// <summary>
        ///     Names that would normally be expected to hold something. A match here means the table has a
        ///     gap; a deliberate decor name (lamp, plant, chair) is not listed.
        /// </summary>
        private static readonly string[] _storageLooking =
        {
            "cabinet", "drawer", "shelf", "chest", "box", "bin", "fridge", "refrigerator",
            "wardrobe", "dresser", "desk", "locker", "trash", "safe", "pantry", "tool",
            "workbench", "crate", "armoire", "hutch", "tallboy", "lowboy", "etagere",
            "bookcase", "linen", "vanity", "cart", "pallet",
        };

        public static void Run(string repoRoot)
        {
            var propsRoot = Path.Combine(repoRoot, "Assets", "02_Shared", "Prefabs", "Props_Per_Room");
            if (!Directory.Exists(propsRoot))
                throw new DirectoryNotFoundException("No prop prefab folder at " + propsRoot);

            var folders = Directory.GetDirectories(propsRoot);
            Array.Sort(folders, StringComparer.OrdinalIgnoreCase);

            var total = 0;
            var matched = 0;
            var unmatchedStorage = 0;
            var byKind = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var roomSections = new List<string>();

            for (var f = 0; f < folders.Length; f++)
            {
                var room = Path.GetFileName(folders[f]);
                var files = Directory.GetFiles(folders[f], "*.prefab", SearchOption.AllDirectories);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);

                var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var unmatched = new List<string>();
                for (var i = 0; i < files.Length; i++)
                {
                    var name = Path.GetFileNameWithoutExtension(files[i]);
                    total++;
                    if (ContainerKindTable.TryMatch(name, out var kind))
                    {
                        matched++;
                        Count(counts, kind.ToString());
                        Count(byKind, kind.ToString());
                    }
                    else if (LooksLikeStorage(name))
                    {
                        unmatched.Add(name);
                    }
                }

                roomSections.Add($"## {room} ({files.Length})");
                roomSections.Add(string.Empty);
                if (counts.Count == 0)
                {
                    roomSections.Add("- matched: none");
                }
                else
                {
                    roomSections.Add("- matched:");
                    foreach (var entry in counts)
                        roomSections.Add($"  - {entry.Key}: {entry.Value}");
                }

                if (unmatched.Count == 0)
                {
                    roomSections.Add("- unmatched storage-looking: none");
                }
                else
                {
                    unmatchedStorage += unmatched.Count;
                    roomSections.Add($"- unmatched storage-looking ({unmatched.Count}):");
                    for (var i = 0; i < unmatched.Count; i++)
                        roomSections.Add("  - `" + unmatched[i] + "`");
                }

                roomSections.Add(string.Empty);
            }

            var lines = new List<string>
            {
                "# I4 container-kind coverage",
                string.Empty,
                "Generated from `Assets/02_Shared/Prefabs/Props_Per_Room/**/*.prefab` by",
                "`dotnet run --project tools/offline-world/inventory-lab -- --kind-coverage`.",
                "A prefab counts as matched when `ContainerKindTable.TryMatch` returns true;",
                "the room sections list unmatched names that still look like storage.",
                string.Empty,
                "## Totals",
                string.Empty,
                $"Matched {matched} of {total} prefabs across {folders.Length} room folders; " +
                $"{unmatchedStorage} unmatched storage-looking.",
                string.Empty,
                "## Matched by kind",
                string.Empty,
            };

            foreach (var entry in byKind)
                lines.Add($"- {entry.Key}: {entry.Value}");

            lines.Add(string.Empty);
            lines.AddRange(roomSections);

            var outputDir = Path.Combine(repoRoot, "artifacts", "inventory", "i4");
            Directory.CreateDirectory(outputDir);
            var outputPath = Path.Combine(outputDir, "kind-coverage.md");
            File.WriteAllLines(outputPath, lines);

            Console.WriteLine($"kind-coverage: {matched}/{total} matched, {unmatchedStorage} storage-looking unmatched");
            Console.WriteLine("report=" + outputPath);
        }

        private static bool LooksLikeStorage(string name)
        {
            for (var i = 0; i < _storageLooking.Length; i++)
                if (name.IndexOf(_storageLooking[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;

            return false;
        }

        private static void Count(IDictionary<string, int> counts, string key)
        {
            counts.TryGetValue(key, out var current);
            counts[key] = current + 1;
        }
    }
}
