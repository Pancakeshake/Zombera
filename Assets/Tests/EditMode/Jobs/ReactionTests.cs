// Reaction seam: Suspicious routes a guard to a clamped investigate point, Alerted raises Alert and
// pauses non-guard jobs while keeping every claim (Guard and Medic keep working), decay is one/two
// hours, and a clock jump does not itself decay the posture. Nothing here can produce a priority 1.
using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Jobs.Handlers;

namespace Zombera.Tests.Jobs
{
    public sealed class ReactionTests
    {
        [Test]
        public void SuspiciousRoutesTheGuardToTheClampedInvestigatePoint()
        {
            var fixture = ReactionSetup();
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.GuardWorker, JobsTestKit.Context(), out _));
            var spotted = default(AwarenessKind);
            fixture.Board.SquadThreatSpotted += (kind, _, _, _) => spotted = kind;

            Assert.IsTrue(fixture.Board.ReportSpotted(
                AwarenessKind.Suspicious, fixture.GuardWorker.WorkerId, new JobVec2(20f, 0f), 5f, "movement"));
            Assert.AreEqual(AwarenessKind.Suspicious, spotted);
            Assert.IsTrue(fixture.Guards.TryGetInvestigatePoint(fixture.GuardWorker.WorkerId, out var point));
            Assert.AreEqual(3f, fixture.Post.Point.Distance(point), 0.001f);

            fixture.GuardWorker.IsAtWorkPoint = true;
            fixture.Board.AdvanceWork(1f, JobsTestKit.Roster(fixture.GuardWorker));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.GuardWorker.WorkerId, out var claim));
            Assert.AreEqual(point.X, claim.WorkPoint.X, 0.001f);
            Assert.AreEqual(point.Z, claim.WorkPoint.Z, 0.001f);
        }

        [Test]
        public void AlertedRaisesAlertPausesOthersAndKeepsGuardAndMedicWorking()
        {
            var fixture = ReactionSetup();
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.Builder, JobsTestKit.Context(), out _));
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.Medic, JobsTestKit.Context(), out _));
            Assert.IsTrue(fixture.Board.TryClaimNext(fixture.GuardWorker, JobsTestKit.Context(), out _));
            var raised = ThreatPosture.Calm;
            fixture.Board.SquadThreatSpotted += (_, _, _, posture) => raised = posture;

            Assert.IsTrue(fixture.Board.ReportSpotted(
                AwarenessKind.Alerted, fixture.GuardWorker.WorkerId, new JobVec2(12f, 0f), 5f, "hostile"));

            Assert.AreEqual(ThreatPosture.Alert, fixture.Board.Posture);
            Assert.AreEqual(ThreatPosture.Alert, raised);
            Assert.AreEqual("hostile", fixture.Board.PostureReason);
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.GuardWorker.WorkerId, out _));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.Medic.WorkerId, out _));
            Assert.IsTrue(fixture.Board.TryGetClaim(fixture.Builder.WorkerId, out var buildClaim));
            Assert.AreEqual(fixture.BuildJob, buildClaim.Id, "keep claims: Alert does not release the build claim");
            Assert.AreEqual(JobState.Reserved, JobsTestKit.StateOf(fixture.Board, fixture.BuildJob));

            var profile = JobsTestKit.Profile(fixture.Board, fixture.GuardWorker);
            for (var column = 0; column < JobColumns.Count; column++)
            {
                Assert.AreNotEqual(1, profile.Priorities[column]);
            }
        }

        [Test]
        public void AlertDecaysToWaryAfterOneHourAndWaryToCalmAfterTwo()
        {
            var board = new JobBoard();
            board.RaisePosture(ThreatPosture.Alert, 0f, "hostile");

            board.TickPosture(0.99f);
            Assert.AreEqual(ThreatPosture.Alert, board.Posture);
            board.TickPosture(1f);
            Assert.AreEqual(ThreatPosture.Wary, board.Posture);
            board.TickPosture(1.99f);
            Assert.AreEqual(ThreatPosture.Wary, board.Posture);
            board.TickPosture(2f);
            Assert.AreEqual(ThreatPosture.Calm, board.Posture);
        }

        [Test]
        public void ClockJumpDoesNotFastForwardDecay()
        {
            var board = new JobBoard();
            var worker = new FakeWorker(1L, "a");
            board.RaisePosture(ThreatPosture.Alert, 0f, "hostile");

            board.OnClockJumped(5f, JobsTestKit.Roster(worker));

            Assert.AreEqual(ThreatPosture.Alert, board.Posture);
            Assert.AreEqual(0f, board.PostureLastRaiseHour, 0.0001f);
        }

        [Test]
        public void NoiseNearTheSquadRaisesWaryOnly()
        {
            var board = new JobBoard();

            Assert.IsTrue(board.ReportNoise(3f, "a crate falls"));
            Assert.AreEqual(ThreatPosture.Wary, board.Posture);
            Assert.AreEqual("a crate falls", board.PostureReason);

            Assert.IsFalse(board.ReportNoise(4f, "again"));
            Assert.AreEqual(ThreatPosture.Wary, board.Posture);
        }

        private static ReactionScenario ReactionSetup()
        {
            var board = new JobBoard();
            var guards = new GuardJobHandler();
            board.RegisterHandler(JobColumns.Guard, guards);
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("treat", new FakeHandler());
            GuardPost.TryCreate(31L, 10f, 0f, 3f, 0f, 1, out var post);
            board.AddGuardPost(post);

            var guard = new FakeWorker(1L, "guard");
            var builder = new FakeWorker(2L, "builder");
            var medic = new FakeWorker(3L, "medic");
            JobsTestKit.PlayerPriority(board, guard, JobColumns.GuardIndex, 2);
            JobsTestKit.PlayerPriority(board, builder, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, medic, JobColumns.MedicIndex, 2);
            var build = board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 30f, 0f));
            board.Post(JobsTestKit.Spec("treat", JobColumns.Medic, 40f, 0f));
            return new ReactionScenario(board, guards, post, guard, builder, medic, build);
        }

        private sealed class ReactionScenario
        {
            public ReactionScenario(
                JobBoard board,
                GuardJobHandler guards,
                GuardPost post,
                FakeWorker guardWorker,
                FakeWorker builder,
                FakeWorker medic,
                JobId buildJob)
            {
                Board = board;
                Guards = guards;
                Post = post;
                GuardWorker = guardWorker;
                Builder = builder;
                Medic = medic;
                BuildJob = buildJob;
            }

            public JobBoard Board { get; }

            public GuardJobHandler Guards { get; }

            public GuardPost Post { get; }

            public FakeWorker GuardWorker { get; }

            public FakeWorker Builder { get; }

            public FakeWorker Medic { get; }

            public JobId BuildJob { get; }
        }
    }
}
