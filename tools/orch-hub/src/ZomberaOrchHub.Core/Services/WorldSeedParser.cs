using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Services;

internal sealed record DiscoveredSeedRecord(
    string Id,
    string Label,
    int Seed,
    string SourceGroup,
    string RunName,
    string UpdatedUtc,
    string Scale,
    string Grid,
    long TotalMs,
    int Rivers,
    int Lakes,
    int Pads,
    int Cities,
    int Landmarks,
    int Biomes,
    int Highways,
    double HighwayKm,
    int Tunnels,
    int Crossings,
    bool ValidateClean,
    string Validate,
    object? CityLayout,
    IReadOnlyList<object> Steps,
    string? RegionalMapPath,
    string? ChainMapPath,
    string? TerrainMapPath,
    string? ReportPath,
    object? ReportSummary,
    string? ViewerSeedId,
    string? Viewer3dUrl,
    string? ViewerSplitUrl,
    string? ViewerUpdatedUtc,
    string? ViewerSourceRun,
    bool ViewerMatchesRun)
{
    public bool HasMapImage => !string.IsNullOrEmpty(RegionalMapPath)
        || !string.IsNullOrEmpty(ChainMapPath)
        || !string.IsNullOrEmpty(TerrainMapPath);

    public bool Has3dViewer => !string.IsNullOrEmpty(Viewer3dUrl);

    public object ToDto()
    {
        var enc = Uri.EscapeDataString(Id);
        return new
        {
            id = Id,
            label = Label,
            seed = Seed,
            sourceGroup = SourceGroup,
            runName = RunName,
            updatedUtc = UpdatedUtc,
            scale = Scale,
            grid = Grid,
            totalMs = TotalMs,
            rivers = Rivers,
            lakes = Lakes,
            pads = Pads,
            cities = Cities,
            landmarks = Landmarks,
            biomes = Biomes,
            highways = Highways,
            highwayKm = HighwayKm,
            tunnels = Tunnels,
            crossings = Crossings,
            validateClean = ValidateClean,
            validate = Validate,
            cityLayout = CityLayout,
            steps = Steps,
            hasMapImage = HasMapImage,
            mapUrl = HasMapImage ? $"/api/world/seeds/{enc}/map" : "",
            hasRegionalMap = !string.IsNullOrEmpty(RegionalMapPath),
            regionalMapUrl = !string.IsNullOrEmpty(RegionalMapPath) ? $"/api/world/seeds/{enc}/map?variant=regional" : "",
            hasChainMap = !string.IsNullOrEmpty(ChainMapPath),
            chainMapUrl = !string.IsNullOrEmpty(ChainMapPath) ? $"/api/world/seeds/{enc}/map?variant=chain" : "",
            hasTerrainMap = !string.IsNullOrEmpty(TerrainMapPath),
            terrainMapUrl = !string.IsNullOrEmpty(TerrainMapPath) ? $"/api/world/seeds/{enc}/map?variant=terrain" : "",
            hasReport = !string.IsNullOrEmpty(ReportPath),
            reportUrl = !string.IsNullOrEmpty(ReportPath) ? $"/api/world/seeds/{enc}/report" : "",
            report = ReportSummary,
            has3dViewer = Has3dViewer,
            viewerSeedId = ViewerSeedId ?? "",
            viewer3dUrl = Viewer3dUrl ?? "",
            viewerSplitUrl = ViewerSplitUrl ?? "",
            viewerUpdatedUtc = ViewerUpdatedUtc ?? "",
            viewerSourceRun = ViewerSourceRun ?? "",
            viewerMatchesRun = ViewerMatchesRun
        };
    }
}

internal sealed record ViewerSeedInfo(
    string SeedDirName,
    int Seed,
    string SourceRun,
    string UpdatedUtc,
    long SceneBytes,
    bool HasPlacements,
    bool Has2dMap,
    bool HasTerrainPng,
    string? Map2dPath,
    string? TerrainPngPath,
    string? ReportPath,
    object? ReportSummary)
{
    public string Viewer3dUrl => $"/world-viewer/current/{Uri.EscapeDataString(SeedDirName)}/viewer/index.html?scene=scene";
    public string ViewerSplitUrl => $"/world-viewer/current/{Uri.EscapeDataString(SeedDirName)}/index.html";

    public object ToDto() => new
    {
        id = SeedDirName,
        seed = Seed,
        label = $"Seed {Seed}",
        sourceRun = SourceRun,
        updatedUtc = UpdatedUtc,
        sceneMb = Math.Round(SceneBytes / 1048576.0, 2),
        hasPlacements = HasPlacements,
        has2dMap = Has2dMap,
        hasTerrainPng = HasTerrainPng,
        viewer3dUrl = Viewer3dUrl,
        viewerSplitUrl = ViewerSplitUrl,
        report = ReportSummary
    };
}

internal static class WorldSeedParser
{
    public static JsonDocument? TryParseFile(string? path, long maxBytes = 2L * 1024L * 1024L)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > maxBytes) return null;
            return JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
        }
        catch
        {
            return null;
        }
    }

    public static object? ParseReportSummary(string? reportPath)
    {
        using var doc = TryParseFile(reportPath, 512L * 1024L);
        if (doc is null || !doc.RootElement.TryGetProperty("checks", out var checksEl) || checksEl.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var checks = new List<object>();
        int failingChecks = 0;
        foreach (var item in checksEl.EnumerateArray())
        {
            var name = GetStr(item, "name");
            var count = GetInt(item, "count");
            var worst = Math.Round(GetDouble(item, "worst"), 2);
            if (count > 0) failingChecks++;
            checks.Add(new
            {
                name,
                count,
                worst,
                examples = ExtractExamples(item, maxCount: 3)
            });
        }

        return new
        {
            checkCount = checks.Count,
            nonZeroCount = failingChecks,
            checks
        };
    }

    public static DiscoveredSeedRecord? ParseSeedFromTimings(
        string id,
        string sourceGroup,
        string runName,
        bool isSmall,
        string timingsPath,
        string? cityLayoutPath,
        string? regionalMapPath,
        string? chainMapPath,
        ViewerSeedInfo? linkedViewer,
        bool viewerMatchesRun)
    {
        using var doc = TryParseFile(timingsPath, 1024L * 1024L);
        if (doc is null) return null;

        var root = doc.RootElement;
        var seedNum = GetInt(root, "seed");
        var updatedUtc = File.GetLastWriteTimeUtc(timingsPath).ToString("o");
        var (gridText, highways, highwayKm, tunnels, crossings) = ReadGeometryStats(root);
        var validate = Truncate(GetStr(root, "validate"), 160);
        var steps = ExtractSteps(root);
        var cityLayout = ParseCityLayout(cityLayoutPath);
        var effectiveChainMap = chainMapPath ?? linkedViewer?.Map2dPath;

        return new DiscoveredSeedRecord(
            Id: id,
            Label: isSmall ? $"small-{seedNum}" : $"Seed {seedNum}",
            Seed: seedNum,
            SourceGroup: sourceGroup,
            RunName: runName,
            UpdatedUtc: updatedUtc,
            Scale: isSmall ? "small" : "full",
            Grid: gridText,
            TotalMs: (long)Math.Round(GetDouble(root, "totalMs")),
            Rivers: GetInt(root, "rivers"),
            Lakes: GetInt(root, "lakes"),
            Pads: GetInt(root, "pads"),
            Cities: GetInt(root, "citySites"),
            Landmarks: GetInt(root, "landmarkSites"),
            Biomes: GetInt(root, "biomeCount"),
            Highways: highways,
            HighwayKm: highwayKm,
            Tunnels: tunnels,
            Crossings: crossings,
            ValidateClean: GetBool(root, "validateClean"),
            Validate: validate,
            CityLayout: cityLayout,
            Steps: steps,
            RegionalMapPath: regionalMapPath,
            ChainMapPath: effectiveChainMap,
            TerrainMapPath: linkedViewer?.TerrainPngPath,
            ReportPath: linkedViewer?.ReportPath,
            ReportSummary: linkedViewer?.ReportSummary,
            ViewerSeedId: linkedViewer?.SeedDirName,
            Viewer3dUrl: linkedViewer?.Viewer3dUrl,
            ViewerSplitUrl: linkedViewer?.ViewerSplitUrl,
            ViewerUpdatedUtc: linkedViewer?.UpdatedUtc,
            ViewerSourceRun: linkedViewer?.SourceRun,
            ViewerMatchesRun: viewerMatchesRun && linkedViewer is not null);
    }

    private static (string Grid, int Highways, double HighwayKm, int Tunnels, int Crossings) ReadGeometryStats(JsonElement root)
    {
        int gw = 0, gh = 0;
        double cell = 0;
        if (root.TryGetProperty("grid", out var g) && g.ValueKind == JsonValueKind.Object)
        {
            gw = GetInt(g, "width");
            gh = GetInt(g, "height");
            cell = GetDouble(g, "cellSizeMeters");
        }

        int hwCount = 0;
        double hwKm = 0;
        if (root.TryGetProperty("highways", out var hw) && hw.ValueKind == JsonValueKind.Object)
        {
            hwCount = GetInt(hw, "count");
            hwKm = Math.Round(GetDouble(hw, "lengthMeters") / 1000.0, 2);
        }

        int tunnels = 0, crossings = 0;
        if (root.TryGetProperty("roads", out var rd) && rd.ValueKind == JsonValueKind.Object)
        {
            tunnels = GetInt(rd, "tunnels");
            crossings = GetInt(rd, "crossings");
        }

        var gridText = $"{gw}x{gh} @ {cell.ToString(CultureInfo.InvariantCulture)}m";
        return (gridText, hwCount, hwKm, tunnels, crossings);
    }

    private static IReadOnlyList<object> ExtractSteps(JsonElement root)
    {
        var list = new List<object>();
        if (!root.TryGetProperty("steps", out var stepsEl) || stepsEl.ValueKind != JsonValueKind.Array)
        {
            return list;
        }
        foreach (var st in stepsEl.EnumerateArray())
        {
            if (GetBool(st, "nested")) continue;
            list.Add(new
            {
                name = GetStr(st, "name"),
                ms = (long)Math.Round(GetDouble(st, "ms")),
                allocMb = Math.Round(GetDouble(st, "allocBytes") / 1048576.0, 2)
            });
        }
        return list;
    }

    private static object? ParseCityLayout(string? path)
    {
        using var doc = TryParseFile(path, 256L * 1024L);
        if (doc is null || !doc.RootElement.TryGetProperty("counts", out var c) || c.ValueKind != JsonValueKind.Object)
        {
            return null;
        }
        return new
        {
            tier = GetStr(doc.RootElement, "tier"),
            roadsSeed = GetStr(doc.RootElement, "roadsSeed"),
            areas = GetInt(c, "areas"),
            lots = GetInt(c, "lots"),
            streets = GetInt(c, "streets"),
            curvedLots = GetInt(c, "curvedLots")
        };
    }

    private static List<object> ExtractExamples(JsonElement check, int maxCount)
    {
        var list = new List<object>();
        if (!check.TryGetProperty("examples", out var exEl) || exEl.ValueKind != JsonValueKind.Array)
        {
            return list;
        }
        foreach (var ex in exEl.EnumerateArray())
        {
            if (list.Count >= maxCount) break;
            list.Add(new
            {
                x = Math.Round(GetDouble(ex, "x"), 1),
                z = Math.Round(GetDouble(ex, "z"), 1),
                value = Math.Round(GetDouble(ex, "value"), 2)
            });
        }
        return list;
    }

    public static string GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.String ? (p.GetString() ?? "") : "";

    public static int GetInt(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var p)) return 0;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var iv)) return iv;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var dv)) return (int)Math.Round(dv);
        return 0;
    }

    public static double GetDouble(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var dv) ? dv : 0.0;

    public static bool GetBool(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var p) && (p.ValueKind == JsonValueKind.True || p.ValueKind == JsonValueKind.False) && p.GetBoolean();

    private static string Truncate(string s, int maxLen) =>
        s.Length > maxLen ? s[..maxLen] + "..." : s;
}
