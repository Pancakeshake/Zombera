using NUnit.Framework;
using Zombera.Inventory;

namespace Zombera.Tests.Inventory
{
    /// <summary>
    /// Pure D4 contract: a household whose residents are all turned/dead lapses to unowned, while
    /// collapsed/fled/infected residents still count as living (the World Lab's rule).
    /// The fake population read keeps this offline-only (no UnityEngine / AI / World types).
    /// </summary>
    public sealed class D4ResidencyRuleTests
    {
        private enum FakeState
        {
            Alive,
            Sheltering,
            Infected,
            Collapsed,
            Turned,
            Dead,
            Fled
        }

        [Test]
        public void FakeRead_AllTurnedOrDead_LapsesHouseholdToUnowned()
        {
            var residents = new[] { FakeState.Turned, FakeState.Dead, FakeState.Turned };
            var living = CountLiving(residents);
            var allDeadOrTurned = residents.Length > 0 && living == 0;

            Assert.AreEqual(0, living);
            Assert.AreEqual(
                ItemOwner.None,
                TheftRules.LapseIfUninhabited(ItemOwner.Household("house:h"), allDeadOrTurned));
            Assert.IsFalse(TheftRules.Decide(ItemOwner.Household("house:h"), allDeadOrTurned).IsTheft);
        }

        [Test]
        public void FakeRead_CollapsedOrFledResident_KeepsHouseholdOwned()
        {
            var residents = new[] { FakeState.Collapsed, FakeState.Fled };
            var living = CountLiving(residents);
            var allDeadOrTurned = residents.Length > 0 && living == 0;

            Assert.AreEqual(2, living);
            var owner = TheftRules.LapseIfUninhabited(ItemOwner.Household("house:h"), allDeadOrTurned);
            Assert.AreEqual(OwnerKind.Household, owner.Kind);
            Assert.IsTrue(TheftRules.Decide(owner, allDeadOrTurned).IsTheft);
        }

        [Test]
        public void FakeRead_EmptyHouse_IsNotTreatedAsAnOccupiedLapse()
        {
            var residents = new FakeState[0];
            var living = CountLiving(residents);

            Assert.AreEqual(0, residents.Length);
            Assert.IsFalse(residents.Length > 0 && living == 0);
        }

        private static int CountLiving(FakeState[] residents)
        {
            var living = 0;
            for (var i = 0; i < residents.Length; i++)
            {
                if (residents[i] != FakeState.Turned && residents[i] != FakeState.Dead)
                {
                    living++;
                }
            }

            return living;
        }
    }
}
