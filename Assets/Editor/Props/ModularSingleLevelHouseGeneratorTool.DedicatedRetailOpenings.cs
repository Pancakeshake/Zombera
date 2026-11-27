// Uses the program's openings so broad shared arches get their full keep-clear span.
#if UNITY_EDITOR
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static void AddDedicatedRetailOpenings(GenerationContext context, RoomScan.RoomCandidate room)
        {
            var level = room.Volume.floorIndex;
            var floor = context.Plan.FloorRoomPlans[level];
            var offset = GetFloorOriginOffset(context, level);
            var centre = (room.Volume.boundsMin + room.Volume.boundsMax) * .5f - offset;
            var index = RoomIndexAtCell(floor.RoomAt, floor.FloorPlanWidth, floor.FloorPlanDepth, centre);
            if (index < 0)
                return;

            room.Doorways.Clear();
            foreach (var wall in floor.InteriorWalls)
                if (wall.IsDoorway && (wall.RoomA == index || wall.RoomB == index))
                    AddDedicatedDoor(room, wall.Segment.Position + offset);

            foreach (var wall in floor.ArchRemovedWalls)
                if (wall.RoomA == index || wall.RoomB == index)
                    AddDedicatedArchCell(room, wall.Segment, offset);

            foreach (var perimeter in context.Plan.PerimeterWallPlans)
                if (perimeter.Level == level)
                    AddDedicatedPerimeter(room, perimeter, floor, index, offset);
        }

        private static void AddDedicatedPerimeter(RoomScan.RoomCandidate room, LevelWallPlan perimeter,
            FloorRoomPlan floor, int index, Vector3 offset)
        {
            foreach (var segment in perimeter.Segments)
            {
                if (!segment.IsDoor && !segment.IsOpenEdge)
                    continue;
                if (!RetailPerimeter.TryCellAt(segment.SegmentIndex, floor.FloorPlanWidth, floor.FloorPlanDepth,
                        out _, out var x, out var z) || floor.RoomAt[x, z] != index)
                    continue;
                AddDedicatedPerimeterOpening(room, segment.Segment, offset, segment.IsVehicleDoor || segment.IsOpenEdge);
            }

            foreach (var segment in perimeter.CutSegments)
                if ((segment.IsDoor || segment.IsOpenEdge) && floor.RoomAt[segment.Owned.ix, segment.Owned.iz] == index)
                    AddDedicatedPerimeterOpening(room, segment.Segment, offset, segment.IsVehicleDoor || segment.IsOpenEdge);
        }

        private static void AddDedicatedPerimeterOpening(RoomScan.RoomCandidate room, WallSegment segment,
            Vector3 offset, bool wide)
        {
            if (wide)
                AddDedicatedArchCell(room, segment, offset);
            else
                AddDedicatedDoor(room, segment.Position + offset);
        }

        private static void AddDedicatedArchCell(RoomScan.RoomCandidate room, WallSegment wall, Vector3 offset)
        {
            var along = wall.Rotation * Vector3.right;
            for (var sample = -2; sample <= 2; ++sample)
                AddDedicatedDoor(room, wall.Position + offset + along * (sample * CellSize / 5f));
        }

        private static void AddDedicatedDoor(RoomScan.RoomCandidate room, Vector3 point)
        {
            var local = new Vector2(point.x - room.Interior.xMin, point.z - room.Interior.yMin);
            foreach (var door in room.Doorways)
                if ((door.Position - local).sqrMagnitude < .01f)
                    return;
            room.Doorways.Add(new RoomDoorway(local));
        }
    }
}
#endif
