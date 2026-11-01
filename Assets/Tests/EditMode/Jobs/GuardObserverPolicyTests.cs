// Observer policy: on-shift guards/patrollers are High up to a cap of 4, range follows the shared
// eased Vigilance curve, and a stable roster raises no Changed event.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Perception;

namespace Zombera.Tests.Jobs
{
    public sealed class GuardObserverPolicyTests
    {
        [Test]
        public void HighObserversAreCappedAtFour()
        {
            var board = new JobBoard();
            var roster = new List<IJobWorker>();
            for (var i = 0; i < 5; i++)
            {
                roster.Add(Watch(board, i + 1, JobColumns.GuardIndex, 10));
            }

            var policy = new GuardObserverPolicy();
            Assert.IsTrue(policy.Update(board, roster, 12f));

            Assert.AreEqual(5, policy.DecisionCount);
            Assert.AreEqual(4, policy.HighCount);
            Assert.AreEqual(GuardObserverPriority.High, policy.DecisionAt(0).Priority);
            Assert.AreEqual(GuardObserverPriority.High, policy.DecisionAt(3).Priority);
            Assert.AreEqual(GuardObserverPriority.Low, policy.DecisionAt(4).Priority);
        }

        [Test]
        public void RangeIs18AtVigilanceZeroAnd30AtMaximum()
        {
            Assert.AreEqual(18f, GuardObserverPolicy.RangeFor(DefaultSkillCurve.Instance, 0), 0.0001f);
            Assert.AreEqual(30f, GuardObserverPolicy.RangeFor(DefaultSkillCurve.Instance, 100), 0.0001f);

            var board = new JobBoard();
            var rookie = Watch(board, 1L, JobColumns.GuardIndex, 0);
            var veteran = Watch(board, 2L, JobColumns.GuardIndex, 100);
            var policy = new GuardObserverPolicy();
            policy.Update(board, JobsTestKit.Roster(rookie, veteran), 12f);

            Assert.AreEqual(18f, policy.DecisionAt(0).RangeMeters, 0.0001f);
            Assert.AreEqual(30f, policy.DecisionAt(1).RangeMeters, 0.0001f);
        }

        [Test]
        public void StableDecisionsRaiseNoEvent()
        {
            var board = new JobBoard();
            var roster = JobsTestKit.Roster(Watch(board, 1L, JobColumns.PatrolIndex, 25));
            var policy = new GuardObserverPolicy();
            var changed = 0;
            policy.Changed += () => changed++;

            Assert.IsTrue(policy.Update(board, roster, 12f));
            Assert.AreEqual(1, changed);
            Assert.IsFalse(policy.Update(board, roster, 13f));
            Assert.AreEqual(1, changed);

            roster.Add(Watch(board, 2L, JobColumns.GuardIndex, 25));
            Assert.IsTrue(policy.Update(board, roster, 13f));
            Assert.AreEqual(2, changed);
        }

        [Test]
        public void NonWatchMemberIsLow()
        {
            var board = new JobBoard();
            var worker = new FakeWorker(1L, "builder").WithLevel("vigilance", 100);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var policy = new GuardObserverPolicy();

            policy.Update(board, JobsTestKit.Roster(worker), 12f);

            Assert.AreEqual(GuardObserverPriority.Low, policy.DecisionAt(0).Priority);
        }

        // One row per (priority, perception state) row of the mapping table.
        [TestCase(true, AwarenessState.Unaware, GuardAwarenessReaction.None)]
        [TestCase(true, AwarenessState.Suspicious, GuardAwarenessReaction.Suspicious)]
        [TestCase(true, AwarenessState.Searching, GuardAwarenessReaction.Suspicious)]
        [TestCase(true, AwarenessState.Alerted, GuardAwarenessReaction.Alerted)]
        [TestCase(false, AwarenessState.Unaware, GuardAwarenessReaction.None)]
        [TestCase(false, AwarenessState.Suspicious, GuardAwarenessReaction.None)]
        [TestCase(false, AwarenessState.Searching, GuardAwarenessReaction.None)]
        [TestCase(false, AwarenessState.Alerted, GuardAwarenessReaction.Wary)]
        public void AwarenessMappingHasOneRowForEveryState(
            bool highPriority,
            AwarenessState state,
            GuardAwarenessReaction expected)
        {
            Assert.AreEqual(expected, GuardObserverPolicy.MapAwareness(highPriority, state));
        }

        [Test]
        public void PlayerLeaderIsNeverAnObserverDecision()
        {
            var board = new JobBoard();
            var leader = new FakeWorker(1L, "you") { IsPlayerLeader = true }.WithLevel("vigilance", 100);
            JobsTestKit.PlayerPriority(board, leader, JobColumns.GuardIndex, 1);
            var guard = Watch(board, 2L, JobColumns.GuardIndex, 10);
            var policy = new GuardObserverPolicy();

            policy.Update(board, JobsTestKit.Roster(leader, guard), 12f);

            Assert.AreEqual(1, policy.DecisionCount);
            Assert.AreEqual(2L, policy.DecisionAt(0).WorkerId);
            Assert.AreEqual(GuardObserverPriority.High, policy.DecisionAt(0).Priority);
        }

        // The Low branch of the mapping must not reach Alert, so an Alert cannot pause a construct claim.
        [Test]
        public void LowObserverAlertedLeavesConstructJobClaimed()
        {
            var board = new JobBoard();
            var handler = new FakeHandler();
            board.RegisterHandler("build", handler);
            var worker = new FakeWorker(1L, "builder").WithLevel("engineering", 10);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 1);
            var jobId = board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 4f, 0f));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(12f), out var claim));
            Assert.AreEqual(jobId, claim.Id);

            var reaction = GuardObserverPolicy.MapAwareness(false, AwarenessState.Alerted);
            Assert.AreEqual(GuardAwarenessReaction.Wary, reaction);
            GuardObserverPolicy.Apply(board, reaction, worker.WorkerId, new JobVec2(4f, 0f), 12f, "low-observer");

            Assert.AreEqual(ThreatPosture.Wary, board.Posture);
            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var after));
            Assert.AreEqual(jobId, after.Id);
            Assert.AreEqual(0, handler.Interrupted);
        }

        private static FakeWorker Watch(JobBoard board, long id, int column, int vigilance)
        {
            var worker = new FakeWorker(id, "watch-" + id).WithLevel("vigilance", vigilance);
            JobsTestKit.PlayerPriority(board, worker, column, 2);
            return worker;
        }
    }
}
