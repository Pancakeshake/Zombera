namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     Fixed-capacity per-vehicle scrape gate. The event bus can publish several hits in one frame; one
    ///     scrape burst per vehicle per <see cref="MinIntervalSeconds" /> keeps sparks readable and bounded.
    /// </summary>
    public sealed class VfxWheelScrapeLimiter
    {
        public const int Capacity = 32;
        public const float MinIntervalSeconds = 0.5f;

        private readonly int[] _vehicleKeys = new int[Capacity];
        private readonly float[] _nextAllowedAt = new float[Capacity];
        private int _count;

        public int Count => _count;

        /// <summary>True when this vehicle may play a scrape now; false inside its cooldown.</summary>
        public bool TryAccept(int vehicleKey, float now)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_vehicleKeys[i] != vehicleKey) continue;
                if (now < _nextAllowedAt[i]) return false;
                _nextAllowedAt[i] = now + MinIntervalSeconds;
                return true;
            }

            if (_count < Capacity)
            {
                _vehicleKeys[_count] = vehicleKey;
                _nextAllowedAt[_count] = now + MinIntervalSeconds;
                _count++;
                return true;
            }

            ReplaceOldest(vehicleKey, now);
            return true;
        }

        public void Clear()
        {
            for (var i = 0; i < _count; i++)
            {
                _vehicleKeys[i] = 0;
                _nextAllowedAt[i] = 0f;
            }

            _count = 0;
        }

        private void ReplaceOldest(int vehicleKey, float now)
        {
            var oldest = 0;
            for (var i = 1; i < _count; i++)
            {
                if (_nextAllowedAt[i] < _nextAllowedAt[oldest]) oldest = i;
            }

            _vehicleKeys[oldest] = vehicleKey;
            _nextAllowedAt[oldest] = now + MinIntervalSeconds;
        }
    }
}
