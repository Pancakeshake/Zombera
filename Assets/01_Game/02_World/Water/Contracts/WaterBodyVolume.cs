using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Marks a generated water body's host object and exposes its read-only runtime state.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The queryable body lives in <see cref="WaterBodyRuntime"/>, which holds no Unity objects and is owned by the
    ///     registry. This component is the SCENE half: it carries the stable identity and kind onto the generated
    ///     GameObject so an inspector, a gizmo, a save file or another system can find out which body an object belongs
    ///     to without reaching into the water system.
    ///     </para>
    ///     <para>
    ///     Deliberately a thin read-only view rather than a second source of truth. Everything it reports is copied from
    ///     the runtime body at generation time, so it cannot drift from what a query answers.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("Zombera/World/Ocean/Water Body Volume")]
    [DisallowMultipleComponent]
    public sealed class WaterBodyVolume : MonoBehaviour
    {
        [SerializeField]
        [Tooltip("Stable hydrology id of the body. Zero for the global ocean, which has no record of its own.")]
        private ulong _bodyId;

        [SerializeField]
        [Tooltip("Which kind of body this is, and therefore its query priority over overlapping bodies.")]
        private WaterBodyKind _kind;

        [SerializeField]
        [Tooltip("Still-water surface height. The wave displacement is applied on top of this at query time.")]
        private float _baseSurfaceY;

        [SerializeField]
        [Tooltip("Deepest water in this body, in metres, for a quick edit-time read.")]
        private float _maxDepthMeters;

        [SerializeField]
        [Tooltip("XZ extent of the body, for the selection gizmo and for an edit-time sanity read.")]
        private Rect _boundsXZ;

        [SerializeField]
        [Tooltip(
            "True while this body is registered and answering queries. False on a body that was superseded by a rebuild " +
            "and is waiting to be destroyed.")]
        private bool _isRegistered;

        /// <summary>Stable hydrology id. Passed through from the runtime body; never re-derived here.</summary>
        public ulong BodyId => _bodyId;

        /// <summary>Body kind, which is also its query priority over overlapping bodies.</summary>
        public WaterBodyKind Kind => _kind;

        /// <summary>Still-water surface height in world metres.</summary>
        public float BaseSurfaceY => _baseSurfaceY;

        /// <summary>Deepest water in this body, in metres.</summary>
        public float MaxDepthMeters => _maxDepthMeters;

        /// <summary>True while this body is registered and answering queries.</summary>
        public bool IsRegistered => _isRegistered;

        /// <summary>
        ///     Copies a runtime body's identity onto this component. Called once, at generation time.
        /// </summary>
        /// <remarks>
        ///     Internal because the runtime body is the authority: a caller outside this assembly setting a body's id or
        ///     kind would desynchronise the component from the registry, and the whole point of the component is that it
        ///     cannot do that.
        /// </remarks>
        internal void Bind(WaterBodyRuntime body)
        {
            if (body == null)
                return;
            _bodyId = body.StableId;
            _kind = body.Kind;
            _baseSurfaceY = body.BaseSurfaceY;
            _maxDepthMeters = body.MaxCenterDepth;
            _boundsXZ = body.BoundsXZ;
            _isRegistered = body.IsValid;
        }

        /// <summary>Records that this body left the registry, so a stale host stops claiming to be water.</summary>
        internal void MarkUnregistered() => _isRegistered = false;

        private void OnDrawGizmosSelected()
        {
            // Different hues per kind so a scene view makes an overlap obvious at a glance - which is exactly where the
            // river-over-lake-over-ocean priority is either right or wrong.
            Gizmos.color = _kind switch
            {
                WaterBodyKind.River => new Color(0.35f, 0.75f, 1f, 0.35f),
                WaterBodyKind.Lake => new Color(0.35f, 1f, 0.55f, 0.35f),
                _ => new Color(0.15f, 0.35f, 0.85f, 0.35f)
            };

            var extent = new Vector3(
                Mathf.Max(0.1f, _boundsXZ.width),
                Mathf.Max(0.1f, _maxDepthMeters),
                Mathf.Max(0.1f, _boundsXZ.height));
            Gizmos.DrawWireCube(
                new Vector3(_boundsXZ.center.x, _baseSurfaceY - (extent.y * 0.5f), _boundsXZ.center.y),
                extent);
        }
    }
}
