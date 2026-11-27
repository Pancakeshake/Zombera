using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Services;

// WorldScenePacker.BuildingKit.cs - Serves a unified building-kit catalog combining pre-baked
// viewer-current/kit/*.glb meshes with library & custom user building layouts for zoom-in LOD.
public sealed partial class WorldScenePacker
{
    public object GetBuildingKitIndex(BuildingLibraryService? buildings = null)
    {
        var byName = new Dictionary<string, BuildingKitEntry>(StringComparer.OrdinalIgnoreCase);
        int glbCount = 0;
        int layoutCount = 0;
        int customCount = 0;

        // 1. Pre-assembled GLB meshes built from the building library layouts (viewer-current/kit/index.json)
        var kitRes = _worldViewer.ResolveViewerFile("current", "kit/index.json");
        if (kitRes.Ok && !string.IsNullOrEmpty(kitRes.FilePath) && File.Exists(kitRes.FilePath))
        {
            glbCount = AppendKitGlbs(kitRes.FilePath, byName);
        }

        // 2. Fallback / supplement from repo building-library/layouts/*.json (for layouts without a GLB)
        var libLayoutsDir = Path.Combine(_options.Config.RepoRoot, "artifacts", "offline-world", "building-library", "layouts");
        if (Directory.Exists(libLayoutsDir))
        {
            layoutCount = AppendLayoutDir(libLayoutsDir, isCustom: false, byName);
        }

        // 3. User-saved custom layouts from Building Viewer (override or extend library layouts live)
        var customDir = Path.Combine(_options.HubDataDir, "custom-buildings");
        if (Directory.Exists(customDir))
        {
            customCount = AppendLayoutDir(customDir, isCustom: true, byName);
        }

        var models = byName.Values
            .OrderBy(m => m.IsCustom ? 0 : 1)
            .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
            .Select(m => new
            {
                name = m.Name,
                width = Math.Round(m.Width, 2),
                depth = Math.Round(m.Depth, 2),
                height = Math.Round(m.Height, 2),
                source = m.Source,
                isCustom = m.IsCustom,
                url = m.Url
            })
            .ToList();

        return new
        {
            ok = true,
            count = models.Count,
            glbCount,
            layoutCount,
            customCount,
            models
        };
    }

    private static int AppendKitGlbs(string indexPath, Dictionary<string, BuildingKitEntry> byName)
    {
        int added = 0;
        try
        {
            var kitDir = Path.GetDirectoryName(indexPath) ?? "";
            using var doc = JsonDocument.Parse(File.ReadAllText(indexPath, Encoding.UTF8));
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return 0;

            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var name = WorldSeedParser.GetStr(item, "name").Trim();
                var file = WorldSeedParser.GetStr(item, "file").Trim();
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(file)) continue;
                var w = WorldSeedParser.GetDouble(item, "width");
                var d = WorldSeedParser.GetDouble(item, "depth");
                var h = WorldSeedParser.GetDouble(item, "height");
                if (w <= 0.1 || d <= 0.1 || h <= 0.1) continue;
                if (!File.Exists(Path.Combine(kitDir, file))) continue;

                byName[name] = new BuildingKitEntry(
                    name, w, d, h, "glb", IsCustom: false,
                    "/world-viewer/current/kit/" + Uri.EscapeDataString(file));
                added++;
            }
        }
        catch { /* non-fatal: fall back to layouts */ }
        return added;
    }

    private static int AppendLayoutDir(string dir, bool isCustom, Dictionary<string, BuildingKitEntry> byName)
    {
        int added = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly))
            {
                if (file.EndsWith(".meta.json", StringComparison.OrdinalIgnoreCase)) continue;
                var id = Path.GetFileNameWithoutExtension(file);
                if (string.IsNullOrWhiteSpace(id)) continue;
                if (!isCustom && byName.ContainsKey(id)) continue;

                if (!TryMeasureLayout(file, out var w, out var d, out var h)) continue;
                byName[id] = new BuildingKitEntry(
                    id, w, d, h, "layout", isCustom,
                    "/api/buildings/" + Uri.EscapeDataString(id) + "/layout");
                added++;
            }
        }
        catch { /* non-fatal */ }
        return added;
    }

    private static bool TryMeasureLayout(string path, out double width, out double depth, out double height)
    {
        width = 0; depth = 0; height = 0;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            var root = doc.RootElement;
            if (!root.TryGetProperty("levels", out var levels) || levels.ValueKind != JsonValueKind.Array || levels.GetArrayLength() == 0)
                return false;

            double minX = double.PositiveInfinity, minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxZ = double.NegativeInfinity;
            var lvl0 = levels[0];
            if (lvl0.TryGetProperty("outline", out var outline) && outline.ValueKind == JsonValueKind.Array)
            {
                foreach (var pt in outline.EnumerateArray())
                {
                    if (pt.ValueKind != JsonValueKind.Array || pt.GetArrayLength() < 2) continue;
                    double px = pt[0].GetDouble(), pz = pt[1].GetDouble();
                    if (px < minX) minX = px; if (px > maxX) maxX = px;
                    if (pz < minZ) minZ = pz; if (pz > maxZ) maxZ = pz;
                }
            }
            if (!double.IsFinite(minX) || maxX <= minX || maxZ <= minZ) return false;

            double storeyH = Math.Max(2.4, WorldSeedParser.GetDouble(root, "storeyHeight"));
            if (storeyH <= 2.41 && !root.TryGetProperty("storeyHeight", out _)) storeyH = 3.0;
            int storeys = Math.Max(1, levels.GetArrayLength());
            width = maxX - minX;
            depth = maxZ - minZ;
            height = storeys * storeyH + 0.9;
            return true;
        }
        catch { return false; }
    }

    private sealed record BuildingKitEntry(
        string Name,
        double Width,
        double Depth,
        double Height,
        string Source,
        bool IsCustom,
        string Url);
}
