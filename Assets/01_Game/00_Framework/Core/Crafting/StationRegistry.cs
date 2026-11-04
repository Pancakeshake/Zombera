// Pure station registry for BUILT and FOUND stations (PLAN.md §8). NonAlloc, distance-ordered queries.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

namespace Zombera.Crafting
{
    public struct StationInfo
    {
        public string StationId;
        public string TypeId;
        public int Tier;
        public Vector3 Position;
        public string OwnerBaseId;
    }

    public sealed class StationRegistry
    {
        private readonly Dictionary<string, StationInfo> _stations =
            new Dictionary<string, StationInfo>(StringComparer.Ordinal);

        public int Count
        {
            get { return _stations.Count; }
        }

        /// <summary>Stable id for a baked house prop: (houseKey, propIndex).</summary>
        public static string FoundStationId(string houseKey, int propIndex)
        {
            return "found:" + (houseKey ?? "") + ":" + propIndex.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        ///     Stable id for a placed Base Building piece. Base Building's persistent piece id is the save
        ///     identity and bills store the station id, so the two must be the same value across save/load.
        /// </summary>
        public static string BuiltStationId(long structureId)
        {
            return "built:" + structureId.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Idempotent: registering an existing stationId updates that entry.</summary>
        public void Register(string stationId, string typeId, int tier, Vector3 pos, string ownerBaseId)
        {
            if (string.IsNullOrEmpty(stationId) || string.IsNullOrEmpty(typeId))
            {
                return;
            }

            _stations[stationId] = new StationInfo
            {
                StationId = stationId,
                TypeId = typeId,
                Tier = tier,
                Position = pos,
                OwnerBaseId = ownerBaseId
            };
        }

        public bool Unregister(string stationId)
        {
            return !string.IsNullOrEmpty(stationId) && _stations.Remove(stationId);
        }

        public bool SetTier(string stationId, int tier)
        {
            StationInfo station;
            if (string.IsNullOrEmpty(stationId) || !_stations.TryGetValue(stationId, out station))
            {
                return false;
            }

            station.Tier = tier;
            _stations[stationId] = station;
            return true;
        }

        public bool TryGet(string stationId, out StationInfo station)
        {
            if (string.IsNullOrEmpty(stationId))
            {
                station = default;
                return false;
            }

            return _stations.TryGetValue(stationId, out station);
        }

        public bool IsRegistered(string stationId)
        {
            return !string.IsNullOrEmpty(stationId) && _stations.ContainsKey(stationId);
        }

        /// <summary>Fills <paramref name="into"/> with every registered station and returns the count.</summary>
        public int CopyStations(List<StationInfo> into)
        {
            if (into == null)
            {
                return 0;
            }

            into.Clear();
            foreach (var station in _stations.Values)
            {
                into.Add(station);
            }

            return into.Count;
        }

        /// <summary>
        /// Fills <paramref name="buffer"/> with in-radius stations of <paramref name="typeId"/>,
        /// nearest first, and returns how many entries were written. Never allocates.
        /// </summary>
        public int FindStationsNear(Vector3 pos, float radius, string typeId, StationInfo[] buffer)
        {
            if (buffer == null || buffer.Length == 0 || radius <= 0f)
            {
                return 0;
            }

            var radiusSquared = radius * radius;
            var count = 0;
            foreach (var station in _stations.Values)
            {
                if (!MatchesType(station.TypeId, typeId))
                {
                    continue;
                }

                var distanceSquared = Vector3.DistanceSquared(pos, station.Position);
                if (distanceSquared > radiusSquared)
                {
                    continue;
                }

                count = InsertOrdered(pos, buffer, count, station, distanceSquared);
            }

            return count;
        }

        private static bool MatchesType(string stationTypeId, string filterTypeId)
        {
            if (string.IsNullOrEmpty(filterTypeId))
            {
                return true;
            }

            if (string.Equals(filterTypeId, StationTypes.None, StringComparison.Ordinal))
            {
                return false;
            }

            return string.Equals(stationTypeId, filterTypeId, StringComparison.Ordinal);
        }

        private static int InsertOrdered(
            Vector3 origin,
            StationInfo[] buffer,
            int count,
            StationInfo station,
            float distanceSquared)
        {
            if (count < buffer.Length)
            {
                var index = count;
                while (index > 0 &&
                       Vector3.DistanceSquared(origin, buffer[index - 1].Position) > distanceSquared)
                {
                    buffer[index] = buffer[index - 1];
                    index--;
                }

                buffer[index] = station;
                return count + 1;
            }

            var worstIndex = count - 1;
            if (distanceSquared >= Vector3.DistanceSquared(origin, buffer[worstIndex].Position))
            {
                return count;
            }

            var insert = worstIndex;
            while (insert > 0 &&
                   distanceSquared < Vector3.DistanceSquared(origin, buffer[insert - 1].Position))
            {
                buffer[insert] = buffer[insert - 1];
                insert--;
            }

            buffer[insert] = station;
            return count;
        }
    }
}
