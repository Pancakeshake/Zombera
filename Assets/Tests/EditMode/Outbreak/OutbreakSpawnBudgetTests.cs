// OutbreakSpawnBudgetTests.cs
// EditMode matrix for the pure token-bucket rules behind the global spawn budget. No scene, no Time.

using NUnit.Framework;
using Zombera.Systems;

namespace Zombera.Tests.EditMode.Outbreak
{
    public sealed class OutbreakSpawnBudgetTests
    {
        private float _savedTrickle;
        private float _savedFull;
        private int _savedCapacity;
        private int _savedBatch;
        private float _savedShare;

        [SetUp]
        public void SetUp()
        {
            _savedTrickle = OutbreakGate.TrickleSpawnRate;
            _savedFull = OutbreakGate.FullSpawnRate;
            _savedCapacity = OutbreakGate.SpawnBudgetCapacity;
            _savedBatch = OutbreakGate.MinimumSpawnBatch;
            _savedShare = OutbreakGate.RegionSpawnShare;

            OutbreakGate.ConfigureSpawnBudget(
                OutbreakGate.DefaultTrickleSpawnRate,
                OutbreakGate.DefaultFullSpawnRate,
                OutbreakGate.DefaultSpawnBudgetCapacity);
            OutbreakGate.MinimumSpawnBatch = OutbreakGate.DefaultMinimumSpawnBatch;
            OutbreakGate.RegionSpawnShare = OutbreakGate.DefaultRegionSpawnShare;
        }

        [TearDown]
        public void TearDown()
        {
            OutbreakGate.ConfigureSpawnBudget(_savedTrickle, _savedFull, _savedCapacity, _savedShare);
            OutbreakGate.MinimumSpawnBatch = _savedBatch;
        }

        [Test]
        public void Refill_AccumulatesAtTheRateForElapsedTime()
        {
            Assert.AreEqual(1f, OutbreakGate.ResolveAvailableTokens(0f, 20f, 0f, 0.05f, 3f), 0.0001f);
            Assert.AreEqual(2.5f, OutbreakGate.ResolveAvailableTokens(1.5f, 20f, 0f, 0.05f, 3f), 0.0001f);
        }

        [Test]
        public void Capacity_CapsIdleTime_SoNoBurstIsBanked()
        {
            Assert.AreEqual(3f, OutbreakGate.ResolveAvailableTokens(0f, 600f, 0f, 0.05f, 3f), 0.0001f);
            Assert.AreEqual(3f, OutbreakGate.ResolveAvailableTokens(3f, 900f, 800f, 1.5f, 3f), 0.0001f);
        }

        [Test]
        public void Refill_NeverGoesBackwards_WhenTimeStalls()
        {
            Assert.AreEqual(1.2f, OutbreakGate.ResolveAvailableTokens(1.2f, 10f, 12f, 1.5f, 3f), 0.0001f);
        }

        [Test]
        public void ClosedGate_RefillsAtZero()
        {
            Assert.AreEqual(0f, OutbreakGate.ResolveSpawnRefillRate(false, 1f, 0.05f, 1.5f), 0.0001f);
            Assert.AreEqual(0.05f, OutbreakGate.ResolveSpawnRefillRate(true, 0f, 0.05f, 1.5f), 0.0001f);
            Assert.AreEqual(0.75f, OutbreakGate.ResolveSpawnRefillRate(true, 0.5f, 0.05f, 1.5f), 0.0001f);
            Assert.AreEqual(1.5f, OutbreakGate.ResolveSpawnRefillRate(true, 1f, 0.05f, 1.5f), 0.0001f);
        }

        [Test]
        public void Grant_IsNeverMoreThanRequested_AndWholeZombiesOnly()
        {
            Assert.AreEqual(2, OutbreakGate.ResolveBudgetGrant(2.9f, 8));
            Assert.AreEqual(0, OutbreakGate.ResolveBudgetGrant(0.99f, 8));
            Assert.AreEqual(2, OutbreakGate.ResolveBudgetGrant(3.5f, 2));
            Assert.AreEqual(0, OutbreakGate.ResolveBudgetGrant(3f, 0));
            Assert.AreEqual(0, OutbreakGate.ResolveBudgetGrant(float.NaN, 4));
        }

        [Test]
        public void OpeningTrickle_GrantsOnlyAHandful()
        {
            var tokens = 0f;
            var now = 0f;
            var granted = 0;

            for (var second = 1; second <= 60; second++)
            {
                var next = OutbreakGate.ResolveAvailableTokens(tokens, second, now, 0.05f, 3f);
                var batch = OutbreakGate.ResolveBudgetGrant(next, 4);

                tokens = next - batch;
                now = second;
                granted += batch;
            }

            Assert.LessOrEqual(granted, 5);
            Assert.AreEqual(3, granted);
        }

        [Test]
        public void Settings_SanitiseToSaneDefaults()
        {
            OutbreakGate.TrickleSpawnRate = float.NaN;
            OutbreakGate.FullSpawnRate = -2f;
            OutbreakGate.SpawnBudgetCapacity = 0;
            OutbreakGate.MinimumSpawnBatch = 0;
            OutbreakGate.RegionSpawnShare = float.NaN;

            Assert.AreEqual(OutbreakGate.DefaultTrickleSpawnRate, OutbreakGate.TrickleSpawnRate, 0.0001f);
            Assert.AreEqual(OutbreakGate.DefaultFullSpawnRate, OutbreakGate.FullSpawnRate, 0.0001f);
            Assert.AreEqual(1, OutbreakGate.SpawnBudgetCapacity);
            Assert.AreEqual(1, OutbreakGate.MinimumSpawnBatch);
            Assert.AreEqual(OutbreakGate.DefaultRegionSpawnShare, OutbreakGate.RegionSpawnShare, 0.0001f);
        }

        [Test]
        public void RegionShare_IsClampedToUnitInterval()
        {
            Assert.AreEqual(0f, OutbreakGate.ResolveRegionSpawnShare(-3f), 0.0001f);
            Assert.AreEqual(0f, OutbreakGate.ResolveRegionSpawnShare(float.NegativeInfinity), 0.0001f);
            Assert.AreEqual(1f, OutbreakGate.ResolveRegionSpawnShare(4f), 0.0001f);
            Assert.AreEqual(0.25f, OutbreakGate.ResolveRegionSpawnShare(0.25f), 0.0001f);
        }

        [Test]
        public void SplitRates_AlwaysAddUpToTheSingleBucketRate()
        {
            var total = OutbreakGate.ResolveSpawnRefillRate(true, 1f, 0.05f, 1.5f);

            foreach (var share in new[] { 0f, 0.1f, 0.5f, 0.75f, 1f })
            {
                var region = OutbreakGate.ResolveSpawnBucketRate(true, total, share, true);
                var wave = OutbreakGate.ResolveSpawnBucketRate(true, total, share, false);

                Assert.AreEqual(total * share, region, 0.0001f);
                Assert.AreEqual(total * (1f - share), wave, 0.0001f);
                Assert.AreEqual(total, region + wave, 0.0001f);
            }
        }

        [Test]
        public void ClosedGate_StarvesBothBuckets()
        {
            Assert.AreEqual(0f, OutbreakGate.ResolveSpawnBucketRate(false, 1.5f, 0.5f, true), 0f);
            Assert.AreEqual(0f, OutbreakGate.ResolveSpawnBucketRate(false, 1.5f, 0.5f, false), 0f);
        }

        [Test]
        public void WaveBucket_BanksTwoMinimumBatches()
        {
            Assert.AreEqual(6, OutbreakGate.ResolveSpawnBucketCapacity(3, 3, false));
            Assert.AreEqual(16, OutbreakGate.ResolveSpawnBucketCapacity(2, 8, false));
            Assert.AreEqual(16, OutbreakGate.ResolveSpawnBucketCapacity(10, 8, false));
            Assert.AreEqual(2, OutbreakGate.ResolveSpawnBucketCapacity(0, 0, false));
        }

        [Test]
        public void WaveBucket_NeverBanksLessThanTheConfiguredCapacity()
        {
            Assert.AreEqual(10, OutbreakGate.ResolveSpawnBucketCapacity(10, 3, false));
            Assert.AreEqual(6, OutbreakGate.WaveSpawnBudgetCapacity);
        }

        [Test]
        public void RegionBucket_StaysSmallEvenWhenTheWaveCapacityGrows()
        {
            Assert.AreEqual(OutbreakGate.DefaultSpawnBudgetCapacity,
                OutbreakGate.ResolveSpawnBucketCapacity(10, 8, true));
        }

        [Test]
        public void SustainedRegionDemand_CannotStarveAWave()
        {
            const float totalRate = 1.5f;
            const float share = 0.5f;
            const float step = 0.05f;

            var waveRate = OutbreakGate.ResolveSpawnBucketRate(true, totalRate, share, false);
            var waveCapacity = OutbreakGate.ResolveSpawnBucketCapacity(3, 3, false);
            var regionRate = OutbreakGate.ResolveSpawnBucketRate(true, totalRate, share, true);

            var regionTokens = 0f;
            var regionLast = 0f;
            var waveTokens = 0f;
            var waveLast = 0f;
            var waveFiredAt = -1f;

            // Region top-ups demand 4 every streaming tick, exactly like RegionZombieMaterializer.
            for (var i = 0; i <= 400; i++)
            {
                var t = i * step;

                regionTokens = OutbreakGate.ResolveAvailableTokens(regionTokens, t, regionLast, regionRate, 3f);
                regionLast = t;
                regionTokens -= OutbreakGate.ResolveBudgetGrant(regionTokens, 4);

                waveTokens = OutbreakGate.ResolveAvailableTokens(
                    waveTokens, t, waveLast, waveRate, waveCapacity);
                waveLast = t;

                if (waveFiredAt >= 0f || waveTokens < OutbreakGate.DefaultMinimumSpawnBatch) continue;

                waveFiredAt = t;
                waveTokens -= OutbreakGate.ResolveBudgetGrant(waveTokens, 4);
            }

            Assert.Greater(waveRate, 0f, "the wave bucket must have a refill rate of its own");
            Assert.GreaterOrEqual(waveFiredAt, 0f,
                "the wave bucket never reached a full batch while region top-ups were draining theirs");
            Assert.LessOrEqual(waveFiredAt,
                OutbreakGate.DefaultMinimumSpawnBatch / waveRate + step,
                "a wave must fire within minimumBatch / ((1-share) x rate) seconds");
        }

        [Test]
        public void SustainedWaveDemand_CannotStarveRegionTopUps()
        {
            const float totalRate = 1.5f;
            const float share = 0.5f;
            const float step = 0.05f;

            var waveRate = OutbreakGate.ResolveSpawnBucketRate(true, totalRate, share, false);
            var waveCapacity = OutbreakGate.ResolveSpawnBucketCapacity(3, 3, false);
            var regionRate = OutbreakGate.ResolveSpawnBucketRate(true, totalRate, share, true);
            var regionCapacity = OutbreakGate.ResolveSpawnBucketCapacity(3, 3, true);

            var regionTokens = 0f;
            var regionLast = 0f;
            var waveTokens = 0f;
            var waveLast = 0f;
            var regionFiredAt = -1f;

            // Waves demand 4 every 3 s; region top-ups must still receive credit every step.
            for (var i = 0; i <= 400; i++)
            {
                var t = i * step;

                waveTokens = OutbreakGate.ResolveAvailableTokens(
                    waveTokens, t, waveLast, waveRate, waveCapacity);
                waveLast = t;
                if (i % 60 == 0) waveTokens -= OutbreakGate.ResolveBudgetGrant(waveTokens, 4);

                regionTokens = OutbreakGate.ResolveAvailableTokens(
                    regionTokens, t, regionLast, regionRate, regionCapacity);
                regionLast = t;

                if (regionFiredAt < 0f && regionTokens >= 1f)
                {
                    regionFiredAt = t;
                    regionTokens -= OutbreakGate.ResolveBudgetGrant(regionTokens, 4);
                }
            }

            Assert.GreaterOrEqual(regionFiredAt, 0f,
                "the region bucket never received credit while waves drained theirs");
            Assert.LessOrEqual(regionFiredAt, 1f / regionRate + step,
                "a region top-up must fire within 1 / (share x rate) seconds");
        }

        [Test]
        public void SplitBuckets_TotalGrantsMatchTheSingleBucketPace()
        {
            const float totalRate = 1.5f;
            const float share = 0.5f;
            const float step = 0.05f;
            const float duration = 300f;

            var regionRate = OutbreakGate.ResolveSpawnBucketRate(true, totalRate, share, true);
            var waveRate = OutbreakGate.ResolveSpawnBucketRate(true, totalRate, share, false);
            var regionCapacity = OutbreakGate.ResolveSpawnBucketCapacity(3, 3, true);
            var waveCapacity = OutbreakGate.ResolveSpawnBucketCapacity(3, 3, false);

            var regionTokens = 0f;
            var regionLast = 0f;
            var waveTokens = 0f;
            var waveLast = 0f;
            var totalGranted = 0;

            for (var i = 0; i <= (int)(duration / step); i++)
            {
                var t = i * step;

                regionTokens = OutbreakGate.ResolveAvailableTokens(
                    regionTokens, t, regionLast, regionRate, regionCapacity);
                regionLast = t;

                var regionGranted = OutbreakGate.ResolveBudgetGrant(regionTokens, 4);
                regionTokens -= regionGranted;
                totalGranted += regionGranted;

                waveTokens = OutbreakGate.ResolveAvailableTokens(
                    waveTokens, t, waveLast, waveRate, waveCapacity);
                waveLast = t;

                if (i % 60 != 0) continue;

                var waveGranted = OutbreakGate.ResolveBudgetGrant(waveTokens, 4);
                waveTokens -= waveGranted;
                totalGranted += waveGranted;
            }

            var expected = totalRate * duration;

            // One batch of slack per bucket covers the credit still banked when the window closes.
            Assert.AreEqual(expected, totalGranted, 2 * OutbreakGate.DefaultMinimumSpawnBatch,
                "the two buckets together must spend the same pace the single bucket did");
        }

    }
}
