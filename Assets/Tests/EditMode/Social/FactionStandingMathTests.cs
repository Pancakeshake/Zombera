// FactionStandingMathTests.cs
// Scope: the pure standing math and the daily caps. Tuning defaults are the Wanted Police proposal;
// these tests pin the contract that gameplay code relies on.

using NUnit.Framework;
using Zombera.Factions;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class FactionStandingMathTests
    {
        [Test]
        public void PoliceOfficerKillRankAndFileIsMinusFive()
        {
            var t = FactionStandingTuning.CreateDefault();

            var delta = FactionStandingMath.Delta(
                t, StandingEventKind.Killed, FactionTierIds.PoliceOfficer, FactionRank.RankAndFile);

            Assert.That(delta, Is.EqualTo(-5));
        }

        [Test]
        public void PoliceOfficerKillLeaderIsMinusForty()
        {
            var t = FactionStandingTuning.CreateDefault();

            var delta = FactionStandingMath.Delta(
                t, StandingEventKind.Killed, FactionTierIds.PoliceOfficer, FactionRank.Leader);

            Assert.That(delta, Is.EqualTo(-40));
        }

        [Test]
        public void ArmyKillLeaderIsMinusSixty()
        {
            var t = FactionStandingTuning.CreateDefault();

            var delta = FactionStandingMath.Delta(
                t, StandingEventKind.Killed, FactionTierIds.GovernmentArmy, FactionRank.Leader);

            Assert.That(delta, Is.EqualTo(-60));
        }

        [Test]
        public void ArmyKillRankAndFileRoundsAwayFromZeroToMinusEight()
        {
            var t = FactionStandingTuning.CreateDefault();

            var delta = FactionStandingMath.Delta(
                t, StandingEventKind.Killed, FactionTierIds.GovernmentArmy, FactionRank.RankAndFile);

            Assert.That(delta, Is.EqualTo(-8));
        }

        [Test]
        public void SpecOpsKillViceIsMinusForty()
        {
            var t = FactionStandingTuning.CreateDefault();

            var delta = FactionStandingMath.Delta(
                t, StandingEventKind.Killed, FactionTierIds.GovernmentSpecOps, FactionRank.Vice);

            Assert.That(delta, Is.EqualTo(-40));
        }

        [Test]
        public void AssaultPoliceRankAndFileIsMinusTwo()
        {
            var t = FactionStandingTuning.CreateDefault();

            var delta = FactionStandingMath.Delta(
                t, StandingEventKind.Attacked, FactionTierIds.PoliceOfficer, FactionRank.RankAndFile);

            Assert.That(delta, Is.EqualTo(-2));
        }

        [Test]
        public void AssassinationFailedViceIsMinusSixty()
        {
            var t = FactionStandingTuning.CreateDefault();

            var delta = FactionStandingMath.Delta(
                t, StandingEventKind.AssassinationFailed, FactionTierIds.GovernmentArmy, FactionRank.Vice);

            Assert.That(delta, Is.EqualTo(-60));
        }

        [Test]
        public void MemberHealedIsTwo()
        {
            var t = FactionStandingTuning.CreateDefault();

            Assert.That(
                FactionStandingMath.Delta(
                    t, StandingEventKind.MemberHealed, FactionTierIds.PoliceOfficer, FactionRank.RankAndFile),
                Is.EqualTo(2));
        }

        [Test]
        public void TheftFromMemberIsMinusThree()
        {
            var t = FactionStandingTuning.CreateDefault();

            Assert.That(
                FactionStandingMath.Delta(
                    t, StandingEventKind.TheftFromMember, FactionTierIds.PoliceOfficer, FactionRank.RankAndFile),
                Is.EqualTo(-3));
        }

        [Test]
        public void SiteTheftOrTrespassIsMinusFive()
        {
            var t = FactionStandingTuning.CreateDefault();

            Assert.That(
                FactionStandingMath.Delta(
                    t, StandingEventKind.SiteTheftOrTrespass, FactionTierIds.PoliceOfficer, FactionRank.RankAndFile),
                Is.EqualTo(-5));
        }

        [Test]
        public void BountyPaidIsFive()
        {
            var t = FactionStandingTuning.CreateDefault();

            Assert.That(
                FactionStandingMath.Delta(
                    t, StandingEventKind.BountyPaid, FactionTierIds.PoliceOfficer, FactionRank.RankAndFile),
                Is.EqualTo(5));
        }

        [Test]
        public void IntimidatedIsMinusFive()
        {
            var t = FactionStandingTuning.CreateDefault();

            Assert.That(
                FactionStandingMath.Delta(
                    t, StandingEventKind.Intimidated, FactionTierIds.PoliceOfficer, FactionRank.RankAndFile),
                Is.EqualTo(-5));
        }

        [Test]
        public void QuestDeltaClampsMagnitudeAndKeepsSign()
        {
            var t = FactionStandingTuning.CreateDefault();

            Assert.That(FactionStandingMath.QuestDelta(t, true, 12), Is.EqualTo(12));
            Assert.That(FactionStandingMath.QuestDelta(t, true, 40), Is.EqualTo(15));
            Assert.That(FactionStandingMath.QuestDelta(t, false, 7), Is.EqualTo(-7));
            Assert.That(FactionStandingMath.QuestDelta(t, true, -3), Is.EqualTo(3));
        }

        [Test]
        public void NullOrUnknownTierUsesOtherFactor()
        {
            var t = FactionStandingTuning.CreateDefault();

            Assert.That(FactionStandingMath.TierFactor(t, null), Is.EqualTo(1f));
            Assert.That(FactionStandingMath.TierFactor(t, "nope"), Is.EqualTo(1f));
            Assert.That(
                FactionStandingMath.Delta(t, StandingEventKind.Killed, null, FactionRank.RankAndFile),
                Is.EqualTo(-5));
        }

        [Test]
        public void ZombieDailyCapAccumulatesAndResetsNextDay()
        {
            var t = FactionStandingTuning.CreateDefault();
            var caps = new FactionStandingDailyCaps();

            Assert.That(caps.AddZombieKills("government", 25, 1, t), Is.EqualTo(2));
            Assert.That(caps.AddZombieKills("government", 5, 1, t), Is.EqualTo(1));
            Assert.That(caps.AddZombieKills("government", 100, 1, t), Is.EqualTo(2));
            Assert.That(caps.AddZombieKills("government", 10, 2, t), Is.EqualTo(1));
        }

        [Test]
        public void HealDailyCapAccumulatesAndResetsNextDay()
        {
            var t = FactionStandingTuning.CreateDefault();
            var caps = new FactionStandingDailyCaps();

            Assert.That(caps.AddHeal("government", 1, t), Is.EqualTo(2));
            Assert.That(caps.AddHeal("government", 1, t), Is.EqualTo(2));
            Assert.That(caps.AddHeal("government", 1, t), Is.EqualTo(2));
            Assert.That(caps.AddHeal("government", 1, t), Is.EqualTo(0));
            Assert.That(caps.AddHeal("government", 2, t), Is.EqualTo(2));
        }
    }
}
