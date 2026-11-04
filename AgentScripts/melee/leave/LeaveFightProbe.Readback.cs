// LeaveFightProbe.Readback.cs - the Unity Queue's before/after read: the population store and the Wanted
// state, raw, at Start before FindSquadMember/CreateProbeSquadMember (no probe subject exists yet) and
// again in Collect after DestroyOwned and before leave-probe.json is written. The point is a READ, not a
// code argument: the probe must show it left no population-store record and no Wanted record changed.
//
// Read-only calls only. The population side uses PopulationService's public census API (GetCityCensus,
// GetStateCounts, CountResidentRecords, CountDaytimeOnlyRecords, Persons) plus the real PopulationStore
// columns, reached through the service's private _cities list because the service exposes no public
// per-record enumerator. The Wanted side uses WantedService.WriteSave on a fresh WantedSaveData: that is
// the host's public whole-state capture (it calls WantedSystem.Capture internally); it writes no save
// file, touches no save-list, and does not change the Wanted system. No SaveManager / save-slot call.
//
// No pass boolean. A store or system that cannot be reached reads notAvailable with the reason, never a
// match. The per-field comparison is evidence; limits.md is the rule.
using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.Wanted;
using Zombera.Wanted.Host;
using Zombera.World.Population;

public static partial class LeaveFightProbe
{
    private const int ReadbackRowLimit = 64;
    private const ulong ReadbackFnvOffset = 14695981039346656037UL;
    private const ulong ReadbackFnvPrime = 1099511628211UL;

    private sealed class PopulationRead
    {
        public bool Available;
        public string Why = string.Empty;
        public bool ServicePresent;
        public bool Bootstrapped;
        public int CityCount = -1;
        public int Persons = -1;
        public int Residents = -1;
        public int DaytimeOnly = -1;
        public bool StoreReached;
        public string StoreWhy = string.Empty;
        public ulong IdentityDigest;
        public int IdentityPersons = -1;
        public int IdentityHouseholds = -1;
        public int[] StateCounts = Array.Empty<int>();
        public string CitiesJson = string.Empty;
    }

    private sealed class WantedRead
    {
        public bool Available;
        public string Why = string.Empty;
        public bool ServicePresent;
        public int PerpCount = -1;
        public int GroupCount = -1;
        public int ReportCount = -1;
        public ulong RecordsDigest;
        public ulong GroupsDigest;
        public ulong ReportsDigest;
        public int PlayerStars = -1;
        public int PlayerHeat = -1;
        public int PlayerPendingReports = -1;
        public bool PlayerAvailable;
        public string PerpsJson = string.Empty;
        public string GroupsJson = string.Empty;
        public string ReportsJson = string.Empty;
    }

    private static PopulationRead _readbackBeforePopulation, _readbackAfterPopulation;
    private static WantedRead _readbackBeforeWanted, _readbackAfterWanted;
    private static bool _readbackBeforeTaken, _readbackAfterTaken;
    private static int _readbackTildeCount = -1;
    private static string _readbackTildeNames = string.Empty;
    private static string _readbackTildeWhy = string.Empty;
    private static bool _readbackLeaveFightRootPresent;

    /// <summary>Start, before FindSquadMember/CreateProbeSquadMember: the population and Wanted baseline.</summary>
    private static void CaptureReadbackBaseline()
    {
        ResetReadback();
        CapturePlayerAutoCombatStart();
        _readbackBeforePopulation = ReadPopulationStore();
        _readbackBeforeWanted = ReadWantedState();
        _readbackBeforeTaken = true;
    }

    /// <summary>Collect, after DestroyOwned and before the report file: the end read plus the ~ root count.</summary>
    private static void CaptureReadbackEnd()
    {
        _readbackAfterPopulation = ReadPopulationStore();
        _readbackAfterWanted = ReadWantedState();
        _readbackAfterTaken = true;
        try { ReadTildeRoots(); }
        catch (Exception ex)
        {
            _readbackTildeCount = -1;
            _readbackTildeNames = string.Empty;
            _readbackLeaveFightRootPresent = false;
            _readbackTildeWhy = "~ root scan threw " + ex.GetType().Name + ": " + ex.Message;
        }
    }

    private static void ResetReadback()
    {
        _readbackBeforePopulation = null;
        _readbackAfterPopulation = null;
        _readbackBeforeWanted = null;
        _readbackAfterWanted = null;
        _readbackBeforeTaken = false;
        _readbackAfterTaken = false;
        _readbackTildeCount = -1;
        _readbackTildeNames = string.Empty;
        _readbackTildeWhy = string.Empty;
        _readbackLeaveFightRootPresent = false;
    }

    /// <summary>
    ///     Reads PopulationService's own census and then the per-record stores behind its private city list.
    ///     The public census is always tried first; the store digest is additional evidence, never a
    ///     substitute for the public read.
    /// </summary>
    private static PopulationRead ReadPopulationStore()
    {
        var read = new PopulationRead();
        try
        {
            var service = PopulationService.Instance;
            read.ServicePresent = service != null;
            if (service == null)
            {
                read.Why = "PopulationService.Instance is null (host not installed this session)";
                return read;
            }

            read.Bootstrapped = service.IsBootstrapped;
            read.CityCount = service.CityCount;
            read.Persons = service.Persons;
            read.Residents = service.CountResidentRecords();
            read.DaytimeOnly = service.CountDaytimeOnlyRecords();
            read.StateCounts = new int[PopulationStates.Count];
            service.GetStateCounts(read.StateCounts);
            read.CitiesJson = CensusJson(service);
            if (!service.IsBootstrapped)
            {
                read.Why = "PopulationService present but not bootstrapped; the population store is not reachable";
                return read;
            }
            read.Available = true;

            var cities = ReadCityList(service, out var listWhy);
            if (cities == null)
            {
                read.StoreWhy = listWhy;
                return read;
            }

            read.StoreReached = DigestStores(cities, read, out var digest);
            if (read.StoreReached) read.IdentityDigest = digest;
        }
        catch (Exception ex)
        {
            read.Available = false;
            read.Why = "population read threw " + ex.GetType().Name + ": " + ex.Message;
        }
        return read;
    }

    /// <summary>
    ///     PopulationService has no public per-record enumerator. Its private _cities list is the only route
    ///     to the real PopulationStore instances; the store's columns are public. Missing/renamed field is
    ///     reported as notAvailable, not as a match.
    /// </summary>
    private static IList ReadCityList(PopulationService service, out string why)
    {
        why = string.Empty;
        var field = typeof(PopulationService).GetField("_cities",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (field == null)
        {
            why = "PopulationService._cities private field not present; per-record store not reachable";
            return null;
        }
        var list = field.GetValue(service) as IList;
        if (list == null)
        {
            why = "PopulationService._cities is null or not an IList; per-record store not reachable";
            return null;
        }
        return list;
    }

    /// <summary>
    ///     Stable digest over the record fields a survivor spawn or a KO could add, remove or rewrite:
    ///     PersonCount, CityOrdinal, PersonId, HouseholdId, HomeHouseId, BodyId, WorkHouse, Occupation and
    ///     the household structure (HouseholdHouseId, MemberStart, MemberCount, Barricaded). State, CellId,
    ///     X, Z, RiseAt, Flags and SummaryState are deliberately excluded: the outbreak step mutates them
    ///     every tick, so they cannot be a stable readback. They stay in the raw json as context.
    /// </summary>
    private static bool DigestStores(IList cities, PopulationRead read, out ulong digest)
    {
        digest = ReadbackFnvOffset;
        try
        {
            var persons = 0;
            var households = 0;
            for (var c = 0; c < cities.Count; c++)
            {
                var city = cities[c];
                if (city == null)
                {
                    read.StoreWhy = "city " + c + " is null; per-record store not reachable";
                    return false;
                }

                var storeField = city.GetType().GetField("Store",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                var store = storeField != null ? storeField.GetValue(city) as PopulationStore : null;
                if (store == null)
                {
                    read.StoreWhy = "city " + c + ".Store field not readable; per-record store not reachable";
                    return false;
                }

                Feed(ref digest, store.CityOrdinal);
                Feed(ref digest, store.PersonCount);
                Feed(ref digest, store.HouseholdCount);
                for (var i = 0; i < store.PersonCount; i++)
                {
                    Feed(ref digest, store.PersonId[i]);
                    Feed(ref digest, store.HouseholdId[i]);
                    Feed(ref digest, store.HomeHouseId[i]);
                    Feed(ref digest, store.BodyId[i]);
                    Feed(ref digest, store.WorkHouse[i]);
                    Feed(ref digest, store.Occupation[i]);
                }
                for (var h = 0; h < store.HouseholdCount; h++)
                {
                    Feed(ref digest, store.HouseholdHouseId[h]);
                    Feed(ref digest, store.MemberStart[h]);
                    Feed(ref digest, store.MemberCount[h]);
                    Feed(ref digest, store.Barricaded[h] ? 1 : 0);
                }
                persons += store.PersonCount;
                households += store.HouseholdCount;
            }

            read.IdentityPersons = persons;
            read.IdentityHouseholds = households;
            return true;
        }
        catch (Exception ex)
        {
            read.StoreWhy = "store digest threw " + ex.GetType().Name + ": " + ex.Message;
            return false;
        }
    }

    /// <summary>
    ///     WantedService.WriteSave into a fresh DTO is the host's public whole-state capture. It calls
    ///     WantedSystem.Capture, writes no file and touches no save-list. The DTO fields are the raw api:
    ///     perpetrator count/heat/stars/phase, crime groups, and pending reports.
    /// </summary>
    private static WantedRead ReadWantedState()
    {
        var read = new WantedRead();
        try
        {
            var service = WantedService.Instance;
            read.ServicePresent = service != null;
            if (service == null)
            {
                read.Why = "WantedService.Instance is null (host not installed this session)";
                return read;
            }

            var data = new WantedSaveData();
            service.WriteSave(data);
            if (!data.hasData)
            {
                read.Why = "WantedService.WriteSave returned an empty capture (host not initialised); Wanted state not reachable";
                return read;
            }
            read.PerpCount = data.perpCount;
            read.GroupCount = data.groupCount;
            read.ReportCount = data.reportCount;
            read.PerpsJson = PerpsJson(data);
            read.GroupsJson = GroupsJson(data);
            read.ReportsJson = ReportsJson(data);
            read.RecordsDigest = DigestPerps(data);
            read.GroupsDigest = DigestGroups(data);
            read.ReportsDigest = DigestReports(data);

            if (_player != null && service.TryGetStatus(_player, out var status))
            {
                read.PlayerStars = status.Stars;
                read.PlayerHeat = status.Heat;
                read.PlayerPendingReports = status.PendingReports;
                read.PlayerAvailable = true;
            }
            else if (_player != null)
            {
                read.PlayerStars = 0;
                read.PlayerHeat = 0;
                read.PlayerPendingReports = 0;
                read.PlayerAvailable = true;
            }
            read.Available = true;
        }
        catch (Exception ex)
        {
            read.Available = false;
            read.Why = "wanted read threw " + ex.GetType().Name + ": " + ex.Message;
        }
        return read;
    }

    private static ulong DigestPerps(WantedSaveData data)
    {
        var hash = ReadbackFnvOffset;
        if (data.perpetrators == null) return hash;
        var count = Math.Min(data.perpCount, data.perpetrators.Length);
        for (var i = 0; i < count; i++)
        {
            var p = data.perpetrators[i];
            Feed(ref hash, (int)(p.Key & 0xFFFFFFFF));
            Feed(ref hash, (int)(p.Key >> 32));
            Feed(ref hash, p.Heat);
            Feed(ref hash, p.Stars);
            Feed(ref hash, (int)p.Phase);
            Feed(ref hash, p.Presence);
            Feed(ref hash, p.PackageStars);
            Feed(ref hash, p.Cars);
            Feed(ref hash, p.Officers);
            Feed(ref hash, p.ArmedResponse ? 1 : 0);
            Feed(ref hash, p.HasKnown ? 1 : 0);
        }
        return hash;
    }

    private static ulong DigestGroups(WantedSaveData data)
    {
        var hash = ReadbackFnvOffset;
        if (data.groups == null) return hash;
        var count = Math.Min(data.groupCount, data.groups.Length);
        for (var i = 0; i < count; i++)
        {
            var g = data.groups[i];
            Feed(ref hash, (int)(g.TargetKey & 0xFFFFFFFF));
            Feed(ref hash, (int)(g.TargetKey >> 32));
            Feed(ref hash, (int)g.Crime);
            Feed(ref hash, (int)(g.VictimKey & 0xFFFFFFFF));
            Feed(ref hash, (int)(g.VictimKey >> 32));
            Feed(ref hash, g.ActCount);
            Feed(ref hash, g.ExtraHeat);
            Feed(ref hash, g.Reported ? 1 : 0);
            Feed(ref hash, g.Closed ? 1 : 0);
            Feed(ref hash, g.GraceActive ? 1 : 0);
            Feed(ref hash, g.HouseIdAtOpen);
        }
        return hash;
    }

    private static ulong DigestReports(WantedSaveData data)
    {
        var hash = ReadbackFnvOffset;
        if (data.reports == null) return hash;
        var count = Math.Min(data.reportCount, data.reports.Length);
        for (var i = 0; i < count; i++)
        {
            var r = data.reports[i];
            Feed(ref hash, (int)r.Sequence);
            Feed(ref hash, (int)(r.ObserverKey & 0xFFFFFFFF));
            Feed(ref hash, (int)(r.ObserverKey >> 32));
            Feed(ref hash, (int)(r.TargetKey & 0xFFFFFFFF));
            Feed(ref hash, (int)(r.TargetKey >> 32));
            Feed(ref hash, (int)r.Crime);
            Feed(ref hash, (int)r.Path);
            Feed(ref hash, r.Started ? 1 : 0);
        }
        return hash;
    }

    private static void Feed(ref ulong hash, int value)
    {
        unchecked
        {
            hash ^= (uint)value;
            hash *= ReadbackFnvPrime;
            hash ^= 0x9E3779B97F4A7C15UL;
            hash *= ReadbackFnvPrime;
        }
    }

    /// <summary>Counts every loaded root whose name starts with '~' after teardown; ~LeaveFightProbe is named.</summary>
    private static void ReadTildeRoots()
    {
        var count = 0;
        var names = new StringBuilder(128);
        var objects = Resources.FindObjectsOfTypeAll<GameObject>();
        for (var i = 0; i < objects.Length; i++)
        {
            var go = objects[i];
            if (go == null || go.transform == null || go.transform.parent != null) continue;
            if (!go.scene.IsValid() || !go.scene.isLoaded) continue;
            var name = go.name;
            if (string.IsNullOrEmpty(name) || name[0] != '~') continue;
            count++;
            if (name == "~LeaveFightProbe") _readbackLeaveFightRootPresent = true;
            if (count <= ReadbackRowLimit)
            {
                if (names.Length > 0) names.Append(',');
                names.Append('"').Append(Escape(name)).Append('"');
            }
        }
        _readbackTildeCount = count;
        _readbackTildeNames = names.ToString();
    }
}
