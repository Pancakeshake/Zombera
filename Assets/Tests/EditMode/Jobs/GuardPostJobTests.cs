// Guard posts: opposite-side second worker, never completes, post survives an interrupt, investigate
// clamping/retarget/expiry, facing for the host, and no automatic priority 1.
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.Tests.Jobs
{
    public sealed class GuardPostJobTests
    {
        [Test]
        public void SecondWorkerStandsOnTheOppositeSideOfTheRadius()
        {
            var fixture = GuardSetup(maxWorkers: 2, radius: 4f, facing: 0f);

            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.First, JobsTestKit.Context(), out var first));
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.Second, JobsTestKit.Context(), out var second));

            Assert.AreEqual(fixture.Post.Point.X, first.WorkPoint.X, 0.001f);
            Assert.AreEqual(fixture.Post.Point.Z, first.WorkPoint.Z, 0.001f);
            Assert.AreEqual(fixture.Post.Point.X, second.WorkPoint.X, 0.001f);
            Assert.AreEqual(fixture.Post.Point.Z - fixture.Post.Radius, second.WorkPoint.Z, 0.001f);
            Assert.AreEqual(fixture.Post.Radius, Distance(fixture.Post.Point, second.WorkPoint), 0.001f);

            Assert.IsTrue(fixture.Guards.TryGetFacing(fixture.First.WorkerId, out var firstYaw));
            Assert.IsTrue(fixture.Guards.TryGetFacing(fixture.Second.WorkerId, out var secondYaw));
            Assert.AreEqual(0f, firstYaw, 0.001f);
            Assert.AreEqual(180f, secondYaw, 0.001f);
        }

        [Test]
        public void GuardJobNeverCompletesAndKeepsZeroProgress()
        {
            var fixture = GuardSetup();
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.First, JobsTestKit.Context(), out _));
            fixture.First.IsAtWorkPoint = true;

            fixture.Board.AdvanceWork(600f, JobsTestKit.Roster(fixture.First));

            Assert.IsTrue(fixture.Board.TryGetJob(fixture.Job, out var view));
            Assert.AreEqual(JobState.Reserved, view.State);
            Assert.AreEqual(0f, view.Progress01, 0.0001f);
            Assert.AreEqual(1, fixture.Board.ActiveJobCount);
        }

        [Test]
        public void InterruptKeepsThePostAndReClaimReturnsToIt()
        {
            var fixture = GuardSetup(radius: 3f, facing: 45f);
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.First, JobsTestKit.Context(), out _));

            Assert.IsTrue(fixture.Board.Release(fixture.First.WorkerId, InterruptReason.Encounter));
            Assert.IsFalse(fixture.Board.TryGetClaim(fixture.First.WorkerId, out _));
            Assert.AreEqual(1, fixture.Board.Posts.PostCount);
            Assert.IsTrue(fixture.Board.TryGetJob(fixture.Job, out _));

            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.First, JobsTestKit.Context(), out var reClaim));
            Assert.AreEqual(fixture.Job, reClaim.Id);
            Assert.AreEqual(fixture.Post.Point.X, reClaim.WorkPoint.X, 0.001f);
            Assert.AreEqual(fixture.Post.Point.Z, reClaim.WorkPoint.Z, 0.001f);
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(fixture.Board, fixture.Job));
        }

        [Test]
        public void InvestigateClampsToTheRadiusRetargetsThenExpiresBackToThePost()
        {
            var fixture = GuardSetup(radius: 3f, facing: 0f);
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.First, JobsTestKit.Context(), out _));
            fixture.First.IsAtWorkPoint = true;

            Assert.IsTrue(fixture.Board.ReportSpotted(
                AwarenessKind.Suspicious, fixture.First.WorkerId, new JobVec2(20f, 0f), 5f));
            Assert.IsTrue(fixture.Guards.TryGetInvestigatePoint(fixture.First.WorkerId, out var investigate));
            Assert.AreEqual(3f, Distance(fixture.Post.Point, investigate), 0.001f);

            fixture.Board.AdvanceWork(1f, JobsTestKit.Roster(fixture.First));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.First.WorkerId, out var investigating));
            Assert.AreEqual(investigate.X, investigating.WorkPoint.X, 0.001f);
            Assert.AreEqual(investigate.Z, investigating.WorkPoint.Z, 0.001f);
            Assert.IsTrue(fixture.Guards.TryGetFacing(fixture.First.WorkerId, out var yaw));
            Assert.AreEqual(90f, yaw, 0.001f);

            fixture.Board.AdvanceWork(16f, JobsTestKit.Roster(fixture.First));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.First.WorkerId, out var home));
            Assert.AreEqual(fixture.Post.Point.X, home.WorkPoint.X, 0.001f);
            Assert.AreEqual(fixture.Post.Point.Z, home.WorkPoint.Z, 0.001f);
            Assert.IsFalse(fixture.Guards.TryGetInvestigatePoint(fixture.First.WorkerId, out _));
        }

        [Test]
        public void NoReactionProducesAnAutomaticPriorityOne()
        {
            var fixture = GuardSetup();
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.First, JobsTestKit.Context(), out _));
            var profile = JobsTestKit.Profile(fixture.Board, fixture.First);

            fixture.Board.ReportNoise(1f, "crate");
            fixture.Board.ReportSpotted(AwarenessKind.Alerted, fixture.First.WorkerId, new JobVec2(12f, 0f), 2f);

            for (var column = 0; column < JobColumns.Count; column++)
            {
                Assert.AreNotEqual(1, profile.Priorities[column], "column " + column);
            }

            Assert.AreEqual(2, profile.Priorities[JobColumns.GuardIndex]);
            Assert.GreaterOrEqual(
                ThreatPostureModel.EffectivePriorityFor(ThreatPosture.Alert, JobColumns.Guard, 2, false), 2);
            Assert.GreaterOrEqual(
                ThreatPostureModel.EffectivePriorityFor(ThreatPosture.Wary, JobColumns.Guard, 2, false), 2);
        }

        private static float Distance(JobVec2 from, JobVec2 to) => from.Distance(to);

        private static GuardScenario GuardSetup(
            int maxWorkers = 1,
            float radius = 3f,
            float facing = 0f)
        {
            var board = new JobBoard();
            var guards = new GuardJobHandler();
            board.RegisterHandler(JobColumns.Guard, guards);
            GuardPost.TryCreate(11L, 10f, 0f, radius, facing, maxWorkers, out var post);
            var job = board.AddGuardPost(post);
            var first = new FakeWorker(1L, "first");
            var second = new FakeWorker(2L, "second");
            JobsTestKit.PlayerPriority(board, first, JobColumns.GuardIndex, 2);
            JobsTestKit.PlayerPriority(board, second, JobColumns.GuardIndex, 2);
            return new GuardScenario(board, guards, post, job, first, second);
        }

        private sealed class GuardScenario
        {
            public GuardScenario(
                JobBoard board,
                GuardJobHandler guards,
                GuardPost post,
                JobId job,
                FakeWorker first,
                FakeWorker second)
            {
                Board = board;
                Guards = guards;
                Post = post;
                Job = job;
                First = first;
                Second = second;
            }

            public JobBoard Board { get; }

            public GuardJobHandler Guards { get; }

            public GuardPost Post { get; }

            public JobId Job { get; }

            public FakeWorker First { get; }

            public FakeWorker Second { get; }
        }
    }
}
