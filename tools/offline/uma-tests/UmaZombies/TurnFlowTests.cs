// TurnFlowTests.cs
// Offline tests for the pure seams DeathTurnService drives: the seeded delay, the one-shot queue and
// the save round-trip that produces a restored (corpse-free) turn. Unity objects are never created.

#region

using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.AI.Turning;
using Zombera.Characters;

#endregion

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class TurnFlowTests
    {
        [Test]
        public void DeathFlow_DefaultWindow_QueuesOneTurnThatFiresInFiveToThirtySeconds()
        {
            const int sessionSeed = 424242;
            const double deathTime = 1000.0;

            var delay = TurnRules.DelaySeconds("survivor-flow-1", sessionSeed, 5f, 30f);
            Assert.That(delay, Is.InRange(5f, 30f));

            var scheduler = new TurnScheduler();
            var position = new Vector3(4f, 0f, 5f);

            Assert.That(
                scheduler.Schedule(new PendingTurn("survivor-flow-1", deathTime + delay, position, 90f, "body-1")),
                Is.True);

            var due = new List<PendingTurn>();

            Assert.That(scheduler.CollectDue(deathTime + delay - 0.001, due), Is.EqualTo(0));
            Assert.That(due, Is.Empty);

            Assert.That(scheduler.CollectDue(deathTime + delay, due), Is.EqualTo(1));
            Assert.That(due, Has.Count.EqualTo(1));
            Assert.That(due[0].UnitId, Is.EqualTo("survivor-flow-1"));
            Assert.That(due[0].Position, Is.EqualTo(position));
            Assert.That(due[0].Yaw, Is.EqualTo(90f));
            Assert.That(due[0].BodyHint, Is.EqualTo("body-1"));
        }

        [Test]
        public void SaveRestore_KeepsPositionYawAndBodyHint_ForACorpseFreeTurn()
        {
            var scheduler = new TurnScheduler();
            var position = new Vector3(1f, 2f, 3f);

            scheduler.Schedule(new PendingTurn("restored-unit", 120.0, position, 47f, "race_seed", 99));

            var saves = new List<PendingTurnSave>();
            scheduler.Snapshot(100.0, saves);
            Assert.That(saves, Has.Count.EqualTo(1));
            Assert.That(saves[0].PersonId, Is.EqualTo(99));

            var restored = new TurnScheduler();
            restored.Restore(500.0, saves);

            var due = new List<PendingTurn>();

            // The remaining 20 s are measured from the restore, not from the original death clock.
            Assert.That(restored.CollectDue(519.9, due), Is.EqualTo(0));

            Assert.That(restored.CollectDue(520.0, due), Is.EqualTo(1));
            Assert.That(due[0].UnitId, Is.EqualTo("restored-unit"));
            Assert.That(due[0].Position, Is.EqualTo(position));
            Assert.That(due[0].Yaw, Is.EqualTo(47f));
            Assert.That(due[0].BodyHint, Is.EqualTo("race_seed"));
            Assert.That(due[0].PersonId, Is.EqualTo(99));
        }

        [Test]
        public void SaveRestore_KeepsPersonId_OnTheRestoredTurn()
        {
            var scheduler = new TurnScheduler();
            scheduler.Schedule(new PendingTurn("person-unit", 110.0, new Vector3(7f, 0f, 8f), 12f, "body-2", 7123));

            var saves = new List<PendingTurnSave>();
            scheduler.Snapshot(100.0, saves);
            Assert.That(saves, Has.Count.EqualTo(1));
            Assert.That(saves[0].PersonId, Is.EqualTo(7123));

            var restored = new TurnScheduler();
            restored.Restore(200.0, saves);

            var due = new List<PendingTurn>();
            Assert.That(restored.CollectDue(210.0, due), Is.EqualTo(1));
            Assert.That(due[0].PersonId, Is.EqualTo(7123));
            Assert.That(due[0].UnitId, Is.EqualTo("person-unit"));
        }

        [Test]
        public void DeathFlow_RejectsZombiesAndPlayerByDefault_AndRefusesASecondTurn()
        {
            Assert.That(TurnRules.RoleTurns(UnitRole.Zombie, true), Is.False);
            Assert.That(TurnRules.RoleTurns(UnitRole.Player, false), Is.False);
            Assert.That(TurnRules.RoleTurns(UnitRole.Player, true), Is.True);
            Assert.That(TurnRules.RoleTurns(UnitRole.Survivor, false), Is.True);

            var scheduler = new TurnScheduler();
            Assert.That(scheduler.Schedule(new PendingTurn("once", 10.0, Vector3.zero, 0f, null)), Is.True);
            Assert.That(scheduler.Schedule(new PendingTurn("once", 20.0, Vector3.zero, 0f, null)), Is.False);

            var due = new List<PendingTurn>();
            Assert.That(scheduler.CollectDue(10.0, due), Is.EqualTo(1));

            // A unit that already produced its zombie cannot be queued again.
            Assert.That(scheduler.Schedule(new PendingTurn("once", 30.0, Vector3.zero, 0f, null)), Is.False);
        }

        [Test]
        public void Eligibility_HeadDestroyedOrAlreadyTurned_BlocksTheTurn()
        {
            Assert.That(TurnRules.CanTurn(false, false), Is.True, "an eligible unit turns");
            Assert.That(TurnRules.CanTurn(true, false), Is.False, "head destroyed");
            Assert.That(TurnRules.CanTurn(false, true), Is.False, "already turned");
        }
    }
}
