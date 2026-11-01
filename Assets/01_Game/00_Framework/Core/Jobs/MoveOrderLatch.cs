// A player MOVE order owns a member's movement until it has actually finished moving. The latch is
// deliberately Unity-free: the timing rule is the whole behaviour, so it is asserted offline.
//
// WHY THE ONE-SECOND GRACE. UnitController.NavAgentTick clears HasMoveTarget on any non-moving frame,
// and a freshly issued order can read as stopped for a moment before the agent starts (measured
// 0.126 s). A latch that ended on the first stopped observation would let auto-engage override the
// order immediately. One second of continuous stillness is the end of the order.
namespace Zombera.Jobs
{
    /// <summary>
    ///     Tracks whether a player-issued MOVE order is still in flight. Pure state and no Unity types.
    /// </summary>
    public struct MoveOrderLatch
    {
        /// <summary>How long the unit must be continuously stationary before the order is considered done.</summary>
        public const float StationarySeconds = 1f;

        private float _lastMovingAt;
        private bool _active;

        /// <summary>True while the move order still owns movement.</summary>
        public bool IsActive => _active;

        /// <summary>Starts (or restarts) the latch. The moment of the order counts as moving.</summary>
        public void Begin(float now)
        {
            _active = true;
            _lastMovingAt = now;
        }

        /// <summary>Ends the latch at once, e.g. because another command replaced the move.</summary>
        public void Cancel()
        {
            _active = false;
            _lastMovingAt = 0f;
        }

        /// <summary>
        ///     Advances the latch. Moving refreshes the timer; <see cref="StationarySeconds" /> of continuous
        ///     stillness ends it. Ticking an inactive latch is a no-op.
        /// </summary>
        public void Tick(float now, bool isMoving)
        {
            if (!_active) return;

            if (isMoving)
            {
                _lastMovingAt = now;
                return;
            }

            if (now - _lastMovingAt >= StationarySeconds) Cancel();
        }
    }
}
