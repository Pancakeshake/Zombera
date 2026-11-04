// Pure rules: needs damage amount and which props receive a tap.
using NUnit.Framework;
using Zombera.Needs;
using Zombera.Props;

namespace Zombera.Tests.EditMode.Farming
{
    [TestFixture]
    public sealed class NeedsAndTapRuleTests
    {
        [Test]
        public void DrainAmountIsFractionOfMaxHealth()
        {
            Assert.That(NeedsDrainRules.AmountFor(100f, 0.03f), Is.EqualTo(3f).Within(0.0001f));
            Assert.That(NeedsDrainRules.AmountFor(75f, 0.5f), Is.EqualTo(37.5f).Within(0.0001f));
        }

        [Test]
        public void DrainAmountClampsInvalidInputsToZero()
        {
            Assert.That(NeedsDrainRules.AmountFor(100f, 0f), Is.Zero);
            Assert.That(NeedsDrainRules.AmountFor(100f, -0.2f), Is.Zero);
            Assert.That(NeedsDrainRules.AmountFor(0f, 0.5f), Is.Zero);
            Assert.That(NeedsDrainRules.AmountFor(float.NaN, 0.5f), Is.Zero);
            Assert.That(NeedsDrainRules.AmountFor(100f, float.NaN), Is.Zero);
        }

        [Test]
        public void DrainAmountNeverExceedsMaxHealth()
        {
            Assert.That(NeedsDrainRules.AmountFor(100f, 3f), Is.EqualTo(100f).Within(0.0001f));
        }

        [Test]
        public void SinkNamesAndWashingRoleGetATap()
        {
            Assert.That(SinkTapTable.ShouldTap("Sink01", HousePropRole.Counter), Is.True);
            Assert.That(SinkTapTable.ShouldTap("CabinetBase_A_Sink_084x060x092_Blue", HousePropRole.Counter), Is.True);
            Assert.That(SinkTapTable.ShouldTap("Sink01(Clone)", HousePropRole.Counter), Is.True);
            Assert.That(SinkTapTable.ShouldTap("BathroomVanity_078x048x080_Brown", HousePropRole.Washing), Is.True);
            Assert.That(SinkTapTable.ShouldTap("WashBasin_074x050x030_White", HousePropRole.Washing), Is.True);
        }

        [Test]
        public void NonSinkPropsGetNoTap()
        {
            Assert.That(SinkTapTable.ShouldTap("BathTub_150x078x052_White", HousePropRole.Bathing), Is.False);
            Assert.That(SinkTapTable.ShouldTap("ShowerSystem_032x048x154_White", HousePropRole.Bathing), Is.False);
            Assert.That(SinkTapTable.ShouldTap("Toilet_034x052x097_White", HousePropRole.Sanitary), Is.False);
            Assert.That(SinkTapTable.ShouldTap("KitchenExhaust_054x054x049_White", HousePropRole.Appliance), Is.False);
            Assert.That(SinkTapTable.ShouldTap("CabinetBase_A01_042x060x092_Blue", HousePropRole.Counter), Is.False);
        }
    }
}
