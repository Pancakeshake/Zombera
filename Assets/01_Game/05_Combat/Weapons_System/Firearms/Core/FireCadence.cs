// Absolute-time fire cadence: semi/auto/burst/pump, drift-free schedule, capped catch-up, no banked shots.
using System;

namespace Zombera.Combat.Firearms
{
    public struct FireCadence
    {
        private const int MaxShotsPerFrame = 3;
        private const double MinimumIntervalSeconds = 0.001;

        public FireMode Mode;
        public float RoundsPerMinute;
        public int BurstCount;

        private double _nextShotTime;
        private int _burstRemaining;
        private bool _triggerHeld;

        public FireCadence(FireMode mode, float roundsPerMinute, int burstCount)
        {
            Mode = mode;
            RoundsPerMinute = roundsPerMinute;
            BurstCount = burstCount;
            _nextShotTime = 0.0;
            _burstRemaining = 0;
            _triggerHeld = false;
        }

        public double IntervalSeconds
        {
            get
            {
                if (!(RoundsPerMinute > 0f))
                {
                    return MinimumIntervalSeconds;
                }

                var interval = 60.0 / RoundsPerMinute;
                return interval < MinimumIntervalSeconds ? MinimumIntervalSeconds : interval;
            }
        }

        public int ConsumeShots(double now, bool triggerHeld, bool triggerPressedThisFrame)
        {
            if (!triggerHeld)
            {
                _triggerHeld = false;
                _burstRemaining = 0;
                ClampScheduleTo(now);
                return 0;
            }

            var pressed = triggerPressedThisFrame || !_triggerHeld;
            _triggerHeld = true;
            if (pressed)
            {
                ClampScheduleTo(now);
            }

            var interval = IntervalSeconds;
            switch (Mode)
            {
                case FireMode.Auto:
                    return ConsumeAutomatic(now, interval);
                case FireMode.Burst:
                    return ConsumeBurst(now, interval, pressed);
                default:
                    return ConsumeSingle(now, interval, pressed);
            }
        }

        private int ConsumeAutomatic(double now, double interval)
        {
            var shots = 0;
            while (shots < MaxShotsPerFrame && now >= _nextShotTime)
            {
                _nextShotTime += interval;
                shots++;
            }

            if (shots == MaxShotsPerFrame && _nextShotTime < now)
            {
                ClampScheduleTo(now);
            }

            return shots;
        }

        private int ConsumeBurst(double now, double interval, bool pressed)
        {
            if (pressed)
            {
                _burstRemaining = BurstCount > 0 ? BurstCount : 1;
            }

            if (_burstRemaining <= 0)
            {
                return 0;
            }

            var shots = 0;
            while (shots < MaxShotsPerFrame && _burstRemaining > 0 && now >= _nextShotTime)
            {
                _nextShotTime += interval;
                _burstRemaining--;
                shots++;
            }

            if (_burstRemaining == 0 && _nextShotTime < now)
            {
                ClampScheduleTo(now);
            }

            return shots;
        }

        private int ConsumeSingle(double now, double interval, bool pressed)
        {
            if (!pressed || now < _nextShotTime)
            {
                return 0;
            }

            _nextShotTime += interval;
            return 1;
        }

        private void ClampScheduleTo(double now)
        {
            if (_nextShotTime < now)
            {
                _nextShotTime = now;
            }
        }
    }
}
