#region

using UnityEngine;

#endregion

namespace Zombera.Characters
{
    public sealed partial class UnitController
    {
        private bool TryHandleDeadMovementState()
        {
            if (unitHealth == null || !unitHealth.IsDead) return false;

            if (HasMoveTarget || IsMoving) Stop();

            if (_agent != null && _agent.isOnNavMesh) _agent.isStopped = true;

            UpdateAnimator(0f);
            return true;
        }

        private bool TryHandlePlayerInputDisabledState()
        {
            if (InputEnabled || role != UnitRole.Player) return false;

            IsMoving = false;

            if (_agent != null && _agent.isOnNavMesh) _agent.isStopped = true;

            UpdateAnimator(0f);
            return true;
        }

        private bool TryUpdateUsingNavMeshAgent()
        {
            // NavMeshAgent handles its own movement; just track state and rotation.
            if (_agent == null || !_agent.isOnNavMesh) return false;

            // A direct seam assist owns this transient path: it is not a move order, so it must neither re-open a
            // door nor report a path warning while it crosses.
            if (!_directSeamAssistActive)
            {
                TryOpenClosedDoorOnPartialPath();
                TryReportMovePathStatus();
            }

            // A link crossing owns the agent: arrival/stall must not stop it mid-doorway or mid-seam.
            if (TryTraverseOffMeshLink()) return true;

            // Arrival and stall belong to a move order; the assist's transient crossing path is not one, and
            // stopping it here would abandon the crossing short of the far side.
            if (!_directSeamAssistActive && TryHandleMoveArrival()) return true;

            var hasRoute = _agent.pathPending || _agent.hasPath;
            var speed = _agent.velocity.magnitude;
            var velocityMoving = speed > 0.05f;

            if (!_directSeamAssistActive && TryHandleAgentStall(hasRoute, velocityMoving)) return true;

            var agentMoving = !_agent.isStopped && hasRoute && velocityMoving;
            IsMoving = agentMoving;

            if (agentMoving && _agent.velocity.sqrMagnitude > 0.01f)
            {
                Rotate(_agent.velocity);
                var distThisFrame = speed * Time.deltaTime;
                TryRecordHeavyCarryWalkDistance(distThisFrame);
                TickStamina(distThisFrame, IsSprinting);
            }
            else
            {
                TickStamina(0f, false);
            }

            // Movement-state contract: once routed motion ends, clear target intent.
            if (!agentMoving && HasMoveTarget) HasMoveTarget = false;

            UpdateAnimator(agentMoving ? speed : 0f);
            return true;
        }

        private bool TryHandleMoveArrival()
        {
            if (!HasArrivedAtMoveTarget()) return false;

            // A pending re-issue or an open door's settle window is still the SAME order: the agent has reached the
            // end of the partial path (the clamped destination), not the point the player clicked. Stopping here
            // abandons the order before the carve lands and the re-issued path can continue.
            if (_doorReissuePending || IsDoorAutoOpenSettling()) return true;

            Stop();
            _arrivalStallTimer = 0f;
            UpdateAnimator(0f);
            return true;
        }

        private bool HasArrivedAtMoveTarget()
        {
            var arrivalTolerance = ResolveActiveArrivalTolerance();
            var closeEnoughByPath = !_agent.pathPending && _agent.remainingDistance <= arrivalTolerance;

            if (!HasMoveTarget) return closeEnoughByPath;

            var toTarget = MoveTarget - transform.position;
            toTarget.y = 0f;
            var closeEnoughByTarget = toTarget.sqrMagnitude <= arrivalTolerance * arrivalTolerance;
            return closeEnoughByPath || closeEnoughByTarget;
        }

        private bool TryHandleAgentStall(bool hasRoute, bool velocityMoving)
        {
            // A door link is traversed by the agent itself; velocity can read near zero at the link entry/exit,
            // and stopping here would abandon the order in the doorway the link was added to open.
            if (_agent.isOnOffMeshLink)
            {
                _arrivalStallTimer = 0f;
                return false;
            }

            // An auto-opened door needs a NavMesh update before the re-issued path can pass the doorway; stopping
            // on the 0.35 s stall timer in that window abandons the order before the door becomes usable.
            if (IsDoorAutoOpenSettling())
            {
                _arrivalStallTimer = 0f;
                return false;
            }

            // If we have a path but velocity stays near zero, treat as stalled and stop.
            if (!_agent.pathPending && hasRoute && !velocityMoving)
            {
                _arrivalStallTimer += Time.deltaTime;
                var stallThreshold = _activeMoveArrivalProfile == MoveArrivalProfile.GroupCommand
                    ? Mathf.Max(0.35f, groupMoveSettleStallSeconds)
                    : 0.35f;
                if (_arrivalStallTimer < stallThreshold) return false;

                Stop();
                _arrivalStallTimer = 0f;
                UpdateAnimator(0f);
                return true;
            }

            _arrivalStallTimer = 0f;

            return false;
        }
    }
}
