using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Reconstructs older regional timetables from saved paved roads and shelter frontages.
    public sealed partial class RegionalJourneyPlanner
    {
        private readonly Dictionary<ulong, int> _legacyBusFrontages = new();

        private void RestoreLegacyBusServices(List<RegionalBusService> services)
        {
            if (_legacyBusFrontages.Count < 2)
                return;
            var stops = new List<ulong>(_legacyBusFrontages.Keys);
            stops.Sort();
            var candidates = new List<(int From, int To, float Length)>();
            var groups = new int[stops.Count];
            for (var i = 0; i < stops.Count; i++)
            {
                groups[i] = i;
                AddLegacyBusCandidates(i, stops, candidates);
            }
            candidates.Sort((a, b) => (a.Length, a.From, a.To).CompareTo((b.Length, b.From, b.To)));
            foreach (var pair in candidates)
                RestoreLegacyBusPair(stops, groups, pair, services);
        }

        private void AddLegacyBusCandidates(int from, List<ulong> stops, List<(int, int, float)> pairs)
        {
            var search = FollowPavedRoads(_legacyBusFrontages[stops[from]], null);
            for (var to = from + 1; to < stops.Count; to++)
            {
                var length = search.Length[_legacyBusFrontages[stops[to]]];
                if (length is >= 180f and <= 14000f)
                    pairs.Add((from, to, length));
            }
        }

        private void RestoreLegacyBusPair(List<ulong> stops, int[] groups, (int From, int To, float Length) pair,
            List<RegionalBusService> services)
        {
            var first = Root(groups, pair.From);
            var last = Root(groups, pair.To);
            if (first == last)
                return;
            var from = stops[pair.From];
            var to = stops[pair.To];
            var start = _legacyBusFrontages[from];
            var end = _legacyBusFrontages[to];
            var search = FollowPavedRoads(start, null, end);
            var roads = new List<int>();
            var path = BuildBusTrunk(search.Previous, end, roads, out var segmentRoads);
            if (path.Count < 2)
                return;
            groups[last] = first;
            var bus = RegionalBusService.RestoreLegacy(from, to, path, roads, segmentRoads, pair.Length);
            services.Add(bus);
            _edges[start].Add(new Edge { To = end, SiteId = from, Mode = "Bus", Points = bus.RoadPath, Bus = bus });
            _edges[end].Add(new Edge { To = start, SiteId = to, Mode = "Bus", Points = bus.ReturnRoadPath, Bus = bus });
        }
    }
}
