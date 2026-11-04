// Data, expected table and parsing helpers for the farming item-asset proof.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Zombera.Tests.EditMode.Farming;

namespace Zombera.OfflineFarming.Items
{
    public sealed partial class ItemsProof
    {
        private const string ItemsRelative = "Assets/02_Shared/ScriptableObjects/Items";
        private const string FarmingRelative = ItemsRelative + "/Farming";
        private const string TemplateRelative = ItemsRelative + "/Consumables/Food/food_canned.asset";
        private const string DataRelative = "Assets/01_Game/06_Inventory/Data/Resources/Farming";
        private const string Seeds = "Seeds";
        private const string Crops = "Crops";
        private const string Meals = "Meals";
        private const string Feed = "Feed";

        private const int FoodType = 1;
        private const int MaterialType = 6;

        private static readonly Regex FieldLine =
            new Regex("^  ([A-Za-z_][A-Za-z0-9_]*):", RegexOptions.Compiled);

        private static readonly Regex TagLine = new Regex("^  - (.*)$", RegexOptions.Compiled);

        private static readonly Regex ScriptGuid = new Regex(
            "m_Script:\\s*\\{fileID:\\s*11500000,\\s*guid:\\s*([0-9a-f]{32}),\\s*type:\\s*3\\}",
            RegexOptions.Compiled);

        private static readonly Regex MetaGuid = new Regex(
            "^guid:\\s*([0-9a-f]{32})\\s*$",
            RegexOptions.Compiled | RegexOptions.Multiline);

        private static readonly ProofItem[] Expected =
        {
            Item("seed_potato", Seeds, MaterialType, 0.02, 20, 0.05, 100, "seed", "potato"),
            Item("seed_carrot", Seeds, MaterialType, 0.02, 20, 0.05, 100, "seed", "carrot"),
            Item("seed_corn", Seeds, MaterialType, 0.02, 20, 0.05, 100, "seed", "corn"),
            Item("seed_tomato", Seeds, MaterialType, 0.02, 20, 0.05, 100, "seed", "tomato"),
            Item("crop_potato", Crops, FoodType, 0.3, 10, 0.4, 80, "vegetable", "potato"),
            Item("crop_carrot", Crops, FoodType, 0.3, 10, 0.4, 80, "vegetable", "carrot"),
            Item("crop_corn", Crops, FoodType, 0.3, 10, 0.4, 80, "vegetable", "corn"),
            Item("crop_tomato", Crops, FoodType, 0.3, 10, 0.4, 80, "vegetable", "tomato"),
            Item("food_roast_potato", Meals, FoodType, 0.4, 5, 0.5, 240, "food"),
            Item("food_vegetable_soup", Meals, FoodType, 0.4, 5, 0.5, 240, "food"),
            Item("food_corn_bread", Meals, FoodType, 0.4, 5, 0.5, 240, "food"),
            Item("food_tomato_stew", Meals, FoodType, 0.4, 5, 0.5, 240, "food"),
            Item("food_cooked_meat", Meals, FoodType, 0.4, 5, 0.5, 240, "food"),
            Item("food_egg", Meals, FoodType, 0.06, 12, 0.08, 40, "food"),
            Item("food_milk", Meals, FoodType, 1.03, 4, 1.0, 120, "food"),
            Item("food_canned_stew", Meals, FoodType, 0.4, 5, 0.5, 300, "food"),
            Item("food_purified_water", Meals, FoodType, 1.0, 10, 1.0, 180, "food", "water"),
            Item("mat_animal_feed", Feed, MaterialType, 1.0, 20, 1.0, 60, "feed"),
        };

        private static ProofItem Item(
            string id,
            string folder,
            int itemType,
            double weight,
            int maxStack,
            double volumeL,
            int economy,
            params string[] tags)
        {
            return new ProofItem
            {
                Id = id,
                Folder = folder,
                ItemType = itemType,
                Weight = weight,
                MaxStack = maxStack,
                VolumeL = volumeL,
                EconomyValue = economy,
                Tags = tags
            };
        }

        private static AssetFacts ParseAsset(string text)
        {
            var facts = new AssetFacts();
            var normalized = text.Replace("\r\n", "\n");
            var script = ScriptGuid.Match(normalized);
            if (script.Success)
            {
                facts.ScriptGuid = script.Groups[1].Value;
            }

            var lines = normalized.Split('\n');
            var inMono = false;
            var inTags = false;
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (string.Equals(line, "MonoBehaviour:", StringComparison.Ordinal))
                {
                    inMono = true;
                    continue;
                }

                if (!inMono)
                {
                    continue;
                }

                if (inTags)
                {
                    var tag = TagLine.Match(line);
                    if (tag.Success)
                    {
                        facts.Tags.Add(tag.Groups[1].Value);
                        continue;
                    }

                    inTags = false;
                }

                var field = FieldLine.Match(line);
                if (!field.Success)
                {
                    continue;
                }

                var key = field.Groups[1].Value;
                if (key.StartsWith("m_", StringComparison.Ordinal))
                {
                    continue;
                }

                facts.Fields.Add(key);
                facts.Scalars[key] = line.Substring(line.IndexOf(':') + 1).Trim();
                if (string.Equals(key, "tags", StringComparison.Ordinal))
                {
                    inTags = true;
                }
            }

            string itemId;
            facts.ItemId = facts.Scalars.TryGetValue("itemId", out itemId) ? itemId : string.Empty;
            return facts;
        }

        private static string MetaGuidFromText(string text)
        {
            var match = MetaGuid.Match(text.Replace("\r\n", "\n"));
            return match.Success ? match.Groups[1].Value : string.Empty;
        }

        private static Dictionary<string, List<string>> ScanItemIdPaths()
        {
            var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var path in Directory.GetFiles(Full(ItemsRelative), "*.asset", SearchOption.AllDirectories))
            {
                var itemId = ParseAsset(File.ReadAllText(path)).ItemId;
                if (itemId.Length == 0)
                {
                    continue;
                }

                List<string> paths;
                if (!result.TryGetValue(itemId, out paths))
                {
                    paths = new List<string>();
                    result[itemId] = paths;
                }

                paths.Add(path);
            }

            return result;
        }

        private static Dictionary<string, List<string>> ScanMetaGuidPaths()
        {
            var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var path in Directory.GetFiles(Full(ItemsRelative), "*.meta", SearchOption.AllDirectories))
            {
                var guid = MetaGuidFromText(File.ReadAllText(path));
                if (guid.Length == 0)
                {
                    continue;
                }

                List<string> paths;
                if (!result.TryGetValue(guid, out paths))
                {
                    paths = new List<string>();
                    result[guid] = paths;
                }

                paths.Add(path);
            }

            return result;
        }

        private static bool IsFarmingItemId(string id)
        {
            return id.StartsWith("food_", StringComparison.Ordinal) ||
                   id.StartsWith("crop_", StringComparison.Ordinal) ||
                   id.StartsWith("seed_", StringComparison.Ordinal);
        }

        private static string ExpectedPath(ProofItem item)
        {
            return Path.Combine(Full(FarmingRelative), item.Folder, item.Id + ".asset");
        }

        private static string Full(string relative)
        {
            return Path.Combine(TestPaths.WorktreeRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string Relative(string path)
        {
            return path.Replace(TestPaths.WorktreeRoot + Path.DirectorySeparatorChar, string.Empty).Replace('\\', '/');
        }

        private static string ItemGuid(string itemId)
        {
            return Md5Hex("zombera.farming.item:" + itemId);
        }

        private static string FolderGuid(string relative)
        {
            return Md5Hex("zombera.farming.folder:" + relative.Replace('\\', '/'));
        }

        private static string Md5Hex(string text)
        {
            using (var md5 = MD5.Create())
            {
                var hash = md5.ComputeHash(Encoding.UTF8.GetBytes(text));
                var builder = new StringBuilder(hash.Length * 2);
                for (var i = 0; i < hash.Length; i++)
                {
                    builder.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }
        }

        private static bool SequenceEqual(List<string> left, IReadOnlyList<string> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (var i = 0; i < left.Count; i++)
            {
                if (!string.Equals(left[i], right[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static string Join(List<string> issues)
        {
            return string.Join(Environment.NewLine, issues);
        }

        private sealed class ProofItem
        {
            public string Id;
            public string Folder;
            public int ItemType;
            public double Weight;
            public int MaxStack;
            public double VolumeL;
            public int EconomyValue;
            public string[] Tags;
        }

        private sealed class AssetFacts
        {
            public string ItemId;
            public string ScriptGuid;
            public readonly List<string> Fields = new List<string>();
            public readonly List<string> Tags = new List<string>();
            public readonly Dictionary<string, string> Scalars = new Dictionary<string, string>(StringComparer.Ordinal);
        }
    }
}
