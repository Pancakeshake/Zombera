// EconomyKeys must reuse Stealth's PerceptionKeys packing, never a second owner-key space.
using NUnit.Framework;
using Zombera.Economy;

namespace Zombera.Tests.Economy
{
    public sealed class EconomyKeysTests
    {
        [TestCase(0, 4294967296L)]
        [TestCase(1, 4294967297L)]
        [TestCase(123456, 4295090752L)]
        [TestCase(1048577, 4296015873L)]
        public void PersonOwnerKey_MatchesThePerceptionKeysPacking(int personId, long expected)
        {
            var packed = EconomyKeys.PersonOwnerKey(personId);
            Assert.That(packed, Is.EqualTo(expected));
            Assert.That(packed, Is.EqualTo((1L << 32) | (uint)personId));
            Assert.That(packed, Is.Not.EqualTo(0L));
        }

        [Test]
        public void UnitOwnerKey_UsesKindZero()
        {
            Assert.That(EconomyKeys.UnitOwnerKey(7), Is.EqualTo(7L));
            Assert.That(EconomyKeys.UnitOwnerKey(1048577), Is.EqualTo(1048577L));
        }

        [Test]
        public void WalletKey_ParsesPersonAndUnitPrefixes()
        {
            Assert.That(
                EconomyKeys.OwnerKeyFromWalletKey("p:123456"),
                Is.EqualTo(EconomyKeys.PersonOwnerKey(123456)));
            Assert.That(
                EconomyKeys.OwnerKeyFromWalletKey("s:7"),
                Is.EqualTo(EconomyKeys.UnitOwnerKey(7)));
            Assert.That(EconomyKeys.OwnerKeyFromWalletKey("c:abc"), Is.EqualTo(0L));
        }
    }
}
