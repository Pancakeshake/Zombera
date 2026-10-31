// Riding XP meter: banks metres above a minimum speed and flushes them at a fixed metres-per-XP rate.
using System;

namespace Zombera.Riding
{
    /// <summary>Accumulates ridden metres and flushes them as XP; allocation-free after construction.</summary>
    public sealed class RidingXpMeter
    {
        public const float MinXpSpeed = 3.5f;
        public const float MetersPerXp = 50f;

        private float _pendingMeters;

        public float PendingMeters => _pendingMeters;

        /// <summary>Adds moved metres when at or above <see cref="MinXpSpeed" />; slower gaits earn nothing.</summary>
        public void Advance(float metersMoved, float speed)
        {
            if (metersMoved <= 0f)
            {
                return;
            }

            if (MathF.Abs(speed) < MinXpSpeed)
            {
                return;
            }

            _pendingMeters += metersMoved;
        }

        /// <summary>Flushes banked metres once a whole XP is available; returns false below the threshold.</summary>
        public bool TryFlush(out float xp)
        {
            xp = 0f;
            if (_pendingMeters < MetersPerXp)
            {
                return false;
            }

            xp = _pendingMeters / MetersPerXp;
            _pendingMeters = 0f;
            return true;
        }
    }
}
