// P7y: a knocked-out (or tied) unit must not take its encounter turn. These tests are written to fail
// on the p7e tree (p7x) and pass on the p7y fix: the busy check in ExecuteTick ignores suspension, so a
// suspended attacker begins a swing and the free opponent waits. Also covers ResolveOpeningAttacker and
// the offline-checkable parts of the UnitKnockout animation push (UMA resolve retry, parameter guard).
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Factions;
using Zombera.OfflineCombat;

namespace Zombera.OfflineMeleeCombat.P7
{
    [TestFixture]
    public sealed class P7yTurnTests
    {
        private const string P7Src =
            @"A:\Zombera\.claude\worktrees\melee-weapons-da2553\tools\offline-melee\p7\src\Assets\01_Game";

        private SimClock _clock;
        private CombatEncounterManager _manager;

        [SetUp]
        public void SetUp()
        {
            _clock = new SimClock();
            _clock.Reset();
            SimClockHost.Current = _clock;
            FactionManager.Hostile = true;
            CoreEventBus.Clear();

            _manager = new CombatEncounterManager();
            Reflect.Set(_manager, "tickScheduler", new CombatTickScheduler());
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", _manager);
        }

        [TearDown]
        public void TearDown()
        {
            Reflect.SetStatic(typeof(CombatEncounterManager), "<Instance>k__BackingField", null);
        }

        [Test]
        public void Ko_Unit_Does_Not_Take_The_Turn()
        {
            var attacker = Spawn("ko-attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var knockout = attacker.gameObject.AddComponent<UnitKnockout>();
            knockout.Apply(60f);
            _clock.Step(1f);
            Assert.That(attacker.Combat.IsKnockedOut, Is.True, "control: the KO owner pushed the state");

            var state = OpenEncounter(attacker, defender);
            Reflect.Set(state, "CurrentAttacker", attacker);
            CoreEventBus.Windups.Clear();

            Reflect.Call(_manager, "ExecuteTick", state);

            Assert.That(WindupBy(attacker), Is.False, "a KO'd unit must not begin a swing");
            Assert.That(Reflect.Get(state, "CurrentAttacker"), Is.SameAs(defender),
                "the turn goes to the free opponent in the same tick");
        }

        [Test]
        public void Tied_Unit_Does_Not_Take_The_Turn()
        {
            var attacker = Spawn("tied-attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var freer = Spawn("freer", new Vector3(0f, 0f, 3f));
            var knockout = attacker.gameObject.AddComponent<UnitKnockout>();
            knockout.Apply(60f);
            var restraint = UnitRestraint.GetOrAdd(attacker);
            Assert.That(restraint.TryTie(freer), Is.True, "control: the out unit can be tied");
            knockout.Wake(); // conscious again, but the tie must still suspend acting
            _clock.Step(1f);
            Assert.That(knockout.IsOut, Is.False, "control: the KO timer is over");
            Assert.That(restraint.IsTied, Is.True, "control: the tie outlives the KO");
            Assert.That(attacker.Combat.IsKnockedOut, Is.True, "the tie still suspends acting");

            var state = OpenEncounter(attacker, defender);
            Reflect.Set(state, "CurrentAttacker", attacker);
            CoreEventBus.Windups.Clear();

            Reflect.Call(_manager, "ExecuteTick", state);

            Assert.That(WindupBy(attacker), Is.False, "a tied unit must not begin a swing");
            Assert.That(Reflect.Get(state, "CurrentAttacker"), Is.SameAs(defender),
                "the turn goes to the free opponent in the same tick");
        }

        [Test]
        public void Awake_Unit_Still_Takes_The_Turn()
        {
            var attacker = Spawn("awake-attacker", Vector3.zero);
            var defender = Spawn("defender", new Vector3(0f, 0f, 1f));
            var state = OpenEncounter(attacker, defender);
            Reflect.Set(state, "CurrentAttacker", attacker);
            CoreEventBus.Windups.Clear();

            Reflect.Call(_manager, "ExecuteTick", state);

            Assert.That(WindupBy(attacker), Is.True, "control: an awake attacker still begins its swing");
        }

        [Test]
        public void Suspended_Unit_Is_Not_The_Opening_Attacker()
        {
            var suspended = Spawn("suspended", Vector3.zero);
            var free = Spawn("free", new Vector3(0f, 0f, 1f));
            suspended.Stats.Melee = 100;
            suspended.Stats.Shooting = 100;
            suspended.Stats.Strength = 100;
            free.Stats.Melee = 1;
            free.Stats.Shooting = 1;
            free.Stats.Strength = 1;
            var knockout = suspended.gameObject.AddComponent<UnitKnockout>();
            knockout.Apply(60f);
            _clock.Step(1f);

            var opening = (Unit)Reflect.CallStatic(typeof(CombatEncounterManager),
                "ResolveOpeningAttacker", suspended, free);

            Assert.That(opening, Is.SameAs(free),
                "the higher-initiative unit is suspended, so the free unit opens the encounter");
        }

        [Test]
        public void Ko_Push_Resolves_Only_After_Finding_A_Body_And_Guards_The_Parameter()
        {
            var root = System.Environment.GetEnvironmentVariable("P7Y_SRC");
            var path = string.IsNullOrEmpty(root)
                ? Path.Combine(P7Src, @"05_Combat\Core\UnitKnockout.cs")
                : Path.Combine(root, @"Assets\01_Game\05_Combat\Core\UnitKnockout.cs");
            var source = File.ReadAllText(path);

            Assert.That(source, Does.Contain("_animationResolved = _animation != null || _animator != null"),
                "a UMA body that is not built yet must not be cached as resolved");
            Assert.That(source, Does.Contain("HasKnockedOutParameter"), "the parameter list is checked before SetBool");
            Assert.That(source, Does.Contain("_missingKnockedOutParameterLogged"),
                "a controller without KnockedOut logs once, not every push");
            Assert.That(source, Does.Contain("_parameterController != controller"),
                "the parameter check is re-run when the runtime controller is swapped");
        }

        private object OpenEncounter(Unit a, Unit b)
        {
            Assert.That(_manager.TryStartEncounter(a, b, out var id), Is.True, "control: the encounter opens");
            var byId = Reflect.Get(_manager, "_encountersById");
            var indexer = byId.GetType().GetProperty("Item");
            return indexer.GetValue(byId, new object[] { id });
        }

        private static bool WindupBy(Unit unit)
        {
            for (var i = 0; i < CoreEventBus.Windups.Count; i++)
                if (CoreEventBus.Windups[i].Attacker == unit) return true;
            return false;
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
