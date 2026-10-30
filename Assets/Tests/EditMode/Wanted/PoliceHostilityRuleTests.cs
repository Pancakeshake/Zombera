// Pure tests for the police-vs-wanted hostility rule. The zombie and idle-squad cases are the control: both
// must stay false, so the permission diff cannot broaden hostility beyond a responding officer's wanted target.
using NUnit.Framework;
using Zombera.Wanted;

namespace Zombera.Tests.Wanted
{
    public sealed class PoliceHostilityRuleTests
    {
        [Test]
        public void PoliceAgainstFourStarTarget_MayEngage()
        {
            Assert.IsTrue(PoliceHostilityRule.MayEngage(true, true, 4, 4));
            Assert.IsTrue(PoliceHostilityRule.MayEngage(true, true, 5, 4));
        }

        [Test]
        public void PoliceAgainstThreeStarTarget_MayNotEngage()
        {
            Assert.IsFalse(PoliceHostilityRule.MayEngage(true, true, 3, 4));
        }

        [Test]
        public void NonPoliceAgainstWantedTarget_MayNotEngage()
        {
            Assert.IsFalse(PoliceHostilityRule.MayEngage(false, true, 5, 4));
        }

        [Test]
        public void PoliceAgainstUnwantedTarget_MayNotEngage()
        {
            Assert.IsFalse(PoliceHostilityRule.MayEngage(true, false, 0, 4));
        }

        [Test]
        public void IdleSquadTarget_StaysFalse()
        {
            Assert.IsFalse(PoliceHostilityRule.MayEngage(true, true, 0, 4));
        }

        [Test]
        public void ZombieRelationIsNotThisRule()
        {
            // Zombies are already hostile through the ordinary faction relation; this rule must stay false for
            // them so the permission diff does not depend on a wanted record for zombie combat.
            Assert.IsFalse(PoliceHostilityRule.MayEngage(true, false, 5, 4));
        }

        [Test]
        public void TuningConvenience_UsesTheShootOnSightRow()
        {
            WantedTuning tuning = WantedTuning.CreateDefault();

            Assert.IsTrue(PoliceHostilityRule.MayEngageWanted(true, 4, tuning));
            Assert.IsFalse(PoliceHostilityRule.MayEngageWanted(true, 3, tuning));
            Assert.IsFalse(PoliceHostilityRule.MayEngageWanted(false, 5, tuning));
            Assert.IsFalse(PoliceHostilityRule.MayEngageWanted(true, 5, null));
        }

        [Test]
        public void LiveThresholdConvenience_UsesTheValueItIsGiven()
        {
            Assert.IsTrue(PoliceHostilityRule.MayEngageWanted(true, 5, 5));
            Assert.IsFalse(PoliceHostilityRule.MayEngageWanted(true, 4, 5));
            Assert.IsFalse(PoliceHostilityRule.MayEngageWanted(false, 5, 5));
            Assert.IsFalse(PoliceHostilityRule.MayEngageWanted(true, 0, 5));
        }
    }
}
