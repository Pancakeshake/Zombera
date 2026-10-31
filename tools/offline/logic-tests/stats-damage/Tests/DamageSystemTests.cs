using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;

namespace Zombera.Logic.StatsDamage
{
    /// <summary>
    ///     DamageSystem: central mitigation hook + the opt-in damage trace. Resistance is a 0..1
    ///     reduction fraction (UnitHealth.GetDamageMultiplier), applied before Toughness, and the
    ///     trace is documented as an oldest-first ring of 512 applied events.
    /// </summary>
    public sealed class DamageSystemTests
    {
        private GameObject _source;

        [SetUp]
        public void SetUp()
        {
            DamageSystem.TraceEnabled = false;
            DamageSystem.ClearTrace();
            Time.time = 0f;
            CoreEventBus.Clear();
            _source = UnitFactory.NewSource();
        }

        [TearDown]
        public void TearDown()
        {
            DamageSystem.TraceEnabled = false;
            DamageSystem.ClearTrace();
            Time.time = 0f;
            CoreEventBus.Clear();
        }

        [Test]
        public void NullTarget_IsIgnored()
        {
            Assert.DoesNotThrow(() =>
                DamageSystem.ApplyDamage((IDamageable)null, 10f, DamageType.Melee, _source));
        }

        [Test]
        public void ZeroOrNegativeAmount_DealsNothing()
        {
            var target = new RecordingDamageable();

            DamageSystem.ApplyDamage(target, 0f, DamageType.Melee, _source);
            DamageSystem.ApplyDamage(target, -5f, DamageType.Melee, _source);

            Assert.That(target.Hits, Is.EqualTo(0));
            Assert.That(CoreEventBus.Published.Count, Is.EqualTo(0),
                "a skipped hit publishes no UnitDamagedEvent");
        }

        [Test]
        public void DeadTarget_IsIgnored()
        {
            var target = new RecordingDamageable { IsDead = true };

            DamageSystem.ApplyDamage(target, 10f, DamageType.Melee, _source);

            Assert.That(target.Hits, Is.EqualTo(0));
        }

        [Test]
        public void NonUnitHealthTarget_ReceivesTheRawAmount()
        {
            var target = new RecordingDamageable();

            DamageSystem.ApplyDamage(target, 10f, DamageType.Fire, _source);

            Assert.That(target.Hits, Is.EqualTo(1));
            Assert.That(target.LastAmount, Is.EqualTo(10f).Within(0.0001f));
            Assert.That(target.LastSource, Is.SameAs(_source));
        }

        [Test]
        public void Resistance_MitigatesByDamageType()
        {
            var health = UnitFactory.NewHealth();
            health.AddDamageResistance(DamageType.Melee, 0.5f);

            DamageSystem.ApplyDamage(health, 100f, DamageType.Melee, _source);

            Assert.That(health.CurrentHealth, Is.EqualTo(50f).Within(0.0001f));
        }

        [Test]
        public void GenericDamage_IsNotAffectedByTypedResistance()
        {
            var health = UnitFactory.NewHealth();
            health.AddDamageResistance(DamageType.Melee, 0.5f);

            DamageSystem.ApplyDamage(health, 100f, _source);

            Assert.That(health.CurrentHealth, Is.EqualTo(0f).Within(0.0001f), "100 generic damage kills");
            Assert.That(health.IsDead, Is.True);
        }

        [Test]
        public void FullResistance_DealsNothingAndPublishesNothing()
        {
            var health = UnitFactory.NewHealth();
            health.AddDamageResistance(DamageType.Fire, 1f);

            DamageSystem.ApplyDamage(health, 100f, DamageType.Fire, _source);

            Assert.That(health.CurrentHealth, Is.EqualTo(100f).Within(0.0001f));
            Assert.That(CoreEventBus.Published.Count, Is.EqualTo(0));
        }

        [Test]
        public void ResistanceAndToughness_Multiply()
        {
            var stats = UnitFactory.NewStatsWithHealth(out var health);
            stats.SetAttribute(UnitAttributeType.Constitution, 100);
            health.AddDamageResistance(DamageType.Melee, 0.5f);

            DamageSystem.ApplyDamage(health, 100f, DamageType.Melee, _source);

            Assert.That(health.CurrentHealth, Is.EqualTo(75f).Within(0.001f),
                "100 * 50% resistance * 50% toughness");
        }

        [Test]
        public void SourceStats_EarnShootingXpForRangedHitsOnly()
        {
            var attackerStats = UnitFactory.NewStats();
            var attacker = new GameObject("attacker");
            attacker.AddComponent<Unit>().Stats = attackerStats;

            var health = UnitFactory.NewHealth();
            health.gameObject.AddComponent<Unit>();

            DamageSystem.ApplyDamage(health, 10f, attackerStats, DamageType.Ranged, attacker);
            Assert.That(attackerStats.GetStatExperience(UnitStatKey.Shooting),
                Is.EqualTo(3f).Within(0.0001f), "the confirmed-hit ring pays 3 XP for the first hit");

            DamageSystem.ApplyDamage(health, 10f, attackerStats, DamageType.Ranged, attacker);
            Assert.That(attackerStats.GetStatExperience(UnitStatKey.Shooting),
                Is.EqualTo(4.8f).Within(0.0001f), "the second hit on one target pays 60%");

            DamageSystem.ApplyDamage(health, 10f, attackerStats, DamageType.Melee, attacker);
            Assert.That(attackerStats.GetStatExperience(UnitStatKey.Shooting),
                Is.EqualTo(4.8f).Within(0.0001f), "melee hits do not pay Shooting XP here");
        }

        [Test]
        public void GameObjectSource_ResolvesStatsFromItsUnit()
        {
            var attackerStats = UnitFactory.NewStats();
            var attacker = new GameObject("attacker");
            attacker.AddComponent<Unit>().Stats = attackerStats;

            var health = UnitFactory.NewHealth();
            health.gameObject.AddComponent<Unit>();

            DamageSystem.ApplyDamage(health, 10f, DamageType.Ranged, attacker);

            Assert.That(attackerStats.GetStatExperience(UnitStatKey.Shooting),
                Is.EqualTo(3f).Within(0.0001f));
        }

        [Test]
        public void Trace_RecordsAppliedDamageOldestFirstWithTheCaller()
        {
            var health = UnitFactory.NewHealth();
            health.SetMaxHealth(1000f, true);
            DamageSystem.TraceEnabled = true;

            Time.time = 12.5f;
            DamageSystem.ApplyDamage(health, 10f, DamageType.Generic, _source);
            Time.time = 13.5f;
            DamageSystem.ApplyDamage(health, 20f, DamageType.Melee, _source);

            var trace = DamageSystem.GetTrace();
            Assert.That(trace.Count, Is.EqualTo(2));
            Assert.That(trace[0].Time, Is.EqualTo(12.5f).Within(0.0001f));
            Assert.That(trace[0].Amount, Is.EqualTo(10f).Within(0.0001f));
            Assert.That(trace[0].Type, Is.EqualTo(DamageType.Generic));
            Assert.That(trace[0].Target, Is.EqualTo("target"));
            Assert.That(trace[0].Source, Is.EqualTo("source"));
            Assert.That(trace[0].Caller, Does.Contain("DamageSystemTests"),
                "the first non-DamageSystem frame is the deciding caller");

            Assert.That(trace[1].Amount, Is.EqualTo(20f).Within(0.0001f));
            Assert.That(trace[1].Type, Is.EqualTo(DamageType.Melee));
        }

        [Test]
        public void Trace_IsOffByDefaultAndForgetsOnClear()
        {
            var health = UnitFactory.NewHealth();

            DamageSystem.ApplyDamage(health, 10f, DamageType.Generic, _source);
            Assert.That(DamageSystem.GetTrace().Count, Is.EqualTo(0), "opt-in only");

            DamageSystem.TraceEnabled = true;
            DamageSystem.ApplyDamage(health, 5f, DamageType.Generic, _source);
            Assert.That(DamageSystem.GetTrace().Count, Is.EqualTo(1));

            DamageSystem.ClearTrace();
            Assert.That(DamageSystem.GetTrace().Count, Is.EqualTo(0));

            DamageSystem.ApplyDamage(health, 7f, DamageType.Generic, _source);
            var trace = DamageSystem.GetTrace();
            Assert.That(trace.Count, Is.EqualTo(1));
            Assert.That(trace[0].Amount, Is.EqualTo(7f).Within(0.0001f),
                "a cleared ring restarts from its first slot");
        }

        [Test]
        public void Trace_KeepsOnlyTheNewest512Events()
        {
            var health = UnitFactory.NewHealth();
            health.SetMaxHealth(1000000f, true);
            DamageSystem.TraceEnabled = true;

            for (var i = 1; i <= 513; i++)
                DamageSystem.ApplyDamage(health, i, DamageType.Generic, _source);

            var trace = DamageSystem.GetTrace();
            Assert.That(trace.Count, Is.EqualTo(512), "the ring is bounded");
            Assert.That(trace[0].Amount, Is.EqualTo(2f).Within(0.0001f), "event 1 was overwritten");
            Assert.That(trace[511].Amount, Is.EqualTo(513f).Within(0.0001f), "the newest event is last");
        }
    }
}
