#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string PharmacyDisplayName = "Pharmacy";

        internal static bool UsesPharmacyProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && t.DisplayName == PharmacyDisplayName;

        /// <summary>The PH1 reference pharmacy as a fixed 10x8 cell grid. No random draws.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlacePharmacyRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 10 || depth != 8)
                return (rooms, roomAt);

            AddGasStationRoom(rooms, roomAt, "Sales floor", RoomType.SalesFloor,
                (0, 1, 8, 4), (0, 0, 6, 1), (0, 4, 2, 6));
            AddGasStationRoom(rooms, roomAt, "Vestibule", RoomType.Entry, (6, 0, 8, 1));
            AddGasStationRoom(rooms, roomAt, "Dispensary", RoomType.Pharmacy, (2, 4, 8, 6));
            AddGasStationRoom(rooms, roomAt, "Public corridor", RoomType.Hallway, (8, 0, 9, 5));
            AddGasStationRoom(rooms, roomAt, "Treatment room", RoomType.ExamRoom, (9, 3, 10, 5));
            AddGasStationRoom(rooms, roomAt, "Consultation", RoomType.ExamRoom, (9, 1, 10, 3));
            AddGasStationRoom(rooms, roomAt, "Accessible WC", RoomType.Bathroom, (9, 0, 10, 1));
            AddGasStationRoom(rooms, roomAt, "Cleaning", RoomType.Utility, (8, 5, 10, 6));
            AddGasStationRoom(rooms, roomAt, "Staff corridor", RoomType.Hallway, (2, 6, 10, 7));
            AddGasStationRoom(rooms, roomAt, "Receiving", RoomType.Stockroom, (0, 6, 2, 8));
            AddGasStationRoom(rooms, roomAt, "Stockroom", RoomType.Stockroom, (2, 7, 4, 8));
            AddGasStationRoom(rooms, roomAt, "Cold storage", RoomType.ColdRoom, (4, 7, 5, 8));
            AddGasStationRoom(rooms, roomAt, "Office", RoomType.Office, (5, 7, 7, 8));
            AddGasStationRoom(rooms, roomAt, "Staff room", RoomType.StaffRoom, (7, 7, 9, 8));
            AddGasStationRoom(rooms, roomAt, "Staff WC", RoomType.Bathroom, (9, 7, 10, 8));
            return (rooms, roomAt);
        }

        /// <summary>The fifteen reference doors plus the four-tile Sales floor|Dispensary arch.</summary>
        private static List<PlannedInteriorWallSegment> PlanPharmacyInteriorWalls(
            Dictionary<(int, int), List<InteriorWallSegment>> boundaries,
            List<RoomRegion> rooms, int[,] roomAt, int width, int depth,
            HashSet<(int ix, int iz)> doorCells,
            List<ArchSpan> archSpans, List<PlannedInteriorWallSegment> archRemoved)
        {
            var planned = new List<PlannedInteriorWallSegment>();
            foreach (var kv in boundaries)
            {
                var segments = kv.Value;
                for (var i = 0; i < segments.Count; i++)
                {
                    var interior = segments[i];
                    var isDoor = TryWallCellPair(width, depth,
                        new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i, false),
                        out var a, out var b) && PharmacyDoors.Contains(GasEdge(a, b));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !PharmacyOpenEdges.Contains(GasEdge(a, b)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            var floor = GasRoomIndex(rooms, RoomType.SalesFloor);
            var dispensary = GasRoomIndex(rooms, RoomType.Pharmacy);
            if (floor >= 0 && dispensary >= 0)
                archSpans.Add(new ArchSpan(
                    new Vector3(2f * CellSize, 0f, 3f * CellSize + CellSize * 0.5f),
                    Quaternion.identity, Vector3.forward, 4, floor, dispensary, 0));

            return planned;
        }

        private static readonly HashSet<(int ax, int az, int bx, int bz)> PharmacyDoors = new()
        {
            (6, 0, 6, 1),
            (7, 0, 7, 1),
            (7, 2, 8, 2),
            (8, 3, 9, 3),
            (8, 2, 9, 2),
            (8, 0, 9, 0),
            (7, 4, 8, 4),
            (3, 5, 3, 6),
            (9, 5, 9, 6),
            (1, 7, 2, 7),
            (3, 6, 3, 7),
            (4, 6, 4, 7),
            (5, 6, 5, 7),
            (7, 6, 7, 7),
            (9, 6, 9, 7)
        };

        private static readonly HashSet<(int ax, int az, int bx, int bz)> PharmacyOpenEdges = new()
        {
            (2, 3, 2, 4),
            (3, 3, 3, 4),
            (4, 3, 4, 4),
            (5, 3, 5, 4)
        };

        /// <summary>Front double door x=6,7; Receiving delivery door on the west; staff exit on the east.</summary>
        private static HashSet<int> PickPharmacyDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 10 && groundDepth == 8)
            {
                doors.Add(6);
                doors.Add(7);
                doors.Add(27);
                doors.Add(34);
            }

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        /// <summary>The rooms owning the four exterior doors: vestibule, receiving, staff corridor.</summary>
        private static List<int> PharmacyReachSeeds(GenerationContext context, List<RoomRegion> rooms,
            int[,] roomAt, int level, int width, int depth)
        {
            var seeds = new List<int>(3);
            if (level != 0 || width != 10 || depth != 8)
                return seeds;
            AddPharmacySeed(seeds, roomAt, 6, 0);
            AddPharmacySeed(seeds, roomAt, 7, 0);
            AddPharmacySeed(seeds, roomAt, 0, 7);
            AddPharmacySeed(seeds, roomAt, 9, 6);
            return seeds;
        }

        private static void AddPharmacySeed(List<int> seeds, int[,] roomAt, int ix, int iz)
        {
            var room = roomAt[ix, iz];
            if (room >= 0 && !seeds.Contains(room))
                seeds.Add(room);
        }

        /// <summary>A one-storey pharmacy has no stair cores.</summary>
        private static List<LargeCoreRect> PharmacyCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();
    }
}
#endif
