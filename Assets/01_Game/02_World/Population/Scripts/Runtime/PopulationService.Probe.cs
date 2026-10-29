// PopulationService.Probe.cs
// Scope: read-only census helpers for the live probe (AgentScripts/ProbePopulation.cs). They walk the stores
// only when the probe asks, so they add no per-frame cost to the host.

using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>One assembled city as the live probe reports it.</summary>
    public struct PopulationCityCensus
    {
        public string Id;
        public string Name;
        public int Houses;
        public int ResidentialHouses;
        public int Persons;
        public int ResidentRecords;
    }

    public sealed partial class PopulationService
    {
        /// <summary>
        ///     Read-only per-city snapshot for the live probe: id, name, houses, residents. The probe needs this to
        ///     show the before/after city list; nothing in the host calls it during a tick.
        /// </summary>
        public void GetCityCensus(List<PopulationCityCensus> cities)
        {
            if (cities == null) return;
            cities.Clear();
            for (var city = 0; city < _cities.Count; city++)
            {
                var runtime = _cities[city];
                var store = runtime.Store;
                var residential = 0;
                for (var h = 0; h < runtime.Houses.Count; h++)
                    if (runtime.Houses[h].Residential) residential++;
                var residents = 0;
                for (var i = 0; i < store.PersonCount; i++)
                    if ((store.Flags[i] & (int)PersonFlags.Resident) != 0) residents++;
                cities.Add(new PopulationCityCensus
                {
                    Id = runtime.Id,
                    Name = runtime.Settlement.Name,
                    Houses = runtime.Houses.Count,
                    ResidentialHouses = residential,
                    Persons = store.PersonCount,
                    ResidentRecords = residents
                });
            }
        }

        /// <summary>
        ///     One line for the live probe: the same stray text the host logs once per bootstrap, including the
        ///     count, ids, nearest site and distance of houses past the attach limit.
        /// </summary>
        public string DescribeStrayReport()
        {
            return Strays == null ? "not bootstrapped" : Strays.Describe();
        }

        /// <summary>Records that live in a residential house of any city (every generated record is one).</summary>
        public int CountResidentRecords()        {
            return CountRecordsWithFlag((int)PersonFlags.Resident, false);
        }

        /// <summary>
        ///     Records that exist only as a daytime occupant with no home of their own. The generator always
        ///     flags a worker as a resident too, so a non-zero value here means a second record path exists.
        /// </summary>
        public int CountDaytimeOnlyRecords()
        {
            return CountRecordsWithFlag((int)PersonFlags.DaytimeOccupant, true);
        }

        private int CountRecordsWithFlag(int flag, bool excludeResident)
        {
            var resident = (int)PersonFlags.Resident;
            var count = 0;
            for (var city = 0; city < _cities.Count; city++)
            {
                var store = _cities[city].Store;
                for (var i = 0; i < store.PersonCount; i++)
                {
                    var flags = store.Flags[i];
                    if ((flags & flag) == 0) continue;
                    if (excludeResident && (flags & resident) != 0) continue;
                    count++;
                }
            }

            return count;
        }

        public int CountByState(PersonState state)
        {
            var wanted = (int)state;
            var count = 0;
            for (var city = 0; city < _cities.Count; city++)
            {
                var store = _cities[city].Store;
                for (var i = 0; i < store.PersonCount; i++)
                    if (store.State[i] == wanted) count++;
            }

            return count;
        }

        /// <summary>Fills <paramref name="counts" /> (length <see cref="PopulationStates.Count" />) for the probe.</summary>
        public void GetStateCounts(int[] counts)
        {
            System.Array.Clear(counts, 0, counts.Length);
            for (var city = 0; city < _cities.Count; city++)
            {
                var store = _cities[city].Store;
                for (var i = 0; i < store.PersonCount; i++)
                {
                    var state = store.State[i];
                    if (state >= 0 && state < counts.Length) counts[state]++;
                }
            }
        }
    }
}
