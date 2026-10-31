// Pure theft decision for loot: living person = theft; dead/turned or no person id = not theft.
using NUnit.Framework;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.Tests.Economy
{
    public sealed class LootTheftTests
    {
        [Test]
        public void LivingPerson_IsTheft_WithPersonOwnerKey()
        {
            var decision = LootTheftRules.Decide(7, "s:whatever", false);

            Assert.IsTrue(decision.IsTheft);
            Assert.AreEqual(EconomyKeys.PersonOwnerKey(7), decision.OwnerKey);
            Assert.AreEqual(OwnerKind.Person, decision.Kind);
        }

        [Test]
        public void DeadPerson_IsNotTheft()
        {
            var decision = LootTheftRules.Decide(7, "p:7", true);

            Assert.IsFalse(decision.IsTheft);
            Assert.AreEqual(0L, decision.OwnerKey);
        }

        [Test]
        public void TurnedPerson_IsNotTheft()
        {
            var decision = LootTheftRules.Decide(7, "p:7", true);

            Assert.IsFalse(decision.IsTheft);
            Assert.AreEqual(0L, decision.OwnerKey);
        }

        [Test]
        public void LivingWithoutPersonId_IsNotTheft()
        {
            var decision = LootTheftRules.Decide(-1, "s:4f0c", false);

            Assert.IsFalse(decision.IsTheft);
            Assert.AreEqual(0L, decision.OwnerKey);
        }

        [Test]
        public void PersonWalletKey_IsTheft_WhenComponentMissingAndLiving()
        {
            var decision = LootTheftRules.Decide(-1, "p:19", false);

            Assert.IsTrue(decision.IsTheft);
            Assert.AreEqual(EconomyKeys.PersonOwnerKey(19), decision.OwnerKey);
        }
    }
}
