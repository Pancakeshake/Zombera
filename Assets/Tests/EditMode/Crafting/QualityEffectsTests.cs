// PLAN.md §5/§9 consumer multipliers: every table value, tier clamp, and tier names.
using NUnit.Framework;
using Zombera.Crafting;

namespace Zombera.Tests.EditMode.Crafting
{
    [TestFixture]
    public sealed class QualityEffectsTests
    {
        [TestCase(0, 0.8f)]
        [TestCase(1, 1.0f)]
        [TestCase(2, 1.1f)]
        [TestCase(3, 1.2f)]
        [TestCase(4, 1.35f)]
        public void DamageValues(int tier, float expected)
        {
            Assert.That(QualityEffects.Damage(tier), Is.EqualTo(expected).Within(1e-5f));
        }

        [TestCase(0, 0.8f)]
        [TestCase(1, 1.0f)]
        [TestCase(2, 1.1f)]
        [TestCase(3, 1.2f)]
        [TestCase(4, 1.35f)]
        public void MaxConditionValues(int tier, float expected)
        {
            Assert.That(QualityEffects.MaxCondition(tier), Is.EqualTo(expected).Within(1e-5f));
        }

        [TestCase(0, 0.8f)]
        [TestCase(1, 1.0f)]
        [TestCase(2, 1.15f)]
        [TestCase(3, 1.3f)]
        [TestCase(4, 1.5f)]
        public void HealValues(int tier, float expected)
        {
            Assert.That(QualityEffects.Heal(tier), Is.EqualTo(expected).Within(1e-5f));
        }

        [TestCase(0, 0.8f)]
        [TestCase(1, 1.0f)]
        [TestCase(2, 1.1f)]
        [TestCase(3, 1.2f)]
        [TestCase(4, 1.3f)]
        public void MealValues(int tier, float expected)
        {
            Assert.That(QualityEffects.Meal(tier), Is.EqualTo(expected).Within(1e-5f));
        }

        [TestCase(0, 0.6f)]
        [TestCase(1, 1.0f)]
        [TestCase(2, 1.3f)]
        [TestCase(3, 1.7f)]
        [TestCase(4, 2.5f)]
        public void PriceValues(int tier, float expected)
        {
            Assert.That(QualityEffects.Price(tier), Is.EqualTo(expected).Within(1e-5f));
        }

        [TestCase(0, 0.9f)]
        [TestCase(1, 1.0f)]
        [TestCase(2, 1.05f)]
        [TestCase(3, 1.1f)]
        [TestCase(4, 1.15f)]
        public void ToolSpeedValues(int tier, float expected)
        {
            Assert.That(QualityEffects.ToolSpeed(tier), Is.EqualTo(expected).Within(1e-5f));
        }

        [TestCase(0, "Poor")]
        [TestCase(1, "Common")]
        [TestCase(2, "Good")]
        [TestCase(3, "Excellent")]
        [TestCase(4, "Masterwork")]
        public void TierNames(int tier, string expected)
        {
            Assert.That(QualityEffects.TierName(tier), Is.EqualTo(expected));
        }

        [Test]
        public void NegativeTierClampsToPoor()
        {
            Assert.That(QualityEffects.Price(-4), Is.EqualTo(0.6f).Within(1e-5f));
            Assert.That(QualityEffects.TierName(-4), Is.EqualTo("Poor"));
        }

        [Test]
        public void HighTierClampsToMasterwork()
        {
            Assert.That(QualityEffects.Heal(9), Is.EqualTo(1.5f).Within(1e-5f));
            Assert.That(QualityEffects.TierName(9), Is.EqualTo("Masterwork"));
        }
    }
}
