// Scene-reference resolution and world-session rebinding (camera, input, tile catalog). Header: PlayerPlacementHost.cs.
using UnityEngine;
using Zombera.Core;
using Zombera.Systems;
using Zombera.World.Building.Streaming;

namespace Zombera.World.Placement
{
    public sealed partial class PlayerPlacementHost
    {
        private GameState _observedState;
        private bool _hasObservedState;
        private float _nextCameraLookupTime;
        private float _nextInputLookupTime;
        private float _nextCatalogLookupTime;

        private void ResolveReferences()
        {
            TryAdoptActivePlayerInput();

            if (_worldTileCatalog == null)
            {
                _worldTileCatalog = StructureStreamResolver.FindPreferredCatalog();
                _nextCatalogLookupTime = Time.unscaledTime + ReferenceRetrySeconds;
            }

            if (_worldCamera == null)
            {
                _worldCamera = Camera.main;
                _nextCameraLookupTime = Time.unscaledTime + ReferenceRetrySeconds;
            }
        }

        /// <summary>
        /// Adopts a live input controller. Retried on a 1 s throttle because this host may awake before the
        /// player prefab does; it walks the controller's own static list, never the scene.
        /// </summary>
        private void EnsurePlayerInput()
        {
            if (_playerInput != null || Time.unscaledTime < _nextInputLookupTime)
            {
                return;
            }

            _nextInputLookupTime = Time.unscaledTime + ReferenceRetrySeconds;
            TryAdoptActivePlayerInput();
        }

        private void TryAdoptActivePlayerInput()
        {
            if (_playerInput != null)
            {
                return;
            }

            var instances = PlayerInputController.ActiveInstances;
            for (var i = 0; i < instances.Count; i++)
            {
                if (instances[i] != null)
                {
                    _playerInput = instances[i];
                    return;
                }
            }
        }

        private UnityPlacementWorldSettings BuildWorldSettings() =>
            new UnityPlacementWorldSettings(
                _blockingMask,
                _overlapLiftMeters,
                _defaultOverlapHeightMeters,
                _navMeshSampleRadiusMeters,
                _navMeshMaxDistanceMeters,
                _entranceBlockRadiusMeters);

        /// <summary>Re-subscribes on every world-state edge: a new session resets HouseRegistry's static events.</summary>
        private void ObserveWorldState()
        {
            var state = GameManager.Instance.CurrentState;
            if (_hasObservedState && state == _observedState)
            {
                return;
            }

            _hasObservedState = true;
            _observedState = state;
            _placementWorld.AttachOccupancyTracking();
            _placementWorld.InvalidateTerrain();
        }

        private void EnsureWorldCamera()
        {
            if (_worldCamera != null || Time.unscaledTime < _nextCameraLookupTime)
            {
                return;
            }

            _nextCameraLookupTime = Time.unscaledTime + ReferenceRetrySeconds;
            _worldCamera = Camera.main;
        }

        /// <summary>
        ///     Re-resolves the tile catalog when the one adopted in Awake turned out to be the empty duplicate.
        ///     World carries two catalogs, so the first one found is not necessarily the live one. Throttled,
        ///     and it stops as soon as a configured catalog with tiles answers.
        /// </summary>
        private void EnsureWorldTileCatalog()
        {
            if (_worldTileCatalog != null &&
                StructureStreamResolver.HasConfiguredSession(_worldTileCatalog) &&
                _worldTileCatalog.Count > 0)
            {
                return;
            }

            if (Time.unscaledTime < _nextCatalogLookupTime)
            {
                return;
            }

            _nextCatalogLookupTime = Time.unscaledTime + ReferenceRetrySeconds;
            var candidate = StructureStreamResolver.FindPreferredCatalog();
            if (candidate == null || ReferenceEquals(candidate, _worldTileCatalog))
            {
                return;
            }

            _worldTileCatalog = candidate;
            _placementWorld?.DetachOccupancyTracking();
            _placementWorld = new UnityPlacementWorld(candidate, BuildWorldSettings());
            _placementWorld.AttachOccupancyTracking();
            _placementWorld.InvalidateTerrain();
        }
    }
}
