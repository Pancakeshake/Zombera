using System;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Per-cell biome classification and buildability fields.</summary>
    public sealed class BiomeField
    {
        public int Width { get; }
        public int Height { get; }
        public int BiomeCount { get; }
        public string[] BiomeStableIds { get; }
        public float[] Temperature { get; }
        public float[] Moisture { get; }
        public float[] Slope { get; }
        public float[] Buildability { get; }
        public bool[] NoBuild { get; }
        public float[] Weights { get; }
        public int[] DominantBiomeIndex { get; }

        /// <summary>
        /// For Shore cells, the biome index of the nearest inland cell. Coastal painting uses this so
        /// a beach is a continuation of the region behind it (scrub coast sand is dry desert sand,
        /// coasts are desert sand) instead of one global beach mix. -1 for cells with no land behind.
        /// </summary>
        public int[] ShoreHostBiomeIndex { get; }

        /// <summary>
        /// Signed shoreline shelter per cell: negative on an exposed headland (land closer to the ocean
        /// than its surroundings), positive inside a sheltered cove. Roughly [-1, 1].
        /// <para>
        /// WHY: rock was placed by SLOPE, so a flat beach band still painted ~28% CliffDark and a gently
        /// sloping exposed point painted none. Shelter is the shape signal that distinguishes a cove from
        /// a point, which is what "sand in sheltered bays, rock on exposed points" actually requires.
        /// 0 means "no opinion" (far from the ocean, or no distance field).
        /// </para>
        /// </summary>
        public float[] ShoreShelter { get; }

        /// <summary>
        /// 4-connected distance in cells from this cell to the nearest cell owned by a DIFFERENT
        /// biome, capped at <see cref="MaxBorderDistance"/>. <see cref="InteriorBorderDistance"/>
        /// marks a cell that is deeper inside its region than the cap (or is not allocatable land).
        /// The painter feathers stored region borders over this many cells, so the boundary between
        /// two biomes is a gradient instead of a hard cut.
        /// </summary>
        public byte[] BiomeBorderDistance { get; }

        /// <summary>
        /// Biome index of the nearest foreign cell for each cell (see
        /// <see cref="BiomeBorderDistance"/>). -1 when the cell has no foreign neighbour inside the
        /// cap. Exactly one neighbour is stored per cell; ties break on the lowest biome index.
        /// </summary>
        public int[] BiomeBorderNeighbor { get; }

        /// <summary>Distance cap stored in <see cref="BiomeBorderDistance"/>.</summary>
        public const int MaxBorderDistance = 4;

        /// <summary>Sentinel for "no foreign biome inside the cap".</summary>
        public const byte InteriorBorderDistance = 255;

        public BiomeField(int width, int height, string[] biomeStableIds)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
            if (biomeStableIds == null || biomeStableIds.Length == 0)
                throw new ArgumentOutOfRangeException(nameof(biomeStableIds));

            Width = width;
            Height = height;
            BiomeCount = biomeStableIds.Length;
            BiomeStableIds = biomeStableIds;

            var cellCount = width * height;
            Temperature = new float[cellCount];
            Moisture = new float[cellCount];
            Slope = new float[cellCount];
            Buildability = new float[cellCount];
            NoBuild = new bool[cellCount];
            Weights = new float[cellCount * BiomeCount];
            DominantBiomeIndex = new int[cellCount];
            ShoreHostBiomeIndex = new int[cellCount];
            ShoreShelter = new float[cellCount];
            BiomeBorderDistance = new byte[cellCount];
            BiomeBorderNeighbor = new int[cellCount];
            for (var i = 0; i < cellCount; i++)
            {
                DominantBiomeIndex[i] = -1;
                ShoreHostBiomeIndex[i] = -1;
                BiomeBorderDistance[i] = InteriorBorderDistance;
                BiomeBorderNeighbor[i] = -1;
            }
        }

        public int WeightIndex(int cellIndex, int biomeIndex) =>
            cellIndex * BiomeCount + biomeIndex;

        public bool TryGetDominantStableId(int cellIndex, out string stableId)
        {
            stableId = null;
            if (cellIndex < 0 || cellIndex >= DominantBiomeIndex.Length)
                return false;

            var index = DominantBiomeIndex[cellIndex];
            if (index < 0 || index >= BiomeStableIds.Length)
                return false;

            stableId = BiomeStableIds[index];
            return !string.IsNullOrEmpty(stableId);
        }

        /// <summary>Stable id of the biome behind a Shore cell, when one was resolved.</summary>
        public bool TryGetShoreHostStableId(int cellIndex, out string stableId)
        {
            stableId = null;
            if (cellIndex < 0 || cellIndex >= ShoreHostBiomeIndex.Length)
                return false;

            var index = ShoreHostBiomeIndex[cellIndex];
            if (index < 0 || index >= BiomeStableIds.Length)
                return false;

            stableId = BiomeStableIds[index];
            return !string.IsNullOrEmpty(stableId);
        }
    }
}
