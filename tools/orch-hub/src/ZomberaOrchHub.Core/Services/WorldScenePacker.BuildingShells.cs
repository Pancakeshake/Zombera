using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Services;

// WorldScenePacker.BuildingShells.cs — Builds compact Unity-compatible Empty-Shell LOD2 descriptors
// directly from Zombera's Shared Building Library (artifacts/offline-world/building-library/layouts/*.json)
// so distant buildings render as real exterior architectural shells (zero interior geometry, zero cubes).
public sealed partial class WorldScenePacker
{
    private readonly object _shellCacheGate = new();
    private BuildingShellCatalogDto? _cachedShellCatalog;

    public BuildingShellCatalogDto GetBuildingShellCatalog(bool forceReload = false)
    {
        if (!forceReload && _cachedShellCatalog != null) return _cachedShellCatalog;
        lock (_shellCacheGate)
        {
            if (!forceReload && _cachedShellCatalog != null) return _cachedShellCatalog;
            _cachedShellCatalog = BuildShellCatalog();
            return _cachedShellCatalog;
        }
    }

    private BuildingShellCatalogDto BuildShellCatalog()
    {
        var byName = new Dictionary<string, BuildingShellDto>(StringComparer.OrdinalIgnoreCase);
        var libDir = Path.Combine(_options.Config.RepoRoot, "artifacts", "offline-world", "building-library", "layouts");
        AppendShellDir(libDir, isCustom: false, byName);

        var customDir = Path.Combine(_options.HubDataDir, "custom-buildings");
        AppendShellDir(customDir, isCustom: true, byName);

        var shells = byName.Values
            .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new BuildingShellCatalogDto
        {
            Ok = true,
            Source = "shared-building-library",
            Count = shells.Count,
            Shells = shells
        };
    }

    private static void AppendShellDir(string dir, bool isCustom, Dictionary<string, BuildingShellDto> byName)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly))
        {
            if (file.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase)) continue;
            var id = Path.GetFileNameWithoutExtension(file);
            if (string.IsNullOrWhiteSpace(id)) continue;
            if (!isCustom && byName.ContainsKey(id)) continue;
            var shell = TryExtractEmptyShell(id, file, isCustom);
            if (shell != null) byName[id] = shell;
        }
    }

    private static BuildingShellDto? TryExtractEmptyShell(string id, string path, bool isCustom)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var root = doc.RootElement;
            if (!root.TryGetProperty("levels", out var levelsEl) || levelsEl.ValueKind != JsonValueKind.Array || levelsEl.GetArrayLength() == 0)
                return null;

            double defaultH = Math.Max(2.4, WorldSeedParser.GetDouble(root, "storeyHeight"));
            if (!root.TryGetProperty("storeyHeight", out _)) defaultH = 3.0;
            var spec = WorldSeedParser.GetStr(root, "spec");

            var rawLevels = new List<(double Y0, double Y1, List<(double X, double Z)> Poly)>();
            double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
            double minZ = double.PositiveInfinity, maxZ = double.NegativeInfinity;
            double maxY = 0;

            int lvlIdx = 0;
            int lvlCount = levelsEl.GetArrayLength();
            foreach (var lvl in levelsEl.EnumerateArray())
            {
                var poly = ParseOutlinePoints(lvl);
                if (poly.Count < 3) { lvlIdx++; continue; }
                foreach (var (px, pz) in poly)
                {
                    if (px < minX) minX = px; if (px > maxX) maxX = px;
                    if (pz < minZ) minZ = pz; if (pz > maxZ) maxZ = pz;
                }
                double fy = lvl.TryGetProperty("floorY", out var fyEl) && fyEl.ValueKind == JsonValueKind.Number
                    ? fyEl.GetDouble() : lvlIdx * defaultH;
                double nextY = fy + defaultH;
                if (lvlIdx + 1 < lvlCount && levelsEl[lvlIdx + 1].TryGetProperty("floorY", out var nyEl) && nyEl.ValueKind == JsonValueKind.Number)
                    nextY = Math.Max(fy + 2.2, nyEl.GetDouble());
                if (nextY > maxY) maxY = nextY;
                rawLevels.Add((fy, nextY, poly));
                lvlIdx++;
            }

            if (rawLevels.Count == 0 || !double.IsFinite(minX) || maxX <= minX || maxZ <= minZ) return null;

            double cx = (minX + maxX) * 0.5;
            double cz = (minZ + maxZ) * 0.5;
            double width = Math.Round(maxX - minX, 2);
            double depth = Math.Round(maxZ - minZ, 2);

            // Merge consecutive identical-outline levels into compact stepped hollow-shell tiers
            var tiers = MergeShellTiers(rawLevels, cx, cz);
            var roofs = ExtractRoofSpecs(root, cx, cz, width, depth, maxY, spec);
            double peakH = maxY + (roofs.Count > 0 ? roofs.Max(r => r.PitchHeight) : 0.4);
            var (wallRgb, roofRgb, winRgb, glassFacade) = ComputePalette(id, spec, lvlCount);

            return new BuildingShellDto
            {
                Name = id,
                IsCustom = isCustom,
                Width = width,
                Depth = depth,
                Height = Math.Round(Math.Max(2.5, peakH), 2),
                Storeys = lvlCount,
                WallRgb = wallRgb,
                RoofRgb = roofRgb,
                WindowRgb = winRgb,
                GlassFacade = glassFacade,
                Tiers = tiers,
                Roofs = roofs
            };
        }
        catch { return null; }
    }

    private static List<BuildingShellTierDto> MergeShellTiers(
        List<(double Y0, double Y1, List<(double X, double Z)> Poly)> levels, double cx, double cz)
    {
        var tiers = new List<BuildingShellTierDto>();
        string lastKey = "";
        foreach (var (y0, y1, poly) in levels)
        {
            var coords = new List<double>(poly.Count * 2);
            var sb = new StringBuilder();
            foreach (var (px, pz) in poly)
            {
                double lx = Math.Round(px - cx, 2);
                double lz = Math.Round(-(pz - cz), 2);
                coords.Add(lx);
                coords.Add(lz);
                sb.Append(lx.ToString("0.0", CultureInfo.InvariantCulture)).Append(',').Append(lz.ToString("0.0", CultureInfo.InvariantCulture)).Append(';');
            }
            var key = sb.ToString();
            if (tiers.Count > 0 && key == lastKey && Math.Abs(tiers[^1].Y1 - y0) <= 0.15)
            {
                tiers[^1].Y1 = Math.Round(y1, 2);
                tiers[^1].Storeys++;
            }
            else
            {
                tiers.Add(new BuildingShellTierDto { Y0 = Math.Round(y0, 2), Y1 = Math.Round(y1, 2), Storeys = 1, Outline = coords });
                lastKey = key;
            }
        }
        return tiers;
    }

    private static List<BuildingShellRoofDto> ExtractRoofSpecs(
        JsonElement root, double cx, double cz, double bw, double bd, double topY, string spec)
    {
        var list = new List<BuildingShellRoofDto>();
        if (root.TryGetProperty("roofs", out var roofsEl) && roofsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var r in roofsEl.EnumerateArray())
            {
                var pts = ParseOutlinePoints(r);
                double minX = -bw * 0.5, maxX = bw * 0.5, minZ = -bd * 0.5, maxZ = bd * 0.5;
                if (pts.Count >= 3)
                {
                    minX = double.PositiveInfinity; maxX = double.NegativeInfinity;
                    minZ = double.PositiveInfinity; maxZ = double.NegativeInfinity;
                    foreach (var (px, pz) in pts)
                    {
                        double lx = px - cx, lz = -(pz - cz);
                        if (lx < minX) minX = lx; if (lx > maxX) maxX = lx;
                        if (lz < minZ) minZ = lz; if (lz > maxZ) maxZ = lz;
                    }
                }
                var shape = WorldSeedParser.GetStr(r, "shape").Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(shape)) shape = "flat";
                double eaveY = r.TryGetProperty("eaveY", out var ey) && ey.ValueKind == JsonValueKind.Number ? ey.GetDouble() : topY;
                double pitchDeg = r.TryGetProperty("pitchDeg", out var pd) && pd.ValueKind == JsonValueKind.Number ? pd.GetDouble() : (shape is "gable" or "hip" ? 26.0 : (shape == "skillion" ? 10.0 : 0.0));
                double overhang = r.TryGetProperty("overhang", out var oh) && oh.ValueKind == JsonValueKind.Number ? Math.Clamp(oh.GetDouble(), 0.0, 1.2) : 0.35;
                double rw = Math.Max(1.0, maxX - minX);
                double rd = Math.Max(1.0, maxZ - minZ);
                double span = Math.Min(rw, rd) * (shape == "skillion" ? 1.0 : 0.5);
                double pitchH = pitchDeg > 1.0 ? Math.Clamp(span * Math.Tan(pitchDeg * Math.PI / 180.0), 0.35, 5.2) : 0.0;
                list.Add(new BuildingShellRoofDto
                {
                    Shape = shape,
                    EaveY = Math.Round(eaveY, 2),
                    PitchHeight = Math.Round(pitchH, 2),
                    Overhang = Math.Round(overhang, 2),
                    MinX = Math.Round(minX, 2),
                    MaxX = Math.Round(maxX, 2),
                    MinZ = Math.Round(minZ, 2),
                    MaxZ = Math.Round(maxZ, 2)
                });
                if (list.Count >= 6) break;
            }
        }
        if (list.Count == 0)
        {
            var s = spec.ToLowerInvariant();
            var pitched = s.Contains("gable") || s.Contains("hip") || s.Contains("pitched");
            list.Add(new BuildingShellRoofDto
            {
                Shape = pitched ? "gable" : "flat",
                EaveY = Math.Round(topY, 2),
                PitchHeight = pitched ? Math.Round(Math.Clamp(Math.Min(bw, bd) * 0.22, 1.2, 3.6), 2) : 0.0,
                Overhang = pitched ? 0.45 : 0.15,
                MinX = Math.Round(-bw * 0.5, 2), MaxX = Math.Round(bw * 0.5, 2),
                MinZ = Math.Round(-bd * 0.5, 2), MaxZ = Math.Round(bd * 0.5, 2)
            });
        }
        return list;
    }

    private static List<(double X, double Z)> ParseOutlinePoints(JsonElement container)
    {
        var pts = new List<(double, double)>();
        if (!container.TryGetProperty("outline", out var ol) || ol.ValueKind != JsonValueKind.Array) return pts;
        foreach (var pt in ol.EnumerateArray())
        {
            if (pt.ValueKind == JsonValueKind.Array && pt.GetArrayLength() >= 2)
            {
                pts.Add((pt[0].GetDouble(), pt[1].GetDouble()));
            }
            else if (pt.ValueKind == JsonValueKind.String)
            {
                var parts = (pt.GetString() ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2 &&
                    double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) &&
                    double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var z))
                    pts.Add((x, z));
            }
        }
        return pts;
    }

    private static (double[] Wall, double[] Roof, double[] Win, bool GlassFacade) ComputePalette(string name, string spec, int storeys)
    {
        var s = (name + " " + spec).ToLowerInvariant();
        double[] wall = [0.78, 0.74, 0.66];
        if (s.Contains("red-brick") || s.Contains("red brick") || s.Contains("victorian") || s.Contains("brick cottage")) wall = [0.64, 0.34, 0.26];
        else if (s.Contains("brown brick") || s.Contains("tan brick")) wall = [0.62, 0.46, 0.35];
        else if (s.Contains("cream") || s.Contains("sandstone") || s.Contains("stucco")) wall = [0.84, 0.79, 0.67];
        else if (s.Contains("white") || s.Contains("plaster") || s.Contains("clinic") || s.Contains("hospital") || s.Contains("church")) wall = [0.87, 0.86, 0.83];
        else if (s.Contains("concrete") || s.Contains("tower") || s.Contains("skyscraper") || s.Contains("office") || s.Contains("bank") || s.Contains("police")) wall = [0.68, 0.70, 0.73];
        else if (s.Contains("timber") || s.Contains("weatherboard") || s.Contains("cottage") || s.Contains("barn") || s.Contains("shed")) wall = [0.72, 0.63, 0.50];
        else if (s.Contains("metal") || s.Contains("warehouse") || s.Contains("depot") || s.Contains("factory") || s.Contains("storage")) wall = [0.60, 0.64, 0.68];

        double[] roof = [0.36, 0.33, 0.30];
        if (s.Contains("terracotta") || s.Contains("clay tile") || s.Contains("tiled")) roof = [0.62, 0.36, 0.24];
        else if (s.Contains("slate") || s.Contains("charcoal") || s.Contains("membrane") || storeys >= 4) roof = [0.27, 0.29, 0.33];
        else if (s.Contains("corrugated") || s.Contains("tin") || s.Contains("metal") || s.Contains("warehouse")) roof = [0.46, 0.50, 0.54];
        else if (s.Contains("green roof")) roof = [0.30, 0.42, 0.32];
        else if (s.Contains("red roof") || s.Contains("house")) roof = [0.52, 0.28, 0.22];

        bool glassFacade = storeys >= 5 || s.Contains("skyscraper") || s.Contains("office") || s.Contains("apartment");
        double[] win = glassFacade ? [0.24, 0.38, 0.49] : [0.22, 0.32, 0.40];
        return (wall, roof, win, glassFacade);
    }
}

public sealed class BuildingShellCatalogDto
{
    public bool Ok { get; set; }
    public string Source { get; set; } = "shared-building-library";
    public int Count { get; set; }
    public List<BuildingShellDto> Shells { get; set; } = new();
}

public sealed class BuildingShellDto
{
    public string Name { get; set; } = "";
    public bool IsCustom { get; set; }
    public double Width { get; set; }
    public double Depth { get; set; }
    public double Height { get; set; }
    public int Storeys { get; set; }
    public double[] WallRgb { get; set; } = [0.78, 0.74, 0.66];
    public double[] RoofRgb { get; set; } = [0.36, 0.33, 0.30];
    public double[] WindowRgb { get; set; } = [0.24, 0.36, 0.46];
    public bool GlassFacade { get; set; }
    public List<BuildingShellTierDto> Tiers { get; set; } = new();
    public List<BuildingShellRoofDto> Roofs { get; set; } = new();
}

public sealed class BuildingShellTierDto
{
    public double Y0 { get; set; }
    public double Y1 { get; set; }
    public int Storeys { get; set; }
    public List<double> Outline { get; set; } = new();
}

public sealed class BuildingShellRoofDto
{
    public string Shape { get; set; } = "flat";
    public double EaveY { get; set; }
    public double PitchHeight { get; set; }
    public double Overhang { get; set; }
    public double MinX { get; set; }
    public double MaxX { get; set; }
    public double MinZ { get; set; }
    public double MaxZ { get; set; }
}
