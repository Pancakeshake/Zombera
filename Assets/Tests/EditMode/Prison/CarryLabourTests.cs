// Scope: carry eligibility and speed, plus the labour column whitelist and multiplier.
using NUnit.Framework;

namespace Zombera.Prison.Tests
{
    /// <summary>Carry and labour rules.</summary>
    public sealed class CarryLabourTests
    {
        [Test]
        public void CanCarry_TruthTable()
        {
            for (var bits = 0; bits < 16; bits++)
            {
                var alive = (bits & 1) != 0;
                var human = (bits & 2) != 0;
                var knockedOut = (bits & 4) != 0;
                var tied = (bits & 8) != 0;
                var expected = alive && human && (knockedOut || tied);
                Assert.That(
                    CarryRules.CanCarry(alive, human, knockedOut, tied),
                    Is.EqualTo(expected),
                    "bits " + bits);
            }
        }

        [Test]
        public void CarrySpeed_IsFullUnderTheLimit()
        {
            var t = new PrisonTuning();
            Assert.That(CarryRules.CarrySpeedFactor(0f, 100f, t), Is.EqualTo(0.6f).Within(1e-6f));
            Assert.That(CarryRules.CarrySpeedFactor(30f, 100f, t), Is.EqualTo(0.6f).Within(1e-6f));
        }

        [Test]
        public void CarrySpeed_ScalesWhenOverTheLimit()
        {
            var t = new PrisonTuning();
            var over = CarryRules.CarrySpeedFactor(70f, 100f, t);
            Assert.That(over, Is.EqualTo(0.6f * 100f / 140f).Within(1e-5f));
        }

        [Test]
        public void CarrySpeed_FloorsAtMinimum()
        {
            var t = new PrisonTuning();
            Assert.That(CarryRules.CarrySpeedFactor(100000f, 100f, t), Is.EqualTo(0.2f));
            Assert.That(CarryRules.CarrySpeedFactor(10f, 0f, t), Is.EqualTo(0.2f));
            Assert.That(CarryRules.CarrySpeedFactor(10f, -5f, t), Is.EqualTo(0.2f));
        }

        [Test]
        public void Columns_AllowOnlyHaulAndFarm()
        {
            Assert.That(LabourRules.IsColumnAllowed("haul"), Is.True);
            Assert.That(LabourRules.IsColumnAllowed("farm"), Is.True);
            Assert.That(LabourRules.IsColumnAllowed("Haul"), Is.False);
            Assert.That(LabourRules.IsColumnAllowed("FARM"), Is.False);
            Assert.That(LabourRules.IsColumnAllowed("mine"), Is.False);
            Assert.That(LabourRules.IsColumnAllowed(""), Is.False);
            Assert.That(LabourRules.IsColumnAllowed(null), Is.False);
        }

        [Test]
        public void WorkMultiplier_UsesLabourFactor()
        {
            var t = new PrisonTuning();
            Assert.That(LabourRules.WorkMultiplier(0.8f, t), Is.EqualTo(0.48f).Within(1e-6f));
        }
    }
}
