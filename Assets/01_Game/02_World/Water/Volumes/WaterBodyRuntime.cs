using System;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// One generated water body: its still-water surface, its containment geometry, and its depth and flow.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Deliberately holds NO Unity objects. Separation between the queryable body and the rendered
    ///     <see cref="Mesh"/> is what lets the volume registry be built and exercised without a graphics device, which
    ///     is what the query tests rely on. The mesh lives on the body's host GameObject and is referenced only by
    ///     <see cref="MeshHost"/>.
    ///     </para>
    ///     <para>
    ///     Bodies are reconciled by <see cref="StableId"/> plus <see cref="Fingerprint"/>: an unchanged pair means the
    ///     body is left alone. The id comes from hydrology (<c>LakeRecord.StableId</c>, <c>RiverPolyline.StableId</c>)
    ///     so it survives a rebuild; the fingerprint covers everything that would change the generated geometry, so a
    ///     profile edit that alters the water actually rebuilds while an unrelated edit does not.
    ///     </para>
    /// </remarks>
    public sealed class WaterBodyRuntime
    {
        /// <summary>
        ///     Stable hydrology id. Zero is reserved for the global ocean, which has no record of its own - so a body
        ///     with a zero id and a kind other than Ocean is a bug, and <see cref="IsValid"/> rejects it.
        /// </summary>
        public ulong StableId { get; }

        public WaterBodyKind Kind { get; }

        /// <summary>
        ///     Hash of every input that shaped this body's geometry. Compared across builds to decide whether the body
        ///     must be regenerated.
        /// </summary>
        public ulong Fingerprint { get; }

        /// <summary>
        ///     Still-water surface height. The wave displacement is applied on top of this at query time, so this is the
        ///     flat level a body was generated at and never the instantaneous rendered height.
        /// </summary>
        public float BaseSurfaceY { get; }

        public Rect BoundsXZ { get; }

        /// <summary>Present for river reaches; null for ocean and lakes.</summary>
        public WaterRibbonShape Ribbon { get; }

        /// <summary>Present for lakes; null otherwise. The shoreline ring in XZ, already de-degenerated.</summary>
        public Vector2[] OutlineXZ { get; }

        /// <summary>
        ///     Retained water depth raster and its grid, used by the OCEAN only. Null for lakes and rivers, which carry
        ///     their own depth on their geometry.
        /// </summary>
        public WaterDepthField DepthField { get; }

        /// <summary>
        ///     Highest depth at a river's centreline. A river's depth tapers to the banks, so the runtime needs the
        ///     centre value to scale that taper.
        /// </summary>
        public float MaxCenterDepth { get; }

        /// <summary>The generated mesh's host, or null for a body that produced no mesh.</summary>
        public GameObject MeshHost { get; internal set; }

        public WaterBodyRuntime(
            ulong stableId,
            WaterBodyKind kind,
            ulong fingerprint,
            float baseSurfaceY,
            Rect boundsXZ,
            WaterRibbonShape ribbon = null,
            Vector2[] outlineXZ = null,
            WaterDepthField depthField = null,
            float maxCenterDepth = 0f)
        {
            StableId = stableId;
            Kind = kind;
            Fingerprint = fingerprint;
            BaseSurfaceY = baseSurfaceY;
            BoundsXZ = boundsXZ;
            Ribbon = ribbon;
            OutlineXZ = outlineXZ;
            DepthField = depthField;
            MaxCenterDepth = maxCenterDepth;
        }

        /// <summary>
        ///     True when this body carries the geometry its kind requires. A river without a ribbon or a lake without an
        ///     outline cannot answer a containment test, so it is counted as an invalid skip rather than registered.
        /// </summary>
        public bool IsValid =>
            Kind switch
            {
                WaterBodyKind.Ocean => true,
                WaterBodyKind.Lake => OutlineXZ != null && OutlineXZ.Length >= 3,
                WaterBodyKind.River => Ribbon != null && Ribbon.SegmentCount > 0,
                _ => false
            };

        public bool Matches(ulong stableId, ulong fingerprint) =>
            StableId == stableId && Fingerprint == fingerprint;

        /// <summary>
        ///     Water depth at a world XZ, or 0 when this body does not cover it.
        /// </summary>
        /// <remarks>
        ///     Reads the body's own depth rather than re-deriving it from terrain: the carve already decided how deep the
        ///     bed is, and re-sampling the terrain would make the query disagree with the mesh at exactly the places
        ///     where the carve's cross-section differs from a naive terrain lookup.
        /// </remarks>
        public float DepthAt(Vector2 pointXZ)
        {
            switch (Kind)
            {
                case WaterBodyKind.Ocean:
                    return DepthField != null ? DepthField.Sample(pointXZ) : 0f;
                case WaterBodyKind.Lake:
                    return MaxCenterDepth;
                case WaterBodyKind.River:
                    return Ribbon != null && Ribbon.TryLocate(pointXZ, out _, out _, out var depth) ? depth : 0f;
                default:
                    return 0f;
            }
        }

        public override string ToString() =>
            $"{Kind}#{StableId} surfaceY={BaseSurfaceY:F2} bounds={BoundsXZ} fp={Fingerprint:x16}";
    }

    /// <summary>
    /// Read-only view over a hydrology depth raster, for ocean depth at a world XZ.
    /// </summary>
    /// <remarks>
    ///     A thin wrapper around the row-major arrays rather than a reference to <c>HydrologyPlan</c>, because the Water
    ///     assembly may not expose City internals and because the arrays are what a query actually needs. This is the
    ///     in-memory raster shared with the carve - it is not a texture and not a render target, so there is no
    ///     "depth cache" to refresh, which is one of the Crest concepts this system removes.
    /// </remarks>
    public sealed class WaterDepthField
    {
        private readonly float[] _depthMeters;
        private readonly int _width;
        private readonly int _height;
        private readonly float _cellSizeMeters;
        private readonly Vector2 _originXZ;

        public WaterDepthField(float[] depthMeters, int width, int height, float cellSizeMeters, Vector2 originXZ)
        {
            _depthMeters = depthMeters;
            _width = Mathf.Max(1, width);
            _height = Mathf.Max(1, height);
            _cellSizeMeters = Mathf.Max(0.01f, cellSizeMeters);
            _originXZ = originXZ;
        }

        public bool IsValid => _depthMeters != null && _depthMeters.Length >= _width * _height;

        /// <summary>Bilinearly sampled depth in metres, or 0 outside the raster.</summary>
        public float Sample(Vector2 pointXZ)
        {
            if (!IsValid)
                return 0f;

            var fx = (pointXZ.x - _originXZ.x) / _cellSizeMeters;
            var fz = (pointXZ.y - _originXZ.y) / _cellSizeMeters;
            var x0 = Mathf.FloorToInt(fx);
            var z0 = Mathf.FloorToInt(fz);
            if (x0 < 0 || z0 < 0 || x0 >= _width - 1 || z0 >= _height - 1)
                return SampleNearest(x0, z0);

            var tx = fx - x0;
            var tz = fz - z0;
            var d00 = At(x0, z0);
            var d10 = At(x0 + 1, z0);
            var d01 = At(x0, z0 + 1);
            var d11 = At(x0 + 1, z0 + 1);
            var top = Mathf.Lerp(d00, d10, tx);
            var bottom = Mathf.Lerp(d01, d11, tx);
            return Mathf.Max(0f, Mathf.Lerp(top, bottom, tz));
        }

        private float SampleNearest(int x, int z)
        {
            var cx = Mathf.Clamp(x, 0, _width - 1);
            var cz = Mathf.Clamp(z, 0, _height - 1);
            return Mathf.Max(0f, At(cx, cz));
        }

        private float At(int x, int z) => _depthMeters[z * _width + x];
    }
}
