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
    // Owns the passenger launches for the active World Builder session.
    public partial class WorldManager
    {
        private readonly List<RegionalFerryBoat> _regionalBoats = new();
        private IReadOnlyList<RegionalFerryService> _regionalBoatServices;
        private double _regionalBoatMinute = -1;

        private void TickRegionalBoats()
        {
            var world = WorldGenerationBackend as WorldBuilderService;
            var services = world != null && !world.IsGenerating ? world.Artifacts.RegionalFerries : null;
            if (!ReferenceEquals(services, _regionalBoatServices))
            {
                ClearRegionalBoats();
                if (services != null)
                    SpawnRegionalBoats(world, services);
                _regionalBoatServices = services;
            }
            if (_regionalBoats.Count == 0 || !GameEnvironment.HasClock)
                return;
            var minute = GameEnvironment.DayNumber * 1440d + GameEnvironment.Hour * 60d;
            if (_regionalBoatMinute == minute)
                return;
            _regionalBoatMinute = minute;
            foreach (var boat in _regionalBoats)
                boat.Tick(minute);
        }

        private void SpawnRegionalBoats(WorldBuilderService world, IReadOnlyList<RegionalFerryService> services)
        {
            var docks = new Dictionary<ulong, RegionalFerryDock>();
            foreach (var site in world.Artifacts.RegionalSites)
                if (RegionalFerryBoatLayout.TryGetDock(site, out var dock))
                    docks.Add(dock.Id, dock);
            foreach (var service in services)
            {
                if (!docks.TryGetValue(service.FromLandingId, out var from) ||
                    !docks.TryGetValue(service.ToLandingId, out var to))
                    continue;
                _regionalBoats.Add(new RegionalFerryBoat(world, service, from, to, transform));
            }
        }

        private void ClearRegionalBoats()
        {
            foreach (var boat in _regionalBoats)
                boat.Dispose();
            _regionalBoats.Clear();
            _regionalBoatServices = null;
            _regionalBoatMinute = -1;
        }

        internal bool TryInteractRegionalBoat(Unit actor, out string status)
        {
            status = null;
            if (actor == null || !actor.IsAlive || GameManager.Instance?.CurrentState != GameState.Playing)
                return false;
            foreach (var boat in _regionalBoats)
                if (boat.HasPassenger(actor))
                    return boat.TryDisembark(actor, out status);

            if (VehicleOccupancy.IsSeated(actor) || MountOccupancy.IsRiding(actor))
                return false;
            foreach (var boat in _regionalBoats)
                if (boat.TryBoard(actor, out status))
                    return true;

            return false;
        }

        internal bool TryGetFerrySafeSavePosition(Unit actor, out Vector3 position)
        {
            foreach (var boat in _regionalBoats)
                if (boat.TryGetPassengerShore(actor, out position))
                    return true;
            position = default;
            return false;
        }
    }
}
