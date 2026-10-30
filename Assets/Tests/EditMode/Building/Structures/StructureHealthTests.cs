// StructureHealthModel tests (PLAN §4.5, §7.4, §7.5).
using System;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Tests.Building
{
    public sealed class StructureHealthTests
    {
        [Test]
        public void ForTierUsesTheCatalogueMaxHp()
        {
            var wall = BuildCatalog.Get("wall");
            var health = StructureHealthModel.ForTier(wall, 2);

            Assert.That(health.MaxHp, Is.EqualTo(wall.MaxHpAt(2)));
            Assert.That(health.MaxHp, Is.EqualTo(660f));
            Assert.That(health.Hp, Is.EqualTo(660f));
            Assert.That(health.Tier, Is.EqualTo(2));
        }

        [TestCase(1.00f, DamageState.Intact)]
        [TestCase(0.66f, DamageState.Intact)]
        [TestCase(0.659f, DamageState.Damaged)]
        [TestCase(0.33f, DamageState.Damaged)]
        [TestCase(0.329f, DamageState.Critical)]
        [TestCase(0.01f, DamageState.Critical)]
        [TestCase(0.00f, DamageState.Broken)]
        public void DamageStateMatchesDataThresholds(float hpFraction, DamageState expected)
        {
            var health = new StructureHealthModel(hpFraction * 100f, 100f, 1);
            Assert.That(health.State, Is.EqualTo(expected));
        }

        [Test]
        public void TakeDamageReturnsAppliedAmountAndKeepsHpAboveZero()
        {
            var health = new StructureHealthModel(100f, 100f, 1);
            Assert.That(health.TakeDamage(30f), Is.EqualTo(30f));
            Assert.That(health.Hp, Is.EqualTo(70f));
        }

        [Test]
        public void TakeDamageClampsOverkillAtZeroAndReportsBroken()
        {
            var health = new StructureHealthModel(25f, 100f, 1);

            Assert.That(health.TakeDamage(100f), Is.EqualTo(25f));
            Assert.That(health.Hp, Is.EqualTo(0f));
            Assert.That(health.IsBroken, Is.True);
            Assert.That(health.IsDead, Is.True);
            Assert.That(health.State, Is.EqualTo(DamageState.Broken));
            Assert.That(health.TakeDamage(10f), Is.EqualTo(0f));
        }

        [Test]
        public void HealClampsAtMaxHp()
        {
            var health = new StructureHealthModel(40f, 100f, 1);

            Assert.That(health.Heal(20f), Is.EqualTo(20f));
            Assert.That(health.Heal(100f), Is.EqualTo(40f));
            Assert.That(health.Hp, Is.EqualTo(100f));
            Assert.That(health.Heal(1f), Is.EqualTo(0f));
        }

        [Test]
        public void NegativeDamageOrHealThrows()
        {
            var health = new StructureHealthModel(100f, 100f, 1);
            Assert.Throws<ArgumentOutOfRangeException>(() => health.TakeDamage(-1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => health.Heal(-1f));
        }

        [Test]
        public void UpgradeKeepsHpFractionAcrossNewTierMax()
        {
            var wall = BuildCatalog.Get("wall");
            var health = new StructureHealthModel(150f, 300f, 1);

            health.UpgradeTo(wall, 2);

            Assert.That(health.Tier, Is.EqualTo(2));
            Assert.That(health.MaxHp, Is.EqualTo(660f));
            Assert.That(health.Hp, Is.EqualTo(330f).Within(1e-4f));
            Assert.That(health.HpFraction, Is.EqualTo(0.5f).Within(1e-5f));
        }

        [Test]
        public void UpgradeFromBrokenStaysBroken()
        {
            var wall = BuildCatalog.Get("wall");
            var health = new StructureHealthModel(0f, 300f, 1);

            health.UpgradeTo(wall, 2);

            Assert.That(health.Hp, Is.EqualTo(0f));
            Assert.That(health.IsBroken, Is.True);
        }

        [Test]
        public void RestoreFromBrokenUsesTheDamagedThreshold()
        {
            var health = new StructureHealthModel(0f, 300f, 1);
            health.RestoreFromBroken();

            Assert.That(health.Hp, Is.EqualTo(DamageStateThresholds.DamagedMinFraction * 300f).Within(1e-4f));
            Assert.That(health.State, Is.EqualTo(DamageState.Damaged));
            Assert.That(health.IsBroken, Is.False);
        }

        [Test]
        public void SetHpAndFractionClampIntoRange()
        {
            var health = new StructureHealthModel(100f, 100f, 1);
            health.SetHp(-10f);
            Assert.That(health.Hp, Is.EqualTo(0f));
            health.SetHp(1000f);
            Assert.That(health.Hp, Is.EqualTo(100f));
            health.SetHpFraction(0.25f);
            Assert.That(health.Hp, Is.EqualTo(25f).Within(1e-4f));
        }

        [Test]
        public void ConstructorRejectsNonPositiveMaxHp()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new StructureHealthModel(0f, 1));
        }
    }
}
