using UnityEngine;

namespace Zombera.World.Crest
{
    /// <summary>
    /// Per-point carve metadata for an authored river, sitting alongside a Crest <c>SplinePoint</c>.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Crest's own <c>SplinePointData</c> carries presentation values - radius multiplier (width) and wave
    ///     weight - and has no concept of a carve. Bed depth and "this point is a waterfall" are carve decisions,
    ///     so they live in a companion component rather than being smuggled into a wave weight.
    ///     </para>
    ///     <para>
    ///     OPTIONAL BY DESIGN. A spline point without this component takes the source's fallback depth and is
    ///     not a waterfall, so a designer can lay a centreline first and add carve detail only where it differs.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("Zombera/World/World River Point Metadata")]
    [DisallowMultipleComponent]
    public sealed class WorldRiverPointMetadata : MonoBehaviour
    {
        [Tooltip("Bed clearance below the authored water level, in metres.")]
        [SerializeField] private float _carveDepthMeters = 4f;

        [Tooltip("True when this point is a DELIBERATE waterfall: the only place the profile may step down.")]
        [SerializeField] private bool _isWaterfall;

        /// <summary>Bed clearance below the authored water level, never below the carve's own floor.</summary>
        public float CarveDepthMeters
        {
            get => Mathf.Max(0.25f, _carveDepthMeters);
            set => _carveDepthMeters = value;
        }

        /// <summary>
        ///     True when this point is a deliberate waterfall, so the reach's monotone fit must not smooth the
        ///     drop away.
        /// </summary>
        public bool IsWaterfall
        {
            get => _isWaterfall;
            set => _isWaterfall = value;
        }
    }
}
