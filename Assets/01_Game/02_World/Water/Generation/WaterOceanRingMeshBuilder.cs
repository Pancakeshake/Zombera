using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Ocean
{
    /// <summary>
    /// Builds the ocean surface as one flat, chunked sheet covering the whole terrain footprint.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE OCEAN IS A SHEET, NOT A RING. It is drawn at sea level across the full map, and every cell whose ground
    ///     is above that level occludes the water by ordinary depth testing - so the mesh never has to know where the
    ///     coast is. The ring this type used to emit had to agree with the carve on its own inner and outer edges, its
    ///     own chunking and its own shore-biased density, and every disagreement between that shape and the terrain
    ///     showed up as sea in the wrong place. A sheet the exact size of the terrain cannot disagree with it.
    ///     </para>
    ///     <para>
    ///     A level sheet is the intent, not an approximation. The ring also tucked its landward edge downward so the
    ///     water disappeared under the beach instead of ending on a hard line; that curve is deliberately gone along
    ///     with the ring, because it only had a meaning while the mesh had a landward edge to tuck.
    ///     </para>
    ///     <para>
    ///     The sheet is CHUNKED, because an unbroken multi-kilometre mesh is one object with one bounds and is
    ///     therefore never culled: a camera looking at one beach would still submit the entire ocean. Splitting it
    ///     into a grid gives each piece its own bounds so frustum culling can drop the ones behind the camera.
    ///     </para>
    /// </remarks>
    public static class WaterOceanRingMeshBuilder
    {
        /// <summary>Chunks the sheet is split into. Sixteen keeps each chunk under a few thousand vertices.</summary>
        public const int DefaultChunkCount = 16;

        /// <summary>
        ///     Version of the sheet's GEOMETRY, for the ocean build's rebuild fingerprint.
        /// </summary>
        /// <remarks>
        ///     BUMP THIS WHENEVER THIS BUILDER'S OUTPUT SHAPE CHANGES WITHOUT CHANGING ITS VERTEX OR TRIANGLE COUNT.
        ///     The ocean's rebuild gate keys on the request's inputs plus the resulting chunk count, so a change that
        ///     only MOVES vertices is invisible to it and the previously generated mesh is silently kept. That is not
        ///     hypothetical: an earlier revision padded the ring's inner rectangle the wrong way so the band came out
        ///     0.5 m wide instead of 1000 m, and correcting it altered neither the counts nor any input. Counts cannot
        ///     stand in for shape. Placement is a separate concern with its own revision - see
        ///     <c>WorldWaterSystem.BodyRenderRevision</c>.
        /// </remarks>
        public const int GeometryVersion = 4;

        /// <summary>Grid samples per chunk along each axis. The sheet is flat, so this only has to beat the depth buffer.</summary>
        public const int DefaultPerimeterSamplesPerChunk = 24;

        /// <summary>
        ///     Builds a flat ocean surface covering <paramref name="boundsXZ"/> entirely, split into chunks.
        /// </summary>
        /// <remarks>
        ///     This is the only ocean path the world build takes. Without it the all-ocean case fell through to a body
        ///     with no mesh at all, so the map rendered with no water in it and every query answered "dry".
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
    }
}
