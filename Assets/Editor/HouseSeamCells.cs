using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Which world axis a wall piece runs along; a seam is perpendicular to it.</summary>
    internal enum HouseSeamAxis
    {
        /// <summary>The piece runs along X, so it stands on a Z seam (a row boundary).</summary>
        AlongX,

        /// <summary>The piece runs along Z, so it stands on an X seam (a column boundary).</summary>
        AlongZ,
    }

    /// <summary>
    ///     The single wall-seam to cell-pair derivation. Pure geometry: no editor state, no allocation.
    /// </summary>
    /// <remarks>
    ///     A piece on a seam names the cell on the seam's LOW side and the one on its high side. The seam
    ///     coordinate is half a cell above the low cell's centre, so it subtracts <c>cellSize*0.5</c>
    ///     before rounding; the centre coordinate is already a cell centre and must NOT get that term.
    ///     Applying it to both axes collapsed row pairs — z = 3 and z = 9 rounded to 0 and 2.
    /// </remarks>
    internal static class HouseSeamCells
    {
        /// <summary>
        ///     Returns the two cells a seam at <paramref name="seamCoord" /> separates, at the run position
        ///     <paramref name="centreCoord" />. <paramref name="axis" /> is the direction the wall RUNS.
        /// </summary>
        internal static void Pair(
            HouseSeamAxis axis, float seamCoord, float centreCoord, float cellSize,
            out (int x, int z) a, out (int x, int z) b)
        {
            var seam = Mathf.RoundToInt((seamCoord - cellSize * 0.5f) / cellSize);
            var centre = Mathf.RoundToInt(centreCoord / cellSize);

            // A row seam (AlongX) separates the row below from the row above; a column seam (AlongZ)
            // separates the column to its west from the one to its east.
            a = axis == HouseSeamAxis.AlongX ? (centre, seam) : (seam, centre);
            b = axis == HouseSeamAxis.AlongX ? (centre, seam + 1) : (seam + 1, centre);
        }
    }
}
