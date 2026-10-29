using UnityEngine;

namespace Zombera.World.Traffic
{
    // The prefab-index half of directed (police/armed-response) cars: loading the directed vehicle catalog,
    // giving the police prefab its own index past the ambient range, and resolving the Sedan stand-in.
    public sealed partial class TrafficSystem
    {
        /// <summary>How many pooled prefabs may be drawn as ambient traffic (the parked-car list only).</summary>
        private int _ambientPrefabCount;

        /// <summary>Index of the catalog's police prefab, or -1 when the catalog has none.</summary>
        private int _policePrefabIndex = -1;

        /// <summary>Cached Sedan stand-in index within the ambient range, or -1 before it is resolved.</summary>
        private int _sedanStandInPrefabIndex = -1;

        private bool _loggedMissingPoliceCatalog;

        /// <summary>
        ///     Loads the directed-vehicle catalog once and APPENDS its police prefab just past the ambient
        ///     range. <see cref="BuildSimulationSettings" /> passes the ambient count as the simulation's
        ///     PrefabCount, so the police index is outside the only range ambient spawning can draw from.
        ///     The parked-car config is untouched: the police car is never ambient or parked traffic.
        /// </summary>
        private void LoadPolicePrefabFromCatalog()
        {
            _ambientPrefabCount = _prefabs.Length;

            var catalog = Resources.Load<TrafficVehicleCatalog>(TrafficVehicleCatalog.ResourcesPath)
                          ?? Resources.Load<TrafficVehicleCatalog>("TrafficVehicleCatalog");
            var police = catalog != null ? catalog.PoliceCarPrefab : null;
            if (police == null)
            {
                _policePrefabIndex = -1;
                LogMissingPoliceCatalog();
                return;
            }

            var grown = new GameObject[_prefabs.Length + 1];
            System.Array.Copy(_prefabs, grown, _prefabs.Length);
            grown[_prefabs.Length] = police;
            _prefabs = grown;
            _policePrefabIndex = _ambientPrefabCount;
        }

        private void LogMissingPoliceCatalog()
        {
            if (_loggedMissingPoliceCatalog) return;
            _loggedMissingPoliceCatalog = true;
            Debug.LogWarning(
                "[TrafficSystem] No police prefab in World/TrafficVehicleCatalog - directed Police keeps the " +
                "tinted Sedan stand-in.", this);
        }

        /// <summary>
        ///     Resolves the Sedan stand-in within the AMBIENT range only, so the appended police prefab can
        ///     never be mistaken for it. Returns -1 when there is no ambient prefab to stand in.
        /// </summary>
        private int ResolveSedanStandInIndex()
        {
            if (_ambientPrefabCount <= 0) return -1;
            if (_sedanStandInPrefabIndex >= 0 && _sedanStandInPrefabIndex < _ambientPrefabCount)
                return _sedanStandInPrefabIndex;

            for (var i = 0; i < _ambientPrefabCount; i++)
            {
                if (_prefabs[i] == null) continue;
                if (_prefabs[i].name.IndexOf("Sedan", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                _sedanStandInPrefabIndex = i;
                return i;
            }

            _sedanStandInPrefabIndex = 0;
            return 0;
        }
    }
}
