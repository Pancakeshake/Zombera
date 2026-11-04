// LeaveFightProbe.Readback.Json.cs - the readback's JSON writers and per-field comparison. Split from
// LeaveFightProbe.Readback.cs so each authored partial stays under 500 lines. No pass boolean; the
// comparison is evidence and limits.md is the rule.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Zombera.Wanted;
using Zombera.Wanted.Host;
using Zombera.World.Population;

public static partial class LeaveFightProbe
{
    private static string CensusJson(PopulationService service)
    {
        var cities = new List<PopulationCityCensus>(24);
        service.GetCityCensus(cities);
        var b = new StringBuilder(256);
        for (var i = 0; i < cities.Count; i++)
        {
            if (i > 0) b.Append(',');
            var c = cities[i];
            b.Append("{\"id\":\"").Append(Escape(c.Id)).Append("\",\"name\":\"").Append(Escape(c.Name))
                .Append("\",\"houses\":").Append(c.Houses)
                .Append(",\"residentialHouses\":").Append(c.ResidentialHouses)
                .Append(",\"persons\":").Append(c.Persons)
                .Append(",\"residents\":").Append(c.ResidentRecords).Append('}');
        }
        return b.ToString();
    }

    private static string PerpsJson(WantedSaveData data)
    {
        var b = new StringBuilder(512);
        if (data.perpetrators == null) return b.ToString();
        var count = Math.Min(data.perpCount, data.perpetrators.Length);
        for (var i = 0; i < count && i < ReadbackRowLimit; i++)
        {
            var p = data.perpetrators[i];
            if (i > 0) b.Append(',');
            b.Append("{\"key\":\"").Append(p.Key.ToString(CultureInfo.InvariantCulture))
                .Append("\",\"heat\":").Append(p.Heat)
                .Append(",\"stars\":").Append(p.Stars)
                .Append(",\"phase\":\"").Append(p.Phase).Append('"')
                .Append(",\"presence\":").Append(p.Presence)
                .Append(",\"knownX\":").Append(F(p.KnownX))
                .Append(",\"knownZ\":").Append(F(p.KnownZ))
                .Append(",\"hasKnown\":").Append(p.HasKnown ? "true" : "false")
                .Append(",\"packageStars\":").Append(p.PackageStars)
                .Append(",\"cars\":").Append(p.Cars)
                .Append(",\"officers\":").Append(p.Officers)
                .Append(",\"armedResponse\":").Append(p.ArmedResponse ? "true" : "false")
                .Append(",\"arrivalAt\":").Append(F(p.ArrivalAt))
                .Append(",\"searchStart\":").Append(F(p.SearchStart))
                .Append(",\"searchUntil\":").Append(F(p.SearchUntil))
                .Append(",\"cooldownAt\":").Append(F(p.CooldownAt))
                .Append(",\"cooldownEntryStars\":").Append(p.CooldownEntryStars)
                .Append(",\"memoryStars\":").Append(p.MemoryStars)
                .Append(",\"memoryExpiry\":").Append(F(p.MemoryExpiry)).Append('}');
        }
        return b.ToString();
    }

    private static string GroupsJson(WantedSaveData data)
    {
        var b = new StringBuilder(512);
        if (data.groups == null) return b.ToString();
        var count = Math.Min(data.groupCount, data.groups.Length);
        for (var i = 0; i < count && i < ReadbackRowLimit; i++)
        {
            var g = data.groups[i];
            if (i > 0) b.Append(',');
            b.Append("{\"targetKey\":\"").Append(g.TargetKey.ToString(CultureInfo.InvariantCulture))
                .Append("\",\"crime\":\"").Append(g.Crime)
                .Append("\",\"victimKey\":\"").Append(g.VictimKey.ToString(CultureInfo.InvariantCulture))
                .Append("\",\"actCount\":").Append(g.ActCount)
                .Append(",\"storedActs\":").Append(g.StoredActs)
                .Append(",\"extraHeat\":").Append(g.ExtraHeat)
                .Append(",\"extraApplied\":").Append(g.ExtraApplied)
                .Append(",\"reported\":").Append(g.Reported ? "true" : "false")
                .Append(",\"closed\":").Append(g.Closed ? "true" : "false")
                .Append(",\"graceActive\":").Append(g.GraceActive ? "true" : "false")
                .Append(",\"graceUntil\":").Append(F(g.GraceUntil))
                .Append(",\"houseIdAtOpen\":").Append(g.HouseIdAtOpen).Append('}');
        }
        return b.ToString();
    }

    private static string ReportsJson(WantedSaveData data)
    {
        var b = new StringBuilder(512);
        if (data.reports == null) return b.ToString();
        var count = Math.Min(data.reportCount, data.reports.Length);
        for (var i = 0; i < count && i < ReadbackRowLimit; i++)
        {
            var r = data.reports[i];
            if (i > 0) b.Append(',');
            b.Append("{\"sequence\":").Append(r.Sequence)
                .Append(",\"observerKey\":\"").Append(r.ObserverKey.ToString(CultureInfo.InvariantCulture))
                .Append("\",\"targetKey\":\"").Append(r.TargetKey.ToString(CultureInfo.InvariantCulture))
                .Append("\",\"crime\":\"").Append(r.Crime)
                .Append("\",\"path\":\"").Append(r.Path)
                .Append("\",\"started\":").Append(r.Started ? "true" : "false")
                .Append(",\"completeAt\":").Append(F(r.CompleteAt))
                .Append(",\"crimeX\":").Append(F(r.CrimeX))
                .Append(",\"crimeZ\":").Append(F(r.CrimeZ)).Append('}');
        }
        return b.ToString();
    }

    /// <summary>readback block: before, after, per-field comparison, the ~ root count and the raw auto-engage read.</summary>
    private static string ReadbackJson()
    {
        // The end read is taken here, immediately before the file is written, so the report always carries
        // the value read back from the live component (p8 never writes `enabled`, so this is a pure read).
        EnsurePlayerAutoCombatReadBack();
        var json = new StringBuilder(6144);
        json.AppendLine("{");
        json.AppendLine("    \"rule\": \"limits.md; no pass boolean; notAvailable is a gap, never a match\",");
        json.AppendLine("    \"baseline\": \"Start, before FindSquadMember or CreateProbeSquadMember (no probe subject exists yet)\",");
        json.AppendLine("    \"end\": \"Collect, after DestroyOwned and before this report\",");
        json.AppendLine("    \"before\": " + ReadPairJson(_readbackBeforePopulation, _readbackBeforeWanted) + ",");
        json.AppendLine("    \"after\": " + ReadPairJson(_readbackAfterPopulation, _readbackAfterWanted) + ",");
        json.AppendLine("    \"squadAutoEngage\": " + SquadAutoEngageJson() + ",");
        json.AppendLine("    \"fields\": [");
        var fields = BuildFieldComparisons();
        for (var i = 0; i < fields.Count; i++) json.AppendLine("      " + fields[i] + (i < fields.Count - 1 ? "," : ""));
        json.AppendLine("    ],");
        json.AppendLine("    \"tildeRoots\": " + TildeRootsJson());
        json.Append("  }");
        return json.ToString();
    }

    /// <summary>
    ///     Raw `enabled` for every SquadAutoEngage on the player, Start vs end. No write: a mismatch or a
    ///     destroyed/missing component fails the safety gate (limits.md).
    /// </summary>
    private static string SquadAutoEngageJson()
    {
        var b = new StringBuilder(512);
        var unchanged = 0;
        var changed = 0;
        var destroyed = 0;
        var missing = 0;
        for (var i = 0; i < _playerAutoCombatReadbacks.Count; i++)
        {
            switch (_playerAutoCombatReadbacks[i].State)
            {
                case "unchanged": unchanged++; break;
                case "changed": changed++; break;
                case "destroyed": destroyed++; break;
                default: missing++; break;
            }
        }
        var gate = _playerAutoCombatReadBackDone && _playerAutoCombat.Count > 0 &&
                   _playerAutoCombatReadbacks.Count == _playerAutoCombat.Count &&
                   unchanged == _playerAutoCombatReadbacks.Count;
        b.Append("{\"found\":").Append(_playerAutoCombat.Count)
            .Append(",\"readBack\":").Append(Bool(_playerAutoCombatReadBackDone))
            .Append(",\"unchanged\":").Append(unchanged)
            .Append(",\"changed\":").Append(changed)
            .Append(",\"destroyed\":").Append(destroyed)
            .Append(",\"missing\":").Append(missing)
            .Append(",\"safetyGate\":").Append(Bool(gate))
            .Append(",\"components\":[");
        for (var i = 0; i < _playerAutoCombatReadbacks.Count; i++)
        {
            var c = _playerAutoCombatReadbacks[i];
            if (i > 0) b.Append(',');
            b.Append("{\"component\":\"").Append(Escape(c.Component))
                .Append("\",\"instanceId\":").Append(c.InstanceId)
                .Append(",\"enabledAtStart\":\"").Append(c.EnabledAtStart)
                .Append("\",\"enabledAtEnd\":\"").Append(c.EnabledAtEnd)
                .Append("\",\"state\":\"").Append(c.State).Append("\"}");
        }
        b.Append("]}");
        return b.ToString();
    }

    private static string ReadPairJson(PopulationRead population, WantedRead wanted)
    {
        return "{ \"population\": " + PopulationJson(population) + ", \"wanted\": " + WantedJson(wanted) + " }";
    }

    private static string PopulationJson(PopulationRead read)
    {
        if (read == null) return "{\"status\":\"notAvailable\",\"why\":\"read not taken\"}";
        var b = new StringBuilder(1024);
        b.Append("{\"status\":\"").Append(read.Available ? "ok" : "notAvailable")
            .Append("\",\"why\":\"").Append(Escape(read.Why))
            .Append("\",\"servicePresent\":").Append(read.ServicePresent ? "true" : "false")
            .Append(",\"bootstrapped\":").Append(read.Bootstrapped ? "true" : "false")
            .Append(",\"cityCount\":").Append(read.CityCount)
            .Append(",\"persons\":").Append(read.Persons)
            .Append(",\"residentRecords\":").Append(read.Residents)
            .Append(",\"daytimeOnlyRecords\":").Append(read.DaytimeOnly)
            .Append(",\"storeReached\":").Append(read.StoreReached ? "true" : "false")
            .Append(",\"storeWhy\":\"").Append(Escape(read.StoreWhy))
            .Append("\",\"identityDigest\":\"0x").Append(read.IdentityDigest.ToString("x16", CultureInfo.InvariantCulture))
            .Append("\",\"identityPersons\":").Append(read.IdentityPersons)
            .Append(",\"identityHouseholds\":").Append(read.IdentityHouseholds)
            .Append(",\"stateCounts\":{");
        for (var i = 0; i < read.StateCounts.Length; i++)
        {
            if (i > 0) b.Append(',');
            b.Append('"').Append(PopulationStates.Name(i)).Append("\":").Append(read.StateCounts[i]);
        }
        b.Append("},\"stateCountsNote\":\"raw context only; the outbreak step mutates State every tick, so it is not in the identity digest\"")
            .Append(",\"cities\":[").Append(read.CitiesJson).Append("]}");
        return b.ToString();
    }

    private static string WantedJson(WantedRead read)
    {
        if (read == null) return "{\"status\":\"notAvailable\",\"why\":\"read not taken\"}";
        var b = new StringBuilder(768);
        b.Append("{\"status\":\"").Append(read.Available ? "ok" : "notAvailable")
            .Append("\",\"why\":\"").Append(Escape(read.Why))
            .Append("\",\"servicePresent\":").Append(read.ServicePresent ? "true" : "false")
            .Append(",\"heatScope\":\"per perpetrator; the Wanted api exposes no per-faction heat\"")
            .Append(",\"perpCount\":").Append(read.PerpCount)
            .Append(",\"groupCount\":").Append(read.GroupCount)
            .Append(",\"reportCount\":").Append(read.ReportCount)
            .Append(",\"recordsDigest\":\"0x").Append(read.RecordsDigest.ToString("x16", CultureInfo.InvariantCulture))
            .Append("\",\"groupsDigest\":\"0x").Append(read.GroupsDigest.ToString("x16", CultureInfo.InvariantCulture))
            .Append("\",\"reportsDigest\":\"0x").Append(read.ReportsDigest.ToString("x16", CultureInfo.InvariantCulture))
            .Append("\",\"player\":{\"stars\":").Append(read.PlayerStars)
            .Append(",\"heat\":").Append(read.PlayerHeat)
            .Append(",\"pendingReports\":").Append(read.PlayerPendingReports)
            .Append(",\"available\":").Append(read.PlayerAvailable ? "true" : "false").Append('}')
            .Append(",\"perpetrators\":[").Append(read.PerpsJson).Append(']')
            .Append(",\"groups\":[").Append(read.GroupsJson).Append(']')
            .Append(",\"reports\":[").Append(read.ReportsJson).Append(']')
            .Append(",\"perpetratorsTruncated\":").Append(read.PerpCount > ReadbackRowLimit ? "true" : "false")
            .Append(",\"groupsTruncated\":").Append(read.GroupCount > ReadbackRowLimit ? "true" : "false")
            .Append(",\"reportsTruncated\":").Append(read.ReportCount > ReadbackRowLimit ? "true" : "false")
            .Append('}');
        return b.ToString();
    }

    private static string TildeRootsJson()
    {
        if (!_readbackAfterTaken)
            return "{\"status\":\"notAvailable\",\"why\":\"end read was not taken (Start refused or run aborted before Collect)\"}";
        if (!string.IsNullOrEmpty(_readbackTildeWhy))
            return "{\"status\":\"notAvailable\",\"why\":\"" + Escape(_readbackTildeWhy) + "\"}";
        return "{\"status\":\"ok\",\"readAt\":\"after DestroyOwned, before report\",\"count\":" +
               _readbackTildeCount + ",\"names\":[" + _readbackTildeNames + "],\"leaveFightProbePresent\":" +
               (_readbackLeaveFightRootPresent ? "true" : "false") + "}";
    }

    private static List<string> BuildFieldComparisons()
    {
        var fields = new List<string>(24);
        var pb = _readbackBeforePopulation;
        var pa = _readbackAfterPopulation;
        var pOk = pb != null && pb.Available && pa != null && pa.Available;
        var pWhy = pOk ? null : UnavailableWhy(pb, pa);
        var pSvcOk = pb != null && pa != null && pb.ServicePresent && pa.ServicePresent;

        AddInt(fields, "population.servicePresent", pb != null ? (pb.ServicePresent ? 1 : 0) : (int?)null,
            pa != null ? (pa.ServicePresent ? 1 : 0) : (int?)null, pSvcOk, pWhy);
        AddInt(fields, "population.bootstrapped", pb != null ? (pb.Bootstrapped ? 1 : 0) : (int?)null,
            pa != null ? (pa.Bootstrapped ? 1 : 0) : (int?)null, pOk, pWhy);
        AddInt(fields, "population.cityCount", pOk ? pb.CityCount : (int?)null, pOk ? pa.CityCount : (int?)null,
            pOk, pWhy);
        AddInt(fields, "population.persons", pOk ? pb.Persons : (int?)null, pOk ? pa.Persons : (int?)null, pOk, pWhy);
        AddInt(fields, "population.residentRecords", pOk ? pb.Residents : (int?)null,
            pOk ? pa.Residents : (int?)null, pOk, pWhy);
        AddInt(fields, "population.daytimeOnlyRecords", pOk ? pb.DaytimeOnly : (int?)null,
            pOk ? pa.DaytimeOnly : (int?)null, pOk, pWhy);

        var storeOk = pOk && pb.StoreReached && pa.StoreReached;
        var storeWhy = storeOk ? null : StoreUnavailableWhy(pb, pa);
        AddInt(fields, "population.storeReached", pb != null ? (pb.StoreReached ? 1 : 0) : (int?)null,
            pa != null ? (pa.StoreReached ? 1 : 0) : (int?)null, storeOk, storeWhy);
        AddText(fields, "population.identityDigest",
            storeOk ? "0x" + pb.IdentityDigest.ToString("x16", CultureInfo.InvariantCulture) : null,
            storeOk ? "0x" + pa.IdentityDigest.ToString("x16", CultureInfo.InvariantCulture) : null,
            storeOk, storeWhy);
        AddInt(fields, "population.identityPersons", storeOk ? pb.IdentityPersons : (int?)null,
            storeOk ? pa.IdentityPersons : (int?)null, storeOk, storeWhy);
        AddInt(fields, "population.identityHouseholds", storeOk ? pb.IdentityHouseholds : (int?)null,
            storeOk ? pa.IdentityHouseholds : (int?)null, storeOk, storeWhy);

        var wb = _readbackBeforeWanted;
        var wa = _readbackAfterWanted;
        var wOk = wb != null && wb.Available && wa != null && wa.Available;
        var wWhy = wOk ? null : UnavailableWhy(wb, wa);
        var wSvcOk = wb != null && wa != null && wb.ServicePresent && wa.ServicePresent;
        var playerOk = wOk && wb.PlayerAvailable && wa.PlayerAvailable;
        var playerWhy = playerOk ? null : PlayerUnavailableWhy(wb, wa, wWhy);
        AddInt(fields, "wanted.servicePresent", wb != null ? (wb.ServicePresent ? 1 : 0) : (int?)null,
            wa != null ? (wa.ServicePresent ? 1 : 0) : (int?)null, wSvcOk, wWhy);
        AddInt(fields, "wanted.perpCount", wOk ? wb.PerpCount : (int?)null, wOk ? wa.PerpCount : (int?)null, wOk, wWhy);
        AddInt(fields, "wanted.groupCount", wOk ? wb.GroupCount : (int?)null, wOk ? wa.GroupCount : (int?)null, wOk,
            wWhy);
        AddInt(fields, "wanted.reportCount", wOk ? wb.ReportCount : (int?)null, wOk ? wa.ReportCount : (int?)null,
            wOk, wWhy);
        AddText(fields, "wanted.recordsDigest",
            wOk ? "0x" + wb.RecordsDigest.ToString("x16", CultureInfo.InvariantCulture) : null,
            wOk ? "0x" + wa.RecordsDigest.ToString("x16", CultureInfo.InvariantCulture) : null, wOk, wWhy);
        AddText(fields, "wanted.groupsDigest",
            wOk ? "0x" + wb.GroupsDigest.ToString("x16", CultureInfo.InvariantCulture) : null,
            wOk ? "0x" + wa.GroupsDigest.ToString("x16", CultureInfo.InvariantCulture) : null, wOk, wWhy);
        AddText(fields, "wanted.reportsDigest",
            wOk ? "0x" + wb.ReportsDigest.ToString("x16", CultureInfo.InvariantCulture) : null,
            wOk ? "0x" + wa.ReportsDigest.ToString("x16", CultureInfo.InvariantCulture) : null, wOk, wWhy);
        AddInt(fields, "wanted.playerStars", playerOk ? wb.PlayerStars : (int?)null,
            playerOk ? wa.PlayerStars : (int?)null, playerOk, playerWhy);
        AddInt(fields, "wanted.playerHeat", playerOk ? wb.PlayerHeat : (int?)null,
            playerOk ? wa.PlayerHeat : (int?)null, playerOk, playerWhy);
        AddInt(fields, "wanted.playerPendingReports", playerOk ? wb.PlayerPendingReports : (int?)null,
            playerOk ? wa.PlayerPendingReports : (int?)null, playerOk, playerWhy);
        return fields;
    }

    private static void AddInt(List<string> fields, string name, int? before, int? after, bool ok, string why)
    {
        var state = !ok || !before.HasValue || !after.HasValue ? "notAvailable"
            : before.Value == after.Value ? "match" : "differs";
        fields.Add("{\"name\":\"" + name + "\",\"before\":" + IntOrNull(before) + ",\"after\":" + IntOrNull(after) +
                   ",\"state\":\"" + state + "\"" + (string.IsNullOrEmpty(why) ? "" : ",\"why\":\"" + Escape(why) + "\"") +
                   "}");
    }

    private static void AddText(List<string> fields, string name, string before, string after, bool ok, string why)
    {
        var state = !ok || before == null || after == null ? "notAvailable"
            : string.Equals(before, after, StringComparison.Ordinal) ? "match" : "differs";
        fields.Add("{\"name\":\"" + name + "\",\"before\":" + TextOrNull(before) + ",\"after\":" + TextOrNull(after) +
                   ",\"state\":\"" + state + "\"" + (string.IsNullOrEmpty(why) ? "" : ",\"why\":\"" + Escape(why) + "\"") +
                   "}");
    }

    private static string UnavailableWhy(PopulationRead before, PopulationRead after)
    {
        if (before == null) return "baseline read not taken";
        if (!before.Available) return before.Why;
        if (after == null) return "end read not taken (Start refused or run aborted before Collect)";
        if (!after.Available) return after.Why;
        return null;
    }

    private static string UnavailableWhy(WantedRead before, WantedRead after)
    {
        if (before == null) return "baseline read not taken";
        if (!before.Available) return before.Why;
        if (after == null) return "end read not taken (Start refused or run aborted before Collect)";
        if (!after.Available) return after.Why;
        return null;
    }

    private static string PlayerUnavailableWhy(WantedRead before, WantedRead after, string wantedWhy)
    {
        if (!string.IsNullOrEmpty(wantedWhy)) return wantedWhy;
        if (before != null && !before.PlayerAvailable) return "player unit not captured at the baseline read";
        if (after != null && !after.PlayerAvailable) return "player unit not captured at the end read";
        return null;
    }

    private static string StoreUnavailableWhy(PopulationRead before, PopulationRead after)
    {
        if (before == null) return "baseline read not taken";
        if (!before.Available) return before.Why;
        if (!before.StoreReached) return before.StoreWhy;
        if (after == null) return "end read not taken (Start refused or run aborted before Collect)";
        if (!after.Available) return after.Why;
        if (!after.StoreReached) return after.StoreWhy;
        return null;
    }

    private static string IntOrNull(int? value)
    {
        return value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "null";
    }

    private static string TextOrNull(string value)
    {
        return value == null ? "null" : "\"" + Escape(value) + "\"";
    }
}
