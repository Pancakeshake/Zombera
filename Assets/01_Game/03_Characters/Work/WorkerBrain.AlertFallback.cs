// WorkerBrain Alert fall-back: runs after the combat-hold gate. While Alert pauses the claim the brain
// must not walk to it; a FallBack member walks to the host's fall-back point instead, and a Fight member
// with a paused claim stays where it is. The decision itself is pure (AlertFallbackRules/WorkerBrainRules).
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkerBrain
    {
        private bool _fallingBack;
        private bool _fallbackMoving;
        private bool _fallbackIssuedMove;
        private float _fallbackLastIssueAt = -1f;
        private bool _holdingPausedClaim;

        private bool IsPlayerLeader =>
            squadMember != null && squadMember.Unit != null && squadMember.Unit.Role == UnitRole.Player;

        private bool IsDirectlyControlled() =>
            squadMember != null && squadMember.Unit != null &&
            DirectControlRegistry.IsDirectlyControlled(squadMember.Unit);

        /// <summary>
        ///     Applies the Alert pause before the claim monitor. Returns true when the brain owns movement
        ///     this tick (falling back, or holding a paused claim), so Update never falls through to
        ///     MonitorClaim and never walks to a paused claim.
        /// </summary>
        private bool HandleAlert()
        {
            var manager = WorkManager.Instance;
            if (manager == null)
            {
                return false;
            }

            var hasClaim = manager.TryGetWorkerClaim(_workerId, out _);
            var claimPaused = hasClaim && manager.IsWorkerClaimPaused(_workerId);
            var response = manager.GetAlertResponse(_workerId);
            var alertActive = manager.Posture == ThreatPosture.Alert;
            var fallBack = !IsPlayerLeader &&
                           AlertFallbackRules.ShouldFallBack(
                               manager.Posture,
                               response,
                               manager.IsWorkerOnOrders(_workerId),
                               hasClaim,
                               claimPaused,
                               IsCombatHeld,
                               IsDirectlyControlled());

            switch (WorkerBrainRules.AlertMove(claimPaused, fallBack))
            {
                case WorkerBrainAction.FallBack:
                    StepFallback();
                    return true;
                case WorkerBrainAction.HoldPosition:
                    HoldPausedClaim();
                    return true;
                default:
                    EndAlertFallback(hasClaim, alertActive);
                    return false;
            }
        }

        private void StepFallback()
        {
            _holdingPausedClaim = false;
            _fallingBack = true;

            var manager = WorkManager.Instance;
            if (manager == null || !manager.TryGetAlertFallbackPoint(out var x, out var z))
            {
                // No fall-back point (no leader): stay put, but keep the claim walk suppressed.
                _fallbackMoving = false;
                return;
            }

            var position = transform.position;
            var dx = position.x - x;
            var dz = position.z - z;
            var distance = Mathf.Sqrt((dx * dx) + (dz * dz));
            if (!AlertFallbackRules.ShouldMove(_fallbackMoving, distance))
            {
                _fallbackMoving = false;
                return;
            }

            if (_fallbackMoving && !AlertFallbackRules.MayReissue(Time.time, _fallbackLastIssueAt))
            {
                return;
            }

            _fallbackLastIssueAt = Time.time;
            _fallbackMoving = true;
            _fallbackIssuedMove = true;
            MoveTowards(new Vector3(x, position.y, z));
        }

        private void HoldPausedClaim()
        {
            _fallingBack = false;
            _fallbackMoving = false;
            _fallbackIssuedMove = false;
            if (_holdingPausedClaim)
            {
                return;
            }

            _holdingPausedClaim = true;
            StopNavigation();
        }

        private void ResetAlertFallbackState()
        {
            _fallingBack = false;
            _fallbackMoving = false;
            _fallbackIssuedMove = false;
            _fallbackLastIssueAt = -1f;
            _holdingPausedClaim = false;
        }

        private void EndAlertFallback(bool hasClaim, bool alertStillActive)
        {
            var action = WorkerBrainRules.AlertExit(
                hasClaim, _fallingBack, _fallbackIssuedMove, alertStillActive);

            ResetAlertFallbackState();

            switch (action)
            {
                case WorkerBrainAction.ResumeClaim:
                    // The claim survived the pause: use the existing resume path to walk back to it.
                    _resumeAfterCombatHold = true;
                    _monitorTimer = 0f;
                    break;
                case WorkerBrainAction.Stop:
                    // One Stop, only for a claimless worker the brain itself walked to the fall-back point.
                    StopNavigation();
                    break;
            }
        }
    }
}
