// P7: proves a knocked-out unit keeps acting, then proves the fix. The real UnitCombat and the real
// UnitKnockout are compiled; the controller and unit are the lab's domain stubs because the shipped
// UnitController needs NavMeshAgent/Perception/runner plumbing the offline shims do not provide.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Factions;
using Zombera.OfflineCombat;

namespace Zombera.OfflineMeleeCombat.P7
{
    [TestFixture]
    public sealed class P7KnockoutActingTests
    {
        private SimClock _clock;

        [SetUp]
        public void SetUp()
        {
            _clock = new SimClock();
            _clock.Reset();
            SimClockHost.Current = _clock;
            FactionManager.Hostile = true;

            var manager = new CombatEncounterManager();
            Reflect.Set(manager, "tickScheduler", new CombatTickScheduler());
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", manager);
        }

        [TearDown]
        public void TearDown()
        {
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", null);
        }

        [Test]
        public void Ko_Unit_Can_No_Longer_Request_A_Swing()
        {
            var attacker = Spawn("attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var knockout = attacker.gameObject.AddComponent<UnitKnockout>();

            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.True,
                "control: an awake unit can request a swing");

            _clock.Step(2f);
            knockout.Apply(60f);
            _clock.Step(1f);

            Assert.That(attacker.Controller.IsKnockedOut, Is.True,
                "the KO must suspend the unit's controller");
            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.False,
                "a knocked-out unit must not request a swing");
        }

        [Test]
        public void Wake_Restores_Acting()
        {
            var attacker = Spawn("attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var knockout = attacker.gameObject.AddComponent<UnitKnockout>();

            knockout.Apply(10f);
            _clock.Step(1f);
            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.False, "out: no swing");

            _clock.Step(10f);
            Reflect.Call(knockout, "Update");
            _clock.Step(1f);

            Assert.That(knockout.IsOut, Is.False, "the timer must wake the unit");
            Assert.That(attacker.Controller.IsKnockedOut, Is.True,
                "wake holds acting through the get-up clip");
            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.False,
                "no swing during the get-up");

            _clock.Step(UnitKnockout.GetUpSeconds + 0.1f);
            Reflect.Call(knockout, "Update");
            Assert.That(attacker.Controller.IsKnockedOut, Is.False, "the clip's hold then clears the suspension");
            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.True, "a woken unit must act again");
        }

        [Test]
        public void Repeat_Ko_Extends_And_Still_Stops()
        {
            var attacker = Spawn("attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var knockout = attacker.gameObject.AddComponent<UnitKnockout>();

            knockout.Apply(10f);
            _clock.Step(5f);
            knockout.Apply(20f);
            _clock.Step(10f);

            Assert.That(knockout.IsOut, Is.True, "a repeat KO must extend, not restart");
            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.False, "still out: no swing");

            _clock.Step(10f);
            Reflect.Call(knockout, "Update");
            _clock.Step(1f);

            Assert.That(knockout.IsOut, Is.False, "the later wake time must win");
            Assert.That(attacker.Controller.IsKnockedOut, Is.True, "the get-up holds acting");
            _clock.Step(UnitKnockout.GetUpSeconds + 0.1f);
            Reflect.Call(knockout, "Update");
            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.True, "woken unit acts again");
        }

        [Test]
        public void Kill_While_Out_Does_Not_Reenable()
        {
            var attacker = Spawn("attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var knockout = attacker.gameObject.AddComponent<UnitKnockout>();

            knockout.Apply(10f);
            _clock.Step(1f);
            attacker.Health.TakeDamage(999999f);

            _clock.Step(20f);
            Reflect.Call(knockout, "Update");
            _clock.Step(1f);

            Assert.That(attacker.IsAlive, Is.False);
            Assert.That(attacker.Combat.Attack(Targets(defender)), Is.False,
                "a unit killed while out must not be re-armed by the wake timer");
        }

        private static List<IDamageable> Targets(Unit defender)
        {
            return new List<IDamageable> { defender.Health };
        }

        private static Unit Spawn(string objectName, Vector3 position)
        {
            var go = new GameObject(objectName);
            var unit = go.AddComponent<Unit>();
            unit.Role = UnitRole.Survivor;
            unit.Faction = UnitFaction.Survivor;
            unit.IsAlive = true;

            unit.Stats = go.AddComponent<UnitStats>();
            unit.Inventory = go.AddComponent<UnitInventory>();
            unit.Health = go.AddComponent<UnitHealth>();
            unit.Health.Owner = unit;
            unit.Controller = go.AddComponent<UnitController>();

            var combat = go.AddComponent<UnitCombat>();
            Reflect.Call(combat, "Awake");
            unit.Combat = combat;

            go.transform.position = position;
            go.transform.forward = Vector3.forward;
            return unit;
        }
    }
}
