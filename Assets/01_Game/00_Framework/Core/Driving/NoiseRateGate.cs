// Shared NoiseEvent <= 1/s per source gate; value type, one instance stored per noise source.
namespace Zombera.Driving
{
    /// <summary>
    ///     Enforces the shared rule that a source publishes at most one NoiseEvent per interval. The first call
    ///     always fires; a non-positive interval fires on every call. Store one instance per source and call
    ///     <see cref="TryFire" /> immediately before publishing.
    /// </summary>
    public struct NoiseRateGate
    {
        public float MinIntervalSeconds;

        private float _lastFireSeconds;
        private bool _hasFired;

        /// <summary>True when the source may publish at <paramref name="nowSeconds" />; records the fire time.</summary>
        public bool TryFire(float nowSeconds)
        {
            if (_hasFired && nowSeconds - _lastFireSeconds < MinIntervalSeconds)
            {
                return false;
            }

            _hasFired = true;
            _lastFireSeconds = nowSeconds;
            return true;
        }

        /// <summary>Forgets the last fire so the next call fires, for example after the source is re-enabled.</summary>
        public void Reset()
        {
            _hasFired = false;
            _lastFireSeconds = 0f;
        }
    }
}
