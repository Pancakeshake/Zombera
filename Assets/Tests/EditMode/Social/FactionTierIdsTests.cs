// Scope: faction tier ids and the exact FactionRank text mapping (PLAN §11c).
using NUnit.Framework;
using Zombera.Factions;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class FactionTierIdsTests
    {
        [Test]
        public void IsKnownAcceptsEveryTierConstant()
        {
            string[] tiers =
            {
                FactionTierIds.BanditAmateur,
                FactionTierIds.BanditThug,
                FactionTierIds.BanditRaider,
                FactionTierIds.BanditWarband,
                FactionTierIds.PoliceOfficer,
                FactionTierIds.GovernmentArmy,
                FactionTierIds.GovernmentSpecOps,
                FactionTierIds.SurvivorDeserter,
                FactionTierIds.IronhavenResident,
                FactionTierIds.IronhavenGuard,
                FactionTierIds.SurvivorGroup
            };

            Assert.That(tiers.Length, Is.EqualTo(11));
            for (int i = 0; i < tiers.Length; i++)
            {
                Assert.That(FactionTierIds.IsKnown(tiers[i]), Is.True, tiers[i]);
            }
        }

        [Test]
        public void IsKnownRejectsNullOrUnknownTiers()
        {
            Assert.That(FactionTierIds.IsKnown(null), Is.False);
            Assert.That(FactionTierIds.IsKnown(string.Empty), Is.False);
            Assert.That(FactionTierIds.IsKnown("bandit.raiders"), Is.False);
        }

        [Test]
        public void IndexOfRejectsNullOrUnknownTiers()
        {
            Assert.That(FactionTierIds.IndexOf(null), Is.EqualTo(-1));
            Assert.That(FactionTierIds.IndexOf("nope"), Is.EqualTo(-1));
        }

        [Test]
        public void AtAndIndexOfRoundTripEveryTier()
        {
            string[] tiers =
            {
                FactionTierIds.BanditAmateur,
                FactionTierIds.BanditThug,
                FactionTierIds.BanditRaider,
                FactionTierIds.BanditWarband,
                FactionTierIds.PoliceOfficer,
                FactionTierIds.GovernmentArmy,
                FactionTierIds.GovernmentSpecOps,
                FactionTierIds.SurvivorDeserter,
                FactionTierIds.IronhavenResident,
                FactionTierIds.IronhavenGuard,
                FactionTierIds.SurvivorGroup
            };

            Assert.That(FactionTierIds.Count, Is.EqualTo(tiers.Length));
            for (int i = 0; i < tiers.Length; i++)
            {
                Assert.That(FactionTierIds.At(i), Is.EqualTo(tiers[i]));
                Assert.That(FactionTierIds.IndexOf(tiers[i]), Is.EqualTo(i));
            }
        }

        [Test]
        public void PoliceOfficerKeepsItsPersistedIndexAndTheOldIdIsUnknown()
        {
            Assert.That(FactionTierIds.IndexOf("police.officer"), Is.EqualTo(4));
            Assert.That(FactionTierIds.IndexOf("government.police"), Is.EqualTo(-1));
        }

        [Test]
        public void AtRejectsOutOfRangeIndexes()
        {
            Assert.That(FactionTierIds.At(-1), Is.EqualTo(null));
            Assert.That(FactionTierIds.At(11), Is.EqualTo(null));
        }

        [Test]
        public void FactionRankTextRoundTripsEveryRank()
        {
            FactionRank[] ranks =
            {
                FactionRank.RankAndFile,
                FactionRank.Lieutenant,
                FactionRank.Vice,
                FactionRank.Leader
            };
            string[] expected = { "rankAndFile", "lieutenant", "vice", "leader" };

            for (int i = 0; i < ranks.Length; i++)
            {
                string text = FactionRankText.Format(ranks[i]);
                Assert.That(text, Is.EqualTo(expected[i]));
                FactionRank parsed;
                Assert.That(FactionRankText.TryParse(text, out parsed), Is.True, text);
                Assert.That(parsed, Is.EqualTo(ranks[i]));
            }
        }

        [Test]
        public void TryParseRejectsNullAndCaseMismatch()
        {
            FactionRank rank;
            Assert.That(FactionRankText.TryParse(null, out rank), Is.False);
            Assert.That(rank, Is.EqualTo(FactionRank.RankAndFile));
            Assert.That(FactionRankText.TryParse("Leader", out rank), Is.False);
            Assert.That(rank, Is.EqualTo(FactionRank.RankAndFile));
        }
    }
}
