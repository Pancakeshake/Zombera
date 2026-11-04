// Regression copy of A:\Zombera\tools\offline-combat\tests\Tests\SmokeTests.cs
// Ported to the P1+P2 melee sources by the P2 combat-lab; assertions are unchanged unless regression.md says otherwise.
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

namespace Zombera.OfflineCombat.Tests
{
    /// <summary>
    ///     Smoke tests: the linked code reads the simulated clock, and DamageSystem's trace can tell the two
    ///     damage routes apart offline. These must PASS on Current (they are the harness's own proof of life).
    /// </summary>
    [TestFixture]
    public sealed class SmokeTests
    {
        [Test]
        [Category("Smoke")]
        public void Smoke_ClockBinding_DrivesUnitCombatCooldown()
        {
            var clock = new SimClock();
            clock.Reset(1f);
            SimClockHost.Current = clock;

            var go = new GameObject("smoke-unit");
            var unit = go.AddComponent<Unit>();
            go.AddComponent<UnitStats>();
            var combat = go.AddComponent<UnitCombat>();
            Reflect.Call(combat, "Awake");
            unit.Combat = combat;

            clock.Step(0.016f);
            Assert.That(Time.time, Is.EqualTo(clock.Time), "linked code must read the simulated clock");
            Assert.That(combat.IsAttackOnCooldown, Is.False, "fresh unit is not on cooldown");

            Reflect.Set(combat, "_lastAttackTime", clock.Time - 0.1f);
            Assert.That(combat.IsAttackOnCooldown, Is.True,
                $"0.1 s after an attack, a {combat.EffectiveAttackCooldown:0.000} s cooldown must still be running");

            clock.Step(0.5f);
            Assert.That(combat.IsAttackOnCooldown, Is.False, "clock advanced past the cooldown");
        }

        [Test]
        [Category("Smoke")]
        public void Smoke_ClockBinding_TimeScaleIsScaledTime()
        {
            var clock = new SimClock();
            clock.Reset(2f);
            SimClockHost.Current = clock;

            clock.Step(0.5f);
            Assert.That(Time.deltaTime, Is.EqualTo(1f).Within(1e-4f), "deltaTime must be scaled");
            Assert.That(Time.time, Is.EqualTo(1f).Within(1e-4f), "time must be scaled");
            Assert.That(Time.unscaledTime, Is.EqualTo(0.5f).Within(1e-4f), "unscaled time must not be scaled");
        }

        [Test]
        [Category("Smoke")]
        public void Smoke_BothRoutes_ResolveDamage()
        {
            DamageSystem.ClearTrace();
            DamageSystem.TraceEnabled = true;
            var run = CombatSim.Run(Scenario.S3, FrameProfile.Fixed(60), 1f, 4242);
            DamageSystem.TraceEnabled = false;

            var trace = DamageSystem.GetTrace();
            Assert.That(trace.Count, Is.GreaterThan(0), $"no damage recorded at all ({run.Label})");

            // Direct route: UnitCombat requests a swing (encounter id 0). Encounter route: a round tick.
            // On Current the direct hit is applied by UnitCombat; on Fixed the manager resolves both, which is
            // exactly why this test asserts the two recorded routes rather than a stack-frame name.
            var sawDirect = false;
            var sawEncounter = false;
            foreach (var attack in run.Attacks)
            {
                if (attack.Route == AttackRoute.Direct) sawDirect = true;
                if (attack.Route == AttackRoute.Encounter) sawEncounter = true;
            }

            Assert.That(sawDirect, Is.True, $"no direct-route attack recorded ({run.Label} seed={run.Seed})");
            Assert.That(sawEncounter, Is.True, $"no encounter-route attack recorded ({run.Label} seed={run.Seed})");

            var sawManager = false;
            foreach (var entry in trace)
                if (entry.Caller != null && entry.Caller.Contains("CombatEncounterManager"))
                    sawManager = true;
            Assert.That(sawManager, Is.True,
                $"CombatEncounterManager missing from damage trace callers: {Callers(trace)} ({run.Label})");
        }

        [Test]
        [Category("Smoke")]
        public void Smoke_EncounterOpens_ForEachInitiator()
        {
            var run = CombatSim.Run(Scenario.S2, FrameProfile.Fixed(60), 1f, 7);
            Assert.That(run.StartedEncounters.Count, Is.EqualTo(6),
                $"six zombies must each open one encounter (swarm premise), got {run.StartedEncounters.Count} ({run.Label})");
        }

        private static string Callers(System.Collections.Generic.List<DamageSystem.TraceEntry> trace)
        {
            var names = new System.Collections.Generic.List<string>();
            foreach (var entry in trace)
                if (!names.Contains(entry.Caller))
                    names.Add(entry.Caller);

            return string.Join(" | ", names);
        }
    }
}
