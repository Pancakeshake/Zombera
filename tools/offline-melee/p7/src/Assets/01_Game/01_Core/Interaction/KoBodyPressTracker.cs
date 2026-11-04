// Scope: the pure tap/hold decision for E on a ko_body candidate. Time is passed in; the caller owns the
// Unity reads and the execute/open calls, so the state machine is testable without a scene.
namespace Zombera.Interaction
{
    /// <summary>What one tick resolved to. <see cref="None"/> means keep tracking.</summary>
    public enum KoBodyPressResult
    {
        None = 0,
        Tap = 1,
        Hold = 2,
        Cancelled = 3
    }

    /// <summary>
    ///     A press is deferred only after the resolver has produced a ko_body candidate. A release before
    ///     <see cref="KoBodyRules.HoldSeconds"/> is a tap; reaching the threshold while held is one hold.
    ///     Losing focus or the target cancels without acting, and a hold that is out of reach is refused
    ///     rather than looting.
    /// </summary>
    public sealed class KoBodyPressTracker
    {
        private float _startedAt;
        private bool _tracking;

        public bool IsTracking => _tracking;

        public void Begin(float now)
        {
            _startedAt = now;
            _tracking = true;
        }

        public void Cancel()
        {
            _tracking = false;
        }

        public float HeldSeconds(float now)
        {
            return _tracking ? now - _startedAt : 0f;
        }

        /// <summary>One frame. <paramref name="held"/> is the button, not the press edge.</summary>
        public KoBodyPressResult Tick(float now, bool held, bool targetValid, bool inReach, bool hasFocus)
        {
            if (!_tracking) return KoBodyPressResult.None;

            if (!hasFocus || !targetValid)
            {
                _tracking = false;
                return KoBodyPressResult.Cancelled;
            }

            var reachedThreshold = now - _startedAt >= KoBodyRules.HoldSeconds;
            if (held && !reachedThreshold) return KoBodyPressResult.None;

            _tracking = false;

            // A release on the threshold frame is a hold: it reached the threshold, even though Unity
            // reports IsPressed false on the release frame.
            if (!reachedThreshold) return KoBodyPressResult.Tap;

            return inReach ? KoBodyPressResult.Hold : KoBodyPressResult.Cancelled;
        }
    }
}
