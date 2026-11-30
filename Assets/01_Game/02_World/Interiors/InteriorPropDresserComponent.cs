// Runtime building interior dresser & NPC interaction socket publisher.
// Resolves canonical Track D prop bindings (Resources/Interiors/interior-prop-bindings.json)
// into local/world prop layouts and registers typed NPC interaction sockets into
// InteriorInteractionSocketRegistry while honouring World vs Menu GameState gating.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Core;
using Zombera.Interiors;

namespace Zombera.World.Interiors
{
    [DisallowMultipleComponent]
    public sealed class InteriorPropDresserComponent : MonoBehaviour
    {
        [SerializeField] private string _buildingId;
        [SerializeField] private int _floorFilter = -1;
        [SerializeField] private float _storeyHeight = 3f;
        [SerializeField] private bool _autoRegisterOnEnable = true;
        [SerializeField] private bool _overrideLayoutCenter;
        [SerializeField] private Vector2 _layoutCenterOverrideXZ;

        private readonly List<InteriorResolvedProp> _resolvedProps = new(64);
        private readonly List<InteriorInteractionSocket> _registeredSockets = new(8);
        private int _registrationKey;
        private int _fallbackKey;
        private int _houseId;
        private bool _isRegistered;

        private static int _nextFallbackKey;
        private static readonly HashSet<string> LoggedMissingArchetypes = new(StringComparer.OrdinalIgnoreCase);

        public string BuildingId => _buildingId;
        public int FloorFilter => _floorFilter;
        public float StoreyHeight => _storeyHeight;
        public bool IsRegistered => _isRegistered;
        public IReadOnlyList<InteriorResolvedProp> ResolvedProps => _resolvedProps;
        public IReadOnlyList<InteriorInteractionSocket> RegisteredSockets => _registeredSockets;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState() => LoggedMissingArchetypes.Clear();

        private void OnEnable()
        {
            if (!_autoRegisterOnEnable || !IsWorldStateAllowed()) return;
            RefreshBindings();
        }

        private void OnDisable() => UnregisterBindings();

        private void OnDestroy() => UnregisterBindings();

        public void Configure(
            string buildingId,
            int floorFilter = -1,
            float storeyHeight = 3f,
            int houseId = 0)
        {
            _buildingId = buildingId ?? string.Empty;
            _floorFilter = floorFilter;
            _storeyHeight = storeyHeight > 0.5f ? storeyHeight : 3f;
            _houseId = houseId;

            if (isActiveAndEnabled && IsWorldStateAllowed())
                RefreshBindings();
        }

        /// <summary>
        /// Idempotent runtime wiring for streamed storey chunks (called from HouseInteriorViewService).
        /// Skips component addition when no canonical blueprint matches, and logs once per archetype.
        /// </summary>
        public static InteriorPropDresserComponent EnsureOn(
            GameObject target,
            string archetypeKey,
            int floorFilter,
            int houseId,
            float storeyHeight = 3f)
        {
            if (target == null || string.IsNullOrWhiteSpace(archetypeKey) || !IsWorldStateAllowed())
                return null;

            var existing = target.GetComponent<InteriorPropDresserComponent>();
            if (existing != null)
            {
                if (existing.MatchesConfiguration(archetypeKey, floorFilter, houseId) && existing._isRegistered)
                    return existing;

                existing.Configure(
                    string.IsNullOrEmpty(existing._buildingId) ? archetypeKey : existing._buildingId,
                    floorFilter,
                    storeyHeight,
                    houseId);
                return existing;
            }

            if (!InteriorPropBindingsCatalog.Default.TryResolveBlueprint(archetypeKey, out var blueprint))
            {
                LogMissingArchetypeOnce(archetypeKey);
                return null;
            }

            var dresser = target.AddComponent<InteriorPropDresserComponent>();
            dresser.Configure(blueprint.BuildingId, floorFilter, storeyHeight, houseId);
            return dresser;
        }

        public bool RefreshBindings()
        {
            UnregisterBindings();
            _resolvedProps.Clear();
            _registeredSockets.Clear();

            if (!IsWorldStateAllowed() || string.IsNullOrWhiteSpace(_buildingId))
                return false;

            var catalog = InteriorPropBindingsCatalog.Default;
            if (!catalog.TryResolveBlueprint(_buildingId, out var blueprint))
            {
                LogMissingArchetypeOnce(_buildingId);
                return false;
            }

            if (!InteriorCanonicalRoomLayouts.TryGet(blueprint.BuildingId, out var layout))
                return false;

            var center = _overrideLayoutCenter ? _layoutCenterOverrideXZ : layout.LayoutCenterXZ;
            var storeyH = _storeyHeight > 0.5f ? _storeyHeight : layout.DefaultStoreyHeight;
            _registrationKey = ComputeRegistrationKey();

            InteriorLayoutResolver.ResolveBuilding(
                catalog,
                blueprint,
                transform.localToWorldMatrix,
                layout.RoomRects,
                storeyH,
                _registrationKey,
                _resolvedProps,
                _registeredSockets,
                center,
                _floorFilter);

            InteriorInteractionSocketRegistry.RegisterBuilding(_registrationKey, _registeredSockets);
            _isRegistered = true;
            return true;
        }

        public void UnregisterBindings()
        {
            if (!_isRegistered) return;
            InteriorInteractionSocketRegistry.UnregisterBuilding(_registrationKey);
            _isRegistered = false;
        }

        private bool MatchesConfiguration(string archetypeKey, int floorFilter, int houseId)
        {
            if (_floorFilter != floorFilter || _houseId != houseId) return false;
            return string.Equals(_buildingId, archetypeKey, StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty(_buildingId);
        }

        private int ComputeRegistrationKey()
        {
            if (_houseId == 0)
            {
                if (_fallbackKey == 0)
                    _fallbackKey = System.Threading.Interlocked.Decrement(ref _nextFallbackKey);
                return _fallbackKey;
            }

            var floorTag = _floorFilter < 0 ? 15 : (_floorFilter & 15);
            return (_houseId * 31) ^ (floorTag + 1);
        }

        private static bool IsWorldStateAllowed()
        {
            if (!Application.isPlaying) return true;
            if (!GameManager.HasInstance) return false;
            var state = GameManager.Instance.CurrentState;
            return state == GameState.LoadingWorld
                || state == GameState.Playing
                || state == GameState.Paused;
        }

        private static void LogMissingArchetypeOnce(string archetypeKey)
        {
            if (!LoggedMissingArchetypes.Add(archetypeKey)) return;
            Debug.Log("[InteriorPropDresserComponent] No canonical Track D blueprint matched archetype '" + archetypeKey + "'.");
        }
    }
}
