// PopulationService.CityReadApi.cs
// Scope: the per-city outbreak read API (the Wanted/Police chat's view of how far a city has collapsed) and the
// ordinal lookup that maps a world XZ to a city. Views are cached per outbreak tick: a snapshot is recomputed on
// the first read after a tick fully drains, a restore, or an ownership eviction, and stays stable in between, so
// every caller in one window sees the same numbers. Nothing is allocated per call.

using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Population
{
    public sealed partial class PopulationService
    {
        private readonly CityOutbreakView[] _outbreakViews = new CityOutbreakView[PopulationIds.CityOrdinalLimit];
        private readonly int[] _outbreakCounts = new int[CityOutbreakViewBuilder.CountsLength];
        private readonly List<CityOutbreakRegion> _outbreakRegions = new(24);

        /// <summary>Bumped by every change that can move the counts; starts above the cache's initial stamp.</summary>
        private int _outbreakRevision = 1;

        private int _outbreakViewRevision;

        /// <summary>
        ///     Outbreak snapshot of one city. Counts are "as of the last outbreak tick": they are refreshed on the
        ///     first read after a tick completes, a restore, or an ownership eviction, and are stable in between.
        ///     False for an ordinal no city occupies.
        /// </summary>
        public bool TryGetCityOutbreak(int cityOrdinal, out CityOutbreakView view)
        {
            view = default;
            if (!PopulationIds.IsCityOrdinal(cityOrdinal)) return false;
            if (_cityByOrdinal[cityOrdinal] == null) return false;
            RefreshOutbreakViewsIfStale();
            view = _outbreakViews[cityOrdinal];
            return true;
        }

        /// <summary>
        ///     City whose padded settlement rectangle contains <paramref name="positionXZ" />, nearest centre on
        ///     overlap - the same rule and padding the assembler used to give houses to cities. False outside
        ///     every city; <paramref name="cityOrdinal" /> is -1 then.
        /// </summary>
        public bool TryGetCityOrdinalAt(Vector2 positionXZ, out int cityOrdinal)
        {
            return CityOutbreakLookup.TryFindNearest(_outbreakRegions, positionXZ.x, positionXZ.y, out cityOrdinal);
        }

        private void RefreshOutbreakViewsIfStale()
        {
            if (_outbreakViewRevision == _outbreakRevision) return;
            for (var i = 0; i < _cities.Count; i++)
            {
                var city = _cities[i];
                _outbreakViews[city.Ordinal] = CityOutbreakViewBuilder.Build(city.Ordinal, city.Id,
                    city.Settlement.Name, city.Store, _outbreakCounts);
            }

            _outbreakViewRevision = _outbreakRevision;
        }

        /// <summary>Called once when the scheduler has drained every city's tick, never per slice or per frame.</summary>
        private void OnOutbreakTickCompleted()
        {
            _outbreakRevision++;
        }

        /// <summary>A restore or an ownership eviction changed states outside an outbreak tick.</summary>
        private void OnOutbreakCountsChanged()
        {
            _outbreakRevision++;
        }

        /// <summary>Indexes a city's padded rectangle once, in bootstrap order; cleared with the ordinals.</summary>
        private void RegisterOutbreakRegion(CityRuntime city)
        {
            _outbreakRegions.Add(new CityOutbreakRegion(city.Ordinal, city.Settlement));
        }
    }
}
