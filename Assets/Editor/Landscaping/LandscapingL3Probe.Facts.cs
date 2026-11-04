#if UNITY_EDITOR
// LandscapingL3Probe.Facts.cs
// The resolved-session and spot facts the report reads. Kept beside the resolver rather than in it so the
// session file stays under the 500-line ceiling.

using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        private sealed class ResolvedSession
        {
            public string playerSource;
            public int tileCount;
            public float distanceM;
            public string triggerPath;
            public float worldOriginX;
            public float worldOriginZ;
            public int tilesPerSide;
            public float tileSizeMeters;
            public Vector3 terrainPosition;
            public Vector3 terrainSize;
            public int heightmapResolution;
            public int alphamapResolution;
            public int alphamapLayers;
            public int treeCount;
            public string palettePath;
            public int paletteDirtIndex;
            public int defaultDirtLayer;
        }

        private static ResolvedSession _lastResolved;

        private sealed class SpotFacts
        {
            public float x;
            public float z;
            public int candidateCount;
            public int evaluatedCount;
            public bool strictPass;
            public float slopeDeg;
            public float roadDistanceM;
            public float heightM;
            public int roadMeshCount;
            public int roadSampleCount;
            public int namedAreaCount;
        }

        private static SpotFacts _lastSpot;
    }
}
#endif
