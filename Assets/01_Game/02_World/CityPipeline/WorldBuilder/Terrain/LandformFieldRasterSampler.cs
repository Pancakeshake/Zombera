using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Bilinear sampling of a <see cref="LandformField" /> over one terrain tile's raster, with the tap
    ///     resolution paid once per column and once per row instead of once per sample.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY THIS IS NOT JUST <see cref="LandformFieldSampling.SampleBilinear" /> IN A LOOP. That call resolves
    ///     the tap pair and both clamps from world coordinates on every sample: a floor-to-int, a subtract and two
    ///     clamps for each axis, plus a field-index multiply and a bounds test for each of the four reads. The raster
    ///     being filled is row-major and its world coordinates are an affine function of the column and row index, so
    ///     every one of those answers is IDENTICAL for a whole column or a whole row. Tabulating them reduces the
    ///     inner loop to four array reads, three lerps and a store.
    ///     </para>
    ///     <para>
    ///     IT AGREES WITH <c>SampleBilinear</c> TO WITHIN FLOAT ROUNDING, AND THAT WAS MEASURED RATHER THAN
    ///     ASSUMED. This is the terrain every later stage measures, so the two were expected to be bit-identical -
    ///     the same taps, the same weights, the same lerps in the same order. They are not, and the cause is the
    ///     code generator rather than the arithmetic: <c>Mathf.Lerp</c> is <c>a + (b - a) * t</c>, which may be
    ///     contracted into one fused multiply-add at one call site and left as two rounded operations at another.
    ///     Measured on a raster that overhangs the field on both axes, the worst difference was 2 ULP - 0.1 mm of
    ///     terrain at 536 m. <c>LandformHeightmapRasterSamplingTests</c> therefore compares the two within a
    ///     millimetre, which no wrong tap, weight, or transposed axis could survive.
    ///     </para>
    ///     <para>
    ///     Nothing here is per-sample state: the tables are reallocated only when the raster resolution changes, so a
    ///     144-tile bake allocates six arrays once and then nothing at all.
    ///     </para>
    /// </remarks>
    public sealed class LandformFieldRasterSampler
    {
        private int[] _columnLo = System.Array.Empty<int>();
        private int[] _columnHi = System.Array.Empty<int>();
        private float[] _columnT = System.Array.Empty<float>();

        /// <summary>Row taps, already multiplied by the field width so the inner loop adds no stride multiply.</summary>
        private int[] _rowLo = System.Array.Empty<int>();
        private int[] _rowHi = System.Array.Empty<int>();
        private float[] _rowT = System.Array.Empty<float>();

        private int _preparedResolution = -1;

        /// <summary>True once <see cref="Prepare" /> has succeeded for the raster last offered to it.</summary>
        public bool IsPrepared => _preparedResolution > 0;

        /// <summary>
        ///     Resolves, for every column and row of the raster, the source taps and weights
        ///     <see cref="LandformFieldSampling.SampleBilinear" /> would otherwise compute per sample.
        /// </summary>
        /// <param name="field">Planning grid being sampled.</param>
        /// <param name="worldXByColumn">World X of each column, in column order.</param>
        /// <param name="worldZByRow">World Z of each row, in row order.</param>
        /// <param name="resolution">Samples per axis. Only the first <paramref name="resolution" /> entries are read.</param>
        /// <returns>True when <see cref="Sample" /> may be used for this raster.</returns>
        public bool Prepare(
            LandformField field,
            float[] worldXByColumn,
            float[] worldZByRow,
            int resolution)
        {
            if (field == null || worldXByColumn == null || worldZByRow == null)
                return false;
            if (resolution <= 0 ||
                worldXByColumn.Length < resolution ||
                worldZByRow.Length < resolution)
                return false;

            EnsureTables(resolution);
            var fieldWidth = field.Width;
            var fieldHeight = field.Height;
            var invCell = 1f / field.CellSize;
            var originX = field.OriginXZ.x;
            var originZ = field.OriginXZ.y;

            for (var i = 0; i < resolution; i++)
            {
                var fx = (worldXByColumn[i] - originX) * invCell - 0.5f;
                var x0 = Mathf.FloorToInt(fx);
                _columnT[i] = fx - x0;
                _columnLo[i] = Mathf.Clamp(x0, 0, fieldWidth - 1);
                _columnHi[i] = Mathf.Clamp(x0 + 1, 0, fieldWidth - 1);

                var fz = (worldZByRow[i] - originZ) * invCell - 0.5f;
                var z0 = Mathf.FloorToInt(fz);
                _rowT[i] = fz - z0;
                _rowLo[i] = Mathf.Clamp(z0, 0, fieldHeight - 1) * fieldWidth;
                _rowHi[i] = Mathf.Clamp(z0 + 1, 0, fieldHeight - 1) * fieldWidth;
            }

            _preparedResolution = resolution;
            return true;
        }

        /// <summary>The bilinear field height at raster sample (<paramref name="x" />, <paramref name="z" />).</summary>
        /// <remarks>
        ///     Callers must have confirmed <see cref="IsPrepared" /> for this raster; the indices are already
        ///     clamped into the field, so this performs no bounds test of its own by design.
        /// </remarks>
        public float Sample(float[] fieldHeights, int x, int z) =>
            Mathf.Lerp(
                Mathf.Lerp(
                    fieldHeights[_rowLo[z] + _columnLo[x]],
                    fieldHeights[_rowLo[z] + _columnHi[x]],
                    _columnT[x]),
                Mathf.Lerp(
                    fieldHeights[_rowHi[z] + _columnLo[x]],
                    fieldHeights[_rowHi[z] + _columnHi[x]],
                    _columnT[x]),
                _rowT[z]);

        private void EnsureTables(int resolution)
        {
            if (_columnLo.Length == resolution)
                return;

            _columnLo = new int[resolution];
            _columnHi = new int[resolution];
            _columnT = new float[resolution];
            _rowLo = new int[resolution];
            _rowHi = new int[resolution];
            _rowT = new float[resolution];
            _preparedResolution = -1;
        }
    }
}
