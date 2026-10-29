#region

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Zombera.Systems;

#endregion

namespace Zombera.Characters
{
    /// <summary>
    ///     Smooth third-person follow camera for the player unit in the world scene.
    ///     Operates in top-down / isometric offset style suitable for squad gameplay.
    /// </summary>
    public sealed partial class PlayerFollowCamera : MonoBehaviour
    {
        [Header("Target")] [SerializeField] private Transform target;

        [Tooltip(
            "When no target is assigned, try to follow the first alive player Unit (e.g. scene Main Camera before PlayerSpawnWiringService runs).")]
        [SerializeField]
        private bool autoResolvePlayerTarget = true;

        [Header("Offset")] [SerializeField] private Vector3 offset = new(0f, 12f, -8f);

        [SerializeField] private float smoothSpeed = 8f;

        [Header("Stability")]
        [SerializeField] [Min(0.01f)] private float focusSmoothTime = 0.08f;
        [SerializeField] [Min(0f)] private float focusVerticalDeadZone = 0.03f;
        [SerializeField] [Min(0f)] private float lookSmoothing = 14f;

        [Header("Zoom")] [SerializeField] private float zoomSpeed = 2f;

        [SerializeField] private float minZoom = 5f;
        [SerializeField] private float maxZoom = 20f;
        [SerializeField] [Min(0.01f)] private float zoomSmoothTime = 0.08f;
        [SerializeField] [Min(1f)] private float maxScrollStepPerFrame = 120f;

        [Header("Scroll Tilt")] [SerializeField]
        private bool enableShiftScrollTilt = true;

        [SerializeField] [Min(0f)] private float shiftScrollTiltSpeed = 0.08f;

        [Header("Orbit")] [SerializeField] [Min(0f)]
        private float middleMouseOrbitSensitivity = 0.2f;

        [SerializeField] private bool invertMiddleMouseOrbit;
        [SerializeField] private bool allowVerticalOrbit = true;
        [SerializeField] private bool invertMiddleMouseVerticalOrbit;
        [SerializeField] private Vector2 verticalOrbitPitchRange = new(-80f, 85f);
        [SerializeField] [Min(0.01f)] private float orbitSmoothTime = 0.05f;
        [SerializeField] [Min(1f)] private float maxOrbitMouseDeltaPerFrame = 120f;
        private float _baseOffsetDistance = 1f;

        private float _currentZoomMultiplier = 1f;
        private float _targetZoomMultiplier = 1f;
        private Vector3 _focusPointVelocity;
        private bool _hasSmoothedFocusPoint;
        private Vector3 _smoothedFocusPoint;
        private bool _orbitInitialized;
        private float _orbitPitchDegrees;
        private float _orbitPitchVelocity;
        private float _targetOrbitPitchDegrees;
        private float _orbitYawDegrees;
        private float _orbitYawVelocity;
        private float _targetOrbitYawDegrees;
        private float _zoomVelocity;
        private bool _loggedMissingTarget;
        private float _nextAutoResolvePlayerAt;

        /// <summary>How long a LOST target must stay lost before this component idles itself.</summary>
        private const float TargetLostIdleSeconds = 2f;

        private bool _hadTarget;
        private float _targetLostAt = -1f;

        /// <summary>
        ///     The Transform this camera is following, or null.
        /// </summary>
        /// <remarks>
        ///     Read-only diagnostic surface. A world session ends by destroying the player, and "did this camera
        ///     keep a stale follow after the session ended" is the question that decides whether the main menu
        ///     inherits a camera parked at the world spawn - so it has to be readable from outside.
        /// </remarks>
        public Transform Target => target;
        private static readonly List<Unit> SPlayerBuffer = new(4);

        private void Awake()
        {
            // Ensure existing scenes that had this disabled still get full 3D orbit behavior.
            allowVerticalOrbit = true;
            SyncOrbitFromOffset();
        }

        private void LateUpdate()
        {
            TryResolvePlayerTargetIfNeeded();

            if (target == null)
            {
                LogMissingTargetWarningOnce();
                TickTargetLostShutdown();
                return;
            }

            _targetLostAt = -1f;
            _loggedMissingTarget = false;

            if (!_orbitInitialized) SyncOrbitFromOffset();

            HandleScrollInput();
            HandleMiddleMouseOrbit();

            // UNSCALED TIME, because this camera is a UI-layer concern rather than a gameplay one.
            //
            // Pausing sets Time.timeScale = 0, so Time.deltaTime is 0 — and the Mathf.Max floor below turned
            // that into a small NON-ZERO step every frame, which is what made the camera creep slowly toward
            // its target while paused instead of holding still. Two separate faults came from the same line:
            // the creep, and the fact that scroll-zoom and middle-mouse orbit apply their change over several
            // frames of smoothing, so with a frozen clock they never finished and the camera felt unresponsive
            // until the game was resumed.
            //
            // Real time is also the correct behaviour, not just the fix: mouse and keyboard input keep working
            // while paused (that is the point of pausing an RTS), so the camera that responds to them must keep
            // advancing. Simulation time stays frozen for the world; only the view moves.
            var frameDelta = Mathf.Max(0.0001f, Time.unscaledDeltaTime);
            SmoothOrbitAndZoom(frameDelta);
            var focusPoint = ResolveSmoothedFocusPoint(frameDelta);
            var orbitDistance = Mathf.Max(0.01f, EffectiveBaseDistance) * _currentZoomMultiplier;
            var orbitDirection = GetOrbitDirection();
            var desiredPosition = focusPoint + orbitDirection * orbitDistance;
            transform.position = Vector3.Lerp(transform.position, desiredPosition, EffectiveSmoothSpeed * frameDelta);

            var targetLookRotation = Quaternion.LookRotation(focusPoint + Vector3.up - transform.position,
                Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetLookRotation, lookSmoothing * frameDelta);
        }

        private void TryResolvePlayerTargetIfNeeded()
        {
            if (target != null || !autoResolvePlayerTarget || Time.unscaledTime < _nextAutoResolvePlayerAt) return;

            _nextAutoResolvePlayerAt = Time.unscaledTime + 0.25f;
            if (!TryResolvePlayerFollowTarget(SPlayerBuffer, out var resolved)) return;

            SetTarget(resolved);
        }

        private void LogMissingTargetWarningOnce()
        {
            if (_loggedMissingTarget) return;

            _loggedMissingTarget = true;
            if (!Application.isEditor && !Debug.isDebugBuild) return;

            Debug.LogWarning(
                $"[PlayerFollowCamera] No target assigned on '{name}'. Camera follow is idle.",
                this);
        }

        private static bool TryResolvePlayerFollowTarget(List<Unit> buffer, out Transform resolved)
        {
            resolved = null;
            if (UnitManager.Instance == null) return false;

            var players = UnitManager.Instance.GetUnitsByRole(UnitRole.Player, buffer);
            foreach (var u in players)
            {
                if (u == null) continue;

                resolved = u.transform;
                return true;
            }

            return false;
        }

        public void SetTarget(Transform newTarget)
        {
            if (target == newTarget)
            {
                if (target != null) SnapToTarget();
                return;
            }

            target = newTarget;
            _hadTarget = target != null;
            _targetLostAt = -1f;

            // A target arriving revives a component that idled itself after losing one.
            if (target != null) enabled = true;

            if (Application.isEditor || Debug.isDebugBuild)
                Debug.Log($"[PlayerFollowCamera] Target set to '{(target != null ? target.name : "null")}' on camera '{name}'.", this);

            if (target == null) return;
            SnapToTarget();
        }

        /// <summary>
        ///     Idles this component once a target it once had has been gone for a sustained period.
        /// </summary>
        /// <remarks>
        ///     THIS IS WHAT KEEPS THE PERSISTENT CAMERA FROM BEING STRANDED. On the shipped project the follow runs
        ///     through <c>PersistentDisplayCamera</c> - an authored <c>DontDestroyOnLoad</c> child of the GameManager
        ///     that the main menu then REUSES for its own display. When the player is destroyed (session failure,
        ///     quit to menu) the follow target goes null and this component used to return early forever, leaving
        ///     that camera parked wherever the world session had moved it: measured, the menu then rendered from the
        ///     world spawn roughly 12 km away, which reads in game as "the camera went back to the main menu".
        ///     <para>
        ///         A target that never existed is left alone - that is the legitimate pre-bind state, and
        ///         <c>TryResolvePlayerTargetIfNeeded</c> keeps looking for one. Only a target that was SET and then
        ///         LOST, and stayed lost, idles the component.
        ///     </para>
        /// </remarks>
        private void TickTargetLostShutdown()
        {
            if (!_hadTarget)
            {
                _targetLostAt = -1f;
                return;
            }

            if (_targetLostAt < 0f)
            {
                _targetLostAt = Time.unscaledTime;
                return;
            }

            if (Time.unscaledTime - _targetLostAt < TargetLostIdleSeconds) return;

            _targetLostAt = -1f;
            _hadTarget = false;
            enabled = false;

            if (Application.isEditor || Debug.isDebugBuild)
                Debug.Log(
                    "[PlayerFollowCamera] Follow target has been gone for " + TargetLostIdleSeconds +
                    "s; idling '" + name + "' instead of leaving it at its last position.", this);
        }

        private void SnapToTarget()
        {
            if (!_orbitInitialized) SyncOrbitFromOffset();

            var focusPoint = target.position;
            _smoothedFocusPoint = focusPoint;
            _focusPointVelocity = Vector3.zero;
            _hasSmoothedFocusPoint = true;
            var orbitDistance = Mathf.Max(0.01f, EffectiveBaseDistance) * _currentZoomMultiplier;
            var orbitDirection = GetOrbitDirection();
            var desiredPosition = focusPoint + orbitDirection * orbitDistance;
            transform.position = desiredPosition;
            transform.LookAt(focusPoint + Vector3.up * 1f);
        }

        private Vector3 ResolveSmoothedFocusPoint(float deltaTime)
        {
            var targetPoint = target.position;
            if (!_hasSmoothedFocusPoint)
            {
                _smoothedFocusPoint = targetPoint;
                _hasSmoothedFocusPoint = true;
                return _smoothedFocusPoint;
            }

            if (Mathf.Abs(targetPoint.y - _smoothedFocusPoint.y) < focusVerticalDeadZone)
                targetPoint.y = _smoothedFocusPoint.y;

            _smoothedFocusPoint = Vector3.SmoothDamp(
                _smoothedFocusPoint,
                targetPoint,
                ref _focusPointVelocity,
                Mathf.Max(0.01f, EffectiveFocusSmoothTime),
                Mathf.Infinity,
                deltaTime);

            return _smoothedFocusPoint;
        }

        private void HandleScrollInput()
        {
            if (Mouse.current == null) return;

            var scroll = Mathf.Clamp(Mouse.current.scroll.ReadValue().y,
                -Mathf.Max(1f, maxScrollStepPerFrame),
                Mathf.Max(1f, maxScrollStepPerFrame));

            if (Mathf.Abs(scroll) <= 0.01f) return;

            if (enableShiftScrollTilt && IsShiftPressed())
            {
                _targetOrbitPitchDegrees = ClampOrbitPitch(_targetOrbitPitchDegrees + scroll * shiftScrollTiltSpeed);
                return;
            }

            var baseDistance = Mathf.Max(0.01f, _baseOffsetDistance);
            _targetZoomMultiplier = Mathf.Clamp(_targetZoomMultiplier - scroll * zoomSpeed * 0.01f,
                minZoom / baseDistance, maxZoom / baseDistance);
        }

        private void HandleMiddleMouseOrbit()
        {
            if (Mouse.current == null || !Mouse.current.middleButton.isPressed) return;

            var maxDelta = Mathf.Max(1f, maxOrbitMouseDeltaPerFrame);
            var delta = Mouse.current.delta.ReadValue();
            delta.x = Mathf.Clamp(delta.x, -maxDelta, maxDelta);
            delta.y = Mathf.Clamp(delta.y, -maxDelta, maxDelta);
            if (delta.sqrMagnitude <= 0.0001f) return;

            var yawDirection = invertMiddleMouseOrbit ? -1f : 1f;
            _targetOrbitYawDegrees += delta.x * middleMouseOrbitSensitivity * yawDirection;
            _targetOrbitYawDegrees = Mathf.Repeat(_targetOrbitYawDegrees, 360f);

            if (!allowVerticalOrbit) return;

            var pitchDirection = invertMiddleMouseVerticalOrbit ? 1f : -1f;
            _targetOrbitPitchDegrees += delta.y * middleMouseOrbitSensitivity * pitchDirection;
            _targetOrbitPitchDegrees = ClampOrbitPitch(_targetOrbitPitchDegrees);
        }

        private void SmoothOrbitAndZoom(float deltaTime)
        {
            _currentZoomMultiplier = Mathf.SmoothDamp(
                _currentZoomMultiplier,
                _targetZoomMultiplier,
                ref _zoomVelocity,
                Mathf.Max(0.01f, zoomSmoothTime),
                Mathf.Infinity,
                deltaTime);

            _orbitYawDegrees = Mathf.SmoothDampAngle(
                _orbitYawDegrees,
                _targetOrbitYawDegrees,
                ref _orbitYawVelocity,
                Mathf.Max(0.01f, orbitSmoothTime),
                Mathf.Infinity,
                deltaTime);

            _orbitPitchDegrees = Mathf.SmoothDampAngle(
                _orbitPitchDegrees,
                _targetOrbitPitchDegrees,
                ref _orbitPitchVelocity,
                Mathf.Max(0.01f, orbitSmoothTime),
                Mathf.Infinity,
                deltaTime);

            _orbitPitchDegrees = ClampOrbitPitch(_orbitPitchDegrees);
        }

        private void SyncOrbitFromOffset()
        {
            _baseOffsetDistance = Mathf.Max(0.01f, offset.magnitude);
            var direction = offset / _baseOffsetDistance;

            _orbitYawDegrees = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            _orbitPitchDegrees = Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
            _orbitPitchDegrees = ClampOrbitPitch(_orbitPitchDegrees);
            _targetOrbitYawDegrees = _orbitYawDegrees;
            _targetOrbitPitchDegrees = _orbitPitchDegrees;
            _targetZoomMultiplier = _currentZoomMultiplier;
            _zoomVelocity = 0f;
            _orbitYawVelocity = 0f;
            _orbitPitchVelocity = 0f;
            _orbitInitialized = true;
        }

        private Vector3 GetOrbitDirection()
        {
            var yawRadians = _orbitYawDegrees * Mathf.Deg2Rad;
            var pitchRadians = _orbitPitchDegrees * Mathf.Deg2Rad;
            var horizontalMagnitude = Mathf.Cos(pitchRadians);

            var direction = new Vector3(
                Mathf.Sin(yawRadians) * horizontalMagnitude,
                Mathf.Sin(pitchRadians),
                Mathf.Cos(yawRadians) * horizontalMagnitude);

            return direction.sqrMagnitude <= 0.0001f ? Vector3.back : direction.normalized;
        }

        private float ClampOrbitPitch(float pitch)
        {
            var minPitch = Mathf.Clamp(Mathf.Min(verticalOrbitPitchRange.x, verticalOrbitPitchRange.y), -89f, 89f);
            var maxPitch = Mathf.Clamp(Mathf.Max(verticalOrbitPitchRange.x, verticalOrbitPitchRange.y), -89f, 89f);
            return Mathf.Clamp(pitch, minPitch, maxPitch);
        }

        private static bool IsShiftPressed()
        {
            if (Keyboard.current == null) return false;

            return Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed;
        }
    }
}