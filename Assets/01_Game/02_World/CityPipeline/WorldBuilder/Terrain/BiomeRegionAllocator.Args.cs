using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Inputs for <see cref="BiomeRegionAllocator"/>.</summary>
    public readonly struct BiomeRegionAllocationArgs
    {
        /// <summary>Field being classified; its <c>Weights</c> hold per-cell curve suitability on entry.</summary>
        public readonly BiomeField Field;

        /// <summary>Natural biome records in palette order (CityArea already excluded).</summary>
        public readonly List<WorldBiomeRecord> Records;

        /// <summary>Cells already owned by coastal hydrology (Ocean, Shore); never reallocated.</summary>
        public readonly bool[] LockedCells;

        /// <summary>Biome subsystem seed; drives quota sampling and every tie-break.</summary>
        public readonly int Seed;

        /// <summary>Planning cell size in metres; converts the patch floor from km2 to cells.</summary>
        public readonly float CellSizeMeters;

        /// <summary>Smallest visible patch, in km2. Patches below this are absorbed by a neighbour.</summary>
        public readonly float MinPatchKm2;

        /// <summary>How strongly growth prefers cells that already touch the region (shape vs habitat).</summary>
        public readonly float CompactnessBias;

        /// <summary>When true, each biome collapses to a single region (its largest).</summary>
        public readonly bool SinglePatchPerBiome;

        public BiomeRegionAllocationArgs(
            BiomeField field,
            List<WorldBiomeRecord> records,
            bool[] lockedCells,
            int seed,
            float cellSizeMeters,
            float minPatchKm2 = 0.2f,
            float compactnessBias = 1.2f,
            bool singlePatchPerBiome = true)
        {
            Field = field;
            Records = records;
            LockedCells = lockedCells;
            Seed = seed;
            CellSizeMeters = cellSizeMeters;
            MinPatchKm2 = minPatchKm2;
            CompactnessBias = compactnessBias;
            SinglePatchPerBiome = singlePatchPerBiome;
        }
    }
}
