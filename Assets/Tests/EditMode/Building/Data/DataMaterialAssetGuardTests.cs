// Guard: every material id the catalogue charges must resolve to a real ItemDefinition asset.
// The catalogue's id set is closed (BuildItemIds) but a closed set is not the same as an authored item;
// this test walks the repo's item assets and proves each charged id has a matching `itemId:` line.
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public class DataMaterialAssetGuardTests
    {
        private const string ItemsRelativePath = "Assets/02_Shared/ScriptableObjects/Items";

        [Test]
        public void EveryCatalogCostId_HasAnItemAssetWithAMatchingItemId()
        {
            var itemsRoot = FindItemsRoot();
            var authored = ReadAuthoredItemIds(itemsRoot);
            var missing = new List<string>();

            for (var i = 0; i < BuildCatalog.Count; i++)
            {
                var def = BuildCatalog.Get(i);
                for (var tier = def.MinTier; tier <= def.MaxTier; tier++)
                {
                    var row = def.CostAt(tier);
                    for (var line = 0; line < row.Length; line++)
                    {
                        var itemId = row[line].ItemId;
                        if (!authored.Contains(itemId))
                        {
                            missing.Add(def.Id + " tier " + tier + " -> " + itemId);
                        }
                    }
                }
            }

            Assert.That(missing, Is.Empty,
                "catalogue costs with no item asset under " + ItemsRelativePath + ":\n" +
                string.Join("\n", missing));
        }

        private static string FindItemsRoot()
        {
            var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (directory != null)
            {
                var candidate = Path.Combine(
                    directory.FullName,
                    ItemsRelativePath.Replace('/', Path.DirectorySeparatorChar));
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }

                directory = directory.Parent;
            }

            Assert.Fail("Could not locate the repo root; no '" + ItemsRelativePath +
                        "' above " + TestContext.CurrentContext.TestDirectory);
            return null;
        }

        private static HashSet<string> ReadAuthoredItemIds(string itemsRoot)
        {
            var ids = new HashSet<string>(System.StringComparer.Ordinal);
            var files = Directory.GetFiles(itemsRoot, "*.asset", SearchOption.AllDirectories);
            for (var i = 0; i < files.Length; i++)
            {
                var lines = File.ReadAllLines(files[i]);
                for (var line = 0; line < lines.Length; line++)
                {
                    var text = lines[line].Trim();
                    if (!text.StartsWith("itemId:", System.StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var value = text.Substring("itemId:".Length).Trim().Trim('"', '\'');
                    if (value.Length > 0)
                    {
                        ids.Add(value);
                    }

                    break;
                }
            }

            return ids;
        }
    }
}
