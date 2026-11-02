// Pure, Unity-free rule for when a nav-mesh move order's INTENT may be cleared.
//
// WHAT WAS WRONG. UnitController.NavAgentTick cleared HasMoveTarget on every frame the agent had no
// velocity, including while _agent.pathPending (a path request with no velocity yet) and on the first
// frames after it resolves (still below the 0.05 velocity threshold). The monitor in
// WorkerBrain.Lifecycle (0.2 s) then saw IsNavigationActive == false and re-issued MoveTo, cancelling
// the path it was waiting on. Measured: 116 set-destination, 0 ignored-existing-path, the unit
// stationary for ~20 s (artifacts/weapons/research/p3bi-job-resume-stall.md sections 1-4).
//
// THE RULE. Intent survives while the agent has a live route (pathPending or hasPath) and has not been
// stopped; velocity is NOT a clear condition, because a resolved route starts at zero velocity and the
// stall timer owns that window. Intent is cleared when there is no route, when the agent is stopped, or
// by UnitController.Stop() from the stall/arrival/PathInvalid handlers. IsMoving stays exactly as it
// was (it describes motion, not intent).
//
// THE BOUND. "Pending" must not be a permanent lease. A path that never resolves abandons the order
// after PendingPathBoundSeconds, counted per pending STRETCH, not per request: _pendingPathSeconds is
// zeroed on any non-pending frame, on a door settle frame and on a link-traversal frame (and by
// BeginMoveToRequest or Stop()), so a door re-issue that resolves in between starts a fresh stretch. A
// resolved path is still covered by the existing 0.35 s stall handler.

namespace Zombera.Characters.Navigation
{
    public static class NavMoveIntentRule
    {
        /// <summary>
        ///     Longest a path request may stay continuously pending before the intent is abandoned. The
        ///     elapsed time is counted per pending stretch, not per request: any non-pending, settle or
        ///     link frame zeroes it, so a re-issue that resolves in between starts a fresh stretch. Unity
        ///     normally resolves or rejects a request well inside this; the bound only exists so a broken
        ///     agent cannot hold an order (and a worker's IsNavigationActive) forever.
        /// </summary>
        public const float PendingPathBoundSeconds = 10f;

        /// <summary>
        ///     True only when a live intent should be cleared: there is no route left to follow, or the
        ///     agent is stopped. A live route with zero velocity is not a clear condition - the stall
        ///     handler clears that case after its 0.35 s window.
        /// </summary>
        public static bool ShouldClearMoveIntent(bool hasRoute, bool isStopped, bool hasMoveIntent)
        {
            if (!hasMoveIntent) return false;
            if (isStopped) return true;
            return !hasRoute;
        }

        /// <summary>
        ///     True once a pending stretch has outlived the bound. A negative or NaN elapsed time never
        ///     fires; a non-positive bound falls back to <see cref="PendingPathBoundSeconds" />.
        /// </summary>
        public static bool ShouldAbandonPendingPath(float pendingSeconds, float boundSeconds)
        {
            if (float.IsNaN(pendingSeconds) || pendingSeconds < 0f) return false;

            var bound = boundSeconds > 0f && !float.IsNaN(boundSeconds) && !float.IsInfinity(boundSeconds)
                ? boundSeconds
                : PendingPathBoundSeconds;

            return pendingSeconds >= bound;
        }
    }
}
