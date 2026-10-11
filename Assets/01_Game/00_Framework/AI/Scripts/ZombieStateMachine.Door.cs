#region

using System;
using UnityEngine;
using Zombera.BuildingSystem;

#endregion

// ReSharper disable Unity.PerformanceCriticalCodeInvocation
// ReSharper disable Unity.PerformanceCriticalCodeNullComparison

namespace Zombera.AI
{
    /// <summary>
    ///     Door breaking — and the <see cref="BarrierTarget" /> swing loop that
    ///     <see cref="ZombieState.AttackWindow" /> shares with it.
    /// </summary>
    /// <remarks>
    ///     WHY THE TWO SHARE ONE ROUTINE. A zombie breaks a door and a window for the same reason and in the
    ///     same way — close to melee range, face it, swing on an interval — and only the health type, the
    ///     damage and the cadence differ. Two near-identical copies meant every fix had to be made twice, and
    ///     the resume-from-break logic is exactly the kind that gets fixed in one copy and forgotten in the
    ///     other.
    /// </remarks>
    public sealed partial class ZombieStateMachine
    {
        /// <summary>
        ///     One breakable barrier in front of the zombie: where it is, whether it is already spent, how
        ///     hard and how often to hit it, and a way to hurt it. This is the whole interface the swing loop
        ///     needs, which is what lets the door and window paths run through one implementation.
        /// </summary>
        private readonly struct BarrierTarget
        {
            public readonly Transform Transform;
            public readonly bool IsSpent;
            public readonly float SwingInterval;
            public readonly float Damage;

            /// <summary>Applies <see cref="Damage" /> and returns the remaining health, for the log line.</summary>
            private readonly Func<float, float> _damage;

            public BarrierTarget(
                Transform transform,
                bool isSpent,
                float swingInterval,
                float damage,
                Func<float, float> applyDamage)
            {
                Transform = transform;
                IsSpent = isSpent;
                SwingInterval = swingInterval;
                Damage = damage;
                _damage = applyDamage;
            }

            public float ApplyDamage(float amount) => _damage != null ? _damage(amount) : 0f;
        }

        // ── Door Breaking ─────────────────────────────────────────────

        private void TickAttackDoor()
        {
            var door = _targetDoor;

            TickAttackBarrier(
                new BarrierTarget(
                    door != null ? door.transform : null,
                    door == null || door.IsDestroyed,
                    doorSwingInterval,
                    doorDamagePerSwing,
                    amount =>
                    {
                        door.TakeDamage(amount, gameObject);
                        return door.CurrentHealth;
                    }),
                ref _nextDoorSwingTime,
                () => _targetDoor = null,
                "DoorBreak");
        }

        /// <summary>
        ///     Nearest live, valid <see cref="DoorHealth" /> within <see cref="doorDetectRadius" /> in the
        ///     general direction of the goal. Uses <see cref="DoorHealth.All" />, so no physics collider or
        ///     layer is required on the door.
        /// </summary>
        /// <param name="goalPosition">Where the zombie is trying to get to — a target or a noise.</param>
        private DoorHealth FindBlockedDoor(Vector3 goalPosition)
        {
            var origin = transform.position;
            var toGoal = goalPosition - origin;
            toGoal.y = 0f;
            var goalDist = toGoal.magnitude;
            var toGoalDir = goalDist > 0.001f ? toGoal / goalDist : Vector3.forward;

            DoorHealth best = null;
            var bestDist = float.MaxValue;

            DoorHealth.FindNearbyDoors(origin, doorDetectRadius, _nearbyDoorsBuffer);

            foreach (var door in _nearbyDoorsBuffer)
            {
                // Filtering for destroyed / invalid already happened in FindNearbyDoors.
                var toDoor = door.transform.position - origin;
                toDoor.y = 0f;
                var dist = toDoor.magnitude;
                var dot = dist > 0.001f ? Vector3.Dot(toDoor / dist, toGoalDir) : 1f;

                if (dot < 0.5f) continue; // must be roughly toward the goal
                if (dist > doorDetectRadius) continue; // outside scan radius

                // A barrier the zombie has already drawn level with is BEHIND it and not on the way to the
                // goal. Without this it would peel backwards into every door it had already walked past.
                if (dist > goalDist) continue;

                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = door;
                }
            }

            return best;
        }

        // ── Entry point and resume ────────────────────────────────────

        /// <summary>
        ///     Called from Chase and Investigate every tick, but only performs the barrier search once the
        ///     zombie has been failing to close on <paramref name="goal" />. Returns true when the zombie has
        ///     committed to breaking something.
        /// </summary>
        /// <remarks>
        ///     A door is tried first because it is the way through. A window is the fallback, and it is worth
        ///     trying at all only because <see cref="BreakableWindow" /> opens the aperture when it breaks —
        ///     before that component existed a "broken" window was still a solid wall.
        /// </remarks>
        /// <param name="investigating">
        ///     True when the goal came from a noise rather than a visible target, so that finishing the break
        ///     goes back to investigating instead of assuming there is a Unit to chase.
        /// </param>
        private bool TryStartBarrierBreak(Vector3 goal, bool investigating)
        {
            if (!HasStalledToward()) return false;

            var door = FindBlockedDoor(goal);
            if (door != null)
            {
                _targetDoor = door;
                RememberBarrierDestination(goal, investigating);
                SetState(ZombieState.AttackDoor);
                return true;
            }

            var window = FindBlockedWindow(goal);
            if (window == null) return false;

            _targetWindow = window;
            RememberBarrierDestination(goal, investigating);
            SetState(ZombieState.AttackWindow);
            return true;
        }

        /// <summary>
        ///     The cost gate. Returns true only on a sampling tick where the zombie has failed to COVER GROUND
        ///     since the previous sample, which is what keeps the two scene-wide barrier searches off the
        ///     per-tick path. Returns false on the tick that takes its first sample.
        /// </summary>
        /// <remarks>
        ///     Displacement, not distance-to-goal. The obvious test — "has the distance to the goal shrunk?" —
        ///     is wrong for the case this feature exists for: a zombie chasing a player who is running away
        ///     covers full speed while closing on nothing, and would be reported as stalled on every sample.
        ///     A zombie that is actually moving is either arriving or pathing around the building, and both
        ///     of those should be left alone.
        /// </remarks>
        private bool HasStalledToward()
        {
            if (Time.time < _nextProgressSampleTime) return false;

            _nextProgressSampleTime = Time.time + Mathf.Max(0.1f, barrierSearchIntervalSeconds);

            var position = transform.position;

            // No baseline is not the same as no progress. There is nothing to compare against yet, so take
            // the sample and let the next one decide — which is also what retries after a failed search.
            if (!_hasProgressSample)
            {
                _lastProgressSamplePosition = position;
                _hasProgressSample = true;
                return false;
            }

            var moved = (position - _lastProgressSamplePosition).magnitude;
            _lastProgressSamplePosition = position;

            return moved < barrierProgressThresholdMeters;
        }

        /// <summary>
        ///     Drops the stall baseline so the next search is measured from a fresh position. Called whenever
        ///     the zombie starts heading somewhere new: a baseline carried across a goal change would compare
        ///     two unrelated trips.
        /// </summary>
        private void ClearProgressSample()
        {
            _hasProgressSample = false;
        }

        private void RememberBarrierDestination(Vector3 goal, bool investigating)
        {
            _barrierDestination = goal;
            _hasBarrierDestination = true;
            _barrierWasInvestigating = investigating;
        }

        /// <summary>
        ///     Goes back to what the zombie was doing before the detour. Runs once per completed break, which
        ///     is why the bookkeeping is cleared here rather than in <c>ExitState</c> alone.
        /// </summary>
        private void ResumeAfterBarrier()
        {
            if (!_hasBarrierDestination)
            {
                SetState(ZombieState.Chase);
                return;
            }

            var destination = _barrierDestination;
            var wasInvestigating = _barrierWasInvestigating;
            _hasBarrierDestination = false;

            if (wasInvestigating)
            {
                SetInvestigateTarget(destination);
                SetState(ZombieState.Investigate);
                return;
            }

            // The target may have died or run off while the zombie was busy breaking in.
            if (_chaseTarget != null && _chaseTarget.IsAlive)
            {
                SetState(ZombieState.Chase);
                return;
            }

            SetInvestigateTarget(destination);
            SetState(ZombieState.Investigate);
        }

        // ── Shared barrier routine ────────────────────────────────────

        /// <summary>
        ///     Drives one swing-cycle against a barrier: close to melee range, face it, swing on interval.
        ///     When the barrier is spent it hands control back to whatever was waiting on the other side.
        /// </summary>
        private void TickAttackBarrier(
            in BarrierTarget barrier,
            ref float nextSwingTime,
            Action clearTarget,
            string logTag)
        {
            if (barrier.IsSpent || barrier.Transform == null)
            {
                clearTarget?.Invoke();
                ResumeAfterBarrier();
                return;
            }

            var toBarrier = barrier.Transform.position - transform.position;
            toBarrier.y = 0f;
            var distance = toBarrier.magnitude;

            // Move toward it until within melee range.
            if (distance > attackRange)
            {
                _unitController?.MoveTo(barrier.Transform.position);
                return;
            }

            // In range — stop and face it.
            _unitController?.Stop();
            if (toBarrier.sqrMagnitude > 0.001f && _unitController != null)
                _unitController.Rotate(toBarrier);

            if (Time.time < nextSwingTime) return;

            nextSwingTime = Time.time + barrier.SwingInterval;
            _zombieAnim?.TriggerAttackAnim();
            var remaining = barrier.ApplyDamage(barrier.Damage);
            Debug.Log($"[{logTag}] {name} hit barrier — {remaining:F0} HP left");
        }
    }
}
