// Scope: pins every RankTierBands cell (PLAN §11d), its recruitable ceiling and the tier drift guard.
using NUnit.Framework;
using Zombera.Factions;

namespace Zombera.Tests.Skills
{
    [TestFixture]
    public sealed class RankTierBandsTests
    {
        private static readonly FactionRank[] Ranks =
        {
            FactionRank.RankAndFile,
            FactionRank.Lieutenant,
            FactionRank.Vice,
            FactionRank.Leader
        };

        [TestCase(FactionTierIds.BanditAmateur, FactionRank.RankAndFile, RankBandKind.Banded, 1, 20)]
        [TestCase(FactionTierIds.BanditAmateur, FactionRank.Lieutenant, RankBandKind.Banded, 20, 30)]
        [TestCase(FactionTierIds.BanditAmateur, FactionRank.Vice, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.BanditAmateur, FactionRank.Leader, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.BanditThug, FactionRank.RankAndFile, RankBandKind.Banded, 15, 35)]
        [TestCase(FactionTierIds.BanditThug, FactionRank.Lieutenant, RankBandKind.Banded, 35, 45)]
        [TestCase(FactionTierIds.BanditThug, FactionRank.Vice, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.BanditThug, FactionRank.Leader, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.BanditRaider, FactionRank.RankAndFile, RankBandKind.Banded, 30, 50)]
        [TestCase(FactionTierIds.BanditRaider, FactionRank.Lieutenant, RankBandKind.Banded, 50, 65)]
        [TestCase(FactionTierIds.BanditRaider, FactionRank.Vice, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.BanditRaider, FactionRank.Leader, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.BanditWarband, FactionRank.RankAndFile, RankBandKind.Banded, 45, 65)]
        [TestCase(FactionTierIds.BanditWarband, FactionRank.Lieutenant, RankBandKind.Banded, 60, 75)]
        [TestCase(FactionTierIds.BanditWarband, FactionRank.Vice, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.BanditWarband, FactionRank.Leader, RankBandKind.Banded, 90, 100)]
        [TestCase(FactionTierIds.PoliceOfficer, FactionRank.RankAndFile, RankBandKind.Banded, 30, 50)]
        [TestCase(FactionTierIds.PoliceOfficer, FactionRank.Lieutenant, RankBandKind.Banded, 45, 55)]
        [TestCase(FactionTierIds.PoliceOfficer, FactionRank.Vice, RankBandKind.Banded, 50, 60)]
        [TestCase(FactionTierIds.PoliceOfficer, FactionRank.Leader, RankBandKind.Banded, 60, 70)]
        [TestCase(FactionTierIds.GovernmentArmy, FactionRank.RankAndFile, RankBandKind.Banded, 50, 60)]
        [TestCase(FactionTierIds.GovernmentArmy, FactionRank.Lieutenant, RankBandKind.Banded, 60, 70)]
        [TestCase(FactionTierIds.GovernmentArmy, FactionRank.Vice, RankBandKind.Banded, 75, 85)]
        [TestCase(FactionTierIds.GovernmentArmy, FactionRank.Leader, RankBandKind.Banded, 95, 100)]
        [TestCase(FactionTierIds.GovernmentSpecOps, FactionRank.RankAndFile, RankBandKind.Banded, 80, 90)]
        [TestCase(FactionTierIds.GovernmentSpecOps, FactionRank.Lieutenant, RankBandKind.Banded, 90, 95)]
        [TestCase(FactionTierIds.GovernmentSpecOps, FactionRank.Vice, RankBandKind.Banded, 100, 100)]
        [TestCase(FactionTierIds.GovernmentSpecOps, FactionRank.Leader, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.SurvivorDeserter, FactionRank.RankAndFile, RankBandKind.Banded, 40, 50)]
        [TestCase(FactionTierIds.SurvivorDeserter, FactionRank.Lieutenant, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.SurvivorDeserter, FactionRank.Vice, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.SurvivorDeserter, FactionRank.Leader, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.IronhavenResident, FactionRank.RankAndFile, RankBandKind.PersonRoll, 0, 0)]
        [TestCase(FactionTierIds.IronhavenResident, FactionRank.Lieutenant, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.IronhavenResident, FactionRank.Vice, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.IronhavenResident, FactionRank.Leader, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.IronhavenGuard, FactionRank.RankAndFile, RankBandKind.Banded, 20, 40)]
        [TestCase(FactionTierIds.IronhavenGuard, FactionRank.Lieutenant, RankBandKind.Banded, 45, 59)]
        [TestCase(FactionTierIds.IronhavenGuard, FactionRank.Vice, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.IronhavenGuard, FactionRank.Leader, RankBandKind.Banded, 60, 80)]
        [TestCase(FactionTierIds.SurvivorGroup, FactionRank.RankAndFile, RankBandKind.PersonRoll, 0, 0)]
        [TestCase(FactionTierIds.SurvivorGroup, FactionRank.Lieutenant, RankBandKind.Banded, 20, 35)]
        [TestCase(FactionTierIds.SurvivorGroup, FactionRank.Vice, RankBandKind.None, 0, 0)]
        [TestCase(FactionTierIds.SurvivorGroup, FactionRank.Leader, RankBandKind.None, 0, 0)]
        public void CellIsPinned(string tierId, FactionRank rank, RankBandKind kind, int min, int max)
        {
            string cell = tierId + " " + rank;

            Assert.That(RankTierBands.GetKind(tierId, rank), Is.EqualTo(kind), cell);
            bool banded = RankTierBands.TryGet(tierId, rank, out int actualMin, out int actualMax);
            Assert.That(banded, Is.EqualTo(kind == RankBandKind.Banded), cell);
            Assert.That(actualMin, Is.EqualTo(min), cell);
            Assert.That(actualMax, Is.EqualTo(max), cell);
        }

        [TestCase(FactionTierIds.BanditAmateur, FactionRank.RankAndFile, true)]
        [TestCase(FactionTierIds.BanditAmateur, FactionRank.Lieutenant, true)]
        [TestCase(FactionTierIds.BanditThug, FactionRank.Lieutenant, true)]
        [TestCase(FactionTierIds.BanditRaider, FactionRank.RankAndFile, true)]
        [TestCase(FactionTierIds.PoliceOfficer, FactionRank.RankAndFile, true)]
        [TestCase(FactionTierIds.SurvivorDeserter, FactionRank.RankAndFile, true)]
        [TestCase(FactionTierIds.IronhavenResident, FactionRank.RankAndFile, true)]
        [TestCase(FactionTierIds.IronhavenGuard, FactionRank.RankAndFile, true)]
        [TestCase(FactionTierIds.SurvivorGroup, FactionRank.RankAndFile, true)]
        [TestCase(FactionTierIds.SurvivorGroup, FactionRank.Lieutenant, true)]
        [TestCase(FactionTierIds.BanditRaider, FactionRank.Lieutenant, false)]
        [TestCase(FactionTierIds.BanditWarband, FactionRank.RankAndFile, false)]
        [TestCase(FactionTierIds.PoliceOfficer, FactionRank.Lieutenant, false)]
        [TestCase(FactionTierIds.GovernmentArmy, FactionRank.RankAndFile, false)]
        [TestCase(FactionTierIds.GovernmentSpecOps, FactionRank.Vice, false)]
        [TestCase(FactionTierIds.IronhavenGuard, FactionRank.Lieutenant, false)]
        [TestCase(FactionTierIds.IronhavenGuard, FactionRank.Leader, false)]
        [TestCase(FactionTierIds.BanditAmateur, FactionRank.Vice, false)]
        [TestCase("nope", FactionRank.RankAndFile, false)]
        [TestCase(null, FactionRank.RankAndFile, false)]
        public void IsRecruitableMatchesTheBandCeiling(string tierId, FactionRank rank, bool expected)
        {
            Assert.That(RankTierBands.IsRecruitable(tierId, rank), Is.EqualTo(expected), tierId + " " + rank);
        }

        [Test]
        public void EveryKnownTierHasARankAndFileRow()
        {
            for (int i = 0; i < FactionTierIds.Count; i++)
            {
                string tierId = FactionTierIds.At(i);
                Assert.That(RankTierBands.GetKind(tierId, FactionRank.RankAndFile),
                    Is.Not.EqualTo(RankBandKind.None), "tier " + tierId + " needs a RankAndFile band row");
            }
        }

        [Test]
        public void EveryBandedCellIsInRange()
        {
            for (int i = 0; i < FactionTierIds.Count; i++)
            {
                string tierId = FactionTierIds.At(i);
                for (int r = 0; r < Ranks.Length; r++)
                {
                    FactionRank rank = Ranks[r];
                    if (RankTierBands.GetKind(tierId, rank) != RankBandKind.Banded) continue;

                    string cell = tierId + " " + rank;
                    Assert.That(RankTierBands.TryGet(tierId, rank, out int min, out int max), Is.True, cell);
                    Assert.That(min, Is.GreaterThanOrEqualTo(1), cell);
                    Assert.That(min, Is.LessThanOrEqualTo(max), cell);
                    Assert.That(max, Is.LessThanOrEqualTo(100), cell);
                }
            }
        }
    }
}
