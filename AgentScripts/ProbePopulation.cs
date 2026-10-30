// Read-only live probe for the population data layer. It reads the host through its static Instance because the
// host is created with hideFlags = HideAndDontSave, which every Find* API skips. No scene scan, no mutation, no
// spawning. Returns one line for the console and writes the same data as JSON to artifacts/population/live-probe.json.

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.World.Population;

public static class ProbePopulation
{
    private const string RelativePath = "artifacts/population/live-probe.json";

    public static string Run()
    {
        var service = PopulationService.Instance;
        if (service == null) return Finish("no PopulationService.Instance (host not installed this session)", null, null);
        if (!service.IsBootstrapped)
            return Finish("PopulationService present but not bootstrapped (state=" + GameStateName() + ")",
                service, null);

        var counts = new int[PopulationStates.Count];
        service.GetStateCounts(counts);
        var cities = new List<PopulationCityCensus>();
        service.GetCityCensus(cities);
        var tiers = service.TierCounts;
        var residents = service.CountResidentRecords();
        var daytimeOnly = service.CountDaytimeOnlyRecords();
        var line = "cities=" + service.CityCount + " persons=" + service.Persons +
                   " residents=" + residents + " daytimeOnly=" + daytimeOnly +
                   " alive=" + counts[(int)PersonState.Alive] +
                   " sheltering=" + counts[(int)PersonState.Sheltering] +
                   " infected=" + counts[(int)PersonState.Infected] +
                   " collapsed=" + counts[(int)PersonState.Collapsed] +
                   " turned=" + counts[(int)PersonState.Turned] +
                   " dead=" + counts[(int)PersonState.Dead] +
                   " fled=" + counts[(int)PersonState.Fled] +
                   " tiers=T0:" + tiers.T0 + "/T1:" + tiers.T1 + "/T2civ:" + tiers.T2Civilians +
                   "/T2zomb:" + tiers.T2Zombies +
                   " lastTickMs=" + service.LastTickMs.ToString("0.000", CultureInfo.InvariantCulture) +
                   " maxTickMs=" + service.MaxTickMs.ToString("0.000", CultureInfo.InvariantCulture) +
                   " clock=" + service.ClockSource + " bootstrapped=true seed=" + service.Seed +
                   " strays=" + service.DescribeStrayReport() +
                   " proxy=" + DescribeProxy(service) +
                   " frameMs=" + (Time.unscaledDeltaTime * 1000f).ToString("0.0", CultureInfo.InvariantCulture) +
                   " focus=" + DescribeFocus() +
                   " police=" + DescribePolice(service) +
                   " perCity=" + DescribeCities(cities);
        CaptureScreenshot();
        return Finish(line, service, cities);
    }

    /// <summary>The simulation focus the planner uses, next to the camera and the first player-tagged object.</summary>
    private static string DescribeFocus()
    {
        var focus = Zombera.Core.Simulation.SimulationLod.FocusPosition;
        var camera = Camera.main != null ? Camera.main.transform.position : Vector3.zero;
        var player = GameObject.FindWithTag("Player");
        var playerPos = player != null ? player.transform.position : Vector3.zero;
        return Xz(focus) + "/camera:" + Xz(camera) + "/player:" + (player != null ? Xz(playerPos) : "none");
    }

    private static string Xz(Vector3 value)
    {
        return "(" + value.x.ToString("0.0", CultureInfo.InvariantCulture) + "," +
               value.z.ToString("0.0", CultureInfo.InvariantCulture) + ")";
    }

    /// <summary>Per city: stations/officers/alive, from the police read API.</summary>
    private static string DescribePolice(PopulationService service)
    {
        var builder = new StringBuilder(256);
        for (var ordinal = 0; ordinal < service.CityCount; ordinal++)
        {
            if (!service.TryGetCityPolice(ordinal, out var police)) continue;
            if (builder.Length > 0) builder.Append(';');
            builder.Append(ordinal).Append(':').Append(police.Stations).Append('/')
                .Append(police.Officers).Append('/').Append(police.OfficersAlive);
        }

        return builder.Length == 0 ? "none" : builder.ToString();
    }

    /// <summary>Game-view capture next to the JSON, never under Assets.</summary>
    private static void CaptureScreenshot()
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        var path = Path.Combine(root, "artifacts/population/live-probe.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        ScreenCapture.CaptureScreenshot(path);
    }

    /// <summary>T1 proxy renderer stats from the last drawn frame (component on the host object).</summary>
    private static string DescribeProxy(PopulationService service)
    {
        var proxy = service.GetComponent<PopulationProxyRenderer>();
        if (proxy == null) return "none";
        return "instances:" + proxy.LastInstanceCount + "/drawCalls:" + proxy.LastDrawCalls +
               "/visibleCells:" + proxy.LastVisibleCells + "/ungrounded:" + proxy.ProxiesUngrounded +
               "/bodiesNoInstancing:" + proxy.BodiesWithoutInstancing +
               "/skippedUninstanced:" + proxy.ProxiesSkippedUninstanced + "/gated:" + proxy.ProxiesGated +
               "/noBody:" + proxy.ProxiesNoBody + "/builtCells:" + proxy.LastBuiltCells +
               "/passAge:" + (Time.frameCount - proxy.LastPassFrame);
    }

    /// <summary>Compact per-city rows so one probe line carries the before/after city list.</summary>
    private static string DescribeCities(List<PopulationCityCensus> cities)
    {
        if (cities == null) return "none";
        var builder = new StringBuilder(cities.Count * 40);
        for (var i = 0; i < cities.Count; i++)
        {
            if (i > 0) builder.Append(';');
            builder.Append(cities[i].Id).Append('|')
                .Append(cities[i].Name).Append('|')
                .Append(cities[i].Houses).Append('|')
                .Append(cities[i].ResidentRecords);
        }

        return builder.ToString();
    }

    private static string Finish(string line, PopulationService service, List<PopulationCityCensus> cities)
    {
        try
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var path = Path.Combine(root, RelativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, BuildJson(line, service, cities), Encoding.UTF8);
            return line + " (" + path + ")";
        }
        catch (System.Exception ex)
        {
            return line + " (probe write failed: " + ex.Message + ")";
        }
    }

    private static string BuildJson(string line, PopulationService service, List<PopulationCityCensus> cities)
    {
        var builder = new StringBuilder(1024);
        builder.Append("{\"probe\":\"population\",\"line\":");
        AppendString(builder, line);
        if (service == null || !service.IsBootstrapped)
        {
            builder.Append(",\"bootstrapped\":false}");
            return builder.ToString();
        }

        var counts = new int[PopulationStates.Count];
        service.GetStateCounts(counts);
        var tiers = service.TierCounts;
        builder.Append(",\"bootstrapped\":true,\"cities\":").Append(service.CityCount);
        builder.Append(",\"persons\":").Append(service.Persons);
        builder.Append(",\"residents\":").Append(service.CountResidentRecords());
        builder.Append(",\"daytimeOnly\":").Append(service.CountDaytimeOnlyRecords());
        builder.Append(",\"seed\":").Append(service.Seed);
        builder.Append(",\"clock\":");
        AppendString(builder, service.ClockSource);
        builder.Append(",\"lastTickMs\":")
            .Append(service.LastTickMs.ToString("0.0000", CultureInfo.InvariantCulture));
        builder.Append(",\"maxTickMs\":")
            .Append(service.MaxTickMs.ToString("0.0000", CultureInfo.InvariantCulture));
        builder.Append(",\"counts\":{");
        for (var i = 0; i < counts.Length; i++)
        {
            if (i > 0) builder.Append(',');
            AppendString(builder, PopulationStates.Name(i));
            builder.Append(':').Append(counts[i]);
        }

        builder.Append("},\"tiers\":{\"T0\":").Append(tiers.T0);
        builder.Append(",\"T1\":").Append(tiers.T1);
        builder.Append(",\"T2Civilians\":").Append(tiers.T2Civilians);
        builder.Append(",\"T2Zombies\":").Append(tiers.T2Zombies);
        builder.Append("},\"perCity\":[");
        AppendCities(builder, cities);
        builder.Append("]}");
        return builder.ToString();
    }

    private static void AppendCities(StringBuilder builder, List<PopulationCityCensus> cities)
    {
        if (cities == null) return;
        for (var i = 0; i < cities.Count; i++)
        {
            if (i > 0) builder.Append(',');
            var city = cities[i];
            builder.Append("{\"id\":");
            AppendString(builder, city.Id);
            builder.Append(",\"name\":");
            AppendString(builder, city.Name);
            builder.Append(",\"houses\":").Append(city.Houses);
            builder.Append(",\"residentialHouses\":").Append(city.ResidentialHouses);
            builder.Append(",\"persons\":").Append(city.Persons);
            builder.Append(",\"residents\":").Append(city.ResidentRecords);
            builder.Append('}');
        }
    }

    private static string GameStateName()
    {
        return Zombera.Core.GameManager.HasInstance
            ? Zombera.Core.GameManager.Instance.CurrentState.ToString()
            : "no GameManager";
    }

    private static void AppendString(StringBuilder builder, string value)
    {
        if (value == null)
        {
            builder.Append("null");
            return;
        }

        builder.Append('"');
        for (var i = 0; i < value.Length; i++)
        {
            var character = value[i];
            if (character == '"' || character == '\\') builder.Append('\\').Append(character);
            else if (character < 0x20) builder.Append(' ');
            else builder.Append(character);
        }

        builder.Append('"');
    }
}
