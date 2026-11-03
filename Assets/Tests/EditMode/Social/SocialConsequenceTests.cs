// Consequences (PLAN 5e/7/10): state deltas, standing, XP, effect dispatch, beg amount, cooldowns, stage credit.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class SocialConsequenceTests
    {
        private SocialOptionCatalog _options;
        private NpcProfile _marisol;

        [SetUp]
        public void LoadFixtures()
        {
            _options = SocialTestFixtures.LoadOptions();
            _marisol = SocialTestFixtures.ProfileNamed("Marisol");
        }

        [Test]
        public void RecruitAcceptAppliesDeltasStandingXpAndEffect()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_marisol);
            SocialCheckContext context = SocialTestFixtures.GoldenContext(_marisol);
            var result = new SocialCheckResult { Outcome = SocialOutcome.Success, Chance = 35, Margin01 = 0.5f };

            SocialConsequenceResult applied = SocialConsequenceApplier.Apply(
                _options.Get(SocialOptionId.Recruit), result, _marisol, state, context);

            Assert.AreEqual(30, state.Trust, "trust 20 + 10");
            Assert.AreEqual(2, applied.StandingDelta);
            Assert.AreEqual(1, applied.XpCount);
            Assert.AreEqual(6, applied.Xp[0].Amount);
            Assert.AreEqual(SocialSkillId.Leadership, applied.Xp[0].Skill);
            Assert.AreEqual(SocialEffect.Recruit, applied.Effect);
            Assert.AreEqual(1, state.TimesTalked);
            Assert.IsTrue(state.KnownName);
            Assert.AreEqual(context.Day, state.LastRecruitAskDay);
        }

        [Test]
        public void RecruitCritFailEndsTalkAndSetsTheThreeDayRefusal()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_marisol);
            SocialCheckContext context = SocialTestFixtures.GoldenContext(_marisol);
            context.Day = 3;
            var result = new SocialCheckResult { Outcome = SocialOutcome.CritFail, Chance = 35, Margin01 = 0.8f };

            SocialConsequenceResult applied = SocialConsequenceApplier.Apply(
                _options.Get(SocialOptionId.Recruit), result, _marisol, state, context);

            Assert.AreEqual(5, state.Trust, "trust 20 - 15");
            Assert.AreEqual(2, state.Annoyance);
            Assert.AreEqual(6, state.RefusedRecruitUntilDay);
            Assert.AreEqual(SocialEffect.EndTalk, applied.Effect);
            Assert.IsFalse(applied.Success);
        }

        [Test]
        public void BegAmountUsesTheRetunedFormulaAndDoublesOnACrit()
        {
            var success = new SocialCheckResult { Outcome = SocialOutcome.Success, Chance = 26, Margin01 = 0.4f };
            Assert.AreEqual(99, SocialConsequenceApplier.ComputeBegAmount(_marisol, success), "round(1700 x (0.03 + 0.07*0.4))");

            var crit = new SocialCheckResult { Outcome = SocialOutcome.CritSuccess, Chance = 26, Margin01 = 0.4f };
            Assert.AreEqual(198, SocialConsequenceApplier.ComputeBegAmount(_marisol, crit));

            var poor = new NpcProfile { Cash = 100 };
            var low = new SocialCheckResult { Outcome = SocialOutcome.Success, Chance = 26, Margin01 = 1f };
            Assert.AreEqual(20, SocialConsequenceApplier.ComputeBegAmount(poor, low), "round(100 x 0.10) = 10, raised to BegMinAmount 20");
            Assert.AreEqual(40, SocialConsequenceApplier.ComputeBegAmount(poor, crit));

            var poorer = new NpcProfile { Cash = 5 };
            Assert.AreEqual(5, SocialConsequenceApplier.ComputeBegAmount(poorer, low), "the floor never exceeds carried cash");
            Assert.AreEqual(5, SocialConsequenceApplier.ComputeBegAmount(poorer, crit));

            var broke = new NpcProfile { Cash = 0 };
            Assert.AreEqual(0, SocialConsequenceApplier.ComputeBegAmount(broke, success));
        }

        [Test]
        public void BegIsGiveCashAndAwardsNegotiationXp()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_marisol);
            SocialCheckContext context = SocialTestFixtures.GoldenContext(_marisol);
            var result = new SocialCheckResult { Outcome = SocialOutcome.Success, Chance = 26, Margin01 = 0.4f };

            SocialConsequenceResult applied = SocialConsequenceApplier.Apply(
                _options.Get(SocialOptionId.Beg), result, _marisol, state, context);

            Assert.AreEqual(SocialEffect.GiveCash, applied.Effect);
            Assert.AreEqual(99, applied.BegAmount);
            Assert.AreEqual(SocialSkillId.Negotiation, applied.Xp[0].Skill);
            Assert.AreEqual(6, applied.Xp[0].Amount);
        }

        [Test]
        public void TwoSeduceSuccessesAdvanceOneStage()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_marisol);
            SocialCheckContext context = SocialTestFixtures.GoldenContext(_marisol);
            var result = new SocialCheckResult { Outcome = SocialOutcome.Success, Chance = 23, Margin01 = 0.5f };
            SocialOptionDefinition seduce = _options.Get(SocialOptionId.Seduce);

            SocialConsequenceApplier.Apply(seduce, result, _marisol, state, context);
            Assert.AreEqual(1, state.SeduceSuccesses);
            Assert.AreEqual(RelationshipStage.Acquaintance, state.Stage);

            SocialConsequenceApplier.Apply(seduce, result, _marisol, state, context);
            Assert.AreEqual(0, state.SeduceSuccesses);
            Assert.AreEqual(RelationshipStage.Friendly, state.Stage);
        }

        [Test]
        public void RepeatAsksAddOneAnnoyance()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_marisol);
            SocialCheckContext context = SocialTestFixtures.GoldenContext(_marisol);
            context.RepeatCountToday = 1;
            var result = new SocialCheckResult { Outcome = SocialOutcome.Success, Chance = 37, Margin01 = 0.5f };

            SocialConsequenceApplier.Apply(_options.Get(SocialOptionId.Follow), result, _marisol, state, context);
            Assert.AreEqual(1, state.Annoyance);
        }

        [Test]
        public void RefusalBlocksTheNextThreeDaysOnly()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_marisol);
            SocialCheckContext context = SocialTestFixtures.GoldenContext(_marisol);
            context.Day = 3;
            var critFail = new SocialCheckResult { Outcome = SocialOutcome.CritFail, Chance = 35, Margin01 = 0.8f };
            SocialConsequenceApplier.Apply(_options.Get(SocialOptionId.Recruit), critFail, _marisol, state, context);

            SocialOptionDefinition recruit = _options.Get(SocialOptionId.Recruit);
            for (int day = 3; day < 6; day++)
            {
                context.Day = day;
                Assert.AreEqual(SocialLockReason.NotYet, SocialOptionAvailability.Check(context, _marisol, state, recruit), "day " + day);
            }

            context.Day = 6;
            Assert.AreEqual(SocialLockReason.None, SocialOptionAvailability.Check(context, _marisol, state, recruit), "day 6");
        }
    }
}
