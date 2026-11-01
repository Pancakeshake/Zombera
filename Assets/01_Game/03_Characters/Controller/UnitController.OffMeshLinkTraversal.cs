// Manual off-mesh link traversal: doors and the wide NavMesh tile-seam links. Unity's default
// autoTraverseOffMeshLink slides the agent across while agent.velocity reads ~0, so the locomotion
// animator (fed from velocity/speed) drops to idle and the turn snaps on exit. This partial drives
// every link at the unit's normal mesh speed and turn rate, feeds that speed to the animator, and
// hands control back to the agent on arrival.
//
// autoTraverseOffMeshLink is turned off in ConfigureAgentForRuntimeMovement (UnitController.AgentBinding.cs).
// startPos/endPos come from currentOffMeshLinkData, i.e. the agent's actual entry/exit points; a wide
// seam link's centre endpoints must never be used.
//
// A crossing is only walked while the unit still owns an order. After Stop()/ResetPath, or when direct
// control takes the unit over, NavMeshAgent can keep reporting isOnOffMeshLink; this partial then resolves
// the link once (complete + warp to the nearest endpoint) instead of walking a doorless/ordless route.
// The traversal is stamped with Time.frameCount so WorldVelocity cannot report a stale crossing when a
// tick path is skipped.
//
// NavMeshAgent.updatePosition stays true, so the agent integrates the transform during the same frame
// that isOnOffMeshLink first turns true. Depending on the player-loop order that write may land before
// or after this Update; the entry step subtracts one agent step (max of the measured delta and the
// agent's own velocity × dt), otherwise the entry frame is integrated twice (2 × speed × dt).

using UnityEngine;
using UnityEngine.AI;
using Zombera.Core;

namespace Zombera.Characters
{
    public sealed partial class UnitController
    {
        private const float OffMeshResolveLogIntervalSeconds = 1f;

        private static float _nextOffMeshResolveLogAt;
        private bool _offMeshLinkTraversalActive;
        private int _offMeshLinkTraversalStampFrame = -1;
        private float _offMeshLinkTraversalStartTime;
        private Vector3 _offMeshLinkTraversalTarget;
        private Vector3 _offMeshLinkTraversalVelocity;
        private Vector3 _offMeshLinkObservedPosition;
        private bool _offMeshLinkHasObservedPosition;

        /// <summary>
        ///     True only while a manual crossing ran on this frame or the previous one. WorldVelocity reads
        ///     this instead of the raw flag so a skipped tick cannot report a live crossing indefinitely.
        /// </summary>
        private bool IsOffMeshTraversalVelocityLive =>
            OffMeshLinkTraversalMath.IsTraversalFrameFresh(
                _offMeshLinkTraversalActive, _offMeshLinkTraversalStampFrame, Time.frameCount);

        /// <summary>
        ///     Moves across the current off-mesh link at the unit's walk/run speed. Returns false when
        ///     the agent is not on a link, so the normal NavMesh/arrival path runs untouched.
        /// </summary>
        private bool TryTraverseOffMeshLink()
        {
            var current = transform.position;

            if (_agent == null || !_agent.isOnOffMeshLink)
            {
                ClearOffMeshTraversal();
                RememberOffMeshTraversalPosition(current);
                return false;
            }

            var link = _agent.currentOffMeshLinkData;
            if (!link.valid)
            {
                // The link vanished mid-crossing (door closed, tile unloaded): finish so the agent is
                // not left stranded waiting for a link that no longer exists.
                ResolveOffMeshLink(OffMeshLinkResolveReason.LinkLost);
                return true;
            }

            var blockingReason = ResolveOffMeshLinkBlockingReason();
            if (blockingReason != OffMeshLinkResolveReason.None)
            {
                ResolveOffMeshLink(blockingReason);
                return true;
            }

            var speed = OffMeshLinkTraversalMath.ResolveSpeed(moveSpeed, _agent.speed);
            var entryFrame = BeginOffMeshTraversalFrame(link);

            if (OffMeshLinkTraversalMath.HasTimedOut(
                    Time.time - _offMeshLinkTraversalStartTime, link.startPos, link.endPos, speed))
            {
                ResolveOffMeshLink(OffMeshLinkResolveReason.Timeout);
                return true;
            }

            var end = link.endPos;
            var direction = ResolveOffMeshLinkDirection(link.startPos, end, current);
            var alreadyMoved = ConsumeOffMeshTraversalFrameMovement(current);
            if (entryFrame) alreadyMoved = Mathf.Max(alreadyMoved, ResolveAgentPendingFrameStep());

            if (direction.sqrMagnitude > 0f) Rotate(direction);

            var next = OffMeshLinkTraversalMath.StepTowards(
                current, link.startPos, end, speed, Time.deltaTime, alreadyMoved);
            var stepX = next.x - current.x;
            var stepZ = next.z - current.z;
            var planarStep = Mathf.Sqrt(stepX * stepX + stepZ * stepZ);

            ApplyOffMeshTraversalPosition(next);
            RememberOffMeshTraversalPosition(next);

            _offMeshLinkTraversalVelocity = direction * speed;
            IsMoving = true;

            // Same value the normal locomotion path feeds the animator: UnitController.UpdateAnimator
            // receives agent speed, and the player driver reads WorldVelocity (now this velocity).
            UpdateAnimator(speed);
            TryRecordHeavyCarryWalkDistance(planarStep);
            TickStamina(planarStep, IsSprinting);

            if (OffMeshLinkTraversalMath.HasArrived(next, end, OffMeshLinkTraversalMath.ArrivalMeters,
                    OffMeshLinkTraversalMath.ArrivalVerticalTolerance))
                FinishOffMeshTraversal(next);

            return true;
        }

        /// <summary>
        ///     Marks the traversal live for this frame and reports whether this is the first step of THIS
        ///     crossing. A new link target starts a new crossing (and its own timeout) even when two door
        ///     links are reported back to back.
        /// </summary>
        private bool BeginOffMeshTraversalFrame(OffMeshLinkData link)
        {
            var entryFrame = !_offMeshLinkTraversalActive
                             || (_offMeshLinkTraversalTarget - link.endPos).sqrMagnitude > 0.25f;

            if (entryFrame) _offMeshLinkTraversalStartTime = Time.time;

            _offMeshLinkTraversalActive = true;
            _offMeshLinkTraversalStampFrame = Time.frameCount;
            _offMeshLinkTraversalTarget = link.endPos;
            return entryFrame;
        }

        private OffMeshLinkResolveReason ResolveOffMeshLinkBlockingReason()
        {
            if (_isDirectDriving && !_directSeamAssistActive) return OffMeshLinkResolveReason.DirectControl;
            if (!HasLiveNavMeshOrder()) return OffMeshLinkResolveReason.NoOrder;
            return _agent.isStopped ? OffMeshLinkResolveReason.Stopped : OffMeshLinkResolveReason.None;
        }

        private bool HasLiveNavMeshOrder()
        {
            return HasMoveTarget || _agent.hasPath || _agent.pathPending;
        }

        /// <summary>
        ///     Ends a crossing without walking it: complete the link, place the unit on the endpoint nearest
        ///     its current position, log one rate-limited line and clear the traversal state.
        /// </summary>
        private void ResolveOffMeshLink(OffMeshLinkResolveReason reason)
        {
            if (_agent == null || !_agent.isOnOffMeshLink)
            {
                ClearOffMeshTraversal();
                return;
            }

            var current = transform.position;
            var link = _agent.currentOffMeshLinkData;
            var linkLength = link.valid ? Vector3.Distance(link.startPos, link.endPos) : 0f;
            var target = link.valid
                ? OffMeshLinkTraversalMath.NearestEndpoint(current, link.startPos, link.endPos)
                : current;

            _agent.CompleteOffMeshLink();
            WarpOrPlaceAt(target);

            LogOffMeshLinkResolved(reason, linkLength);
            ClearOffMeshTraversal();
            RememberOffMeshTraversalPosition(target);
        }

        private void WarpOrPlaceAt(Vector3 position)
        {
            if (_agent != null && _agent.enabled && _agent.isOnNavMesh && _agent.Warp(position)) return;

            transform.position = position;
            if (_agent != null && _agent.enabled) _agent.nextPosition = position;
        }

        private void LogOffMeshLinkResolved(OffMeshLinkResolveReason reason, float linkLength)
        {
            if (!OffMeshLinkTraversalMath.ShouldLogResolveReason(reason)) return;

            var now = Time.unscaledTime;
            if (now < _nextOffMeshResolveLogAt) return;

            _nextOffMeshResolveLogAt = now + OffMeshResolveLogIntervalSeconds;
            Debug.Log("[UnitController] off-mesh link resolved without order unit=" + name
                      + " len=" + linkLength.ToString("0.0")
                      + " reason=" + OffMeshLinkTraversalMath.DescribeResolveReason(reason), this);
        }

        /// <summary>
        ///     Planar distance the agent (or any other system) moved the transform since our previous
        ///     update. On the entry frame this is the agent's own step, already paid for this frame.
        /// </summary>
        private float ConsumeOffMeshTraversalFrameMovement(Vector3 current)
        {
            if (!_offMeshLinkHasObservedPosition)
            {
                RememberOffMeshTraversalPosition(current);
                return 0f;
            }

            var dx = current.x - _offMeshLinkObservedPosition.x;
            var dz = current.z - _offMeshLinkObservedPosition.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private void RememberOffMeshTraversalPosition(Vector3 position)
        {
            _offMeshLinkObservedPosition = position;
            _offMeshLinkHasObservedPosition = true;
        }

        /// <summary>
        ///     The step the NavMeshAgent may still apply later this frame. Only needed on the entry
        ///     frame: Unity can integrate the agent after this Update, so the measured transform delta
        ///     alone may not yet include that step. Taking the max of the two (never the sum) subtracts
        ///     one agent step exactly once whichever side of this Update the agent writes on.
        /// </summary>
        private float ResolveAgentPendingFrameStep()
        {
            var velocity = _agent.velocity;
            var planarSpeed = Mathf.Sqrt(velocity.x * velocity.x + velocity.z * velocity.z);
            return planarSpeed * Mathf.Max(0f, Time.deltaTime);
        }

        private static Vector3 ResolveOffMeshLinkDirection(Vector3 start, Vector3 end, Vector3 current)
        {
            var direction = OffMeshLinkTraversalMath.FacingDirection(start, end);
            return direction.sqrMagnitude > 0f ? direction : OffMeshLinkTraversalMath.FacingDirection(current, end);
        }

        private void ApplyOffMeshTraversalPosition(Vector3 position)
        {
            transform.position = position;
            if (_agent != null && _agent.enabled) _agent.nextPosition = position;
        }

        private void FinishOffMeshTraversal(Vector3 position)
        {
            ApplyOffMeshTraversalPosition(position);
            _agent.CompleteOffMeshLink();

            // CompleteOffMeshLink snaps the agent's internal position to the link end. Pull it back
            // to the transform only when that difference is visible; a sub-0.1 m correction is noise.
            var internalPosition = _agent.nextPosition;
            var dx = internalPosition.x - transform.position.x;
            var dy = internalPosition.y - transform.position.y;
            var dz = internalPosition.z - transform.position.z;
            if (dx * dx + dy * dy + dz * dz <= 0.01f) return;

            if (!_agent.Warp(transform.position)) _agent.nextPosition = transform.position;
        }

        private void ClearOffMeshTraversal()
        {
            _offMeshLinkTraversalActive = false;
            _offMeshLinkTraversalStampFrame = -1;
            _offMeshLinkTraversalStartTime = 0f;
            _offMeshLinkTraversalVelocity = Vector3.zero;
        }
    }
}
