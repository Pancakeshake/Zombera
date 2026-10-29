// Move-order path feedback: once a MoveTo order's path settles, resolve its NavMeshPathStatus and make a failed
// order observable (log PathPartial; optionally Stop a PathInvalid one). A PathPartial order walks to its reachable
// end and then stalls silently, which is what a move order across a NavMesh tile seam looks like today.
//
// Keyed on the ORDER (MoveTarget / HasMoveTarget), not on _agent.hasPath: the movement-state contract in
// TryUpdateUsingNavMeshAgent clears HasMoveTarget on the first low-velocity frame, and Unity clears hasPath when the
// agent stops, so either one would hide the order before its path has settled.

#region

using UnityEngine;
using UnityEngine.AI;

#endregion

namespace Zombera.Characters
{
    public sealed partial class UnitController
    {
        private const int MovePathCornerCapacity = 16;
        private const float MovePathNewOrderSqrDistance = 0.25f;

        [Header("Move Path Feedback")]
        [Tooltip("Log one warning per player move order whose NavMesh path is PathPartial or PathInvalid.")]
        [SerializeField]
        private bool logPartialMovePaths = true;

        [Tooltip("Stop the agent when a move order's path is PathInvalid (no NavMesh path at all).")]
        [SerializeField]
        private bool stopOnInvalidMovePath = true;

        // NavMeshPath's constructor calls InitializeNavMeshPath (native), which Unity forbids in a MonoBehaviour
        // constructor or field initializer - it aborts UnitController's construction. Create it at first use; the
        // field and the corner buffer are then reused, so the per-order check allocates nothing.
        private NavMeshPath _movePath;
        private readonly Vector3[] _moveCorners = new Vector3[MovePathCornerCapacity];

        private bool _movePathHasOrder;
        private bool _movePathChecked;
        private bool _movePathHadTarget;
        private Vector3 _movePathOrderTarget;

        public NavMeshPathStatus LastMovePathStatus { get; private set; } = NavMeshPathStatus.PathComplete;
        public Vector3 LastMoveReachableEnd { get; private set; }
        public bool LastMoveWasPartial => LastMovePathStatus == NavMeshPathStatus.PathPartial;

        /// <summary>
        ///     One evaluation per move order, on the first tick after its path stops being pending. Called from
        ///     TryUpdateUsingNavMeshAgent after the closed-door pass, so a pending door re-issue is not read as final.
        /// </summary>
        private void TryReportMovePathStatus()
        {
            if (_agent == null) return;
            if (!IsPlayerControlledRole()) return;

            // A unit crossing an off-mesh link (a door or a tile-seam link) is making progress: the agent's velocity
            // can read low and its path can look unfinished while it crosses, so never latch or report on that tick.
            if (_agent.isOnOffMeshLink) return;

            TrackMovePathOrder();

            if (!_movePathHasOrder || _movePathChecked) return;
            if (_agent.pathPending) return;

            // A PathPartial while the door pass is re-issuing the same order is not final: its path is being rebuilt.
            // The check stays unevaluated, so the re-issued path is the one reported.
            if (_doorReissuePending) return;

            _movePathChecked = true;
            var path = _movePath ??= new NavMeshPath();
            if (!_agent.CalculatePath(_movePathOrderTarget, path)) return;

            LastMovePathStatus = path.status;
            var cornerCount = path.GetCornersNonAlloc(_moveCorners);
            LastMoveReachableEnd = cornerCount > 0 ? _moveCorners[cornerCount - 1] : _movePathOrderTarget;

            if (path.status == NavMeshPathStatus.PathComplete) return;

            if (logPartialMovePaths)
                Debug.LogWarning("[UnitController] move order " + path.status + " end=" + LastMoveReachableEnd, this);

            // No direct-control API (IsDirectDriving) exists in this tree yet, so an active direct-drive session has
            // no move order to report: HasMoveTarget is false whenever MoveInput drives the unit, and that is the
            // only gate available. Never Stop() for a direct-drive input.
            if (path.status == NavMeshPathStatus.PathInvalid && stopOnInvalidMovePath) Stop();
        }

        /// <summary>Latches a new order from MoveTo's MoveTarget/HasMoveTarget writes; releases it once evaluated.</summary>
        private void TrackMovePathOrder()
        {
            var hasTarget = HasMoveTarget;
            var targetChanged = (MoveTarget - _movePathOrderTarget).sqrMagnitude > MovePathNewOrderSqrDistance;
            var newOrder = hasTarget && (!_movePathHadTarget || targetChanged);
            _movePathHadTarget = hasTarget;

            if (newOrder)
            {
                _movePathHasOrder = true;
                _movePathChecked = false;
                _movePathOrderTarget = MoveTarget;
                return;
            }

            // HasMoveTarget is cleared on the first low-velocity frame, often before the path settles, so an
            // unevaluated order stays latched; once evaluated it is released as soon as the target intent is gone.
            if (!hasTarget && _movePathChecked) _movePathHasOrder = false;
        }
    }
}
