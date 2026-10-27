#region

using UnityEngine;

#endregion

namespace Zombera.Systems
{
    // Global outbreak spawn budget. A token bucket refilled from the continuous OutbreakProgress, so a
    // session starts with a trickle and builds through the day instead of releasing a day-2 burst.
    public static partial class OutbreakGate
    {
        /// <summary>Zombies per second granted while the outbreak is at its opening trickle.</summary>
        public const float DefaultTrickleSpawnRate = 0.05f;

        /// <summary>Zombies per second granted once the outbreak ramp completes.</summary>
        public const float DefaultFullSpawnRate = 1.5f;

        /// <summary>Token bucket capacity: how much spawn credit idle time may bank. Small on purpose.</summary>
        public const int DefaultSpawnBudgetCapacity = 3;

        /// <summary>Waves smaller than this wait for the bucket instead of paying a per-wave cost.</summary>
        public const int DefaultMinimumSpawnBatch = 3;

        private const float BudgetSummaryIntervalSeconds = 30f;

        private static float _trickleSpawnRate = DefaultTrickleSpawnRate;
        private static float _fullSpawnRate = DefaultFullSpawnRate;
        private static int _spawnBudgetCapacity = DefaultSpawnBudgetCapacity;
        private static int _minimumSpawnBatch = DefaultMinimumSpawnBatch;

        private static float _spawnTokens;
        private static float _lastBudgetRefillTime;
        private static bool _budgetWasOpen;

        private static int _grantedSinceSummary;
        private static int _deniedSinceSummary;
        private static int _refundedSinceSummary;
        private static float _nextBudgetSummaryTime;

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

        /// <summary>Token bucket capacity, at least 1. Shrinking it also trims the current balance.</summary>
        public static int SpawnBudgetCapacity
        {
            get => _spawnBudgetCapacity;
            set
            {
                _spawnBudgetCapacity = Mathf.Max(1, value);
                if (_spawnTokens > _spawnBudgetCapacity) _spawnTokens = _spawnBudgetCapacity;
            }
        }

        /// <summary>Minimum wave size for the ambient/catch-up/horde paths, at least 1.</summary>
        public static int MinimumSpawnBatch
        {
            get => _minimumSpawnBatch;
            set => _minimumSpawnBatch = Mathf.Max(1, value);
        }

        /// <summary>
        ///     Spawn credit currently available, without consuming or advancing the bucket. Cheap: one clock
        ///     read and arithmetic, no allocation.
        /// </summary>
        public static int AvailableSpawnBudget
        {
            get
            {
                var now = Time.time;
                ResolveSpawnBudgetInputs(now, out var open, out var rate);

                if (!open) return 0;

                var available = ResolveAvailableTokens(
                    _spawnTokens, now, _lastBudgetRefillTime, rate, _spawnBudgetCapacity);

                return Mathf.FloorToInt(available);
            }
        }

        /// <summary>
        ///     Cheap peek used before a wave: true when the bucket holds at least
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
        ///     Requests up to <paramref name="requested" /> spawn credit and consumes only what is granted.
        ///     Grants at most the request and may grant 0. Reads <see cref="Time.time" /> once (scaled game time,
        ///     so pause stops the refill) and allocates nothing except the 30 s summary string.
        /// </summary>
        public static bool TryConsumeSpawnBudget(int requested, out int granted)
        {
            granted = 0;

            if (requested <= 0) return false;

            var now = Time.time;
            ResolveSpawnBudgetInputs(now, out var open, out var rate);

            // A closed gate holds no credit, so opening it cannot release a banked burst.
            if (!open)
            {
                _spawnTokens = 0f;
                _lastBudgetRefillTime = now;
                _deniedSinceSummary++;
                WriteBudgetSummaryIfDue(now, rate);
                return false;
            }

            var available = ResolveAvailableTokens(
                _spawnTokens, now, _lastBudgetRefillTime, rate, _spawnBudgetCapacity);

            _spawnTokens = available;
            _lastBudgetRefillTime = now;

            granted = ResolveBudgetGrant(available, requested);

            if (granted > 0)
            {
                _spawnTokens = Mathf.Max(0f, _spawnTokens - granted);
                _grantedSinceSummary += granted;
            }
            else
            {
                _deniedSinceSummary++;
            }

            WriteBudgetSummaryIfDue(now, rate);
            return granted > 0;
        }

        /// <summary>
        ///     Returns credit for placements that were granted but did not materialise (a failed spawn, a missing
        ///     centre, a caller bailing out after the consume). Never raises the balance above capacity.
        /// </summary>
        public static void RefundSpawnBudget(int refund)
        {
            if (refund <= 0) return;

            _spawnTokens = Mathf.Min(_spawnBudgetCapacity, _spawnTokens + refund);
            _refundedSinceSummary += refund;
        }

        /// <summary>
        ///     Pushes the Boot <c>ZombieManager</c> tunables into the gate without resetting the balance.
        ///     Each value is sanitised by its property setter.
        /// </summary>
        public static void ConfigureSpawnBudget(float trickleRate, float fullRate, int capacity)
        {
            TrickleSpawnRate = trickleRate;
            FullSpawnRate = fullRate;
            SpawnBudgetCapacity = capacity;
        }

        /// <summary>Starts a session with an empty bucket and fresh logging counters.</summary>
        public static void ResetSpawnBudgetForSession()
        {
            _spawnTokens = 0f;
            _lastBudgetRefillTime = Time.time;
            _budgetWasOpen = false;
            _grantedSinceSummary = 0;
            _deniedSinceSummary = 0;
            _refundedSinceSummary = 0;
            _nextBudgetSummaryTime = Time.time + BudgetSummaryIntervalSeconds;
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
        ///     A closed gate is never called, so its refill timestamp can be days stale when the outbreak opens.
        ///     Reset the balance and baseline on every transition into "open" so the first day-2 call starts at
        ///     zero instead of banking the whole dormant period.
        /// </summary>
        private static void ResetBucketOnStateChange(float now, bool open)
        {
            if (!open)
            {
                _spawnTokens = 0f;
                _lastBudgetRefillTime = now;
                _budgetWasOpen = false;
                return;
            }

            if (_budgetWasOpen) return;

            _spawnTokens = 0f;
            _lastBudgetRefillTime = now;
            _budgetWasOpen = true;
        }

        private static void WriteBudgetSummaryIfDue(float now, float rate)
        {
            if (now < _nextBudgetSummaryTime) return;

            _nextBudgetSummaryTime = now + BudgetSummaryIntervalSeconds;

            if (_grantedSinceSummary == 0 && _deniedSinceSummary == 0 && _refundedSinceSummary == 0) return;

            Debug.Log("[OutbreakGate] spawn budget last " + BudgetSummaryIntervalSeconds + "s: granted=" +
                      _grantedSinceSummary + " denied=" + _deniedSinceSummary + " refunded=" +
                      _refundedSinceSummary + " available=" + Mathf.FloorToInt(_spawnTokens) + " rate=" +
                      rate.ToString("0.###") + "/s");

            _grantedSinceSummary = 0;
            _deniedSinceSummary = 0;
            _refundedSinceSummary = 0;
        }

        private static float SanitiseRate(float value, float fallback)
        {
            return float.IsNaN(value) || float.IsInfinity(value) || value < 0f ? fallback : value;
        }
    }
}
