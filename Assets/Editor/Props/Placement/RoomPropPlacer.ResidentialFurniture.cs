// Plans bedroom, living-room and bathroom furniture before anything is instantiated.
#if UNITY_EDITOR
using System.Collections.Generic;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal const int MaxResidentialAlternateSeeds = 8;
        private const int ResidentialSeedSalt = 5077;

        internal static bool IsAccessPlannedResidentialRoom(string roomType) =>
            IsResidentialRoom(roomType) ||
            string.Equals(roomType, nameof(RoomType.Bathroom), System.StringComparison.OrdinalIgnoreCase);

        /// <summary>
        ///     Plans a residential room without touching the scene. The palette's required and
        ///     optional roles are tried first, then up to eight deterministic alternate seeds,
        ///     then the optional pieces are shed while every required role is kept. A plan is
        ///     accepted only when it carries the minimum viable bed/seating AND has walkable
        ///     access, so a compact room with no approach is a failure rather than a layout.
        /// </summary>
        internal static bool TryPlanResidentialFurniture(
            RoomPlacementRequest request, RoomPropPalette palette, List<RoomPropModule> modules,
            List<RoomPropPlacement> placements, string roomType)
        {
            if (request == null || palette == null || modules == null || placements == null)
                return false;
            if (!IsAccessPlannedResidentialRoom(roomType))
                return false;

            var required = RequiredResidentialRoles(roomType, palette.RequiredRoles);
            if (required.Count == 0)
                return false;

            var baseSeed = request.Seed;
            var clearance = request.DoorFrontClearance;
            request.DoorFrontClearance = request.DoorBand;
            var candidate = new List<RoomPropPlacement>(16);
            try
            {
                // Layout first: the palette's own required + optional set.
                if (TryResidentialCandidate(request, modules, required, palette.OptionalRoles, candidate, roomType))
                    return CommitPlan(candidate, placements);

                // Then deterministic alternate seeds; never wall-clock or shared random state.
                for (var attempt = 0; attempt < MaxResidentialAlternateSeeds; attempt++)
                {
                    request.Seed = PickIndex(baseSeed, ResidentialSeedSalt + attempt, int.MaxValue);
                    if (TryResidentialCandidate(request, modules, required, palette.OptionalRoles, candidate, roomType))
                        return CommitPlan(candidate, placements);
                }

                // Finally shed optional pieces, but never a required role: bed and seating stay.
                for (var attempt = 0; attempt <= MaxResidentialAlternateSeeds; ++attempt)
                {
                    request.Seed = attempt == 0 ? baseSeed : PickIndex(baseSeed, ResidentialSeedSalt + attempt - 1, int.MaxValue);
                    if (TryResidentialCandidate(request, modules, required, null, candidate, roomType) ||
                        TryKeepRequired(request, modules, required, candidate))
                        return CommitPlan(candidate, placements);
                }

                if (IsBedroom(roomType) && TryCompactBedroom(request, modules, required, candidate, baseSeed))
                    return CommitPlan(candidate, placements);

                placements.Clear();
                return false;
            }
            finally
            {
                request.Seed = baseSeed;
                request.DoorFrontClearance = clearance;
            }
        }

        private static bool TryKeepRequired(RoomPlacementRequest request, List<RoomPropModule> modules,
            IReadOnlyList<RoomPropRole> required, List<RoomPropPlacement> candidate)
        {
            if (candidate.Count == 0)
                return false;
            var kept = new HashSet<RoomPropRole>();
            candidate.RemoveAll(placement => !ContainsRole(required, placement.Role) || !kept.Add(placement.Role));
            if (kept.Count != required.Count)
                return false;
            return HasWalkableAccess(request, modules, candidate);
        }

        private static bool ContainsRole(IReadOnlyList<RoomPropRole> roles, RoomPropRole role)
        {
            foreach (var entry in roles)
                if (entry == role)
                    return true;
            return false;
        }

        private static bool TryCompactBedroom(RoomPlacementRequest request, List<RoomPropModule> modules,
            IReadOnlyList<RoomPropRole> required, List<RoomPropPlacement> candidate, int baseSeed)
        {
            var saved = request.RolePrefixes.ToArray();
            request.RolePrefixes.RemoveAll(prefix => prefix.Role == RoomPropRole.Sleeping);
            try
            {
                for (var attempt = 0; attempt <= MaxResidentialAlternateSeeds; ++attempt)
                {
                    request.Seed = PickIndex(baseSeed, ResidentialSeedSalt + attempt, int.MaxValue);
                    candidate.Clear();
                    if (TryPack(request, modules, required, null, candidate, out _) &&
                        TryKeepRequired(request, modules, required, candidate))
                        return true;
                }
                return false;
            }
            finally
            {
                request.RolePrefixes.Clear();
                request.RolePrefixes.AddRange(saved);
            }
        }

        /// <summary>
        ///     The positive/negative self-check used by the planner: a plan must contain the
        ///     room's minimum viable role and pass the shared walkable-access test. It is also
        ///     callable by replay tools that already hold a plan.
        /// </summary>
        internal static bool ValidateResidentialPlan(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            IReadOnlyList<RoomPropPlacement> placements, string roomType)
        {
            if (placements == null || placements.Count == 0)
                return false;

            return HasMinimumViableRole(roomType, placements) &&
                   HasWalkableAccess(request, modules, placements);
        }

        private static bool TryResidentialCandidate(
            RoomPlacementRequest request, List<RoomPropModule> modules,
            IReadOnlyList<RoomPropRole> required, IReadOnlyList<RoomPropRole> optional,
            List<RoomPropPlacement> candidate, string roomType)
        {
            candidate.Clear();
            if (!TryPack(request, modules, required, optional, candidate, out _))
                return false;

            return ValidateResidentialPlan(request, modules, candidate, roomType);
        }

        private static bool HasMinimumViableRole(
            string roomType, IReadOnlyList<RoomPropPlacement> placements)
        {
            var minimum = ResidentialMinimumRole(roomType);
            return HasPlacedRole(placements, minimum);
        }

        private static List<RoomPropRole> RequiredResidentialRoles(
            string roomType, IReadOnlyList<RoomPropRole> roles)
        {
            var required = roles == null
                ? new List<RoomPropRole>(2)
                : new List<RoomPropRole>(roles);

            // The minimum viable piece is required even if a palette only lists it as optional.
            var minimum = ResidentialMinimumRole(roomType);
            if (!required.Contains(minimum))
                required.Add(minimum);

            return required;
        }

        private static bool CommitPlan(
            List<RoomPropPlacement> candidate, List<RoomPropPlacement> placements)
        {
            placements.Clear();
            placements.AddRange(candidate);
            return placements.Count > 0;
        }

        private static bool IsResidentialRoom(string roomType) =>
            IsBedroom(roomType) || IsLivingFurnitureRoom(roomType);

        private static RoomPropRole ResidentialMinimumRole(string roomType) =>
            IsBedroom(roomType) ? RoomPropRole.Sleeping :
            IsLivingFurnitureRoom(roomType) ? RoomPropRole.Seating : RoomPropRole.Sanitary;

        private static bool IsBedroom(string roomType) =>
            roomType != null &&
            roomType.StartsWith(nameof(RoomType.Bedroom), System.StringComparison.OrdinalIgnoreCase);

        private static bool IsLivingFurnitureRoom(string roomType) =>
            roomType != null &&
            (roomType.IndexOf("LivingRoom", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
             roomType.IndexOf("Lounge", System.StringComparison.OrdinalIgnoreCase) >= 0);
    }
}
#endif
