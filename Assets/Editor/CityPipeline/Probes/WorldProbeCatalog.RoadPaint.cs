#if UNITY_EDITOR
// WorldProbeCatalog.RoadPaint.cs
// Answers "what is the terrain painted UNDER the road?" - the one question a render answers badly, because asphalt
// covering grass and asphalt over sand look the same from above except for a thin fringe.
//
// WHY THIS EXISTS. RoadTerrainStamper selected its paint layer by searching terrain layer NAMES for "road". No layer
// is called that (the live layer is 'microsplat_layer_Asphalt_13'), so the search returned -1 and the caller fell back
// to layer 0 - which is grass. Every road corridor was therefore stamped full-weight GRASS, and the result reads as
// "the terrain goes green along the roads". The failure is invisible in a splat histogram (grass is a legitimate
// layer) and obvious the moment you read the layer under a road vertex, which is what this probe does.
//
// IT SAMPLES AT ROAD VERTICES, not along the spline. The mesh is the thing the player sees and the only thing that
// proves the corridor was painted where the road actually is.
//
// TERRAIN LOOKUP IS ARITHMETIC, NOT A SCAN. Terrain.activeTerrains is scanned ONCE to build a uniform grid, then every
// sample resolves its tile by index - the same discipline TerrainGridSampler enforces, because scanning 144 terrains
// per vertex over tens of thousands of vertices is the unbounded-scan shape this harness exists to prevent.

using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string RoadPaintProbe = "road-paint";

        /// <summary>The active terrains as a uniform grid, so a lookup costs arithmetic instead of a scan.</summary>
        private sealed class TerrainTileLookup
        {
            private readonly Terrain[] _tiles;
            private readonly float _tileX;
            private readonly float _tileZ;
            private readonly Vector2 _origin;

            public int Columns { get; }
            public int Rows { get; }

            public TerrainTileLookup(Terrain[] terrains)
            {
                if (terrains == null || terrains.Length == 0 ||
                    terrains[0] == null || terrains[0].terrainData == null)
                    return;

                var size = terrains[0].terrainData.size;
                _tileX = size.x;
                _tileZ = size.z;
                if (_tileX <= 0.01f || _tileZ <= 0.01f)
                    return;

                var minX = float.MaxValue;
                var minZ = float.MaxValue;
                var maxX = float.MinValue;
                var maxZ = float.MinValue;
                for (var i = 0; i < terrains.Length; i++)
                {
                    var position = terrains[i].transform.position;
                    if (position.x < minX) minX = position.x;
                    if (position.z < minZ) minZ = position.z;
                    if (position.x > maxX) maxX = position.x;
                    if (position.z > maxZ) maxZ = position.z;
                }

                _origin = new Vector2(minX, minZ);
                Columns = Mathf.RoundToInt((maxX - minX) / _tileX) + 1;
                Rows = Mathf.RoundToInt((maxZ - minZ) / _tileZ) + 1;
                _tiles = new Terrain[Columns * Rows];
                for (var i = 0; i < terrains.Length; i++)
                {
                    var position = terrains[i].transform.position;
                    var column = Mathf.RoundToInt((position.x - minX) / _tileX);
                    var row = Mathf.RoundToInt((position.z - minZ) / _tileZ);
                    if (column < 0 || row < 0 || column >= Columns || row >= Rows)
                        continue;
                    _tiles[row * Columns + column] = terrains[i];
                }
            }

            public bool TryResolve(Vector3 world, out Terrain terrain)
            {
                terrain = null;
                if (_tiles == null)
                    return false;

                var column = Mathf.FloorToInt((world.x - _origin.x) / _tileX);
                var row = Mathf.FloorToInt((world.z - _origin.y) / _tileZ);
                if (column < 0 || row < 0 || column >= Columns || row >= Rows)
                    return false;

                terrain = _tiles[row * Columns + column];
                return terrain != null && terrain.terrainData != null;
            }
        }

        private static EditorJobResult RunRoadPaint(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var terrains = Terrain.activeTerrains;
            var lookup = new TerrainTileLookup(terrains);
            var layers = terrains[0].terrainData.terrainLayers;
            builder.Append("layers=").Append(layers.Length).AppendLine();
            for (var i = 0; i < layers.Length; i++)
                builder.Append("  [").Append(i).Append("] ")
                    .Append(layers[i] != null ? layers[i].name : "<null>").Append('\n');

            var dominant = new Dictionary<string, int>();
            var samples = 0;
            var roadNamed = 0;

            var filters = Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            for (var f = 0; f < filters.Length; f++)
            {
                var filter = filters[f];
                if (filter == null || filter.sharedMesh == null)
                    continue;
                if (!IsRoadSurfaceObject(filter.gameObject))
                    continue;

                var vertices = filter.sharedMesh.vertices;
                // Corners come in PAIRS sharing the centreline Y, so the MIDPOINT of a pair is the road centre.
                for (var i = 0; i + 1 < vertices.Length; i += 2)
                {
                    if (sampler.Exhausted)
                        break;

                    var a = filter.transform.TransformPoint(vertices[i]);
                    var b = filter.transform.TransformPoint(vertices[i + 1]);
                    if (!lookup.TryResolve((a + b) * 0.5f, out var terrain) ||
                        !TryReadDominantLayer(terrain, (a + b) * 0.5f, out var layerName))
                        continue;

                    samples++;
                    if (layerName.IndexOf("road", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        roadNamed++;
                    dominant.TryGetValue(layerName, out var count);
                    dominant[layerName] = count + 1;
                }
            }

            if (samples == 0)
            {
                builder.AppendLine("no road-surface vertices sampled; build to BuildEasyRoadsMeshes first");
                return EditorJobResult.Success(builder.ToString());
            }

            builder.Append("SAMPLED road-centre points=").Append(samples)
                .Append("  layer names containing 'road': ").Append(roadNamed).AppendLine();
            builder.AppendLine("  dominant layer per sampled road point (the terrain colour under the road):");
            var ordered = new List<KeyValuePair<string, int>>(dominant);
            ordered.Sort((x, y) => y.Value.CompareTo(x.Value));
            for (var i = 0; i < ordered.Count; i++)
                builder.Append("    ").Append(ordered[i].Value).Append("  ").Append(ordered[i].Key).Append('\n');

            builder.AppendLine(
                "  a GRASS layer leading means the corridor is painted grass (the old fallback to layer 0). A spread " +
                "across natural layers means the natural paint survived, which is the intent of " +
                "paintRoadCorridorTerrain=false.");
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>Dominant alphamap layer at a world XZ, as a layer NAME so the report is readable.</summary>
        private static bool TryReadDominantLayer(Terrain terrain, Vector3 world, out string layerName)
        {
            layerName = null;
            var data = terrain.terrainData;
            if (data == null)
                return false;

            var position = terrain.transform.position;
            var size = data.size;
            if (size.x <= 0.01f || size.z <= 0.01f)
                return false;

            var ax = Mathf.Clamp(
                Mathf.RoundToInt((world.x - position.x) / size.x * (data.alphamapWidth - 1)),
                0, data.alphamapWidth - 1);
            var az = Mathf.Clamp(
                Mathf.RoundToInt((world.z - position.z) / size.z * (data.alphamapHeight - 1)),
                0, data.alphamapHeight - 1);

            var map = data.GetAlphamaps(ax, az, 1, 1);
            var layers = data.terrainLayers;
            var best = 0;
            var bestWeight = -1f;
            for (var l = 0; l < layers.Length; l++)
            {
                var weight = map[0, 0, l];
                if (weight <= bestWeight)
                    continue;
                bestWeight = weight;
                best = l;
            }

            layerName = best < layers.Length && layers[best] != null ? layers[best].name : "<null>";
            return true;
        }
    }
}
#endif
