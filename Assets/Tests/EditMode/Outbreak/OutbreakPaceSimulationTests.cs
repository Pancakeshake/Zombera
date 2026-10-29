// OutbreakPaceSimulationTests.cs
// Pure offline pace simulation for the split global spawn budget. Models the live demand the brief cites:
// five regions topping up 4 per streaming evaluation plus one ambient wave every 3 s (request 4), driven
// by the same pure refill/grant/split rules the runtime uses. No scene, no Time, no Unity play mode.
//
// The two runs that matter: day 2 start (progress ramps from 0) and full outbreak (progress 1).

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
        private const int AmbientRequestHigh = 4; // live maxAmbientWaveSize
        private const int AmbientRequestLow = 2;  // low half of the live 1..4 range
        private const float FullOutbreakSeconds = 300f;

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
        public void DayTwoAndFullOutbreak_Pace_WithSplitBuckets()
        {
            var dayTwo = Simulate(2, DaySeconds, null, true, true);
            var fullLiveDraw = Simulate(4, FullOutbreakSeconds, 1f, true, true);
            var fullWorstCase = Simulate(4, FullOutbreakSeconds, 1f, true, false);

            TestContext.Progress.WriteLine(
                "LEDGER outbreak-pace split day2 spawned +60s=" + dayTwo.SpawnedAt60 +
                " +5min=" + dayTwo.SpawnedAt300 + " end=" + dayTwo.SpawnedAtEnd +
                " waves +60s=" + dayTwo.AmbientPassesAt60 + " +5min=" + dayTwo.AmbientPassesAt300 +
                " end=" + dayTwo.AmbientPassesAtEnd +
                " regionPasses end=" + dayTwo.RegionPassesAtEnd);

            TestContext.Progress.WriteLine(
                "LEDGER outbreak-pace split fullOutbreak liveDraw spawned +60s=" + fullLiveDraw.SpawnedAt60 +
                " +5min=" + fullLiveDraw.SpawnedAt300 +
                " waves +60s=" + fullLiveDraw.AmbientPassesAt60 +
                " +5min=" + fullLiveDraw.AmbientPassesAt300 +
                " regionPasses +5min=" + fullLiveDraw.RegionPassesAt300);

            TestContext.Progress.WriteLine(
                "LEDGER outbreak-pace split fullOutbreak worstCase4 spawned +60s=" +
                fullWorstCase.SpawnedAt60 + " +5min=" + fullWorstCase.SpawnedAt300 +
                " waves +60s=" + fullWorstCase.AmbientPassesAt60 +
                " +5min=" + fullWorstCase.AmbientPassesAt300 +
                " regionPasses +5min=" + fullWorstCase.RegionPassesAt300);

            Assert.LessOrEqual(dayTwo.SpawnedAt60, 5, "day 2 first minute must be a handful");
            Assert.Greater(dayTwo.SpawnedAtEnd, dayTwo.SpawnedAt60, "pace must build over the day");

            // Target from the brief: at full outbreak an ambient wave lands in roughly every 4-5 s window.
            Assert.GreaterOrEqual(fullLiveDraw.AmbientPassesAt300, 60,
                "full outbreak must average at least one ambient wave per 5 s");
            Assert.LessOrEqual(fullLiveDraw.AmbientPassesAt300, 90,
                "ambient waves must not outrun the wave bucket's refill rate");

            // A request of 4 is the largest live wave: it always waits for the full batch, so this run
            // measures the pace without the cap waste a small wave draw can leave behind.
            Assert.AreEqual(450f, fullWorstCase.SpawnedAt300, 2 * OutbreakGate.DefaultMinimumSpawnBatch,
                "split buckets must preserve the single-bucket pace");
            Assert.GreaterOrEqual(fullWorstCase.AmbientPassesAt300, 45,
                "even a full-size wave request must keep firing at full outbreak");
        }

        /// <summary>
        ///     Models the materializer's region-bucket ask rate. Before the back-off it asked on every 20 Hz
        ///     evaluation (the ~18/s denial spam in the round-7 player log); after it, a denial defers the next
        ///     ask, so the denial rate is bounded by 1 / back-off instead of the frame rate.
        /// </summary>
        [Test]
        public void RegionDenials_FallFromEveryFrame_ToAtMostTwoPerSecond()
        {
            const float totalRate = OutbreakGate.DefaultFullSpawnRate;
            const float durationSeconds = 30f;
            const float frameSeconds = 0.05f;

            var before = CountRegionDenials(totalRate, durationSeconds, frameSeconds, 0f);
            var after = CountRegionDenials(totalRate, durationSeconds, frameSeconds,
                OutbreakGate.DefaultRegionDeniedBackoffSeconds);

            TestContext.Progress.WriteLine(
                "LEDGER outbreak-region-denials perSecond before=" + (before / durationSeconds).ToString("0.00") +
                " after=" + (after / durationSeconds).ToString("0.00"));

            Assert.Greater(before / durationSeconds, 15f,
                "the every-frame ask must reproduce the measured ~18 denials/s");
            Assert.LessOrEqual(after / durationSeconds, 2f,
                "a denied ask must defer the next ask so denials stay at or below 2/s");
        }

        private static int CountRegionDenials(float totalRate, float durationSeconds, float frameSeconds,
            float backoffSeconds)
        {
            var rate = OutbreakGate.ResolveSpawnBucketRate(
                true, totalRate, OutbreakGate.DefaultRegionSpawnShare, true);
            var capacity = OutbreakGate.ResolveSpawnBucketCapacity(
                OutbreakGate.DefaultSpawnBudgetCapacity, OutbreakGate.DefaultMinimumSpawnBatch, true);

            var tokens = 0f;
            var lastRefill = 0f;
            var nextAttempt = 0f;
            var denials = 0;
            var steps = (int)Math.Round(durationSeconds / frameSeconds);

            for (var i = 0; i <= steps; i++)
            {
                var t = i * frameSeconds;

                tokens = OutbreakGate.ResolveAvailableTokens(tokens, t, lastRefill, rate, capacity);
                lastRefill = t;

                if (t < nextAttempt) continue;

                var granted = OutbreakGate.ResolveBudgetGrant(tokens, RegionRequestPerEvaluation);

                if (granted <= 0)
                {
                    denials++;
                    nextAttempt = t + backoffSeconds;
                    continue;
                }

                tokens -= granted;
            }

            return denials;
        }

        private static PaceResult Simulate(int startDay, float durationSeconds, float? forcedProgress,
            bool minimumBatch, bool liveWaveDraw)
        {
            var state = new SimulationState(startDay, forcedProgress, minimumBatch, liveWaveDraw);
            var steps = (int)Math.Round(durationSeconds / StepSeconds);

            for (var i = 0; i <= steps; i++)
            {
                var t = i * StepSeconds;
                var step = ResolveStep(state, t);

                AdvanceRegionBucket(state, t, i, step);
                AdvanceWaveBucket(state, t, step);
                CaptureSpawnSamples(state, t);
            }

            state.Result.SpawnedAtEnd = state.Spawned;
            state.Result.RegionPassesAtEnd = state.RegionPasses;
            state.Result.AmbientPassesAtEnd = state.AmbientPasses;
            return state.Result;
        }

        private sealed class SimulationState
        {
            public readonly PaceResult Result = new();
            public readonly int[] RegionCounts = new int[RegionCount];
            public readonly int StartDay;
            public readonly float? ForcedProgress;
            public readonly bool MinimumBatch;
            public readonly bool LiveWaveDraw;
            public readonly int RegionCapacity;
            public readonly int WaveCapacity;

            public float RegionTokens;
            public float RegionLastRefill;
            public float WaveTokens;
            public float WaveLastRefill;
            public int LastAmbientTick = -1;
            public int Spawned;
            public int RegionPasses;
            public int AmbientPasses;

            public SimulationState(int startDay, float? forcedProgress, bool minimumBatch, bool liveWaveDraw)
            {
                StartDay = startDay;
                ForcedProgress = forcedProgress;
                MinimumBatch = minimumBatch;
                LiveWaveDraw = liveWaveDraw;
                RegionCapacity = OutbreakGate.ResolveSpawnBucketCapacity(
                    OutbreakGate.DefaultSpawnBudgetCapacity, OutbreakGate.DefaultMinimumSpawnBatch, true);
                WaveCapacity = OutbreakGate.ResolveSpawnBucketCapacity(
                    OutbreakGate.DefaultSpawnBudgetCapacity, OutbreakGate.DefaultMinimumSpawnBatch, false);
            }
        }

        private readonly struct StepContext
        {
            public readonly int Day;
            public readonly bool Open;
            public readonly float Rate;

            public StepContext(int day, bool open, float rate)
            {
                Day = day;
                Open = open;
                Rate = rate;
            }
        }

        private static StepContext ResolveStep(SimulationState state, float t)
        {
            var day = state.StartDay + (int)(t / DaySeconds);
            var fraction = (float)((t % DaySeconds) / DaySeconds);
            var progress = state.ForcedProgress ??
                           OutbreakGate.ResolveOutbreakProgress(day, fraction, 2, 4f);
            var open = day >= 2;
            var rate = OutbreakGate.ResolveSpawnRefillRate(
                open, progress, OutbreakGate.DefaultTrickleSpawnRate, OutbreakGate.DefaultFullSpawnRate);
            return new StepContext(day, open, rate);
        }

        private static void AdvanceRegionBucket(SimulationState state, float t, int stepIndex, StepContext step)
        {
            var regionRate = OutbreakGate.ResolveSpawnBucketRate(
                step.Open, step.Rate, OutbreakGate.DefaultRegionSpawnShare, true);

            state.RegionTokens = OutbreakGate.ResolveAvailableTokens(
                state.RegionTokens, t, state.RegionLastRefill, regionRate, state.RegionCapacity);
            state.RegionLastRefill = t;

            // One region evaluation every 0.05 s => 5 regions x 4 Hz, matching the streaming tick.
            var regionIndex = stepIndex % RegionCount;
            var deficit = RegionTarget(step.Day) - state.RegionCounts[regionIndex];
            if (deficit <= 0) return;

            var requested = Math.Min(RegionRequestPerEvaluation, deficit);
            var granted = OutbreakGate.ResolveBudgetGrant(state.RegionTokens, requested);
            if (granted <= 0) return;

            state.RegionTokens -= granted;
            state.RegionCounts[regionIndex] += granted;
            state.Spawned += granted;
            state.RegionPasses++;
            if (t <= 60f) state.Result.RegionPassesAt60++;
            if (t <= 300f) state.Result.RegionPassesAt300++;
        }

        private static void AdvanceWaveBucket(SimulationState state, float t, StepContext step)
        {
            var waveRate = OutbreakGate.ResolveSpawnBucketRate(
                step.Open, step.Rate, OutbreakGate.DefaultRegionSpawnShare, false);

            state.WaveTokens = OutbreakGate.ResolveAvailableTokens(
                state.WaveTokens, t, state.WaveLastRefill, waveRate, state.WaveCapacity);
            state.WaveLastRefill = t;

            var ambientTick = (int)Math.Floor(t / AmbientEvaluationSeconds);
            if (ambientTick == state.LastAmbientTick) return;
            state.LastAmbientTick = ambientTick;

            var requested = ResolveAmbientRequest(state.LiveWaveDraw, ambientTick);
            var threshold = state.MinimumBatch
                ? Math.Min(OutbreakGate.DefaultMinimumSpawnBatch, requested)
                : 1;
            if (state.WaveTokens < threshold) return;

            var granted = OutbreakGate.ResolveBudgetGrant(state.WaveTokens, requested);
            if (granted <= 0) return;

            state.WaveTokens -= granted;
            state.Spawned += granted;
            state.AmbientPasses++;
            if (t <= 60f) state.Result.AmbientPassesAt60++;
            if (t <= 300f) state.Result.AmbientPassesAt300++;
        }

        /// <summary>
        ///     The live ambient wave size is a uniform draw from 1..4, so a fixed request of 4 models
        ///     only the worst case (three tokens, two 3 s ticks between waves). Alternating the low
        ///     and high half of that range gives the mean cadence the target talks about.
        /// </summary>
        private static int ResolveAmbientRequest(bool liveWaveDraw, int ambientTick)
        {
            return liveWaveDraw && ambientTick % 2 != 0 ? AmbientRequestLow : AmbientRequestHigh;
        }

        private static void CaptureSpawnSamples(SimulationState state, float t)
        {
            if (Math.Abs(t - 60f) < StepSeconds / 2f) state.Result.SpawnedAt60 = state.Spawned;
            if (Math.Abs(t - 300f) < StepSeconds / 2f) state.Result.SpawnedAt300 = state.Spawned;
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
