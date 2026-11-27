using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Height and traversal-cost grid sampled from active terrains for road A*.
    /// </summary>
    public sealed partial class TerrainRoadCostField
    {
        private readonly Terrain[] _terrains;
        private readonly float _cellSize;
        private readonly Vector2 _originXZ;
        private readonly int _width;
        private readonly int _height;
        private readonly float[] _heights;
        private readonly float[] _localRelief;
        private readonly bool[] _hasSample;
        private readonly float _maxRelief;
        private readonly float[] _softAdditive;
        private readonly float[] _softMultiplier;
        private readonly bool[] _bridge;
        private readonly bool[] _bridgeOnly;
        private readonly float _heuristicStepScale;
        private bool[] _pinOverrides;
        private bool _heightRangeCached;
        private float _cachedMinHeight;
        private float _cachedMaxHeight;
        private readonly System.Collections.Generic.List<int> _newlyTraversable = new();

        /// <summary>Cells that became traversable after construction, in activation order (pre-check labels).</summary>
        internal void DrainNewlyTraversable(System.Collections.Generic.List<int> into)
        {
            if (_newlyTraversable.Count == 0)
                return;
            into.AddRange(_newlyTraversable);
            _newlyTraversable.Clear();
        }

        /// <summary>Soft preference floor used by A* heuristic (must stay ≤ real soft mul).</summary>
        internal const float SoftPreferenceMulMin = 0.55f;
        /// <summary>Soft preference ceiling — biome/orogen bias, not Ocean×99 hard walls.</summary>
        internal const float SoftPreferenceMulMax = 2.25f;
        /// <summary>Max soft additive expressed as multiples of cell size.</summary>
        internal const float SoftPreferenceAddMaxCells = 1.25f;

        public float CellSize => _cellSize;
        public Vector2 OriginXZ => _originXZ;
        public int Width => _width;
        public int Height => _height;
        public bool IsValid => _width > 1 && _height > 1;
        /// <summary>Minimum soft step scale across the field (1 when soft arrays absent).</summary>
        public float HeuristicStepScale => _heuristicStepScale;

        private TerrainRoadCostField(
            Terrain[] terrains,
            float cellSize,
            Vector2 originXZ,
            int width,
            int height,
            float[] heights,
            float[] localRelief,
            bool[] hasSample,
            float maxRelief,
            float[] softAdditive = null,
            float[] softMultiplier = null,
            bool[] bridge = null,
            bool[] bridgeOnly = null)
        {
            _terrains = terrains;
            _cellSize = cellSize;
            _originXZ = originXZ;
            _width = width;
            _height = height;
            _heights = heights;
            _localRelief = localRelief;
            _hasSample = hasSample;
            _maxRelief = maxRelief;
            _softAdditive = softAdditive;
            _softMultiplier = softMultiplier;
            _bridge = bridge;
            _bridgeOnly = bridgeOnly;
            _heuristicStepScale = ResolveHeuristicStepScale(softMultiplier, SoftPreferenceMulMin);
        }

        private static float ResolveHeuristicStepScale(float[] softMultiplier, float floor)
        {
            if (softMultiplier == null || softMultiplier.Length == 0)
                return 1f;

            var min = float.MaxValue;
            for (var i = 0; i < softMultiplier.Length; i++)
            {
                var m = softMultiplier[i];
                if (m < min)
                    min = m;
            }

            if (min >= float.MaxValue * 0.5f)
                return 1f;

            return Mathf.Clamp(min, floor, 1f);
        }

        public static TerrainRoadCostField TryBuild(
            Rect worldBoundsXZ,
            Terrain[] terrains,
            RoadNetworkSettings settings,
            float? cellSizeOverride = null)
        {
            if (terrains == null || terrains.Length == 0 || settings == null) return null;

            var cellSize = cellSizeOverride ?? Mathf.Max(4f, settings.pathfindingCellSizeMeters);
            var width = Mathf.Max(2, Mathf.CeilToInt(worldBoundsXZ.width / cellSize));
            var height = Mathf.Max(2, Mathf.CeilToInt(worldBoundsXZ.height / cellSize));

            var heights = new float[width * height];
            var localRelief = new float[width * height];
            var hasSample = new bool[width * height];
            var origin = new Vector2(worldBoundsXZ.xMin, worldBoundsXZ.yMin);
            var reliefRadius = Mathf.Max(cellSize, settings.localReliefSampleRadiusMeters);
            var reliefCells = Mathf.Max(1, Mathf.CeilToInt(reliefRadius / cellSize));
            var maxRelief = 0f;

            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var world = origin + new Vector2((x + 0.5f) * cellSize, (z + 0.5f) * cellSize);
                    if (TrySampleTerrainHeight(terrains, new Vector3(world.x, 0f, world.y), out var h))
                    {
                        heights[z * width + x] = h;
                        hasSample[z * width + x] = true;
                    }
                }
            }

            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var index = z * width + x;
                    if (!hasSample[index]) continue;

                    var centerHeight = heights[index];
                    var localMin = centerHeight;
                    for (var dz = -reliefCells; dz <= reliefCells; dz++)
                    {
                        for (var dx = -reliefCells; dx <= reliefCells; dx++)
                        {
                            if (!TryGetHeightInternal(x + dx, z + dz, heights, hasSample, width, height, out var sampleHeight))
                                continue;

                            localMin = Mathf.Min(localMin, sampleHeight);
                        }
                    }

                    var relief = Mathf.Max(0f, centerHeight - localMin);
                    localRelief[index] = relief;
                    maxRelief = Mathf.Max(maxRelief, relief);
                }
            }

            return new TerrainRoadCostField(
                terrains, cellSize, origin, width, height, heights, localRelief, hasSample, maxRelief,
                softAdditive: null, softMultiplier: null);
        }

        private static bool TryGetHeightInternal(
            int cellX,
            int cellZ,
            float[] heights,
            bool[] hasSample,
            int width,
            int height,
            out float sampleHeight)
        {
            sampleHeight = 0f;
            if (cellX < 0 || cellZ < 0 || cellX >= width || cellZ >= height) return false;
            var index = cellZ * width + cellX;
            if (!hasSample[index]) return false;
            sampleHeight = heights[index];
            return true;
        }

        public static Rect ComputeBounds(RoadNetworkRuntime network, float marginMeters)
        {
            var margin = Mathf.Max(0f, marginMeters);
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            var found = false;

            if (network?.Roads != null)
            {
                for (var r = 0; r < network.Roads.Count; r++)
                {
                    var road = network.Roads[r];
                    if (road?.pointsXZ == null) continue;

                    for (var i = 0; i < road.pointsXZ.Count; i++)
                    {
                        var p = road.pointsXZ[i];
                        min = Vector2.Min(min, p);
                        max = Vector2.Max(max, p);
                        found = true;
                    }
                }
            }

            if (!found)
                return default;

            return Rect.MinMaxRect(min.x - margin, min.y - margin, max.x + margin, max.y + margin);
        }

        public bool Contains(Vector2 worldXZ)
        {
            return TryWorldToCell(worldXZ, out var x, out var z) && IsTraversable(x, z);
        }

        public bool TryWorldToCell(Vector2 worldXZ, out int cellX, out int cellZ)
        {
            var local = worldXZ - _originXZ;
            cellX = Mathf.FloorToInt(local.x / _cellSize);
            cellZ = Mathf.FloorToInt(local.y / _cellSize);
            return cellX >= 0 && cellZ >= 0 && cellX < _width && cellZ < _height;
        }

        public Vector2 CellCenterWorld(int cellX, int cellZ)
        {
            return _originXZ + new Vector2((cellX + 0.5f) * _cellSize, (cellZ + 0.5f) * _cellSize);
        }

        public int ToIndex(int cellX, int cellZ) => cellZ * _width + cellX;

        public bool IsTraversable(int cellX, int cellZ)
        {
            if (cellX < 0 || cellZ < 0 || cellX >= _width || cellZ >= _height) return false;
            var index = ToIndex(cellX, cellZ);
            if (_pinOverrides != null && _pinOverrides[index])
                return true;
            return _hasSample[index];
        }

        public bool IsBridgeCell(int cellX, int cellZ)
        {
            if (_bridge == null || cellX < 0 || cellZ < 0 || cellX >= _width || cellZ >= _height)
                return false;
            return _bridge[ToIndex(cellX, cellZ)];
        }

        public bool IsBridgeOnly(int cellX, int cellZ)
        {
            if (_bridgeOnly == null || cellX < 0 || cellZ < 0 || cellX >= _width || cellZ >= _height)
                return false;
            return _bridgeOnly[ToIndex(cellX, cellZ)];
        }

        public bool TryGetHeight(int cellX, int cellZ, out float height)
        {
            height = 0f;
            if (cellX < 0 || cellZ < 0 || cellX >= _width || cellZ >= _height)
                return false;
            var index = ToIndex(cellX, cellZ);
            var pinned = _pinOverrides != null && _pinOverrides[index];
            if (!_hasSample[index] && !pinned)
                return false;
            height = _heights[index];
            return true;
        }

        private void InvalidateHeightRangeCache()
        {
            _heightRangeCached = false;
        }

        public float GetSlopeRatio(int cellX, int cellZ)
        {
            if (!TryGetHeight(cellX, cellZ, out var center)) return float.MaxValue;

            EnsureSlopeCache();
            var index = ToIndex(cellX, cellZ);
            if (SlopeIsCached(index)) return CachedSlope(index);

            var maxSlope = ComputeSlopeRatio(cellX, cellZ, center);
            CacheSlope(index, maxSlope);
            return maxSlope;
        }

        public float GetTraversalCost(
            int fromX,
            int fromZ,
            int toX,
            int toZ,
            float maxSlopeRatio,
            float slopeCostWeight,
            float elevationCostWeight,
            float mountainProximityCostWeight,
            float minHeight,
            float heightRange,
            RoadClass roadClass = RoadClass.Highway)
        {
            if (!IsTraversable(toX, toZ)) return float.PositiveInfinity;
            if (roadClass != RoadClass.Highway && IsBridgeOnly(toX, toZ))
                return float.PositiveInfinity;

            var diagonal = toX != fromX && toZ != fromZ;
            var step = diagonal ? _cellSize * 1.4142135f : _cellSize;
            // Flat deck price: the depth-scaled water soft cost is replaced, not added to.
            if (roadClass == RoadClass.Highway && IsBridgeCell(toX, toZ))
                return step * WorldCostField.BridgeCostMultiplier;
            if (!TryGetHeight(fromX, fromZ, out var fromH) || !TryGetHeight(toX, toZ, out var toH))
                return float.PositiveInfinity;

            var edgeSlope = Mathf.Abs(toH - fromH) / Mathf.Max(0.01f, step);
            var pinTouch = IsPinned(fromX, fromZ) || IsPinned(toX, toZ);
            var bridgeEdge = roadClass == RoadClass.Highway &&
                             (IsBridgeCell(fromX, fromZ) || IsBridgeCell(toX, toZ));
            if (!pinTouch && !bridgeEdge && edgeSlope > maxSlopeRatio) return float.PositiveInfinity;

            var cellSlope = GetSlopeRatio(toX, toZ);
            if (!pinTouch && !bridgeEdge && cellSlope > maxSlopeRatio) return float.PositiveInfinity;

            EnsureTraversalCostCache(maxSlopeRatio, slopeCostWeight, elevationCostWeight,
                mountainProximityCostWeight, minHeight, heightRange);
            return CachedTraversalCost(ToIndex(toX, toZ), diagonal, cellSlope, maxSlopeRatio,
                slopeCostWeight, elevationCostWeight, mountainProximityCostWeight, minHeight, heightRange);
        }

        public void ComputeHeightRange(out float minHeight, out float maxHeight)
        {
            if (_heightRangeCached)
            {
                minHeight = _cachedMinHeight;
                maxHeight = _cachedMaxHeight;
                return;
            }

            minHeight = float.MaxValue;
            maxHeight = float.MinValue;
            for (var i = 0; i < _heights.Length; i++)
            {
                if (!_hasSample[i]) continue;
                minHeight = Mathf.Min(minHeight, _heights[i]);
                maxHeight = Mathf.Max(maxHeight, _heights[i]);
            }

            if (minHeight > maxHeight)
            {
                minHeight = 0f;
                maxHeight = 0f;
            }

            _cachedMinHeight = minHeight;
            _cachedMaxHeight = maxHeight;
            _heightRangeCached = true;
        }

        private void SampleNeighborSlope(int cellX, int cellZ, float centerHeight, ref float maxSlope, bool diagonal = false)
        {
            if (!TryGetHeight(cellX, cellZ, out var neighborHeight)) return;

            var dist = diagonal ? _cellSize * 1.4142135f : _cellSize;
            maxSlope = Mathf.Max(maxSlope, Mathf.Abs(neighborHeight - centerHeight) / dist);
        }

        private static bool TrySampleTerrainHeight(Terrain[] terrains, Vector3 worldPos, out float height)
        {
            height = 0f;
            foreach (var terrain in terrains)
            {
                if (terrain == null || terrain.terrainData == null) continue;

                var tPos = terrain.transform.position;
                var tSize = terrain.terrainData.size;
                if (worldPos.x < tPos.x || worldPos.x > tPos.x + tSize.x ||
                    worldPos.z < tPos.z || worldPos.z > tPos.z + tSize.z)
                    continue;

                height = terrain.SampleHeight(worldPos);
                return true;
            }

            return false;
        }
    }
}
