// C4 station light bridge. Core decides when a station is lit (StationLitTracker); this host is the only
// place that calls PerceptionService.RegisterPointLight/UnregisterPointLight, and only on a transition.
// Base Building's StructurePointLight already lights some built pieces, so a piece that owns one is left
// alone. Our ids are negative, Base Building's are GetInstanceID() (positive), so the two cannot collide.
// Per frame it does one float compare; the transition work is O(lit stations) with reused buffers.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Crafting;
using Zombera.Gameplay;
using Zombera.Inventory.Crafting;
using Zombera.World.Building;

namespace Zombera.World.Crafting
{
    [DisallowMultipleComponent]
    public sealed class StationLightAdapter : MonoBehaviour
    {
        private const float LightRadiusMeters = 6f;
        private const float LightIntensity01 = 0.7f;
        private const float LightHeightOffsetMeters = 0.5f;

        private readonly StationLitTracker _tracker = new StationLitTracker();
        private readonly List<StationLitChange> _changes = new List<StationLitChange>(4);
        private readonly HashSet<string> _ourLights = new HashSet<string>(StringComparer.Ordinal);

        private CraftingWorld _world;
        private float _nextCheckAt = float.PositiveInfinity;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (FindFirstObjectByType<StationLightAdapter>() != null)
            {
                return;
            }

            var host = new GameObject("[CraftingStationLights]");
            DontDestroyOnLoad(host);
            host.AddComponent<StationLightAdapter>();
        }

        private void OnEnable()
        {
            CraftingService.WorldBound += OnWorldBound;
            StationSites.Removed += OnStationRemoved;

            var service = CraftingService.Existing;
            if (service != null && service.World != null)
            {
                OnWorldBound(service.World);
            }
        }

        private void OnDisable()
        {
            CraftingService.WorldBound -= OnWorldBound;
            StationSites.Removed -= OnStationRemoved;
            UnbindWorld();
            TurnEverythingOff();
            _tracker.Clear();
        }

        private void OnWorldBound(CraftingWorld world)
        {
            if (world == null || ReferenceEquals(world, _world))
            {
                return;
            }

            UnbindWorld();
            _tracker.Clear();
            TurnEverythingOff();

            _world = world;
            world.CraftHandler.StationWorked += OnStationWorked;
            world.CookHandler.StationWorked += OnStationWorked;
        }

        private void OnStationWorked(string stationId)
        {
            if (_world == null || string.IsNullOrEmpty(stationId))
            {
                return;
            }

            StationInfo station;
            if (!_world.Stations.TryGet(stationId, out station) ||
                !StationTypes.CanBeLit(station.TypeId) ||
                HasBaseBuildingLight(stationId))
            {
                return;
            }

            if (_tracker.NoteWork(stationId, station.TypeId, Time.time))
            {
                RegisterLight(stationId, station);
            }

            ArmNextCheck();
        }

        private void OnStationRemoved(string stationId)
        {
            if (_tracker.Unregister(stationId))
            {
                UnregisterLight(stationId);
            }

            ArmNextCheck();
        }

        private void Update()
        {
            if (Time.time < _nextCheckAt)
            {
                return;
            }

            var changed = _tracker.Expire(Time.time, _changes);
            for (var i = 0; i < changed; i++)
            {
                UnregisterLight(_changes[i].StationId);
            }

            ArmNextCheck();
        }

        private void RegisterLight(string stationId, in StationInfo station)
        {
            var service = PerceptionService.Instance;
            if (service == null)
            {
                return;
            }

            var position = new Vector3(
                station.Position.X,
                station.Position.Y,
                station.Position.Z) + Vector3.up * LightHeightOffsetMeters;
            service.RegisterPointLight(
                StationLitTracker.LightIdFor(stationId),
                position,
                LightRadiusMeters,
                LightIntensity01);
            _ourLights.Add(stationId);
        }

        private void UnregisterLight(string stationId)
        {
            if (!_ourLights.Remove(stationId))
            {
                return;
            }

            var service = PerceptionService.Instance;
            if (service != null)
            {
                service.UnregisterPointLight(StationLitTracker.LightIdFor(stationId));
            }
        }

        /// <summary>Base Building owns a light on this piece, so this bridge must not add a second one.</summary>
        private static bool HasBaseBuildingLight(string stationId)
        {
            GameObject root;
            return StationSites.TryGet(stationId, out root) &&
                   root.GetComponentInChildren<StructurePointLight>(true) != null;
        }

        private void ArmNextCheck()
        {
            _nextCheckAt = _tracker.NextExpiryAt;
        }

        private void UnbindWorld()
        {
            if (_world == null)
            {
                return;
            }

            _world.CraftHandler.StationWorked -= OnStationWorked;
            _world.CookHandler.StationWorked -= OnStationWorked;
            _world = null;
        }

        private void TurnEverythingOff()
        {
            if (_ourLights.Count == 0)
            {
                return;
            }

            var service = PerceptionService.Instance;
            if (service != null)
            {
                foreach (var stationId in _ourLights)
                {
                    service.UnregisterPointLight(StationLitTracker.LightIdFor(stationId));
                }
            }

            _ourLights.Clear();
            _nextCheckAt = float.PositiveInfinity;
        }
    }
}
