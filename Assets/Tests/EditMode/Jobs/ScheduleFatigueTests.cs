// Schedule presets, claim gating by slot, fatigue rates, stop/resume hysteresis and clock-jump credit.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class ScheduleFatigueTests
    {
        [Test]
        public void DayShiftSlotsAtSampleHours()
        {
            var schedule = DaySchedule.DayShift();
            Assert.AreEqual(ScheduleSlot.Sleep, schedule[0]);
            Assert.AreEqual(ScheduleSlot.Free, schedule[6]);
            Assert.AreEqual(ScheduleSlot.Work, schedule[7]);
            Assert.AreEqual(ScheduleSlot.Work, schedule[18]);
            Assert.AreEqual(ScheduleSlot.Free, schedule[19]);
            Assert.AreEqual(ScheduleSlot.Sleep, schedule[22]);
        }

        [Test]
        public void NightWatchSlotsAtSampleHours()
        {
            var schedule = DaySchedule.NightWatch();
            Assert.AreEqual(ScheduleSlot.Work, schedule[0]);
            Assert.AreEqual(ScheduleSlot.Work, schedule[6]);
            Assert.AreEqual(ScheduleSlot.Sleep, schedule[7]);
            Assert.AreEqual(ScheduleSlot.Free, schedule[18]);
            Assert.AreEqual(ScheduleSlot.Work, schedule[19]);
            Assert.AreEqual(ScheduleSlot.Work, schedule[22]);
        }

        [Test]
        public void AnyTimeMarksEveryHourAsAny()
        {
            var schedule = DaySchedule.AnyTime();
            for (var hour = 0; hour < DaySchedule.HourCount; hour++)
            {
                Assert.AreEqual(ScheduleSlot.Any, schedule[hour]);
            }
        }

        [Test]
        public void FreeAndSleepSlotsRefuseNewClaims()
        {
            var board = new JobBoard();
            board.RegisterHandler("haul", new FakeHandler());
            var worker = new FakeWorker(1L, "a");
            JobsTestKit.PlayerPriority(board, worker, JobColumns.HaulIndex, 2);
            board.Post(JobsTestKit.Spec("haul", JobColumns.Haul));

            JobsTestKit.SetSchedule(board, worker, ScheduleSlot.Free);
            Assert.IsFalse(board.TryClaimNext(worker, JobsTestKit.Context(19f), out _));

            JobsTestKit.SetSchedule(board, worker, ScheduleSlot.Sleep);
            Assert.IsFalse(board.TryClaimNext(worker, JobsTestKit.Context(0f), out _));

            JobsTestKit.SetSchedule(board, worker, ScheduleSlot.Work);
            Assert.IsTrue(board.TryClaimNext(worker, JobsTestKit.Context(12f), out _));
        }

        [Test]
        public void FatigueRatesAreAwakeBedAndGround()
        {
            var awake = new MemberJobProfile();
            FatigueModel.Advance(awake, 1f, false, false);
            Assert.AreEqual(1f / 16f, awake.Fatigue01, 0.0001f);

            var bed = new MemberJobProfile { Fatigue01 = 0.5f };
            FatigueModel.Advance(bed, 1f, true, true);
            Assert.AreEqual(0.5f - (1f / 6f), bed.Fatigue01, 0.0001f);

            var ground = new MemberJobProfile { Fatigue01 = 0.5f };
            FatigueModel.Advance(ground, 1f, true, false);
            Assert.AreEqual(0.5f - (1f / 10f), ground.Fatigue01, 0.0001f);
        }

        [Test]
        public void FatigueStopsAtOneAndResumesBelowPointSeven()
        {
            var profile = new MemberJobProfile();
            FatigueModel.Advance(profile, 16f, false, false);
            Assert.AreEqual(1f, profile.Fatigue01, 0.0001f);
            Assert.IsTrue(profile.FatigueStopped);
            Assert.IsFalse(FatigueModel.MayClaim(profile));

            FatigueModel.Advance(profile, 1f, true, true);
            Assert.AreEqual(1f - (1f / 6f), profile.Fatigue01, 0.0001f);
            Assert.IsTrue(profile.FatigueStopped, "0.833 is still at or above 0.7");
            Assert.IsFalse(FatigueModel.MayClaim(profile));

            FatigueModel.Advance(profile, 2f, true, true);
            Assert.AreEqual(0.5f, profile.Fatigue01, 0.0001f);
            Assert.IsFalse(profile.FatigueStopped);
            Assert.IsTrue(FatigueModel.MayClaim(profile));
        }

        [Test]
        public void CreditJumpIsCappedAtOneHourPerJumpedHour()
        {
            var bed = new MemberJobProfile { Fatigue01 = 0.8f };
            FatigueModel.CreditJump(bed, 3f, true);
            Assert.AreEqual(0.3f, bed.Fatigue01, 0.0001f);

            var ground = new MemberJobProfile { Fatigue01 = 0.8f };
            FatigueModel.CreditJump(ground, 3f, false);
            Assert.AreEqual(0.5f, ground.Fatigue01, 0.0001f);

            var clamped = new MemberJobProfile { Fatigue01 = 0.8f };
            FatigueModel.CreditJump(clamped, 100f, false);
            Assert.AreEqual(0f, clamped.Fatigue01, 0.0001f);
        }
    }
}
