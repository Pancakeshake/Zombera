using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    public sealed class GarmentPairRulesTests
    {
        private static readonly HashSet<string> Existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "clothes_helmet_camo_hat_m",
            "clothes_chest_white_shirt_m",
            "clothes_feet_camo_boots_m",
            "clothes_shoulders_backpack_straps_m",
            "clothes_helmet_camo_hat"
        };

        private static readonly Func<string, bool> Exists = id => Existing.Contains(id);

        [Test]
        public void CanonicalId_FemalePair_ResolvesToMaleSibling()
        {
            Assert.AreEqual("clothes_helmet_camo_hat_m",
                GarmentPairRules.CanonicalId("clothes_helmet_camo_hat_f", Exists));
        }

        [Test]
        public void CanonicalId_FemalePairWithoutSibling_IsUnchanged()
        {
            Assert.AreEqual("clothes_cape_backpack_f",
                GarmentPairRules.CanonicalId("clothes_cape_backpack_f", Exists));
        }

        [Test]
        public void CanonicalId_UnsuffixedPair_ResolvesToMaleSibling()
        {
            Assert.AreEqual("clothes_helmet_camo_hat_m",
                GarmentPairRules.CanonicalId("clothes_helmet_camo_hat", Exists));
        }

        [Test]
        public void CanonicalId_UnsuffixedWithoutSibling_IsUnchanged()
        {
            Assert.AreEqual("clothes_shoulders_backpack",
                GarmentPairRules.CanonicalId("clothes_shoulders_backpack", Exists));
        }

        [Test]
        public void CanonicalId_MaleAndNonGarmentIds_AreUnchanged()
        {
            Assert.AreEqual("clothes_helmet_camo_hat_m",
                GarmentPairRules.CanonicalId("clothes_helmet_camo_hat_m", Exists));
            Assert.AreEqual("weapon_glock", GarmentPairRules.CanonicalId("weapon_glock", Exists));
            Assert.AreEqual("clothes_helmet_camo_hat_f",
                GarmentPairRules.CanonicalId("clothes_helmet_camo_hat_f", id => false));
        }

        [Test]
        public void CanonicalId_SuffixTestIsCaseInsensitive_AndKeepsStemCasing()
        {
            Assert.AreEqual("clothes_Helmet_Camo_Hat_m",
                GarmentPairRules.CanonicalId("clothes_Helmet_Camo_Hat_F", Exists));
        }

        [Test]
        public void CanonicalId_NullOrWhitespace_IsUnchanged()
        {
            Assert.AreEqual(null, GarmentPairRules.CanonicalId(null, Exists));
            Assert.AreEqual("  ", GarmentPairRules.CanonicalId("  ", Exists));
        }

        [Test]
        public void IsAlias_ReportsRedirectedIdsOnly()
        {
            Assert.IsTrue(GarmentPairRules.IsAlias("clothes_helmet_camo_hat_f", Exists));
            Assert.IsTrue(GarmentPairRules.IsAlias("clothes_helmet_camo_hat", Exists));
            Assert.IsFalse(GarmentPairRules.IsAlias("clothes_helmet_camo_hat_m", Exists));
            Assert.IsFalse(GarmentPairRules.IsAlias("clothes_shoulders_backpack", Exists));
            Assert.IsFalse(GarmentPairRules.IsAlias("weapon_glock", Exists));
        }

        [Test]
        public void CleanDisplayName_StripsOneRaceTokenAndSpacesUnderscores()
        {
            Assert.AreEqual("Camo Hat", GarmentPairRules.CleanDisplayName("Camo_Hat_M"));
            Assert.AreEqual("White Shirt", GarmentPairRules.CleanDisplayName("white_shirt_f"));
            Assert.AreEqual("Camo Hat", GarmentPairRules.CleanDisplayName("Camo_Hat_F"));
        }

        [Test]
        public void CleanDisplayName_LeavesPlainNamesAlone()
        {
            Assert.AreEqual("Backpack", GarmentPairRules.CleanDisplayName("Backpack"));
            Assert.AreEqual("Rifle Ammo", GarmentPairRules.CleanDisplayName("Rifle Ammo"));
        }

        [Test]
        public void CleanDisplayName_CollapsesSpacesAndTrims()
        {
            Assert.AreEqual("Camo Hat", GarmentPairRules.CleanDisplayName("  Camo__Hat_M  "));
            Assert.AreEqual(string.Empty, GarmentPairRules.CleanDisplayName(string.Empty));
        }

        [Test]
        public void CleanDisplayName_Null_StaysNull()
        {
            Assert.AreEqual(null, GarmentPairRules.CleanDisplayName(null));
        }

        [Test]
        public void RaceSuffix_DetectsFemaleAnyCasing()
        {
            Assert.AreEqual("_F", GarmentPairRules.RaceSuffix("HumanFemale"));
            Assert.AreEqual("_F", GarmentPairRules.RaceSuffix("humanfemale"));
            Assert.AreEqual("_M", GarmentPairRules.RaceSuffix("HumanMale"));
            Assert.AreEqual("_M", GarmentPairRules.RaceSuffix(null));
        }

        [Test]
        public void RecipeForRace_MaleAndFemale_SwapToTheirOwnRecipe()
        {
            Assert.AreEqual("Camo_Hat_M_Recipe",
                GarmentPairRules.RecipeForRace("Camo_Hat_F_Recipe", "HumanMale", id => true));
            Assert.AreEqual("Camo_Hat_F_Recipe",
                GarmentPairRules.RecipeForRace("Camo_Hat_M_Recipe", "HumanFemale", id => true));
        }

        [Test]
        public void RecipeForRace_NullRace_IsUnchanged()
        {
            Assert.AreEqual("Camo_Hat_M_Recipe",
                GarmentPairRules.RecipeForRace("Camo_Hat_M_Recipe", null, id => true));
        }

        [Test]
        public void RecipeForRace_MissingSwappedRecipe_KeepsOriginal()
        {
            Assert.AreEqual("Camo_Hat_M_Recipe",
                GarmentPairRules.RecipeForRace("Camo_Hat_M_Recipe", "HumanFemale", id => false));
        }

        [Test]
        public void RecipeForRace_NonRaceRecipe_IsUnchanged()
        {
            Assert.AreEqual("Backpack_Recipe",
                GarmentPairRules.RecipeForRace("Backpack_Recipe", "HumanFemale", id => true));
        }
    }
}
