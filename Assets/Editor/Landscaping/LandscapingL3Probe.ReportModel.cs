#if UNITY_EDITOR
// LandscapingL3Probe.ReportModel.cs
// The JSON DTOs. Split from the writer only so no single file crosses the 500-line ceiling in AGENTS.md.

using System;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        [Serializable]
        private sealed class SessionInfo
        {
            public int tileX;
            public int tileZ;
            public string playerSource;
            public float playerX;
            public float playerY;
            public float playerZ;
            public int contentReadyTiles;
            public string triggerPath;
            public float worldOriginX;
            public float worldOriginZ;
            public int tilesPerSide;
            public float tileSizeMeters;
            public float playerToTileM;
            public float terrainX;
            public float terrainY;
            public float terrainZ;
            public float terrainSizeX;
            public float terrainSizeY;
            public float terrainSizeZ;
            public int heightmapResolution;
            public int alphamapResolution;
            public int alphamapLayers;
            public int treeInstances;
            public int worldSeed;
            public string fingerprint;
            public string palettePath;
            public int paletteDirtIndex;
            public int defaultDirtLayer;
        }

        [Serializable]
        private sealed class SpotInfo
        {
            public float x;
            public float z;
            public int candidates;
            public int evaluated;
            public bool strictPass;
            public float slopeDeg;
            public float roadDistanceM;
            public float heightM;
            public int roadSamples;
            public int roadMeshes;
            public int namedAreas;
        }

        [Serializable]
        private sealed class AlphaInfo
        {
            public int layers;
            public int resolution;
            public int defaultDirtLayer;
            public int paletteDirtIndex;
            public bool canPaintDirt;
            public bool dirtResolves;
            public string resolvedBy;
            public int paintCallsDuringDig;
        }

        [Serializable]
        private sealed class SaveInfo
        {
            public int records;
            public int payloadChars;
            public long hashAfterDig;
            public long hashAfterDigMm;
            public long hashReverted;
            public long hashReapplied;
            public long hashReappliedMm;
            public bool rawHashEqual;
            public bool millimetreHashEqual;
            public float maxAbsDiffM;
            public bool revertedToBaseline;
            public int reapplyWrites;
            public int reapplySyncs;
            public bool runtimeAdoptedReapply;
            public int runtimeReapplyTiles;
            public int postRestoreRebakeRequests;
            public float runtimeReapplyMaxAbsDiffM;
            public bool runtimeReapplyEqual;
            public string runtimeReapplyError;
            public bool runtimeCreatedByProbe;
            public string runtimeSource;
        }

        [Serializable]
        private sealed class CommitGateInfo
        {
            public string rule;
            public float commitP95Ms;
            public float commitP50Ms;
            public float setHeightsDelayLodP95Ms;
            public float otherP95Ms;
            public bool strict;
            public bool engineBound;
            public bool pass;
        }

        [Serializable]
        private sealed class NavInfo
        {
            public bool apiPresent;
            public bool servicePresent;
            public string serviceAssembly;
            public string apiSignature;
            public string status;
            public string serviceType;
            public string eventSignature;
            public int digRebakeRequests;
            public bool requested;
            public bool rebakeCompleted;
            public float latencyMs;
            public bool sampleComplete;
            public float sampleHeight;
            public float terrainHeight;
            public float sampleDeltaM;
            public string pathStatus;
        }

        [Serializable]
        private sealed class ColliderDiagInfo
        {
            public int timeouts;
            public int terrainColliderMisses;
            public string oldMethodHit;
            public int oldMethodLayer;
            public float oldMethodY;
            public float terrainColliderY;
            public float expectedY;
            public float oldDeltaM;
            public float terrainDeltaM;
        }

        [Serializable]
        private sealed class HashInfo
        {
            public string terrainName;
            public int tileX;
            public int tileZ;
            public long preHeightHash;
            public long preAlphaHash;
            public long postHeightHash;
            public long postAlphaHash;
            public bool heightEqual;
            public bool alphaEqual;
            public bool equal;
            public int heightSamples;
            public int alphaSamples;
        }
    }
}
#endif
