using NUnit.Framework;
using Zombera.Jobs;
using Zombera.Jobs.Presentation;

namespace Zombera.Tests.EditMode.Jobs
{
    public sealed class SchedulePaintStrokeTests
    {
        private static ScheduleSlot[] AnyTime()
        {
            return DaySchedule.AnyTime();
        }

        [Test]
        public void DragSevenToEighteenPaintsTwelveHours()
        {
            var original = AnyTime();
            var stroke = new SchedulePaintStroke();

            Assert.IsTrue(stroke.Begin(2, 7, ScheduleSlot.Work, original));
            stroke.Extend(18);
            var committed = stroke.Commit();

            Assert.IsNotNull(committed);
            var painted = 0;
            for (var hour = 0; hour < DaySchedule.HourCount; hour++)
            {
                if (committed[hour] == ScheduleSlot.Work)
                {
                    painted++;
                }
            }

            Assert.AreEqual(12, painted);
            for (var hour = 7; hour <= 18; hour++)
            {
                Assert.AreEqual(ScheduleSlot.Work, committed[hour], "hour " + hour);
            }

            Assert.AreEqual(ScheduleSlot.Work, committed[7]);
            Assert.AreEqual(ScheduleSlot.Any, committed[19]);
        }

        [Test]
        public void CancelLeavesTheOriginalSchedule()
        {
            var original = AnyTime();
            var snapshot = (ScheduleSlot[])original.Clone();
            var stroke = new SchedulePaintStroke();

            stroke.Begin(0, 3, ScheduleSlot.Sleep, original);
            stroke.Extend(9);
            stroke.Cancel();

            Assert.IsFalse(stroke.IsActive);
            Assert.IsNull(stroke.Commit());
            CollectionAssert.AreEqual(snapshot, original);
        }

        [Test]
        public void CommitReturnsANewArray()
        {
            var original = AnyTime();
            var stroke = new SchedulePaintStroke();
            stroke.Begin(1, 5, ScheduleSlot.Free, original);
            var committed = stroke.Commit();

            Assert.IsNotNull(committed);
            Assert.AreNotSame(original, committed);
            Assert.AreEqual(ScheduleSlot.Free, committed[5]);
            Assert.IsFalse(stroke.IsActive);
        }

        [Test]
        public void DraggingBackReplacesTheEarlierRange()
        {
            var original = AnyTime();
            var stroke = new SchedulePaintStroke();
            stroke.Begin(0, 10, ScheduleSlot.Work, original);
            stroke.Extend(16);
            stroke.Extend(12);
            var committed = stroke.Commit();

            for (var hour = 10; hour <= 12; hour++)
            {
                Assert.AreEqual(ScheduleSlot.Work, committed[hour], "painted " + hour);
            }

            for (var hour = 13; hour <= 16; hour++)
            {
                Assert.AreEqual(ScheduleSlot.Any, committed[hour], "cleared " + hour);
            }
        }

        [Test]
        public void BeginRejectsOutOfRangeHours()
        {
            var stroke = new SchedulePaintStroke();
            Assert.IsFalse(stroke.Begin(0, -1, ScheduleSlot.Work, AnyTime()));
            Assert.IsFalse(stroke.Begin(0, 24, ScheduleSlot.Work, AnyTime()));
        }

        [Test]
        public void ExtendBeforeBeginIsIgnored()
        {
            var stroke = new SchedulePaintStroke();
            stroke.Extend(4);
            Assert.IsFalse(stroke.IsActive);
            Assert.IsNull(stroke.Commit());
        }
    }
}
