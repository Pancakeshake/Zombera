// Threat posture: raise-only, decay timing, Wary priority steps and the Alert pause through the board.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class PostureTests
    {
        [Test]
        public void RaiseNeverLowersAndLowerRaiseDoesNotRefreshTheTimer()
        {
            var model = new ThreatPostureModel();
            model.Raise(ThreatPosture.Wary, 5f, "noise");
            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
            Assert.AreEqual(5f, model.LastRaiseHour, 0.0001f);

            model.Raise(ThreatPosture.Calm, 9f, "calm");
            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
            Assert.AreEqual(5f, model.LastRaiseHour, 0.0001f);

            model.Raise(ThreatPosture.Wary, 9f, "same");
            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
            Assert.AreEqual(9f, model.LastRaiseHour, 0.0001f);

            model.Raise(ThreatPosture.Alert, 10f, "spotted");
            Assert.AreEqual(ThreatPosture.Alert, model.Posture);
            Assert.AreEqual(10f, model.LastRaiseHour, 0.0001f);
        }

        [Test]
        public void SameLevelRaiseExtendsWaryToTwoHoursAfterTheSecondRaise()
        {
            var model = new ThreatPostureModel();
            model.Raise(ThreatPosture.Wary, 0f, "first spot");
            model.Raise(ThreatPosture.Wary, 1f, "second spot");

            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
            Assert.AreEqual(1f, model.LastRaiseHour, 0.0001f);
            Assert.AreEqual("second spot", model.Reason);

            model.Tick(2f);
            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
            model.Tick(2.99f);
            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
            model.Tick(3f);
            Assert.AreEqual(ThreatPosture.Calm, model.Posture);
        }

        [Test]
        public void ReRaiseAlertHoldsAlert()
        {
            var model = new ThreatPostureModel();
            model.Raise(ThreatPosture.Alert, 0f, "first spot");
            model.Raise(ThreatPosture.Alert, 0.5f, "second spot");

            Assert.AreEqual(ThreatPosture.Alert, model.Posture);
            Assert.AreEqual(0.5f, model.LastRaiseHour, 0.0001f);

            model.Tick(1f);
            Assert.AreEqual(ThreatPosture.Alert, model.Posture);
            model.Tick(1.49f);
            Assert.AreEqual(ThreatPosture.Alert, model.Posture);
            model.Tick(1.5f);
            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
        }

        [Test]
        public void LowerRaiseWhileAlertNeitherLowersNorRefreshes()
        {
            var model = new ThreatPostureModel();
            model.Raise(ThreatPosture.Alert, 0f, "alert");
            model.Raise(ThreatPosture.Wary, 5f, "wary");

            Assert.AreEqual(ThreatPosture.Alert, model.Posture);
            Assert.AreEqual(0f, model.LastRaiseHour, 0.0001f);
            Assert.AreEqual("alert", model.Reason);

            model.Tick(1f);
            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
            model.Tick(2f);
            Assert.AreEqual(ThreatPosture.Calm, model.Posture);
        }

        [Test]
        public void AlertDecaysToWaryAfterOneHour()
        {
            var model = new ThreatPostureModel();
            model.Raise(ThreatPosture.Alert, 0f, "spotted");
            model.Tick(0.99f);
            Assert.AreEqual(ThreatPosture.Alert, model.Posture);
            model.Tick(1f);
            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
        }

        [Test]
        public void WaryDecaysToCalmAfterTwoHours()
        {
            var model = new ThreatPostureModel();
            model.Raise(ThreatPosture.Wary, 0f, "noise");
            model.Tick(1.99f);
            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
            model.Tick(2f);
            Assert.AreEqual(ThreatPosture.Calm, model.Posture);
        }

        [Test]
        public void AlertReachesCalmTwoHoursAfterTheRaise()
        {
            var model = new ThreatPostureModel();
            model.Raise(ThreatPosture.Alert, 0f, "spotted");
            model.Tick(1f);
            Assert.AreEqual(ThreatPosture.Wary, model.Posture);
            model.Tick(2f);
            Assert.AreEqual(ThreatPosture.Calm, model.Posture);
        }

        [Test]
        public void WaryStepsThePriorityTable()
        {
            Assert.AreEqual(3, ThreatPostureModel.EffectivePriorityFor(
                ThreatPosture.Wary, JobColumns.Construct, 2, false));
            Assert.AreEqual(4, ThreatPostureModel.EffectivePriorityFor(
                ThreatPosture.Wary, JobColumns.Construct, 4, false));
            Assert.AreEqual(2, ThreatPostureModel.EffectivePriorityFor(
                ThreatPosture.Wary, JobColumns.Guard, 3, false));
            Assert.AreEqual(2, ThreatPostureModel.EffectivePriorityFor(
                ThreatPosture.Wary, JobColumns.Guard, 2, false));
            Assert.AreEqual(1, ThreatPostureModel.EffectivePriorityFor(
                ThreatPosture.Wary, JobColumns.Guard, 1, true));
            Assert.AreEqual(0, ThreatPostureModel.EffectivePriorityFor(
                ThreatPosture.Wary, JobColumns.Haul, 0, false));
            Assert.AreEqual(4, ThreatPostureModel.EffectivePriorityFor(
                ThreatPosture.Wary, JobColumns.Scavenge, 4, false));
        }

        [Test]
        public void AlertPausesEveryColumnExceptGuardAndMedic()
        {
            for (var column = 0; column < JobColumns.Count; column++)
            {
                var id = JobColumns.IdAt(column);
                var expected = id != JobColumns.Guard && id != JobColumns.Medic;
                Assert.AreEqual(expected, ThreatPostureModel.IsPausedFor(ThreatPosture.Alert, id), id);
                Assert.IsFalse(ThreatPostureModel.IsPausedFor(ThreatPosture.Calm, id), id);
                Assert.IsFalse(ThreatPostureModel.IsPausedFor(ThreatPosture.Wary, id), id);
            }
        }

        [Test]
        public void AlertPostureChangeKeepsPausedClaimsWithoutInterrupting()
        {
            var fixture = PausedClaims(out var buildHandler, out var guardHandler);
            var changes = new List<long>();
            fixture.Board.ClaimChanged += (workerId, _) => changes.Add(workerId);

            fixture.Board.RaisePosture(ThreatPosture.Alert, 5f, "spotted");

            Assert.AreEqual(ThreatPosture.Alert, fixture.Board.Posture);
            Assert.AreEqual(0, buildHandler.Interrupted);
            Assert.AreEqual(0, guardHandler.Interrupted);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(fixture.Board, fixture.Build));
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(fixture.Board, fixture.Guard));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.Builder.WorkerId, out var buildClaim));
            Assert.AreEqual(fixture.Build, buildClaim.Id);
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.GuardWorker.WorkerId, out var guardClaim));
            Assert.AreEqual(fixture.Guard, guardClaim.Id);
            Assert.AreEqual(0, changes.Count, "Alert raises no ClaimChanged: nothing is released");
        }

        [Test]
        public void RunSchedulerWithAlertContextKeepsPausedClaims()
        {
            var fixture = PausedClaims(out var buildHandler, out var guardHandler);
            var roster = JobsTestKit.Roster(fixture.Builder, fixture.GuardWorker);

            fixture.Board.RunScheduler(roster, JobsTestKit.Context(posture: ThreatPosture.Alert), 4);

            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(fixture.Board, fixture.Build));
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(fixture.Board, fixture.Guard));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.GuardWorker.WorkerId, out _));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.Builder.WorkerId, out _));
            Assert.AreEqual(0, buildHandler.Interrupted);
            Assert.AreEqual(0, guardHandler.Interrupted);
        }

        private static PausedFixture PausedClaims(out FakeHandler buildHandler, out FakeHandler guardHandler)
        {
            buildHandler = new FakeHandler();
            guardHandler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("build", buildHandler);
            board.RegisterHandler("guard", guardHandler);
            var builder = new FakeWorker(1L, "builder");
            var guard = new FakeWorker(2L, "guard");
            JobsTestKit.PlayerPriority(board, builder, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, guard, JobColumns.GuardIndex, 2);
            var build = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            var guardJob = board.Post(JobsTestKit.Spec("guard", JobColumns.Guard, 3f, 0f));

            Assert.IsTrue(board.TryClaimNext(builder, JobsTestKit.Context(), out _));
            Assert.IsTrue(board.TryClaimNext(guard, JobsTestKit.Context(), out _));
            return new PausedFixture(board, builder, guard, build, guardJob);
        }

        private sealed class PausedFixture
        {
            public PausedFixture(
                JobBoard board,
                FakeWorker builder,
                FakeWorker guardWorker,
                JobId build,
                JobId guard)
            {
                Board = board;
                Builder = builder;
                GuardWorker = guardWorker;
                Build = build;
                Guard = guard;
            }

            public JobBoard Board { get; }

            public FakeWorker Builder { get; }

            public FakeWorker GuardWorker { get; }

            public JobId Build { get; }

            public JobId Guard { get; }
        }
    }
}
