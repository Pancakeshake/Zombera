// Tests for the pure sidecar model and reader: three real civilian sidecars copied from the crowd
// bake, the GUID -> path -> name wardrobe resolution order (including ambiguous names), input
// validation, the twin factory, and a System.Text.Json round trip. No Unity APIs are used here.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NUnit.Framework;
using Zombera.Editor;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class ZombieSidecarTests
    {
        private const string MaleFixture = "Civilian_HumanMale_20261027.profile.json";
        private const string SecondMaleFixture = "Civilian_HumanMale_20261028.profile.json";
        private const string FemaleFixture = "Civilian_HumanFemale_20262027.profile.json";

        private static readonly JsonSerializerOptions JsonOptions = new() { IncludeFields = true };

        // -----------------------------------------------------------------------------------------
        // Fixtures
        // -----------------------------------------------------------------------------------------

        [TestCase(MaleFixture)]
        [TestCase(SecondMaleFixture)]
        [TestCase(FemaleFixture)]
        public void All_Fixtures_Parse_And_Match_Their_File(string fixture)
        {
            var json = ReadFixture(fixture);

            var parsed = ZombieSidecarReader.TryRead(json, Deserialize, out var sidecar, out var error);

            Assert.That(parsed, Is.True, error);
            Assert.That(sidecar, Is.Not.Null);

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var expectedWardrobe = root.GetProperty("wardrobe").GetArrayLength();

            Assert.That(sidecar.race, Is.EqualTo(root.GetProperty("race").GetString()));
            Assert.That(sidecar.seed, Is.EqualTo(root.GetProperty("seed").GetInt32()));
            Assert.That(sidecar.atlasSize, Is.EqualTo(root.GetProperty("atlasSize").GetInt32()));
            Assert.That(sidecar.wardrobe, Has.Length.EqualTo(expectedWardrobe));
            Assert.That(sidecar.profile, Is.Not.Null);
            Assert.That(sidecar.profile.bodyValues, Is.Not.Null.And.Not.Empty);
            Assert.That(sidecar.profile.wardrobeSelection.entries, Has.Length.EqualTo(expectedWardrobe));
        }

        // -----------------------------------------------------------------------------------------
        // Wardrobe resolution order: GUID, then path, then (slot, recipe) name
        // -----------------------------------------------------------------------------------------

        [Test]
        public void Resolve_Prefers_The_Guid()
        {
            var sidecar = SidecarWith(Entry("Cape", "Backpack_Recipe", "guid-cape", "Assets/stale.asset"));
            var locator = new FakeLocator();
            locator.PathsByGuid["guid-cape"] = "Assets/real-cape.asset";
            locator.Paths.Add("Assets/stale.asset");
            locator.AddName("Cape", "Backpack_Recipe", "Assets/name-cape.asset", 1);

            var resolution = ZombieSidecarReader.Resolve(sidecar, locator);

            Assert.That(resolution.AllResolved, Is.True);
            Assert.That(resolution.EntryCount, Is.EqualTo(1));
            Assert.That(resolution.Resolved, Has.Length.EqualTo(1));
            Assert.That(resolution.Resolved[0].Rule, Is.EqualTo(WardrobeMatchRule.Guid));
            Assert.That(resolution.Resolved[0].Path, Is.EqualTo("Assets/real-cape.asset"));
        }

        [Test]
        public void Resolve_Falls_Back_To_The_Path()
        {
            var sidecar = SidecarWith(Entry("Cape", "Backpack_Recipe", "guid-unknown", "Assets/worn-cape.asset"));
            var locator = new FakeLocator();
            locator.Paths.Add("Assets/worn-cape.asset");
            locator.AddName("Cape", "Backpack_Recipe", "Assets/name-cape.asset", 1);

            var resolution = ZombieSidecarReader.Resolve(sidecar, locator);

            Assert.That(resolution.AllResolved, Is.True);
            Assert.That(resolution.Resolved[0].Rule, Is.EqualTo(WardrobeMatchRule.Path));
            Assert.That(resolution.Resolved[0].Path, Is.EqualTo("Assets/worn-cape.asset"));
        }

        [Test]
        public void Resolve_Falls_Back_To_The_Slot_And_Name()
        {
            var sidecar = SidecarWith(Entry("Chest", "Shirt_Shell_Recipe", "guid-unknown", "Assets/gone.asset"));
            var locator = new FakeLocator();
            locator.AddName("Chest", "Shirt_Shell_Recipe", "Assets/name-shirt.asset", 1);

            var resolution = ZombieSidecarReader.Resolve(sidecar, locator);

            Assert.That(resolution.AllResolved, Is.True);
            Assert.That(resolution.Resolved[0].Rule, Is.EqualTo(WardrobeMatchRule.Name));
            Assert.That(resolution.Resolved[0].Path, Is.EqualTo("Assets/name-shirt.asset"));
        }

        [Test]
        public void Resolve_Reports_An_Ambiguous_Name_As_Unresolved()
        {
            // Two Backpack_Recipe assets share a name; a name-only match must not pick one at random.
            var sidecar = SidecarWith(Entry("Cape", "Backpack_Recipe", string.Empty, string.Empty));
            var locator = new FakeLocator();
            locator.AddName("Cape", "Backpack_Recipe", "Assets/one.asset", 2);

            var resolution = ZombieSidecarReader.Resolve(sidecar, locator);

            Assert.That(resolution.AllResolved, Is.False);
            Assert.That(resolution.Resolved, Is.Empty);
            Assert.That(resolution.Unresolved, Has.Length.EqualTo(1));
            Assert.That(resolution.Unresolved[0].SlotName, Is.EqualTo("Cape"));
            Assert.That(resolution.Unresolved[0].Reason, Does.Contain("ambiguous"));
            Assert.That(resolution.Unresolved[0].Reason, Does.Contain("2 assets match"));
        }

        [Test]
        public void Resolve_Reports_A_No_Match_And_Never_Drops_An_Entry()
        {
            var sidecar = SidecarWith(
                Entry("Cape", "Missing_Recipe", "guid-unknown", "Assets/missing.asset"),
                null);
            var locator = new FakeLocator();

            var resolution = ZombieSidecarReader.Resolve(sidecar, locator);

            Assert.That(resolution.Resolved, Is.Empty);
            Assert.That(resolution.Unresolved, Has.Length.EqualTo(2));
            Assert.That(resolution.EntryCount, Is.EqualTo(sidecar.wardrobe.Length));
            Assert.That(resolution.Unresolved[0].Index, Is.EqualTo(0));
            Assert.That(resolution.Unresolved[0].Reason, Does.Contain("no wardrobe asset matched"));
            Assert.That(resolution.Unresolved[1].Index, Is.EqualTo(1));
            Assert.That(resolution.Unresolved[1].Reason, Does.Contain("null"));
        }

        // -----------------------------------------------------------------------------------------
        // Validation
        // -----------------------------------------------------------------------------------------

        [Test]
        public void TryRead_Rejects_Malformed_Json()
        {
            var ok = ZombieSidecarReader.TryRead("{ \"race\": ", Deserialize, out var sidecar, out var error);

            Assert.That(ok, Is.False);
            Assert.That(sidecar, Is.Null);
            Assert.That(error, Does.Contain("malformed"));
        }

        [Test]
        public void TryRead_Rejects_A_Missing_Profile()
        {
            const string json = "{\"race\":\"HumanMale\",\"seed\":1,\"atlasSize\":1024,\"wardrobe\":[]}";

            var ok = ZombieSidecarReader.TryRead(json, Deserialize, out var sidecar, out var error);

            Assert.That(ok, Is.False);
            Assert.That(sidecar, Is.Null);
            Assert.That(error, Does.Contain("profile"));
        }

        [Test]
        public void TryRead_Rejects_An_Empty_Race()
        {
            const string json =
                "{\"race\":\"   \",\"seed\":1,\"profile\":{\"raceName\":\"HumanMale\"},\"wardrobe\":[]}";

            var ok = ZombieSidecarReader.TryRead(json, Deserialize, out var sidecar, out var error);

            Assert.That(ok, Is.False);
            Assert.That(sidecar, Is.Null);
            Assert.That(error, Does.Contain("race"));
        }

        [Test]
        public void TryRead_Rejects_A_Missing_Wardrobe()
        {
            const string json = "{\"race\":\"HumanMale\",\"seed\":1,\"profile\":{\"raceName\":\"HumanMale\"}}";

            var ok = ZombieSidecarReader.TryRead(json, Deserialize, out var sidecar, out var error);

            Assert.That(ok, Is.False);
            Assert.That(sidecar, Is.Null);
            Assert.That(error, Does.Contain("wardrobe"));
        }

        // -----------------------------------------------------------------------------------------
        // Twin factory and round trip
        // -----------------------------------------------------------------------------------------

        [Test]
        public void MakeTwin_Keeps_The_Profile_And_Wardrobe_And_Sets_The_Twin_Fields()
        {
            var read = ZombieSidecarReader.TryRead(ReadFixture(MaleFixture), Deserialize, out var civilian, out var readError);
            Assert.That(read, Is.True, readError);

            var twin = ZombieSidecarReader.MakeTwin(civilian, "civilian-prefab-guid", 3, "look-hash-abc");

            Assert.That(twin.race, Is.EqualTo(civilian.race));
            Assert.That(twin.seed, Is.EqualTo(civilian.seed));
            Assert.That(twin.atlasSize, Is.EqualTo(civilian.atlasSize));
            Assert.That(twin.bodyId, Is.EqualTo("HumanMale_20261027"));
            Assert.That(twin.twinOfGuid, Is.EqualTo("civilian-prefab-guid"));
            Assert.That(twin.lookVersion, Is.EqualTo(3));
            Assert.That(twin.lookHash, Is.EqualTo("look-hash-abc"));

            AssertProfilesEqual(civilian.profile, twin.profile);
            AssertWardrobeEqual(civilian.wardrobe, twin.wardrobe);

            // A deep copy: applying the look to the twin must never mutate the civilian it came from.
            twin.profile.skinColor.r = -1f;
            twin.profile.bodyValues[0].dnaValue = -1f;
            twin.wardrobe[0].guid = "mutated";
            Assert.That(civilian.profile.skinColor.r, Is.Not.EqualTo(-1f));
            Assert.That(civilian.profile.bodyValues[0].dnaValue, Is.Not.EqualTo(-1f));
            Assert.That(civilian.wardrobe[0].guid, Is.Not.EqualTo("mutated"));
        }

        [Test]
        public void Zombie_Sidecar_Round_Trips_Through_System_Text_Json()
        {
            var read = ZombieSidecarReader.TryRead(ReadFixture(FemaleFixture), Deserialize, out var civilian, out var readError);
            Assert.That(read, Is.True, readError);

            var twin = ZombieSidecarReader.MakeTwin(civilian, "female-civilian-guid", 2, "female-look-hash");
            var json = JsonSerializer.Serialize(twin, JsonOptions);

            var reread = ZombieSidecarReader.TryRead(json, DeserializeZombie, out var parsedSidecar, out var rereadError);
            Assert.That(reread, Is.True, rereadError);

            var parsed = parsedSidecar as ZombieSidecar;
            Assert.That(parsed, Is.Not.Null);

            Assert.That(parsed.race, Is.EqualTo(twin.race));
            Assert.That(parsed.seed, Is.EqualTo(twin.seed));
            Assert.That(parsed.atlasSize, Is.EqualTo(twin.atlasSize));
            Assert.That(parsed.bodyId, Is.EqualTo(twin.bodyId));
            Assert.That(parsed.twinOfGuid, Is.EqualTo(twin.twinOfGuid));
            Assert.That(parsed.lookVersion, Is.EqualTo(twin.lookVersion));
            Assert.That(parsed.lookHash, Is.EqualTo(twin.lookHash));

            AssertProfilesEqual(twin.profile, parsed.profile);
            AssertWardrobeEqual(twin.wardrobe, parsed.wardrobe);
        }

        // -----------------------------------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------------------------------

        private static CivilianSidecar Deserialize(string json)
        {
            return JsonSerializer.Deserialize<CivilianSidecar>(json, JsonOptions);
        }

        private static CivilianSidecar DeserializeZombie(string json)
        {
            return JsonSerializer.Deserialize<ZombieSidecar>(json, JsonOptions);
        }

        private static string ReadFixture(string name)
        {
            return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "UmaZombies", "Fixtures", name));
        }

        private static CivilianSidecar SidecarWith(params SidecarWardrobeAsset[] entries)
        {
            return new CivilianSidecar
            {
                race = "HumanMale",
                seed = 1,
                atlasSize = 1024,
                profile = new CivilianProfileData { raceName = "HumanMale" },
                wardrobe = entries
            };
        }

        private static SidecarWardrobeAsset Entry(string slot, string recipe, string guid, string path)
        {
            return new SidecarWardrobeAsset
            {
                slotName = slot,
                recipeName = recipe,
                guid = guid,
                path = path
            };
        }

        private static void AssertProfilesEqual(CivilianProfileData expected, CivilianProfileData actual)
        {
            Assert.That(actual, Is.Not.Null);
            Assert.That(actual.raceName, Is.EqualTo(expected.raceName));

            AssertColorsEqual(expected.skinColor, actual.skinColor);
            AssertColorsEqual(expected.hairColor, actual.hairColor);
            AssertColorsEqual(expected.eyeColor, actual.eyeColor);

            Assert.That(actual.bodyValues, Has.Length.EqualTo(expected.bodyValues.Length));
            for (var i = 0; i < expected.bodyValues.Length; i++)
            {
                Assert.That(actual.bodyValues[i].dnaName, Is.EqualTo(expected.bodyValues[i].dnaName));
                Assert.That(actual.bodyValues[i].dnaValue, Is.EqualTo(expected.bodyValues[i].dnaValue));
            }

            var expectedSelection = expected.wardrobeSelection.entries;
            var actualSelection = actual.wardrobeSelection.entries;
            Assert.That(actualSelection, Has.Length.EqualTo(expectedSelection.Length));
            for (var i = 0; i < expectedSelection.Length; i++)
            {
                Assert.That(actualSelection[i].slotName, Is.EqualTo(expectedSelection[i].slotName));
                Assert.That(actualSelection[i].recipeName, Is.EqualTo(expectedSelection[i].recipeName));
            }
        }

        private static void AssertWardrobeEqual(SidecarWardrobeAsset[] expected, SidecarWardrobeAsset[] actual)
        {
            Assert.That(actual, Has.Length.EqualTo(expected.Length));
            for (var i = 0; i < expected.Length; i++)
            {
                Assert.That(actual[i].slotName, Is.EqualTo(expected[i].slotName));
                Assert.That(actual[i].recipeName, Is.EqualTo(expected[i].recipeName));
                Assert.That(actual[i].guid, Is.EqualTo(expected[i].guid));
                Assert.That(actual[i].path, Is.EqualTo(expected[i].path));
            }
        }

        private static void AssertColorsEqual(SidecarColor expected, SidecarColor actual)
        {
            Assert.That(actual, Is.Not.Null);
            Assert.That(actual.r, Is.EqualTo(expected.r));
            Assert.That(actual.g, Is.EqualTo(expected.g));
            Assert.That(actual.b, Is.EqualTo(expected.b));
            Assert.That(actual.a, Is.EqualTo(expected.a));
        }

        /// <summary>Fake locator: each lookup rule is populated independently so the order is provable.</summary>
        private sealed class FakeLocator : IRecipeLocator
        {
            public readonly Dictionary<string, string> PathsByGuid = new(StringComparer.Ordinal);
            public readonly HashSet<string> Paths = new(StringComparer.Ordinal);
            private readonly Dictionary<string, NameLookup> _byName = new(StringComparer.Ordinal);

            public void AddName(string slot, string name, string path, int matches)
            {
                _byName[slot + "|" + name] = new NameLookup(path, matches);
            }

            public bool TryGuid(string guid, out string path)
            {
                return PathsByGuid.TryGetValue(guid, out path);
            }

            public bool PathExists(string path)
            {
                return Paths.Contains(path);
            }

            public bool TryName(string slot, string name, out string path, out int matches)
            {
                if (_byName.TryGetValue(slot + "|" + name, out var lookup))
                {
                    path = lookup.Path;
                    matches = lookup.Matches;
                    return matches > 0;
                }

                path = null;
                matches = 0;
                return false;
            }

            public sealed class NameLookup
            {
                public NameLookup(string path, int matches)
                {
                    Path = path;
                    Matches = matches;
                }

                public string Path { get; }
                public int Matches { get; }
            }
        }
    }
}
