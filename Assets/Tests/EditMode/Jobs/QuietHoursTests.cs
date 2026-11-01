// Quiet hours: Loud jobs are deferred at night or while Wary when the toggle is on, but a job that
// already started is not stopped mid-tick (only Alert releases it).
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class QuietHoursTests
    {
        [Test]
        public void LoudJobIsDeferredAtNightAndWhileWary()
        {
            var night = LoudBoard(out var nightWorker);
            Assert.IsFalse(night.TryClaimNext(
                nightWorker, JobsTestKit.Context(isNight: true, quietHours: true), out _));

            var wary = LoudBoard(out var waryWorker);
            Assert.IsFalse(wary.TryClaimNext(
                waryWorker,
                JobsTestKit.Context(posture: ThreatPosture.Wary, quietHours: true),
                out _));

            var calmDay = LoudBoard(out var dayWorker);
            Assert.IsTrue(calmDay.TryClaimNext(
                dayWorker, JobsTestKit.Context(quietHours: true), out _));
        }

        [Test]
        public void QuietHoursDoNotStopAStartedJobMidTick()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "hauler");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            var loud = JobsTestKit.Spec("haul", JobColumns.Haul);
            loud.Noise = NoiseClass.Loud;
            var id = board.Post(loud);
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(quietHours: true), out _));
            worker.IsAtWorkPoint = true;
            board.AdvanceWork(10f, JobsTestKit.Roster(worker), JobsTestKit.Context(quietHours: true));
            var progress = JobsTestKit.ProgressOf(board, id);

            board.QuietHours = true;
            board.AdvanceWork(
                10f,
                JobsTestKit.Roster(worker),
                JobsTestKit.Context(isNight: true, quietHours: true));

            Assert.IsTrue(board.TryGetClaim(worker.WorkerId, out var claim));
            Assert.AreEqual(id, claim.Id);
            Assert.Greater(JobsTestKit.ProgressOf(board, id), progress);
        }

        private static JobBoard LoudBoard(out FakeWorker worker)
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            worker = new FakeWorker(1L, "hauler");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            var loud = JobsTestKit.Spec("haul", JobColumns.Haul);
            loud.Noise = NoiseClass.Loud;
            board.Post(loud);
            return board;
        }
    }
}
