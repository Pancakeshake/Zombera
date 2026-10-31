// Scope: candidate validation and the Resources prefab seam for HorseStraySpawner.
using UnityEngine;
using Zombera.Interiors;
using Zombera.Riding;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.World.Riding
{
    public sealed partial class HorseStraySpawner
    {
        private const float SlopeRejectDegrees = 20f;
        private const float TreeClearanceMeters = 2f;
        private const float HouseClearanceMeters = 10f;
        private const float MinimumWaterDepthMeters = 0.01f;

        private readonly HouseHandle[] _houseBuffer = new HouseHandle[8];

        private void ResolvePrefab()
        {
            if (_prefab != null || _prefabLookupDone) return;

            _prefabLookupDone = true;
            _prefab = Resources.Load<GameObject>(PrefabResourcePath);
            if (_prefab == null) WarnMissingPrefabOnce();
        }

        private void WarnMissingPrefabOnce()
        {
            if (_missingPrefabLogged) return;

            _missingPrefabLogged = true;
            Debug.LogWarning(
                "[HorseStraySpawner] no prefab at Resources/" + PrefabResourcePath +
                "; strays will not spawn.",
                this);
        }

        /// <summary>
        ///     Rejects a candidate on city footprint, slope, water, a house or a tree, then grounds it. A false
        ///     answer is a normal rejection, never an exception.
        /// </summary>
        private bool TrySelectSpawnPoint(
            in WorldTileInfo tile,
            float x,
            float z,
            out Vector3 point,
            out float yaw)
        {
            point = default;
            yaw = 0f;

            var terrain = tile.Terrain;
            if (terrain == null || terrain.terrainData == null) return false;
            if (IsInsideCityFootprint(x, z)) return false;
            if (SlopeDegrees(terrain, x, z) > SlopeRejectDegrees) return false;
            if (HorseWaterQuery.WaterDepthAt(x, z) > MinimumWaterDepthMeters) return false;

            var groundY = terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            point = new Vector3(x, groundY, z);
            if (HouseRegistry.TryGetHouseAt(point, out _)) return false;
            if (IsNearHouse(point)) return false;
            if (TerrainTreeIndex.Shared.AnyWithin(terrain, x, z, TreeClearanceMeters)) return false;

            yaw = Mathf.Repeat((x * 13.7f) + (z * 7.3f), 360f);
            return true;
        }

        private static float SlopeDegrees(Terrain terrain, float x, float z)
        {
            var data = terrain.terrainData;
            var size = data.size;
            if (size.x <= 0f || size.z <= 0f) return 0f;

            var origin = terrain.transform.position;
            var u = Mathf.Clamp01((x - origin.x) / size.x);
            var v = Mathf.Clamp01((z - origin.z) / size.z);
            var normal = data.GetInterpolatedNormal(u, v);
            return Mathf.Acos(Mathf.Clamp(normal.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        /// <summary>No farm marker exists at runtime, so a city-footprint exclusion is the outskirts signal.</summary>
        private bool IsInsideCityFootprint(float x, float z)
        {
            ResolveRegion();
            if (_region == null || _region.sites == null) return false;

            for (var i = 0; i < _region.sites.Count; i++)
            {
                var site = _region.sites[i];
                if (site == null) continue;
                if (Mathf.Abs(x - site.centerXZ.x) > site.halfWidthMeters) continue;
                if (Mathf.Abs(z - site.centerXZ.y) > site.halfDepthMeters) continue;

                return true;
            }

            return false;
        }

        private void ResolveRegion()
        {
            if (_regionLookupDone) return;

            _regionLookupDone = true;
            _region = CityPrefabRoadNetworkBuilder.FindActiveRegionAsset();
        }

        private bool IsNearHouse(Vector3 point)
        {
            if (HouseRegistry.HouseCount == 0) return false;

            return HouseRegistry.FindHousesNear(point, HouseClearanceMeters, _houseBuffer) > 0;
        }
    }
}
