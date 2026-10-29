// OutbreakTestOverrideTests.cs
// EditMode coverage for the test-only outbreak start-day override: the pure precedence rule (including the
// unchanged 4-argument overload) and the gate's apply/re-resolve/clear behaviour. Pure, so the offline
// popsim test project links and runs this file unchanged (never UNITY_EDITOR-guarded).

using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.Population
{
    [TestFixture]
    public sealed class OutbreakTestOverrideTests
    {
        private int _previousStartDay;
        private OutbreakScheduleSource _previousSource;

        [SetUp]
        public void SetUp()
        {
            _previousStartDay = OutbreakGate.OutbreakStartDay;
            _previousSource = OutbreakGate.ScheduleSource;
            OutbreakGate.SetTestOverrideStartDay(0);
        }

        [TearDown]
        public void TearDown()
        {
            OutbreakGate.SetTestOverrideStartDay(0);
            OutbreakGate.ApplySchedule(_previousStartDay, _previousSource, 0);
        }

        [TestCase(9, 0, 0, 9, OutbreakScheduleSource.Rolled)]
        [TestCase(9, 0, 1, 1, OutbreakScheduleSource.TestOverride)]
        [TestCase(9, 5, 1, 5, OutbreakScheduleSource.CommandLine)]
        [TestCase(0, 0, 0, 1, OutbreakScheduleSource.Rolled)]
        public void ResolveStartDay_WithTestOverride_FollowsPrecedence(
            int requestedStartDay,
            int commandLineStartDay,
            int testOverrideStartDay,
            int expectedDay,
            OutbreakScheduleSource expectedSource)
        {
            var day = OutbreakSchedule.ResolveStartDay(
                requestedStartDay, OutbreakScheduleSource.Rolled, commandLineStartDay, testOverrideStartDay,
                out var source);

            Assert.AreEqual(expectedDay, day);
            Assert.AreEqual(expectedSource, source);
        }

        [Test]
        public void ResolveStartDay_OldOverloadIsUnchanged()
        {
            var rolled = OutbreakSchedule.ResolveStartDay(
                9, OutbreakScheduleSource.Rolled, 0, out var rolledSource);
            Assert.AreEqual(9, rolled);
            Assert.AreEqual(OutbreakScheduleSource.Rolled, rolledSource);

            var commandLine = OutbreakSchedule.ResolveStartDay(
                9, OutbreakScheduleSource.Rolled, 4, out var commandLineSource);
            Assert.AreEqual(4, commandLine);
            Assert.AreEqual(OutbreakScheduleSource.CommandLine, commandLineSource);

            var clamped = OutbreakSchedule.ResolveStartDay(
                0, OutbreakScheduleSource.Saved, 0, out var clampedSource);
            Assert.AreEqual(1, clamped, "a requested day below 1 clamps to 1");
            Assert.AreEqual(OutbreakScheduleSource.Saved, clampedSource);
        }

        [Test]
        public void ApplySchedule_TestOverrideWins_AndClearingLetsTheNextScheduleRollAgain()
        {
            OutbreakGate.SetTestOverrideStartDay(1);
            OutbreakGate.ApplySchedule(9, OutbreakScheduleSource.Rolled, 0);

            Assert.AreEqual(1, OutbreakGate.OutbreakStartDay);
            Assert.AreEqual(OutbreakScheduleSource.TestOverride, OutbreakGate.ScheduleSource);

            OutbreakGate.SetTestOverrideStartDay(0);
            OutbreakGate.ApplySchedule(9, OutbreakScheduleSource.Rolled, 0);

            Assert.AreEqual(9, OutbreakGate.OutbreakStartDay, "the next session must use the rolled day again");
            Assert.AreEqual(OutbreakScheduleSource.Rolled, OutbreakGate.ScheduleSource);
        }

        [Test]
        public void SetTestOverrideStartDay_MidSession_TakesEffectImmediately()
        {
            OutbreakGate.ApplySchedule(9, OutbreakScheduleSource.Rolled, 0);
            Assert.AreEqual(9, OutbreakGate.OutbreakStartDay);

            OutbreakGate.SetTestOverrideStartDay(1);

            Assert.AreEqual(1, OutbreakGate.OutbreakStartDay);
            Assert.AreEqual(OutbreakScheduleSource.TestOverride, OutbreakGate.ScheduleSource);
            Assert.AreEqual(1, OutbreakGate.TestOverrideStartDay);
        }

        [Test]
        public void SetTestOverrideStartDay_ClearingMidSession_DoesNotRestoreTheRoll()
        {
            OutbreakGate.ApplySchedule(9, OutbreakScheduleSource.Rolled, 0);
            OutbreakGate.SetTestOverrideStartDay(1);
            OutbreakGate.SetTestOverrideStartDay(0);

            Assert.AreEqual(0, OutbreakGate.TestOverrideStartDay);
            Assert.AreEqual(1, OutbreakGate.OutbreakStartDay,
                "clearing must not un-start an outbreak that has already begun");
            Assert.AreEqual(OutbreakScheduleSource.TestOverride, OutbreakGate.ScheduleSource);
        }
    }
}
