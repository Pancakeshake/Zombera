#region

using System;
using UnityEngine;

#endregion

namespace Zombera.Combat
{
    /// <summary>
    ///     Moves a katana's blade between its scabbard and the hand, by animating the blade CHILD of a single
    ///     compound prefab.
    /// </summary>
    /// <remarks>
    ///     WHY ANIMATE A CHILD RATHER THAN SWAP SOCKETS. The previous design attached the blade and the saya as
    ///     separate visuals on separate sockets and rebuilt them when the state changed. That fought the
    ///     prefab's own contents — the saya existed BOTH as a prefab child and as an additional visual piece, so
    ///     it rendered twice — and it needed the socket maths to be right in two places at once.
    ///
    ///     With the whole weapon as one prefab, the sheathed and drawn poses are just two local transforms of
    ///     the blade object. No sockets are involved, nothing is rebuilt, and the transition is one lerp. The
    ///     saya child is never touched, so it cannot move by accident.
    ///
    ///     Both poses are AUTHORED BY POSITIONING the blade in the Scene view and capturing it (see the
    ///     inspector), rather than typed in - placing a mesh by eye and reading the transform back is far more
    ///     reliable than deriving the numbers, and it is how the hip placement was settled.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class KatanaSheathController : MonoBehaviour
    {
        [Header("Blade")]
        [Tooltip("The blade object inside this prefab. Its local transform is driven between the two poses.")]
        [SerializeField]
        private Transform blade;

        [Header("Authored Poses")]
        [Tooltip("Blade local position while stowed in the scabbard.")]
        [SerializeField]
        private Vector3 sheathedLocalPosition;

        [SerializeField]
        private Vector3 sheathedLocalEulerAngles;

        [Tooltip("Blade local position while held in the hand.")]
        [SerializeField]
        private Vector3 drawnLocalPosition;

        [SerializeField]
        private Vector3 drawnLocalEulerAngles;

        [Header("Transition")]
        [SerializeField]
        [Min(0f)]
        [Tooltip("Seconds for the blade to travel between scabbard and hand. 0 snaps instantly.")]
        private float transitionSeconds = 0.35f;

        [SerializeField] private bool startSheathed = true;
        [SerializeField] private bool logTransitions = true;

        private Vector3 _fromPosition;
        private Vector3 _fromEuler;
        private bool _isSheathed;
        private float _transitionProgress = 1f;
        private bool _initialised;

        /// <summary>True when the blade is stowed (or travelling toward stowed).</summary>
        public bool IsSheathed => _isSheathed;

        /// <summary>True while a transition is in flight.</summary>
        public bool IsTransitioning => _transitionProgress < 1f;

        private void Awake()
        {
            Initialise();
        }

        /// <summary>
        ///     Resolves the blade if it was not wired, and applies the starting pose.
        /// </summary>
        /// <remarks>
        ///     The blade is found by name as a fallback so a prefab saved before the field was populated still
        ///     works, and so the inspector capture has something to write into.
        /// </remarks>
        public void Initialise()
        {
            if (_initialised) return;
            _initialised = true;

            if (blade == null)
            {
                blade = transform.Find("Blade");
                if (blade == null && transform.childCount > 0) blade = transform.GetChild(0);
            }

            _isSheathed = startSheathed;
            _transitionProgress = 1f;
            ApplyPose(_isSheathed ? sheathedLocalPosition : drawnLocalPosition,
                _isSheathed ? sheathedLocalEulerAngles : drawnLocalEulerAngles);
        }

        /// <summary>
        ///     Stows or draws the blade. A no-op when already in that state and not travelling.
        /// </summary>
        public void SetSheathed(bool sheathed)
        {
            Initialise();

            if (_isSheathed == sheathed && !IsTransitioning) return;

            _fromPosition = blade != null ? blade.localPosition : Vector3.zero;
            _fromEuler = blade != null ? blade.localRotation.eulerAngles : Vector3.zero;

            _isSheathed = sheathed;
            _transitionProgress = transitionSeconds <= 0f ? 1f : 0f;

            if (_transitionProgress >= 1f) ApplyPoseFor(sheathed);
            if (logTransitions)
                Debug.Log($"[KatanaSheathController] {(sheathed ? "Sheathing" : "Drawing")} blade.", this);
        }

        private void Update()
        {
            if (_transitionProgress >= 1f || blade == null) return;

            _transitionProgress = Mathf.Clamp01(
                _transitionProgress + Time.deltaTime / Mathf.Max(0.0001f, transitionSeconds));

            var targetPos = _isSheathed ? sheathedLocalPosition : drawnLocalPosition;
            var targetEuler = _isSheathed ? sheathedLocalEulerAngles : drawnLocalEulerAngles;

            // Smoothed so the blade eases out of the scabbard instead of sliding at a constant rate.
            var t = Mathf.SmoothStep(0f, 1f, _transitionProgress);
            blade.localPosition = Vector3.Lerp(_fromPosition, targetPos, t);
            blade.localRotation = Quaternion.Euler(Vector3.Lerp(_fromEuler, targetEuler, t));
        }

        private void ApplyPoseFor(bool sheathed)
        {
            ApplyPose(sheathed ? sheathedLocalPosition : drawnLocalPosition,
                sheathed ? sheathedLocalEulerAngles : drawnLocalEulerAngles);
        }

        private void ApplyPose(Vector3 position, Vector3 euler)
        {
            if (blade == null) return;
            blade.localPosition = position;
            blade.localRotation = Quaternion.Euler(euler);
        }

        /// <summary>
        ///     Writes the blade's CURRENT local transform into one of the two poses.
        /// </summary>
        /// <remarks>
        ///     This is the authoring path: pose the blade in the Scene view, call this, and the pose is captured
        ///     exactly as placed. Used by the inspector buttons rather than by gameplay.
        /// </remarks>
        public void CapturePoseFromBlade(bool asSheathed)
        {
            if (blade == null) blade = transform.Find("Blade");
            if (blade == null) return;

            if (asSheathed)
            {
                sheathedLocalPosition = blade.localPosition;
                sheathedLocalEulerAngles = blade.localRotation.eulerAngles;
            }
            else
            {
                drawnLocalPosition = blade.localPosition;
                drawnLocalEulerAngles = blade.localRotation.eulerAngles;
            }
        }

        /// <summary>Moves the blade to a pose immediately, for previewing while authoring.</summary>
        public void PreviewPose(bool sheathed)
        {
            if (blade == null) blade = transform.Find("Blade");
            _isSheathed = sheathed;
            _transitionProgress = 1f;
            ApplyPoseFor(sheathed);
        }

        /// <summary>The blade transform this controller drives. Exposed for the authoring inspector.</summary>
        public Transform Blade => blade;

        /// <summary>Whether both poses have been given a value yet.</summary>
        public bool HasAuthoredPoses =>
            sheathedLocalPosition != drawnLocalPosition || sheathedLocalEulerAngles != drawnLocalEulerAngles;

        /// <summary>
        ///     Copy the authored poses between two instances — used to push edits made on a live instance back
        ///     onto the prefab asset without hand-copying six numbers.
        /// </summary>
        public void CopyPosesFrom(KatanaSheathController other)
        {
            if (other == null) return;
            sheathedLocalPosition = other.sheathedLocalPosition;
            sheathedLocalEulerAngles = other.sheathedLocalEulerAngles;
            drawnLocalPosition = other.drawnLocalPosition;
            drawnLocalEulerAngles = other.drawnLocalEulerAngles;
            transitionSeconds = other.transitionSeconds;
            startSheathed = other.startSheathed;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            if (blade == null) blade = transform.Find("Blade");
        }
#endif
    }
}
