using System;
using System.Collections.Generic;

namespace Zombera.Combat
{
    /// <summary>
    ///     Per-unit swing ownership. Pure: every method takes <c>now</c>, so the caller supplies the scaled
    ///     clock and this class never reads <c>Time.*</c>.
    /// </summary>
    public sealed class CombatSwingClock
    {
        private readonly Dictionary<int, SwingWindow> _windows = new();

        /// <summary>
        ///     Starts a swing for <paramref name="unitKey" /> unless one is already running. The hit offset is
        ///     clamped into the swing, so a hit can never be scheduled outside the animation it belongs to.
        /// </summary>
        public bool TryBeginSwing(int unitKey, float now, float swingSeconds, float hitAtSeconds,
            out SwingTicket ticket)
        {
            ticket = default;
            if (swingSeconds <= 0f) return false;
            if (IsSwinging(unitKey, now)) return false;

            var hitOffset = Math.Max(0f, Math.Min(hitAtSeconds, swingSeconds));
            var window = new SwingWindow { StartedAt = now, EndsAt = now + swingSeconds };
            _windows[unitKey] = window;
            ticket = new SwingTicket(unitKey, window.StartedAt, window.EndsAt, now + hitOffset, swingSeconds);
            return true;
        }

        public bool IsSwinging(int unitKey, float now)
        {
            return _windows.TryGetValue(unitKey, out var window) && now < window.EndsAt;
        }

        public void Clear(int unitKey)
        {
            _windows.Remove(unitKey);
        }

        private struct SwingWindow
        {
            public float StartedAt;
            public float EndsAt;
        }
    }

    public readonly struct SwingTicket
    {
        public readonly int UnitKey;
        public readonly float StartedAt;
        public readonly float EndsAt;
        public readonly float HitAt;
        public readonly float SwingSeconds;

        public SwingTicket(int unitKey, float startedAt, float endsAt, float hitAt, float swingSeconds)
        {
            UnitKey = unitKey;
            StartedAt = startedAt;
            EndsAt = endsAt;
            HitAt = hitAt;
            SwingSeconds = swingSeconds;
        }
    }
}
