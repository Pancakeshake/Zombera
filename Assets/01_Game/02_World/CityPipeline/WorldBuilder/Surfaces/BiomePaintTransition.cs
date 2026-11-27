using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Samples allocated biome borders continuously in world space for surface painting.</summary>
    public static class BiomePaintTransition
    {
        /// <summary>
        /// The stored weights already carry the ecotone band authored by the allocator, so the soft
        /// path has to run over that whole band rather than the profile's narrow feather.
        /// </summary>
        private const int EcotoneSoftPathCells = BiomeOrganicSettings.EcotoneMaxHalfWidthCells;

        public static float Sample(BiomeField field, Vector2 origin, float cellSize, Vector2 worldXZ,
            int biomeIndex, int featherCells)
        {
            if (field == null || cellSize <= 0f || biomeIndex < 0 || biomeIndex >= field.BiomeCount)
                return 0f;

            var grid = (worldXZ - origin) / cellSize - Vector2.one * 0.5f;
            var x = Mathf.FloorToInt(grid.x);
            var z = Mathf.FloorToInt(grid.y);
            return Sample(field, x, z, grid.x - x, grid.y - z, biomeIndex, featherCells);
        }

        internal static float Sample(BiomeField field, int x, int z, float tx, float tz,
            int biomeIndex, int featherCells)
        {
            var north = Mathf.Lerp(CellWeight(field, x, z, biomeIndex),
                CellWeight(field, x + 1, z, biomeIndex), tx);
            var south = Mathf.Lerp(CellWeight(field, x, z + 1, biomeIndex),
                CellWeight(field, x + 1, z + 1, biomeIndex), tx);
            return Mathf.Lerp(north, south, tz);
        }

        internal static bool TouchesBorder(BiomeField field, int x, int z, int featherCells) =>
            featherCells > 0 && (IsBorder(field, CellIndex(field, x, z), featherCells) ||
                IsBorder(field, CellIndex(field, x + 1, z), featherCells) ||
                IsBorder(field, CellIndex(field, x, z + 1), featherCells) ||
                IsBorder(field, CellIndex(field, x + 1, z + 1), featherCells));

        private static float CellWeight(BiomeField field, int x, int z, int biomeIndex) =>
            field.Weights[field.WeightIndex(CellIndex(field, x, z), biomeIndex)];

        private static bool IsBorder(BiomeField field, int cell, int featherCells)
        {
            if (featherCells <= 0 || field.BiomeBorderNeighbor[cell] < 0 ||
                field.DominantBiomeIndex[cell] < 0 ||
                field.BiomeBorderNeighbor[cell] == field.DominantBiomeIndex[cell])
                return false;
            var cap = featherCells > EcotoneSoftPathCells ? featherCells : EcotoneSoftPathCells;
            return field.BiomeBorderDistance[cell] < cap;
        }

        private static int CellIndex(BiomeField field, int x, int z) =>
            Mathf.Clamp(z, 0, field.Height - 1) * field.Width + Mathf.Clamp(x, 0, field.Width - 1);
    }
}
