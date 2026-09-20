using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Builds the ocean surface as a chunked ring around the playable core, with shore-biased density.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     The ocean is a RING, not a full square. The playable core is covered by terrain and by the inland bodies, so
    ///     emitting ocean triangles underneath it would be invisible geometry that still pays for vertices, index
    ///     buffer and draw submission. The ring is the region between the core rectangle and the session's full ocean
    ///     bounds, which is where open water actually is.
    ///     </para>
    ///     <para>
    ///     DENSITY IS BIASED TOWARD THE SHORE. Everything visually interesting about an ocean - the breakers, the
    ///     shoreline foam, the shallow bathymetry shading, the refraction into the beach - happens within a few hundred
    ///     metres of the coast, while the open sea is visually flat. A uniform grid over a multi-kilometre ring would
    ///     spend almost all of its vertices on the part nobody can tell apart. The ring is therefore parameterised
    ///     radially with a power curve that starts fine at the core boundary and coarsens with distance, so the vertex
    ///     budget follows the detail.
    ///     </para>
    ///     <para>
    ///     The ring is also CHUNKED angularly, because an unbroken 360-degree mesh is one object with one bounds and is
    ///     therefore never culled: a camera looking at one beach would still submit the whole ocean. Splitting it into
    ///     sectors gives each piece its own bounds so frustum culling can drop the ones behind the camera.
    ///     </para>
    /// </remarks>
    public static class WaterOceanRingMeshBuilder
    {
        /// <summary>Sectors the ring is split into. Sixteen keeps each chunk under a few thousand vertices.</summary>
        public const int DefaultChunkCount = 16;

        /// <summary>
        ///     Radial samples between the core boundary and the outer edge. Enough to resolve the shore band, and the
        ///     power curve means the extra samples all land near it.
        /// </summary>
        public const int DefaultRadialSamples = 12;

        /// <summary>Points per chunk along the perimeter. The perimeter is only ever four straight edges, so this is generous.</summary>
        public const int DefaultPerimeterSamplesPerChunk = 24;

        /// <summary>
        ///     Exponent of the radial density curve. <c>t^ShoreBiasPower</c> with a value above 1 packs samples toward
        ///     <c>t = 0</c>, i.e. toward the shore. 2.5 puts roughly half the rings inside the first fifth of the span.
        /// </summary>
        public const float ShoreBiasPower = 2.5f;

        /// <summary>
        ///     Builds the whole ring, one <see cref="WaterMeshData"/> per angular chunk.
        /// </summary>
        /// <param name="coreBoundsXZ">Playable core; the ring's inner edge. Should already be padded outward.</param>
        /// <param name="surfaceBoundsXZ">Full ocean bounds; the ring's outer edge.</param>
        /// <param name="seaLevelWorldY">Flat sea surface height.</param>
        /// <param name="depthField">Sea-floor depth source, or null for a uniform shallow depth.</param>
        /// <param name="chunks">Receives one entry per emitted chunk. Cleared first.</param>
        /// <returns>Number of chunks emitted, or 0 when the inputs describe no ring.</returns>
        public static int Build(
            Rect coreBoundsXZ,
            Rect surfaceBoundsXZ,
            float seaLevelWorldY,
            WaterDepthField depthField,
            List<WaterMeshData> chunks,
            int chunkCount = DefaultChunkCount,
            int radialSamples = DefaultRadialSamples)
        {
            chunks?.Clear();
            if (chunks == null)
                return 0;

            if (!TryResolveRing(coreBoundsXZ, surfaceBoundsXZ, out var inner, out var outer))
                return 0;

            chunkCount = Mathf.Clamp(chunkCount, 1, 128);
            radialSamples = Mathf.Clamp(radialSamples, 2, 128);
            var perimeterSamples = Mathf.Max(DefaultPerimeterSamplesPerChunk, chunkCount * 2);

            // One shared ring of perimeter directions, so adjacent chunks meet exactly instead of leaving a
            // hairline seam where two independently computed edges disagree in the last float bit.
            var ring = BuildPerimeterRing(perimeterSamples);
            for (var chunk = 0; chunk < chunkCount; chunk++)
            {
                var mesh = new WaterMeshData();
                var start = Mathf.RoundToInt(chunk * perimeterSamples / (float)chunkCount);
                var end = Mathf.RoundToInt((chunk + 1) * perimeterSamples / (float)chunkCount);
                if (!AppendChunk(mesh, ring, start, end, inner, outer, seaLevelWorldY, depthField, radialSamples))
                    continue;
                chunks.Add(mesh);
            }

            return chunks.Count;
        }

        /// <summary>
        ///     Builds a flat ocean surface covering <paramref name="boundsXZ"/> entirely, split into chunks.
        /// </summary>
        /// <remarks>
        ///     Used when the playable core already covers the whole map, so there is no ring to generate and the sea has to
        ///     cover the interior too. Without this the all-ocean case - which is what a map with no ocean ring and an
        ///     all-ocean boundary layout produces - fell through to a body with no mesh at all, so the map rendered with no
        ///     water in it and every query answered "dry".
        /// </remarks>
        /// <returns>Number of chunks emitted, or 0 when the bounds are empty.</returns>
        public static int BuildFlat(
            Rect boundsXZ,
            float seaLevelWorldY,
            WaterDepthField depthField,
            List<WaterMeshData> chunks,
            int chunkCount = DefaultChunkCount)
        {
            chunks?.Clear();
            if (chunks == null || boundsXZ.width <= 0f || boundsXZ.height <= 0f)
                return 0;

            chunkCount = Mathf.Clamp(chunkCount, 1, 128);
            // One shared grid resolution, so adjacent chunks meet on exact coordinates rather than disagreeing in the last
            // float bit and leaving a hairline seam.
            var samplesPerChunk = Mathf.Max(4, DefaultPerimeterSamplesPerChunk);
            var grid = samplesPerChunk * chunkCount;
            var columns = Mathf.CeilToInt(Mathf.Sqrt(chunkCount));
            var rows = Mathf.CeilToInt(chunkCount / (float)columns);

            for (var row = 0; row < rows; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    if (chunks.Count >= chunkCount)
                        break;

                    var mesh = new WaterMeshData();
                    if (AppendFlatChunk(mesh, boundsXZ, seaLevelWorldY, depthField, grid, columns, rows, column, row))
                        chunks.Add(mesh);
                }
            }

            return chunks.Count;
        }

        /// <summary>
        ///     Appends one cell of the flat ocean grid, sampling on the shared grid so cells share edge coordinates exactly.
        /// </summary>
        private static bool AppendFlatChunk(
            WaterMeshData mesh,
            Rect bounds,
            float seaLevelWorldY,
            WaterDepthField depthField,
            int grid,
            int columns,
            int rows,
            int column,
            int row)
        {
            var startX = Mathf.RoundToInt(column * grid / (float)columns);
            var endX = Mathf.RoundToInt((column + 1) * grid / (float)columns);
            var startZ = Mathf.RoundToInt(row * grid / (float)rows);
            var endZ = Mathf.RoundToInt((row + 1) * grid / (float)rows);
            if (endX <= startX || endZ <= startZ)
                return false;

            var previousRow = new int[(endX - startX) + 1];
            var currentRow = new int[(endX - startX) + 1];
            for (var z = startZ; z <= endZ; z++)
            {
                var tz = grid > 0 ? z / (float)grid : 0f;
                for (var x = startX; x <= endX; x++)
                {
                    var tx = grid > 0 ? x / (float)grid : 0f;
                    var point = new Vector2(
                        Mathf.Lerp(bounds.xMin, bounds.xMax, tx),
                        Mathf.Lerp(bounds.yMin, bounds.yMax, tz));
                    var depth = depthField != null ? depthField.Sample(point) : 4f;
                    currentRow[x - startX] = mesh.AddVertex(
                        new Vector3(point.x, seaLevelWorldY, point.y),
                        Vector3.up,
                        // UVs in metres so the shader's detail normals and foam never stretch across the map.
                        point / 64f,
                        seaLevelWorldY,
                        Vector3.zero,
                        depth);
                }

                if (z > startZ)
                {
                    for (var x = startX; x < endX; x++)
                    {
                        var c = x - startX;
                        // Wound so the surface normal faces up.
                        mesh.AddQuad(previousRow[c], currentRow[c], currentRow[c + 1], previousRow[c + 1]);
                    }
                }

                (previousRow, currentRow) = (currentRow, previousRow);
            }

            return !mesh.IsEmpty;
        }

        /// <summary>
        ///     Resolves the inner and outer rectangles, padding the core if it does not strictly contain the outer
        ///     bounds' interior.
        /// </summary>
        /// <remarks>
        ///     A core that is not strictly inside the surface bounds would produce a ring with zero or negative width on
        ///     some side, which naively generates inverted triangles. Growing the OUTER bounds instead of shrinking the
        ///     core keeps the playable area untouched - the core is gameplay's ground truth - and only ever adds water.
        /// </remarks>
        private static bool TryResolveRing(Rect coreBoundsXZ, Rect surfaceBoundsXZ, out Rect inner, out Rect outer)
        {
            inner = coreBoundsXZ;
            outer = surfaceBoundsXZ;
            if (outer.width <= 0f || outer.height <= 0f)
                return false;

            // A tiny gap keeps the ring from z-fighting the terrain edge at the core boundary.
            const float minGap = 0.5f;
            var xMin = Mathf.Min(inner.xMin, outer.xMin + minGap);
            var xMax = Mathf.Max(inner.xMax, outer.xMax - minGap);
            var zMin = Mathf.Min(inner.yMin, outer.yMin + minGap);
            var zMax = Mathf.Max(inner.yMax, outer.yMax - minGap);
            inner = Rect.MinMaxRect(xMin, zMin, xMax, zMax);

            // No ring at all when the core already covers the ocean bounds.
            if (inner.xMin <= outer.xMin && inner.xMax >= outer.xMax &&
                inner.yMin <= outer.yMin && inner.yMax >= outer.yMax)
                return false;

            return true;
        }

        /// <summary>
        ///     Perimeter positions of the OUTER rectangle, one per sample, in order around the ring.
        /// </summary>
        private static Vector2[] BuildPerimeterRing(int perimeterSamples)
        {
            var ring = new Vector2[perimeterSamples];
            var last = perimeterSamples - 1;
            for (var i = 0; i < perimeterSamples; i++)
            {
                var t = i / (float)last;
                // Walks the unit square's perimeter so a chunk boundary lands on a corner when the counts divide.
                var scaled = t * 4f;
                var side = Mathf.Min(3, Mathf.FloorToInt(scaled));
                var local = scaled - side;
                ring[i] = side switch
                {
                    0 => new Vector2(local, 0f),
                    1 => new Vector2(1f, local),
                    2 => new Vector2(1f - local, 1f),
                    _ => new Vector2(0f, 1f - local)
                };
            }

            return ring;
        }

        /// <summary>
        ///     Appends one angular sector: a radial grid between the inner and outer edges, with the radial samples
        ///     distributed by the shore-bias curve.
        /// </summary>
        private static bool AppendChunk(
            WaterMeshData mesh,
            Vector2[] ring,
            int start,
            int end,
            Rect inner,
            Rect outer,
            float seaLevelWorldY,
            WaterDepthField depthField,
            int radialSamples)
        {
            if (end <= start)
                return false;

            var columns = end - start + 1;
            var previousRow = new int[columns];
            var currentRow = new int[columns];

            for (var r = 0; r < radialSamples; r++)
            {
                var t = RadialParameter(r, radialSamples);
                for (var c = 0; c < columns; c++)
                {
                    var direction = ring[(start + c) % ring.Length];
                    var xz = RadialPoint(inner, outer, direction, t);
                    var depth = depthField != null ? depthField.Sample(xz) : 4f;
                    currentRow[c] = mesh.AddVertex(
                        new Vector3(xz.x, seaLevelWorldY, xz.y),
                        Vector3.up,
                        // UVs in metres rather than 0..1, so the shader's detail normals and foam never stretch on a
                        // ring whose inner and outer edges differ in scale by an order of magnitude.
                        new Vector2(xz.x, xz.y) / 64f,
                        seaLevelWorldY,
                        Vector3.zero,
                        depth);
                }

                if (r > 0)
                {
                    for (var c = 0; c < columns - 1; c++)
                    {
                        mesh.AddQuad(previousRow[c], currentRow[c], currentRow[c + 1], previousRow[c + 1]);
                    }
                }

                (previousRow, currentRow) = (currentRow, previousRow);
            }

            return !mesh.IsEmpty;
        }

        /// <summary>
        ///     Radial parameter for sample <paramref name="index"/>, biased toward the shore.
        /// </summary>
        /// <remarks>
        ///     <c>t^ShoreBiasPower</c> with the power above 1 packs samples toward <c>t = 0</c>. The first and last
        ///     samples are exact so the ring always meets the core boundary and the outer edge precisely - a curve that
        ///     only approached them would leave a gap at the coastline.
        /// </remarks>
        public static float RadialParameter(int index, int radialSamples)
        {
            if (radialSamples <= 1)
                return 0f;
            var t = index / (float)(radialSamples - 1);
            return Mathf.Pow(t, ShoreBiasPower);
        }

        /// <summary>
        ///     World XZ for a radial parameter along a direction on the unit square.
        /// </summary>
        /// <remarks>
        ///     The same <paramref name="direction"/> is mapped onto the inner rectangle at <c>t = 0</c> and the outer one
        ///     at <c>t = 1</c>, so a ray from the core boundary always reaches the corresponding point on the outer edge
        ///     and the ring is a clean filled band with no self-overlap.
        /// </remarks>
        private static Vector2 RadialPoint(Rect inner, Rect outer, Vector2 direction, float t)
        {
            var innerPoint = new Vector2(
                Mathf.Lerp(inner.xMin, inner.xMax, direction.x),
                Mathf.Lerp(inner.yMin, inner.yMax, direction.y));
            var outerPoint = new Vector2(
                Mathf.Lerp(outer.xMin, outer.xMax, direction.x),
                Mathf.Lerp(outer.yMin, outer.yMax, direction.y));
            return Vector2.Lerp(innerPoint, outerPoint, t);
        }
    }
}
