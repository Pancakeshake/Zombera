// Option gating (PLAN 4/7/10): every requirement maps to the UI lock reason, refusal blocks three days.
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class SocialOptionAvailabilityTests
    {
        private SocialOptionCatalog _options;
        private NpcProfile _dale;
        private NpcProfile _marisol;

        [SetUp]
        public void LoadFixtures()
        {
            _options = SocialTestFixtures.LoadOptions();
            _dale = SocialTestFixtures.ProfileNamed("Dale");
            _marisol = SocialTestFixtures.ProfileNamed("Marisol");
        }

        [Test]
        public void RecruitNeedsTrustForDale()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_dale);
            SocialCheckContext context = SocialCheckContext.Create(_dale, state, 0);
            Assert.AreEqual(
                SocialLockReason.NeedsTrust,
                SocialOptionAvailability.Check(context, _dale, state, _options.Get(SocialOptionId.Recruit)));
        }

        [Test]
        public void RecruitIsLockedWhenTheSquadIsFull()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_marisol);
            SocialCheckContext context = SocialCheckContext.Create(_marisol, state, 0);
            context.SquadHasRoom = false;
            Assert.AreEqual(
                SocialLockReason.SquadFull,
                SocialOptionAvailability.Check(context, _marisol, state, _options.Get(SocialOptionId.Recruit)));
            context.SquadHasRoom = true;
            Assert.AreEqual(
                SocialLockReason.None,
                SocialOptionAvailability.Check(context, _marisol, state, _options.Get(SocialOptionId.Recruit)));
        }

        [Test]
        public void SeduceIsLockedWhenTheNpcIsNotOpenToIt()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_dale);
            SocialCheckContext context = SocialCheckContext.Create(_dale, state, 0);
            Assert.AreEqual(
                SocialLockReason.NotOpenToThat,
                SocialOptionAvailability.Check(context, _dale, state, _options.Get(SocialOptionId.Seduce)));
        }

        [Test]
        public void BegIsLockedTheSameDayAndOpenTheNextDay()
        {
            NpcSocialState state = SocialTestFixtures.StateFor(_marisol);
            SocialCheckContext context = SocialCheckContext.Create(_marisol, state, 0);
            var result = new SocialCheckResult { Outcome = SocialOutcome.Success, Chance = 26, Margin01 = 0.4f };
            SocialConsequenceApplier.Apply(_options.Get(SocialOptionId.Beg), result, _marisol, state, context);

            Assert.AreEqual(SocialLockReason.AskedToday,
                SocialOptionAvailability.Check(context, _marisol, state, _options.Get(SocialOptionId.Beg)));
            context.Day = 1;
            Assert.AreEqual(SocialLockReason.None,
                SocialOptionAvailability.Check(context, _marisol, state, _options.Get(SocialOptionId.Beg)));
        }

        [Test]
        public void StageRequirementLocksWithNotYet()
        {
            var option = new SocialOptionDefinition
            {
                Id = SocialOptionId.Follow,
                Requirements = new SocialRequirements
                {
                    MinTrust = SocialTuning.NoTrustGate,
                    MinStage = RelationshipStage.Friendly
                }
            };
            NpcSocialState state = SocialTestFixtures.StateFor(_marisol);
            SocialCheckContext context = SocialCheckContext.Create(_marisol, state, 0);
            Assert.AreEqual(SocialLockReason.NotYet, SocialOptionAvailability.Check(context, _marisol, state, option));
            state.Stage = RelationshipStage.Friendly;
            Assert.AreEqual(SocialLockReason.None, SocialOptionAvailability.Check(context, _marisol, state, option));
        }

        [Test]
        public void AdultOnlyLocksAMinorProfile()
        {
            var option = new SocialOptionDefinition
            {
                Id = SocialOptionId.Seduce,
                Requirements = new SocialRequirements
                {
                    MinTrust = SocialTuning.NoTrustGate,
                    AdultOnly = true,
                    RomanceOpen = true
                }
            };
            var minor = new NpcProfile { Age = 17, RomanceOpen = true, Traits = new[] { "calm", "loyal", "kind" } };
            var state = new NpcSocialState();
            var context = new SocialCheckContext { SquadHasRoom = true };
            Assert.AreEqual(SocialLockReason.NotOpenToThat, SocialOptionAvailability.Check(context, minor, state, option));
        }
    }
}
