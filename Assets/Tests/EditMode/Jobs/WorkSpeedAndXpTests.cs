// The one speed formula (skill ease and fatigue ramp) and the anti-farm XP ledger.
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class WorkSpeedAndXpTests
    {
        [Test]
        public void LevelOneIsBaseSpeed()
        {
            Assert.AreEqual(60f, WorkSpeed.DtWork(60f, 1, 0f, null, 1f), 0.0001f);
            Assert.AreEqual(1f, 1f + DefaultSkillCurve.Instance.Eased(1), 0.0001f);
        }

        [Test]
        public void LevelHundredIsDoubleSpeed()
        {
            Assert.AreEqual(120f, WorkSpeed.DtWork(60f, 100, 0f, null, 1f), 0.0001f);
        }

        [Test]
        public void LevelFiftyUsesTheEasedCurve()
        {
            Assert.AreEqual(0.661f, DefaultSkillCurve.Instance.Eased(50), 0.002f);
            Assert.AreEqual(60f * (1f + DefaultSkillCurve.Instance.Eased(50)),
                WorkSpeed.DtWork(60f, 50, 0f, null, 1f), 0.02f);
        }

        [Test]
        public void FatigueRampAtKneeMiddleAndFull()
        {
            Assert.AreEqual(1f, FatigueModel.NeedsMultiplier(0.3f), 0.0001f);
            Assert.AreEqual(0.8f, FatigueModel.NeedsMultiplier(0.65f), 0.0001f);
            Assert.AreEqual(0.6f, FatigueModel.NeedsMultiplier(1f), 0.0001f);
            Assert.AreEqual(48f, WorkSpeed.DtWork(60f, 1, 0.65f, null, 1f), 0.0001f);
        }

        [Test]
        public void BodyMultiplierOneLeavesProgressUnchanged()
        {
            Assert.AreEqual(60f / JobsTestKit.LongWork, ProgressAfterOneHour(1f), 0.000001f);
        }

        [Test]
        public void HalfBodyMultiplierHalvesProgressPerGameMinute()
        {
            var full = ProgressAfterOneHour(1f);
            Assert.AreEqual(full * 0.5f, ProgressAfterOneHour(0.5f), 0.000001f);
        }

        [Test]
        public void ZeroBodyMultiplierMakesNoProgressAndDoesNotThrow()
        {
            var progress = -1f;
            Assert.DoesNotThrow(() => progress = ProgressAfterOneHour(0f));
            Assert.AreEqual(0f, progress, 0.000001f);
        }

        [Test]
        public void InvalidBodyMultipliersCountAsOne()
        {
            Assert.AreEqual(60f, WorkSpeed.DtWork(60f, 1, 0f, null, float.NaN), 0.0001f);
            Assert.AreEqual(60f, WorkSpeed.DtWork(60f, 1, 0f, null, float.PositiveInfinity), 0.0001f);
            Assert.AreEqual(60f, WorkSpeed.DtWork(60f, 1, 0f, null, float.NegativeInfinity), 0.0001f);
            Assert.AreEqual(60f, WorkSpeed.DtWork(60f, 1, 0f, null, -2f), 0.0001f);
        }

        [Test]
        public void XpIsTenPerGameHourAtBaseSpeed()
        {
            var harness = XpHarness();
            harness.Worker.IsAtWorkPoint = true;

            harness.Board.AdvanceWork(60f, JobsTestKit.Roster(harness.Worker));

            Assert.AreEqual(1, harness.Awards.Count);
            Assert.AreEqual(XpLedger.DefaultXpPerGameHour, harness.Awards[0], 0.0001f);
            Assert.AreEqual(1, harness.Skills.Count);
            Assert.AreEqual("engineering", harness.Skills[0]);
        }

        [Test]
        public void BlockedTickAwardsNoXp()
        {
            var harness = XpHarness();
            harness.Worker.IsAtWorkPoint = true;
            harness.Handler.Result = WorkResult.Blocked;

            harness.Board.AdvanceWork(60f, JobsTestKit.Roster(harness.Worker));

            Assert.AreEqual(0, harness.Awards.Count);
            Assert.AreEqual(0f, JobsTestKit.ProgressOf(harness.Board, harness.Id), 0.0001f);
        }

        [Test]
        public void DiminishingReturnsHalveAfterFourHoursAndQuarterAfterEight()
        {
            var ledger = new XpLedger(10f);
            ledger.DiminishAfterHours = 4f;
            ledger.DiminishHardAfterHours = 8f;
            var xp = new float[9];
            for (var tick = 0; tick < xp.Length; tick++)
            {
                xp[tick] = ledger.Award(1L, 7L, 1f, 60f);
            }

            Assert.AreEqual(10f, xp[0], 0.0001f);
            Assert.AreEqual(10f, xp[3], 0.0001f);
            Assert.AreEqual(5f, xp[4], 0.0001f);
            Assert.AreEqual(5f, xp[7], 0.0001f);
            Assert.AreEqual(2.5f, xp[8], 0.0001f);
            Assert.AreEqual(9f, ledger.HoursWorked(1L, 7L), 0.0001f);
        }

        [Test]
        public void DiminishingReturnsArePerWorkerAndOwnerKey()
        {
            var ledger = new XpLedger(10f);
            ledger.DiminishAfterHours = 4f;
            ledger.DiminishHardAfterHours = 8f;
            for (var tick = 0; tick < 4; tick++)
            {
                ledger.Award(1L, 7L, 1f, 60f);
            }

            Assert.AreEqual(5f, ledger.Award(1L, 7L, 1f, 60f), 0.0001f);
            Assert.AreEqual(10f, ledger.Award(1L, 8L, 1f, 60f), 0.0001f);
            Assert.AreEqual(10f, ledger.Award(2L, 7L, 1f, 60f), 0.0001f);
        }

        [Test]
        public void ClockJumpAwardsNoXp()
        {
            var harness = XpHarness();
            harness.Worker.IsAtWorkPoint = true;
            var roster = JobsTestKit.Roster(harness.Worker);
            harness.Board.AdvanceWork(30f, roster);
            var before = JobsTestKit.ProgressOf(harness.Board, harness.Id);
            harness.Awards.Clear();

            harness.Board.OnClockJumped(4f, roster);

            Assert.AreEqual(0, harness.Awards.Count);
            Assert.AreEqual(before, JobsTestKit.ProgressOf(harness.Board, harness.Id), 0.0001f);
        }

        private static float ProgressAfterOneHour(float bodyMultiplier)
        {
            var board = new JobBoard();
            board.RegisterHandler("build", new FakeHandler());
            var worker = new FakeWorker(1L, "a").WithLevel("engineering", 1);
            worker.BodyWorkMultiplier = bodyMultiplier;
            worker.IsAtWorkPoint = true;
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var id = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            board.AdvanceWork(60f, JobsTestKit.Roster(worker));
            return JobsTestKit.ProgressOf(board, id);
        }

        private static XpFixture XpHarness()
        {
            var handler = new FakeHandler();
            var board = new JobBoard();
            board.RegisterHandler("build", handler);
            var worker = new FakeWorker(1L, "a").WithLevel("engineering", 1);
            JobsTestKit.PlayerPriority(board, worker, JobColumns.ConstructIndex, 2);
            var id = board.Post(JobsTestKit.Spec("build", JobColumns.Construct));
            var awards = new List<float>();
            var skills = new List<string>();
            board.XpAwarded += (workerId, skillKey, xp) =>
            {
                awards.Add(xp);
                skills.Add(skillKey);
            };
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(), out _));
            return new XpFixture(board, handler, worker, id, awards, skills);
        }

        private sealed class XpFixture
        {
            public XpFixture(
                JobBoard board,
                FakeHandler handler,
                FakeWorker worker,
                JobId id,
                List<float> awards,
                List<string> skills)
            {
                Board = board;
                Handler = handler;
                Worker = worker;
                Id = id;
                Awards = awards;
                Skills = skills;
            }

            public JobBoard Board { get; }

            public FakeHandler Handler { get; }

            public FakeWorker Worker { get; }

            public JobId Id { get; }

            public List<float> Awards { get; }

            public List<string> Skills { get; }
        }
    }
}
