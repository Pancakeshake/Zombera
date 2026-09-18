using UnityEngine;

namespace Zombera.World.Crest
{
    /// <summary>
    /// The serialized, versioned fingerprint of the generated Crest water root this component sits on.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Reconciliation used to rewrite every matched root's settings, rewrite every point and rebuild the
    ///     spline mesh unconditionally, so an unchanged plan paid the entire update cost. This component is the
    ///     cheap equality test that lets <see cref="CrestInlandWaterReconciler" /> skip such a root completely:
    ///     no point writes, no <c>UpdateSpline</c>, no activate/deactivate, no registration work.
    ///     </para>
    ///     <para>
    ///     Stored signed because Unity's serializer round-trips <c>long</c> reliably; the bit pattern is
    ///     identical. Never write this by hand - <see cref="CrestWaterFingerprints" /> is the only source, and
    ///     it is written immediately after the root's contents are brought up to date.
    ///     </para>
    ///     <para>
    ///     Being serialized is what makes the no-op path survive a domain reload: the component reloads with the
    ///     same hierarchy it describes, so the equality test still holds and the build stays mutation-free.
    ///     </para>
    /// </remarks>
    [AddComponentMenu("Zombera/World/Crest Water Root Fingerprint")]
    [DisallowMultipleComponent]
    public sealed class CrestWaterRootFingerprint : MonoBehaviour
    {
        [SerializeField] private int _version;
        [SerializeField] private long _fingerprint;

        /// <summary>
        ///     True when this root already satisfies <paramref name="fingerprint" />. A component written by an
        ///     older hashing scheme never matches, so a scheme change forces a recompute instead of being
        ///     silently skipped.
        /// </summary>
        internal bool Matches(ulong fingerprint) =>
            _version == CrestWaterFingerprints.Version &&
            _fingerprint == unchecked((long)fingerprint);

        /// <summary>Records the fingerprint of the contents just applied to this root.</summary>
        internal void Store(ulong fingerprint)
        {
            _version = CrestWaterFingerprints.Version;
            _fingerprint = unchecked((long)fingerprint);
        }
    }
}
