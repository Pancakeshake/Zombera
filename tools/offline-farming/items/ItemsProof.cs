// Independent C# proof of the generated farming item assets. Linked into the offline test host so
// Run-Tests.ps1 exercises it against the same worktree the Python generator wrote.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using Zombera.Farming;
using Zombera.Needs;

namespace Zombera.OfflineFarming.Items
{
    [TestFixture]
    public sealed partial class ItemsProof
    {
        [Test]
        public void GeneratedAssetsCoverFoodsCropsAndCanonicalPaths()
        {
            var errors = new List<string>();
            var foods = FoodTable.Parse(File.ReadAllText(Full(DataRelative + "/foods.json")), errors);
            var crops = CropCatalog.Parse(File.ReadAllText(Full(DataRelative + "/crops.json")), errors);
            Assert.That(errors, Is.Empty, Join(errors));

            var ids = ScanItemIdPaths();
            var issues = new List<string>();
            for (var i = 0; i < foods.All.Count; i++)
            {
                var id = foods.All[i].Id;
                if (IsFarmingItemId(id) && !ids.ContainsKey(id))
                {
                    issues.Add("foods.json id '" + id + "' has no asset under Items/");
                }
            }

            for (var i = 0; i < crops.All.Count; i++)
            {
                var crop = crops.All[i];
                if (!ids.ContainsKey(crop.SeedItemId))
                {
                    issues.Add("crop '" + crop.Id + "' seed '" + crop.SeedItemId + "' has no asset");
                }

                if (!ids.ContainsKey(crop.CropItemId))
                {
                    issues.Add("crop '" + crop.Id + "' item '" + crop.CropItemId + "' has no asset");
                }
            }

            for (var i = 0; i < Expected.Length; i++)
            {
                var path = ExpectedPath(Expected[i]);
                if (!File.Exists(path))
                {
                    issues.Add("missing expected asset " + Relative(path));
                }

                if (Expected[i].Folder == Meals)
                {
                    FoodValue value;
                    if (!foods.TryGet(Expected[i].Id, out value))
                    {
                        issues.Add("meal '" + Expected[i].Id + "' has no foods.json row");
                    }
                }
            }

            CheckFood(foods, "food_egg", 75f, 0.04f, issues);
            CheckFood(foods, "food_milk", 640f, 0.87f, issues);

            Assert.That(issues, Is.Empty, Join(issues));
        }

        [Test]
        public void GeneratedAssetsMatchFoodCannedShapeValuesAndTags()
        {
            var template = ParseAsset(File.ReadAllText(Full(TemplateRelative)));
            Assert.That(template.Fields, Is.Not.Empty);
            Assert.That(template.ScriptGuid, Is.Not.Empty);

            var issues = new List<string>();
            for (var i = 0; i < Expected.Length; i++)
            {
                var item = Expected[i];
                var path = ExpectedPath(item);
                if (!File.Exists(path))
                {
                    issues.Add(item.Id + ": missing asset");
                    continue;
                }

                CheckAsset(item, path, File.ReadAllText(path), template, true, issues);
            }

            Assert.That(issues, Is.Empty, Join(issues));

            var seed = Expected[0];
            var seedPath = ExpectedPath(seed);
            var original = File.ReadAllText(seedPath);
            var accepted = new List<string>();
            CheckAsset(seed, seedPath, original, template, false, accepted);
            Assert.That(accepted, Is.Empty, Join(accepted));

            var mutated = original.Replace("  itemId: seed_potato\n", "  itemId: seed_potato_control\n");
            Assert.That(mutated, Is.Not.EqualTo(original), "control could not change the itemId line");
            var rejected = new List<string>();
            CheckAsset(seed, seedPath, mutated, template, false, rejected);
            Assert.That(rejected, Is.Not.Empty, "EXPECT-FAIL control accepted a changed itemId");
        }

        [Test]
        public void ItemIdsGuidsAndFolderMetasDoNotCollideUnderItems()
        {
            var ids = ScanItemIdPaths();
            var guids = ScanMetaGuidPaths();
            var issues = new List<string>();

            for (var i = 0; i < Expected.Length; i++)
            {
                var item = Expected[i];
                var path = ExpectedPath(item).Replace('\\', '/');
                List<string> idPaths;
                if (!ids.TryGetValue(item.Id, out idPaths) || idPaths.Count != 1 ||
                    !string.Equals(idPaths[0].Replace('\\', '/'), path, StringComparison.Ordinal))
                {
                    issues.Add(item.Id + ": itemId is not unique to " + Relative(path));
                }

                var guid = ItemGuid(item.Id);
                var meta = path + ".meta";
                List<string> guidPaths;
                if (!guids.TryGetValue(guid, out guidPaths) || guidPaths.Count != 1 ||
                    !string.Equals(guidPaths[0].Replace('\\', '/'), meta, StringComparison.Ordinal))
                {
                    issues.Add(item.Id + ": GUID " + guid + " is not unique to " + Relative(meta));
                }

                var metaGuid = MetaGuidFromText(File.ReadAllText(meta));
                if (!string.Equals(metaGuid, guid, StringComparison.Ordinal))
                {
                    issues.Add(item.Id + ": .meta GUID '" + metaGuid + "' != " + guid);
                }
            }

            var folders = new[]
            {
                FarmingRelative,
                FarmingRelative + "/" + Seeds,
                FarmingRelative + "/" + Crops,
                FarmingRelative + "/" + Meals,
                FarmingRelative + "/" + Feed
            };
            for (var i = 0; i < folders.Length; i++)
            {
                var folder = folders[i];
                var guid = FolderGuid(folder);
                var meta = Full(folder) + ".meta";
                List<string> guidPaths;
                if (!guids.TryGetValue(guid, out guidPaths) || guidPaths.Count != 1 ||
                    !string.Equals(guidPaths[0].Replace('\\', '/'), meta.Replace('\\', '/'), StringComparison.Ordinal))
                {
                    issues.Add("folder " + folder + ": GUID " + guid + " is not unique to its .meta");
                }
            }

            Assert.That(issues, Is.Empty, Join(issues));
        }

        private static void CheckFood(FoodTable foods, string id, float kcal, float waterL, List<string> issues)
        {
            FoodValue value;
            if (!foods.TryGet(id, out value))
            {
                issues.Add("foods.json is missing '" + id + "'");
                return;
            }

            if (Math.Abs(value.Kcal - kcal) > 0.0001f)
            {
                issues.Add("foods.json '" + id + "' kcal is not " + kcal.ToString(CultureInfo.InvariantCulture));
            }

            if (Math.Abs(value.WaterL - waterL) > 0.0001f)
            {
                issues.Add("foods.json '" + id + "' waterL is not " + waterL.ToString(CultureInfo.InvariantCulture));
            }
        }

        private static void CheckAsset(
            ProofItem item,
            string path,
            string text,
            AssetFacts template,
            bool checkMeta,
            List<string> issues)
        {
            var facts = ParseAsset(text);
            if (!string.Equals(facts.ItemId, item.Id, StringComparison.Ordinal))
            {
                issues.Add(item.Id + ": itemId '" + facts.ItemId + "' != '" + item.Id + "'");
            }

            if (!string.Equals(Path.GetFileNameWithoutExtension(path), item.Id, StringComparison.Ordinal))
            {
                issues.Add(item.Id + ": file name is not the itemId");
            }

            if (!string.Equals(facts.ScriptGuid, template.ScriptGuid, StringComparison.Ordinal))
            {
                issues.Add(item.Id + ": script GUID '" + facts.ScriptGuid + "' != food_canned's");
            }

            if (!SequenceEqual(facts.Fields, template.Fields))
            {
                issues.Add(item.Id + ": serialized field names/order differ from food_canned.asset");
            }

            if (!SequenceEqual(facts.Tags, item.Tags))
            {
                issues.Add(item.Id + ": tags differ from the table");
            }

            CheckInt(facts, "itemType", item.ItemType, issues, item.Id);
            CheckFloat(facts, "weight", item.Weight, issues, item.Id);
            CheckInt(facts, "stackable", 1, issues, item.Id);
            CheckInt(facts, "maxStack", item.MaxStack, issues, item.Id);
            CheckFloat(facts, "volumeL", item.VolumeL, issues, item.Id);
            CheckFloat(facts, "mealQuality", 1d, issues, item.Id);
            CheckFloat(facts, "healAmount", 0d, issues, item.Id);
            CheckInt(facts, "economyValue", item.EconomyValue, issues, item.Id);
            CheckInt(facts, "rarity", 0, issues, item.Id);
            CheckInt(facts, "maxDurability", 0, issues, item.Id);

            string displayName;
            if (!facts.Scalars.TryGetValue("displayName", out displayName) || displayName.Length == 0)
            {
                issues.Add(item.Id + ": displayName is empty");
            }

            string description;
            if (!facts.Scalars.TryGetValue("description", out description) || description.Length == 0)
            {
                issues.Add(item.Id + ": description is empty");
            }

            if (!checkMeta)
            {
                return;
            }

            var meta = path + ".meta";
            if (!File.Exists(meta))
            {
                issues.Add(item.Id + ": missing .meta");
                return;
            }

            var expected = ItemGuid(item.Id);
            var actual = MetaGuidFromText(File.ReadAllText(meta));
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                issues.Add(item.Id + ": meta GUID '" + actual + "' != " + expected);
            }
        }

        private static void CheckInt(AssetFacts facts, string key, int expected, List<string> issues, string id)
        {
            int actual;
            if (!facts.Scalars.TryGetValue(key, out var text) ||
                !int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out actual) ||
                actual != expected)
            {
                issues.Add(id + ": " + key + " is not " + expected.ToString(CultureInfo.InvariantCulture));
            }
        }

        private static void CheckFloat(AssetFacts facts, string key, double expected, List<string> issues, string id)
        {
            double actual;
            if (!facts.Scalars.TryGetValue(key, out var text) ||
                !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out actual) ||
                Math.Abs(actual - expected) > 0.0001)
            {
                issues.Add(id + ": " + key + " is not " + expected.ToString("0.####", CultureInfo.InvariantCulture));
            }
        }
    }
}
