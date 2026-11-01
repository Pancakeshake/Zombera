// Scope: direct-drive (WASD) tile-seam assist. A direct-driven unit has no agent path, so it stops at an
// unstitched 1 km tile seam even when the streaming service installed a seam link there. This partial detects a
// push across a nearby tile line, validates a real NavMesh path across the link with NavMesh.CalculatePath, and
// then hands that path to NavMeshAgent for one crossing: TryUpdateUsingDirectDrive returns false, the normal
// TryUpdateUsingNavMeshAgent tick runs, and TryTraverseOffMeshLink walks the link with no hand-written traversal,
// no nextPosition write and no Warp of our own. The assist ends when the unit is past the line, input no longer
// pushes across, the path is lost, or a timeout expires - never while a link is in progress.

#region

using UnityEngine;
using UnityEngine.AI;

#endregion

namespace Zombera.Characters
{
    public sealed partial class UnitController
    {
        private const int DirectSeamCornerCapacity = 16;

        [Header("Direct Seam Assist")]
        [Tooltip("World tile edge length in metres. Mirrors WorldMapSizeSettings.TileSizeMeters (1 km); Zombera.Gameplay " +
                 "cannot reference Zombera.World.City, so the value is serialized rather than read from that const.")]
        [SerializeField]
        [Min(0.1f)]
        private float _directSeamTileSizeMeters = 1000f;

        [Tooltip("Attempt a crossing only while the unit is this close to a tile line.")]
        [SerializeField]
        [Min(0.1f)]
        private float _directSeamTriggerMeters = 1.5f;

        [Tooltip("Minimum cosine between the requested velocity and the seam normal. Below it the push is along the " +
                 "seam, not across it.")]
        [SerializeField]
        [Range(0.05f, 0.99f)]
        private float _directSeamMinHeadingDot = 0.5f;

        [Tooltip("How far past the tile line the validated destination lies.")]
        [SerializeField]
        [Min(0.1f)]
        private float _directSeamFarPointMeters = 3f;

        [Tooltip("NavMesh.SamplePosition radius for the far point.")]
        [SerializeField]
        [Min(0.1f)]
        private float _directSeamSampleRadiusMeters = 2f;

        [Tooltip("Longest accepted corner-path length as a multiple of the straight distance to the far point.")]
        [SerializeField]
        [Min(1f)]
        private float _directSeamMaxDetourRatio = 2f;

        [Tooltip("The unit is considered across once it is this far past the line.")]
        [SerializeField]
        [Min(0.1f)]
        private float _directSeamCrossedMeters = 0.5f;

        [Tooltip("Assist lifetime before it gives up, unless a link is still being traversed.")]
        [SerializeField]
        [Min(0.1f)]
        private float _directSeamTimeoutSeconds = 2f;

        [Tooltip("Cooldown after a failed check or a non-crossing end. Never below 0.25 s.")]
        [SerializeField]
        [Min(0.25f)]
        private float _directSeamRetrySeconds = 0.25f;

        [Tooltip("Requested speed below which the unit is not treated as pushing.")]
        [SerializeField]
        [Min(0.01f)]
        private float _directSeamMinSpeed = 0.25f;

        private bool _directSeamAssistActive;
        private float _directSeamAssistStartTime;
        private float _directSeamNextAttemptAt;
        private DirectSeamPlan _directSeamPlan;
        private NavMeshPath _directSeamPath;

        // NavMeshPath's constructor calls into native code, which is forbidden in a MonoBehaviour field initializer.
        private NavMeshPath DirectSeamPath => _directSeamPath ??= new NavMeshPath();

        // Reused so the frame that samples and paths does not allocate.
        private readonly Vector3[] _directSeamCorners = new Vector3[DirectSeamCornerCapacity];

        /// <summary>
        ///     Runs one assist step. True means the assist owns this frame and the direct-drive tick must return
        ///     false so the agent tick can move and traverse. False on an ordinary frame or on the frame the
        ///     assist ends, so direct drive resumes without a gap.
        /// </summary>
        private bool TryUpdateDirectSeamAssist()
        {
            if (_directSeamAssistActive) return TickDirectSeamAssist();
            if (Time.unscaledTime < _directSeamNextAttemptAt) return false;
            if (!TryPlanDirectSeamAttempt()) return false;

            var now = Time.unscaledTime;
            if (!TryCheckDirectSeamPath(out var destination))
            {
                _directSeamNextAttemptAt = now + RetrySeconds;
                return false;
            }

            if (_agent.SetDestination(destination)) return StartDirectSeamAssist(now);

            _directSeamNextAttemptAt = now + RetrySeconds;
            return false;
        }

        private bool TickDirectSeamAssist()
        {
            if (_agent == null || !_agent.isOnNavMesh)
            {
                EndDirectSeamAssist(false);
                return false;
            }

            // The traversal owns the agent while it is on a link; the end conditions must wait for it to finish.
            if (_agent.isOnOffMeshLink) return true;

            var position = transform.position;
            var pastLine = (position.x - _directSeamPlan.LineX) * _directSeamPlan.NormalX
                           + (position.z - _directSeamPlan.LineZ) * _directSeamPlan.NormalZ;
            var pushDot = _directDriveVelocity.x * _directSeamPlan.NormalX
                          + _directDriveVelocity.z * _directSeamPlan.NormalZ;
            var pathInvalid = !_agent.pathPending
                              && (!_agent.hasPath || _agent.pathStatus != NavMeshPathStatus.PathComplete);

            var end = DirectSeamAssistMath.ShouldEnd(new DirectSeamEndInput(
                false,
                pathInvalid,
                Time.unscaledTime - _directSeamAssistStartTime,
                Mathf.Max(0.1f, _directSeamTimeoutSeconds),
                pushDot,
                pastLine,
                Mathf.Max(0.01f, _directSeamCrossedMeters)));

            if (end == DirectSeamEndReason.None) return true;

            EndDirectSeamAssist(end == DirectSeamEndReason.Crossed);
            return false;
        }

        private bool TryPlanDirectSeamAttempt()
        {
            var position = transform.position;
            return DirectSeamAssistMath.TryPlanAttempt(
                position.x,
                position.z,
                _directDriveVelocity.x,
                _directDriveVelocity.z,
                _directSeamTileSizeMeters,
                _directSeamTriggerMeters,
                _directSeamMinHeadingDot,
                _directSeamFarPointMeters,
                _directSeamMinSpeed,
                out _directSeamPlan);
        }

        /// <summary>One check per attempt: sample past the line, path from the unit, then accept or refuse.</summary>
        private bool TryCheckDirectSeamPath(out Vector3 destination)
        {
            destination = default;

            var farPoint = new Vector3(_directSeamPlan.FarX, transform.position.y, _directSeamPlan.FarZ);
            if (!NavMesh.SamplePosition(farPoint, out var hit, Mathf.Max(0.1f, _directSeamSampleRadiusMeters),
                    NavMesh.AllAreas))
                return false;

            var path = DirectSeamPath;
            if (!NavMesh.CalculatePath(transform.position, hit.position, NavMesh.AllAreas, path)) return false;

            var cornerCount = path.GetCornersNonAlloc(_directSeamCorners);
            var cornerLength = 0f;
            for (var i = 1; i < cornerCount; i++)
                cornerLength += Vector3.Distance(_directSeamCorners[i - 1], _directSeamCorners[i]);

            var sampledPastLine = (hit.position.x - _directSeamPlan.LineX) * _directSeamPlan.NormalX
                                  + (hit.position.z - _directSeamPlan.LineZ) * _directSeamPlan.NormalZ;

            if (!DirectSeamAssistMath.AcceptsPath(
                    path.status == NavMeshPathStatus.PathComplete,
                    cornerLength,
                    _directSeamPlan.StraightDistanceMeters,
                    sampledPastLine,
                    Mathf.Max(1f, _directSeamMaxDetourRatio)))
                return false;

            destination = hit.position;
            return true;
        }

        private bool StartDirectSeamAssist(float now)
        {
            _directSeamAssistActive = true;
            _directSeamAssistStartTime = now;
            return true;
        }

        /// <summary>
        ///     Clears the assist route exactly as <c>Stop()</c> clears a path, then leaves the agent running because
        ///     direct drive resumes on this same tick. A non-crossing end starts the retry cooldown.
        /// </summary>
        private void EndDirectSeamAssist(bool crossed)
        {
            _directSeamAssistActive = false;

            if (_agent != null && _agent.isOnNavMesh)
            {
                _agent.ResetPath();
                _agent.isStopped = false;
            }

            if (!crossed) _directSeamNextAttemptAt = Time.unscaledTime + RetrySeconds;
        }

        /// <summary>
        ///     Drops the assist without a crossing: EndDirectDrive, death, knockback or input lock. Does not touch
        ///     direct-drive state; the caller owns that.
        /// </summary>
        private void AbortDirectSeamAssist()
        {
            if (!_directSeamAssistActive) return;

            _directSeamAssistActive = false;

            if (_agent != null && _agent.isOnNavMesh)
            {
                _agent.ResetPath();
                _agent.isStopped = true;
            }
        }

        private float RetrySeconds => Mathf.Max(0.25f, _directSeamRetrySeconds);
    }
}
