// One gunshot noise publish per window, carrying the loudest radius heard inside the window.
namespace Zombera.Combat.Firearms
{
    /// <summary>
    /// Rate-limits gunshot noise events. At most one publish per interval; calls inside the
    /// window accumulate the loudest radius, which the next publish reports.
    /// </summary>
    public struct GunshotNoiseThrottle
    {
        private double _lastPublishTime;
        private float _loudestPendingRadius;
        private bool _hasPublished;
        private bool _hasPending;

        /// <summary>
        /// Publishes when the interval has elapsed or nothing has published yet; otherwise
        /// returns false and remembers the loudest suppressed radius. A non-positive interval
        /// publishes every call.
        /// </summary>
        public bool TryPublish(double now, float radius, float intervalSeconds, out float publishedRadius)
        {
            if (!(intervalSeconds > 0.0))
            {
                _hasPublished = true;
                _hasPending = false;
                _loudestPendingRadius = 0f;
                _lastPublishTime = now;
                publishedRadius = radius;
                return true;
            }

            if (!_hasPublished || now - _lastPublishTime >= intervalSeconds)
            {
                publishedRadius = _hasPending && _loudestPendingRadius > radius ? _loudestPendingRadius : radius;
                _hasPublished = true;
                _hasPending = false;
                _loudestPendingRadius = 0f;
                _lastPublishTime = now;
                return true;
            }

            if (!_hasPending || radius > _loudestPendingRadius)
            {
                _loudestPendingRadius = radius;
                _hasPending = true;
            }

            publishedRadius = 0f;
            return false;
        }

        /// <summary>Clears the window so the next call publishes immediately.</summary>
        public void Reset()
        {
            _lastPublishTime = 0.0;
            _loudestPendingRadius = 0f;
            _hasPublished = false;
            _hasPending = false;
        }
    }
}
