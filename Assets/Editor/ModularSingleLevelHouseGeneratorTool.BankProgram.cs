#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        internal const string BankDisplayName = "Bank";

        internal static bool UsesBankProgram(ResidentialHouseTemplate t) =>
            t != null && t.LotType == CityDistrictType.Commercial && t.DisplayName == BankDisplayName;

        /// <summary>The BK1 bank as a fixed 16x12 cell grid. No random draws.</summary>
        private static (List<RoomRegion> rooms, int[,] roomAt) PlaceBankRooms(
            GenerationContext context, int level, int width, int depth,
            HashSet<Vector2Int> blockedDoorwayCells)
        {
            var rooms = new List<RoomRegion>();
            var roomAt = new int[width, depth];
            for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                roomAt[x, z] = -1;

            if (level != 0 || width != 16 || depth != 12)
                return (rooms, roomAt);

            foreach (var spec in BankRoomSpecs)
                AddBankRoom(rooms, roomAt, spec.Name, spec.Type, spec.Spans);
            return (rooms, roomAt);
        }

        private static int AddBankRoom(List<RoomRegion> rooms, int[,] roomAt, string name,
            RoomType type, params (int x0, int z0, int x1, int z1)[] spans)
        {
            var minX = int.MaxValue;
            var minZ = int.MaxValue;
            var maxX = int.MinValue;
            var maxZ = int.MinValue;
            foreach (var span in spans)
            {
                minX = Mathf.Min(minX, span.x0);
                minZ = Mathf.Min(minZ, span.z0);
                maxX = Mathf.Max(maxX, span.x1);
                maxZ = Mathf.Max(maxZ, span.z1);
            }

            var index = rooms.Count;
            rooms.Add(new RoomRegion(minX, minZ, maxX, maxZ, name, type));
            foreach (var span in spans)
            for (var x = span.x0; x < span.x1; x++)
            for (var z = span.z0; z < span.z1; z++)
                if (x >= 0 && z >= 0 && x < roomAt.GetLength(0) && z < roomAt.GetLength(1) && roomAt[x, z] < 0)
                    roomAt[x, z] = index;
            return index;
        }

        /// <summary>The 20 fixed doors, the eight-edge teller opening, and nothing else open.</summary>
        private static List<PlannedInteriorWallSegment> PlanBankInteriorWalls(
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
                        out var a, out var b) && BankDoorSet.Contains(GasEdge(a, b));
                    planned.Add(new PlannedInteriorWallSegment(interior.Segment, kv.Key.Item1, kv.Key.Item2, i,
                        isDoor));
                    if (isDoor)
                        RecordDoorwayCell(interior, doorCells);
                }
            }

            for (var i = planned.Count - 1; i >= 0; i--)
            {
                if (!TryWallCellPair(width, depth, planned[i], out var a, out var b) ||
                    !BankOpenEdge.Contains(GasEdge(a, b)))
                    continue;
                archRemoved.Add(planned[i]);
                planned.RemoveAt(i);
            }

            var hall = BankRoomIndex(rooms, "Banking hall");
            var tellers = BankRoomIndex(rooms, "Teller counters");
            if (hall >= 0 && tellers >= 0)
                archSpans.Add(new ArchSpan(
                    new Vector3(4f * CellSize, 0f, 6f * CellSize - CellSize * 0.5f),
                    Quaternion.identity, new Vector3(0f, 0f, -InteriorWallInset), 8, hall, tellers, 0));

            return planned;
        }

        private static int BankRoomIndex(List<RoomRegion> rooms, string name)
        {
            for (var i = 0; i < rooms.Count; i++)
                if (rooms[i].Name == name)
                    return i;
            return -1;
        }

        private static HashSet<(int, int, int, int)> BuildBankEdges(
            IReadOnlyList<(int ax, int az, int bx, int bz)> edges)
        {
            var set = new HashSet<(int, int, int, int)>();
            foreach (var (ax, az, bx, bz) in edges)
                set.Add(GasEdge((ax, az), (bx, bz)));
            return set;
        }

        private static HashSet<(int x, int z, int ox, int oz)> BuildBankWindows()
        {
            var set = new HashSet<(int x, int z, int ox, int oz)>();
            foreach (var (x, z) in BankBackWindowCells) set.Add((x, z, x, 12));
            foreach (var (x, z) in BankEastWindowCells) set.Add((x, z, 16, z));
            foreach (var (x, z) in BankWestWindowCells) set.Add((x, z, -1, z));
            foreach (var (x, z) in BankCutWindowCells) set.Add((x, z, x, 0));
            return set;
        }

        private static bool IsBankWindowEdge(Vector2Int owned, Vector2Int outside) =>
            BankWindowEdges.Contains((owned.x, owned.y, outside.x, outside.y));

        private static Vector2Int BankCell(int index, int width, int depth)
        {
            RingCellIndex(index, width, depth, out var ix, out var iz);
            return new Vector2Int(ix, iz);
        }

        private static Vector2Int BankOutsideCell(int index, int width, int depth)
        {
            RingCellIndex(index, width, depth, out var ix, out var iz);
            switch (PlanSide(index, width, depth))
            {
                case 0: return new Vector2Int(ix, -1);
                case 1: return new Vector2Int(ix, depth);
                case 2: return new Vector2Int(-1, iz);
                default: return new Vector2Int(width, iz);
            }
        }

        private static int PlanSide(int index, int width, int depth)
        {
            if (index < width) return 0;
            if (index < 2 * width) return 1;
            return index < 2 * width + depth ? 2 : 3;
        }

        private static bool BankWindowRule(GenerationPlan plan, int level, int segmentIndex, int levelWidth,
            int levelDepth) =>
            level == 0 && IsBankWindowEdge(BankCell(segmentIndex, levelWidth, levelDepth),
                BankOutsideCell(segmentIndex, levelWidth, levelDepth));

        private static Dictionary<int, string> BankLootTags(List<RoomRegion> rooms, int level)
        {
            var tags = new Dictionary<int, string>();
            if (level != 0 || rooms == null)
                return tags;
            var vault = BankRoomIndex(rooms, "Vault");
            if (vault >= 0)
                tags[vault] = "high-value";
            return tags;
        }

        /// <summary>The five facade doors: vestibule pair, ATM, rear records and west staff entrance.</summary>
        private static HashSet<int> PickBankDoorIndices(GenerationPlan plan, GeneratorSettings settings,
            int groundWidth, int groundDepth)
        {
            var doors = new HashSet<int>();
            if (groundWidth == 16 && groundDepth == 12)
                foreach (var index in BankDoorIndices)
                    doors.Add(index);

            settings.GroundDoorCount = doors.Count;
            return doors;
        }

        private static List<LargeFixture> PlaceBankFixtures(GenerationContext context, int level,
            List<RoomRegion> rooms, int[,] roomAt)
        {
            var fixtures = new List<LargeFixture>();
            if (level != 0 || context?.Plan == null || context.Plan.Width != 16 || context.Plan.Depth != 12)
                return fixtures;
            foreach (var spec in BankFixtureCells)
                fixtures.Add(new LargeFixture(new RectInt(spec.X, spec.Z, spec.W, spec.H), spec.Kind,
                    spec.Yaw, spec.Depth));
            return fixtures;
        }

        /// <summary>A one-storey bank has no stair cores.</summary>
        private static List<LargeCoreRect> BankCoresFor(GenerationPlan plan,
            ResidentialHouseTemplate template) => new();

        private static List<int> BankReachSeeds(List<RoomRegion> rooms, int level)
        {
            var seeds = new List<int>();
            if (level != 0)
                return seeds;

            foreach (var name in new[] { "Vestibule", "ATMs", "Records", "Staff corridor" })
            {
                var index = BankRoomIndex(rooms, name);
                if (index >= 0 && !seeds.Contains(index))
                    seeds.Add(index);
            }

            return seeds;
        }
    }
}
#endif
