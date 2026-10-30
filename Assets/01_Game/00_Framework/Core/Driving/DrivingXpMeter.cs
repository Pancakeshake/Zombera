// Driving XP meter: distance-based XP flushes plus a bonus for each uninterrupted clean run.
using System;

namespace Zombera.Driving
{
    /// <summary>Accumulates driven metres and flushes them as XP; allocation-free after construction.</summary>
    public sealed class DrivingXpMeter
    {
        private readonly DrivingTuning _tuning;
        private float _pendingMeters;
        private float _cleanMeters;
        private float _pendingCleanXp;

        public DrivingXpMeter(DrivingTuning t)
        {
            _tuning = t ?? new DrivingTuning();
        }

        public float PendingMeters => _pendingMeters;

        /// <summary>Adds moved metres when fast enough; a clean run resets the moment speed drops too low.</summary>
        public void Advance(float metersMoved, float speed, float effectiveTopSpeed)
        {
            if (metersMoved <= 0f)
            {
                return;
            }

            var absoluteSpeed = MathF.Abs(speed);
            if (absoluteSpeed < _tuning.MinXpSpeed)
            {
                _cleanMeters = 0f;
                return;
            }

            _pendingMeters += metersMoved;
            var cleanSpeed = _tuning.CleanRunSpeedFraction * effectiveTopSpeed;
            if (absoluteSpeed < cleanSpeed)
            {
                _cleanMeters = 0f;
                return;
            }

            _cleanMeters += metersMoved;
            AccumulateCleanBonuses();
        }

        /// <summary>Clears the clean-run distance and any bonus banked but not yet flushed.</summary>
        public void NotifyCrash()
        {
            _cleanMeters = 0f;
            _pendingCleanXp = 0f;
        }

        /// <summary>Flushes banked metres as XP once the flush threshold is reached.</summary>
        public bool TryFlush(out float xp)
        {
            xp = 0f;
            if (_pendingMeters < _tuning.XpFlushMeters)
            {
                return false;
            }

            xp = (_tuning.XpPerMeter * _pendingMeters) + _pendingCleanXp;
            _pendingMeters = 0f;
            _pendingCleanXp = 0f;
            return true;
        }

        private void AccumulateCleanBonuses()
        {
            if (_tuning.CleanRunMeters <= 0f)
            {
                return;
            }

            while (_cleanMeters >= _tuning.CleanRunMeters)
            {
                _cleanMeters -= _tuning.CleanRunMeters;
                _pendingCleanXp += _tuning.CleanRunXp;
            }
        }
    }
}
