// OutbreakPaceSimulationTests.cs
// Pure offline pace simulation for the global spawn budget. Models the day-2 live demand the brief cites:
// one ambient wave evaluation every 3 s (request 4) plus five regions topping up 4 per evaluation, driven
// by the same pure refill/grant rules the runtime uses. No scene, no Time, no Unity play mode.

using System;
using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Outbreak
{
    public sealed class OutbreakPaceSimulationTests
    {
        private const float DaySeconds = 1200f; // DayNightController.realSecondsPerGameDay default (20 min).
        private const float StepSeconds = 0.05f;
        private const int RegionCount = 5;
        private const int RegionPopulation = 120;
        private const int RegionRuntimeCap = 64;
        private const int RegionRequestPerEvaluation = 4;
        private const float AmbientEvaluationSeconds = 3f;
        private const int AmbientRequest = 4;

        private sealed class PaceResult
        {
            public int SpawnedAt60;
            public int SpawnedAt300;
            public int SpawnedAtEnd;
            public int RegionPassesAt60;
            public int RegionPassesAt300;
            public int RegionPassesAtEnd;
            public int AmbientPassesAt60;
            public int AmbientPassesAt300;
            public int AmbientPassesAtEnd;
        }

        [Test]
        public void DayTwoAndDayFour_Pace_WithAndWithoutMinimumBatch()
        {
            var withBatch = Simulate(2, DaySeconds, true);
            var withoutBatch = Simulate(2, DaySeconds, false);
            var dayFour = Simulate(4, DaySeconds, true);

            TestContext.Progress.WriteLine(
                "LEDGER outbreak-pace minBatch=true  day2 spawned +60s=" + withBatch.SpawnedAt60 +
                " +5min=" + withBatch.SpawnedAt300 + " end=" + withBatch.SpawnedAtEnd +
                " passes +60s=region:" + withBatch.RegionPassesAt60 + "/ambient:" + withBatch.AmbientPassesAt60 +
                " +5min=region:" + withBatch.RegionPassesAt300 + "/ambient:" + withBatch.AmbientPassesAt300 +
                " end=region:" + withBatch.RegionPassesAtEnd + "/ambient:" + withBatch.AmbientPassesAtEnd);

            TestContext.Progress.WriteLine(
                "LEDGER outbreak-pace minBatch=false day2 spawned +60s=" + withoutBatch.SpawnedAt60 +
                " +5min=" + withoutBatch.SpawnedAt300 + " end=" + withoutBatch.SpawnedAtEnd +
                " passes +60s=region:" + withoutBatch.RegionPassesAt60 + "/ambient:" + withoutBatch.AmbientPassesAt60 +
                " +5min=region:" + withoutBatch.RegionPassesAt300 + "/ambient:" + withoutBatch.AmbientPassesAt300 +
                " end=region:" + withoutBatch.RegionPassesAtEnd + "/ambient:" + withoutBatch.AmbientPassesAtEnd);

            TestContext.Progress.WriteLine(
                "LEDGER outbreak-pace minBatch=true  day4 full-day spawned=" + dayFour.SpawnedAtEnd +
                " passes=region:" + dayFour.RegionPassesAtEnd + "/ambient:" + dayFour.AmbientPassesAtEnd);

            Assert.LessOrEqual(withBatch.SpawnedAt60, 5, "day 2 first minute must be a handful");
            Assert.LessOrEqual(withoutBatch.SpawnedAt60, 5, "day 2 first minute must be a handful");
            Assert.Greater(withBatch.SpawnedAtEnd, withBatch.SpawnedAt60, "pace must build over the day");
            Assert.LessOrEqual(withBatch.AmbientPassesAt60, 5);
        }

        private static PaceResult Simulate(int startDay, float durationSeconds, bool minimumBatch)
        {
            var result = new PaceResult();
            var regionCounts = new int[RegionCount];
            var steps = (int)Math.Round(durationSeconds / StepSeconds);

            float tokens = 0f;
            float lastRefill = 0f;
            var lastAmbientTick = -1;
            var spawned = 0;
            var regionPasses = 0;
            var ambientPasses = 0;

            for (var i = 0; i <= steps; i++)
            {
                var t = i * StepSeconds;

                var day = startDay + (int)(t / DaySeconds);
                var fraction = (float)((t % DaySeconds) / DaySeconds);
                var progress = OutbreakGate.ResolveOutbreakProgress(day, fraction, 2, 4f);
                var rate = OutbreakGate.ResolveSpawnRefillRate(day >= 2, progress,
                    OutbreakGate.DefaultTrickleSpawnRate, OutbreakGate.DefaultFullSpawnRate);

                tokens = OutbreakGate.ResolveAvailableTokens(
                    tokens, (float)t, lastRefill, rate, OutbreakGate.DefaultSpawnBudgetCapacity);
                lastRefill = (float)t;

                // One region evaluation every 0.05 s => 5 regions x 4 Hz, matching the streaming tick.
                var regionIndex = i % RegionCount;
                var target = RegionTarget(day);
                var deficit = target - regionCounts[regionIndex];

                if (deficit > 0)
                {
                    var requested = Math.Min(RegionRequestPerEvaluation, deficit);
                    var granted = OutbreakGate.ResolveBudgetGrant(tokens, requested);

                    if (granted > 0)
                    {
                        tokens -= granted;
                        regionCounts[regionIndex] += granted;
                        spawned += granted;
                        regionPasses++;
                        if (t <= 60f) result.RegionPassesAt60++;
                        if (t <= 300f) result.RegionPassesAt300++;
                    }
                }

                var ambientTick = (int)Math.Floor(t / AmbientEvaluationSeconds);

                if (ambientTick != lastAmbientTick)
                {
                    lastAmbientTick = ambientTick;

                    var threshold = minimumBatch ? Math.Min(OutbreakGate.DefaultMinimumSpawnBatch, AmbientRequest) : 1;

                    if (tokens >= threshold)
                    {
                        var granted = OutbreakGate.ResolveBudgetGrant(tokens, AmbientRequest);

                        if (granted > 0)
                        {
                            tokens -= granted;
                            spawned += granted;
                            ambientPasses++;
                            if (t <= 60f) result.AmbientPassesAt60++;
                            if (t <= 300f) result.AmbientPassesAt300++;
                        }
                    }
                }

                if (Math.Abs(t - 60f) < StepSeconds / 2f) result.SpawnedAt60 = spawned;
                if (Math.Abs(t - 300f) < StepSeconds / 2f) result.SpawnedAt300 = spawned;
            }

            result.SpawnedAtEnd = spawned;
            result.RegionPassesAtEnd = regionPasses;
            result.AmbientPassesAtEnd = ambientPasses;
            return result;
        }

        /// <summary>Region target uses the existing day-step multiplier, capped by the per-region runtime limit.</summary>
        private static int RegionTarget(int day)
        {
            var multiplier = OutbreakGate.ResolveSpawnRateMultiplier(day, 2, 4f);
            var target = (int)Math.Ceiling(RegionPopulation * multiplier);
            return Math.Min(RegionRuntimeCap, target);
        }
    }
}
