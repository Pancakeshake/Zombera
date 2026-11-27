using System;
using System.Collections.Generic;
using System.Globalization;
using Zombera.World.CityPipeline.WorldBuilder.Simulation;

namespace Zombera.World.CityPipeline.WorldBuilder.State
{
    // Snapshots only the access restrictions needed by the regional routing graph.
    public sealed partial class WorldStateManager
    {
        internal RegionalLayoutState RegionalLayout => _state?.regionalLayout;

        public IReadOnlyCollection<ulong> CopyClosedRegionalAccess()
        {
            var result = new HashSet<ulong>();
            if (_state?.tiles == null)
                return result;
            foreach (var tile in _state.tiles)
                foreach (var poi in tile.pois)
                    if (!RegionalWorldSimulation.CanUseAccess(poi) && TryReadRegionalId(poi?.sourceId, out var id))
                        result.Add(id);
            return result;
        }

        internal Dictionary<ulong, string> CopyRegionalBusStopNames()
        {
            var result = new Dictionary<ulong, string>();
            if (_state?.tiles == null)
                return result;
            foreach (var tile in _state.tiles)
                foreach (var poi in tile.pois)
                    if (poi != null && poi.archetypeId is "BusStop" or "UrbanBusStop" &&
                        !string.IsNullOrWhiteSpace(poi.mapMarkerId) && TryReadRegionalId(poi.sourceId, out var id))
                        result[id] = poi.mapMarkerId;
            return result;
        }

        internal static bool TryReadRegionalId(string source, out ulong id)
        {
            id = 0;
            var separator = source?.LastIndexOf(':') ?? -1;
            return separator >= 0 && ulong.TryParse(source.AsSpan(separator + 1), NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out id);
        }
    }
}
