// Plans public service counters and the fixtures that serve their supporting rooms.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal static bool IsCivicServiceRoom(string roomType) => roomType is
            "TellerLine" or "PostalLine" or "ParcelCollection" or "BankingHall" or "PostalLobby"
            or "PoBoxLobby" or "RecordsRoom" or "VaultStorage" or "ParcelHold" or "MailReceiving"
            or "MailDispatch" or "MailSorting" or "RoutePrep" or "Packaging" or "PostalLockers";

        internal static bool IsCivicCounterLine(string roomType) =>
            roomType is "TellerLine" or "PostalLine" or "ParcelCollection";

        private static bool TryPlanCivicService(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            string roomType, List<RoomPropPlacement> into)
        {
            var count = IsCivicCounterLine(roomType) ? ServicePositionCount(roomType) : 0;
            if (!AddCivicCounters(request, modules, count, into))
                return false;

            var clearance = request.DoorFrontClearance;
            // The customer queues start in the hall on the other side of the open service frontage.
            if (roomType is "BankingHall" or "PostalLobby")
                request.DoorFrontClearance = Mathf.Max(clearance, 1.25f);
            AddCommercialWallFixtures(request, modules, BuildWallRuns(request), roomType, into, count > 0 ? 1 : 0);
            if (roomType == "MailSorting")
                AddCommercialAisles(request, modules, into);
            request.DoorFrontClearance = clearance;

            if (HasCivicFixtures(roomType, into) && ClearsCivicCounterLanes(request, modules, into, count) &&
                HasDedicatedRetailAccess(request, modules, into, count))
                return true;

            into.Clear();
            return false;
        }

        private static bool AddCivicCounters(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            int count, List<RoomPropPlacement> into)
        {
            if (count > 0 && modules[0].Role != RoomPropRole.Counter)
                return false;

            var bounds = request.Interior;
            for (var slot = 0; slot < count; ++slot)
            {
                var x = Mathf.Lerp(bounds.xMin, bounds.xMax, (slot + .5f) / count);
                if (TryAddCommercialFixture(request, modules, 0, new Vector2(x, bounds.yMin + 1.25f), 180f, into))
                    continue;

                into.Clear();
                return false;
            }
            return true;
        }

        private static bool ClearsCivicCounterLanes(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            List<RoomPropPlacement> into, int count)
        {
            for (var i = 0; i < count; ++i)
            {
                var counter = FootprintOf(into[i], modules[into[i].ModuleIndex]);
                var queue = CheckoutQueue(counter, -1f);
                var staff = Rect.MinMaxRect(counter.xMin, counter.yMax, counter.xMax, counter.yMax + .8f);
                if (!InsideRoom(staff, request.Interior))
                    return false;
                for (var j = count; j < into.Count; ++j)
                {
                    var other = FootprintOf(into[j], modules[into[j].ModuleIndex]);
                    if (queue.Overlaps(other) || staff.Overlaps(other))
                        return false;
                }
            }
            return true;
        }

        private static bool HasCivicFixtures(string roomType, List<RoomPropPlacement> into) => roomType switch
        {
            "TellerLine" or "PostalLine" => HasPlacedRole(into, RoomPropRole.Counter),
            "BankingHall" or "PostalLobby" => HasPlacedRole(into, RoomPropRole.Seating),
            "ParcelCollection" or "MailSorting" or "RoutePrep" or "Packaging" =>
                HasPlacedRole(into, RoomPropRole.Counter) && HasPlacedRole(into, RoomPropRole.Storage),
            _ => HasPlacedRole(into, RoomPropRole.Storage),
        };

        private static IReadOnlyList<RoomPropModule> CivicServiceModules(string roomType)
        {
            switch (roomType)
            {
                case "TellerLine":
                case "PostalLine":
                    return new[] { _checkout };

                case "BankingHall":
                case "PostalLobby":
                    return new[] { _seat };

                case "ParcelCollection":
                    return new[] { _checkout, _wallShelf };

                case "RecordsRoom":
                case "VaultStorage":
                case "ParcelHold":
                case "MailReceiving":
                case "MailDispatch":
                    return new[] { _wallShelf };

                case "MailSorting":
                    return new[] { _prep, _wallShelf, _aisleShelf };

                case "RoutePrep":
                case "Packaging":
                    return new[] { _prep, _wallShelf };

                case "PoBoxLobby":
                case "PostalLockers":
                    return new[] { _staffLocker };

                default:
                    return System.Array.Empty<RoomPropModule>();
            }
        }

        private static int ServicePositionCount(string roomType) => roomType switch
        {
            "TellerLine" => 4,
            "PostalLine" => 3,
            _ => 1
        };
    }
}
#endif
