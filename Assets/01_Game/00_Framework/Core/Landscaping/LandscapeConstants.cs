// World-lattice constants for landscaping. Heights are world metres; samples are
// row-major [z * width + x] over a single world lattice (see WorldSampleGrid).
namespace Zombera.Landscaping
{
    public static class LandscapeConstants
    {
        /// <summary>Samples along one tile edge (heightmapResolution).</summary>
        public const int SamplesPerTile = 513;

        /// <summary>Sample intervals along one tile edge (the world shared-edge stride).</summary>
        public const int CellsPerTileEdge = 512;

        public const float TileSizeMeters = 1000f;

        /// <summary>1000 m / 512 intervals.</summary>
        public const float SamplePitch = 1.953125f;

        /// <summary>SamplePitch squared: the area represented by one height sample.</summary>
        public const float SampleArea = 3.814697265625f;

        public const float CellSizeMeters = 8f;

        /// <summary>Maximum vertical step committed per (cell, layer) work unit.</summary>
        public const float LayerMeters = 0.5f;

        public const float MaxSlopeDegrees = 40f;

        public const float ProtectMarginMeters = 1f;

        public const int ChunkSamples = 32;

        /// <summary>ceil(513 / 32): the last chunk slot covers sample 512 only.</summary>
        public const int ChunksPerTileEdge = 17;

        public const int XpPerCubicMeter = 1;

        public const int DirtUnitsPerCubicMeter = 10;

        public const double SamplePitchDouble = 1000.0 / 512.0;
    }
}
