// CityPoliceView.cs
// Scope: the per-city police read model the Wanted/Police layer consumes, and the one station row it can ask
// for. It is a copy, not a live handle, so the store may change underneath it on the next outbreak tick.
// Unity-free on purpose: the Runtime wrapper and the EditMode/offline tests link this file unchanged.

using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>One city's police force as of the last outbreak tick. Field order matches the public contract.</summary>
    public readonly struct CityPoliceView
    {
        public readonly int CityOrdinal;
        public readonly int Stations;
        public readonly int Officers;

        /// <summary>Officers <see cref="PersonState.Alive" /> or <see cref="PersonState.Sheltering" />.</summary>
        public readonly int OfficersAlive;

        /// <summary>Officers <see cref="PersonState.Infected" /> or <see cref="PersonState.Collapsed" />.</summary>
        public readonly int OfficersInfected;

        public readonly int OfficersTurned;
        public readonly int OfficersDead;

        public CityPoliceView(int cityOrdinal, int stations, int officers, int officersAlive, int officersInfected,
            int officersTurned, int officersDead)
        {
            CityOrdinal = cityOrdinal;
            Stations = stations;
            Officers = officers;
            OfficersAlive = officersAlive;
            OfficersInfected = officersInfected;
            OfficersTurned = officersTurned;
            OfficersDead = officersDead;
        }
    }

    /// <summary>One station's static row: the house it occupies and the world position the map/markers use.</summary>
    public readonly struct PoliceStationView
    {
        public readonly int StationIndex;
        public readonly string HouseId;
        public readonly float X;
        public readonly float Z;

        public PoliceStationView(int stationIndex, string houseId, float x, float z)
        {
            StationIndex = stationIndex;
            HouseId = houseId;
            X = x;
            Z = z;
        }
    }

    /// <summary>
    ///     Builds a <see cref="CityPoliceView" /> by walking the store once. Allocation-free, so the host may call
    ///     it from its per-tick cache refresh. Fled officers are not reported in the fields above.
    /// </summary>
    public static class CityPoliceViewBuilder
    {
        public static CityPoliceView Build(int cityOrdinal, int stations, PopulationStore store)
        {
            if (store == null) throw new ArgumentNullException(nameof(store));
            var officers = 0;
            var alive = 0;
            var infected = 0;
            var turned = 0;
            var dead = 0;
            var police = (byte)PersonOccupation.Police;
            for (var person = 0; person < store.PersonCount; person++)
            {
                if (store.Occupation[person] != police) continue;
                officers++;
                switch (store.State[person])
                {
                    case (int)PersonState.Alive:
                    case (int)PersonState.Sheltering:
                        alive++;
                        break;
                    case (int)PersonState.Infected:
                    case (int)PersonState.Collapsed:
                        infected++;
                        break;
                    case (int)PersonState.Turned:
                        turned++;
                        break;
                    case (int)PersonState.Dead:
                        dead++;
                        break;
                }
            }

            return new CityPoliceView(cityOrdinal, stations, officers, alive, infected, turned, dead);
        }
    }

    /// <summary>Resolves a station index into the house id and world position the read API returns.</summary>
    public static class PoliceStationViewBuilder
    {
        public static bool TryBuild(PoliceCityReport report, IReadOnlyList<HouseRecord> houses, int stationIndex,
            out PoliceStationView view)
        {
            view = default;
            if (report == null || houses == null) return false;
            if (stationIndex < 0 || stationIndex >= report.StationHouseIndices.Count) return false;
            var houseIndex = report.StationHouseIndices[stationIndex];
            if (houseIndex < 0 || houseIndex >= houses.Count) return false;
            var house = houses[houseIndex];
            view = new PoliceStationView(stationIndex, house.Id, house.X, house.Z);
            return true;
        }
    }
}
