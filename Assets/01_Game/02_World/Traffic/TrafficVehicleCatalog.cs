using UnityEngine;

namespace Zombera.World.Traffic
{
    /// <summary>
    ///     The directed-only vehicle prefabs the traffic system may use but ambient spawning must never pick.
    ///     Lives at <c>Assets/Resources/World/TrafficVehicleCatalog.asset</c> and is loaded the same way
    ///     <see cref="Zombera.World.Roads.CityStreetscapeConfig" /> is - by Resources path, once, at start-up.
    /// </summary>
    /// <remarks>
    ///     A separate asset from the streetscape config on purpose. <c>parkedCarPrefabs</c> is BOTH the ambient
    ///     pool and the parked-car placer's list, so putting the police car in it would make it spawn as ordinary
    ///     traffic. Keeping it here lets the simulation's ambient range stay exactly the parked-car list while
    ///     the police car gets its own prefab index and pool key (see <see cref="TrafficPrefabPolicy" />).
    /// </remarks>
    [CreateAssetMenu(menuName = "Zombera/World/Traffic Vehicle Catalog", fileName = "TrafficVehicleCatalog")]
    public sealed class TrafficVehicleCatalog : ScriptableObject
    {
        /// <summary>Resources-relative path the runtime loads once.</summary>
        public const string ResourcesPath = "World/TrafficVehicleCatalog";

        [SerializeField, Tooltip("Police car handed to directed Police requests. Ambient traffic never uses it.")]
        private GameObject _policeCarPrefab;

        /// <summary>The police prefab, or null when the slot has not built one yet.</summary>
        public GameObject PoliceCarPrefab => _policeCarPrefab;

        /// <summary>True when a police prefab is assigned; false keeps the Sedan-plus-tint stand-in.</summary>
        public bool HasPoliceCarPrefab => _policeCarPrefab != null;

        /// <summary>Editor-builder hook: sets the police prefab before the asset is saved.</summary>
        public void SetPoliceCarPrefab(GameObject prefab)
        {
            _policeCarPrefab = prefab;
        }
    }
}
