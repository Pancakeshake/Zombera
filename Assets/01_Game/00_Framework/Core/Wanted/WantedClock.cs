// WantedClock: the wanted system's GAME-time clock, Unity-free so the pause/slow-motion/sync rules are
// testable offline. When Stealth's PerceptionService exists its GameTime is the single source (scaled, held
// while paused, restarting at 0 per world session); Advance is only the no-Perception fallback. Witness
// stamps are already game seconds and are mapped through the same offset.
namespace Zombera.Wanted
{
    /// <summary>
    ///     Monotonic game-time seconds over one optional external source plus a derived offset. One instance per
    ///     host, created before anything that maps a stamp. Not thread-safe: only touched from the main thread.
    /// </summary>
    public sealed class WantedClock
    {
        private float _now;
        private float _offset;
        private float _lastGameTime;
        private float _lastMapped;
        private bool _hasSynced;
        private bool _usedFallback;

        /// <summary>Game seconds the host has seen. Holds still while the game is paused.</summary>
        public float Now => _now;

        /// <summary>
        ///     Advances by one scaled frame delta. Fallback only, for when no PerceptionService exists; zero and
        ///     negative deltas are ignored.
        /// </summary>
        public void Advance(float scaledDelta)
        {
            if (scaledDelta <= 0f) return;
            _now += scaledDelta;
            _usedFallback = true;
        }

        /// <summary>
        ///     Adopts the source clock (<c>Now = gameTime + offset</c>). The first sync, the first sync after any
        ///     <see cref="Advance" />, and a source that moved backwards (a new service restarted at 0) re-derive
        ///     the offset from the current <see cref="Now" />, so it never jumps backwards. Every other sync just
        ///     follows the source.
        /// </summary>
        public void SyncTo(float gameTime)
        {
            if (!_hasSynced || _usedFallback || gameTime < _lastGameTime)
            {
                _offset = _now - gameTime;
            }

            _hasSynced = true;
            _usedFallback = false;
            _lastGameTime = gameTime;
            _now = gameTime + _offset;
        }

        /// <summary>
        ///     Maps a timestamp already in game seconds onto this clock's timeline. The result never moves
        ///     backwards and never exceeds <see cref="Now" />, so callers must map records in stamp order (the
        ///     witness ledger's sequence order satisfies this).
        /// </summary>
        public float MapGameStamp(float stamp)
        {
            float mapped = stamp + _offset;
            if (mapped < _lastMapped) mapped = _lastMapped;
            if (mapped > _now) mapped = _now;
            _lastMapped = mapped;
            return mapped;
        }
    }
}
