// Schedule preset save behaviour: round trip, hand-paint clears it, and old saves keep their 24 slots.
using NUnit.Framework;
using Zombera.Jobs;

namespace Zombera.Tests.Jobs
{
    public sealed class SchedulePresetSaveTests
    {
        [Test]
        public void SchedulePresetRoundTripsThroughCaptureAndRestore()
        {
            var board = new JobBoard();
            var worker = new FakeWorker(1L, "mara");
            var profile = JobsTestKit.Profile(board, worker);
            profile.ApplySchedulePreset(SchedulePreset.NightWatch);

            var restored = Restore(board.Capture());

            Assert.IsTrue(restored.Profiles.TryGetPending("mara", out var restoredProfile));
            Assert.AreEqual(SchedulePreset.NightWatch, restoredProfile.LastSchedulePreset);
            AssertScheduleEquals(DaySchedule.NightWatch(), restoredProfile.Schedule);
        }

        [Test]
        public void HandPaintedSlotClearsThePresetToCustom()
        {
            var board = new JobBoard();
            var worker = new FakeWorker(1L, "mara");
            var profile = JobsTestKit.Profile(board, worker);
            profile.ApplySchedulePreset(SchedulePreset.DayShift);
            var painted = DaySchedule.DayShift();
            painted[3] = ScheduleSlot.Sleep;

            profile.SetScheduleByHand(painted);

            Assert.AreEqual(SchedulePreset.Custom, profile.LastSchedulePreset);
            Assert.AreEqual(ScheduleSlot.Sleep, profile.Schedule[3]);
            Assert.AreEqual(ScheduleSlot.Work, profile.Schedule[7], "the other slots keep their values");

            var restored = Restore(board.Capture());
            Assert.IsTrue(restored.Profiles.TryGetPending("mara", out var restoredProfile));
            Assert.AreEqual(SchedulePreset.Custom, restoredProfile.LastSchedulePreset);
            Assert.AreEqual(ScheduleSlot.Sleep, restoredProfile.Schedule[3]);
        }

        [Test]
        public void OldSaveWithoutThePresetFieldKeepsItsTwentyFourSlots()
        {
            var data = new JobBoardSaveData();
            var entry = new MemberProfileSaveEntry { saveKey = "old" };
            entry.schedule[0] = (int)ScheduleSlot.Sleep;
            entry.schedule[7] = (int)ScheduleSlot.Work;
            entry.schedule[18] = (int)ScheduleSlot.Free;
            entry.schedule[23] = (int)ScheduleSlot.Work;
            data.profiles.Add(entry);

            var restored = Restore(data);

            Assert.IsTrue(restored.Profiles.TryGetPending("old", out var profile));
            Assert.AreEqual(SchedulePreset.Custom, profile.LastSchedulePreset);
            for (var hour = 0; hour < DaySchedule.HourCount; hour++)
            {
                Assert.AreEqual((ScheduleSlot)entry.schedule[hour], profile.Schedule[hour], "hour " + hour);
            }
        }

        [Test]
        public void OldSaveWithEverySlotAnyReadsAsTheAnyPreset()
        {
            var data = new JobBoardSaveData();
            data.profiles.Add(new MemberProfileSaveEntry { saveKey = "old-any" });

            var restored = Restore(data);

            Assert.IsTrue(restored.Profiles.TryGetPending("old-any", out var profile));
            Assert.AreEqual(SchedulePreset.AnyTime, profile.LastSchedulePreset);
            for (var hour = 0; hour < DaySchedule.HourCount; hour++)
            {
                Assert.AreEqual(ScheduleSlot.Any, profile.Schedule[hour], "hour " + hour);
            }
        }

        private static JobBoard Restore(JobBoardSaveData data)
        {
            var restored = new JobBoard();
            restored.Restore(data);
            return restored;
        }

        private static void AssertScheduleEquals(ScheduleSlot[] expected, ScheduleSlot[] actual)
        {
            for (var hour = 0; hour < DaySchedule.HourCount; hour++)
            {
                Assert.AreEqual(expected[hour], actual[hour], "hour " + hour);
            }
        }
    }
}
