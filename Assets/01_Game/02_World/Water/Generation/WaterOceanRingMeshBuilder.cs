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
        ///     Version of the ring's GEOMETRY, for the ocean build's rebuild fingerprint.
        /// </summary>
        /// <remarks>
        ///     BUMP THIS WHENEVER THIS BUILDER'S OUTPUT SHAPE CHANGES WITHOUT CHANGING ITS VERTEX OR TRIANGLE COUNT.
        ///     The ocean's rebuild gate keys on the request's inputs plus the resulting chunk count, so a change that
        ///     only MOVES vertices is invisible to it and the previously generated mesh is silently kept. That is not
        ///     hypothetical: this builder padded the ring's inner rectangle the wrong way so the band came out 0.5 m
        ///     wide instead of 1000 m, and correcting it altered neither the counts nor any input. Counts cannot stand
        ///     in for shape. Placement is a separate concern with its own revision - see
        ///     <c>WorldWaterSystem.BodyRenderRevision</c>.
        /// </remarks>
        public const int GeometryVersion = 4;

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
        ///     Resolves the inner and outer rectangles, growing the OUTER when the core would otherwise leave no
        ///     band between them.
        /// </summary>
        /// <remarks>
        ///     A core that is not strictly inside the surface bounds would produce a ring with zero or negative width on
        ///     some side, which naively generates inverted triangles. Growing the OUTER bounds instead of shrinking the
        ///     core keeps the playable area untouched - the core is gameplay's ground truth - and only ever adds water.
        ///     <para>
        ///     THE PADDING ONCE RAN THE WRONG WAY, AND THE RING VANISHED FOR IT. The low sides read
        ///     <c>Mathf.Min(inner.xMin, outer.xMin + minGap)</c>, which takes the SMALLER coordinate and so inflated the
        ///     INNER rectangle out to within <c>minGap</c> of the map edge instead of growing the outer one. The band
        ///     between them collapsed to that gap: the built Large-tier world emitted sixteen <c>OceanRing_*</c> meshes
        ///     measuring 3097 m by 0.50 m, so the map had a hairline of water around its border and no visible sea. It
        ///     also survived every existing assertion, because a sliver still lies inside the outer bounds and still
        ///     reaches the outer edge - only the band's DEPTH separates the two, which is what
        ///     <c>OceanRing_FillsTheBandFromTheCoreOutToTheMapEdge</c> now measures.
        ///     </para>
        /// </remarks>
        private static bool TryResolveRing(Rect coreBoundsXZ, Rect surfaceBoundsXZ, out Rect inner, out Rect outer)
        {
            inner = coreBoundsXZ;
            outer = surfaceBoundsXZ;
            if (outer.width <= 0f || outer.height <= 0f)
                return false;

            // No ring at all when the core already covers the ocean bounds. Tested on the ORIGINAL rectangles: the
            // growth below deliberately moves `outer`, so asking afterwards would answer a different question.
            if (inner.xMin <= outer.xMin && inner.xMax >= outer.xMax &&
                inner.yMin <= outer.yMin && inner.yMax >= outer.yMax)
                return false;

            // The band between the core and the map edge is the whole point of this type, so only the OUTER may move.
            // The margin guarantees it strictly contains the core, which is what keeps the ring's width positive.
            const float minGap = 0.5f;
            outer = Rect.MinMaxRect(
                Mathf.Min(outer.xMin, inner.xMin - minGap),
                Mathf.Min(outer.yMin, inner.yMin - minGap),
                Mathf.Max(outer.xMax, inner.xMax + minGap),
                Mathf.Max(outer.yMax, inner.yMax + minGap));
            return true;
        }

        /// <summary>
        ///     Perimeter positions of the OUTER rectangle, one per sample, in order around the ring.
        /// </summary>
        /// <remarks>
        ///     DIVIDED BY THE SAMPLE COUNT, NOT BY COUNT MINUS ONE. The perimeter is a CLOSED loop: the last
        ///     sample's neighbour is the first, which is exactly how <see cref="AppendChunk" />'s
        ///     <c>% ring.Length</c> reaches back to it. Dividing by <c>count - 1</c> put the final sample on the first
        ///     one, so the quad that closes the loop had two identical corners - zero area, a face normal of zero, and
        ///     therefore no definition of which way it faced.
        /// </remarks>
        private static Vector2[] BuildPerimeterRing(int perimeterSamples)
        {
            var ring = new Vector2[perimeterSamples];
            for (var i = 0; i < perimeterSamples; i++)
            {
                var t = i / (float)perimeterSamples;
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
                        // WOUND SO THE FRONT FACE IS UP, AND THAT ORDER IS NOT COSMETIC. The water shader culls back
                        // faces, so a quad wound the other way is invisible from above no matter what its vertices say.
                        // Taking the rows inner-then-outer and the columns in perimeter order - which is what the
                        // flat path above does with its grid rows, but means the opposite here because its second
                        // axis runs along the perimeter instead of out from it - put every ring triangle's face
                        // normal at -Y on all four sides. The whole ocean was culled away from above while the
                        // per-vertex normals still read "up", so nothing about the mesh looked wrong.
                        mesh.AddQuad(previousRow[c], previousRow[c + 1], currentRow[c + 1], currentRow[c]);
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
