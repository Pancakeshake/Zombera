// Plans office, staff and utility furnishings and checks access before instantiation.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacementTool
    {
        internal static bool UsesFurnitureAccess(string roomType) =>
            string.Equals(roomType, nameof(RoomType.Office), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(roomType, nameof(RoomType.StaffRoom), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(roomType, nameof(RoomType.Utility), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(roomType, nameof(RoomType.Workshop), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(roomType, nameof(RoomType.Dining), StringComparison.OrdinalIgnoreCase);

        internal static PlacementResult PlaceFurniture(
            Session session, RoomScan.RoomCandidate room, RoomPropPalette palette, int seed,
            bool avoidDoorWall = false, bool reserveAllDoorWalls = false, string furnishingType = null,
            bool publicRestroom = false)
        {
            var result = new PlacementResult { Reason = "no furniture layout with clear access" };
            if (!palette.ValidateAndLog())
                return result;

            var request = BuildRequest(room, palette, avoidDoorWall, seed, reserveAllDoorWalls);
            var modules = palette.BuildModules();
            if (publicRestroom)
                RoomPropPlacer.UseRestroomFixtures(request, modules);
            var placements = new List<RoomPropPlacement>(8);
            var roomType = furnishingType ?? room.RoomName;
            var required = publicRestroom ? new[] { RoomPropRole.Sanitary, RoomPropRole.Washing }
                : palette.RequiredRoles;
            if (!TryPlanFurniture(request, modules, required, palette.OptionalRoles,
                    MinimumFurnitureSeats(roomType), placements))
                return result;

            var container = ReplaceContainer(session, room);
            result.Placements = placements;
            result.Placed = InstantiateAll(container.transform, session.Root.transform, room, palette, placements,
                (int _, in RoomPropPlacement placement, UnityEngine.GameObject instance) =>
                    PlaceSurfaceClutter(roomType, seed, modules, placement, instance, session.Root.transform));
            result.Ok = result.Placed >= placements.Count;
            result.Reason = result.Ok ? $"placed {result.Placed} furnishings" : "could not instantiate all furnishings";
            HousePropTagStamper.StampHouse(session, modules);
            return result;
        }

        private static int MinimumFurnitureSeats(string roomType)
        {
            if (string.Equals(roomType, nameof(RoomType.Office), StringComparison.OrdinalIgnoreCase))
                return 1;
            return string.Equals(roomType, nameof(RoomType.StaffRoom), StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(roomType, nameof(RoomType.Dining), StringComparison.OrdinalIgnoreCase) ? 2 : 0;
        }

        internal static bool TryPlanFurniture(
            RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            IReadOnlyList<RoomPropRole> required, IReadOnlyList<RoomPropRole> optional,
            int minimumSeats, List<RoomPropPlacement> placements)
        {
            const int Alternatives = 8;
            var seed = request.Seed;
            request.DoorFrontClearance = request.DoorBand;

            for (var attempt = 0; attempt < Alternatives; attempt++)
            {
                request.Seed = attempt == 0 ? seed : RoomPropPlacer.PickIndex(seed, attempt, int.MaxValue);
                if (!RoomPropPlacer.TryPack(request, modules, required, optional, placements, out _))
                    continue;
                if (KeepAccessibleFurniture(request, modules, required, optional, minimumSeats, placements))
                    return true;
            }

            request.Seed = seed;
            placements.Clear();
            return minimumSeats > 0 &&
                   RoomPropPlacer.TryPlanCompactSeating(request, modules, required, minimumSeats, placements);
        }

        private static bool KeepAccessibleFurniture(
            RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            IReadOnlyList<RoomPropRole> required, IReadOnlyList<RoomPropRole> optional,
            int minimumSeats, List<RoomPropPlacement> placements)
        {
            foreach (var role in required)
                if (!placements.Exists(placement => placement.Role == role))
                    return false;

            var seats = placements.FindAll(placement => request.HasSeatGroup && placement.Role == request.SeatRole);
            if (!request.HasSeatGroup)
                minimumSeats = 0;

            if (minimumSeats > 1)
                KeepOneOptionalPerRole(request.SeatRole, required, placements);

            if (minimumSeats != 1 && seats.Count >= minimumSeats &&
                RoomPropPlacer.HasWalkableAccess(request, modules, placements))
                return true;

            if (minimumSeats == 1)
                return TryFurnishOffice(request, modules, required, optional, seats, placements);

            // When space is tight, try the working set without storage or additional chairs.
            placements.RemoveAll(placement => !HasRole(required, placement.Role));
            if (minimumSeats == 0)
                return RoomPropPlacer.HasWalkableAccess(request, modules, placements);

            return TryAccessibleSeats(request, modules, minimumSeats, seats, placements);
        }

        private static void KeepOneOptionalPerRole(
            RoomPropRole seatRole, IReadOnlyList<RoomPropRole> required, List<RoomPropPlacement> placements)
        {
            var roles = new HashSet<RoomPropRole>();
            placements.RemoveAll(placement =>
                placement.Role != seatRole && !HasRole(required, placement.Role) && !roles.Add(placement.Role));
        }

        private static bool TryFurnishOffice(
            RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            IReadOnlyList<RoomPropRole> required, IReadOnlyList<RoomPropRole> optional,
            List<RoomPropPlacement> seats, List<RoomPropPlacement> placements)
        {
            placements.RemoveAll(placement => !HasRole(required, placement.Role));
            if (!TryAccessibleSeats(request, modules, 1, seats, placements))
                return false;

            var candidates = new List<RoomPropPlacement>(8);
            foreach (var role in optional)
            {
                if (RoomPropPlacer.TryPack(request, modules, required, new[] { role }, candidates, out _))
                    TryAddOfficeExtra(request, modules, role, candidates, placements);
            }

            return true;
        }

        private static void TryAddOfficeExtra(
            RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules, RoomPropRole role,
            List<RoomPropPlacement> extras, List<RoomPropPlacement> placements)
        {
            foreach (var extra in extras)
            {
                if (extra.Role != role)
                    continue;

                placements.Add(extra);
                if (RoomPropPlacer.HasWalkableAccess(request, modules, placements))
                    return;
                placements.RemoveAt(placements.Count - 1);
            }
        }

        internal static bool TryAccessibleSeats(
            RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules, int minimumSeats,
            List<RoomPropPlacement> seats, List<RoomPropPlacement> placements)
        {
            for (var start = 0; start <= seats.Count - minimumSeats; start++)
            {
                placements.AddRange(seats.GetRange(start, minimumSeats));
                if (RoomPropPlacer.HasWalkableAccess(request, modules, placements))
                    return true;
                placements.RemoveRange(placements.Count - minimumSeats, minimumSeats);
            }

            return false;
        }

        private static bool HasRole(IReadOnlyList<RoomPropRole> roles, RoomPropRole role)
        {
            foreach (var required in roles)
                if (required == role)
                    return true;
            return false;
        }
    }
}
#endif
