// BiomeCoverageModels.cs
// Serialisable model for the per-biome coverage report (JsonUtility friendly: public fields + List<T>).

using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    /// <summary>Coverage and habitat statistics for one biome in the classified field.</summary>
    [Serializable]
    public class BiomeCoverageEntry
    {
        public int index;
        public string stableId;

        /// <summary>Cells where this biome won the argmax.</summary>
        public int dominantCells;

        public float dominantKm2;
        public float mapShare;

        /// <summary>Largest 4-connected run of cells dominated by this biome.</summary>
        public int largestPatchCells;

        public float largestPatchKm2;
        public int patchMinCellX;
        public int patchMinCellZ;
        public int patchMaxCellX;
        public int patchMaxCellZ;
        public float patchMinWorldX;
        public float patchMaxWorldX;
        public float patchMinWorldZ;
        public float patchMaxWorldZ;

        public float tempMin;
        public float tempMax;
        public float tempMean;
        public float moistureMin;
        public float moistureMax;
        public float moistureMean;
        public float elevNormMin;
        public float elevNormMax;
        public float elevNormMean;
        public float slopeMin;
        public float slopeMax;
        public float slopeMean;

        /// <summary>True when this biome never won a single cell.</summary>
        public bool missing;

        /// <summary>True when the largest patch is too small to be visible in game.</summary>
        public bool fragmented;
    }

    [Serializable]
    public class BiomeCoverageData
    {
        public string label;
        public string generatedUtc;
        public string scenePath;
        public string unityVersion;

        public int gridWidth;
        public int gridHeight;
        public float cellSizeMeters;
        public float seaLevel;
        public float mapAreaKm2;
        public float landAreaKm2;

        public int totalCells;
        public int landCells;
        public int oceanCells;
        public int shoreCells;
        public int biomeCount;

        /// <summary>Cells that produce a visible patch of at least the requested minimum size.</summary>
        public float minVisiblePatchKm2;

        public List<string> missingBiomes = new();
        public List<string> fragmentedBiomes = new();
        public List<string> warnings = new();
        public List<BiomeCoverageEntry> entries = new();

        /// <summary>ASCII dominant-biome map downsampled for a readable overview.</summary>
        public string asciiMap;
        public int asciiWidth;
        public int asciiHeight;
    }
}
