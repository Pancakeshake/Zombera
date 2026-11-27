using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Grid cost field built from terrain query samples for road pathfinding.</summary>
    public sealed class WorldCostField : IWorldCostField
    {
        // shortcut: fixed constant, move to RoadNetworkSettings once tuned.
        public const float DeckClearanceMeters = 8f;
        // shortcut: fixed constant, move to RoadNetworkSettings once tuned.
        public const float BridgeCostMultiplier = 32f;

        private readonly float[] _heights;
        private readonly float[] _slopes;
        private readonly float[] _buildability;
        private readonly float[] _noBuild;
        private readonly float[] _waterDepth;
        private readonly float[] _biomeRoadMultiplier;
        private readonly bool[] _hasSample;
        private readonly bool[] _lake;
        private readonly WorldCostFieldOptions _options;
        private readonly int _width;
        private readonly int _height;

        public Rect BoundsXZ { get; }
        public float CellSizeMeters { get; }
        public int Width => _width;
        public int Height => _height;

        public bool HasSample(int x, int z) =>
            InBounds(x, z) && _hasSample[Index(x, z)];

        public WorldCostField(
            Rect boundsXZ,
            float cellSizeMeters,
            int width,
            int height,
            float[] heights,
            float[] slopes,
            float[] buildability,
            float[] noBuild,
            float[] waterDepth,
            float[] biomeRoadMultiplier,
            bool[] hasSample,
            WorldCostFieldOptions options,
            bool[] lake = null)
        {
            BoundsXZ = boundsXZ;
            CellSizeMeters = cellSizeMeters;
            _width = width;
            _height = height;
            _heights = heights;
            _slopes = slopes;
            _buildability = buildability;
            _noBuild = noBuild;
            _waterDepth = waterDepth;
            _biomeRoadMultiplier = biomeRoadMultiplier;
            _hasSample = hasSample;
            _lake = lake ?? System.Array.Empty<bool>();
            _options = options ?? new WorldCostFieldOptions();
        }

        public bool IsTraversable(int x, int z, RoadClass roadClass)
        {
            if (!InBounds(x, z) || !_hasSample[Index(x, z)]) return false;

            var i = Index(x, z);
            // A sea/bay bridge cell is a deck: deep water and the ocean no-build mask do not stop Highway.
            if (roadClass == RoadClass.Highway && IsBridgeCell(x, z)) return true;
            if (_noBuild[i] >= _options.MaxNoBuildMask) return false;
            // A lake is not a ford or a bridge: even its shallow rim must be walked around, not driven through.
            if (i < _lake.Length && _lake[i]) return false;
            if (_waterDepth[i] > ResolveMaxWaterDepth(roadClass)) return false;

            var maxSlope = ResolveMaxSlope(roadClass);
            return maxSlope <= 0f || _slopes[i] <= maxSlope;
        }

        public float GetHeight(int x, int z)
        {
            if (!InBounds(x, z)) return 0f;
            var i = Index(x, z);
            if (IsBridgeCell(x, z))
                return Mathf.Max(_heights[i], _options.SeaLevelWorldY + DeckClearanceMeters);
            return _heights[i];
        }

        /// <summary>Terrain height before the bridge deck override, so non-Highway classes keep their old ground.</summary>
        public float GetGroundHeight(int x, int z) => InBounds(x, z) ? _heights[Index(x, z)] : 0f;

        public float GetTraversalCost(int fromX, int fromZ, int toX, int toZ, RoadClass roadClass)
        {
            if (!IsTraversable(toX, toZ, roadClass)) return float.PositiveInfinity;

            var from = Index(fromX, fromZ);
            var to = Index(toX, toZ);
            var step = CellSizeMeters;
            if (fromX != toX && fromZ != toZ)
                step *= 1.41421356f;

            // Flat deck price: the depth-scaled water soft cost is replaced, not added to.
            if (roadClass == RoadClass.Highway && IsBridgeCell(toX, toZ))
                return step * BridgeCostMultiplier;

            var slope = _slopes[to];
            var relief = Mathf.Abs(_heights[to] - _heights[from]);
            GetSoftCostFactors(toX, toZ, roadClass, out var softAdditive, out var softMultiplier);
            return (step + slope * 0.35f + relief * 0.2f + softAdditive) * softMultiplier;
        }

        public void GetSoftCostFactors(int x, int z, RoadClass roadClass, out float additive, out float multiplier)
        {
            _ = roadClass;
            additive = 0f;
            multiplier = 1f;
            if (!InBounds(x, z) || !_hasSample[Index(x, z)])
                return;

            var i = Index(x, z);
            if (IsBridgeOnly(x, z))
            {
                additive = 0f;
                multiplier = 1f;
                return;
            }

            var waterMul = Mathf.Max(0f, _options.WaterSoftCostPerMeterDepth);
            additive = _waterDepth[i] * waterMul + (1f - Mathf.Clamp01(_buildability[i])) * 2f;
            var biomeMul = Mathf.Max(0.01f, _biomeRoadMultiplier[i]);
            multiplier = biomeMul * ResolveOrogenCostMultiplier(x, z);
        }

        public bool IsBridgeCell(int x, int z)
        {
            if (!InBounds(x, z)) return false;
            var i = Index(x, z);
            if (i >= _lake.Length || _lake[i]) return false;
            // The renderer and WaterCrossingScanner treat ground below sea as ocean; hydrology depth
            // alone reads drained bays as dry land.
            var depth = Mathf.Max(_waterDepth[i], _options.SeaLevelWorldY - _heights[i]);
            return depth > _options.MaxTraversableWaterDepthMeters;
        }

        /// <summary>Bridge cell the old Highway rules could not cross, so non-Highway classes keep their old cut.</summary>
        public bool IsBridgeOnly(int x, int z)
        {
            if (!IsBridgeCell(x, z)) return false;
            var i = Index(x, z);
            if (_noBuild[i] >= _options.MaxNoBuildMask) return true;
            if (_waterDepth[i] > ResolveMaxWaterDepth(RoadClass.Highway)) return true;
            var maxSlope = ResolveMaxSlope(RoadClass.Highway);
            return maxSlope > 0f && _slopes[i] > maxSlope;
        }

        private float ResolveMaxWaterDepth(RoadClass roadClass)
        {
            if (roadClass == RoadClass.Highway || roadClass == RoadClass.Arterial)
                return Mathf.Max(
                    _options.MaxTraversableWaterDepthMeters,
                    _options.MaxBridgeableWaterDepthMeters);

            return _options.MaxTraversableWaterDepthMeters;
        }

        private float ResolveOrogenCostMultiplier(int x, int z)
        {
            var orogen = _options.Orogen;
            if (orogen == null)
                return 1f;

            var world = CellCenterXZ(x, z);
            var pass = orogen.SamplePassAttract(world.x, world.y, _options.PassAttractHalfWidthMeters);
            if (pass > 0.05f)
                return Mathf.Lerp(1f, Mathf.Max(0.2f, _options.PassAttractCostMultiplier), pass);

            var core = orogen.SampleOrogenCoreMask(world.x, world.y);
            if (core > 0.2f)
                return Mathf.Lerp(1f, Mathf.Max(1f, _options.OrogenCoreCostMultiplier), core);

            return 1f;
        }

        private Vector2 CellCenterXZ(int x, int z)
        {
            return new Vector2(
                BoundsXZ.xMin + (x + 0.5f) * CellSizeMeters,
                BoundsXZ.yMin + (z + 0.5f) * CellSizeMeters);
        }

        private float ResolveMaxSlope(RoadClass roadClass)
        {
            var settings = _options.RoadSettings;
            if (settings == null) return 90f;
            if (!settings.usePerRoadClassSlopeLimits)
                return settings.maxCityRoadSlopeDegrees;

            return roadClass switch
            {
                RoadClass.Highway => settings.ResolveHighwayPathfindingMaxSlopeDegrees(),
                RoadClass.Arterial => settings.maxArterialRoadSlopeDegrees,
                _ => settings.maxLocalRoadSlopeDegrees
            };
        }

        private bool InBounds(int x, int z) => x >= 0 && z >= 0 && x < _width && z < _height;
        private int Index(int x, int z) => z * _width + x;
    }
}
