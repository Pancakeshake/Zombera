// Scope: the restored-car prefab catalogue — parked list plus the police prefab, loaded once and matched by key.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.World.Vehicles
{
    public sealed partial class VehicleDrivingService
    {
        private const string StreetscapeConfigResource = "World/CityStreetscapeConfig";

        private GameObject[] _restorePrefabs;
        private string[] _restorePrefabKeys;
        private string[] _restorePrefabModels;
        private HashSet<string> _knownModelKeys;
        private bool _restorePrefabsReady;

        private void EnsureRestorePrefabs()
        {
            if (_restorePrefabsReady) return;
            _restorePrefabsReady = true;

            var prefabs = new List<GameObject>(8);
            var config = Resources.Load<CityStreetscapeConfig>(StreetscapeConfigResource);
            if (config != null && config.parkedCarPrefabs != null) AddPrefabs(prefabs, config.parkedCarPrefabs);

            var catalog = Resources.Load<TrafficVehicleCatalog>(TrafficVehicleCatalog.ResourcesPath);
            if (catalog != null && catalog.PoliceCarPrefab != null) AddPrefab(prefabs, catalog.PoliceCarPrefab);

            var count = prefabs.Count;
            _restorePrefabs = prefabs.ToArray();
            _restorePrefabKeys = new string[count];
            _restorePrefabModels = new string[count];
            _knownModelKeys = new HashSet<string>(StringComparer.Ordinal);

            for (var i = 0; i < count; i++)
            {
                var prefab = _restorePrefabs[i];
                _restorePrefabKeys[i] = prefab.name;
                _restorePrefabModels[i] = VehicleBounds.ResolveModelName(prefab.transform);
                _knownModelKeys.Add(prefab.name);
                if (!string.IsNullOrEmpty(_restorePrefabModels[i])) _knownModelKeys.Add(_restorePrefabModels[i]);
            }
        }

        private static void AddPrefabs(List<GameObject> prefabs, GameObject[] source)
        {
            for (var i = 0; i < source.Length; i++) AddPrefab(prefabs, source[i]);
        }

        private static void AddPrefab(List<GameObject> prefabs, GameObject prefab)
        {
            if (prefab == null || prefabs.Contains(prefab)) return;
            prefabs.Add(prefab);
        }

        private bool TryGetRestorePrefab(string modelKey, out GameObject prefab)
        {
            prefab = null;
            if (string.IsNullOrEmpty(modelKey) || _restorePrefabs == null) return false;

            for (var i = 0; i < _restorePrefabs.Length; i++)
            {
                if (!string.Equals(_restorePrefabKeys[i], modelKey, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(_restorePrefabModels[i], modelKey, StringComparison.OrdinalIgnoreCase))
                    continue;

                prefab = _restorePrefabs[i];
                return prefab != null;
            }

            return false;
        }
    }
}
