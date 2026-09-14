// TerrainPaintMarkerModels.cs
// Serialisable report model for the terrain paint marker audit (JsonUtility friendly: public fields + List<T>).

using System;
using System.Collections.Generic;
using Zombera.World.TerrainMarkers;

namespace Zombera.Editor.TerrainSnapshot
{
    /// <summary>Aggregated alphamap weight for one layer inside a marker's area on one terrain tile.</summary>
    [Serializable]
    public class MarkerLayerWeight
    {
        public int index;
        public string name;
        public float meanWeight;
        public float maxWeight;
        public float coverage;
    }

    /// <summary>What is actually painted and how high the ground is, for one marker on one terrain tile.</summary>
    [Serializable]
    public class MarkerTileSample
    {
        public string terrainName;
        public int alphaMinX;
        public int alphaMinZ;
        public int alphaMaxX;
        public int alphaMaxZ;
        public int cellsX;
        public int cellsZ;
        public float worldMinX;
        public float worldMaxX;
        public float worldMinZ;
        public float worldMaxZ;
        public float heightMin;
        public float heightMax;
        public float heightMean;
        public float maxSlopeDegrees;
        public string dominantLayer;
        public List<MarkerLayerWeight> layers = new();
    }

    [Serializable]
    public class MarkerFinding
    {
        public string name;
        public string path;
        public float posX;
        public float posY;
        public float posZ;
        public float markerSizeX;
        public float markerSizeZ;
        public bool hasBounds;
        public string issue;
        public string expected;
        public string layerHint;
        public string notes;
        public TerrainPaintMarkerSeverity severity;
        public List<MarkerTileSample> tiles = new();
    }

    [Serializable]
    public class MarkerAuditReport
    {
        public string generatedUtc;
        public string scenePath;
        public string prefix;
        public int markerCount;
        public List<string> warnings = new();
        public List<MarkerFinding> findings = new();
    }
}
