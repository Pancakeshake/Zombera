// P7e-fix: the zombie "downed or tied AND visible" selection branch (ZombieController.TryAcquireByPerception).
//
// REACHABILITY, measured not assumed: the lab does not compile ZombieController.Perception.cs (it is not in
// p7\src at all) and has no PerceptionService / VisibilityOf. So the real selection route cannot be called
// here, and no test in this file can fail before p7e-fix and pass after it. What IS reachable is the exact
// predicate the branch reads — UnitKnockout.IsOut and UnitRestraint.IsTied — on the real components, plus
// the awake control (neither set). The visibility gate and the three acquisition cases are marked Ignore
// with that cause rather than being written to look green.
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
    public sealed class P7eSightAcquisitionTests
    {
        [SetUp]
        public void SetUp()
        {
            FactionManager.Hostile = true;
            CoreEventBus.Clear();
        }

        // The first half of the branch: IsDownedOrTied(target) is true when UnitKnockout.IsOut is true.
        [Test]
        public void Downed_Unit_Exposes_IsOut_True()
        {
            var subject = Spawn("downed");
            var knockout = subject.gameObject.AddComponent<UnitKnockout>();
            knockout.Apply(30f);

            Assert.That(knockout.IsOut, Is.True, "IsDownedOrTied reads this exact member");
            Assert.That(UnitRestraint.GetOrAdd(subject).IsTied, Is.False, "downed is not tied");
        }

        // The second half: IsDownedOrTied is true when UnitRestraint.IsTied is true.
        [Test]
        public void Tied_Unit_Exposes_IsTied_True()
        {
            var subject = Spawn("tied");
            var restrainer = Spawn("restrainer");
            var knockout = subject.gameObject.AddComponent<UnitKnockout>();
            knockout.Apply(30f);
            Assert.That(UnitRestraint.GetOrAdd(subject).TryTie(restrainer), Is.True);

            Assert.That(UnitRestraint.GetOrAdd(subject).IsTied, Is.True, "IsDownedOrTied reads this exact member");
        }

        // The awake control: visibility > 0 alone must NOT satisfy the predicate; the old Alerted branch owns it.
        [Test]
        public void Awake_Alerted_Unit_Fails_Both_Downed_And_Tied()
        {
            var subject = Spawn("awake");
            var knockout = subject.gameObject.AddComponent<UnitKnockout>();

            Assert.That(knockout.IsOut, Is.False, "not knocked out");
            Assert.That(UnitRestraint.GetOrAdd(subject).IsTied, Is.False, "not tied");
        }

        // ── NOT RUN in this lab: the branch itself and its visibility gate ─────────────────────────────
        [Test]
        [Ignore("NOT RUN: ZombieController.TryAcquireByPerception is not compiled in the lab (ZombieController.Perception.cs is not in p7\\src; no PerceptionService/VisibilityOf).")]
        public void Downed_Visible_Is_Acquired()
        {
        }

        [Test]
        [Ignore("NOT RUN: perception.VisibilityOf(...) > 0 has no lab-reachable implementation; a wall is a 0 value from the observer tick's own occlusion ray.")]
        public void Downed_Behind_Wall_Is_Not_Acquired()
        {
        }

        [Test]
        [Ignore("NOT RUN: same unreachable selection route; tied case.")]
        public void Tied_Visible_Is_Acquired_And_Tied_Behind_Wall_Is_Not()
        {
        }

        [Test]
        [Ignore("NOT RUN: same unreachable selection route; awake, visibility > 0, not Alerted stays unacquired.")]
        public void Awake_Visible_Not_Alerted_Is_Not_Acquired_By_The_New_Branch()
        {
        }

        private static Unit Spawn(string name)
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
            unit.Health.CurrentHealth = 1000f;
            unit.Health.MaxHealth = 1000f;
            unit.Controller = go.AddComponent<UnitController>();
            var combat = go.AddComponent<UnitCombat>();
            Reflect.Call(combat, "Awake");
            unit.Combat = combat;
            return unit;
        }
    }
}
