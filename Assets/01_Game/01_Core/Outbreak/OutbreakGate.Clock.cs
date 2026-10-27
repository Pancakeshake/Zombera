#region

using UnityEngine;
using Zombera.Environment;

#endregion

namespace Zombera.Systems
{
    /// <summary>
    ///     Clock resolution for <see cref="OutbreakGate" />. A live cached clock is read directly and never
    ///     rescanned; a missing one is taken from <see cref="DayNightController.Instance" />; only when neither
    ///     exists is the scene searched, and then at most once per resolve interval.
    /// </summary>
    public static partial class OutbreakGate
    {
        private const float ClockResolveIntervalSeconds = 1f;

        private static DayNightController _clock;
        private static float _nextClockResolveAt;
        private static int _cachedDay = 1;
        private static bool _hasClock;

        private static bool _loggedMissingClock;

        /// <summary>
        ///     Pure scan policy: a live cached clock or a live <see cref="DayNightController.Instance" /> is
        ///     always enough, so only "no clock at all" may scan - and no more often than the resolve interval.
        /// </summary>
        public static bool ShouldRescan(bool hasLiveClock, bool hasInstance, float now, float nextResolveAt)
        {
            if (hasLiveClock) return false;
            if (hasInstance) return false;
            return now >= nextResolveAt;
        }

        private static void ResolveClockIfStale()
        {
            EnsureCommandLineAppliedOnce();

            if (TryReadLiveClock()) return;

            var now = Time.unscaledTime;
            var instance = DayNightController.Instance;

            if (ShouldRescan(false, instance != null, now, _nextClockResolveAt))
            {
                _nextClockResolveAt = now + ClockResolveIntervalSeconds;

                if (TryAdoptClock(Object.FindFirstObjectByType<DayNightController>())) return;

                NoteClockMissing();
                return;
            }

            if (TryAdoptClock(instance)) return;

            // Still inside the resolve window: no scan and no new log, so fail-open stays one warning per outage.
        }

        private static bool TryReadLiveClock()
        {
            if (_clock == null) return false;

            _cachedDay = _clock.DayNumber;
            return true;
        }

        private static bool TryAdoptClock(DayNightController clock)
        {
            if (clock == null) return false;

            _clock = clock;
            _cachedDay = clock.DayNumber;
            _hasClock = true;
            _loggedMissingClock = false;
            return true;
        }

        private static void NoteClockMissing()
        {
            _hasClock = false;

            if (_loggedMissingClock) return;

            _loggedMissingClock = true;
            Debug.LogWarning(
                "[OutbreakGate] No DayNightController in the loaded scene - outbreak gate failing OPEN at full " +
                "spawn rate until a clock exists.");
        }
    }
}
