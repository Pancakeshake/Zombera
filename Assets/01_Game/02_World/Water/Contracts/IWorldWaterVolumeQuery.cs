using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Read-only runtime questions about the generated water bodies.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     This is the supported foundation for buoyancy, swimming, wakes and caustics, none of which exist in V1.
    ///     It is deliberately a pure QUERY surface: nothing here mutates a body, and every member is safe to call
    ///     from a per-frame update without allocating.
    ///     </para>
    ///     <para>
    ///     Implemented by <c>WorldWaterSystem</c>. Where generated footprints overlap the body is chosen by
    ///     <see cref="WaterBodyKind"/> priority - river over lake over ocean - so a caller never has to resolve an
    ///     overlap itself. A miss (no body at all) is reported by returning false, never by a zeroed sample.
    ///     </para>
    ///     <para>
    ///     Surface height and normal are WAVE-DISPLACED, using the same CPU parameters that drive the shader, so a
    ///     sampled height and the drawn surface are intended to agree to within the wave model's own precision. That
    ///     parity is NOT currently tested against the shader - see <c>WaterWaveSampler</c> - so treat it as a design
    ///     intent rather than a guaranteed invariant.
    ///     </para>
    /// </remarks>
    public interface IWorldWaterVolumeQuery
    {
        /// <summary>
        ///     True once bodies have been generated and the registry is queryable. False before the first build and
        ///     after a teardown; callers must treat a false here as "unknown", not as "no water".
        /// </summary>
        bool IsReady { get; }

        /// <summary>
        ///     Samples the water at a world point. Returns false when no body contains the point's XZ.
        ///     <paramref name="sample"/> is <c>default</c> in that case.
        /// </summary>
        bool TrySample(Vector3 worldPosition, out WaterVolumeSample sample);

        /// <summary>True when <paramref name="worldPosition"/> lies at or below the water surface.</summary>
        bool IsUnderwater(Vector3 worldPosition);

        /// <summary>
        ///     Wave-displaced surface height at the point's XZ, or <paramref name="fallback"/> when no body covers
        ///     it. The fallback exists because "no water here" and "water at Y=0" are different answers and a
        ///     caller that conflates them will place objects at sea level on dry land.
        /// </summary>
        float SampleSurfaceHeight(Vector3 worldPosition, float fallback = 0f);

        /// <summary>Wave-displaced surface normal at the point's XZ, or <c>Vector3.up</c> when no body covers it.</summary>
        Vector3 SampleSurfaceNormal(Vector3 worldPosition);

        /// <summary>Water velocity at the point, or <c>Vector3.zero</c> when no body covers it.</summary>
        Vector3 SampleFlowVelocity(Vector3 worldPosition);
    }
}
