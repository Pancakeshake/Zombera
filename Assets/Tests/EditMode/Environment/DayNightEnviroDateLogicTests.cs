// DayNightEnviroDateLogicTests.cs
// EditMode coverage for the Enviro calendar mapping: the serialized base date plus dayNumber - 1 days, derived
// from the base on every call so repeated pushes cannot compound the day count.

using NUnit.Framework;
using Zombera.Environment;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class DayNightEnviroDateLogicTests
    {
        private static readonly DayNightCalendarDate BaseDate =
            new(DayNightEnviroDateLogic.DefaultBaseYear, DayNightEnviroDateLogic.DefaultBaseMonth,
                DayNightEnviroDateLogic.DefaultBaseDay);

        [Test]
        public void ComputeDate_DayOne_IsExactlyTheBaseDate()
        {
            var date = DayNightEnviroDateLogic.ComputeDate(BaseDate, 1);

            Assert.AreEqual(DayNightEnviroDateLogic.DefaultBaseYear, date.Year);
            Assert.AreEqual(DayNightEnviroDateLogic.DefaultBaseMonth, date.Month);
            Assert.AreEqual(DayNightEnviroDateLogic.DefaultBaseDay, date.Day);
        }

        [Test]
        public void ComputeDate_Day366_IsBasePlus365Days()
        {
            var date = DayNightEnviroDateLogic.ComputeDate(BaseDate, 366);

            Assert.AreEqual(2027, date.Year);
            Assert.AreEqual(3, date.Month);
            Assert.AreEqual(21, date.Day);
        }

        [Test]
        public void ComputeDate_DoesNotCompoundAcrossRepeatedPushes()
        {
            var dayTwo = DayNightEnviroDateLogic.ComputeDate(BaseDate, 2);
            var dayThree = DayNightEnviroDateLogic.ComputeDate(BaseDate, 3);
            var day366Again = DayNightEnviroDateLogic.ComputeDate(BaseDate, 366);

            Assert.AreEqual(22, dayTwo.Day);
            Assert.AreEqual(23, dayThree.Day);
            Assert.AreEqual(2027, day366Again.Year);
            Assert.AreEqual(21, day366Again.Day);
        }

        [Test]
        public void ComputeDate_LeapYear_IncludesFebruary29()
        {
            var date = DayNightEnviroDateLogic.ComputeDate(2024, 2, 28, 2);

            Assert.AreEqual(2024, date.Year);
            Assert.AreEqual(2, date.Month);
            Assert.AreEqual(29, date.Day);
        }

        [Test]
        public void ComputeDate_DayZeroOrNegative_IsTreatedAsDayOne()
        {
            var dayZero = DayNightEnviroDateLogic.ComputeDate(BaseDate, 0);
            var negative = DayNightEnviroDateLogic.ComputeDate(BaseDate, -12);

            Assert.AreEqual(BaseDate.Day, dayZero.Day);
            Assert.AreEqual(BaseDate.Day, negative.Day);
        }

        [Test]
        public void ComputeDate_InvalidBaseDate_IsClamped()
        {
            var date = DayNightEnviroDateLogic.ComputeDate(0, 13, 40, 1);

            Assert.AreEqual(1, date.Year);
            Assert.AreEqual(12, date.Month);
            Assert.AreEqual(31, date.Day);
        }

        [Test]
        public void ComputeDate_HugeDayNumber_ClampsAtDateTimeMax()
        {
            var date = DayNightEnviroDateLogic.ComputeDate(BaseDate, int.MaxValue);

            Assert.AreEqual(9999, date.Year);
            Assert.AreEqual(12, date.Month);
            Assert.AreEqual(31, date.Day);
        }

        [Test]
        public void DefaultBase_IsTheShippedEnviroStartDate()
        {
            Assert.AreEqual(2026, DayNightEnviroDateLogic.DefaultBaseYear);
            Assert.AreEqual(3, DayNightEnviroDateLogic.DefaultBaseMonth);
            Assert.AreEqual(21, DayNightEnviroDateLogic.DefaultBaseDay);
        }
    }
}
