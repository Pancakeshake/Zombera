// Scope: generated civilians and survivors carry survivor.neutral + survivor.group; the recruit gate and FactionIdFor accept them; old saves still load.
using NUnit.Framework;
using Zombera.Factions;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class NpcFactionIdentityTests
    {
        // Literal because this assembly does not reference Zombera.Gameplay, where FactionIds lives.
        private const string SurvivorNeutral = "survivor.neutral";

        private static NpcProfile GeneratedSurvivor(int seed)
        {
            var profile = NpcProfileGenerator.Generate(NpcProfileGeneratorTests.Inputs(seed), NamePoolsForTests.Create());
            NpcFactionIdentity.StampGeneratedSurvivor(profile);
            return profile;
        }

        [Test]
        public void GeneratedSurvivorCarriesFactionAndTier()
        {
            var profile = GeneratedSurvivor(11);

            Assert.AreEqual(SurvivorNeutral, profile.FactionId);
            Assert.AreEqual(FactionTierIds.SurvivorGroup, profile.BaseTierId);
            Assert.AreEqual(FactionRank.RankAndFile, profile.BaseRank);
        }

        [Test]
        public void RecruitGateAdmitsGeneratedSurvivors()
        {
            for (var seed = 1; seed <= 50; seed++)
                Assert.IsFalse(RecruitRankGate.Refuses(GeneratedSurvivor(seed)), "seed " + seed);
        }

        [Test]
        public void FactionIdForGivesSurvivorNeutralStanding()
        {
            Assert.AreEqual(SurvivorNeutral, NpcFactionIdentity.FactionIdFor(GeneratedSurvivor(7)));
        }

        [Test]
        public void IdsSurviveASaveRoundTrip()
        {
            var reread = NpcProfileJson.Read(NpcProfileJson.Write(GeneratedSurvivor(3)));

            Assert.AreEqual(SurvivorNeutral, reread.FactionId);
            Assert.AreEqual(FactionTierIds.SurvivorGroup, reread.BaseTierId);
        }

        [Test]
        public void SaveWithoutIdsStillLoadsAsASurvivor()
        {
            var legacy = NpcProfileJson.Read("{\"firstName\": \"Ada\", \"lastName\": \"Vance\", \"age\": 30, \"faction\": \"civilians\"}");

            Assert.IsNotNull(legacy);
            Assert.IsFalse(legacy.HasFaction);
            Assert.AreEqual(SurvivorNeutral, NpcFactionIdentity.FactionIdFor(legacy));
            Assert.IsFalse(RecruitRankGate.Refuses(legacy));
        }

        [Test]
        public void PoliceOfficerResolvesToGovernmentAndSurvivesASaveRoundTrip()
        {
            var police = GeneratedSurvivor(5);
            NpcFactionIdentity.StampPoliceOfficer(police);
            var reread = NpcProfileJson.Read(NpcProfileJson.Write(police));
            Assert.AreEqual("government", NpcFactionIdentity.FactionIdFor(reread));
            Assert.AreEqual(FactionTierIds.PoliceOfficer, reread.BaseTierId);
            Assert.AreEqual(FactionRank.RankAndFile, reread.BaseRank);
        }

        [Test]
        public void OldPoliceSaveWithoutIdsStillLoads()
        {
            var legacy = NpcProfileJson.Read("{\"firstName\": \"Bo\", \"occupation\": \"police\", \"faction\": \"civilians\"}");
            Assert.IsNotNull(legacy);
            Assert.AreEqual("police", legacy.Occupation);
            Assert.IsFalse(legacy.HasFaction);
            Assert.AreEqual(SurvivorNeutral, NpcFactionIdentity.FactionIdFor(legacy));
        }
    }
}
