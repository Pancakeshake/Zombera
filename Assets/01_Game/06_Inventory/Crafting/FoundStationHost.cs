// C4 found stations: one host baked (by FoundStationRegistrar) onto a house prop whose prefab name
// matches FoundStationTable. Registers with the persistent crafting StationRegistry in OnEnable and
// unregisters in OnDisable, so house prop pooling (SetActive) and chunk unload are the whole lifecycle.
// No per-frame work; edit mode and a missing service are both no-ops.
using UnityEngine;
using Zombera.Crafting;
using Zombera.Interiors;
using Zombera.Inventory.Crafting;

namespace Zombera.Gameplay
{
    [DisallowMultipleComponent]
    public sealed class FoundStationHost : MonoBehaviour
    {
        private static bool _loggedMissingService;

        [SerializeField] private string _stationTypeId = string.Empty;
        [SerializeField] private int _tier = 1;
        [Tooltip("Baked fallback only. At runtime the parent house's stable save key wins when it is available.")]
        [SerializeField] private string _houseKey = string.Empty;
        [SerializeField] private int _propIndex;

        private string _registeredId;
        private StationRegistry _registeredWith;
        private bool _waitingForService;

        /// <summary>Baked identity for the registrar; idempotent and safe to call on a prefab in edit mode.</summary>
        public void Configure(string stationTypeId, int tier, string houseKey, int propIndex)
        {
            _stationTypeId = stationTypeId ?? string.Empty;
            _tier = tier < 1 ? 1 : tier;
            _houseKey = houseKey ?? string.Empty;
            _propIndex = propIndex < 0 ? 0 : propIndex;

            if (!Application.isPlaying || !isActiveAndEnabled)
            {
                return;
            }

            Unregister();
            Register();
        }

        private void OnEnable()
        {
            if (Application.isPlaying)
            {
                Register();
            }
        }

        private void OnDisable()
        {
            StopWaitingForService();
            Unregister();
        }

        private void Register()
        {
            if (!Application.isPlaying || !CanRegister())
            {
                return;
            }

            var service = CraftingService.Existing;
            if (service == null)
            {
                WaitForService();
                return;
            }

            var stationId = StationRegistry.FoundStationId(ResolveHouseKey(), _propIndex);
            var registry = service.Stations;
            var tier = Mathf.Clamp(_tier, 1, Mathf.Max(1, StationTypes.MaxTier(_stationTypeId)));
            var position = transform.position;
            registry.Register(
                stationId,
                _stationTypeId,
                tier,
                new System.Numerics.Vector3(position.x, position.y, position.z),
                null);
            StationSites.Set(stationId, gameObject);
            _registeredId = stationId;
            _registeredWith = registry;
        }

        private void Unregister()
        {
            if (_registeredWith != null && !string.IsNullOrEmpty(_registeredId))
            {
                _registeredWith.Unregister(_registeredId);
            }

            if (!string.IsNullOrEmpty(_registeredId))
            {
                StationSites.Remove(_registeredId);
            }

            _registeredId = null;
            _registeredWith = null;
        }

        private bool CanRegister()
        {
            return !string.IsNullOrEmpty(_stationTypeId) &&
                   !string.Equals(_stationTypeId, StationTypes.None, System.StringComparison.Ordinal) &&
                   StationTypes.IsKnown(_stationTypeId);
        }

        /// <summary>
        ///     Live houses get their stable key from the registry; the serialized key is only a fallback for a
        ///     prop outside a registered house (an un-baked archetype prefab or a test scene).
        /// </summary>
        private string ResolveHouseKey()
        {
            if (HouseRegistry.TryGetHouseAt(transform.position, out var house))
            {
                var liveKey = HouseRegistry.GetHouseSaveKey(house.Id);
                if (!string.IsNullOrEmpty(liveKey))
                {
                    return liveKey;
                }
            }

            return _houseKey ?? string.Empty;
        }

        private void WaitForService()
        {
            if (_waitingForService)
            {
                return;
            }

            _waitingForService = true;
            CraftingService.Ready += OnServiceReady;
            if (_loggedMissingService)
            {
                return;
            }

            _loggedMissingService = true;
            Debug.LogWarning(
                "[FoundStationHost] no CraftingService yet; found stations wait for the persistent host.",
                this);
        }

        private void StopWaitingForService()
        {
            if (!_waitingForService)
            {
                return;
            }

            _waitingForService = false;
            CraftingService.Ready -= OnServiceReady;
        }

        private void OnServiceReady(CraftingService service)
        {
            StopWaitingForService();
            if (this != null && isActiveAndEnabled)
            {
                Register();
            }
        }
    }
}
