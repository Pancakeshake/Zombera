using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// One water-surface query result: everything gameplay needs to know about the water at a world point.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     A readonly struct so a per-frame query allocates nothing. Every field is filled in by the query; a
    ///     caller that wants to know whether it hit water at all should read the <c>bool</c> return of
    ///     <see cref="IWorldWaterVolumeQuery.TrySample"/> rather than inspecting a field for a sentinel.
    ///     </para>
    ///     <para>
    ///     <see cref="SurfacePoint"/> carries the WAVE-DISPLACED height, not the flat plane. The displacement comes
    ///     from the same CPU Gerstner parameters the shader is fed, so a floating object sampled here rides exactly
    ///     the wave that is drawn under it. <see cref="SurfaceNormal"/> is likewise the displaced normal, which is
    ///     what a buoyancy or alignment system needs; it is NOT (0,1,0) even on a flat reach with waves enabled.
    ///     </para>
    /// </remarks>
    public readonly struct WaterVolumeSample
    {
        /// <summary>
        ///     Stable hydrology identity of the body that was hit: a <c>LakeRecord.StableId</c>, a
        ///     <c>RiverPolyline.StableId</c> (or its run id), or 0 for the global ocean, which has no record of its
        ///     own. Stable across rebuilds, so it is safe to key game state on.
        /// </summary>
        public readonly ulong BodyId;

        /// <summary>Which kind of body was hit. Also the overlap-priority order - see <see cref="WaterBodyKind"/>.</summary>
        public readonly WaterBodyKind Kind;

        /// <summary>Wave-displaced water surface at the query XZ, at this world Y.</summary>
        public readonly Vector3 SurfacePoint;

        /// <summary>Wave-displaced upward surface normal at the query point, normalized.</summary>
        public readonly Vector3 SurfaceNormal;

        /// <summary>
        ///     Water velocity in metres per second, in world space. Zero for still water (ocean and lakes apart
        ///     from their own wave motion); along the reach for a river, scaled by that control's flow speed.
        /// </summary>
        public readonly Vector3 FlowVelocity;

        /// <summary>
        ///     Distance from the surface down to the bed at the query XZ, in metres. Always positive when a body was
        ///     hit; a river shallows toward its banks, a lake deepens toward its centre, and the ocean reads its
        ///     bathymetry from the hydrology raster.
        /// </summary>
        public readonly float WaterDepth;

        /// <summary>
        ///     How far the query point lies BELOW the surface, in metres. Positive when submerged, negative when
        ///     above the water, zero exactly at the surface. This is the value a sensor compares against zero, and
        ///     it is signed rather than clamped so a caller can tell "just above" from "far above".
        /// </summary>
        public readonly float SubmersionDepth;

        public WaterVolumeSample(
            ulong bodyId,
            WaterBodyKind kind,
            Vector3 surfacePoint,
            Vector3 surfaceNormal,
            Vector3 flowVelocity,
            float waterDepth,
            float submersionDepth)
        {
            BodyId = bodyId;
            Kind = kind;
            SurfacePoint = surfacePoint;
            SurfaceNormal = surfaceNormal;
            FlowVelocity = flowVelocity;
            WaterDepth = waterDepth;
            SubmersionDepth = submersionDepth;
        }

        /// <summary>True when the query point lies at or below the surface.</summary>
        public bool IsSubmerged => SubmersionDepth >= 0f;

        /// <summary>True when this sample came from any body at all (as opposed to <c>default</c>).</summary>
        public bool HasBody => Kind == WaterBodyKind.Ocean || BodyId != 0UL;

        public override string ToString() =>
            $"{Kind}#{BodyId} surface({SurfacePoint.x:F1},{SurfacePoint.y:F2},{SurfacePoint.z:F1}) " +
            $"depth={WaterDepth:F2} submersion={SubmersionDepth:F2}";
    }
}
