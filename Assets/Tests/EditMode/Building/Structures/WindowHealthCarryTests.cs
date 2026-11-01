// The HP a BreakableWindow carries across a pane swap: carried, never refilled; broken windows get none.
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class WindowHealthCarryTests
    {
        [Test]
        public void CarriesTheCurrentHpInsteadOfRefillingToMax()
        {
            // Fails against the old behaviour, which called ResetHealthToMax() after the swap.
            var carry = WindowHealthCarry.Resolve(false, 20f, 60f);

            Assert.That(carry.HasHealth, Is.True);
            Assert.That(carry.CurrentHealth, Is.EqualTo(20f));
            Assert.That(carry.MaxHealth, Is.EqualTo(60f));
        }

        [Test]
        public void BrokenWindowCarriesNoHealth()
        {
            var carry = WindowHealthCarry.Resolve(true, 0f, 60f);

            Assert.That(carry.HasHealth, Is.False);
        }

        [TestCase(0f, 0f)]
        [TestCase(-5f, 0f)]
        [TestCase(60f, 60f)]
        [TestCase(75f, 60f)]
        public void CarriedHpIsClampedIntoZeroToMax(float currentHealth, float expected)
        {
            var carry = WindowHealthCarry.Resolve(false, currentHealth, 60f);

            Assert.That(carry.HasHealth, Is.True);
            Assert.That(carry.CurrentHealth, Is.EqualTo(expected));
        }

        [TestCase(0f)]
        [TestCase(-10f)]
        public void MaxHealthIsAtLeastOne(float maxHealth)
        {
            var carry = WindowHealthCarry.Resolve(false, 0f, maxHealth);

            Assert.That(carry.MaxHealth, Is.EqualTo(1f));
        }
    }
}
