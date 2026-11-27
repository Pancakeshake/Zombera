using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.Riding;
using Zombera.Characters.Vehicles;
using Zombera.Core;
using Zombera.Core.Environment;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World
{
    // Owns the buses for the active World Builder session.
    public partial class WorldManager
    {
        private readonly List<RegionalBusVehicle> _regionalBuses = new();
        private IReadOnlyList<RegionalBusService> _regionalBusServices;
        private double _regionalBusMinute = -1d;

        private void TickRegionalBuses()
        {
            var world = WorldGenerationBackend as WorldBuilderService;
            var services = world != null && !world.IsGenerating ? world.Artifacts.RegionalBuses : null;
            if (!ReferenceEquals(services, _regionalBusServices))
            {
                ClearRegionalBuses();
                if (services != null)
                    SpawnRegionalBuses(world, services);
                _regionalBusServices = services;
            }
            if (_regionalBuses.Count == 0 || !GameEnvironment.HasClock)
                return;
            var minute = GameEnvironment.DayNumber * 1440d + GameEnvironment.Hour * 60d;
            if (_regionalBusMinute == minute)
                return;
            _regionalBusMinute = minute;
            foreach (var bus in _regionalBuses)
                bus.Tick(minute);
        }

        private void SpawnRegionalBuses(WorldBuilderService world, IReadOnlyList<RegionalBusService> services)
        {
            var stops = new Dictionary<ulong, RegionalSite>();
            foreach (var site in world.Artifacts.RegionalSites)
                if (RegionalBusVehicleLayout.IsBusStop(site.Kind))
                    stops[site.Id] = site;
            var names = world.CopyRegionalBusStopNames();
            var surface = new RegionalBusRoadSurface(world);
            foreach (var service in services)
                if (service.HasPhysicalVehicle && stops.TryGetValue(service.FromStopId, out var from) &&
                    stops.TryGetValue(service.ToStopId, out var to))
                    _regionalBuses.Add(new RegionalBusVehicle(surface, service, from, to,
                        BusStopName(from, names), BusStopName(to, names), transform));
        }

        private static string BusStopName(RegionalSite site, IReadOnlyDictionary<ulong, string> names)
        {
            if (site.Parts.Count > 0 && !string.IsNullOrWhiteSpace(site.Parts[0].Name))
                return site.Parts[0].Name.Replace('_', ' ');
            if (names != null && names.TryGetValue(site.Id, out var saved))
                return saved.Replace('_', ' ');
            return "the next stop";
        }

        private void ClearRegionalBuses()
        {
            foreach (var bus in _regionalBuses)
                bus.Dispose();
            _regionalBuses.Clear();
            _regionalBusServices = null;
            _regionalBusMinute = -1d;
        }

        internal bool TryInteractRegionalBus(Unit actor, out string status)
        {
            status = null;
            if (actor == null || !actor.IsAlive || GameManager.Instance?.CurrentState != GameState.Playing)
                return false;
            foreach (var bus in _regionalBuses)
                if (bus.HasPassenger(actor))
                    return bus.TryDisembark(actor, out status);
            if (VehicleOccupancy.IsSeated(actor) || MountOccupancy.IsRiding(actor))
                return false;
            return TryBoardRegionalBus(actor, out status);
        }

        private bool TryBoardRegionalBus(Unit actor, out string status)
        {
            string failure = null;
            foreach (var bus in _regionalBuses)
            {
                if (bus.TryBoard(actor, out status))
                {
                    if (bus.HasPassenger(actor))
                        return true;
                    failure = status;
                }
            }
            status = failure;
            return failure != null || TryGetNextRegionalBus(actor.transform.position, out status);
        }

        private bool TryGetNextRegionalBus(Vector3 actor, out string status)
        {
            status = null;
            if (_regionalBusMinute < 0d)
                return false;
            var ready = (int)Math.Ceiling(_regionalBusMinute);
            var next = int.MaxValue;
            string destination = null;
            foreach (var bus in _regionalBuses)
                if (bus.TryGetNextDeparture(actor, ready, out var departure, out var name) && departure < next)
                {
                    next = departure;
                    destination = name;
                }
            if (next == int.MaxValue)
                return false;
            status = $"Next bus to {destination} departs at {next / 60 % 24:00}:{next % 60:00}.";
            return true;
        }

        internal bool TryGetBusSafeSavePosition(Unit actor, out Vector3 position)
        {
            foreach (var bus in _regionalBuses)
                if (bus.TryGetSavePosition(actor, out position))
                    return true;
            position = default;
            return false;
        }
    }
}
