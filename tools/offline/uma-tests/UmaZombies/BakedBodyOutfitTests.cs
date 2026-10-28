// Tests for the runtime baked-body outfit lookup and the builder's pure parse step: index hit, miss,
// female suffix and list reuse, plus the sidecar -> entry conversion over the three real crowd fixtures.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NUnit.Framework;
using Zombera.AI;
using Zombera.Editor;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class BakedBodyOutfitTests
    {
        private const string MaleFixture = "Civilian_HumanMale_20261027.profile.json";
        private const string SecondMaleFixture = "Civilian_HumanMale_20261028.profile.json";
        private const string FemaleFixture = "Civilian_HumanFemale_20262027.profile.json";

        private static readonly JsonSerializerOptions JsonOptions = new() { IncludeFields = true };

        // -----------------------------------------------------------------------------------------
        // Pure index
        // -----------------------------------------------------------------------------------------

        [Test]
        public void Index_Hit_Fills_Slots_And_Race_Suffix()
        {
            var index = new BakedBodyOutfitIndex(new[] { MaleEntry() });
            var slots = new List<BakedBodyOutfitSlot>();

            var found = index.TryGetOutfit("HumanMale_20261027", slots, out var suffix);

            Assert.That(found, Is.True);
            Assert.That(suffix, Is.EqualTo("_M"));
            Assert.That(slots, Has.Count.EqualTo(2));
            Assert.That(slots[0].slot, Is.EqualTo("Feet"));
            Assert.That(slots[0].recipeName, Is.EqualTo("Camo_Boots_M_Recipe"));
            Assert.That(slots[0].recipeBase, Is.EqualTo("Camo_Boots"));
        }

        [Test]
        public void Index_Miss_Clears_The_List_And_Returns_No_Suffix()
        {
            var index = new BakedBodyOutfitIndex(new[] { MaleEntry() });
            var slots = new List<BakedBodyOutfitSlot> { new("Stale", "Stale_Recipe", "Stale") };

            var found = index.TryGetOutfit("HumanMale_99999999", slots, out var suffix);

            Assert.That(found, Is.False);
            Assert.That(slots, Is.Empty);
            Assert.That(suffix, Is.Empty);
        }

        [Test]
        public void Index_Reuses_One_List_Without_Duplicating_Rows()
        {
            var index = new BakedBodyOutfitIndex(new[] { MaleEntry(), FemaleEntry() });
            var slots = new List<BakedBodyOutfitSlot>();

            Assert.That(index.TryGetOutfit("HumanMale_20261027", slots, out _), Is.True);
            Assert.That(slots, Has.Count.EqualTo(2));

            Assert.That(index.TryGetOutfit("HumanFemale_20262027", slots, out var femaleSuffix), Is.True);
            Assert.That(femaleSuffix, Is.EqualTo("_F"));
            Assert.That(slots, Has.Count.EqualTo(1));
            Assert.That(slots[0].recipeName, Is.EqualTo("Camo_Boots_F_Recipe"));
        }

        [Test]
        public void Index_Appearance_Lookup_Uses_The_Same_Body_Id()
        {
            var index = new BakedBodyOutfitIndex(new[] { MaleEntry() });

            Assert.That(index.TryGetAppearanceJson("HumanMale_20261027", out var json), Is.True);
            Assert.That(json, Is.EqualTo(MaleEntry().appearanceJson));
            Assert.That(index.TryGetAppearanceJson("HumanMale_99999999", out _), Is.False);
        }

        // -----------------------------------------------------------------------------------------
        // Builder pure parse step over the real sidecars
        // -----------------------------------------------------------------------------------------

        [TestCase(MaleFixture)]
        [TestCase(SecondMaleFixture)]
        [TestCase(FemaleFixture)]
        public void Parser_Builds_One_Entry_Per_Fixture(string fixture)
        {
            var json = ReadFixture(fixture);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            var ok = BakedBodyOutfitSidecarParser.TryParse(
                json, Deserialize, SerializeProfile, out var entry, out var error);

            Assert.That(ok, Is.True, error);
            Assert.That(entry, Is.Not.Null);

            var race = root.GetProperty("race").GetString();
            var seed = root.GetProperty("seed").GetInt32();
            Assert.That(entry.bodyId, Is.EqualTo(race + "_" + seed));
            Assert.That(entry.raceName, Is.EqualTo(root.GetProperty("profile").GetProperty("raceName").GetString()));
            Assert.That(entry.raceSuffix, Is.EqualTo(race.Contains("Female") ? "_F" : "_M"));

            var wardrobe = root.GetProperty("wardrobe");
            Assert.That(entry.slots, Has.Length.EqualTo(wardrobe.GetArrayLength()));
            Assert.That(entry.recipeNames, Has.Length.EqualTo(wardrobe.GetArrayLength()));
            for (var i = 0; i < wardrobe.GetArrayLength(); i++)
            {
                Assert.That(entry.slots[i], Is.EqualTo(wardrobe[i].GetProperty("slotName").GetString()));
                Assert.That(entry.recipeNames[i], Is.EqualTo(wardrobe[i].GetProperty("recipeName").GetString()));
            }
        }

        [TestCase(MaleFixture)]
        [TestCase(SecondMaleFixture)]
        [TestCase(FemaleFixture)]
        public void Parser_Keeps_The_Appearance_Block_As_Json(string fixture)
        {
            var ok = BakedBodyOutfitSidecarParser.TryParse(
                ReadFixture(fixture), Deserialize, SerializeProfile, out var entry, out var error);
            Assert.That(ok, Is.True, error);

            var profile = JsonSerializer.Deserialize<CivilianProfileData>(entry.appearanceJson, JsonOptions);

            Assert.That(profile, Is.Not.Null);
            Assert.That(profile.raceName, Is.EqualTo(entry.raceName));
            Assert.That(profile.bodyValues, Is.Not.Null.And.Not.Empty);
            Assert.That(profile.wardrobeSelection.entries, Is.Not.Null.And.Not.Empty);
            Assert.That(profile.skinColor, Is.Not.Null);
            Assert.That(profile.hairColor, Is.Not.Null);
            Assert.That(profile.eyeColor, Is.Not.Null);
        }

        [Test]
        public void Parser_Rejects_A_Malformed_Sidecar()
        {
            var ok = BakedBodyOutfitSidecarParser.TryParse(
                "{ \"race\": ", Deserialize, SerializeProfile, out var entry, out var error);

            Assert.That(ok, Is.False);
            Assert.That(entry, Is.Null);
            Assert.That(error, Does.Contain("malformed"));
        }

        [Test]
        public void Parser_Rejects_A_Missing_Wardrobe()
        {
            const string json = "{\"race\":\"HumanMale\",\"seed\":1,\"profile\":{\"raceName\":\"HumanMale\"}}";

            var ok = BakedBodyOutfitSidecarParser.TryParse(
                json, Deserialize, SerializeProfile, out var entry, out var error);

            Assert.That(ok, Is.False);
            Assert.That(entry, Is.Null);
            Assert.That(error, Does.Contain("wardrobe"));
        }

        // -----------------------------------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------------------------------

        private static CivilianSidecar Deserialize(string json)
        {
            return JsonSerializer.Deserialize<CivilianSidecar>(json, JsonOptions);
        }

        private static string SerializeProfile(CivilianProfileData profile)
        {
            return JsonSerializer.Serialize(profile, JsonOptions);
        }

        private static string ReadFixture(string name)
        {
            return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "UmaZombies", "Fixtures", name));
        }

        private static BakedBodyOutfitEntry MaleEntry()
        {
            return new BakedBodyOutfitEntry
            {
                bodyId = "HumanMale_20261027",
                raceName = "HumanMale",
                raceSuffix = "_M",
                slots = new[] { "Feet", "Chest" },
                recipeNames = new[] { "Camo_Boots_M_Recipe", "Police_Shirt_M_Recipe" },
                appearanceJson = "{\"raceName\":\"HumanMale\"}"
            };
        }

        private static BakedBodyOutfitEntry FemaleEntry()
        {
            return new BakedBodyOutfitEntry
            {
                bodyId = "HumanFemale_20262027",
                raceName = "HumanFemale",
                raceSuffix = "_F",
                slots = new[] { "Feet" },
                recipeNames = new[] { "Camo_Boots_F_Recipe" },
                appearanceJson = "{\"raceName\":\"HumanFemale\"}"
            };
        }
    }
}
