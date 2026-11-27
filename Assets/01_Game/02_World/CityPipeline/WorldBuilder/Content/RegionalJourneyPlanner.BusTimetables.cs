using System;
using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Assigns non-overlapping visits at shared single-berth bays.
    public sealed partial class RegionalJourneyPlanner
    {
        private static void SetBayTimetables(List<RegionalBusService> services)
        {
            var visited = new HashSet<ulong>();
            foreach (var service in services)
            {
                if (visited.Contains(service.Id))
                    continue;
                var component = FindBayComponent(service, services, visited);
                var duration = 0;
                var minimumCycle = 0;
                foreach (var bus in component)
                {
                    duration = Math.Max(duration, bus.DurationMinutes);
                    minimumCycle = Math.Max(minimumCycle, bus.IsUrban ? 12 : 20);
                }
                while (!TryAssignBays(component, duration, minimumCycle))
                    duration++;
            }
        }

        private static List<RegionalBusService> FindBayComponent(RegionalBusService first,
            List<RegionalBusService> services, HashSet<ulong> visited)
        {
            var component = new List<RegionalBusService> { first };
            visited.Add(first.Id);
            for (var i = 0; i < component.Count; i++)
                AddConnectingServices(component[i], component, services, visited);
            component.Sort((a, b) => a.Id.CompareTo(b.Id));
            return component;
        }

        private static void AddConnectingServices(RegionalBusService current, List<RegionalBusService> component,
            List<RegionalBusService> services, HashSet<ulong> visited)
        {
            foreach (var bus in services)
                if ((SharesStop(current, bus.FromStopId) || SharesStop(current, bus.ToStopId)) && visited.Add(bus.Id))
                    component.Add(bus);
        }

        private static bool SharesStop(RegionalBusService service, ulong stop) =>
            service.FromStopId == stop || service.ToStopId == stop;

        private static bool TryAssignBays(List<RegionalBusService> component, int duration, int minimumCycle)
        {
            var halfCycle = duration + RegionalBusService.StopMinutes;
            var cycle = Math.Max(2 * halfCycle, minimumCycle);
            var booked = new Dictionary<ulong, bool[]>();
            foreach (var bus in component)
            {
                var from = BayBookings(booked, bus.FromStopId, cycle);
                var to = BayBookings(booked, bus.ToStopId, cycle);
                var offset = FindBaySlot(from, to, (int)(bus.Id % (uint)cycle), halfCycle, duration);
                if (offset < 0)
                    return false;
                VisitWindow(from, offset, cycle - 2 * duration - RegionalBusService.StopMinutes, true);
                VisitWindow(to, offset + halfCycle, RegionalBusService.StopMinutes, true);
                bus.SetSchedule(duration, offset, cycle);
            }
            return true;
        }

        private static bool[] BayBookings(Dictionary<ulong, bool[]> bays, ulong stop, int cycle)
        {
            if (!bays.TryGetValue(stop, out var slots))
                bays.Add(stop, slots = new bool[cycle]);
            return slots;
        }

        private static int FindBaySlot(bool[] from, bool[] to, int start, int halfCycle, int duration)
        {
            var dwell = RegionalBusService.StopMinutes;
            var fromDwell = from.Length - 2 * duration - dwell;
            for (var delta = 0; delta < from.Length; delta++)
            {
                var offset = (start + delta) % from.Length;
                if (VisitWindow(from, offset, fromDwell, false) && VisitWindow(to, offset + halfCycle, dwell, false))
                    return offset;
            }
            return -1;
        }

        private static bool VisitWindow(bool[] bay, int departure, int dwell, bool reserve)
        {
            var first = departure + bay.Length - dwell - RegionalBusService.BayTravelMinutes;
            var visit = dwell + 2 * RegionalBusService.BayTravelMinutes;
            for (var i = 0; i < visit; i++)
            {
                var slot = (first + i) % bay.Length;
                if (!reserve && bay[slot])
                    return false;
                if (reserve)
                    bay[slot] = true;
            }
            return true;
        }
    }
}
