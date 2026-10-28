// Room and cell half of HouseSpawnPicker: eligible ground-floor rooms (name filter + preference), per-room cell
// statistics, and the best cell (most open neighbours, no door edge, nearest the centroid, then seed).

using System;
using UnityEngine;

namespace Zombera.Interiors
{
    public static partial class HouseSpawnPicker
    {
        private static readonly string[] PreferredRoomTokens = { "bed", "living", "lounge", "kitchen", "dining" };
        private static readonly string[] ExcludedRoomTokens =
        {
            "hall", "corridor", "stair", "entr", "foyer", "lobby", "porch", "closet",
        };

        private static int[] _roomCellCount = Array.Empty<int>();
        private static int[] _roomReachableCount = Array.Empty<int>();
        private static int[] _roomValidCellCount = Array.Empty<int>();
        private static int[] _roomSumX = Array.Empty<int>();
        private static int[] _roomSumZ = Array.Empty<int>();

        private static bool TrySelectRoom(HousePlanData plan, uint seed, out int room, out int cellX, out int cellZ)
        {
            room = -1;
            cellX = -1;
            cellZ = -1;
            var roomCount = plan.rooms?.Length ?? 0;
            if (roomCount <= 0) return false;

            EnsureRoomScratch(roomCount);
            AccumulateRooms(plan, roomCount);

            var allowSingleCell = !HasEligibleMultiCellRoom(plan, roomCount);
            var bestRank = int.MaxValue;
            var bestCells = -1;
            var bestHash = uint.MaxValue;

            for (var r = 0; r < roomCount; r++)
            {
                if (!IsEligibleRoom(plan, r, allowSingleCell)) continue;

                var rank = RoomRank(plan.rooms[r]?.name);
                var cells = _roomCellCount[r];
                var hash = Hash(r, 0, seed);
                if (!IsBetterRoom(rank, cells, hash, bestRank, bestCells, bestHash)) continue;

                bestRank = rank;
                bestCells = cells;
                bestHash = hash;
                room = r;
            }

            return room >= 0 && TryPickCellInRoom(plan, room, seed, out cellX, out cellZ);
        }

        private static void EnsureRoomScratch(int roomCount)
        {
            if (_roomCellCount.Length >= roomCount) return;

            _roomCellCount = new int[roomCount];
            _roomReachableCount = new int[roomCount];
            _roomValidCellCount = new int[roomCount];
            _roomSumX = new int[roomCount];
            _roomSumZ = new int[roomCount];
        }

        private static void AccumulateRooms(HousePlanData plan, int roomCount)
        {
            Array.Clear(_roomCellCount, 0, roomCount);
            Array.Clear(_roomReachableCount, 0, roomCount);
            Array.Clear(_roomValidCellCount, 0, roomCount);
            Array.Clear(_roomSumX, 0, roomCount);
            Array.Clear(_roomSumZ, 0, roomCount);

            for (var z = 0; z < plan.depth; z++)
            for (var x = 0; x < plan.width; x++)
                AccumulateCell(plan, x, z, roomCount);
        }

        private static void AccumulateCell(HousePlanData plan, int x, int z, int roomCount)
        {
            if (!plan.IsOccupied(0, x, z)) return;

            var room = plan.roomAt[plan.CellIndex(0, x, z)];
            if (room < 0 || room >= roomCount) return;

            _roomCellCount[room]++;
            _roomSumX[room] += x;
            _roomSumZ[room] += z;
            if (!IsReachable(plan, x, z)) return;

            _roomReachableCount[room]++;
            if (!HasDoorEdge(plan, x, z)) _roomValidCellCount[room]++;
        }

        private static bool IsEligibleRoom(HousePlanData plan, int room, bool allowSingleCell)
        {
            if (_roomReachableCount[room] <= 0 || _roomValidCellCount[room] <= 0) return false;
            if (!allowSingleCell && _roomCellCount[room] < 2) return false;
            return !IsExcludedRoom(plan.rooms[room]?.name);
        }

        private static bool HasEligibleMultiCellRoom(HousePlanData plan, int roomCount)
        {
            for (var r = 0; r < roomCount; r++)
            {
                if (_roomReachableCount[r] <= 0 || _roomValidCellCount[r] <= 0) continue;
                if (_roomCellCount[r] < 2) continue;
                if (!IsExcludedRoom(plan.rooms[r]?.name)) return true;
            }

            return false;
        }

        private static bool IsBetterRoom(int rank, int cells, uint hash, int bestRank, int bestCells, uint bestHash)
        {
            if (rank != bestRank) return rank < bestRank;
            if (cells != bestCells) return cells > bestCells;
            return hash < bestHash;
        }

        private static int RoomRank(string name)
        {
            if (string.IsNullOrEmpty(name)) return PreferredRoomTokens.Length;

            for (var i = 0; i < PreferredRoomTokens.Length; i++)
            {
                if (name.IndexOf(PreferredRoomTokens[i], StringComparison.OrdinalIgnoreCase) >= 0) return i;
            }

            return PreferredRoomTokens.Length;
        }

        private static bool IsExcludedRoom(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;

            for (var i = 0; i < ExcludedRoomTokens.Length; i++)
            {
                if (name.IndexOf(ExcludedRoomTokens[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            return false;
        }

        private static bool TryPickCellInRoom(HousePlanData plan, int room, uint seed, out int cellX, out int cellZ)
        {
            cellX = -1;
            cellZ = -1;
            var centroidX = (float)_roomSumX[room] / _roomCellCount[room] + 0.5f;
            var centroidZ = (float)_roomSumZ[room] / _roomCellCount[room] + 0.5f;

            var bestScore = -1;
            var bestDistance = float.MaxValue;
            var bestHash = uint.MaxValue;

            for (var z = 0; z < plan.depth; z++)
            for (var x = 0; x < plan.width; x++)
            {
                if (!TryScoreCell(plan, room, seed, centroidX, centroidZ, x, z,
                        out var score, out var distance, out var hash)) continue;
                if (!IsBetterCell(score, distance, hash, bestScore, bestDistance, bestHash)) continue;

                bestScore = score;
                bestDistance = distance;
                bestHash = hash;
                cellX = x;
                cellZ = z;
            }

            return cellX >= 0;
        }

        private static bool TryScoreCell(HousePlanData plan, int room, uint seed, float centroidX, float centroidZ,
            int x, int z, out int score, out float distance, out uint hash)
        {
            score = 0;
            distance = float.MaxValue;
            hash = 0u;
            if (!plan.IsOccupied(0, x, z)) return false;
            if (plan.roomAt[plan.CellIndex(0, x, z)] != room) return false;
            if (!IsReachable(plan, x, z) || HasDoorEdge(plan, x, z)) return false;

            score = OpenNeighbourCount(plan, x, z);
            var dx = x + 0.5f - centroidX;
            var dz = z + 0.5f - centroidZ;
            distance = dx * dx + dz * dz;
            hash = Hash(x, z, seed);
            return true;
        }

        private static bool IsBetterCell(int score, float distance, uint hash, int bestScore, float bestDistance, uint bestHash)
        {
            if (score != bestScore) return score > bestScore;
            if (distance != bestDistance) return distance < bestDistance;
            return hash < bestHash;
        }

        private static bool HasDoorEdge(HousePlanData plan, int x, int z) =>
            plan.GetVEdge(0, x, z) == HouseEdgeKind.Door ||
            plan.GetVEdge(0, x + 1, z) == HouseEdgeKind.Door ||
            plan.GetHEdge(0, z, x) == HouseEdgeKind.Door ||
            plan.GetHEdge(0, z + 1, x) == HouseEdgeKind.Door;

        private static int OpenNeighbourCount(HousePlanData plan, int x, int z)
        {
            var count = 0;
            if (plan.IsOccupied(0, x - 1, z) && IsWalkable(plan.GetVEdge(0, x, z))) count++;
            if (plan.IsOccupied(0, x + 1, z) && IsWalkable(plan.GetVEdge(0, x + 1, z))) count++;
            if (plan.IsOccupied(0, x, z - 1) && IsWalkable(plan.GetHEdge(0, z, x))) count++;
            if (plan.IsOccupied(0, x, z + 1) && IsWalkable(plan.GetHEdge(0, z + 1, x))) count++;
            return count;
        }

        private static bool IsWalkable(HouseEdgeKind kind) =>
            kind == HouseEdgeKind.None || kind == HouseEdgeKind.Arch || kind == HouseEdgeKind.Door;
    }
}
