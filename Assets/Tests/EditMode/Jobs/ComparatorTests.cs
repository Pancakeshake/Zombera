// The exact comparator: priority band, straight-line top-4 prefilter, travel, skill, oldest id.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class ComparatorTests
    {
        [Test]
        public void PriorityBandBeatsDistance()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 3);

            var build = board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 40f, 0f));
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 5f, 0f));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(build, claim.Id);
        }

        [Test]
        public void TravelMetersBeatSkill()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("loot", new FakeHandler());
            var worker = new FakeWorker(1L, "a")
                .WithLevel("engineering", 5)
                .WithLevel("scavenging", 90);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ScavengeIndex, 2);

            var near = board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 10f, 0f));
            board.Post(JobsTestKit.Spec("loot", JobColumns.Scavenge, 20f, 0f));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(near, claim.Id);
        }

        [Test]
        public void SkillBeatsJobId()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("loot", new FakeHandler());
            var worker = new FakeWorker(1L, "a")
                .WithLevel("engineering", 5)
                .WithLevel("scavenging", 90);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ScavengeIndex, 2);

            board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 10f, 0f));
            var skilled = board.Post(JobsTestKit.Spec("loot", JobColumns.Scavenge, 10f, 0f));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(skilled, claim.Id);
        }

        [Test]
        public void OldestJobIdBreaksTheFinalTie()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);

            var oldest = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 10f, 0f));
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 10f, 0f));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(oldest, claim.Id);
        }

        [Test]
        public void OffColumnIsExcluded()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));

            Assert.IsFalse(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
        }

        [Test]
        public void CanUseColumnFalseIsExcluded()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a").CloseColumn(JobColumns.Haul);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));

            Assert.IsFalse(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
        }

        [Test]
        public void HandlerCanStartFalseIsExcluded()
        {
            var board = new JobBoard();
            var handler = new FakeHandler { CanStartResult = false };
            board.RegisterHandler("haul", handler);
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));

            Assert.IsFalse(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
        }

        [Test]
        public void UnreachableJobIsSkipped()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            var travel = new FakeTravelCost
            {
                Map = to => to.X < 15f
                    ? TravelEstimate.Unreachable
                    : new TravelEstimate(30f, 20f, true)
            };
            board.TravelCost = travel;

            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 10f, 0f));
            var reachable = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 100f, 0f));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(reachable, claim.Id);
        }

        [Test]
        public void StraightLinePrefilterKeepsTheFourNearestInTheBand()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            var travel = new FakeTravelCost
            {
                Map = to => new TravelEstimate(to.X >= 100f ? 1f : 10f, 10f, true)
            };
            board.TravelCost = travel;

            var nearest = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 1f, 0f));
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 2f, 0f));
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 3f, 0f));
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 4f, 0f));
            var farButShortPath = board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 100f, 0f));

            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(nearest, claim.Id);
            Assert.AreNotEqual(farButShortPath, claim.Id);
        }

        [Test]
        public void Plan14MaraTakesTheFenceRepair()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("repair", new FakeHandler());
            board.RegisterHandler("haul", new FakeHandler());
            var mara = MaraFixture(board);

            board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 40f, 0f));
            var repair = board.Post(JobsTestKit.Spec("repair", JobColumns.Repair, 12f, 0f));
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 5f, 0f));

            Assert.IsTrue(board.TryClaimNext(mara, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(repair, claim.Id);
        }

        [Test]
        public void Plan14BlockedRepairPathPicksTheWallBuild()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            board.RegisterHandler("repair", new FakeHandler());
            board.RegisterHandler("haul", new FakeHandler());
            var mara = MaraFixture(board);
            board.TravelCost = new FakeTravelCost
            {
                Map = to => new TravelEstimate(to.X == 12f ? 55f : to.X, to.X, true)
            };

            var build = board.Post(JobsTestKit.Spec("build", JobColumns.Construct, 40f, 0f));
            board.Post(JobsTestKit.Spec("repair", JobColumns.Repair, 12f, 0f));
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul, 5f, 0f));

            Assert.IsTrue(board.TryClaimNext(mara, JobsTestKit.Context(), out var claim));
            Assert.AreEqual(build, claim.Id);
        }

        // PLAN 14 Mara row: Construct 2, Repair 2, Haul 3 (engineering 40, strength 12).
        private static FakeWorker MaraFixture(JobBoard board)
        {
            var mara = new FakeWorker(2L, "mara")
                .WithLevel("engineering", 40)
                .WithLevel("strength", 12);
            JobsTestKit.PlayerPriority(board, mara, JobColumns.ConstructIndex, 2);
            JobsTestKit.PlayerPriority(board, mara, JobColumns.RepairIndex, 2);
            JobsTestKit.PlayerPriority(board, mara, JobColumns.HaulIndex, 3);
            return mara;
        }
    }
}
