// Scope: direct (player WASD) drive for UnitController — velocity easing, aim rotation and lifecycle.

#region

using UnityEngine;
using Zombera.Characters.DirectControl;

#endregion

namespace Zombera.Characters
{
    public sealed partial class UnitController
    {
        [Header("Direct Control")]
        [SerializeField] private float directMoveAcceleration = 30f;
        [SerializeField] [Tooltip("Degrees per second.")] private float directAimTurnSpeed = 720f;
        [SerializeField] [Tooltip("Degrees per second.")] private float directCameraFacingTurnSpeed = 540f;

        private bool _isDirectDriving;
        private bool _directDriveResetPathPending;
        private bool _directDriveSnapPending;
        private Vector3 _directDriveVelocity;
        private bool _hasDirectAimPoint;
        private Vector3 _directAimPoint;
        private bool _hasDirectFacingDirection;
        private Vector3 _directFacingDirection;

        public bool IsDirectDriving => _isDirectDriving;

        /// <summary>
        ///     Effective speed for the current frame — base, agility/encumbrance/posture and the sprint and
        ///     move-start ramps — computed the same way <c>ApplyEffectiveMoveSpeed</c> computes it.
        /// </summary>
        public float DirectDriveSpeed => ComputeEffectiveMoveSpeed();

        public void BeginDirectDrive()
        {
            if (_isDirectDriving) return;

            _isDirectDriving = true;
            _directDriveResetPathPending = true;
            _directDriveSnapPending = false;
            _directDriveVelocity = Vector3.zero;
            _hasDirectAimPoint = false;
            _hasDirectFacingDirection = false;
            IsMoving = false;
            HasMoveTarget = false;
        }

        public void EndDirectDrive()
        {
            if (!_isDirectDriving) return;

            _isDirectDriving = false;
            _directDriveResetPathPending = false;
            _directDriveVelocity = Vector3.zero;
            _hasDirectAimPoint = false;
            _hasDirectFacingDirection = false;

            AbortDirectSeamAssist();

            if (_agent != null)
            {
                _agent.updateRotation = true;
                if (_agent.isOnNavMesh) _agent.velocity = Vector3.zero;
            }

            Stop();
        }

        public void SetDirectDriveVelocity(Vector3 worldVelocity)
        {
            SetDirectDriveVelocity(worldVelocity, false);
        }

        /// <summary>
        ///     Requests a velocity for the next tick. <paramref name="snap" /> applies it as-is instead of easing
        ///     toward it, which the dodge burst needs so the 0.35 s step is not eaten by the acceleration ramp.
        /// </summary>
        public void SetDirectDriveVelocity(Vector3 worldVelocity, bool snap)
        {
            _directDriveVelocity = new Vector3(worldVelocity.x, 0f, worldVelocity.z);
            if (snap) _directDriveSnapPending = true;
        }

        /// <summary>
        ///     Sets the ground-flat direction to turn toward while direct driving; <c>null</c> clears it. An aim
        ///     point still takes priority, so combat facings can override the camera.
        /// </summary>
        public void SetDirectFacingDirection(Vector3? flatDirection)
        {
            _hasDirectFacingDirection = flatDirection.HasValue;
            if (flatDirection.HasValue) _directFacingDirection = flatDirection.Value;
        }

        public void SetDirectAimPoint(Vector3? point)
        {
            _hasDirectAimPoint = point.HasValue;
            if (point.HasValue) _directAimPoint = point.Value;
        }

        /// <summary>Keeps the regen pause open while a block is held, like a sprint does.</summary>
        public void HoldStaminaRegen(float now)
        {
            _staminaRegenCooldownAt = DirectBlockStamina.HoldRegenCooldown(
                _staminaRegenCooldownAt,
                now,
                unitStats != null ? unitStats.StaminaRegenDelaySeconds : 0f);
        }

        /// <summary>
        ///     Drives the agent directly for one frame. Returns false when the caller should fall through to
        ///     the normal agent/fallback tick.
        /// </summary>
        private bool TryUpdateUsingDirectDrive()
        {
            if (!_isDirectDriving) return false;
            if (_agent == null || !_agent.isOnNavMesh)
            {
                AbortDirectSeamAssist();
                return false;
            }

            PrepareAgentForDirectDrive();

            var dt = Time.deltaTime;
            var easedVelocity = _directDriveSnapPending
                ? _directDriveVelocity
                : DirectMoveMath.EaseVelocity(_agent.velocity, _directDriveVelocity, directMoveAcceleration, dt);
            _directDriveSnapPending = false;

            // A validated seam crossing hands the agent a real path for one crossing: let the NavMesh tick and the
            // existing off-mesh-link traversal do the work instead of pushing the agent off the seam link.
            if (TryUpdateDirectSeamAssist()) return false;

            _agent.velocity = easedVelocity;

            RotateForDirectDrive(easedVelocity);

            var speed = easedVelocity.magnitude;
            var moving = speed > 0.05f;

            // Mirror the agent tick's movement-state contract so UpdateAnimator does not zero instantly.
            IsMoving = moving;
            HasMoveTarget = false;

            if (moving)
            {
                var distanceThisFrame = speed * dt;
                TryRecordHeavyCarryWalkDistance(distanceThisFrame);
                TickStamina(distanceThisFrame, IsSprinting);
            }
            else
            {
                TickStamina(0f, false);
            }

            UpdateAnimator(moving ? speed : 0f);

            return true;
        }

        private void PrepareAgentForDirectDrive()
        {
            // The assist handed a real path to the agent; resetting it here would abort the crossing.
            if (_directSeamAssistActive) return;

            if (_agent.isStopped) _agent.isStopped = false;
            _agent.updateRotation = false;

            // Reset the path on begin; afterwards only when something (an AI order) started one.
            if (!_directDriveResetPathPending && !_agent.hasPath && !_agent.pathPending) return;

            _agent.ResetPath();
            _directDriveResetPathPending = false;
        }

        private void RotateForDirectDrive(Vector3 velocity)
        {
            if (_hasDirectAimPoint)
            {
                RotateTowardsPosition(_directAimPoint, directAimTurnSpeed);
                return;
            }

            if (_hasDirectFacingDirection)
            {
                var yaw = DirectFacingMath.StepYaw(
                    transform.eulerAngles.y,
                    DirectFacingMath.YawDegrees(_directFacingDirection),
                    directCameraFacingTurnSpeed,
                    Time.deltaTime);
                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                return;
            }

            var planarVelocity = new Vector3(velocity.x, 0f, velocity.z);
            if (planarVelocity.sqrMagnitude > 0.01f) Rotate(planarVelocity);
        }
    }
}
