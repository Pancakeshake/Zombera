// The tunable labour XP rate: default 160, the diminishing curve, and the board override.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class LabourXpRateTests
    {
        [Test]
        public void DefaultRateIsOneHundredSixtyPerGameHour()
        {
            Assert.AreEqual(160f, XpLedger.DefaultXpPerGameHour, 0.0001f);
            Assert.AreEqual(160f, new XpLedger().XpPerGameHour, 0.0001f);
        }

        [Test]
        public void DefaultLedgerPaysTheDiminishingCurve()
        {
            var ledger = new XpLedger();
            var expected = new[]
            {
                160f, 160f, 160f, 160f, 160f, 160f, 160f, 160f, 160f, 160f, 160f, 160f,
                80f, 80f, 80f, 80f, 40f
            };
            for (var tick = 0; tick < expected.Length; tick++)
            {
                Assert.AreEqual(expected[tick], ledger.Award(1L, 7L, 1f, 60f), 0.0001f);
            }
        }

        [Test]
        public void BoardOverridePaysThatRateForOneHour()
        {
            var harness = CreateHarness();
            harness.Board.LabourXpPerGameHour = 40f;

            harness.Board.AdvanceWork(60f, JobsTestKit.Roster(harness.Worker));

            Assert.AreEqual(1, harness.Awards.Count);
            Assert.AreEqual(40f, harness.Awards[0], 0.0001f);
        }

        [Test]
        public void NegativeAndNanRatesReadZeroAndPayNothing()
        {
            var harness = CreateHarness();
            harness.Board.LabourXpPerGameHour = -5f;
            Assert.AreEqual(0f, harness.Board.LabourXpPerGameHour, 0.0001f);
            harness.Board.LabourXpPerGameHour = float.NaN;
            Assert.AreEqual(0f, harness.Board.LabourXpPerGameHour, 0.0001f);

            harness.Board.AdvanceWork(60f, JobsTestKit.Roster(harness.Worker));

            Assert.AreEqual(0, harness.Awards.Count);
        }

        private static Harness CreateHarness()
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            var worker = new FakeWorker(1L, "a").WithLevel("engineering", 1);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            var awards = new List<float>();
            board.XpAwarded += (workerId, skillKey, xp) => awards.Add(xp);
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            worker.IsAtWorkPoint = true;
            return new Harness(board, worker, awards);
        }

        private sealed class Harness
        {
            public Harness(JobBoard board, FakeWorker worker, List<float> awards)
            {
                Board = board;
                Worker = worker;
                Awards = awards;
            }

            public JobBoard Board { get; }

            public FakeWorker Worker { get; }

            public List<float> Awards { get; }
        }
    }
}
