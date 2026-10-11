#region

using UnityEngine;
using Zombera.BuildingSystem;

#endregion

// ReSharper disable Unity.PerformanceCriticalCodeInvocation
// ReSharper disable Unity.PerformanceCriticalCodeNullComparison

namespace Zombera.AI
{
    /// <summary>
    ///     Window breaking — the <see cref="BreakableWindow" /> counterpart to <c>ZombieStateMachine.Door.cs</c>.
    /// </summary>
    /// <remarks>
    ///     WHY A ZOMBIE BREAKS A WINDOW AT ALL. A door is on the path, so a zombie breaks it to walk THROUGH
    ///     it. A window is not on the path — it is a way IN to a room whose door is shut, and the broken
    ///     window is only useful because <see cref="BreakableWindow" /> disables the aperture collider, which
    ///     turns the window into a real opening. Before that component existed a window could not be entered
    ///     at all, so breaking one would have been pointless.
    ///     <para>
    ///     The swing loop itself lives in <c>ZombieStateMachine.Door.cs</c> as <see cref="TickAttackBarrier" />
    ///     and is shared with the door path; what is window-specific here is the selection query and the
    ///     budget the called-in break gets.
    ///     </para>
    /// </remarks>
    public sealed partial class ZombieStateMachine
    {
        // ── Window Breaking ───────────────────────────────────────────

        private void TickAttackWindow()
        {
            var window = _targetWindow;

            TickAttackBarrier(
                new BarrierTarget(
                    window != null ? window.transform : null,
                    // The IsBroken test is NOT redundant with the null test: breaking a window does not
                    // destroy it — BreakableWindow keeps the object and disables the aperture collider — so
                    // without this the zombie would stand swinging at a hole forever.
                    window == null || window.IsBroken,
                    windowSwingInterval,
                    window.MeleeBreakDamage,
                    amount =>
                    {
                        window.TakeDamage(amount, gameObject);
                        return window.BreakHealthRemaining;
                    }),
                ref _nextWindowSwingTime,
                () => _targetWindow = null,
                "WindowBreak");
        }

        /// <summary>
        ///     Nearest unbroken <see cref="BreakableWindow" /> within <see cref="windowDetectRadius" /> in the
        ///     general direction of the goal, or null.
        /// </summary>
        /// <remarks>
        ///     Uses <see cref="BreakableWindow.All" /> rather than a physics query, so no collider or layer is
        ///     required on the window for this to work.
        ///     <para>
        ///     Unlike the door query this deliberately drops the "must be nearer than the goal" rule. A
        ///     window is not on the path — it is the way in — so a window off to one side of the goal is
        ///     exactly the one worth breaking, and requiring it to be nearer than the target could leave a
        ///     zombie pressed against a sealed wall, able to see its target through glass and refusing to do
        ///     anything about it.
        ///     </para>
        /// </remarks>
        private BreakableWindow FindBlockedWindow(Vector3 goalPosition)
        {
            var origin = transform.position;
            var toGoal = goalPosition - origin;
            toGoal.y = 0f;
            var goalDist = toGoal.magnitude;
            var toGoalDir = goalDist > 0.001f ? toGoal / goalDist : Vector3.forward;

            BreakableWindow best = null;
            var bestDist = float.MaxValue;

            BreakableWindow.FindNearbyWindows(origin, windowDetectRadius, _nearbyWindowsBuffer);

            foreach (var window in _nearbyWindowsBuffer)
            {
                // Filtering for destroyed / invalid / out-of-radius already happened in FindNearbyWindows.
                var toWindow = window.transform.position - origin;
                toWindow.y = 0f;
                var dist = toWindow.magnitude;
                var dot = dist > 0.001f ? Vector3.Dot(toWindow / dist, toGoalDir) : 1f;

                if (dot < 0.5f) continue; // must be roughly toward the goal

                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = window;
                }
            }

            return best;
        }
    }
}
