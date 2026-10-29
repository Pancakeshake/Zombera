// PopulationService.PoliceReadApi.cs
// Scope: the per-city police read API (the Wanted/Police layer's view of the force) and the once-per-bootstrap
// log for a city that has no station candidate. Views are cached per outbreak tick exactly like
// CityOutbreakView: a snapshot is recomputed on the first read after a tick fully drains, a restore, or an
// ownership eviction, and stays stable in between. Nothing is allocated per call, and no record is mutated here.

using UnityEngine;

namespace Zombera.World.Population
{
    public sealed partial class PopulationService
    {
        private readonly CityPoliceView[] _policeViews = new CityPoliceView[PopulationIds.CityOrdinalLimit];
        private int _policeViewRevision;

        /// <summary>Derived stations and officer counts for every bootstrapped city; logged at bootstrap.</summary>
        public PoliceReport Police { get; private set; }

        /// <summary>
        ///     Police snapshot of one city, "as of the last outbreak tick". <see cref="CityPoliceView.OfficersAlive" />
        ///     counts Alive + Sheltering. False for an ordinal no city occupies.
        /// </summary>
        public bool TryGetCityPolice(int cityOrdinal, out CityPoliceView view)
        {
            view = default;
            if (!PopulationIds.IsCityOrdinal(cityOrdinal)) return false;
            if (_cityByOrdinal[cityOrdinal] == null) return false;
            RefreshPoliceViewsIfStale();
            view = _policeViews[cityOrdinal];
            return true;
        }

        /// <summary>
        ///     Station row for a city's zero-based station index. Stations are static after bootstrap, so this
        ///     reads the city's <see cref="PoliceCityReport" /> directly. False for an unknown city or index.
        /// </summary>
        public bool TryGetPoliceStation(int cityOrdinal, int stationIndex, out PoliceStationView station)
        {
            station = default;
            if (!PopulationIds.IsCityOrdinal(cityOrdinal)) return false;
            var city = _cityByOrdinal[cityOrdinal];
            if (city == null) return false;
            return PoliceStationViewBuilder.TryBuild(city.Police, city.Houses, stationIndex, out station);
        }

        private void RefreshPoliceViewsIfStale()
        {
            if (_policeViewRevision == _outbreakRevision) return;
            for (var i = 0; i < _cities.Count; i++)
            {
                var city = _cities[i];
                var stations = city.Police == null ? 0 : city.Police.Stations;
                _policeViews[city.Ordinal] = CityPoliceViewBuilder.Build(city.Ordinal, stations, city.Store);
            }

            _policeViewRevision = _outbreakRevision;
        }

        /// <summary>Starts a fresh report for a new bootstrap; the previous world's cities must not linger.</summary>
        private void ResetPoliceReport()
        {
            Police = new PoliceReport();
            _policeViewRevision = 0;
        }

        private void AddPoliceCity(PoliceCityReport city)
        {
            if (Police == null) Police = new PoliceReport();
            Police.Add(city);
        }

        /// <summary>
        ///     One log line per city that fielded no station. Called once per bootstrap, never per tick, so a
        ///     city without a station cannot flood the console.
        /// </summary>
        private void LogCitiesWithoutStation()
        {
            if (Police == null) return;
            for (var i = 0; i < Police.CitiesWithoutStation.Count; i++)
            {
                Debug.Log("[Population] city '" + Police.CitiesWithoutStation[i] +
                          "' has no police station candidate; it has no police response.", this);
            }
        }
    }
}
