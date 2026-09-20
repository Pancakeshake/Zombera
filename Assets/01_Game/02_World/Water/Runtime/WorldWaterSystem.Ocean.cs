using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Mesh and body generation for the ocean ring, and the fingerprint that decides whether it must be regenerated.
    /// </summary>
    public sealed partial class WorldWaterSystem
    {
        /// <summary>Stable id for every ocean body. Zero because the ocean has no hydrology record of its own.</summary>
        public const ulong OceanBodyId = 0UL;

        /// <summary>
        ///     Fingerprint of an ocean build request.
        /// </summary>
        /// <remarks>
        ///     Covers the four bounds, the sea level, the ring and density settings, and the wave parameters that displace
        ///     the surface. The bounds are in because the ring is generated from them; the sea level is in because every
        ///     vertex's height derives from it; the wave parameters are in because the query answers depend on them even
        ///     when the mesh does not change, so a weather-driven rebuild must not reuse a stale body.
        /// </remarks>
        private static ulong FingerprintOceanRequest(OceanSurfaceBuildRequest request, in WaterSettings settings)
        {
            var hash = new WaterStableHash(0x4F4345414E000001UL);
            hash.Append(WaterOceanRingMeshBuilder.GeometryVersion);
            hash.Append(BodyRenderRevision);
            hash.Append(request.SurfaceBoundsXZ);
            hash.Append(request.CoreWorldBoundsXZ);
            hash.Append(request.StripDepthMeters);
            hash.Append(request.OceanRingTiles);
            hash.Append(request.BoundaryLayout.West == WorldMapBoundaryKind.Ocean);
            hash.Append(request.BoundaryLayout.East == WorldMapBoundaryKind.Ocean);
            hash.Append(request.BoundaryLayout.South == WorldMapBoundaryKind.Ocean);
            hash.Append(request.BoundaryLayout.North == WorldMapBoundaryKind.Ocean);
            hash.Append(settings.SeaLevelWorldY);
            hash.Append(settings.OceanChunkCount);
            hash.Append(settings.OceanRadialSamples);
            hash.Append(settings.OceanWindSpeedKph);
            hash.Append(settings.OceanWaveWeight);
            hash.Append(settings.WindDirectionDegrees);
            return hash.Finalize();
        }

        /// <summary>
        ///     Generates the ocean ring: one chunked mesh per requested density, plus the body records that answer queries
        ///     over the whole sea.
        /// </summary>
        /// <remarks>
        ///     The ring is generated in TWO parts with different jobs. The MESH is the visible band between the playable
        ///     core and the outer ocean bounds, chunked for culling. The BODY is a single record covering the whole
        ///     session bounds, because containment on the ocean is a bounds test and splitting it into chunks would make
        ///     a query near a chunk seam ambiguous for no benefit.
        /// </remarks>
        private void BuildOceanBodies(
            OceanSurfaceBuildRequest request,
            in WaterSettings settings,
            List<WaterBodyRuntime> bodies,
            List<GeneratedBody> generated)
        {
            var depthField = ResolveDepthField(request.Hydrology);
            var folder = EnsureGeneratedFolder(_oceanFolderName);

            var chunks = new List<WaterMeshData>(settings.OceanChunkCount);
            var chunkCount = WaterOceanRingMeshBuilder.Build(
                request.CoreWorldBoundsXZ,
                request.SurfaceBoundsXZ,
                settings.SeaLevelWorldY,
                depthField,
                chunks,
                settings.OceanChunkCount,
                settings.OceanRadialSamples);

            if (chunkCount == 0)
            {
                // No ring means the playable core already covers the whole surface, so the sea has to cover the interior
                // too. This is a real case, not a failure: a map with no ocean ring and an all-ocean boundary layout
                // produces exactly it. It used to fall through to a body with NO MESH, which rendered a map with no water
                // in it while reporting a successful build.
                chunks.Clear();
                chunkCount = WaterOceanRingMeshBuilder.BuildFlat(
                    request.SurfaceBoundsXZ,
                    settings.SeaLevelWorldY,
                    depthField,
                    chunks,
                    settings.OceanChunkCount);
            }

            if (chunkCount <= 0)
            {
                // Genuinely nothing to draw: empty bounds. Counted rather than silently producing no body, so a map with
                // no water at all is visible in the metrics.
                _lastMetrics.invalidBodySkips++;
                return;
            }

            var meshFingerprint = FingerprintOceanMesh(request, settings, chunkCount, chunks);
            // The BODY is one record covering the whole session bounds, because containment on the ocean is a bounds test
            // and splitting it per chunk would make a query near a chunk seam ambiguous for no benefit. The MESH is many
            // chunks, so frustum culling can drop the ocean behind the camera.
            var body = new WaterBodyRuntime(
                OceanBodyId,
                WaterBodyKind.Ocean,
                meshFingerprint,
                settings.SeaLevelWorldY,
                request.SurfaceBoundsXZ,
                depthField: depthField);

            var hosts = new List<GameObject>(chunkCount);
            for (var i = 0; i < chunks.Count; i++)
            {
                var host = MaterializeMesh(folder, $"OceanRing_{i:00}", chunks[i], _materials?.OceanMaterial, body);
                if (host != null)
                    hosts.Add(host);
            }

            bodies.Add(body);
            generated.Add(new GeneratedBody(body, hosts.Count > 0 ? hosts[0] : null, chunks.Count > 0 ? chunks[0] : null));
            _oceanChunks.Clear();
            _oceanChunks.AddRange(chunks);
            _lastMetrics.vertexCount += CountVertices(chunks);
            _lastMetrics.triangleCount += CountTriangles(chunks);
            _generatedRoots.AddRange(hosts);
        }

        /// <summary>
        ///     Fingerprint of the generated ocean geometry: the inputs plus the resulting chunk size, so a change in
        ///     builder behaviour that alters topology is detected even when the settings did not move.
        /// </summary>
        private static ulong FingerprintOceanMesh(
            OceanSurfaceBuildRequest request,
            in WaterSettings settings,
            int chunkCount,
            IReadOnlyList<WaterMeshData> chunks)
        {
            var hash = new WaterStableHash(0x4F4345414E000002UL);
            hash.Append(WaterOceanRingMeshBuilder.GeometryVersion);
            hash.Append(BodyRenderRevision);
            hash.Append(request.SurfaceBoundsXZ);
            hash.Append(request.CoreWorldBoundsXZ);
            hash.Append(settings.SeaLevelWorldY);
            hash.Append(chunkCount);
            hash.Append(settings.OceanRadialSamples);
            hash.Append(settings.OceanChunkCount);
            return hash.Finalize();
        }

        private static int CountVertices(IReadOnlyList<WaterMeshData> meshes)
        {
            var total = 0;
            for (var i = 0; i < meshes.Count; i++)
                total += meshes[i]?.VertexCount ?? 0;
            return total;
        }

        private static int CountTriangles(IReadOnlyList<WaterMeshData> meshes)
        {
            var total = 0;
            for (var i = 0; i < meshes.Count; i++)
                total += meshes[i]?.TriangleCount ?? 0;
            return total;
        }

        /// <summary>
        ///     Builds the depth raster the ocean reads its bathymetry from.
        /// </summary>
        /// <remarks>
        ///     This is the hydrology plan's own depth array, not a rendered depth texture. The previous backend needed a
        ///     camera-rendered depth cache because its shader had to reconstruct depth on the GPU; here the depths are
        ///     already known on the CPU from the carve, so the query reads them directly and there is no cache to
        ///     refresh, invalidate or resynchronise.
        /// </remarks>
        private static WaterDepthField ResolveDepthField(HydrologyPlan hydrology)
        {
            if (hydrology?.DepthMeters == null)
                return null;
            return new WaterDepthField(
                hydrology.DepthMeters,
                hydrology.Width,
                hydrology.Height,
                hydrology.CellSizeMeters,
                hydrology.OriginXZ);
        }

        /// <summary>
        ///     Rebuilds an <see cref="OceanSurfaceBuildRequest"/> from a hydrology plan for the case where the inland
        ///     stage runs before the ocean stage, so the ocean still exists before rivers are laid over it.
        /// </summary>
        private static OceanSurfaceBuildRequest BuildOceanRequestFrom(HydrologyPlan hydrology, WorldBuildScope scope)
        {
            var bounds = scope.BoundsXZ.width > 0f && scope.BoundsXZ.height > 0f
                ? scope.BoundsXZ
                : ResolvePlanBounds(hydrology);
            var layout = ResolveBoundaryLayout(hydrology);
            return new OceanSurfaceBuildRequest(
                hydrology,
                scope,
                layout,
                ResolveStripDepth(bounds),
                bounds,
                0,
                bounds);
        }

        private static Rect ResolvePlanBounds(HydrologyPlan hydrology)
        {
            if (hydrology == null)
                return new Rect(0f, 0f, 0f, 0f);
            var width = hydrology.Width * hydrology.CellSizeMeters;
            var height = hydrology.Height * hydrology.CellSizeMeters;
            return new Rect(hydrology.OriginXZ.x, hydrology.OriginXZ.y, width, height);
        }

        /// <summary>
        ///     Strip depth for the ocean band, in metres. Derived from the bounds rather than read from a profile,
        ///     because the owned ocean's inner edge is the playable core and the ring only has to be deep enough to
        ///     reach past the shoreline.
        /// </summary>
        private static float ResolveStripDepth(Rect bounds) =>
            Mathf.Max(48f, Mathf.Max(bounds.width, bounds.height) * 0.05f);

        /// <summary>
        ///     Derives which map edges are ocean from the plan's own water classification.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     Read off the water raster rather than by re-rolling the boundary seed. Re-rolling would duplicate the
        ///     boundary decision and could disagree with the hydrology that actually carved the coast, and a band of sea
        ///     along a mountain edge is both visible and obviously wrong.
        ///     </para>
        ///     <para>
        ///     An edge counts as ocean only when a CLEAR MAJORITY of its boundary cells are ocean. A simple
        ///     any-ocean test would turn a mountainous edge into open sea because one river mouth reached it, and a
        ///     simple all-ocean test would fail on the single beach cell a carve re-asserted.
        ///     </para>
        /// </remarks>
        internal static WorldMapBoundaryLayout ResolveBoundaryLayout(HydrologyPlan hydrology)
        {
            if (hydrology?.WaterClass == null || hydrology.WaterClass.Length == 0)
                return WorldMapBoundaryLayout.AllOcean;

            // Only the west (x=0) and east (x=width-1) columns and the south (z=0) / north (z=height-1) rows are sampled.
            // The interior is irrelevant: an edge is a coastline or it is not.
            var south = EdgeIsOcean(hydrology, horizontal: true, fixedIndex: 0);
            var north = EdgeIsOcean(hydrology, horizontal: true, fixedIndex: hydrology.Height - 1);
            var west = EdgeIsOcean(hydrology, horizontal: false, fixedIndex: 0);
            var east = EdgeIsOcean(hydrology, horizontal: false, fixedIndex: hydrology.Width - 1);

            return new WorldMapBoundaryLayout(
                west ? WorldMapBoundaryKind.Ocean : WorldMapBoundaryKind.Mountains,
                east ? WorldMapBoundaryKind.Ocean : WorldMapBoundaryKind.Mountains,
                south ? WorldMapBoundaryKind.Ocean : WorldMapBoundaryKind.Mountains,
                north ? WorldMapBoundaryKind.Ocean : WorldMapBoundaryKind.Mountains);
        }

        private static bool EdgeIsOcean(HydrologyPlan hydrology, bool horizontal, int fixedIndex)
        {
            var length = horizontal ? hydrology.Width : hydrology.Height;
            if (length <= 0)
                return false;

            var oceanCells = 0;
            if (horizontal)
            {
                if (fixedIndex < 0 || fixedIndex >= hydrology.Height)
                    return false;
                for (var x = 0; x < hydrology.Width; x++)
                {
                    if (hydrology.WaterClass[hydrology.Index(x, fixedIndex)] == WorldWaterClass.Ocean)
                        oceanCells++;
                }
            }
            else
            {
                if (fixedIndex < 0 || fixedIndex >= hydrology.Width)
                    return false;
                for (var z = 0; z < hydrology.Height; z++)
                {
                    if (hydrology.WaterClass[hydrology.Index(fixedIndex, z)] == WorldWaterClass.Ocean)
                        oceanCells++;
                }
            }

            return oceanCells * 2 >= length;
        }
    }
}
