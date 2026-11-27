// DayNightStartCommandLineTests.cs
// EditMode coverage for the pure parser behind -worldStartDay / -worldStartHour. No scene, no process:
// every case feeds an explicit string[] so the parse is assertable outside a player build.

using System;
using System.Globalization;
using System.Threading;
using NUnit.Framework;
using Zombera.Environment;

namespace Zombera.Tests.EditMode.Environment
{
    public sealed class DayNightStartCommandLineTests
    {
        private const float Tolerance = 1e-6f;

        [Test]
        public void NoArguments_LeavesDefaultsAndWarnsNothing()
        {
            var parsed = DayNightStartCommandLine.Parse(new string[0]);

            Assert.IsFalse(parsed.HasAnyOverride);
            Assert.IsNull(parsed.Warning);
            Assert.AreEqual(DayNightStartCommandLine.DefaultDay, parsed.Day);
        }

        [Test]
        public void NullArgumentArray_IsTreatedAsNoArguments()
        {
            var parsed = DayNightStartCommandLine.Parse(null);

            Assert.IsFalse(parsed.HasAnyOverride);
            Assert.IsNull(parsed.Warning);
        }

        [Test]
        public void BothFlags_AreParsed()
        {
            var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartDay", "3", "-worldStartHour", "10" });

            Assert.IsTrue(parsed.HasDay);
            Assert.AreEqual(3, parsed.Day);
            Assert.IsTrue(parsed.HasHour);
            Assert.AreEqual(10f, parsed.Hour, Tolerance);
            Assert.IsNull(parsed.Warning);
        }

        [Test]
        public void DayWithoutValue_IsIgnoredWithOneWarningNamingTheFlag()
        {
            var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartDay" });

            Assert.IsFalse(parsed.HasDay);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains(DayNightStartCommandLine.DayFlag, parsed.Warning);
        }

        [Test]
        public void HourWithoutValue_IsIgnoredWithOneWarningNamingTheFlag()
        {
            var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartHour" });

            Assert.IsFalse(parsed.HasHour);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains(DayNightStartCommandLine.HourFlag, parsed.Warning);
        }

        [Test]
        public void FlagFollowedByAnotherFlag_HasNoValueAndDoesNotSwallowIt()
        {
            var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartHour", "-worldStartDay", "2" });

            Assert.IsFalse(parsed.HasHour);
            Assert.IsTrue(parsed.HasDay);
            Assert.AreEqual(2, parsed.Day);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains(DayNightStartCommandLine.HourFlag, parsed.Warning);
        }

        [Test]
        public void NonNumericDay_IsIgnoredWithOneWarningNamingTheValue()
        {
            var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartDay", "soon" });

            Assert.IsFalse(parsed.HasDay);
            Assert.AreEqual(DayNightStartCommandLine.DefaultDay, parsed.Day);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains("soon", parsed.Warning);
        }

        [Test]
        public void NonNumericHour_IsIgnoredWithOneWarningNamingTheValue()
        {
            var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartHour", "soon" });

            Assert.IsFalse(parsed.HasHour);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains("soon", parsed.Warning);
        }

        [TestCase("0")]
        [TestCase("-1")]
        [TestCase("-42")]
        public void ZeroOrNegativeDay_ClampsToOne(string value)
        {
            var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartDay", value });

            Assert.IsTrue(parsed.HasDay);
            Assert.AreEqual(DayNightStartCommandLine.DefaultDay, parsed.Day);
            Assert.IsNull(parsed.Warning);
        }

        [TestCase("-1", 0f)]
        [TestCase("0", 0f)]
        [TestCase("24", 24f)]
        [TestCase("25.5", 24f)]
        public void Hour_ClampsToTheAcceptedRange(string value, float expected)
        {
            var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartHour", value });

            Assert.IsTrue(parsed.HasHour);
            Assert.AreEqual(expected, parsed.Hour, Tolerance);
            Assert.IsNull(parsed.Warning);
        }

        [TestCase("NaN")]
        [TestCase("Infinity")]
        [TestCase("-Infinity")]
        public void NonFiniteHour_IsIgnored(string value)
        {
            var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartHour", value });

            Assert.IsFalse(parsed.HasHour);
            Assert.IsNotNull(parsed.Warning);
        }

        [Test]
        public void RepeatedFlags_LastOccurrenceWins()
        {
            var parsed = DayNightStartCommandLine.Parse(
                new[] { "-worldStartDay", "3", "-worldStartDay", "7", "-worldStartHour", "4", "-worldStartHour", "9" });

            Assert.AreEqual(7, parsed.Day);
            Assert.AreEqual(9f, parsed.Hour, Tolerance);
            Assert.IsNull(parsed.Warning);
        }

        [Test]
        public void FlagNames_AreCaseInsensitive()
        {
            var parsed = DayNightStartCommandLine.Parse(
                new[] { "-WORLDSTARTDAY", "3", "-WorldStartHour", "10" });

            Assert.IsTrue(parsed.HasDay);
            Assert.AreEqual(3, parsed.Day);
            Assert.IsTrue(parsed.HasHour);
            Assert.AreEqual(10f, parsed.Hour, Tolerance);
        }

        [Test]
        public void OnlyTheFirstBadValue_IsReported()
        {
            var parsed = DayNightStartCommandLine.Parse(
                new[] { "-worldStartDay", "soon", "-worldStartHour", "later" });

            Assert.IsFalse(parsed.HasAnyOverride);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains("soon", parsed.Warning);
            StringAssert.DoesNotContain("later", parsed.Warning);
        }

        [Test]
        public void UnrelatedUnityArguments_AreIgnoredSilently()
        {
            var parsed = DayNightStartCommandLine.Parse(
                new[] { "-projectPath", @"A:\Zombera", "-batchmode", "-nographics", "-logFile", "out.log" });

            Assert.IsFalse(parsed.HasAnyOverride);
            Assert.IsNull(parsed.Warning);
        }

        [Test]
        public void DecimalPoint_ParsesUnderACommaDecimalCulture()
        {
            WithCulture("de-DE", () =>
            {
                var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartHour", "6.5" });

                Assert.IsTrue(parsed.HasHour);
                Assert.AreEqual(6.5f, parsed.Hour, Tolerance);
                Assert.IsNull(parsed.Warning);
            });
        }

        [Test]
        public void DecimalComma_IsRejectedWhateverTheCurrentCulture()
        {
            WithCulture("de-DE", () =>
            {
                var parsed = DayNightStartCommandLine.Parse(new[] { "-worldStartHour", "6,5" });

                Assert.IsFalse(parsed.HasHour);
                Assert.IsNotNull(parsed.Warning);
                StringAssert.Contains("6,5", parsed.Warning);
            });
        }

        private static void WithCulture(string name, Action action)
        {
            var previous = Thread.CurrentThread.CurrentCulture;

            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(name);
                action();
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = previous;
            }
        }
    }
}
