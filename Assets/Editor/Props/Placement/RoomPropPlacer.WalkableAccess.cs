// Checks that a furnished room has a continuous approach to its doors and furniture.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        private const float WalkwayRadius = 0.35f;
        private const float WalkwayStep = 0.15f;
        private const float ApproachReach = 0.25f;
        private const int MaxWalkwaySamples = 131072;

        /// <summary>
        ///     One place a walker must be able to stand. Group 0 is required individually (doors,
        ///     ordinary furniture); a group above 0 needs only one of its targets (a bed's sides).
        /// </summary>
        private readonly struct AccessTarget
        {
            public readonly Rect Bounds;
            public readonly int Group;

            public AccessTarget(Rect bounds, int group = 0)
            {
                Bounds = bounds;
                Group = group;
            }
        }

        internal static bool HasWalkableAccess(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropPlacement> placements) =>
            HasAccessAroundClutter(request, catalog, placements, null);

        private static bool HasAccessAroundClutter(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropPlacement> placements, IReadOnlyList<Rect> floorClutter)
        {
            var obstacles = new List<Rect>(placements.Count);
            var approaches = new List<AccessTarget>(placements.Count + request.Doorways.Count);
            if (!CollectFurnitureAccess(request, catalog, placements, obstacles, approaches))
                return false;
            if (floorClutter != null)
                foreach (var footprint in floorClutter)
                    obstacles.Add(Inset(footprint, -WalkwayRadius));

            return HasAccessToTargets(request, obstacles, approaches);
        }

        private static bool HasAccessToTargets(RoomPlacementRequest request, List<Rect> obstacles,
            List<AccessTarget> approaches)
        {
            var step = request.IndustrialFixtureAreas != null ? .225f : WalkwayStep;
            if (request.FloorParts != null)
                return HasConnectedRoomShape(request.FloorParts, request.Doorways, obstacles, approaches, step);

            var interior = Inset(request.Interior, WalkwayRadius);
            foreach (var doorway in request.Doorways)
            {
                var entry = new Vector2(
                    Mathf.Clamp(doorway.Position.x, interior.xMin, interior.xMax),
                    Mathf.Clamp(doorway.Position.y, interior.yMin, interior.yMax));
                approaches.Add(new AccessTarget(Rect.MinMaxRect(entry.x - WalkwayStep, entry.y - WalkwayStep,
                    entry.x + WalkwayStep, entry.y + WalkwayStep)));
            }

            return HasConnectedApproaches(interior, obstacles, approaches, step: step);
        }

        private static bool CollectFurnitureAccess(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropPlacement> placements, List<Rect> obstacles, List<AccessTarget> approaches)
        {
            var hasSeats = request.HasSeatGroup && HasPlacedRole(placements, request.SeatRole);

            foreach (var placement in placements)
            {
                var module = FindModuleFor(catalog, placement);
                if (!module.IsValid)
                    return false;
                if (module.IsWallMounted && module.MountHeight > 0f)
                    continue;

                var footprint = FootprintOf(placement, module);
                if (!FurnitureFitsFloor(request, footprint) ||
                    BlocksDoorway(footprint, request.Doorways, request.DoorFrontClearance))
                    return false;

                if (OverlapsFurniture(footprint, obstacles))
                    return false;

                var padded = Inset(footprint, -WalkwayRadius);
                obstacles.Add(padded);

                // A media stand's screen-facing aisle is not a required empty space.
                if (request.HasLoungeGroup && placement.Role == request.LoungeFocusRole)
                    continue;
                if ((hasSeats && placement.Role == request.SeatAnchorRole) ||
                    placement.Prefab == CoffeeTable.Prefab)
                    continue;

                // A bed needs ONE accessible side; the foot of the bed is not a required aisle.
                if (placement.Role == RoomPropRole.Sleeping)
                {
                    AddBedsideApproaches(placement.Yaw, module.FrontIsNegativeZ, padded, approaches);
                    continue;
                }

                var reverse = hasSeats && placement.Role == request.SeatRole;
                approaches.Add(new AccessTarget(
                    FurnitureApproach(placement.Yaw, module.FrontIsNegativeZ != reverse, padded)));
            }

            return true;
        }

        private static bool HasPlacedRole(IReadOnlyList<RoomPropPlacement> placements, RoomPropRole role)
        {
            foreach (var placement in placements)
                if (placement.Role == role)
                    return true;
            return false;
        }

        private static void AddBedsideApproaches(
            float yaw, bool negativeFront, Rect padded, List<AccessTarget> approaches)
        {
            // Both sides share one group, so the search accepts whichever side a person can reach.
            var group = approaches.Count + 1;
            approaches.Add(new AccessTarget(
                FurnitureApproachOnSide(yaw, negativeFront, padded, 1), group));
            approaches.Add(new AccessTarget(
                FurnitureApproachOnSide(yaw, negativeFront, padded, 3), group));
        }

        private static bool OverlapsFurniture(Rect footprint, List<Rect> obstacles)
        {
            foreach (var padded in obstacles)
                if (SharedArea(footprint, Inset(padded, WalkwayRadius)) > 0.0001f)
                    return true;
            return false;
        }

        private static Rect FurnitureApproach(float yaw, bool negativeFront, Rect padded) =>
            FurnitureApproachOnSide(yaw, negativeFront, padded, 0);

        private static Rect FurnitureApproachOnSide(
            float yaw, bool negativeFront, Rect padded, int sideOffset)
        {
            var side = (FacingSide(yaw, negativeFront) + sideOffset) % 4;
            var centre = padded.center;
            var along = WalkwayRadius + WalkwayStep;
            return side switch
            {
                1 => Rect.MinMaxRect(padded.xMax, centre.y - along, padded.xMax + ApproachReach, centre.y + along),
                2 => Rect.MinMaxRect(centre.x - along, padded.yMin - ApproachReach, centre.x + along, padded.yMin),
                3 => Rect.MinMaxRect(padded.xMin - ApproachReach, centre.y - along, padded.xMin, centre.y + along),
                _ => Rect.MinMaxRect(centre.x - along, padded.yMax, centre.x + along, padded.yMax + ApproachReach),
            };
        }

        private static int FacingSide(float yaw, bool negativeFront) =>
            Mathf.RoundToInt(Mathf.Repeat(yaw + (negativeFront ? 180f : 0f), 360f) / 90f) % 4;

        private static bool HasConnectedApproaches(
            Rect area, List<Rect> obstacles, List<AccessTarget> approaches, IReadOnlyList<Rect> floorParts = null,
            float step = WalkwayStep)
        {
            if (area.width <= 0f || area.height <= 0f)
                return false;

            var width = 1 + Mathf.CeilToInt(area.width / step);
            var depth = 1 + Mathf.CeilToInt(area.height / step);
            // Empty concourses can use a wider sampling step while retaining the same swept radius.
            if ((long)width * depth > MaxWalkwaySamples && obstacles.Count == 0)
            {
                const float circulationStep = .28f;
                width = 1 + Mathf.CeilToInt(area.width / circulationStep);
                depth = 1 + Mathf.CeilToInt(area.height / circulationStep);
            }
            if ((long)width * depth > MaxWalkwaySamples)
                return false;

            // Include both inset edges and never leave more than one step between samples.
            var stepX = area.width / (width - 1);
            var stepY = area.height / (depth - 1);
            var visited = new bool[width * depth];
            for (var index = 0; index < visited.Length; index++)
            {
                if (visited[index])
                    continue;
                if (ReachAllFrom(index, width, area.min, stepX, stepY, obstacles, approaches, visited, floorParts))
                    return true;
            }

            return false;
        }

        private static bool ReachAllFrom(
            int start, int width, Vector2 origin, float stepX, float stepY,
            List<Rect> obstacles, List<AccessTarget> approaches, bool[] visited, IReadOnlyList<Rect> floorParts)
        {
            var startPosition = SamplePosition(start, width, origin, stepX, stepY);
            visited[start] = true;
            if (BlockedSegment(startPosition, startPosition, obstacles) ||
                !FloorCoversWalkway(floorParts, startPosition, startPosition))
                return false;

            var reached = new HashSet<int>();
            var remaining = CountDistinctTargets(approaches);

            var queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var index = queue.Dequeue();
                var position = SamplePosition(index, width, origin, stepX, stepY);
                if (RecordApproaches(position, approaches, reached, ref remaining))
                    return true;

                if (index % width > 0) Enqueue(index - 1);
                if (index % width < width - 1) Enqueue(index + 1);
                if (index >= width) Enqueue(index - width);
                if (index < visited.Length - width) Enqueue(index + width);

                void Enqueue(int next)
                {
                    EnqueueWalkwaySample(next, position, SamplePosition(next, width, origin, stepX, stepY),
                        obstacles, visited, queue, floorParts);
                }
            }

            return false;
        }

        private static int CountDistinctTargets(List<AccessTarget> approaches)
        {
            var groups = new HashSet<int>();
            for (var index = 0; index < approaches.Count; index++)
                groups.Add(TargetKey(approaches[index], index));
            return groups.Count;
        }

        private static int TargetKey(AccessTarget target, int index) => target.Group == 0 ? -index - 1 : target.Group;

        private static void EnqueueWalkwaySample(
            int index, Vector2 from, Vector2 to, List<Rect> obstacles, bool[] visited, Queue<int> queue,
            IReadOnlyList<Rect> floorParts)
        {
            if (visited[index] || BlockedSegment(from, to, obstacles) || !FloorCoversWalkway(floorParts, from, to))
                return;
            visited[index] = true;
            queue.Enqueue(index);
        }

        private static bool RecordApproaches(
            Vector2 position, List<AccessTarget> approaches, HashSet<int> reached, ref int remaining)
        {
            for (var index = 0; index < approaches.Count; index++)
            {
                var target = approaches[index];
                if (target.Bounds.Contains(position) && reached.Add(TargetKey(target, index)))
                    --remaining;
            }

            return remaining == 0;
        }

        private static Vector2 SamplePosition(int index, int width, Vector2 origin, float stepX, float stepY) =>
            origin + new Vector2(index % width * stepX, index / width * stepY);

        // Grid edges are axis-aligned, so their bounds test the entire step against each obstacle.
        private static bool BlockedSegment(Vector2 a, Vector2 b, List<Rect> obstacles)
        {
            foreach (var obstacle in obstacles)
                if (Mathf.Min(a.x, b.x) < obstacle.xMax && Mathf.Max(a.x, b.x) > obstacle.xMin &&
                    Mathf.Min(a.y, b.y) < obstacle.yMax && Mathf.Max(a.y, b.y) > obstacle.yMin)
                    return true;

            return false;
        }

        private static Rect Inset(Rect rect, float distance) =>
            Rect.MinMaxRect(rect.xMin + distance, rect.yMin + distance,
                rect.xMax - distance, rect.yMax - distance);
    }
}
#endif
