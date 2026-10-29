#region

using UnityEngine;

#endregion

namespace Zombera.Systems
{
    // Global outbreak spawn budget. Token buckets refilled from the continuous OutbreakProgress, so a
    // session starts with a trickle and builds through the day instead of releasing a day-2 burst.
    //
    // TWO BUCKETS, ONE PACE. The total refill rate is split by RegionSpawnShare: region top-ups draw
    // from the region bucket, and every wave path (ambient, catch-up, horde pulse, event horde) draws
    // from the wave bucket. With one shared bucket a region pass every streaming tick drained the
    // trickle one token at a time and the wave paths never saw a full MinimumSpawnBatch.
    public static partial class OutbreakGate
    {
        /// <summary>Zombies per second granted while the outbreak is at its opening trickle.</summary>
        public const float DefaultTrickleSpawnRate = 0.05f;

        /// <summary>Zombies per second granted once the outbreak ramp completes.</summary>
        /// <remarks>
        ///     1.5/s x (1 - <see cref="DefaultRegionSpawnShare" />) = 0.75 wave tokens/s at progress 1, i.e. one
        ///     <see cref="DefaultMinimumSpawnBatch" /> every 4 s. The 0.577/s in the round-7 player log is this
        ///     same rate scaled by day progress (~0.385), not a different default: Boot.unity does not serialize
        ///     any outbreak field, so this constant is what the player runs.
        /// </remarks>
        public const float DefaultFullSpawnRate = 1.5f;

        /// <summary>
        ///     How long a denied region top-up waits before asking the region bucket again. Bounds denial spam
        ///     to at most 1 / 0.5 s = 2 asks/s instead of one per frame.
        /// </summary>
        public const float DefaultRegionDeniedBackoffSeconds = 0.5f;

        /// <summary>Token bucket capacity: how much spawn credit idle time may bank. Small on purpose.</summary>
        public const int DefaultSpawnBudgetCapacity = 3;

        /// <summary>Waves smaller than this wait for the bucket instead of paying a per-wave cost.</summary>
        public const int DefaultMinimumSpawnBatch = 3;

        /// <summary>Fraction of the total refill rate reserved for region top-ups.</summary>
        public const float DefaultRegionSpawnShare = 0.5f;

        private const float BudgetSummaryIntervalSeconds = 30f;

        private static float _trickleSpawnRate = DefaultTrickleSpawnRate;
        private static float _fullSpawnRate = DefaultFullSpawnRate;
        private static int _spawnBudgetCapacity = DefaultSpawnBudgetCapacity;
        private static int _minimumSpawnBatch = DefaultMinimumSpawnBatch;
        private static float _regionSpawnShare = DefaultRegionSpawnShare;

        private static SpawnBucket _waveBucket;
        private static SpawnBucket _regionBucket;
        private static bool _budgetWasOpen;

        private static int _grantedSinceSummary;
        private static int _regionGrantedSinceSummary;
        private static int _deniedSinceSummary;
        private static int _regionDeniedSinceSummary;
        private static int _refundedSinceSummary;
        private static int _regionRefundedSinceSummary;
        private static float _nextBudgetSummaryTime;

        /// <summary>One banked-credit bucket: its balance and the time that balance was last resolved.</summary>
        private struct SpawnBucket
        {
            public float Tokens;
            public float LastRefillTime;
        }

        /// <summary>Opening refill rate in zombies per second. NaN and negatives fall back to the default.</summary>
        public static float TrickleSpawnRate
        {
            get => _trickleSpawnRate;
            set => _trickleSpawnRate = SanitiseRate(value, DefaultTrickleSpawnRate);
        }

        /// <summary>Full-outbreak refill rate in zombies per second. NaN and negatives fall back to the default.</summary>
        public static float FullSpawnRate
        {
            get => _fullSpawnRate;
            set => _fullSpawnRate = SanitiseRate(value, DefaultFullSpawnRate);
        }

        /// <summary>Token bucket capacity, at least 1. Shrinking it also trims the current balances.</summary>
        public static int SpawnBudgetCapacity
        {
            get => _spawnBudgetCapacity;
            set
            {
                _spawnBudgetCapacity = Mathf.Max(1, value);
                TrimBucketsToCapacity();
            }
        }

        /// <summary>Minimum wave size for the ambient/catch-up/horde paths, at least 1.</summary>
        public static int MinimumSpawnBatch
        {
            get => _minimumSpawnBatch;
            set
            {
                _minimumSpawnBatch = Mathf.Max(1, value);
                TrimBucketsToCapacity();
            }
        }

        /// <summary>
        ///     Share of the total refill rate that region top-ups may spend, clamped to [0,1]. NaN falls back to
        ///     <see cref="DefaultRegionSpawnShare" />. A share of 0 starves region top-ups, a share of 1 starves waves.
        /// </summary>
        public static float RegionSpawnShare
        {
            get => _regionSpawnShare;
            set => _regionSpawnShare = ResolveRegionSpawnShare(value);
        }

        /// <summary>Effective capacity of the wave bucket: at least two full <see cref="MinimumSpawnBatch" />es.</summary>
        public static int WaveSpawnBudgetCapacity =>
            ResolveSpawnBucketCapacity(_spawnBudgetCapacity, _minimumSpawnBatch, false);

        /// <summary>Effective capacity of the region bucket (fixed and small, so top-ups cannot bank a burst).</summary>
        public static int RegionSpawnBudgetCapacity =>
            ResolveSpawnBucketCapacity(_spawnBudgetCapacity, _minimumSpawnBatch, true);

        /// <summary>
        ///     Wave spawn credit currently available, without consuming or advancing the bucket. Cheap: one clock
        ///     read and arithmetic, no allocation.
        /// </summary>
        public static int AvailableSpawnBudget => ResolveAvailableBucket(false);

        /// <summary>
        ///     Region spawn credit currently available, without consuming or advancing the bucket. Cheap: one clock
        ///     read and arithmetic, no allocation.
        /// </summary>
        public static int AvailableRegionSpawnBudget => ResolveAvailableBucket(true);

        /// <summary>
        ///     Cheap peek used before a wave: true when the wave bucket holds at least
        ///     <c>min(minimumBatch, requested)</c> whole zombies. Never consumes.
        /// </summary>
        public static bool IsSpawnBudgetReady(int requested, int minimumBatch)
        {
            if (requested <= 0) return false;

            var batch = Mathf.Max(1, minimumBatch);
            var threshold = Mathf.Min(batch, requested);

            return AvailableSpawnBudget >= threshold;
        }

        /// <summary>
        ///     Requests up to <paramref name="requested" /> WAVE spawn credit and consumes only what is granted.
        ///     Grants at most the request and may grant 0. Reads <see cref="Time.time" /> once (scaled game time,
        ///     so pause stops the refill) and allocates nothing except the 30 s summary string.
        /// </summary>
        public static bool TryConsumeSpawnBudget(int requested, out int granted)
        {
            return TryConsumeFromBucket(false, requested, out granted);
        }

        /// <summary>
        ///     Requests up to <paramref name="requested" /> REGION spawn credit and consumes only what is granted.
        ///     Only region top-ups may call this; waves keep using <see cref="TryConsumeSpawnBudget" /> so the two
        ///     demand sources cannot drain each other's credit.
        /// </summary>
        public static bool TryConsumeRegionSpawnBudget(int requested, out int granted)
        {
            return TryConsumeFromBucket(true, requested, out granted);
        }

        /// <summary>
        ///     Returns WAVE credit for placements that were granted but did not materialise (a failed spawn, a
        ///     missing centre, a caller bailing out after the consume). Never raises the balance above capacity.
        /// </summary>
        public static void RefundSpawnBudget(int refund)
        {
            RefundBucket(false, refund);
        }

        /// <summary>Returns REGION credit to the region bucket. Never raises the balance above its capacity.</summary>
        public static void RefundRegionSpawnBudget(int refund)
        {
            RefundBucket(true, refund);
        }

        /// <summary>
        ///     Pushes the Boot <c>ZombieManager</c> tunables into the gate without resetting the balances.
        ///     Each value is sanitised by its property setter.
        /// </summary>
        public static void ConfigureSpawnBudget(float trickleRate, float fullRate, int capacity)
        {
            ConfigureSpawnBudget(trickleRate, fullRate, capacity, _regionSpawnShare);
        }

        /// <summary>
        ///     Pushes the Boot <c>ZombieManager</c> tunables into the gate without resetting the balances.
        ///     Each value is sanitised by its property setter.
        /// </summary>
        public static void ConfigureSpawnBudget(float trickleRate, float fullRate, int capacity, float regionShare)
        {
            TrickleSpawnRate = trickleRate;
            FullSpawnRate = fullRate;
            SpawnBudgetCapacity = capacity;
            RegionSpawnShare = regionShare;
        }

        /// <summary>Starts a session with empty buckets and fresh logging counters.</summary>
        public static void ResetSpawnBudgetForSession()
        {
            var now = Time.time;

            _waveBucket = default;
            _regionBucket = default;
            _waveBucket.LastRefillTime = now;
            _regionBucket.LastRefillTime = now;

            _budgetWasOpen = false;
            _grantedSinceSummary = 0;
            _regionGrantedSinceSummary = 0;
            _deniedSinceSummary = 0;
            _regionDeniedSinceSummary = 0;
            _refundedSinceSummary = 0;
            _regionRefundedSinceSummary = 0;
            _nextBudgetSummaryTime = now + BudgetSummaryIntervalSeconds;
        }

        /// <summary>
        ///     Pure refill rule: credit grows at <paramref name="ratePerSecond" /> for the elapsed time and is
        ///     capped at <paramref name="capacity" />. Invalid inputs are treated as zero rather than NaN.
        /// </summary>
        public static float ResolveAvailableTokens(float tokens, float now, float lastRefill,
            float ratePerSecond, float capacity)
        {
            var safeCapacity = float.IsNaN(capacity) ? 0f : Mathf.Max(0f, capacity);
            var capped = float.IsNaN(tokens) ? 0f : Mathf.Clamp(tokens, 0f, safeCapacity);

            if (float.IsNaN(now) || float.IsNaN(lastRefill)) return capped;

            var elapsed = Mathf.Max(0f, now - lastRefill);
            var rate = float.IsNaN(ratePerSecond) ? 0f : Mathf.Max(0f, ratePerSecond);

            return Mathf.Min(safeCapacity, capped + elapsed * rate);
        }

        /// <summary>Pure grant rule: whole zombies only, never more than requested or available.</summary>
        public static int ResolveBudgetGrant(float availableTokens, int requested)
        {
            if (requested <= 0 || float.IsNaN(availableTokens) || availableTokens < 1f) return 0;

            return Mathf.Min(requested, Mathf.FloorToInt(availableTokens));
        }

        /// <summary>
        ///     Pure refill-rate rule: zero while the gate is closed, otherwise
        ///     <c>max(trickleRate, fullRate * progress)</c>.
        /// </summary>
        public static float ResolveSpawnRefillRate(bool outbreakOpen, float outbreakProgress, float trickleRate,
            float fullRate)
        {
            if (!outbreakOpen) return 0f;

            var trickle = SanitiseRate(trickleRate, DefaultTrickleSpawnRate);
            var full = SanitiseRate(fullRate, DefaultFullSpawnRate);
            var progress = float.IsNaN(outbreakProgress) ? 1f : Mathf.Clamp01(outbreakProgress);

            return Mathf.Max(trickle, full * progress);
        }

        /// <summary>Pure share rule: NaN falls back to half, everything else is clamped to [0,1].</summary>
        public static float ResolveRegionSpawnShare(float share)
        {
            return float.IsNaN(share) ? DefaultRegionSpawnShare : Mathf.Clamp01(share);
        }

        /// <summary>
        ///     Pure split rule: the region bucket earns <c>totalRate * share</c> and the wave bucket earns the
        ///     remaining <c>totalRate * (1 - share)</c>, so together they always earn exactly the total rate.
        ///     Both are zero while the gate is closed.
        /// </summary>
        public static float ResolveSpawnBucketRate(bool outbreakOpen, float totalRate, float regionShare,
            bool regionBucket)
        {
            if (!outbreakOpen) return 0f;

            var safeTotal = float.IsNaN(totalRate) || totalRate < 0f ? 0f : totalRate;
            var share = ResolveRegionSpawnShare(regionShare);

            return regionBucket ? safeTotal * share : safeTotal * (1f - share);
        }

        /// <summary>
        ///     Pure capacity rule. The region bucket is small and fixed at <see cref="DefaultSpawnBudgetCapacity" />.
        ///     The wave bucket banks TWO full batches (and never less than the configured capacity).
        /// </summary>
        /// <remarks>
        ///     ONE batch is not enough even though it makes a batch reachable: the ambient wave path only
        ///     evaluates every <c>ambientSpawnEvaluationIntervalSeconds</c> (3 s), so a one-batch bucket sits
        ///     at its cap between evaluations and the wave path spends at most batch / 6 s (0.5/s at the
        ///     defaults) instead of its 0.75/s share. Measured in OutbreakPaceSimulationTests: one batch left
        ///     the combined pace at 374 of 450 zombies per 300 s (17% short). Two batches restore 1.5/s and the
        ///     4-5 s ambient cadence the brief asks for.
        /// </remarks>
        public static int ResolveSpawnBucketCapacity(int capacity, int minimumBatch, bool regionBucket)
        {
            if (regionBucket) return Mathf.Max(1, DefaultSpawnBudgetCapacity);

            return Mathf.Max(Mathf.Max(1, capacity), Mathf.Max(1, minimumBatch) * 2);
        }

        private static void ResolveSpawnBudgetInputs(float now, out bool open, out float rate)
        {
            ResolveClockIfStale();

            if (!_hasClock || _clock == null)
            {
                // Fail open, like the rest of the gate: no clock means full rate.
                open = true;
                rate = ResolveSpawnRefillRate(true, 1f, _trickleSpawnRate, _fullSpawnRate);
                ResetBucketOnStateChange(now, open);
                return;
            }

            open = AllowsSpawningOnDay(_cachedDay);

            var progress = ResolveOutbreakProgress(
                _cachedDay, _clock.NormalizedTime, OutbreakStartDay, RampDays);

            rate = ResolveSpawnRefillRate(open, progress, _trickleSpawnRate, _fullSpawnRate);
            ResetBucketOnStateChange(now, open);
        }

        /// <summary>
        ///     A closed gate is never called, so its refill timestamps can be days stale when the outbreak opens.
        ///     Reset both balances and baselines on every transition into "open" so the first day-2 call starts at
        ///     zero instead of banking the whole dormant period.
        /// </summary>
        private static void ResetBucketOnStateChange(float now, bool open)
        {
            if (!open)
            {
                _waveBucket.Tokens = 0f;
                _waveBucket.LastRefillTime = now;
                _regionBucket.Tokens = 0f;
                _regionBucket.LastRefillTime = now;
                _budgetWasOpen = false;
                return;
            }

            if (_budgetWasOpen) return;

            _waveBucket.Tokens = 0f;
            _waveBucket.LastRefillTime = now;
            _regionBucket.Tokens = 0f;
            _regionBucket.LastRefillTime = now;
            _budgetWasOpen = true;
        }

        private static int ResolveAvailableBucket(bool regionBucket)
        {
            var now = Time.time;
            ResolveSpawnBudgetInputs(now, out var open, out var totalRate);

            if (!open) return 0;

            var rate = ResolveSpawnBucketRate(open, totalRate, _regionSpawnShare, regionBucket);
            var capacity = ResolveSpawnBucketCapacity(_spawnBudgetCapacity, _minimumSpawnBatch, regionBucket);

            if (regionBucket)
            {
                var regionAvailable = ResolveAvailableTokens(
                    _regionBucket.Tokens, now, _regionBucket.LastRefillTime, rate, capacity);
                return Mathf.FloorToInt(regionAvailable);
            }

            var waveAvailable = ResolveAvailableTokens(
                _waveBucket.Tokens, now, _waveBucket.LastRefillTime, rate, capacity);

            return Mathf.FloorToInt(waveAvailable);
        }

        private static bool TryConsumeFromBucket(bool regionBucket, int requested, out int granted)
        {
            granted = 0;

            if (requested <= 0) return false;

            var now = Time.time;
            ResolveSpawnBudgetInputs(now, out var open, out var totalRate);

            var rate = ResolveSpawnBucketRate(open, totalRate, _regionSpawnShare, regionBucket);
            var capacity = ResolveSpawnBucketCapacity(_spawnBudgetCapacity, _minimumSpawnBatch, regionBucket);

            var bucket = regionBucket ? _regionBucket : _waveBucket;

            // A closed gate holds no credit, so opening it cannot release a banked burst.
            if (!open)
            {
                bucket.Tokens = 0f;
                bucket.LastRefillTime = now;
                StoreBucket(regionBucket, bucket);

                if (regionBucket) _regionDeniedSinceSummary++;
                else _deniedSinceSummary++;

                WriteBudgetSummaryIfDue(now, totalRate);
                return false;
            }

            var available = ResolveAvailableTokens(
                bucket.Tokens, now, bucket.LastRefillTime, rate, capacity);

            bucket.Tokens = available;
            bucket.LastRefillTime = now;

            granted = ResolveBudgetGrant(available, requested);

            if (granted > 0)
            {
                bucket.Tokens = Mathf.Max(0f, bucket.Tokens - granted);

                if (regionBucket) _regionGrantedSinceSummary += granted;
                else _grantedSinceSummary += granted;
            }
            else if (regionBucket)
            {
                _regionDeniedSinceSummary++;
            }
            else
            {
                _deniedSinceSummary++;
            }

            StoreBucket(regionBucket, bucket);

            WriteBudgetSummaryIfDue(now, totalRate);
            return granted > 0;
        }

        private static void RefundBucket(bool regionBucket, int refund)
        {
            if (refund <= 0) return;

            var capacity = ResolveSpawnBucketCapacity(_spawnBudgetCapacity, _minimumSpawnBatch, regionBucket);

            var bucket = regionBucket ? _regionBucket : _waveBucket;
            bucket.Tokens = Mathf.Min(capacity, bucket.Tokens + refund);
            StoreBucket(regionBucket, bucket);

            if (regionBucket) _regionRefundedSinceSummary += refund;
            else _refundedSinceSummary += refund;
        }

        private static void StoreBucket(bool regionBucket, SpawnBucket bucket)
        {
            if (regionBucket) _regionBucket = bucket;
            else _waveBucket = bucket;
        }

        private static void TrimBucketsToCapacity()
        {
            _waveBucket.Tokens = Mathf.Min(
                _waveBucket.Tokens, ResolveSpawnBucketCapacity(_spawnBudgetCapacity, _minimumSpawnBatch, false));
            _regionBucket.Tokens = Mathf.Min(
                _regionBucket.Tokens, ResolveSpawnBucketCapacity(_spawnBudgetCapacity, _minimumSpawnBatch, true));
        }

        private static void WriteBudgetSummaryIfDue(float now, float rate)
        {
            if (now < _nextBudgetSummaryTime) return;

            _nextBudgetSummaryTime = now + BudgetSummaryIntervalSeconds;

            if (_grantedSinceSummary == 0 && _regionGrantedSinceSummary == 0 && _deniedSinceSummary == 0 &&
                _regionDeniedSinceSummary == 0 && _refundedSinceSummary == 0 && _regionRefundedSinceSummary == 0)
                return;

            Debug.Log("[OutbreakGate] spawn budget last " + BudgetSummaryIntervalSeconds + "s: waveGranted=" +
                      _grantedSinceSummary + " regionGranted=" + _regionGrantedSinceSummary + " waveDenied=" +
                      _deniedSinceSummary + " regionDenied=" + _regionDeniedSinceSummary + " refunded=" +
                      (_refundedSinceSummary + _regionRefundedSinceSummary) + " available=" +
                      Mathf.FloorToInt(_waveBucket.Tokens) + "/" + Mathf.FloorToInt(_regionBucket.Tokens) +
                      " rate=" + rate.ToString("0.###") + "/s share=" + _regionSpawnShare.ToString("0.##"));

            _grantedSinceSummary = 0;
            _regionGrantedSinceSummary = 0;
            _deniedSinceSummary = 0;
            _regionDeniedSinceSummary = 0;
            _refundedSinceSummary = 0;
            _regionRefundedSinceSummary = 0;
        }

        private static float SanitiseRate(float value, float fallback)
        {
            return float.IsNaN(value) || float.IsInfinity(value) || value < 0f ? fallback : value;
        }
    }
}
