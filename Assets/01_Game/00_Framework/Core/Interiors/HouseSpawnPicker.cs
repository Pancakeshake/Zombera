// Pure deterministic house-spawn picker: filters houses by the search radius, orders them by a seed-stable key
// that ignores registration order and HouseInstance.Id, then asks each for one reachable ground-floor cell in a
// preferred room. No Unity objects, no engine RNG, no extern calls.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Interiors
{
    public struct HouseSpawnRequest
    {
        public Vector3 centre;
        public float searchRadius;
        public uint worldSeed;
        public int maxCandidates;
    }

    public struct HouseSpawnPose
    {
        public int houseId;
        public int room;
        public int cellX;
        public int cellZ;
        public Vector3 position;
        public float yawDegrees;
    }

    public static partial class HouseSpawnPicker
    {
        private static HouseInstance[] _nearestHouses = Array.Empty<HouseInstance>();
        private static float[] _nearestDistances = Array.Empty<float>();
        private static uint[] _nearestKeys = Array.Empty<uint>();

        /// <summary>
        /// Clears <paramref name="results" /> and fills it with one pose per selected house, in seed-stable key order.
        /// The selected set is the <see cref="HouseSpawnRequest.maxCandidates" /> nearest houses within the radius.
        /// </summary>
        public static int Pick(IReadOnlyList<HouseInstance> houses, in HouseSpawnRequest request, List<HouseSpawnPose> results)
        {
            if (results == null) return 0;
            results.Clear();
            if (houses == null || houses.Count == 0) return 0;

            var limit = request.maxCandidates;
            if (limit <= 0) return 0;

            EnsureNearestCapacity(limit);
            var radius = request.searchRadius > 0f ? request.searchRadius : 0f;
            var radiusSquared = radius * radius;
            var found = 0;

            for (var i = 0; i < houses.Count; i++)
            {
                var house = houses[i];
                if (!HasUsablePlan(house)) continue;

                var distance = BoundsDistanceSquared(house.WorldBounds, request.centre);
                if (distance > radiusSquared) continue;

                InsertNearest(house, distance, HouseKey(house.Position, request.worldSeed), limit, ref found);
            }

            SortNearestByKey(found);

            for (var i = 0; i < found; i++)
            {
                if (TryPickInHouse(_nearestHouses[i], request.worldSeed, out var pose)) results.Add(pose);
            }

            return results.Count;
        }

        /// <summary>Best reachable storey-0 cell in this house, or false when it has no front door / no usable room.</summary>
        public static bool TryPickInHouse(HouseInstance house, uint seed, out HouseSpawnPose pose)
        {
            pose = default;
            if (!HasUsablePlan(house)) return false;
            if (!TryMarkReachable(house)) return false;

            var plan = house.Plan;
            if (!TrySelectRoom(plan, seed, out var room, out var cellX, out var cellZ)) return false;

            var centre = plan.CellCentreLocal(0, cellX, cellZ);
            pose = new HouseSpawnPose
            {
                houseId = house.Id,
                room = room,
                cellX = cellX,
                cellZ = cellZ,
                position = house.LocalToWorld(centre),
                yawDegrees = ResolveYaw(house, plan, room, cellX, cellZ, centre),
            };
            return true;
        }

        private static bool HasUsablePlan(HouseInstance house) =>
            house != null && house.Plan != null && house.Plan.width > 0 && house.Plan.depth > 0 &&
            house.Plan.storeyCount > 0 && house.Plan.cellSize > 0f && house.Plan.storeyHeight > 0f;

        private static float BoundsDistanceSquared(Bounds bounds, Vector3 centre)
        {
            var dx = Mathf.Max(bounds.min.x - centre.x, 0f) + Mathf.Max(centre.x - bounds.max.x, 0f);
            var dz = Mathf.Max(bounds.min.z - centre.z, 0f) + Mathf.Max(centre.z - bounds.max.z, 0f);
            return dx * dx + dz * dz;
        }

        private static uint HouseKey(Vector3 position, uint seed) =>
            Hash(Mathf.RoundToInt(position.x * 2f), Mathf.RoundToInt(position.z * 2f), seed);

        internal static uint DebugKey(int x, int z, uint seed) => Hash(x, z, seed);

        private static uint Hash(int x, int z, uint seed)
        {
            var h = (uint)x * 0x9E3779B1u;
            h ^= (uint)z * 0x85EBCA77u;
            h ^= seed * 0xC2B2AE3Du;
            h ^= h >> 16;
            h *= 0x7FEB352Du;
            h ^= h >> 15;
            h *= 0x846CA68Bu;
            h ^= h >> 16;
            return h;
        }

        private static void EnsureNearestCapacity(int limit)
        {
            if (_nearestHouses.Length >= limit) return;

            _nearestHouses = new HouseInstance[limit];
            _nearestDistances = new float[limit];
            _nearestKeys = new uint[limit];
        }

        private static void InsertNearest(HouseInstance house, float distance, uint key, int limit, ref int found)
        {
            var take = found < limit;
            if (!take && !IsNearer(distance, key, _nearestDistances[limit - 1], _nearestKeys[limit - 1])) return;

            if (take) found++;
            var index = found - 1;
            while (index > 0 && IsNearer(distance, key, _nearestDistances[index - 1], _nearestKeys[index - 1]))
            {
                _nearestHouses[index] = _nearestHouses[index - 1];
                _nearestDistances[index] = _nearestDistances[index - 1];
                _nearestKeys[index] = _nearestKeys[index - 1];
                index--;
            }

            _nearestHouses[index] = house;
            _nearestDistances[index] = distance;
            _nearestKeys[index] = key;
        }

        private static bool IsNearer(float distance, uint key, float otherDistance, uint otherKey) =>
            distance < otherDistance || (distance == otherDistance && key < otherKey);

        private static void SortNearestByKey(int count)
        {
            for (var i = 1; i < count; i++)
            {
                var house = _nearestHouses[i];
                var key = _nearestKeys[i];
                var j = i - 1;
                while (j >= 0 && CompareCandidates(house, key, _nearestHouses[j], _nearestKeys[j]) < 0)
                {
                    _nearestHouses[j + 1] = _nearestHouses[j];
                    _nearestKeys[j + 1] = _nearestKeys[j];
                    j--;
                }

                _nearestHouses[j + 1] = house;
                _nearestKeys[j + 1] = key;
            }
        }

        private static int CompareCandidates(HouseInstance a, uint aKey, HouseInstance b, uint bKey)
        {
            if (aKey != bKey) return aKey < bKey ? -1 : 1;

            var ax = Mathf.RoundToInt(a.Position.x * 2f);
            var bx = Mathf.RoundToInt(b.Position.x * 2f);
            if (ax != bx) return ax < bx ? -1 : 1;

            var az = Mathf.RoundToInt(a.Position.z * 2f);
            var bz = Mathf.RoundToInt(b.Position.z * 2f);
            if (az != bz) return az < bz ? -1 : 1;

            var byName = string.CompareOrdinal(a.ArchetypeKey, b.ArchetypeKey);
            if (byName != 0) return byName;

            var aCells = a.Plan != null ? a.Plan.width * a.Plan.depth : 0;
            var bCells = b.Plan != null ? b.Plan.width * b.Plan.depth : 0;
            return aCells.CompareTo(bCells);
        }
    }
}
