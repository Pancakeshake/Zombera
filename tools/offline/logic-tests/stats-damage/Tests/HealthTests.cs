using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;

namespace Zombera.Logic.StatsDamage
{
    /// <summary>
    ///     Max-health derivation (UnitStats.Health: base * (1 + t*99*percent*0.01) per scaling
    ///     attribute) and the UnitHealth intake/heal/clamp rules.
    /// </summary>
    public sealed class HealthTests
    {
        [Test]
        public void MaxHealth_StartsAtTheSerializedBase()
        {
            var stats = UnitFactory.NewStatsWithHealth(out var health);

            Assert.That(health.MaxHealth, Is.EqualTo(100f).Within(0.0001f));
            Assert.That(health.CurrentHealth, Is.EqualTo(100f).Within(0.0001f));
            Assert.That(stats.Constitution, Is.EqualTo(1));
        }

        [Test]
        public void MaxHealth_ConstitutionAddsHalfAPercentPerLevel()
        {
            var stats = UnitFactory.NewStatsWithHealth(out var health);

            stats.SetAttribute(UnitAttributeType.Constitution, 100);

            // 99 levels * 0.5% = 49.5% -> 149.5
            Assert.That(health.MaxHealth, Is.EqualTo(149.5f).Within(0.001f));
            Assert.That(health.CurrentHealth, Is.EqualTo(100f).Within(0.0001f),
                "a max-health change does not refill current health");
        }

        [Test]
        public void MaxHealth_MultipliesStrengthAndConstitution()
        {
            var stats = UnitFactory.NewStatsWithHealth(out var health);

            stats.SetAttribute(UnitAttributeType.Strength, 100);
            stats.SetAttribute(UnitAttributeType.Constitution, 100);

            // 1.198 * 1.495 = 1.79101
            Assert.That(health.MaxHealth, Is.EqualTo(179.101f).Within(0.001f));
            Assert.That(health.CurrentHealth, Is.EqualTo(100f).Within(0.0001f));
        }

        [Test]
        public void MaxHealth_StrengthAtFiftyIsTenPercent()
        {
            var stats = UnitFactory.NewStatsWithHealth(out var health);

            stats.SetAttribute(UnitAttributeType.Strength, 50);

            // 49 levels * 0.2% = 9.8%
            Assert.That(health.MaxHealth, Is.EqualTo(109.8f).Within(0.001f));
        }

        [Test]
        public void SetStrengthBaseHealth_ReplacesThePoolAndRefillsOnRequest()
        {
            var stats = UnitFactory.NewStatsWithHealth(out var health);
            stats.SetAttribute(UnitAttributeType.Strength, 100);
            stats.SetAttribute(UnitAttributeType.Constitution, 100);

            stats.SetStrengthBaseHealth(200f, true);

            Assert.That(health.MaxHealth, Is.EqualTo(358.202f).Within(0.001f), "200 * 1.79101");
            Assert.That(health.CurrentHealth, Is.EqualTo(358.202f).Within(0.001f),
                "refillCurrentHealth: true fills the new pool");
        }

        [Test]
        public void SetStrengthBaseHealth_ClampsTheBaseToOne()
        {
            var stats = UnitFactory.NewStatsWithHealth(out var health);

            stats.SetStrengthBaseHealth(-40f, false);

            Assert.That(health.MaxHealth, Is.EqualTo(1f).Within(0.001f));
            Assert.That(health.CurrentHealth, Is.EqualTo(1f).Within(0.001f),
                "current health cannot exceed the shrunken maximum");
        }

        [Test]
        public void TakeDamage_ReducesHealthAndRaisesBothDamageEvents()
        {
            var health = UnitFactory.NewHealth();
            var damaged = -1f;
            var withSource = -1f;
            health.Damaged += amount => damaged = amount;
            health.DamagedWithSource += (amount, source) => withSource = amount;

            health.TakeDamage(30f);

            Assert.That(health.CurrentHealth, Is.EqualTo(70f).Within(0.0001f));
            Assert.That(damaged, Is.EqualTo(30f).Within(0.0001f));
            Assert.That(withSource, Is.EqualTo(30f).Within(0.0001f));
        }

        [Test]
        public void TakeDamage_ReportsThePostToughnessAmountOnTheDamagedEvent()
        {
            var stats = UnitFactory.NewStatsWithHealth(out var health);
            stats.SetAttribute(UnitAttributeType.Constitution, 100);
            var damaged = -1f;
            health.Damaged += amount => damaged = amount;
            var withSource = -1f;
            health.DamagedWithSource += (amount, source) => withSource = amount;

            health.TakeDamage(40f);

            Assert.That(health.CurrentHealth, Is.EqualTo(80f).Within(0.001f), "50% toughness");
            Assert.That(damaged, Is.EqualTo(20f).Within(0.001f));
            Assert.That(withSource, Is.EqualTo(20f).Within(0.001f));
        }

        [Test]
        public void TakeDamage_IgnoresZeroNegativeDeadAndInvulnerableIntake()
        {
            var health = UnitFactory.NewHealth();

            health.TakeDamage(0f);
            health.TakeDamage(-25f);
            Assert.That(health.CurrentHealth, Is.EqualTo(100f).Within(0.0001f));

            health.IsInvulnerable = true;
            health.TakeDamage(10f);
            Assert.That(health.CurrentHealth, Is.EqualTo(100f).Within(0.0001f),
                "invulnerability returns before any reduction");

            health.IsInvulnerable = false;
            health.Die();
            health.TakeDamage(10f);
            Assert.That(health.CurrentHealth, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(health.IsDead, Is.True);
        }

        [Test]
        public void Heal_ClampsToMaxAndIgnoresNonPositiveAmounts()
        {
            var health = UnitFactory.NewHealth();
            health.SetHealth(70f);

            health.Heal(20f);
            Assert.That(health.CurrentHealth, Is.EqualTo(90f).Within(0.0001f));

            health.Heal(1000f);
            Assert.That(health.CurrentHealth, Is.EqualTo(100f).Within(0.0001f));

            health.Heal(0f);
            health.Heal(-10f);
            Assert.That(health.CurrentHealth, Is.EqualTo(100f).Within(0.0001f));
        }

        [Test]
        public void SetHealth_ClampsAndMarksDeathAtZero()
        {
            var health = UnitFactory.NewHealth();

            health.SetHealth(150f);
            Assert.That(health.CurrentHealth, Is.EqualTo(100f).Within(0.0001f));
            Assert.That(health.IsDead, Is.False);

            health.SetHealth(-1f);
            Assert.That(health.CurrentHealth, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(health.IsDead, Is.True);
        }

        [Test]
        public void SetMaxHealth_ClampsToOneAndAppliesTheRefillRule()
        {
            var health = UnitFactory.NewHealth();

            health.SetMaxHealth(50f, false);
            Assert.That(health.MaxHealth, Is.EqualTo(50f).Within(0.0001f));
            Assert.That(health.CurrentHealth, Is.EqualTo(50f).Within(0.0001f),
                "current is pulled down when it exceeds the new max");

            health.SetMaxHealth(0f, false);
            Assert.That(health.MaxHealth, Is.EqualTo(1f).Within(0.0001f));
            Assert.That(health.CurrentHealth, Is.EqualTo(1f).Within(0.0001f));

            health.SetMaxHealth(80f, true);
            Assert.That(health.CurrentHealth, Is.EqualTo(80f).Within(0.0001f));
        }

        [Test]
        public void GetDamageMultiplier_AppliesAndClampsRuntimeResistance()
        {
            var health = UnitFactory.NewHealth();

            foreach (DamageType type in System.Enum.GetValues(typeof(DamageType)))
                Assert.That(health.GetDamageMultiplier(type), Is.EqualTo(1f).Within(0.0001f));

            health.AddDamageResistance(DamageType.Melee, 0.25f);
            Assert.That(health.GetDamageMultiplier(DamageType.Melee), Is.EqualTo(0.75f).Within(0.0001f));

            health.AddDamageResistance(DamageType.Melee, 1f);
            Assert.That(health.GetDamageMultiplier(DamageType.Melee), Is.EqualTo(0f).Within(0.0001f),
                "resistance is clamped to a full 100%");

            health.RemoveDamageResistance(DamageType.Melee, 1f);
            Assert.That(health.GetDamageMultiplier(DamageType.Melee), Is.EqualTo(0.75f).Within(0.0001f));

            health.AddDamageResistance(DamageType.Melee, -2f);
            Assert.That(health.GetDamageMultiplier(DamageType.Melee), Is.EqualTo(1f).Within(0.0001f),
                "negative total resistance clamps to no reduction");
        }

        [Test]
        public void DamageResistance_IgnoresNegligibleAmounts()
        {
            var health = UnitFactory.NewHealth();
            health.AddDamageResistance(DamageType.Fire, 0.5f);

            health.AddDamageResistance(DamageType.Fire, 0.00001f);
            health.RemoveDamageResistance(DamageType.Fire, 0.00001f);

            Assert.That(health.GetDamageMultiplier(DamageType.Fire), Is.EqualTo(0.5f).Within(0.0001f));
        }

        [Test]
        public void Die_IsIdempotentAndPublishesOneDeath()
        {
            CoreEventBus.Clear();
            var health = UnitFactory.NewHealth();
            var died = 0;
            health.Died += () => died++;

            health.Die();
            health.Die();

            Assert.That(died, Is.EqualTo(1));
            Assert.That(health.IsDead, Is.True);
            Assert.That(health.CurrentHealth, Is.EqualTo(0f).Within(0.0001f));
            Assert.That(CoreEventBus.Published.FindAll(e => e is UnitDeathEvent).Count, Is.EqualTo(1));
        }

        [Test]
        public void UnitDamagedEventAmount_IsThePostToughnessAmount()
        {
            CoreEventBus.Clear();
            var stats = UnitFactory.NewStatsWithHealth(out var health);
            stats.SetAttribute(UnitAttributeType.Constitution, 100); // 50% Toughness reduction

            health.TakeDamage(40f);

            UnitDamagedEvent published = null;
            for (var i = 0; i < CoreEventBus.Published.Count; i++)
            {
                if (CoreEventBus.Published[i] is UnitDamagedEvent damaged) published = damaged;
            }

            Assert.That(published, Is.Not.Null);
            Assert.That(published.CurrentHealth, Is.EqualTo(80f).Within(0.001f),
                "the event's health is already reduced by the 20 that landed");
            Assert.That(published.Amount, Is.EqualTo(20f).Within(0.001f),
                "the event's Amount must match the damage actually applied");
        }
    }
}
