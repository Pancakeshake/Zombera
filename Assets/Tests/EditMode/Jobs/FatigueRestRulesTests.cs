// The pure resting rule that lets a fatigue-stopped member recover outside a Sleep slot, without letting an
// ordered, moving, fighting, held or directly controlled member count as resting.
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;

namespace Zombera.Tests.Jobs
{
    public sealed class FatigueRestRulesTests
    {
        [Test]
        public void EveryCombinationMatchesTheRestingTruthTable()
        {
            for (var bits = 0; bits < 128; bits++)
            {
                var inSleepSlot = (bits & 1) != 0;
                var fatigueStopped = (bits & 2) != 0;
                var hasManualOrder = (bits & 4) != 0;
                var isMoving = (bits & 8) != 0;
                var isFighting = (bits & 16) != 0;
                var isHeldForCombat = (bits & 32) != 0;
                var isDirectlyControlled = (bits & 64) != 0;
                var blocked = hasManualOrder || isMoving || isFighting || isHeldForCombat || isDirectlyControlled;

                var expected = !blocked && (inSleepSlot || fatigueStopped);
                var actual = FatigueRestRules.IsResting(
                    inSleepSlot,
                    fatigueStopped,
                    hasManualOrder,
                    isMoving,
                    isFighting,
                    isHeldForCombat,
                    isDirectlyControlled);

                Assert.AreEqual(expected, actual, "row bits=" + bits);
            }
        }

        [Test]
        public void SleepSlotRestsWhenQuiet()
        {
            Assert.IsTrue(FatigueRestRules.IsResting(true, false, false, false, false, false, false));
        }

        [Test]
        public void FatigueStoppedWorkerRestsOutsideASleepSlot()
        {
            Assert.IsTrue(FatigueRestRules.IsResting(false, true, false, false, false, false, false));
        }

        [Test]
        public void QuietMemberWithNeitherReasonKeepsWorking()
        {
            Assert.IsFalse(FatigueRestRules.IsResting(false, false, false, false, false, false, false));
        }

        [Test]
        public void ManualOrderBlocksRestEvenAtAFatigueStop()
        {
            Assert.IsFalse(FatigueRestRules.IsResting(true, true, true, false, false, false, false));
        }

        [Test]
        public void MovingMemberDoesNotRest()
        {
            Assert.IsFalse(FatigueRestRules.IsResting(true, true, false, true, false, false, false));
        }

        [Test]
        public void FightingMemberDoesNotRest()
        {
            Assert.IsFalse(FatigueRestRules.IsResting(true, true, false, false, true, false, false));
        }

        [Test]
        public void CombatHoldDoesNotRest()
        {
            Assert.IsFalse(FatigueRestRules.IsResting(true, true, false, false, false, true, false));
        }

        [Test]
        public void DirectControlDoesNotRest()
        {
            Assert.IsFalse(FatigueRestRules.IsResting(true, true, false, false, false, false, true));
        }

        [Test]
        public void RestingMemberShowsTheAsleepStatusText()
        {
            var text = MemberStatusText.Resolve(
                directControl: false,
                onOrders: false,
                asleep: true,
                blocked: false,
                columnLabel: "Craft",
                progress01: 0.5f);

            Assert.AreEqual("Asleep", text);
        }
    }
}
