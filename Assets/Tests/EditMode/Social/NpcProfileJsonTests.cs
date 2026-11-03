// Profile JSON (PLAN 10): byte-identical determinism over 1,000 seeds and a lossless round trip.
using System;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using Zombera.Factions;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class NpcProfileJsonTests
    {
        [Test]
        public void SameSeedsProduceTheSameSha256OfConcatenatedProfileJson()
        {
            string first = HashProfiles(1000);
            string second = HashProfiles(1000);
            Assert.AreEqual(first, second);
            Assert.AreEqual(64, first.Length);
        }

        [Test]
        public void SampleProfilesRoundTripThroughJsonUnchanged()
        {
            NpcProfile[] profiles = SocialTestFixtures.LoadSampleProfiles();
            Assert.AreEqual(3, profiles.Length);
            for (int i = 0; i < profiles.Length; i++)
            {
                string written = NpcProfileJson.Write(profiles[i]);
                NpcProfile reread = NpcProfileJson.Read(written);
                Assert.AreEqual(written, NpcProfileJson.Write(reread), "profile " + profiles[i].FirstName);
            }
        }

        [Test]
        public void WriterUsesAFixedKeyOrderAndNewlines()
        {
            NpcProfile profile = SocialTestFixtures.ProfileNamed("Dale");
            string json = NpcProfileJson.Write(profile);
            Assert.IsTrue(json.StartsWith("{\n  \"schemaVersion\": 1,\n  \"npcKey\": \"p:1042\",", StringComparison.Ordinal), json);
            Assert.IsFalse(json.Contains("\r"), "profile JSON must use '\n' line endings");
            StringAssert.Contains("\"firstName\": \"Dale\"", json);
        }

        [Test]
        public void ReaderRejectsANewerSchemaVersion()
        {
            string json = "{\"schemaVersion\": 2, \"personId\": 1}";
            NpcProfile profile;
            string error;
            Assert.IsFalse(NpcProfileJson.TryRead(json, out profile, out error));
            StringAssert.Contains("schemaVersion", error);
        }

        [Test]
        public void ReaderDefaultsAMissingSchemaVersionToTheCurrentOne()
        {
            NpcProfile profile = NpcProfileJson.Read("{\"firstName\": \"Ada\", \"lastName\": \"Vance\", \"age\": 30, \"traits\": [\"calm\",\"kind\",\"loyal\"]}");
            Assert.AreEqual(1, profile.SchemaVersion);
            Assert.AreEqual("a:ada_vance", profile.Key.Format(), "authored id is lowercased first_last");
        }

        [Test]
        public void AuthoredProfilesIgnoreTheirPersonIdWhenNpcKeyIsAbsent()
        {
            // P0d F2: seedSource "authored" wins over personId, so authored line filters (npcKeys) can match.
            NpcProfile marisol = SocialTestFixtures.ProfileNamed("Marisol");
            Assert.AreEqual("a:marisol_vance", marisol.Key.Format());
            Assert.AreEqual("p:1042", SocialTestFixtures.ProfileNamed("Dale").Key.Format(), "population keeps p:<personId>");

            NpcProfile explicitKey = NpcProfileJson.Read(
                "{\"seedSource\": \"authored\", \"personId\": 4, \"npcKey\": \"a:custom\", \"firstName\": \"X\"}");
            Assert.AreEqual("a:custom", explicitKey.Key.Format(), "an explicit npcKey always wins");
        }

        [Test]
        public void GeneratedProfileRoundTripsFieldForField()
        {
            NpcProfile generated = NpcProfileGenerator.Generate(
                NpcProfileGeneratorTests.Inputs(77),
                NamePoolsForTests.Create());
            NpcProfile reread = NpcProfileJson.Read(NpcProfileJson.Write(generated));
            Assert.AreEqual(generated.Key.Format(), reread.Key.Format());
            Assert.AreEqual(generated.Age, reread.Age);
            Assert.AreEqual(generated.Sex, reread.Sex);
            Assert.AreEqual(generated.Wealth, reread.Wealth);
            Assert.AreEqual(generated.Cash, reread.Cash);
            Assert.AreEqual(generated.BaseStats.Trust, reread.BaseStats.Trust);
            Assert.AreEqual(generated.BaseStats.Attraction, reread.BaseStats.Attraction);
            Assert.AreEqual(generated.Occupation, reread.Occupation);
            Assert.AreEqual(generated.Faction, reread.Faction);
            Assert.AreEqual(generated.Voice.Register, reread.Voice.Register);
            Assert.AreEqual(generated.Voice.Verbosity, reread.Voice.Verbosity);
            Assert.AreEqual(generated.Traits.Length, reread.Traits.Length);
            Assert.AreEqual(generated.Likes.Length, reread.Likes.Length);
            Assert.AreEqual(generated.HomePlace, reread.HomePlace);
        }

        [Test]
        public void ProfilesWithoutFactionIdWriteNoFactionFields()
        {
            NpcProfile profile = SocialTestFixtures.ProfileNamed("Dale");
            Assert.That(profile.HasFaction, Is.False, "the sample profile is unaffiliated");
            string json = NpcProfileJson.Write(profile);
            Assert.That(json.Contains("\"factionId\":"), Is.False, json);
            Assert.That(json.Contains("\"baseTierId\":"), Is.False, json);
            Assert.That(json.Contains("\"rank\":"), Is.False, json);
            Assert.That(json.Contains("\"baseRank\":"), Is.False, json);
        }

        [Test]
        public void FactionFieldsRoundTripThroughJson()
        {
            NpcProfile profile = SocialTestFixtures.ProfileNamed("Dale");
            profile.FactionId = "government";
            profile.BaseTierId = FactionTierIds.PoliceOfficer;
            profile.Rank = FactionRank.Vice;
            profile.BaseRank = FactionRank.Lieutenant;
            NpcProfile reread = NpcProfileJson.Read(NpcProfileJson.Write(profile));
            Assert.That(reread.FactionId, Is.EqualTo("government"));
            Assert.That(reread.BaseTierId, Is.EqualTo(FactionTierIds.PoliceOfficer));
            Assert.That(reread.Rank, Is.EqualTo(FactionRank.Vice));
            Assert.That(reread.BaseRank, Is.EqualTo(FactionRank.Lieutenant));
        }

        [Test]
        public void MissingBaseTierIdRoundTripsAsNull()
        {
            NpcProfile profile = SocialTestFixtures.ProfileNamed("Dale");
            profile.FactionId = "government";
            profile.BaseTierId = null;
            string json = NpcProfileJson.Write(profile);
            Assert.That(json.Contains("\"baseTierId\": null"), Is.True, json);
            NpcProfile reread = NpcProfileJson.Read(json);
            Assert.That(reread.BaseTierId, Is.Null);
        }

        [Test]
        public void ReaderRejectsAnUnknownRank()
        {
            string json = "{\"factionId\": \"law.police\", \"rank\": \"general\"}";
            NpcProfile profile;
            string error;
            Assert.That(NpcProfileJson.TryRead(json, out profile, out error), Is.False);
            Assert.That(profile, Is.Null);
            Assert.That(error != null, Is.True);
            if (error != null)
            {
                Assert.That(error.IndexOf("rank", StringComparison.Ordinal) >= 0, Is.True, error);
            }
        }

        private static string HashProfiles(int count)
        {
            NamePoolSet names = NamePoolsForTests.Create();
            var text = new StringBuilder(count * 1024);
            for (int seed = 0; seed < count; seed++)
            {
                NpcProfile profile = NpcProfileGenerator.Generate(NpcProfileGeneratorTests.Inputs(seed), names);
                text.Append(NpcProfileJson.Write(profile));
            }

            using (var sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToString()));
                var hex = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    hex.Append(hash[i].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
                }

                return hex.ToString();
            }
        }
    }
}
