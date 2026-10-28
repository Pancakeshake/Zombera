// Offline tests for the pure death-to-turn rules and scheduler. Simulated clock, no Unity runtime.

using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Zombera.AI.Turning;
using Zombera.Characters;

namespace Zombera.OfflineTests
{
    [TestFixture]
    public sealed class TurnSchedulerTests
    {
        [TestCase(UnitRole.Player, true, true)]
        [TestCase(UnitRole.Player, false, false)]
        [TestCase(UnitRole.SquadMember, true, true)]
        [TestCase(UnitRole.SquadMember, false, true)]
        [TestCase(UnitRole.Survivor, true, true)]
        [TestCase(UnitRole.Survivor, false, true)]
        [TestCase(UnitRole.Enemy, true, true)]
        [TestCase(UnitRole.Enemy, false, true)]
        [TestCase(UnitRole.Bandit, true, true)]
        [TestCase(UnitRole.Bandit, false, true)]
        [TestCase(UnitRole.Zombie, true, false)]
        [TestCase(UnitRole.Zombie, false, false)]
        public void RoleTurns_CoversMatrix(UnitRole role, bool turnPlayer, bool expected)
        {
            Assert.That(TurnRules.RoleTurns(role, turnPlayer), Is.EqualTo(expected));
        }

        [Test]
        public void RoleTurns_UnknownFutureRole_Turns()
        {
            Assert.That(TurnRules.RoleTurns((UnitRole)99, false), Is.True);
        }

        [Test]
        public void DelaySeconds_AllInRange_MeanNearMidpoint()
        {
            const int count = 10000;
            double sum = 0;

            for (var i = 0; i < count; i++)
            {
                var delay = TurnRules.DelaySeconds("unit-" + i, 12345, 5f, 30f);
                Assert.That(delay, Is.InRange(5f, 30f));
                sum += delay;
            }

            var mean = sum / count;
            Assert.That(mean, Is.EqualTo(17.5).Within(0.5), "mean was " + mean);
        }

        [Test]
        public void DelaySeconds_IsDeterministicPerIdAndSeed()
        {
            var first = TurnRules.DelaySeconds("survivor-42", 777, 5f, 30f);
            var second = TurnRules.DelaySeconds("survivor-42", 777, 5f, 30f);

            Assert.That(second, Is.EqualTo(first));
            Assert.That(TurnRules.DelaySeconds("survivor-42", 778, 5f, 30f), Is.Not.EqualTo(first));
        }

        [Test]
        public void DelaySeconds_SwapsReversedBounds()
        {
            var normal = TurnRules.DelaySeconds("bandit-7", 5, 5f, 30f);
            var reversed = TurnRules.DelaySeconds("bandit-7", 5, 30f, 5f);

            Assert.That(reversed, Is.EqualTo(normal));
        }

        [Test]
        public void DelaySeconds_ClampsNegativeBounds()
        {
            var delay = TurnRules.DelaySeconds("bandit-8", 5, -10f, -2f);
            Assert.That(delay, Is.EqualTo(0f));
        }

        [Test]
        public void Schedule_TwiceKeepsOne_AndTurnedIdIsRefused()
        {
            var scheduler = new TurnScheduler();
            var turn = MakeTurn("unit-a", 5);

            Assert.That(scheduler.Schedule(turn), Is.True);
            Assert.That(scheduler.Schedule(turn), Is.False);
            Assert.That(scheduler.Count, Is.EqualTo(1));

            var output = new List<PendingTurn>();
            Assert.That(scheduler.CollectDue(5, output), Is.EqualTo(1));
            Assert.That(scheduler.Count, Is.EqualTo(0));

            Assert.That(scheduler.Schedule(MakeTurn("unit-a", 99)), Is.False);
            Assert.That(scheduler.Count, Is.EqualTo(0));
        }

        [Test]
        public void CollectDue_WaitsForDueTime_ThenReturnsItem()
        {
            var scheduler = new TurnScheduler();
            scheduler.Schedule(MakeTurn("unit-a", 10));

            var output = new List<PendingTurn>();
            Assert.That(scheduler.CollectDue(9.999, output), Is.EqualTo(0));
            Assert.That(output, Is.Empty);

            Assert.That(scheduler.CollectDue(10, output), Is.EqualTo(1));
            Assert.That(output, Has.Count.EqualTo(1));
            Assert.That(output[0].UnitId, Is.EqualTo("unit-a"));
            Assert.That(output[0].Position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
            Assert.That(output[0].Yaw, Is.EqualTo(45f));
            Assert.That(output[0].BodyHint, Is.EqualTo("nurse"));
        }

        [Test]
        public void CollectDue_AppendsSeveralInDueTimeOrder()
        {
            var scheduler = new TurnScheduler();
            scheduler.Schedule(MakeTurn("late", 30));
            scheduler.Schedule(MakeTurn("early", 10));
            scheduler.Schedule(MakeTurn("middle", 20));

            var output = new List<PendingTurn>(3);
            Assert.That(scheduler.CollectDue(25, output), Is.EqualTo(2));
            Assert.That(output[0].UnitId, Is.EqualTo("early"));
            Assert.That(output[1].UnitId, Is.EqualTo("middle"));

            Assert.That(scheduler.CollectDue(30, output), Is.EqualTo(1));
            Assert.That(output[2].UnitId, Is.EqualTo("late"));
        }

        [Test]
        public void Cancel_RemovesItem_SoItNeverComesOut()
        {
            var scheduler = new TurnScheduler();
            scheduler.Schedule(MakeTurn("keep", 5));
            scheduler.Schedule(MakeTurn("cancel", 5));

            Assert.That(scheduler.Cancel("cancel"), Is.True);
            Assert.That(scheduler.Cancel("cancel"), Is.False);
            Assert.That(scheduler.Count, Is.EqualTo(1));

            var output = new List<PendingTurn>();
            Assert.That(scheduler.CollectDue(100, output), Is.EqualTo(1));
            Assert.That(output[0].UnitId, Is.EqualTo("keep"));
        }

        [Test]
        public void SnapshotRestore_KeepsRemainingTime()
        {
            var scheduler = new TurnScheduler();
            scheduler.Schedule(MakeTurn("five", 15));
            scheduler.Schedule(MakeTurn("ten", 20));

            var saves = new List<PendingTurnSave>();
            scheduler.Snapshot(10, saves);

            Assert.That(saves, Has.Count.EqualTo(2));
            Assert.That(FindSave(saves, "five").remainingSeconds, Is.EqualTo(5f).Within(0.0001f));
            Assert.That(FindSave(saves, "ten").remainingSeconds, Is.EqualTo(10f).Within(0.0001f));

            var restored = new TurnScheduler();
            restored.Restore(100, saves);
            Assert.That(restored.Count, Is.EqualTo(2));

            var output = new List<PendingTurn>();
            Assert.That(restored.CollectDue(104, output), Is.EqualTo(0));
            Assert.That(restored.CollectDue(105, output), Is.EqualTo(1));
            Assert.That(output[0].UnitId, Is.EqualTo("five"));
            Assert.That(output[0].Position, Is.EqualTo(new Vector3(1f, 2f, 3f)));
            Assert.That(output[0].Yaw, Is.EqualTo(45f));
            Assert.That(output[0].BodyHint, Is.EqualTo("nurse"));

            Assert.That(restored.CollectDue(109, output), Is.EqualTo(0));
            Assert.That(restored.CollectDue(110, output), Is.EqualTo(1));
            Assert.That(output[1].UnitId, Is.EqualTo("ten"));
        }

        [Test]
        public void Restore_ClampsNegativeRemainingTime_SoItFiresAtOnce()
        {
            var saves = new List<PendingTurnSave>
            {
                new PendingTurnSave
                {
                    unitId = "overdue",
                    remainingSeconds = -3f,
                    position = Vector3.zero,
                    yaw = 0f,
                    bodyHint = "walker"
                }
            };

            var scheduler = new TurnScheduler();
            scheduler.Restore(100, saves);

            var output = new List<PendingTurn>();
            Assert.That(scheduler.CollectDue(100, output), Is.EqualTo(1));
            Assert.That(output[0].UnitId, Is.EqualTo("overdue"));
        }

        [Test]
        public void CollectDue_AllocatesNothingAcrossTicks()
        {
            const int pendingTarget = 200;
            const int warmupTicks = 32;
            const int measuredTicks = 1000;
            var ids = new string[pendingTarget + warmupTicks + measuredTicks];
            for (var i = 0; i < ids.Length; i++) ids[i] = "alloc-unit-" + i;

            var scheduler = new TurnScheduler(pendingTarget);
            var output = new List<PendingTurn>(pendingTarget);
            var now = 0.0;
            var nextId = 0;

            for (var i = 0; i < pendingTarget; i++)
            {
                scheduler.Schedule(new PendingTurn(ids[nextId++], i, Vector3.zero, 0f, null));
            }

            // Warm up: JIT the collect/schedule path and settle the sets at their steady-state size.
            for (var tick = 0; tick < warmupTicks; tick++)
            {
                now += 1;
                scheduler.CollectDue(now, output);
                output.Clear();
                scheduler.Schedule(ReplaceTurn(ids[nextId++], now, pendingTarget));
            }

            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var tick = 0; tick < measuredTicks; tick++)
            {
                now += 1;
                scheduler.CollectDue(now, output);
                output.Clear();
                scheduler.Schedule(ReplaceTurn(ids[nextId++], now, pendingTarget));
            }

            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.EqualTo(0), "CollectDue/Schedule allocated " + allocated + " bytes");
            Assert.That(scheduler.Count, Is.GreaterThan(0));
        }

        [Test]
        public void CanTurn_FalseWhenHeadDestroyedOrAlreadyTurned()
        {
            Assert.That(TurnRules.CanTurn(false, false), Is.True);
            Assert.That(TurnRules.CanTurn(true, false), Is.False);
            Assert.That(TurnRules.CanTurn(false, true), Is.False);
            Assert.That(TurnRules.CanTurn(true, true), Is.False);
        }

        private static PendingTurn MakeTurn(string unitId, double dueTime)
        {
            return new PendingTurn(unitId, dueTime, new Vector3(1f, 2f, 3f), 45f, "nurse");
        }

        private static PendingTurn ReplaceTurn(string unitId, double now, int pendingTarget)
        {
            return new PendingTurn(unitId, now + pendingTarget - 1, Vector3.zero, 0f, null);
        }

        private static PendingTurnSave FindSave(List<PendingTurnSave> saves, string unitId)
        {
            for (var i = 0; i < saves.Count; i++)
            {
                if (saves[i].unitId == unitId) return saves[i];
            }

            Assert.Fail("no save for " + unitId);
            return null;
        }
    }
}
