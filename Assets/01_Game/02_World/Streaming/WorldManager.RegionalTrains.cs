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
    // Owns railway vehicles for the active World Builder session.
    public partial class WorldManager
    {
        private readonly List<RegionalTrainVehicle> _regionalTrains = new();
        private IReadOnlyList<RegionalRailService> _regionalTrainServices;
        private double _regionalTrainMinute = -1d;

        private void TickRegionalTrains()
        {
            var world = WorldGenerationBackend as WorldBuilderService;
            var services = world != null && !world.IsGenerating ? world.Artifacts.RegionalRailServices : null;
            if (!ReferenceEquals(services, _regionalTrainServices))
            {
                ClearRegionalTrains();
                if (services != null)
                    foreach (var service in services)
                        if (service.HasPhysicalVehicle)
                            _regionalTrains.Add(new RegionalTrainVehicle(world, service, transform));
                _regionalTrainServices = services;
            }
            if (_regionalTrains.Count == 0 || !GameEnvironment.HasClock)
                return;
            _regionalTrainMinute = GameEnvironment.DayNumber * 1440d + GameEnvironment.Hour * 60d;
            foreach (var train in _regionalTrains)
                train.Tick(_regionalTrainMinute);
        }

        private void ClearRegionalTrains()
        {
            foreach (var train in _regionalTrains)
                train.Dispose();
            _regionalTrains.Clear();
            _regionalTrainServices = null;
            _regionalTrainMinute = -1d;
        }

        internal bool TryInteractRegionalTrain(Unit actor, out string status)
        {
            status = null;
            if (actor == null || !actor.IsAlive || GameManager.Instance?.CurrentState != GameState.Playing)
                return false;
            foreach (var train in _regionalTrains)
                if (train.HasPassenger(actor))
                    return train.TryDisembark(actor, out status);
            if (VehicleOccupancy.IsSeated(actor) || MountOccupancy.IsRiding(actor))
                return false;
            return TryBoardRegionalTrain(actor, out status);
        }

        private bool TryBoardRegionalTrain(Unit actor, out string status)
        {
            string failure = null;
            foreach (var train in _regionalTrains)
            {
                if (!train.TryBoard(actor, out status))
                    continue;
                if (train.HasPassenger(actor))
                    return true;
                failure = status;
            }
            status = failure;
            return failure != null || TryGetNextRegionalTrain(actor.transform.position, out status);
        }

        private bool TryGetNextRegionalTrain(Vector3 actor, out string status)
        {
            status = null;
            if (_regionalTrainMinute < 0d || _regionalTrainMinute >= int.MaxValue)
                return false;
            var ready = (int)Math.Ceiling(_regionalTrainMinute);
            var next = int.MaxValue;
            string destination = null;
            foreach (var train in _regionalTrains)
            {
                if (!train.TryGetNextDeparture(actor, ready, out var departure, out var name) || departure >= next)
                    continue;
                next = departure;
                destination = name;
            }
            if (next == int.MaxValue)
                return false;
            status = $"Next train to {destination} departs at {next / 60 % 24:00}:{next % 60:00}.";
            return true;
        }

        internal bool TryGetTrainSafeSavePosition(Unit actor, out Vector3 position)
        {
            foreach (var train in _regionalTrains)
                if (train.TryGetSavePosition(actor, out position))
                    return true;
            position = default;
            return false;
        }
    }
}
