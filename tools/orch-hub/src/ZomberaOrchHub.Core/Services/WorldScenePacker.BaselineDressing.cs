// WorldScenePacker.BaselineDressing.cs - Spatial-indexed baseline world placements & edge-kit API.
// Streams trees, gardens, wilderness nature, fences, power poles/lines, street lamps, traffic lights,
// street signs, furniture, parked cars, cliffs, and street-edge kerbs/footpaths around (cx, cz, r).

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;

namespace ZomberaOrchHub.Services;

public sealed partial class WorldScenePacker
{
    private const float DressingCellM = 256f;
    private const float TileSpanM = 1000f;

    private readonly ConcurrentDictionary<string, DressingSeedIndex> _dressingCache = new(StringComparer.OrdinalIgnoreCase);

    private sealed record DressItem(string Cat, string Prefab, float X, float Y, float Z, float Yaw, float Sx, float Sy, float Sz);
    private sealed record DressPoly(string Cat, string Prefab, float Piece, float MinX, float MaxX, float MinZ, float MaxZ, float[] Pts);

    private sealed class DressingSeedIndex
    {
        public string PlacementsDir { get; }
        public Dictionary<(int, int), List<DressItem>> GlobalItems { get; } = new();
        public Dictionary<(int, int), List<DressPoly>> GlobalPolys { get; } = new();
        public ConcurrentDictionary<string, (List<DressItem> Items, List<DressPoly> Polys)> TileCache { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int GlobalItemCount { get; set; }
        public int GlobalPolyCount { get; set; }
        public DressingSeedIndex(string dir) { PlacementsDir = dir; }
    }

    public object GetEdgeKitIndex()
    {
        var res = _worldViewer.ResolveViewerFile("current", "edge-kit/index.json");
        if (!res.Ok || string.IsNullOrEmpty(res.FilePath) || !File.Exists(res.FilePath))
            return new { ok = true, count = 0, models = Array.Empty<object>() };
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(res.FilePath, Encoding.UTF8));
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return new { ok = true, count = 0, models = Array.Empty<object>() };
            var list = new List<object>();
            foreach (var it in doc.RootElement.EnumerateArray())
            {
                var name = WorldSeedParser.GetStr(it, "name").Trim();
                var file = WorldSeedParser.GetStr(it, "file").Trim();
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(file)) continue;
                var ps = WorldSeedParser.GetDouble(it, "placeScale");
                list.Add(new
                {
                    name,
                    kind = WorldSeedParser.GetStr(it, "kind"),
                    kit = WorldSeedParser.GetStr(it, "kit"),
                    placeScale = ps > 0.01 ? ps : 1.0,
                    url = "/world-viewer/current/edge-kit/" + Uri.EscapeDataString(file)
                });
            }
            return new { ok = true, count = list.Count, models = list };
        }
        catch
        {
            return new { ok = true, count = 0, models = Array.Empty<object>() };
        }
    }

    public (int Code, object Body) GetBaselineDressing(string seedId, float cx, float cz, float radius)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var idx = GetOrBuildDressingIndex(seedId);
        if (idx is null)
            return (200, new { ok = true, seedId, cx, cz, radius, items = Array.Empty<object>(), polylines = Array.Empty<object>() });

        float r = Math.Clamp(radius <= 0 ? 420f : radius, 60f, 900f);
        float r2 = r * r;
        int minGx = (int)MathF.Floor((cx - r) / DressingCellM);
        int maxGx = (int)MathF.Floor((cx + r) / DressingCellM);
        int minGz = (int)MathF.Floor((cz - r) / DressingCellM);
        int maxGz = (int)MathF.Floor((cz + r) / DressingCellM);

        var outItems = new List<object>(2048);
        var outPolys = new List<object>(512);
        var seenPolys = new HashSet<DressPoly>();
        const int maxItems = 7500;
        const int maxPolys = 2000;

        for (int gx = minGx; gx <= maxGx && outItems.Count < maxItems; gx++)
        {
            for (int gz = minGz; gz <= maxGz && outItems.Count < maxItems; gz++)
            {
                if (idx.GlobalItems.TryGetValue((gx, gz), out var list))
                    AppendItemsInRadius(list, cx, cz, r2, outItems, maxItems);
                if (outPolys.Count < maxPolys && idx.GlobalPolys.TryGetValue((gx, gz), out var plist))
                    AppendPolysInBox(plist, cx - r, cx + r, cz - r, cz + r, seenPolys, outPolys, maxPolys);
            }
        }

        int minTx = Math.Max(0, (int)MathF.Floor((cx - r) / TileSpanM));
        int maxTx = Math.Min(15, (int)MathF.Floor((cx + r) / TileSpanM));
        int minTz = Math.Max(0, (int)MathF.Floor((cz - r) / TileSpanM));
        int maxTz = Math.Min(15, (int)MathF.Floor((cz + r) / TileSpanM));

        string[] tiledPrefixes = ["placements-city-garden", "placements-wilderness-nature", "placements-street-grid"];
        string[] tiledCats = ["trees", "trees", "streetEdge"];

        for (int tx = minTx; tx <= maxTx; tx++)
        {
            for (int tz = minTz; tz <= maxTz; tz++)
            {
                for (int p = 0; p < tiledPrefixes.Length; p++)
                {
                    var fn = $"{tiledPrefixes[p]}-{tx}_{tz}.json";
                    var tile = GetOrLoadTile(idx, fn, tiledCats[p]);
                    if (outItems.Count < maxItems && tile.Items.Count > 0)
                        AppendItemsInRadius(tile.Items, cx, cz, r2, outItems, maxItems);
                    if (outPolys.Count < maxPolys && tile.Polys.Count > 0)
                        AppendPolysInBox(tile.Polys, cx - r, cx + r, cz - r, cz + r, seenPolys, outPolys, maxPolys);
                }
            }
        }

        return (200, new
        {
            ok = true,
            seedId,
            cx = Math.Round(cx, 1),
            cz = Math.Round(cz, 1),
            radius = Math.Round(r, 1),
            itemCount = outItems.Count,
            polylineCount = outPolys.Count,
            items = outItems,
            polylines = outPolys
        });
    }

    private DressingSeedIndex? GetOrBuildDressingIndex(string seedId)
    {
        var sceneDir = _worldViewer.ResolveSeedSceneDir(seedId);
        if (string.IsNullOrEmpty(sceneDir)) return null;
        var pDir = Path.Combine(sceneDir, "placements");
        if (!Directory.Exists(pDir)) return null;

        return _dressingCache.GetOrAdd(seedId, _ => BuildGlobalDressingIndex(pDir));
    }

    private static DressingSeedIndex BuildGlobalDressingIndex(string pDir)
    {
        var idx = new DressingSeedIndex(pDir);
        (string File, string Cat)[] globals =
        [
            ("placements-city-trees.json", "trees"),
            ("placements-fences.json", "fences"),
            ("placements-power-lines.json", "power"),
            ("placements-street-lamps.json", "street"),
            ("placements-traffic-lights.json", "street"),
            ("placements-street-signs.json", "street"),
            ("placements-street-furniture.json", "street"),
            ("placements-parked-cars.json", "parked"),
            ("placements-cliffs.json", "cliffs"),
            ("placements-water-surfaces-rocks.json", "cliffs"),
            ("placements-parks.json", "trees"),
            ("placements-wilderness-pois.json", "street")
        ];

        foreach (var (file, cat) in globals)
        {
            var fp = Path.Combine(pDir, file);
            if (!File.Exists(fp)) continue;
            var (items, polys) = ParsePlacementFile(fp, cat);
            foreach (var it in items)
            {
                var key = ((int)MathF.Floor(it.X / DressingCellM), (int)MathF.Floor(it.Z / DressingCellM));
                if (!idx.GlobalItems.TryGetValue(key, out var cell)) idx.GlobalItems[key] = cell = new List<DressItem>(16);
                cell.Add(it);
                idx.GlobalItemCount++;
            }
            foreach (var pl in polys)
            {
                int gx0 = (int)MathF.Floor(pl.MinX / DressingCellM), gx1 = (int)MathF.Floor(pl.MaxX / DressingCellM);
                int gz0 = (int)MathF.Floor(pl.MinZ / DressingCellM), gz1 = (int)MathF.Floor(pl.MaxZ / DressingCellM);
                for (int gx = gx0; gx <= gx1; gx++)
                    for (int gz = gz0; gz <= gz1; gz++)
                    {
                        var key = (gx, gz);
                        if (!idx.GlobalPolys.TryGetValue(key, out var cell)) idx.GlobalPolys[key] = cell = new List<DressPoly>(8);
                        cell.Add(pl);
                    }
                idx.GlobalPolyCount++;
            }
        }
        return idx;
    }

    private static (List<DressItem> Items, List<DressPoly> Polys) GetOrLoadTile(DressingSeedIndex idx, string fileName, string cat) =>
        idx.TileCache.GetOrAdd(fileName, fn =>
        {
            var fp = Path.Combine(idx.PlacementsDir, fn);
            return File.Exists(fp) ? ParsePlacementFile(fp, cat) : (new List<DressItem>(0), new List<DressPoly>(0));
        });

    private static (List<DressItem> Items, List<DressPoly> Polys) ParsePlacementFile(string path, string cat)
    {
        var items = new List<DressItem>();
        var polys = new List<DressPoly>();
        try
        {
            using var fs = File.OpenRead(path);
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;
            if (root.TryGetProperty("items", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (var it in arr.EnumerateArray())
                {
                    float x = (float)WorldSeedParser.GetDouble(it, "x");
                    float z = (float)WorldSeedParser.GetDouble(it, "z");
                    if (!float.IsFinite(x) || !float.IsFinite(z)) continue;
                    float y = (float)WorldSeedParser.GetDouble(it, "y");
                    float yaw = (float)WorldSeedParser.GetDouble(it, "yaw");
                    float sx = ReadScale(it, "sx");
                    float sy = ReadScale(it, "sy");
                    float sz = ReadScale(it, "sz");
                    var prefab = WorldSeedParser.GetStr(it, "prefab");
                    if (string.IsNullOrEmpty(prefab)) prefab = WorldSeedParser.GetStr(it, "kind");
                    if (string.IsNullOrEmpty(prefab)) continue;
                    items.Add(new DressItem(cat, prefab, x, y, z, yaw, sx, sy, sz));
                }
            }
            if (root.TryGetProperty("polylines", out var parr) && parr.ValueKind == JsonValueKind.Array)
            {
                foreach (var pl in parr.EnumerateArray())
                {
                    if (!pl.TryGetProperty("points", out var ptsEl) || ptsEl.ValueKind != JsonValueKind.Array) continue;
                    int n = ptsEl.GetArrayLength();
                    if (n < 2) continue;
                    var pts = new float[n * 3];
                    float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
                    int w = 0;
                    foreach (var p in ptsEl.EnumerateArray())
                    {
                        if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 3) continue;
                        float px = p[0].GetSingle(), py = p[1].GetSingle(), pz = p[2].GetSingle();
                        pts[w++] = px; pts[w++] = py; pts[w++] = pz;
                        if (px < minX) minX = px; if (px > maxX) maxX = px;
                        if (pz < minZ) minZ = pz; if (pz > maxZ) maxZ = pz;
                    }
                    if (w < 6) continue;
                    if (w < pts.Length) Array.Resize(ref pts, w);
                    var prefab = WorldSeedParser.GetStr(pl, "prefab");
                    if (string.IsNullOrEmpty(prefab)) prefab = WorldSeedParser.GetStr(pl, "kind");
                    if (string.IsNullOrEmpty(prefab)) continue;
                    float piece = (float)WorldSeedParser.GetDouble(pl, "piece");
                    polys.Add(new DressPoly(cat, prefab, piece > 0.1f ? piece : 3f, minX, maxX, minZ, maxZ, pts));
                }
            }
        }
        catch { /* non-fatal per placement file */ }
        return (items, polys);
    }

    private static float ReadScale(JsonElement el, string prop)
    {
        if (!el.TryGetProperty(prop, out var v) || v.ValueKind != JsonValueKind.Number) return 1f;
        var f = v.GetSingle();
        return float.IsFinite(f) && f > 0.01f ? f : 1f;
    }

    private static void AppendItemsInRadius(List<DressItem> list, float cx, float cz, float r2, List<object> dst, int cap)
    {
        for (int i = 0; i < list.Count && dst.Count < cap; i++)
        {
            var it = list[i];
            float dx = it.X - cx, dz = it.Z - cz;
            if (dx * dx + dz * dz > r2) continue;
            dst.Add(new
            {
                c = it.Cat, p = it.Prefab,
                x = MathF.Round(it.X, 2), y = MathF.Round(it.Y, 2), z = MathF.Round(it.Z, 2),
                yaw = MathF.Round(it.Yaw, 1),
                sx = MathF.Round(it.Sx, 2), sy = MathF.Round(it.Sy, 2), sz = MathF.Round(it.Sz, 2)
            });
        }
    }

    private static void AppendPolysInBox(
        List<DressPoly> list, float minX, float maxX, float minZ, float maxZ,
        HashSet<DressPoly> seen, List<object> dst, int cap)
    {
        for (int i = 0; i < list.Count && dst.Count < cap; i++)
        {
            var pl = list[i];
            if (pl.MaxX < minX || pl.MinX > maxX || pl.MaxZ < minZ || pl.MinZ > maxZ) continue;
            if (!seen.Add(pl)) continue;
            dst.Add(new { c = pl.Cat, p = pl.Prefab, piece = pl.Piece, pts = pl.Pts });
        }
    }
}
