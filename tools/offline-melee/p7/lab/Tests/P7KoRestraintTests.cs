// P7g restraint tests, written BEFORE the UnitRestraint fix so the first case fails on the p7c tree.
// Case 1 is the p7g defect: TryTie dereferences ResolveKnockout() and UnitKnockout is only added by the
// first KO, so a never-knocked-out unit throws instead of returning false.
// Cases 2/3 drive the real UnitKnockout + UnitRestraint: KO -> tie -> wake stays tied, free publishes once.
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
    public sealed class P7KoRestraintTests
    {
        [SetUp]
        public void SetUp()
        {
            FactionManager.Hostile = true;
            CoreEventBus.Clear();
        }

        // ── 1. the p7g NullReferenceException ────────────────────────────────────────────
        [Test]
        public void TryTie_On_A_Unit_With_No_UnitKnockout_Returns_False()
        {
            var subject = Spawn("never-ko", Vector3.zero);
            var restrainer = Spawn("restrainer", new Vector3(0f, 0f, 1f));
            var restraint = UnitRestraint.GetOrAdd(subject);
            Assert.That(subject.GetComponent<UnitKnockout>(), Is.Null, "control: the component is added by the first KO");

            Assert.DoesNotThrow(() => restraint.TryTie(restrainer));
            Assert.That(restraint.TryTie(restrainer), Is.False, "a conscious unit is not a legal tie target");
            Assert.That(restraint.IsTied, Is.False);
        }

        [Test]
        public void Knock_Then_Tie_Then_Wake_Stays_Tied()
        {
            var subject = Spawn("subject", Vector3.zero);
            var restrainer = Spawn("restrainer", new Vector3(0f, 0f, 1f));
            var knockout = subject.gameObject.AddComponent<UnitKnockout>();
            knockout.Apply(30f);
            Assert.That(knockout.IsOut, Is.True, "control: the takedown path left the unit out");

            var restraint = UnitRestraint.GetOrAdd(subject);
            Assert.That(restraint.TryTie(restrainer), Is.True, "an unconscious, living, non-zombie unit ties");

            knockout.Wake();
            Assert.That(knockout.IsOut, Is.False, "control: the KO ended");
            Assert.That(restraint.IsTied, Is.True, "the tie outlives the KO, as its own state");
        }

        [Test]
        public void Free_Publishes_Once()
        {
            var subject = Spawn("subject", Vector3.zero);
            var restrainer = Spawn("restrainer", new Vector3(0f, 0f, 1f));
            subject.gameObject.AddComponent<UnitKnockout>().Apply(30f);
            var restraint = UnitRestraint.GetOrAdd(subject);
            Assert.That(restraint.TryTie(restrainer), Is.True);

            Assert.That(restraint.TryFree(restrainer), Is.True);
            Assert.That(Count<UnitFreed>(), Is.EqualTo(1), "exactly one UnitFreed per successful free");
            Assert.That(restraint.TryFree(restrainer), Is.False, "freeing an untied unit is a no-op");
            Assert.That(Count<UnitFreed>(), Is.EqualTo(1), "a refused free publishes nothing");
        }

        private static int Count<T>() where T : IGameEvent
        {
            var count = 0;
            for (var i = 0; i < CoreEventBus.Published.Count; i++)
                if (CoreEventBus.Published[i] is T) count++;
            return count;
        }

        private static Unit Spawn(string name, Vector3 position, float health = 1000f)
        {
            var go = new GameObject(name);
            var unit = go.AddComponent<Unit>();
            unit.Role = UnitRole.Survivor;
            unit.Faction = UnitFaction.Survivor;
            unit.IsAlive = true;
            unit.Stats = go.AddComponent<UnitStats>();
            unit.Inventory = go.AddComponent<UnitInventory>();
            unit.Health = go.AddComponent<UnitHealth>();
            unit.Health.Owner = unit;
            unit.Health.CurrentHealth = health;
            unit.Health.MaxHealth = health;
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
