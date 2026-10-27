// OutbreakGateCommandLineTests.cs
// EditMode coverage for the pure command-line parser behind the outbreak override. No scene, no process:
// every case feeds an explicit string[] so the parse is assertable outside a player build.

using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Outbreak
{
    public sealed class OutbreakGateCommandLineTests
    {
        private const float Tolerance = 1e-6f;

        [Test]
        public void NoArguments_LeavesDefaultsAndWarnsNothing()
        {
            var parsed = OutbreakGate.ParseCommandLine(new string[0]);

            Assert.IsFalse(parsed.HasAnyOverride);
            Assert.IsNull(parsed.Warning);
            Assert.AreEqual(OutbreakGate.DefaultOutbreakStartDay, parsed.StartDay);
            Assert.AreEqual(OutbreakGate.DefaultRampDays, parsed.RampDays, Tolerance);
        }

        [Test]
        public void NullArgumentArray_IsTreatedAsNoArguments()
        {
            var parsed = OutbreakGate.ParseCommandLine(null);

            Assert.IsFalse(parsed.HasAnyOverride);
            Assert.IsNull(parsed.Warning);
        }

        [Test]
        public void BothFlags_AreParsed()
        {
            var parsed = OutbreakGate.ParseCommandLine(
                new[] { "-outbreakStartDay", "1", "-outbreakRampDays", "2.5" });

            Assert.IsTrue(parsed.HasStartDay);
            Assert.AreEqual(1, parsed.StartDay);
            Assert.IsTrue(parsed.HasRampDays);
            Assert.AreEqual(2.5f, parsed.RampDays, Tolerance);
            Assert.IsNull(parsed.Warning);
        }

        [Test]
        public void FlagWithoutValue_IsIgnoredWithOneWarningNamingTheFlag()
        {
            var parsed = OutbreakGate.ParseCommandLine(new[] { "-outbreakRampDays" });

            Assert.IsFalse(parsed.HasRampDays);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains("-outbreakRampDays", parsed.Warning);
        }

        [Test]
        public void FlagFollowedByAnotherFlag_HasNoValueAndDoesNotSwallowIt()
        {
            var parsed = OutbreakGate.ParseCommandLine(
                new[] { "-outbreakStartDay", "-outbreakRampDays", "2" });

            Assert.IsFalse(parsed.HasStartDay);
            Assert.IsTrue(parsed.HasRampDays);
            Assert.AreEqual(2f, parsed.RampDays, Tolerance);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains("-outbreakStartDay", parsed.Warning);
        }

        [Test]
        public void NonNumericStartDay_IsIgnoredWithOneWarningNamingTheValue()
        {
            var parsed = OutbreakGate.ParseCommandLine(new[] { "-outbreakStartDay", "soon" });

            Assert.IsFalse(parsed.HasStartDay);
            Assert.AreEqual(OutbreakGate.DefaultOutbreakStartDay, parsed.StartDay);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains("soon", parsed.Warning);
        }

        [Test]
        public void NonNumericRampDays_IsIgnoredWithOneWarningNamingTheValue()
        {
            var parsed = OutbreakGate.ParseCommandLine(new[] { "-outbreakRampDays", "fast" });

            Assert.IsFalse(parsed.HasRampDays);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains("fast", parsed.Warning);
        }

        [TestCase("0")]
        [TestCase("-1")]
        [TestCase("-42")]
        public void ZeroOrNegativeStartDay_ClampsToOne(string value)
        {
            var parsed = OutbreakGate.ParseCommandLine(new[] { "-outbreakStartDay", value });

            Assert.IsTrue(parsed.HasStartDay);
            Assert.AreEqual(1, parsed.StartDay);
            Assert.IsNull(parsed.Warning);
        }

        [Test]
        public void RepeatedStartDayFlag_LastOccurrenceWins()
        {
            var parsed = OutbreakGate.ParseCommandLine(
                new[] { "-outbreakStartDay", "3", "-outbreakStartDay", "7" });

            Assert.IsTrue(parsed.HasStartDay);
            Assert.AreEqual(7, parsed.StartDay);
        }

        [Test]
        public void RepeatedRampDaysFlag_LastOccurrenceWins()
        {
            var parsed = OutbreakGate.ParseCommandLine(
                new[] { "-outbreakRampDays", "9", "-outbreakRampDays", "1.5" });

            Assert.IsTrue(parsed.HasRampDays);
            Assert.AreEqual(1.5f, parsed.RampDays, Tolerance);
        }

        [Test]
        public void FlagNames_AreCaseInsensitive()
        {
            var parsed = OutbreakGate.ParseCommandLine(
                new[] { "-OUTBREAKSTARTDAY", "3", "-OutbreakRampDays", "2" });

            Assert.IsTrue(parsed.HasStartDay);
            Assert.AreEqual(3, parsed.StartDay);
            Assert.IsTrue(parsed.HasRampDays);
            Assert.AreEqual(2f, parsed.RampDays, Tolerance);
        }

        [Test]
        public void OnlyTheFirstBadValue_IsReported()
        {
            var parsed = OutbreakGate.ParseCommandLine(
                new[] { "-outbreakStartDay", "soon", "-outbreakRampDays", "later" });

            Assert.IsFalse(parsed.HasAnyOverride);
            Assert.IsNotNull(parsed.Warning);
            StringAssert.Contains("soon", parsed.Warning);
            StringAssert.DoesNotContain("later", parsed.Warning);
        }

        [Test]
        public void UnrelatedUnityArguments_AreIgnoredSilently()
        {
            var parsed = OutbreakGate.ParseCommandLine(
                new[] { "-projectPath", @"A:\Zombera", "-batchmode", "-nographics", "-logFile", "out.log" });

            Assert.IsFalse(parsed.HasAnyOverride);
            Assert.IsNull(parsed.Warning);
        }

        [Test]
        public void ParsedStartDay_AppliedThroughSetter_AllowsSpawningOnItsDay()
        {
            var saved = OutbreakGate.OutbreakStartDay;

            try
            {
                var parsed = OutbreakGate.ParseCommandLine(new[] { "-outbreakStartDay", "1" });
                OutbreakGate.OutbreakStartDay = parsed.StartDay;

                Assert.IsTrue(OutbreakGate.AllowsSpawningOnDay(1));
            }
            finally
            {
                OutbreakGate.OutbreakStartDay = saved;
            }
        }

        [Test]
        public void ParsedRampDays_NaN_IsSanitisedByTheSetter()
        {
            var saved = OutbreakGate.RampDays;

            try
            {
                var parsed = OutbreakGate.ParseCommandLine(new[] { "-outbreakRampDays", "NaN" });
                OutbreakGate.RampDays = parsed.RampDays;

                Assert.AreEqual(OutbreakGate.DefaultRampDays, OutbreakGate.RampDays, Tolerance);
            }
            finally
            {
                OutbreakGate.RampDays = saved;
            }
        }
    }
}
