using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Tests.EditMode.Environment.Weather
{
    /// <summary>EditMode coverage for the Unity-free game-time weather schedule.</summary>
    public sealed class WeatherScheduleTests
    {
        private const ulong TestSeed = 12345UL;
        private const float StepHours = 0.25f;
        private const float Tolerance = 1e-4f;

        private static readonly string[] WeatherIds = { "Clear", "Cloudy", "Rain", "Storm" };
        private static readonly float[] WeatherWeights = { 0.55f, 0.25f, 0.15f, 0.05f };

        [Test]
        public void SameSeed_ProducesSameIdAndHourListOver72Hours()
        {
            var first = CollectChanges(TestSeed);
            var second = CollectChanges(TestSeed);

            CollectionAssert.AreEqual(first, second);
            Assert.Greater(first.Count, 0);
        }

        [Test]
        public void SaveMidInterval_Restore_NextChangeLandsAtSameGameHour()
        {
            var original = CreateSchedule(TestSeed);
            var elapsed = 0f;
            while (original.CaptureHoursRemaining() > 1f && elapsed < 24f)
            {
                original.Advance(StepHours);
                elapsed += StepHours;
            }

            Assert.LessOrEqual(original.CaptureHoursRemaining(), 1f);

            var remaining = original.CaptureHoursRemaining();
            var restored = CreateSchedule(TestSeed);
            restored.RestoreRng(original.Rng.State, original.Rng.Stream);
            restored.Restore(original.ActiveWeatherId, remaining);

            Assert.AreEqual(0f, restored.HoursAccumulated, Tolerance);
            Assert.AreEqual(remaining, restored.HoursUntilNextChange, Tolerance);

            var originalHours = HoursToNextChange(original);
            var restoredHours = HoursToNextChange(restored);

            Assert.AreEqual(originalHours, restoredHours, Tolerance);
            Assert.AreEqual(original.ActiveWeatherId, restored.ActiveWeatherId);
        }

        [Test]
        public void Weights_RespectedOver10000Picks_WithinTwoPercent()
        {
            var schedule = CreateSchedule(TestSeed);
            var counts = new Dictionary<string, int>();
            for (var i = 0; i < WeatherIds.Length; i++)
                counts[WeatherIds[i]] = 0;

            const int Picks = 10000;
            for (var i = 0; i < Picks; i++)
            {
                var id = schedule.PickNextWeather();
                counts[id] = counts.TryGetValue(id, out var count) ? count + 1 : 1;
            }

            for (var i = 0; i < WeatherIds.Length; i++)
            {
                var actual = counts[WeatherIds[i]] / (float)Picks;
                Assert.AreEqual(WeatherWeights[i], actual, 0.02f, WeatherIds[i]);
            }
        }

        [Test]
        public void Advance_NonPositiveDelta_DoesNotMoveTheSchedule()
        {
            var schedule = CreateSchedule(TestSeed);
            var remaining = schedule.CaptureHoursRemaining();

            Assert.IsFalse(schedule.Advance(0f));
            Assert.IsFalse(schedule.Advance(-1f));
            Assert.AreEqual(remaining, schedule.CaptureHoursRemaining(), Tolerance);
            Assert.AreEqual(0f, schedule.HoursAccumulated, Tolerance);
        }

        [Test]
        public void OwnerRule_ConfiguredDirectorBeatsUnconfigured_RegardlessOfDepth()
        {
            // Deeper but configured wins over a shallow owner that has not run Configure.
            Assert.AreEqual(
                2,
                WeatherDirectorOwnership.Claim(
                    1, false, 1,
                    2, true, 9));

            // A shallow but unconfigured candidate must not steal from a configured owner.
            Assert.AreEqual(
                1,
                WeatherDirectorOwnership.Claim(
                    1, true, 9,
                    2, false, 1));
        }

        [Test]
        public void OwnerRule_ShallowerHierarchyWinsAmongEquals()
        {
            Assert.AreEqual(
                2,
                WeatherDirectorOwnership.Claim(
                    1, false, 2,
                    2, false, 1));

            Assert.AreEqual(
                1,
                WeatherDirectorOwnership.Claim(
                    1, false, 1,
                    2, false, 2));

            Assert.AreEqual(
                2,
                WeatherDirectorOwnership.Claim(
                    1, true, 3,
                    2, true, 2));

            // Equal depth does not displace the current owner.
            Assert.AreEqual(
                1,
                WeatherDirectorOwnership.Claim(
                    1, true, 2,
                    2, true, 2));
        }

        [Test]
        public void OwnerRule_ReleaseOnDisable_LetsRemainingInstanceTakeOver()
        {
            const int ownerId = 1;
            const int remainingId = 2;

            Assert.AreEqual(ownerId, WeatherDirectorOwnership.Release(ownerId, 2));
            Assert.AreEqual(WeatherDirectorOwnership.NoOwner, WeatherDirectorOwnership.Release(ownerId, ownerId));

            var afterDisable = WeatherDirectorOwnership.Release(ownerId, ownerId);
            Assert.AreEqual(WeatherDirectorOwnership.NoOwner, afterDisable);

            Assert.AreEqual(
                remainingId,
                WeatherDirectorOwnership.Claim(afterDisable, false, 0, remainingId, false, 5));
        }

        [TestCase("Clear", "Clear Sky", 0f, 0f)]
        [TestCase("Cloudy", "Cloudy 1", 0f, 0.25f)]
        [TestCase("Rain", "Rain", 0.7f, 0.45f)]
        [TestCase("Storm", "Storm", 1f, 0.65f)]
        [TestCase("Foggy", "Foggy", 0f, 0.35f)]
        [TestCase("Snow", "Snow", 0f, 0.3f)]
        public void TuningDefaults_MatchAuthoredRows(
            string weatherId,
            string enviroTypeName,
            float rain01,
            float lightDim01)
        {
            var rows = WeatherTuningDefaults.Create();
            WeatherTuningRow row = null;
            for (var i = 0; i < rows.Length; i++)
            {
                if (rows[i].WeatherId != weatherId) continue;
                row = rows[i];
                break;
            }

            Assert.IsNotNull(row, weatherId);
            Assert.AreEqual(enviroTypeName, row.EnviroTypeName);
            Assert.AreEqual(rain01, row.Rain01, Tolerance);
            Assert.AreEqual(lightDim01, row.LightDim01, Tolerance);
            Assert.AreEqual(WeatherTuningDefaults.TransitionGameMinutes, row.TransitionGameMinutes, Tolerance);
        }

        [Test]
        public void Force_SetsActiveWeatherAndResetsAccumulator()
        {
            var schedule = CreateSchedule(TestSeed);
            Assert.AreEqual("Clear", schedule.ActiveWeatherId);

            var forced = WeatherForce.TryApply(schedule, "Storm", 2f);

            Assert.IsTrue(forced);
            Assert.AreEqual("Storm", schedule.ActiveWeatherId);
            Assert.AreEqual(0f, schedule.HoursAccumulated, Tolerance);
            Assert.AreEqual(2f, schedule.HoursUntilNextChange, Tolerance);
        }

        [Test]
        public void Force_HoldRespected_NoChangeBefore_ChangeAfter()
        {
            var schedule = CreateSchedule(TestSeed);
            Assert.IsTrue(WeatherForce.TryApply(schedule, "Storm", 2f));

            Assert.IsFalse(schedule.Advance(1.9f));
            Assert.AreEqual("Storm", schedule.ActiveWeatherId);

            Assert.IsTrue(schedule.Advance(0.11f));
        }

        [Test]
        public void Force_UnknownIdIgnored_LeavesScheduleUntouched()
        {
            var schedule = CreateSchedule(TestSeed);
            var remaining = schedule.CaptureHoursRemaining();
            var rngState = schedule.Rng.State;

            Assert.IsFalse(WeatherForce.TryApply(schedule, "Alien", 2f));

            Assert.AreEqual("Clear", schedule.ActiveWeatherId);
            Assert.AreEqual(remaining, schedule.CaptureHoursRemaining(), Tolerance);
            Assert.AreEqual(rngState, schedule.Rng.State);
        }

        [Test]
        public void Force_NonPositiveHold_ClampsToMinimum()
        {
            var schedule = CreateSchedule(TestSeed);
            Assert.IsTrue(WeatherForce.TryApply(schedule, "Rain", 0f));

            Assert.AreEqual(0.01f, schedule.HoursUntilNextChange, Tolerance);
        }

        [Test]
        public void Force_DoesNotConsumeRng()
        {
            var schedule = CreateSchedule(TestSeed);
            var state = schedule.Rng.State;
            var stream = schedule.Rng.Stream;

            Assert.IsTrue(WeatherForce.TryApply(schedule, "Rain", 1f));

            Assert.AreEqual(state, schedule.Rng.State);
            Assert.AreEqual(stream, schedule.Rng.Stream);
        }

        private static List<string> CollectChanges(ulong seed)
        {
            var schedule = CreateSchedule(seed);
            var changes = new List<string>();
            var hour = 0f;

            for (var step = 0; step < (int)(72f / StepHours); step++)
            {
                hour += StepHours;
                if (!schedule.Advance(StepHours)) continue;
                changes.Add(schedule.ActiveWeatherId + "@" + hour.ToString("R", CultureInfo.InvariantCulture));
            }

            return changes;
        }

        private static float HoursToNextChange(WeatherSchedule schedule)
        {
            var hours = 0f;
            for (var i = 0; i < 1000; i++)
            {
                hours += StepHours;
                if (schedule.Advance(StepHours)) return hours;
            }

            Assert.Fail("Schedule did not change within 250 game hours.");
            return -1f;
        }

        private static WeatherSchedule CreateSchedule(ulong seed)
        {
            var schedule = new WeatherSchedule(
                WeatherIds,
                WeatherWeights,
                3.5f,
                8.5f,
                new DeterministicRng(seed));
            schedule.Seed("Clear");
            return schedule;
        }
    }
}
