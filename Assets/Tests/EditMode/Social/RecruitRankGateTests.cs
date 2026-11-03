// Scope: RecruitRankGate refuses only faction members whose world-start tier and rank are above the recruitable level.
using NUnit.Framework;
using Zombera.Factions;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class RecruitRankGateTests
    {
        private static readonly FactionRank[] Ranks =
        {
            FactionRank.RankAndFile,
            FactionRank.Lieutenant,
            FactionRank.Vice,
            FactionRank.Leader
        };

        [Test]
        public void RefusesNullProfile()
        {
            Assert.That(RecruitRankGate.Refuses(null), Is.False);
        }

        [Test]
        public void RefusesProfileWithoutFaction()
        {
            NpcProfile profile = Profile(FactionTierIds.GovernmentSpecOps, FactionRank.Leader);
            profile.FactionId = null;

            Assert.That(profile.HasFaction, Is.False);
            Assert.That(RecruitRankGate.Refuses(profile), Is.False);
        }

        [Test]
        public void RefusesMatchesRankTierBandsForEveryTierAndRank()
        {
            int refused = 0;
            int accepted = 0;

            for (int i = 0; i < FactionTierIds.Count; i++)
            {
                string tier = FactionTierIds.At(i);
                for (int r = 0; r < Ranks.Length; r++)
                {
                    NpcProfile profile = Profile(tier, Ranks[r]);
                    bool expected = !RankTierBands.IsRecruitable(tier, Ranks[r]);

                    Assert.That(RecruitRankGate.Refuses(profile), Is.EqualTo(expected), tier + " / " + Ranks[r]);

                    if (expected) refused++;
                    else accepted++;
                }
            }

            Assert.That(refused > 0, Is.True, "the table must contain at least one refused case");
            Assert.That(accepted > 0, Is.True, "the table must contain at least one accepted case");
        }

        [Test]
        public void RefusesIgnoresCurrentRank()
        {
            for (int i = 0; i < FactionTierIds.Count; i++)
            {
                string tier = FactionTierIds.At(i);
                for (int r = 0; r < Ranks.Length; r++)
                {
                    NpcProfile currentLeader = Profile(tier, Ranks[r]);
                    currentLeader.Rank = FactionRank.Leader;
                    NpcProfile currentRankAndFile = Profile(tier, Ranks[r]);
                    currentRankAndFile.Rank = FactionRank.RankAndFile;

                    Assert.That(
                        RecruitRankGate.Refuses(currentLeader),
                        Is.EqualTo(RecruitRankGate.Refuses(currentRankAndFile)),
                        tier + " / " + Ranks[r]);
                }
            }
        }

        [Test]
        public void RefusesUnknownTierWhenProfileHasFaction()
        {
            NpcProfile profile = Profile("nope", FactionRank.RankAndFile);

            Assert.That(profile.HasFaction, Is.True);
            Assert.That(RecruitRankGate.Refuses(profile), Is.True);
        }

        private static NpcProfile Profile(string tierId, FactionRank baseRank)
        {
            NpcProfile profile = new NpcProfile();
            profile.FactionId = "law.police";
            profile.BaseTierId = tierId;
            profile.BaseRank = baseRank;
            return profile;
        }
    }
}
