// Regression copy of A:\Zombera\tools\offline-combat\tests\Tests\FixProofTests.cs
// Ported to the P1+P2 melee sources by the P2 combat-lab; assertions are unchanged unless regression.md says otherwise.
using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Data;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     One assertion per Brief 04 fix. Every test is written against the common API (or reflection), so it
    ///     runs on both variants: it FAILS on Current and PASSES on Fixed. That is the proof of which fix closes
    ///     which oracle.
    /// </summary>
    [TestFixture]
    public sealed class FixProofTests
    {
        [Test]
        [Category("FixProof")]
        public void FixProof_F1_PerUnitSwingClock()
        {
            var type = typeof(CombatEncounterManager).Assembly.GetType("Zombera.Combat.CombatSwingClock");
            Assert.That(type, Is.Not.Null, "F1: fixed/src/CombatSwingClock.cs is missing");

            var clock = Activator.CreateInstance(type);
            var tryBegin = type.GetMethod("TryBeginSwing", BindingFlags.Instance | BindingFlags.Public);
            var isSwinging = type.GetMethod("IsSwinging", BindingFlags.Instance | BindingFlags.Public);
            var clear = type.GetMethod("Clear", BindingFlags.Instance | BindingFlags.Public);
            Assert.That(tryBegin != null && isSwinging != null && clear != null, Is.True,
                "F1: TryBeginSwing / IsSwinging / Clear missing");

            var first = new object[] { 42, 0f, 1.5f, 0.675f, null };
            Assert.That((bool)tryBegin.Invoke(clock, first), Is.True, "F1: first swing must begin");
            Assert.That(first[4], Is.Not.Null, "F1: TryBeginSwing must return a ticket");

            var second = new object[] { 42, 0.1f, 1.5f, 0.675f, null };
            Assert.That((bool)tryBegin.Invoke(clock, second), Is.False, "F1: a second swing must be refused");
            Assert.That((bool)isSwinging.Invoke(clock, new object[] { 42, 1.49f }), Is.True,
                "F1: still swinging just before the end");
            Assert.That((bool)isSwinging.Invoke(clock, new object[] { 42, 1.51f }), Is.False,
                "F1: no longer swinging after the end");

            clear.Invoke(clock, new object[] { 42 });
            Assert.That((bool)isSwinging.Invoke(clock, new object[] { 42, 0.2f }), Is.False,
                "F1: Clear must release the unit");
        }

        [Test]
        [Category("FixProof")]
        public void FixProof_F2_CatalogAnnouncesSwing()
        {
            var run = CombatSim.Run(Scenario.S1, FrameProfile.Fixed(60), 1f, ScenarioMatrix.Seed);
            var announced = 0;
            foreach (var swing in run.Swings)
            {
                if (swing.SwingSeconds <= 0f) continue;
                announced++;
                Assert.That(swing.HitAtSeconds, Is.GreaterThan(0f),
                    $"F2: swing at {swing.Time:0.000}s must announce a contact offset");
                Assert.That(swing.HitAtSeconds, Is.LessThan(swing.SwingSeconds),
                    $"F2: contact must be inside the announced {swing.SwingSeconds:0.000}s swing");
            }

            Assert.That(announced, Is.GreaterThan(0),
                "F2: no windup carried SwingSeconds; the listener cannot play the announced swing");
            Assert.That(Oracles.O2(new List<SimResult> { run }).Pass, Is.True,
                "F2: the announced swing must validate the attack window");
        }

        [Test]
        [Category("FixProof")]
        public void FixProof_F3_BusyAttackerDefers()
        {
            var defer = typeof(CombatTickScheduler).GetMethod("Defer", BindingFlags.Instance | BindingFlags.Public);
            Assert.That(defer, Is.Not.Null, "F3: CombatTickScheduler.Defer(int) is missing");

            var scheduler = new CombatTickScheduler();
            scheduler.RegisterEncounter(1);
            scheduler.ResetEncounterTimer(1);
            Assert.That(scheduler.ShouldTick(1, 1.65f), Is.True, "F3: the interval should be ready");
            defer.Invoke(scheduler, new object[] { 1 });
            Assert.That(scheduler.ShouldTick(1, 1f / 60f), Is.True,
                "F3: a deferred encounter must be retried next frame, not charged a new interval");
        }

        [Test]
        [Category("FixProof")]
        public void FixProof_F4_DirectRouteWaitsForItsSwing()
        {
            var clock = new SimClock();
            clock.Reset(1f);
            SimClockHost.Current = clock;
            // R1 makes the manager consume a style roll before the hit roll, so seed for the resulting sequence.
            SimRandom.Reseed(SeedWhoseDirectHitLands());

            var manager = new CombatEncounterManager();
            var scheduler = new CombatTickScheduler();
            Reflect.Set(manager, "tickScheduler", scheduler);
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", manager);
            manager.RandomSource = new SequenceRandomSource(0.0f, 0.0f, 0.5f);

            var attacker = MakeUnit("f4-attacker", UnitRole.Survivor, UnitFaction.Survivor);
            var defender = MakeUnit("f4-defender", UnitRole.Zombie, UnitFaction.Zombie);
            CombatRecorder.Begin(new[] { attacker, defender });
            CombatRecorder.RegisterKind(attacker, UnitKind.Survivor);
            CombatRecorder.RegisterKind(defender, UnitKind.Zombie);

            var before = defender.Health.CurrentHealth;
            var accepted = attacker.Combat.Attack(new List<IDamageable> { defender.Health });
            Assert.That(accepted, Is.True, "F4: the attack input must be accepted");
            Assert.That(defender.Health.CurrentHealth, Is.EqualTo(before).Within(1e-4f),
                "F4: melee damage must NOT be applied at call time; it belongs to the swing's contact time");

            // The resolver runs inside manager.Update; keep the ambient damage tap out of it so the resolved
            // event is the single direct-route record. Step to THIS windup's contact offset: with R1 the manager
            // may have chosen a swing longer than the old 0.25 s assumption.
            CombatRecorder.Route = AttackRoute.Encounter;
            Assert.That(CombatRecorder.Swings.Count, Is.GreaterThan(0), "F4: the accepted swing must announce");
            var windup = CombatRecorder.Swings[CombatRecorder.Swings.Count - 1];
            clock.Step(windup.HitAtSeconds + 0.01f);
            Reflect.Call(manager, "Update");
            Assert.That(defender.Health.CurrentHealth, Is.LessThan(before),
                "F4: the manager must resolve the requested swing at its contact time");
            Assert.That(CombatRecorder.Attacks.Count, Is.EqualTo(1), "F4: exactly one hit per requested swing");
            Assert.That(CombatRecorder.Attacks[0].Route, Is.EqualTo(AttackRoute.Direct),
                "F4: a UnitCombat request must be recorded as the direct route");
        }

        [Test]
        [Category("FixProof")]
        public void FixProof_F5_OneEncounterPerPair()
        {
            Assert.That(Oracles.O5(ScenarioMatrix.Seed).Pass, Is.True,
                "F5: TryStartEncounter(b,a) must return the existing (a,b) encounter");
        }

        [Test]
        [Category("FixProof")]
        public void FixProof_F6_NoCatchUpBurst()
        {
            var scheduler = new CombatTickScheduler();
            scheduler.RegisterEncounter(1);
            scheduler.ResetEncounterTimer(1);

            var frames = new List<int>();
            if (scheduler.ShouldTick(1, 5f)) frames.Add(0);
            for (var frame = 1; frame <= 10; frame++)
                if (scheduler.ShouldTick(1, 1f / 60f))
                    frames.Add(frame);

            Assert.That(frames, Is.EqualTo(new[] { 0 }),
                $"F6: a 5 s frame must be one tick, not a catch-up burst; got [{string.Join(",", frames)}]");
        }

        [Test]
        [Category("FixProof")]
        public void FixProof_R2_NonUnitTargetWaitsForSwingAndDamagesOnce()
        {
            var manager = NewDirectManager(out var clock);
            var attacker = MakeUnit("r2-door-attacker", UnitRole.Survivor, UnitFaction.Survivor);
            var doorObject = new GameObject("r2-door");
            var door = doorObject.AddComponent<DoorLikeDamageable>();
            doorObject.transform.position = new Vector3(0f, 0f, 0.9f);
            CombatRecorder.Begin(new[] { attacker });
            CombatRecorder.RegisterKind(attacker, UnitKind.Survivor);

            var accepted = attacker.Combat.Attack(new List<IDamageable> { door });
            Assert.That(accepted, Is.True, "R2: a non-Unit IDamageable must still be attackable");
            Assert.That(door.Hits, Is.EqualTo(0), "R2: door damage must not land at call time");
            Assert.That(CombatRecorder.Swings.Count, Is.GreaterThan(0), "R2: the door swing must be announced");

            var windup = CombatRecorder.Swings[CombatRecorder.Swings.Count - 1];
            clock.Step(windup.HitAtSeconds + 0.01f);
            Reflect.Call(manager, "Update");
            Assert.That(door.Hits, Is.EqualTo(1), "R2: one door hit per swing, at its contact time");
            Assert.That(door.LastDamage, Is.EqualTo(10f).Within(1e-3f),
                "R2: the door must take the unarmed fallback formula, not the encounter base roll");

            Reflect.Call(manager, "Update");
            Assert.That(door.Hits, Is.EqualTo(1), "R2: a later Update must not re-apply the hit");
        }

        [Test]
        [Category("FixProof")]
        public void FixProof_R2_ArmedSurvivorDealsWeaponDamage()
        {
            var manager = NewDirectManager(out var clock);
            var attacker = MakeUnit("r2-armed", UnitRole.Survivor, UnitFaction.Survivor, armed: true);
            var defender = MakeUnit("r2-armed-target", UnitRole.Zombie, UnitFaction.Zombie);
            var weapons = attacker.GetComponent<WeaponSystem>();
            weapons.EquippedWeapon.baseDamage = 25f;
            CombatRecorder.Begin(new[] { attacker, defender });
            CombatRecorder.RegisterKind(attacker, UnitKind.Survivor);
            CombatRecorder.RegisterKind(defender, UnitKind.Zombie);

            var before = defender.Health.CurrentHealth;
            var accepted = attacker.Combat.Attack(new List<IDamageable> { defender.Health });
            Assert.That(accepted, Is.True, "R2: the armed attack must be accepted");
            Assert.That(defender.Health.CurrentHealth, Is.EqualTo(before).Within(1e-4f),
                "R2: weapon damage must wait for the swing's contact time");
            Assert.That(CombatRecorder.Swings.Count, Is.GreaterThan(0), "R2: the armed swing must be announced");

            CombatRecorder.Route = AttackRoute.Encounter;
            var windup = CombatRecorder.Swings[CombatRecorder.Swings.Count - 1];
            clock.Step(windup.HitAtSeconds + 0.01f);
            Reflect.Call(manager, "Update");

            var dealt = before - defender.Health.CurrentHealth;
            Assert.That(dealt, Is.EqualTo(25f).Within(1e-3f),
                "R2: an equipped melee weapon must deal WeaponSystem damage, not the encounter's 8-base roll");
        }

        /// <summary>
        ///     One style roll is consumed before the hit roll. Find a seed whose hit roll is inside the resolver's
        ///     0.95 cap, so F4 proves contact-time damage rather than depending on a lucky seed.
        /// </summary>
        private static int SeedWhoseDirectHitLands()
        {
            for (var seed = 1; seed < 1000; seed++)
            {
                SimRandom.Reseed(seed);
                _ = SimRandom.Value; // CombatSwingCatalog style selection
                if (SimRandom.Value <= 0.95f) return seed;
            }

            return 7;
        }

        private static CombatEncounterManager NewDirectManager(out SimClock clock)
        {
            clock = new SimClock();
            clock.Reset(1f);
            SimClockHost.Current = clock;
            SimRandom.Reseed(11);

            var manager = new CombatEncounterManager();
            Reflect.Set(manager, "tickScheduler", new CombatTickScheduler());
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", manager);
            // P2 seam: style draw, forced HIT band, non-critical roll.
            manager.RandomSource = new SequenceRandomSource(0.0f, 0.0f, 0.5f);

            return manager;
        }

        private static Unit MakeUnit(string objectName, UnitRole role, UnitFaction faction, bool armed = false)
        {
            var go = new GameObject(objectName);
            var unit = go.AddComponent<Unit>();
            unit.Role = role;
            unit.Faction = faction;
            unit.IsAlive = true;
            unit.Stats = go.AddComponent<UnitStats>();
            unit.Inventory = go.AddComponent<UnitInventory>();
            unit.Health = go.AddComponent<UnitHealth>();
            unit.Health.Owner = unit;
            unit.Controller = go.AddComponent<UnitController>();
            if (armed)
            {
                var weapons = go.AddComponent<WeaponSystem>();
                weapons.EquippedWeapon = new WeaponData { weaponCategory = WeaponCategory.Melee };
            }

            var combat = go.AddComponent<UnitCombat>();
            Reflect.Call(combat, "Awake");
            unit.Combat = combat;
            go.transform.position = new Vector3(0f, 0f, role == UnitRole.Zombie ? 0.9f : 0f);
            go.transform.forward = role == UnitRole.Zombie ? new Vector3(0f, 0f, -1f) : Vector3.forward;
            return unit;
        }
    }

    /// <summary>A door/barricade-like target: IDamageable but deliberately NOT a Unit.</summary>
    public sealed class DoorLikeDamageable : Component, IDamageable
    {
        public int Hits;
        public float LastDamage;

        public bool IsDead { get; private set; }

        public void TakeDamage(float amount, GameObject source = null)
        {
            Hits++;
            LastDamage = amount;
        }

        public void Heal(float amount)
        {
        }

        public void Die()
        {
            IsDead = true;
        }
    }
}
