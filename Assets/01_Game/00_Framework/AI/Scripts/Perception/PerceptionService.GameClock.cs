// PerceptionService — the single scaled game clock. Update advances it once, before any other perception work,
// and every timer in this service (awareness dt, schedules, memories, throttles) reads GameTime from it.
using UnityEngine;

namespace Zombera.AI.Perception
{
    public sealed partial class PerceptionService
    {
        private readonly PerceptionGameClock _gameClock = new();

        /// <summary>
        ///     Scaled game time in seconds since the world session started. <see cref="Time.timeScale" /> 0 freezes
        ///     it, so awareness decay, memories, throttles and pending takedowns all stop with the simulation.
        /// </summary>
        public float GameTime => _gameClock.Now;

        /// <summary>Drops the clock and every throttle stamped against it, so a new session starts from zero.</summary>
        private void ResetGameClock()
        {
            _gameClock.Reset();
            _nextFootstepAt = 0f;
            _nextStealthXpAt = 0f;
            _stealthSeconds = 0f;
            _targetLightCacheExpiresAt = 0f;
        }
    }
}
