#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string MallDisplayName = "Shopping Mall";

        internal static bool UsesMallProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && t.DisplayName == MallDisplayName;

        /// <summary>Footprint cap per template: the mall needs 44x34; every other template keeps MaxFootprintCells.</summary>
        internal static int FootprintCapFor(ResidentialHouseTemplate t) =>
            UsesMallProgram(t) ? MallWidth : MaxFootprintCells;

        /// <summary>The MA1a reference mall as a fixed 44x34 cell grid. No random draws.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceMallRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != MallWidth || depth != MallDepth)
                return (rooms, roomAt);

            BuildMallRooms(rooms, roomAt);
            return (rooms, roomAt);
        }

        /// <summary>
        ///     The 104 reference doorways and 48 arch edges. A boundary not listed is a solid wall;
        ///     an arch edge is removed from the wall list and replaced by a one-tile span.
        /// </summary>
        private static List<PlannedInteriorWallSegment> PlanMallInteriorWalls(
            Dictionary<(int, int), List<InteriorWallSegment>> boundaries,
            List<RoomRegion> rooms, int[,] roomAt, int width, int depth,
            HashSet<(int ix, int iz)> doorCells,
            List<ArchSpan> archSpans, List<PlannedInteriorWallSegment> archRemoved)
        {
            var planned = new List<PlannedInteriorWallSegment>();
            var ordinal = 0;
            foreach (var kv in boundaries)
            {
                var segments = kv.Value;
                for (var i = 0; i < segments.Count; i++)
                {
                    var interior = segments[i];
                    var wall = new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2,
                        i, false);
                    if (!TryWallCellPair(width, depth, wall, out var a, out var b))
                    {
                        planned.Add(wall);
                        continue;
                    }

                    var edge = MallEdge((a.x, a.z), (b.x, b.z));
                    if (MallArches.Contains(edge))
                    {
                        archRemoved.Add(wall);
                        archSpans.Add(new ArchSpan(interior.Segment.Position, interior.Segment.Rotation,
                            MallToward(interior.Segment.Position, interior.Segment.Rotation, width, depth),
                            1, roomAt[a.x, a.z], roomAt[b.x, b.z], ordinal++));
                        continue;
                    }

                    if (!MallDoors.Contains(edge))
                    {
                        planned.Add(wall);
                        continue;
                    }

                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2,
                        i, true));
                    RecordDoorwayCell(interior, doorCells);
                }
            }

            return planned;
        }

        /// <summary>Replicates the generator's thickness pull without needing a context.</summary>
        private static Vector3 MallToward(Vector3 position, Quaternion rotation, int width, int depth)
        {
            const float tieEpsilon = 1e-4f;
            var centreX = (width - 1) * CellSize * 0.5f;
            var centreZ = (depth - 1) * CellSize * 0.5f;
            var offsetX = position.x < centreX - tieEpsilon ? InteriorWallInset : -InteriorWallInset;
            var offsetZ = position.z < centreZ - tieEpsilon ? InteriorWallInset : -InteriorWallInset;
            return AxisOf(rotation) == WallRunAxis.AlongZ
                ? new Vector3(offsetX, 0f, 0f)
                : new Vector3(0f, 0f, offsetZ);
        }

        /// <summary>The 11 fixed exterior doors: six public, two goods, one refuse and two vehicle.</summary>
        private static HashSet<int> PickMallDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth != MallWidth || groundDepth != MallDepth)
                return doors;

            foreach (var edge in MallExterior)
                doors.Add(MallRingIndex(edge.ax, edge.az, edge.bx, edge.bz, groundWidth, groundDepth));
            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        private static int MallRingIndex(int ax, int az, int bx, int bz, int width, int depth)
        {
            if (bz < 0) return ax;
            if (bz >= depth) return width + ax;
            if (bx < 0) return 2 * width + az;
            return 2 * width + depth + az;
        }

        /// <summary>Every room owning one of the 11 exterior doors, so the service zone is seeded too.</summary>
        private static List<int> MallReachSeeds(int level, int[,] roomAt)
        {
            var seeds = new List<int>();
            if (level != 0)
                return seeds;
            var seen = new HashSet<int>();
            foreach (var edge in MallExterior)
            {
                var room = roomAt[edge.ax, edge.az];
                if (room >= 0 && seen.Add(room))
                    seeds.Add(room);
            }

            return seeds;
        }

        /// <summary>Bay 1 and Bay 2, owned -> outside.</summary>
        private static List<(Vector2Int owned, Vector2Int outside)> MallVehicleDoorEdges(
            GenerationPlan plan, int level)
        {
            var edges = new List<(Vector2Int owned, Vector2Int outside)>();
            if (level != 0)
                return edges;
            foreach (var cell in MallVehicleCells)
                edges.Add((new Vector2Int(cell.x, cell.z), new Vector2Int(cell.x, cell.z + 1)));
            return edges;
        }

        /// <summary>A one-storey mall has no stair cores.</summary>
        private static List<LargeCoreRect> MallCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        private static (int ax, int az, int bx, int bz) MallEdge((int x, int z) a, (int x, int z) b) =>
            a.x < b.x || (a.x == b.x && a.z < b.z)
                ? (a.x, a.z, b.x, b.z)
                : (b.x, b.z, a.x, a.z);
    }
}
#endif
