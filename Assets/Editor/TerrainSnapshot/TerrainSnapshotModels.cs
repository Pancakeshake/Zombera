// TerrainSnapshotModels.cs
// Serialisable data model for terrain paint snapshots (alphamaps + heightmaps) and their diffs.
// Serialised with JsonUtility, so only public fields + List<T> are used (no dictionaries).

using System;
using System.Collections.Generic;

namespace Zombera.Editor.TerrainSnapshot
{
    /// <summary>One terrain layer, keyed by its alphamap channel index.</summary>
    [Serializable]
    public class TerrainLayerLegend
    {
        public int index;
        public string name;
        public string assetPath;
        public string guid;
    }

    /// <summary>Cheap per-layer paint summary captured alongside the full alphamap.</summary>
    [Serializable]
    public class TerrainLayerStat
    {
        public int index;
        public string name;
        public int paintedCells;
        public int maxWeightByte;
        public float centroidU;
        public float centroidV;
    }

    /// <summary>Per-terrain snapshot record. Binary payloads live next to the manifest as .gz files.</summary>
    [Serializable]
    public class TerrainSnapshotEntry
    {
        public string name;
        public int gridX;
        public int gridZ;
        public float posX;
        public float posY;
        public float posZ;
        public float sizeX;
        public float sizeY;
        public float sizeZ;
        public int heightmapResolution;
        public int alphamapResolution;
        public int layerCount;
        public string layerStackHash;
        public string alphaHash;
        public string heightHash;
        public List<TerrainLayerStat> layerStats = new();
    }

    [Serializable]
    public class TerrainSnapshotManifest
    {
        public string label;
        public string createdUtc;
        public string scenePath;
        public string unityVersion;
        public string projectRoot;
        public int terrainCount;
        public int capturedCount;
        public bool complete;
        public List<TerrainLayerLegend> layers = new();
        public List<TerrainSnapshotEntry> terrains = new();
    }

    /// <summary>Weight movement for a single alphamap channel between two snapshots.</summary>
    [Serializable]
    public class TerrainLayerChange
    {
        public int index;
        public string name;
        public int cellsGained;
        public int cellsLost;
        public int cellsIncreased;
        public int cellsDecreased;
        public float weightGained;
        public float weightLost;
        public int maxWeightByte;

        public float WeightMoved => weightGained + weightLost;
    }

    [Serializable]
    public class TerrainChange
    {
        public string name;
        public float posX;
        public float posZ;
        public float sizeX;
        public float sizeZ;

        public bool alphamapChanged;
        public int alphaWidth;
        public int alphaHeight;
        public int alphaCellsChanged;
        public int alphaCellsTotal;
        public int alphaMinX;
        public int alphaMinZ;
        public int alphaMaxX;
        public int alphaMaxZ;
        public List<TerrainLayerChange> layers = new();

        public bool heightChanged;
        public int heightResolution;
        public int heightCellsChanged;
        public int heightCellsTotal;
        public float heightMaxRise;
        public float heightMaxDrop;
        public float heightVolumeDelta;
        public int heightMinX;
        public int heightMinZ;
        public int heightMaxX;
        public int heightMaxZ;

        public string deltaImage;
    }

    [Serializable]
    public class TerrainSnapshotDiffReport
    {
        public string baselineLabel;
        public string compareLabel;
        public string generatedUtc;
        public int terrainsCompared;
        public int terrainsChanged;
        public List<string> terrainsOnlyInBaseline = new();
        public List<string> terrainsOnlyInCompare = new();
        public List<TerrainChange> changes = new();
    }
}
