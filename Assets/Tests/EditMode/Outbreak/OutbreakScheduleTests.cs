// OutbreakScheduleTests.cs
// EditMode coverage for the seeded outbreak grace period: roll range/determinism/distribution, precedence,
// save round-trip, the countdown read API, and the progress clocks staying at zero before the start day.
// No scene: every rule under test is a pure function, plus the gate's static schedule fields.
//
// The whole file is UNITY_EDITOR-guarded because tools/offline/tests links every file in this folder into a plain
// .NET test project that has neither the save types nor JsonUtility.

#if UNITY_EDITOR
using NUnit.Framework;
using UnityEngine;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Outbreak
{
    public sealed class OutbreakScheduleTests
    {
        private const float FloatTolerance = 1e-6f;

        private int _savedStartDay;
        private float _savedRampDays;

        [SetUp]
        public void SetUp()
        {
            _savedStartDay = OutbreakGate.OutbreakStartDay;
            _savedRampDays = OutbreakGate.RampDays;

            OutbreakGate.ApplySchedule(OutbreakGate.DefaultOutbreakStartDay, OutbreakScheduleSource.Legacy, 0);
            OutbreakGate.RampDays = OutbreakGate.DefaultRampDays;
        }

        [TearDown]
        public void TearDown()
        {
            OutbreakGate.ApplySchedule(_savedStartDay, OutbreakScheduleSource.Legacy, 0);
            OutbreakGate.RampDays = _savedRampDays;
        }

        [Test]
        public void RollGraceDays_CoversEveryValueAndNeverLeavesTheRange_OverOneThousandSeeds()
        {
            var seen = new bool[OutbreakSchedule.DefaultMaxGraceDays + 1];

            for (var seed = 0; seed < 1000; seed++)
            {
                var graceDays = OutbreakSchedule.RollGraceDays(
                    seed, OutbreakSchedule.DefaultMinGraceDays, OutbreakSchedule.DefaultMaxGraceDays);

                Assert.That(graceDays, Is.InRange(
                        OutbreakSchedule.DefaultMinGraceDays, OutbreakSchedule.DefaultMaxGraceDays),
                    "seed " + seed + " rolled outside 7..14");
                seen[graceDays] = true;
            }

            for (var value = OutbreakSchedule.DefaultMinGraceDays;
                 value <= OutbreakSchedule.DefaultMaxGraceDays;
                 value++)
            {
                Assert.IsTrue(seen[value], "no seed in 0..999 rolled grace " + value);
            }
        }

        [Test]
        public void RollGraceDays_IsDeterministicForEverySeed()
        {
            for (var seed = -32; seed < 128; seed++)
            {
                var first = OutbreakSchedule.RollGraceDays(seed, 7, 14);
                var second = OutbreakSchedule.RollGraceDays(seed, 7, 14);
                Assert.AreEqual(first, second, "seed " + seed + " is not deterministic");
            }
        }

        [TestCase(1234, 14, 7)]
        [TestCase(-77, 9, 2)]
        [TestCase(0, 8, 8)]
        public void RollGraceDays_SwapsAnInvertedRange(int seed, int min, int max)
        {
            var swapped = OutbreakSchedule.RollGraceDays(seed, min, max);
            var normal = OutbreakSchedule.RollGraceDays(seed, max, min);

            Assert.AreEqual(normal, swapped);
            Assert.That(swapped, Is.InRange(max, min));
        }

        [Test]
        public void RollGraceDays_ClampsANegativeMinimumToZero()
        {
            for (var seed = 0; seed < 64; seed++)
            {
                var graceDays = OutbreakSchedule.RollGraceDays(seed, -5, 2);
                Assert.That(graceDays, Is.InRange(0, 2), "seed " + seed);
            }
        }

        [TestCase(7, 8)]
        [TestCase(14, 15)]
        [TestCase(0, 1)]
        [TestCase(-3, 1)]
        public void StartDayForGrace_IsDayOnePlusGrace(int graceDays, int expectedStartDay)
        {
            Assert.AreEqual(expectedStartDay, OutbreakSchedule.StartDayForGrace(graceDays));
        }

        [Test]
        public void ApplySchedule_RolledStartDay_ReportsGraceAndSource()
        {
            OutbreakGate.ApplySchedule(9, OutbreakScheduleSource.Rolled, 0);

            Assert.AreEqual(9, OutbreakGate.OutbreakStartDay);
            Assert.AreEqual(8, OutbreakGate.GraceDays);
            Assert.AreEqual(OutbreakScheduleSource.Rolled, OutbreakGate.ScheduleSource);
        }

        [Test]
        public void Precedence_CommandLineBeatsSavedBeatsRolled()
        {
            OutbreakGate.ApplySchedule(8, OutbreakScheduleSource.Rolled, 0);
            Assert.AreEqual(8, OutbreakGate.OutbreakStartDay);
            Assert.AreEqual(OutbreakScheduleSource.Rolled, OutbreakGate.ScheduleSource);

            OutbreakGate.ApplySchedule(12, OutbreakScheduleSource.Saved, 0);
            Assert.AreEqual(12, OutbreakGate.OutbreakStartDay);
            Assert.AreEqual(OutbreakScheduleSource.Saved, OutbreakGate.ScheduleSource);

            OutbreakGate.ApplySchedule(12, OutbreakScheduleSource.Saved, 3);
            Assert.AreEqual(3, OutbreakGate.OutbreakStartDay, "the command line always wins");
            Assert.AreEqual(OutbreakScheduleSource.CommandLine, OutbreakGate.ScheduleSource);
        }

        [Test]
        public void ResolveStartDay_PureRule_ReportsTheWinningSource()
        {
            var commandLineDay = OutbreakSchedule.ResolveStartDay(
                12, OutbreakScheduleSource.Saved, 3, out var commandLineSource);
            Assert.AreEqual(3, commandLineDay);
            Assert.AreEqual(OutbreakScheduleSource.CommandLine, commandLineSource);

            var savedDay = OutbreakSchedule.ResolveStartDay(
                12, OutbreakScheduleSource.Saved, 0, out var savedSource);
            Assert.AreEqual(12, savedDay);
            Assert.AreEqual(OutbreakScheduleSource.Saved, savedSource);

            var clampedDay = OutbreakSchedule.ResolveStartDay(
                0, OutbreakScheduleSource.Rolled, 0, out var clampedSource);
            Assert.AreEqual(1, clampedDay);
            Assert.AreEqual(OutbreakScheduleSource.Rolled, clampedSource);
        }

        [TestCase(1, 8, true)]
        [TestCase(8, 1, true)]
        [TestCase(9, 0, false)]
        [TestCase(12, 0, false)]
        public void DaysUntilOutbreakAndGrace_UseTheStartDay(
            int day, int expectedDaysUntil, bool expectedGrace)
        {
            OutbreakGate.ApplySchedule(9, OutbreakScheduleSource.Saved, 0);

            Assert.AreEqual(expectedDaysUntil, OutbreakGate.DaysUntilOutbreakOnDay(day));
            Assert.AreEqual(expectedGrace, OutbreakGate.IsGracePeriodOnDay(day));
        }

        [Test]
        public void ProgressClocks_ReportZeroBeforeTheStartDay()
        {
            const int startDay = 9;
            const int before = startDay - 1;
            OutbreakGate.ApplySchedule(startDay, OutbreakScheduleSource.Saved, 0);

            Assert.IsFalse(OutbreakGate.AllowsSpawningOnDay(before));
            Assert.AreEqual(OutbreakPhase.Dormant, OutbreakGate.ResolvePhase(before, startDay, 4f));
            Assert.AreEqual(0f, OutbreakGate.ResolveSpawnRateMultiplier(before, startDay, 4f), FloatTolerance);
            Assert.AreEqual(0f, OutbreakGate.ResolveOutbreakProgress(before, 0.99f, startDay, 4f), FloatTolerance);
            Assert.AreEqual(0f, OutbreakGate.ResolveSpawnRefillRate(false, 1f, 1f, 1f), FloatTolerance);
            Assert.IsTrue(OutbreakGate.IsGracePeriodOnDay(before));

            // Turning and collapse both start from these two values: DeathTurnService checks AllowsSpawning,
            // and OutbreakCollapseDirector feeds ResolvePhase/SpawnRateMultiplier into CollapseBudget. A zero
            // phase and a zero multiplier are the "no turning, no collapse" inputs.
            Assert.AreEqual(1, OutbreakGate.DaysUntilOutbreakOnDay(before));

            // Control: the same inputs on the start day do make progress, so the zeros above are not vacuous.
            Assert.That(OutbreakGate.ResolveOutbreakProgress(startDay, 0.5f, startDay, 4f), Is.GreaterThan(0f));
            Assert.That(OutbreakGate.ResolveSpawnRateMultiplier(startDay, startDay, 4f), Is.GreaterThan(0f));
            Assert.IsTrue(OutbreakGate.AllowsSpawningOnDay(startDay));
        }

        [Test]
        public void SaveRoundTrip_PersistsTheCurrentStartDay()
        {
            OutbreakGate.ApplySchedule(13, OutbreakScheduleSource.Saved, 0);

            var saveData = new GameSaveData();
            saveData.proceduralWorld.hasData = true;
            saveData.proceduralWorld.outbreakStartDay = OutbreakGate.OutbreakStartDay;

            var json = JsonUtility.ToJson(saveData);
            var reloaded = JsonUtility.FromJson<GameSaveData>(json);

            Assert.AreEqual(13, reloaded.proceduralWorld.outbreakStartDay);
            Assert.AreEqual(13, OutbreakSchedule.ResolveSavedStartDay(
                reloaded.proceduralWorld.outbreakStartDay, OutbreakGate.DefaultOutbreakStartDay));
            Assert.AreEqual(OutbreakScheduleSource.Saved,
                OutbreakSchedule.ResolveSavedSource(reloaded.proceduralWorld.outbreakStartDay));
        }

        [Test]
        public void LegacySaveWithoutTheField_ResolvesToTheLegacyDayTwo()
        {
            var reloaded = JsonUtility.FromJson<GameSaveData>("{\"proceduralWorld\":{\"hasData\":true}}");

            Assert.AreEqual(0, reloaded.proceduralWorld.outbreakStartDay);
            Assert.AreEqual(OutbreakGate.DefaultOutbreakStartDay, OutbreakSchedule.ResolveSavedStartDay(
                reloaded.proceduralWorld.outbreakStartDay, OutbreakGate.DefaultOutbreakStartDay));
            Assert.AreEqual(OutbreakScheduleSource.Legacy,
                OutbreakSchedule.ResolveSavedSource(reloaded.proceduralWorld.outbreakStartDay));
        }

        [Test]
        public void Settings_DefaultsAndAZeroedFieldBothResolveToSevenFourteen()
        {
            var settings = new OutbreakScheduleSettings();
            settings.ResolveRange(out var min, out var max);
            Assert.AreEqual(7, min);
            Assert.AreEqual(14, max);

            settings.MinGraceDays = 0;
            settings.MaxGraceDays = 0;
            settings.ResolveRange(out min, out max);
            Assert.AreEqual(7, min, "a scene written before the field must not open the outbreak on day 1");
            Assert.AreEqual(14, max);

            settings.MinGraceDays = 3;
            settings.MaxGraceDays = 5;
            settings.ResolveRange(out min, out max);
            Assert.AreEqual(3, min);
            Assert.AreEqual(5, max);
        }

        [Test]
        public void RollGraceDays_RangeWidthUsesInclusiveEnds()
        {
            var seen = new bool[8];
            for (var seed = 0; seed < 512; seed++)
            {
                var graceDays = OutbreakSchedule.RollGraceDays(seed, 7, 14);
                seen[graceDays - 7] = true;
            }

            Assert.IsTrue(seen[0], "the minimum 7 must be reachable");
            Assert.IsTrue(seen[seen.Length - 1], "the maximum 14 must be reachable");
            Assert.AreEqual(8, seen.Length);
        }
    }
}
#endif
