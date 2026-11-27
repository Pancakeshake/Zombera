// Keeps doors connected to the work faces of fitted kitchen runs.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        internal static ShapedKitchenPlan PlanAccessibleKitchen(RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> modules, float jointOverlap, float runDepth, int island, int salt)
        {
            for (var attempt = 0; attempt < 8; ++attempt)
            {
                var plan = TryPlanShapedKitchen(request, modules, jointOverlap, runDepth, island, salt + attempt);
                if (plan.Ok && HasKitchenAccess(request, modules, plan, runDepth))
                    return plan;
            }

            return default;
        }

        internal static bool HasKitchenAccess(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            in ShapedKitchenPlan plan, float runDepth, Rect? island = null)
        {
            var obstacles = new List<Rect>();
            var targets = new List<AccessTarget>();
            foreach (var arm in plan.Arms)
                foreach (var piece in arm.Pieces)
                    AddKitchenPiece(request, modules[piece.ModuleIndex], arm, piece, runDepth, obstacles, targets);

            if (plan.CornerModuleIndex >= 0)
                AddKitchenCorner(request.Interior, plan.Corner.CornerPoint, runDepth, obstacles);

            if (island.HasValue)
            {
                if (BlocksDoorway(island.Value, request.Doorways, WalkwayRadius))
                    return false;
                obstacles.Add(Inset(island.Value, -WalkwayRadius));
            }

            return HasAccessToTargets(request, obstacles, targets);
        }

        internal static bool HasKitchenIslandAccess(RoomPlacementRequest request, IReadOnlyList<RoomPropModule> modules,
            in ShapedKitchenPlan plan, float runDepth, in PlannedIsland island)
        {
            var depth = 0f;
            foreach (var index in island.Cabinets)
                depth = Mathf.Max(depth, modules[index].MaxDepth - modules[index].MinDepth);

            // Reserve the stool strip on the side opposite the working aisle.
            var inward = island.WallId == 0 || island.WallId == 3 ? 1f : -1f;
            var footprint = KitchenRectangle(island.WallId, island.CentreAlong - island.Length * .5f,
                island.CentreAlong + island.Length * .5f, island.CentreAcross - inward * depth * .5f,
                island.CentreAcross + inward * (depth * .5f + (island.StoolCount > 0 ? .55f : 0f)));
            return InsideRoom(footprint, request.Interior) &&
                   HasKitchenAccess(request, modules, plan, runDepth, footprint);
        }

        private static void AddKitchenPiece(RoomPlacementRequest request, RoomPropModule module, in ShapedArmPlan arm,
            in KitchenRunPiece piece, float runDepth, List<Rect> obstacles, List<AccessTarget> targets)
        {
            var wall = arm.WallId;
            var inward = wall == 0 || wall == 3 ? 1f : -1f;
            var depth = Mathf.Max(runDepth, module.MaxDepth - module.MinDepth);
            var front = arm.WallCoord + inward * (depth + request.WallBackGap);
            var bounds = KitchenRectangle(wall, piece.Cursor, piece.Cursor + piece.Pitch, arm.WallCoord, front);
            var padded = Inset(bounds, -WalkwayRadius);
            obstacles.Add(padded);
            if (piece.Role != RoomPropRole.Counter || module.Prefab.IndexOf("sink",
                    System.StringComparison.OrdinalIgnoreCase) >= 0)
                targets.Add(new AccessTarget(FurnitureApproach(arm.WallYaw, false, padded)));
        }

        private static Rect KitchenRectangle(int wall, float from, float to, float a, float b) =>
            wall == 0 || wall == 2
                ? Rect.MinMaxRect(from, Mathf.Min(a, b), to, Mathf.Max(a, b))
                : Rect.MinMaxRect(Mathf.Min(a, b), from, Mathf.Max(a, b), to);

        private static void AddKitchenCorner(Rect room, Vector2 corner, float depth, List<Rect> obstacles)
        {
            var x = corner.x + (corner.x < room.center.x ? depth : -depth);
            var y = corner.y + (corner.y < room.center.y ? depth : -depth);
            var footprint = Rect.MinMaxRect(Mathf.Min(x, corner.x), Mathf.Min(y, corner.y),
                Mathf.Max(x, corner.x), Mathf.Max(y, corner.y));
            obstacles.Add(Inset(footprint, -WalkwayRadius));
        }
    }
}
#endif
