using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// The query surface, and the remaining ocean-renderer members the pipeline calls outside a build.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Query answers come from three layers in a fixed order: the volume registry says WHICH body contains the point,
    ///     the body says how deep and how fast the water is there, and the shared CPU wave sampler says where the surface
    ///     actually is this frame. Keeping the wave displacement out of the body is what lets the sea move every frame
    ///     without regenerating a single vertex.
    ///     </para>
    ///     <para>
    ///     The three convenience members - <c>RefreshOceanDepthCache</c>, <c>ResyncOceanToBounds</c> and
    ///     <c>RebindPrimaryLight</c> - exist because the pipeline calls them from stages that are not water stages. Two
    ///     of them are genuinely no-ops here and are documented as such rather than left to be rediscovered.
    ///     </para>
    /// </remarks>
    public sealed partial class WorldWaterSystem
    {
        // =====================================================================================================
        // IWorldWaterVolumeQuery
        // =====================================================================================================

        /// <summary>True once bodies have been generated and the registry is queryable.</summary>
        public bool IsReady => _registry.IsReady;

        /// <summary>
        ///     Samples the water at a world point, resolving overlapping bodies by <see cref="WaterBodyKind"/> priority.
        /// </summary>
        public bool TrySample(Vector3 worldPosition, out WaterVolumeSample sample)
        {
            sample = default;
            var body = _registry.FindBody(new Vector2(worldPosition.x, worldPosition.z));
            if (body == null)
                return false;

            var pointXZ = new Vector2(worldPosition.x, worldPosition.z);
            var depth = body.DepthAt(pointXZ);
            var parameters = ResolveWaveParameters(body.Kind);
            var displacement = WaterWaveSampler.Sample(
                parameters, pointXZ, out var displacedXZ, out var normal);
            var surfaceY = body.BaseSurfaceY + displacement;

            // The surface point is returned at the DISPLACED XZ, so a caller placing an object on the water puts it where
            // the surface actually is rather than where the still-water column was.
            var surfacePoint = new Vector3(displacedXZ.x, surfaceY, displacedXZ.y);
            var flow = ResolveFlow(body, pointXZ);
            var submersion = surfaceY - worldPosition.y;

            sample = new WaterVolumeSample(
                body.StableId,
                body.Kind,
                surfacePoint,
                normal,
                flow,
                depth,
                submersion);
            return true;
        }

        /// <summary>True when the point lies at or below the water surface.</summary>
        public bool IsUnderwater(Vector3 worldPosition) =>
            TrySample(worldPosition, out var sample) && sample.IsSubmerged;

        /// <summary>Wave-displaced surface height at the point's XZ, or the fallback when no body covers it.</summary>
        public float SampleSurfaceHeight(Vector3 worldPosition, float fallback = 0f) =>
            TrySample(worldPosition, out var sample) ? sample.SurfacePoint.y : fallback;

        /// <summary>Wave-displaced surface normal, or up when no body covers the point.</summary>
        public Vector3 SampleSurfaceNormal(Vector3 worldPosition) =>
            TrySample(worldPosition, out var sample) ? sample.SurfaceNormal : Vector3.up;

        /// <summary>Water velocity at the point, or zero when no body covers it.</summary>
        public Vector3 SampleFlowVelocity(Vector3 worldPosition) =>
            TrySample(worldPosition, out var sample) ? sample.FlowVelocity : Vector3.zero;

        /// <summary>
        ///     Wave parameters for a body kind. Ocean and lakes differ only by wind speed and weight, which is what keeps a
        ///     lake calm in the same weather that makes the sea rough.
        /// </summary>
        private WaterWaveParameters ResolveWaveParameters(WaterBodyKind kind)
        {
            var waves = kind == WaterBodyKind.Ocean ? _oceanWaves : _lakeWaves;
            var parameters = waves.Parameters;
            parameters.Time = Time.time;
            return parameters;
        }

        /// <summary>
        ///     Flow velocity at a point: the ribbon's own flow for a river, still water otherwise.
        /// </summary>
        /// <remarks>
        ///     A river's flow is TAPERED toward its banks along with its depth, because flow and depth come from the same
        ///     cross-section: the water is shallow and slow at the edge and deep and fast on the centreline. This is what a
        ///     swimming or wake system will read, so it has to match the channel rather than be a uniform push.
        /// </remarks>
        private static Vector3 ResolveFlow(WaterBodyRuntime body, Vector2 pointXZ)
        {
            if (body.Kind != WaterBodyKind.River || body.Ribbon == null)
                return Vector3.zero;

            return body.Ribbon.TryLocate(pointXZ, out _, out var flow, out _) ? flow : Vector3.zero;
        }

        // =====================================================================================================
        // Remaining IOceanWaterRenderer members
        // =====================================================================================================

        /// <summary>
        ///     No-op: the owned ocean reads its bathymetry from the hydrology raster directly.
        /// </summary>
        /// <remarks>
        ///     The previous backend needed a camera-rendered depth cache because its shader reconstructed depth on the GPU.
        ///     Here the depths are already known on the CPU from the carve and are carried on the body, so there is nothing
        ///     to render, refresh or invalidate. Retained because four pipeline stages call it, and documented as a no-op
        ///     so the next reader does not go looking for the missing implementation.
        /// </remarks>
        public void RefreshOceanDepthCache(Rect boundsXZ, float seaLevelWorldY)
        {
        }

        /// <summary>
        ///     Resizes the ocean to the terrain footprint.
        /// </summary>
        /// <remarks>
        ///     Only the SEA LEVEL is honoured, and only when it differs from what the current bodies were built at. The
        ///     BOUNDS are deliberately not resized: water generation is full-map-only by design, and a caller passing a
        ///     narrower rectangle here is describing a terrain footprint that has changed mid-build rather than asking for
        ///     the ocean to be shrunk - which would clip water off the map edge where a swimmer can still be.
        /// </remarks>
        public void ResyncOceanToBounds(Rect boundsXZ, float seaLevelWorldY)
        {
            if (float.IsNaN(_builtSeaLevelWorldY) || Mathf.Approximately(_builtSeaLevelWorldY, seaLevelWorldY))
                return;

            // A moved sea level invalidates every body's surface height, so the next build must regenerate from scratch.
            _oceanBuildFingerprint = 0UL;
            _inlandBuildFingerprint = 0UL;
        }

        /// <summary>
        ///     Rebinds the ocean's primary light from the scene's sun.
        /// </summary>
        /// <remarks>
        ///     A no-op on purpose. The previous backend had to push the directional light into its renderer because that
        ///     renderer was configured before the hub created the light. This system's shader takes the light from URP's
        ///     own per-camera light data, so there is nothing to rebind and nothing that can go stale when the light is
        ///     recreated. Kept because two stages call it.
        /// </remarks>
        public void RebindPrimaryLight()
        {
        }
    }
}
