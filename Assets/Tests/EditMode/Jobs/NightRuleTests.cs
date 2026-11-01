// Night rule: outdoor jobs are deferred alone, allowed with a 15 m buddy or a lit spot, exempt for
// guard/patrol/indoor work, and re-checked when a handler retargets.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class NightRuleTests
    {
        [Test]
        public void OutdoorJobAloneAtNightIsDeferredAndStaysPosted()
        {
            var board = BoardFor(out var worker);
            var outdoor = OutdoorBuild();
            var id = board.Post(outdoor);

            Assert.IsFalse(board.TryClaimNext(worker, JobsTestKit.Context(isNight: true), out _));
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, id));
            Assert.IsFalse(board.TryGetClaim(worker.WorkerId, out _));
        }

        [Test]
        public void BuddyWithin15mAllowsTheOutdoorNightClaim()
        {
            Assert.IsTrue(TryNightClaimWithBuddy(15f));
        }

        [Test]
        public void BuddyAt16mDoesNotAllowTheOutdoorNightClaim()
        {
            Assert.IsFalse(TryNightClaimWithBuddy(16f));
        }

        [Test]
        public void LitSpotAllowsAnOutdoorNightClaim()
        {
            var board = BoardFor(out var worker);
            board.LightQuery = new FakeLight { Lit = true };
            board.Post(OutdoorBuild());

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(isNight: true), out _));
        }

        [Test]
        public void GuardPatrolAndIndoorJobsAreExempt()
        {
            Assert.IsTrue(ClaimsAtNight("guard", JobColumns.Guard, outdoor: true));
            Assert.IsTrue(ClaimsAtNight("patrol", JobColumns.Patrol, outdoor: true));
            Assert.IsTrue(ClaimsAtNight("build", JobColumns.Construct, outdoor: false));
        }

        [Test]
        public void NightRuleIsRecheckedWhenAHandlerRetargets()
        {
            var board = new JobBoard();
            var handler = new FakeHandler { Result = WorkResult.Retarget };
            board.RegisterHandler("build", handler);
            var worker = new FakeWorker(1L, "builder");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var id = board.Post(OutdoorBuild());

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            worker.IsAtWorkPoint = true;

            board.AdvanceWork(1f, JobsTestKit.Roster(worker), JobsTestKit.Context(isNight: true));

            Assert.IsFalse(board.TryGetClaim(worker.WorkerId, out _));
            Assert.AreEqual(1, handler.Interrupted);
            Assert.AreEqual(InterruptReason.NightDefer, handler.LastReason);
            Assert.AreEqual(JobState.Posted, JobsTestKit.StateOf(board, id));
            Assert.AreEqual(1, board.ActiveJobCount);
        }

        private static bool TryNightClaimWithBuddy(float buddyDistance)
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "builder");
            var buddy = new FakeWorker(2L, "buddy");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, buddy, JobColumns.HaulIndex, 2);

            buddy.Position = new JobVec2(buddyDistance, 0f);
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, buddyDistance, 0f));
            Assert.IsTrue(board.TryClaimNext(buddy, JobsTestKit.Context(), out _));

            board.Post(OutdoorBuild());
            return board.TryClaimNext(worker, JobsTestKit.Context(isNight: true), out _);
        }

        private static bool ClaimsAtNight(string typeId, string columnId, bool outdoor)
        {
            var board = BoardFor(out var worker);
            var spec = JobsTestKit.Spec(typeId, columnId);
            spec.Outdoor = outdoor;
            spec.Repeat = true;
            spec.WorkAmount = 0f;
            board.Post(spec);
            return board.TryClaimNext(worker, JobsTestKit.Context(isNight: true), out _);
        }

        private static JobBoard BoardFor(out FakeWorker worker)
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("guard", new FakeHandler());
            board.RegisterHandler("patrol", new FakeHandler());
            worker = new FakeWorker(1L, "worker");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.GuardIndex, 2);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.PatrolIndex, 2);
            return board;
        }

        private static JobSpec OutdoorBuild()
        {
            var spec = JobsTestKit.Spec("build", JobColumns.Construct);
            spec.Outdoor = true;
            return spec;
        }
    }
}
