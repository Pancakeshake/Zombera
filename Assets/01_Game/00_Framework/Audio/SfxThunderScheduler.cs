// Scope: seeded thunder timing. Pure logic: no Unity types, no allocation in Tick.

namespace Zombera.Audio
{
    public enum SfxThunderEvent
    {
        None = 0,
        Strike,
        Distant
    }

    /// <summary>
    ///     Alternates a close strike (12-35 s) with a distant rumble (30-70 s). A distant rumble is
    ///     always at least <see cref="StrikeClearanceSeconds" /> away from a strike; disabling thunder
    ///     resets both timers so re-enabling waits out a fresh delay.
    /// </summary>
    public sealed class SfxThunderScheduler
    {
        public const float StrikeMinSeconds = 12f;
        public const float StrikeMaxSeconds = 35f;
        public const float DistantMinSeconds = 30f;
        public const float DistantMaxSeconds = 70f;
        public const float StrikeClearanceSeconds = 4f;
        private const float HoldSeconds = 0.0001f;

        private readonly System.Random _random;
        private bool _active;
        private bool _strikes;
        private bool _distant;
        private float _strikeTimer;
        private float _distantTimer;
        private float _sinceStrike;

        public SfxThunderScheduler(System.Random random)
        {
            _random = random ?? new System.Random(0);
            _sinceStrike = StrikeClearanceSeconds;
        }

        public SfxThunderEvent Tick(float dt, bool strikes, bool distant)
        {
            if (!strikes && !distant)
            {
                Reset();
                return SfxThunderEvent.None;
            }

            if (!_active) Begin(strikes, distant);
            else SyncFlags(strikes, distant);
            if (dt > 0f) Advance(dt);
            return Evaluate();
        }

        private void Begin(bool strikes, bool distant)
        {
            _active = true;
            _strikes = strikes;
            _distant = distant;
            _strikeTimer = strikes ? NextDelay(StrikeMinSeconds, StrikeMaxSeconds) : 0f;
            _distantTimer = distant ? NextDelay(DistantMinSeconds, DistantMaxSeconds) : 0f;
            _sinceStrike = StrikeClearanceSeconds;
        }

        private void SyncFlags(bool strikes, bool distant)
        {
            if (strikes != _strikes)
            {
                _strikes = strikes;
                _strikeTimer = strikes ? NextDelay(StrikeMinSeconds, StrikeMaxSeconds) : 0f;
            }

            if (distant == _distant) return;
            _distant = distant;
            _distantTimer = distant ? NextDelay(DistantMinSeconds, DistantMaxSeconds) : 0f;
        }

        private void Advance(float dt)
        {
            _sinceStrike += dt;
            if (_strikes) _strikeTimer -= dt;
            if (_distant) _distantTimer -= dt;
        }

        private SfxThunderEvent Evaluate()
        {
            if (_strikes && _strikeTimer <= 0f) return FireStrike();
            if (_distant && _distantTimer <= 0f) return FireDistant();
            return SfxThunderEvent.None;
        }

        private SfxThunderEvent FireStrike()
        {
            _strikeTimer = NextDelay(StrikeMinSeconds, StrikeMaxSeconds);
            _sinceStrike = 0f;
            if (_distant && _distantTimer < StrikeClearanceSeconds)
                _distantTimer = StrikeClearanceSeconds;
            return SfxThunderEvent.Strike;
        }

        private SfxThunderEvent FireDistant()
        {
            if (_sinceStrike < StrikeClearanceSeconds)
            {
                _distantTimer = StrikeClearanceSeconds - _sinceStrike;
                return SfxThunderEvent.None;
            }

            if (_strikes && _strikeTimer < StrikeClearanceSeconds)
            {
                _distantTimer = HoldSeconds;
                return SfxThunderEvent.None;
            }

            _distantTimer = NextDelay(DistantMinSeconds, DistantMaxSeconds);
            return SfxThunderEvent.Distant;
        }

        private void Reset()
        {
            _active = false;
            _strikes = false;
            _distant = false;
            _strikeTimer = 0f;
            _distantTimer = 0f;
            _sinceStrike = StrikeClearanceSeconds;
        }

        private float NextDelay(float min, float max)
        {
            return min + (float)_random.NextDouble() * (max - min);
        }
    }
}
