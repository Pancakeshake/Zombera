// The check maths (PLAN 7/10/11): golden chance table, zombies-near row, roll-space crit bands, margins, fail flavour.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class SocialCheckModelTests
    {
        private SocialOptionCatalog _options;
        private NpcProfile _dale;
        private NpcProfile _marisol;
        private NpcProfile _toby;

        [OneTimeSetUp]
        public void LoadFixtures()
        {
            _options = SocialTestFixtures.LoadOptions();
            _dale = SocialTestFixtures.ProfileNamed("Dale");
            _marisol = SocialTestFixtures.ProfileNamed("Marisol");
            _toby = SocialTestFixtures.ProfileNamed("Toby");
        }

        [Test]
        public void GoldenChanceTableMatchesThePlanWorkedExamples()
        {
            Assert.AreEqual(5, Chance(_dale, SocialOptionId.Follow), "Dale follow");
            Assert.AreEqual(5, Chance(_dale, SocialOptionId.Beg), "Dale beg");
            Assert.AreEqual(5, Chance(_dale, SocialOptionId.Recruit), "Dale recruit");

            Assert.AreEqual(37, Chance(_marisol, SocialOptionId.Follow), "Marisol follow");
            Assert.AreEqual(26, Chance(_marisol, SocialOptionId.Beg), "Marisol beg");
            Assert.AreEqual(35, Chance(_marisol, SocialOptionId.Recruit), "Marisol recruit");
            Assert.AreEqual(23, Chance(_marisol, SocialOptionId.Seduce), "Marisol seduce");

            Assert.AreEqual(44, Chance(_toby, SocialOptionId.Follow), "Toby follow");
            Assert.AreEqual(5, Chance(_toby, SocialOptionId.Beg), "Toby beg");
            Assert.AreEqual(31, Chance(_toby, SocialOptionId.Recruit), "Toby recruit");
            Assert.AreEqual(5, Chance(_toby, SocialOptionId.Seduce), "Toby seduce");
        }

        [Test]
        public void SeduceIsLockedForDaleBeforeAnyRoll()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_dale);
            SocialCheckContext context = SocialCheckContext.Create(_dale, state, 0);
            SocialLockReason reason = SocialOptionAvailability.Check(context, _dale, state, _options.Get(SocialOptionId.Seduce));
            Assert.AreEqual(SocialLockReason.NotOpenToThat, reason);
            Assert.AreEqual("Not open to that", SocialOptionAvailability.Describe(reason));
        }

        [Test]
        public void ZombiesNearThirtyAddsFearWeightAndCowardlyOnlyToFollow()
        {
            SocialCheckContext dale = SocialTestFixtures.GoldenContext(_dale);
            dale.ZombiesNear30 = 2;
            Assert.AreEqual(5, SocialCheckModel.ComputeChance(dale, _options.Get(SocialOptionId.Follow)), "Dale still clamped");

            SocialCheckContext marisol = SocialTestFixtures.GoldenContext(_marisol);
            marisol.ZombiesNear30 = 2;
            Assert.AreEqual(40, SocialCheckModel.ComputeChance(marisol, _options.Get(SocialOptionId.Follow)), "Marisol +3.30");

            SocialCheckContext toby = SocialTestFixtures.GoldenContext(_toby);
            toby.ZombiesNear30 = 2;
            Assert.AreEqual(66, SocialCheckModel.ComputeChance(toby, _options.Get(SocialOptionId.Follow)), "Toby +11.70 +10.00");
        }

        [Test]
        public void NormalisationMapsLevelOneToZeroAndLevelHundredToHundred()
        {
            Assert.AreEqual(0f, SocialCheckModel.Normalise(1), 0.0001f);
            Assert.AreEqual(100f, SocialCheckModel.Normalise(100), 0.0001f);
            Assert.AreEqual(29.2929f, SocialCheckModel.Normalise(30), 0.01f);
        }

        [Test]
        public void CritBandsAreMeasuredInRollSpace()
        {
            SocialOptionDefinition option = PlainOption(40);
            var context = new SocialCheckContext();

            SocialCheckResult critSuccess = SocialCheckModel.Resolve(context, option, new FixedSocialRandom(0f));
            Assert.AreEqual(SocialOutcome.CritSuccess, critSuccess.Outcome);
            Assert.AreEqual(40, critSuccess.Chance);
            Assert.AreEqual(1f, critSuccess.Margin01, 0.0001f);

            Assert.AreEqual(SocialOutcome.CritSuccess, SocialCheckModel.Resolve(context, option, new FixedSocialRandom(0.0599f)).Outcome);
            Assert.AreEqual(SocialOutcome.Success, SocialCheckModel.Resolve(context, option, new FixedSocialRandom(0.0601f)).Outcome);
            Assert.AreEqual(SocialOutcome.Fail, SocialCheckModel.Resolve(context, option, new FixedSocialRandom(0.4f)).Outcome);
            Assert.AreEqual(SocialOutcome.Fail, SocialCheckModel.Resolve(context, option, new FixedSocialRandom(0.9099f)).Outcome);
            Assert.AreEqual(SocialOutcome.CritFail, SocialCheckModel.Resolve(context, option, new FixedSocialRandom(0.9101f)).Outcome);
        }

        [Test]
        public void MarginScalesSuccessAndFail()
        {
            SocialOptionDefinition option = PlainOption(40);
            var context = new SocialCheckContext();

            SocialCheckResult success = SocialCheckModel.Resolve(context, option, new FixedSocialRandom(0.2f));
            Assert.AreEqual(SocialOutcome.Success, success.Outcome);
            Assert.AreEqual(0.5f, success.Margin01, 0.0001f);

            SocialCheckResult fail = SocialCheckModel.Resolve(context, option, new FixedSocialRandom(0.7f));
            Assert.AreEqual(SocialOutcome.Fail, fail.Outcome);
            Assert.AreEqual(0.5f, fail.Margin01, 0.0001f);
        }

        [Test]
        public void RepeatAsksAreFifteenPointsEach()
        {
            SocialOptionDefinition option = PlainOption(70);
            var context = new SocialCheckContext();
            Assert.AreEqual(70, SocialCheckModel.ComputeChance(context, option));

            context.RepeatCountToday = 1;
            Assert.AreEqual(55, SocialCheckModel.ComputeChance(context, option), "2nd same-day ask");

            context.RepeatCountToday = 2;
            Assert.AreEqual(40, SocialCheckModel.ComputeChance(context, option), "3rd same-day ask");
        }

        [Test]
        public void NpcResistanceIsZeroUntilPersonSkillsLands()
        {
            SocialOptionDefinition beg = _options.Get(SocialOptionId.Beg);
            SocialCheckContext context = SocialTestFixtures.GoldenContext(_marisol);
            int noResistance = SocialCheckModel.ComputeChance(context, beg);
            context.NpcResistLevel = 50;
            int resisted = SocialCheckModel.ComputeChance(context, beg);
            Assert.AreEqual(26, noResistance);
            Assert.Less(resisted, noResistance, "a level-50 NPC should resist begging");
        }

        [Test]
        public void FailFlavourIsScaredThenAngryThenRefuse()
        {
            var state = new NpcSocialState();
            var calm = new NpcProfile { Traits = new[] { "calm", "loyal", "kind" } };
            var hot = new NpcProfile { Traits = new[] { "hot-headed", "brave", "proud" } };
            var context = new SocialCheckContext();

            context.Fear = 60;
            Assert.AreEqual(FailFlavour.Scared, FailFlavourRules.Resolve(calm, state, context));

            context.Fear = 0;
            context.Aiming = true;
            Assert.AreEqual(FailFlavour.Scared, FailFlavourRules.Resolve(calm, state, context));

            context.Aiming = false;
            Assert.AreEqual(FailFlavour.Angry, FailFlavourRules.Resolve(hot, state, context));

            state.Annoyance = 5;
            Assert.AreEqual(FailFlavour.Angry, FailFlavourRules.Resolve(calm, state, context));

            state.Annoyance = 0;
            context.Trust = -40;
            Assert.AreEqual(FailFlavour.Angry, FailFlavourRules.Resolve(calm, state, context));

            context.Trust = 0;
            Assert.AreEqual(FailFlavour.Refuse, FailFlavourRules.Resolve(calm, state, context));
        }

        private int Chance(NpcProfile profile, SocialOptionId id)
        {
            return SocialTestFixtures.Chance(profile, _options.Get(id));
        }

        internal static SocialOptionDefinition PlainOption(int baseChance)
        {
            return new SocialOptionDefinition
            {
                Id = SocialOptionId.Follow,
                BaseChance = baseChance,
                CritBand = 0.15f
            };
        }
    }
}
