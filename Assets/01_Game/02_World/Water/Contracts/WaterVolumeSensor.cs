using System;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Reports when a tracked object enters, exits or changes water body, and when it becomes submerged.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Rather than a physics trigger, the sensor asks <see cref="IWorldWaterVolumeQuery"/> directly. A trigger volume
    ///     would need a collider per body, a rigidbody on every swimmer, and would fire through Unity's fixed-step
    ///     physics - which quantises the moment of entering the water to a physics tick and misses a fast-moving object
    ///     entirely. A direct query is evaluated on the sensor's own schedule and cannot miss.
    ///     </para>
    ///     <para>
    ///     Events fire only on an actual CHANGE. Re-entering the same body, or continuing to be submerged, does not
    ///     re-fire, because a listener that starts a sound or a shader transition has no way to tell a duplicate event
    ///     from a real one. This is what <c>WaterVolumeSensorTests</c> pins.
    ///     </para>
    ///     <para>
    ///     Allocation-free per evaluation: the query writes into a struct, and nothing here allocates on the hot path.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("Zombera/World/Ocean/Water Volume Sensor")]
    [DisallowMultipleComponent]
    public sealed class WaterVolumeSensor : MonoBehaviour
    {
        /// <summary>What changed about the water state.</summary>
        public enum ChangeKind
        {
            /// <summary>Nothing changed.</summary>
            None = 0,

            /// <summary>Entered water, having been out of it.</summary>
            EnteredWater = 1,

            /// <summary>Left water, having been in it.</summary>
            ExitedWater = 2,

            /// <summary>Moved from one body to another without leaving water.</summary>
            ChangedBody = 3
        }

        /// <summary>Receives a water transition. Raised only when something actually changed.</summary>
        /// <param name="sample">The water state at the moment of the transition.</param>
        /// <param name="kind">Which transition occurred.</param>
        public delegate void WaterStateHandler(in WaterVolumeSample sample, ChangeKind kind);

        [Header("Source")]
        [SerializeField]
        [Tooltip("The water query to sample. Resolved from this component's own GameObject when empty.")]
        private MonoBehaviour _waterQuerySource;

        [Header("Sampling")]
        [SerializeField]
        [Tooltip(
            "The point tested against the water, in this transform's local space. Defaults to the origin, i.e. the " +
            "object's own position; offset it to test a character's feet or centre rather than its pivot.")]
        private Vector3 _sampleOffset = Vector3.zero;

        [SerializeField, Min(0f)]
        [Tooltip(
            "Seconds between evaluations. Zero evaluates every frame. A non-zero interval is the cheap option for a " +
            "sensor that only needs to drive a sound or an ambient change.")]
        private float _sampleIntervalSeconds;

        [SerializeField]
        [Tooltip(
            "Evaluate in Edit Mode as well as at runtime, so a scene-view gizmo stays accurate while authoring water.")]
        private bool _evaluateInEditMode;

        private IWorldWaterVolumeQuery _query;
        private float _nextSampleTime;

        /// <summary>True when the last evaluation found the sample point in water.</summary>
        public bool IsInWater { get; private set; }

        /// <summary>True when the last evaluation found the sample point at or below the surface.</summary>
        public bool IsSubmerged { get; private set; }

        /// <summary>Kind of the body the sample point is currently in, or ocean when out of water.</summary>
        public WaterBodyKind CurrentKind { get; private set; }

        /// <summary>Stable id of the body the sample point is currently in, or 0 when out of water.</summary>
        public ulong CurrentBodyId { get; private set; }

        /// <summary>The most recent sample. Default when the point is not in water.</summary>
        public WaterVolumeSample CurrentSample { get; private set; }

        /// <summary>Raised when the point enters water, having been out of it.</summary>
        public event WaterStateHandler EnteredWater;

        /// <summary>Raised when the point leaves water, having been in it.</summary>
        public event WaterStateHandler ExitedWater;

        /// <summary>Raised when the point moves from one body to another without leaving water.</summary>
        public event WaterStateHandler ChangedBody;

        /// <summary>Raised when the point's submersion state flips.</summary>
        public event Action<bool> UnderwaterChanged;

        private void Awake() => ResolveQuery();

        private void OnEnable()
        {
            ResolveQuery();
            // Evaluate immediately so a sensor enabled while already in water reports EnteredWater rather than waiting
            // for the first scheduled tick, which would leave a listener believing the object is dry.
            Evaluate();
        }

        private void Update()
        {
            if (!Application.isPlaying && !_evaluateInEditMode)
                return;
            if (_sampleIntervalSeconds > 0f)
            {
                if (Time.time < _nextSampleTime)
                    return;
                _nextSampleTime = Time.time + _sampleIntervalSeconds;
            }

            Evaluate();
        }

        /// <summary>
        ///     Evaluates the water state at the sample point and raises the events the change implies.
        /// </summary>
        /// <remarks>
        ///     Public so a caller with its own schedule can drive the sensor directly, and so tests can evaluate without
        ///     relying on a frame having passed.
        /// </remarks>
        public void Evaluate()
        {
            if (_query == null)
                ResolveQuery();
            if (_query == null || !_query.IsReady)
                return;

            var worldPoint = transform.TransformPoint(_sampleOffset);
            var found = _query.TrySample(worldPoint, out var sample);

            // A DIFFERENT BODY is a body change, not an exit followed by an enter. Emitting exit-then-enter for a swimmer
            // crossing from a river into the sea would make a listener restart its enter behaviour, which reads as the
            // water cutting out for a frame.
            if (found && IsInWater && sample.BodyId != CurrentBodyId)
            {
                CurrentSample = sample;
                CurrentKind = sample.Kind;
                CurrentBodyId = sample.BodyId;
                RaiseChangedBody();
                UpdateSubmersion(sample);
                return;
            }

            if (found == IsInWater)
            {
                if (found)
                {
                    // Same body: refresh the sample without raising anything, so a listener reading CurrentSample gets
                    // the live surface height rather than the height at the moment it entered.
                    CurrentSample = sample;
                    UpdateSubmersion(sample);
                }

                return;
            }

            if (found)
            {
                IsInWater = true;
                CurrentSample = sample;
                CurrentKind = sample.Kind;
                CurrentBodyId = sample.BodyId;
                RaiseEntered();
                UpdateSubmersion(sample);
                return;
            }

            IsInWater = false;
            CurrentKind = WaterBodyKind.Ocean;
            CurrentBodyId = 0UL;
            CurrentSample = default;
            RaiseExited();
            UpdateSubmersion(default);
        }

        private void UpdateSubmersion(in WaterVolumeSample sample)
        {
            var submerged = IsInWater && sample.IsSubmerged;
            if (submerged == IsSubmerged)
                return;
            IsSubmerged = submerged;
            UnderwaterChanged?.Invoke(submerged);
        }

        private void RaiseEntered()
        {
            var handler = EnteredWater;
            handler?.Invoke(CurrentSample, ChangeKind.EnteredWater);
        }

        private void RaiseExited()
        {
            var handler = ExitedWater;
            handler?.Invoke(CurrentSample, ChangeKind.ExitedWater);
        }

        private void RaiseChangedBody()
        {
            var handler = ChangedBody;
            handler?.Invoke(CurrentSample, ChangeKind.ChangedBody);
        }

        /// <summary>
        ///     Resolves the query from the serialized source, falling back to this GameObject.
        /// </summary>
        /// <remarks>
        ///     Resolved in <c>Awake</c> and cached rather than looked up per evaluation: a water system is a scene-visible
        ///     singleton and a per-frame <c>GetComponent</c> in a sensor attached to every swimmer is exactly the kind of
        ///     avoidable per-frame cost the project's performance rules exclude.
        /// </remarks>
        private void ResolveQuery()
        {
            if (_waterQuerySource is IWorldWaterVolumeQuery typed)
            {
                _query = typed;
                return;
            }

            _query = GetComponent<IWorldWaterVolumeQuery>();
            if (_query == null)
                _query = GetComponentInParent<IWorldWaterVolumeQuery>();
        }

        private void OnDrawGizmosSelected()
        {
            var worldPoint = transform.TransformPoint(_sampleOffset);
            Gizmos.color = IsInWater ? new Color(0.2f, 0.7f, 1f, 0.9f) : new Color(1f, 0.6f, 0.2f, 0.9f);
            Gizmos.DrawWireSphere(worldPoint, 0.35f);
        }
    }
}
