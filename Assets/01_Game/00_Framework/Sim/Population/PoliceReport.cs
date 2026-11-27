// PoliceReport.cs
// Scope: what police placement produced for one city, and the cross-city report the runtime logs from and the
// read API and popsim2d consume. Pure data: no Unity types, no per-query allocation. Nothing here is saved -
// stations and officers are derived from the world seed at generation.

using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>One city's derived police force: the station house indices and how many officers it fields.</summary>
    public sealed class PoliceCityReport
    {
        public string CityId { get; set; }
        public string CityName { get; set; }
        public int CityOrdinal { get; set; }

        /// <summary>Resident records the officer formula was evaluated with.</summary>
        public int Residents { get; set; }

        /// <summary>Officers actually marked, already capped at the eligible residents.</summary>
        public int Officers { get; set; }

        /// <summary>
        ///     Indices into this city's house list, in station order: the best candidate first, then the
        ///     farthest-point station, and so on. Empty when the city has no candidate.
        /// </summary>
        public List<int> StationHouseIndices { get; } = new();

        /// <summary>Number of stations; <see cref="StationHouseIndices" /> owns the list.</summary>
        public int Stations => StationHouseIndices.Count;

        public bool HasStation => StationHouseIndices.Count > 0;

        /// <summary>True when <paramref name="houseIndex" /> is one of this city's stations.</summary>
        public bool IsStation(int houseIndex)
        {
            for (var i = 0; i < StationHouseIndices.Count; i++)
                if (StationHouseIndices[i] == houseIndex) return true;
            return false;
        }
    }

    /// <summary>
    ///     Every city's <see cref="PoliceCityReport" /> plus the cities that had no station candidate, so the
    ///     host can log the missing force once per city instead of every tick.
    /// </summary>
    public sealed class PoliceReport
    {
        private readonly List<PoliceCityReport> _cities = new(24);

        /// <summary>Per city in bootstrap order; never null.</summary>
        public IReadOnlyList<PoliceCityReport> Cities => _cities;

        /// <summary>City names with zero stations, in bootstrap order. The host logs each one once.</summary>
        public List<string> CitiesWithoutStation { get; } = new();

        public int CityCount => _cities.Count;

        /// <summary>Stations across every added city.</summary>
        public int TotalStations
        {
            get
            {
                var total = 0;
                for (var i = 0; i < _cities.Count; i++) total += _cities[i].Stations;
                return total;
            }
        }

        /// <summary>Officers across every added city.</summary>
        public int TotalOfficers
        {
            get
            {
                var total = 0;
                for (var i = 0; i < _cities.Count; i++) total += _cities[i].Officers;
                return total;
            }
        }

        /// <summary>Adds one city's result and records it as station-less when it fielded no station.</summary>
        public void Add(PoliceCityReport city)
        {
            if (city == null) return;
            _cities.Add(city);
            if (!city.HasStation) CitiesWithoutStation.Add(city.CityName ?? city.CityId ?? "(unnamed)");
        }

        /// <summary>Report for a settlement id, or false when that id was never added.</summary>
        public bool TryGet(string cityId, out PoliceCityReport city)
        {
            city = null;
            if (string.IsNullOrEmpty(cityId)) return false;
            for (var i = 0; i < _cities.Count; i++)
            {
                if (!string.Equals(_cities[i].CityId, cityId, StringComparison.Ordinal)) continue;
                city = _cities[i];
                return true;
            }

            return false;
        }
    }
}
