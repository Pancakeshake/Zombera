// WorldScenePacker.BaselineDressing.cs - Spatial-indexed baseline world placements & edge-kit API.
// Streams trees, gardens, wilderness nature, fences, power poles/lines, street lamps, traffic lights,
// street signs, furniture, parked cars, cliffs, and street-edge kerbs/footpaths around (cx, cz, r).

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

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
        public Dictionary<(int, int), List<(float X, float Z)>> PowerPoleGrid { get; set; } = new();
        public List<(float X, float Z)> ParkBenchAnchors { get; } = new();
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

    public (int Code, object Body) GetBaselineDressing(
        string seedId, float cx, float cz, float radius, LoadedWorldSimScene? conditionedScene = null)
    {
        if (!IsValidSeedId(seedId)) return (400, new { ok = false, error = "invalid seed id" });
        var idx = GetOrBuildDressingIndex(seedId);
        if (idx is null)
            return (200, new { ok = true, seedId, cx, cz, radius, items = Array.Empty<object>(), polylines = Array.Empty<object>() });

        float r = Math.Clamp(radius <= 0 ? 420f : radius, 60f, 900f);
        float r2 = r * r;
        var powerRoadGrid = BuildLocalRoadFilterGrid(conditionedScene, cx, cz, r + 40f);
        var bldgFilterGrid = BuildLocalBuildingFilterGrid(conditionedScene, cx, cz, r + 48f);
        var bldgObbGrid = BuildLocalBuildingObbGrid(conditionedScene, powerRoadGrid, cx, cz, r + 48f);
        int minGx = (int)MathF.Floor((cx - r) / DressingCellM);
        int maxGx = (int)MathF.Floor((cx + r) / DressingCellM);
        int minGz = (int)MathF.Floor((cz - r) / DressingCellM);
        int maxGz = (int)MathF.Floor((cz + r) / DressingCellM);

        var outItems = new List<object>(2048);
        var outPolys = new List<object>(512);
        var seenPolys = new HashSet<DressPoly>();
        const int maxItems = 7500;
        const int maxPolys = 2000;

        ReserveLayer? reserveLayer = conditionedScene != null
            ? AppendReserveDressing(seedId, conditionedScene, idx, cx, cz, r, r2, outItems, outPolys, seenPolys, maxItems, maxPolys)
            : null;

        for (int gx = minGx; gx <= maxGx && outItems.Count < maxItems; gx++)
        {
            for (int gz = minGz; gz <= maxGz && outItems.Count < maxItems; gz++)
            {
                if (idx.GlobalItems.TryGetValue((gx, gz), out var list))
                    AppendItemsInRadius(list, cx, cz, r2, outItems, maxItems, powerRoadGrid, bldgFilterGrid, reserveLayer, bldgObbGrid);
                if (outPolys.Count < maxPolys && idx.GlobalPolys.TryGetValue((gx, gz), out var plist))
                    AppendPolysInBox(plist, cx - r, cx + r, cz - r, cz + r, seenPolys, outPolys, maxPolys, powerRoadGrid);
            }
        }

        int minTx = Math.Max(0, (int)MathF.Floor((cx - r) / TileSpanM));
        int maxTx = Math.Min(15, (int)MathF.Floor((cx + r) / TileSpanM));
        int minTz = Math.Max(0, (int)MathF.Floor((cz - r) / TileSpanM));
        int maxTz = Math.Min(15, (int)MathF.Floor((cz + r) / TileSpanM));

        // When conditioned road mesh (ZRM1) is active, integrated curbs/sidewalks replace pre-baked street-grid slabs.
        string[] tiledPrefixes = conditionedScene != null
            ? ["placements-city-garden", "placements-wilderness-nature"]
            : ["placements-city-garden", "placements-wilderness-nature", "placements-street-grid"];
        string[] tiledCats = conditionedScene != null
            ? ["trees", "trees"]
            : ["trees", "trees", "streetEdge"];

        for (int tx = minTx; tx <= maxTx; tx++)
        {
            for (int tz = minTz; tz <= maxTz; tz++)
            {
                for (int p = 0; p < tiledPrefixes.Length; p++)
                {
                    var fn = $"{tiledPrefixes[p]}-{tx}_{tz}.json";
                    var tile = GetOrLoadTile(idx, fn, tiledCats[p]);
                    if (outItems.Count < maxItems && tile.Items.Count > 0)
                        AppendItemsInRadius(tile.Items, cx, cz, r2, outItems, maxItems, powerRoadGrid, bldgFilterGrid, reserveLayer, bldgObbGrid);
                    if (outPolys.Count < maxPolys && tile.Polys.Count > 0)
                        AppendPolysInBox(tile.Polys, cx - r, cx + r, cz - r, cz + r, seenPolys, outPolys, maxPolys, powerRoadGrid);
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
            if (string.Equals(cat, "power", StringComparison.Ordinal))
                (items, polys, idx.PowerPoleGrid) = DeduplicatePowerPolesAndRemapWires(items, polys);
            bool isParksFile = string.Equals(file, "placements-parks.json", StringComparison.OrdinalIgnoreCase);
            foreach (var it in items)
            {
                if (isParksFile && it.Prefab.Contains("Bench", StringComparison.OrdinalIgnoreCase))
                    idx.ParkBenchAnchors.Add((it.X, it.Z));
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

    private static void AppendItemsInRadius(
        List<DressItem> list, float cx, float cz, float r2, List<object> dst, int cap,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>>? powerRoadGrid = null,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgFilterGrid = null,
        ReserveLayer? reserveLayer = null,
        Dictionary<(int, int), List<BuildingObbGuard>>? bldgObbGrid = null)
    {
        for (int i = 0; i < list.Count && dst.Count < cap; i++)
        {
            var it = list[i];
            float dx = it.X - cx, dz = it.Z - cz;
            if (dx * dx + dz * dz > r2) continue;
            if (powerRoadGrid != null && !IsItemSupportedByConditionedWorld(it, powerRoadGrid, bldgFilterGrid, bldgObbGrid)) continue;
            if (reserveLayer != null && IsBaselineItemBlockedByReserve(it, reserveLayer)) continue;
            dst.Add(new { c = it.Cat, p = it.Prefab, x = MathF.Round(it.X, 2), y = MathF.Round(it.Y, 2), z = MathF.Round(it.Z, 2), yaw = MathF.Round(it.Yaw, 1), sx = MathF.Round(it.Sx, 2), sy = MathF.Round(it.Sy, 2), sz = MathF.Round(it.Sz, 2) });
        }
    }

    private static bool IsItemSupportedByConditionedWorld(
        DressItem it,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        Dictionary<(int, int), List<BuildingObbGuard>>? bldgObbGrid = null)
    {
        if (string.Equals(it.Cat, "streetEdge", StringComparison.Ordinal)) return false;
        if (string.Equals(it.Cat, "power", StringComparison.Ordinal))
            return IsNearConditionedRoad(it.X, it.Z, 19.0f, roadGrid);
        if (string.Equals(it.Cat, "parked", StringComparison.Ordinal))
            return IsParkedCarSupportedByConditionedWorld(it.X, it.Z, roadGrid, bldgGrid)
                && IsParkedCarClearOfBuildingsStairsAndSidewalks(it, roadGrid, bldgObbGrid);
        if (string.Equals(it.Cat, "street", StringComparison.Ordinal))
            return IsStreetPropSupportedByConditionedRoad(it, roadGrid);
        return true;
    }

    private static bool IsStreetPropSupportedByConditionedRoad(
        DressItem it,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid)
    {
        var p = it.Prefab;
        if (p.Contains("Footpath", StringComparison.OrdinalIgnoreCase)
            || p.Contains("Kerb", StringComparison.OrdinalIgnoreCase)
            || p.Contains("DrivewayApron", StringComparison.OrdinalIgnoreCase))
            return false;
        bool roadsideOnly = p.Contains("StreetLamp", StringComparison.OrdinalIgnoreCase)
            || p.Contains("Street_Sign", StringComparison.OrdinalIgnoreCase)
            || p.Contains("Traffic_Signal", StringComparison.OrdinalIgnoreCase)
            || p.Contains("Fire_Hydrant", StringComparison.OrdinalIgnoreCase);
        return !roadsideOnly || IsNearConditionedRoad(it.X, it.Z, 16.0f, roadGrid);
    }

    private static bool IsParkedCarSupportedByConditionedWorld(
        float x, float z,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid) =>
        IsNearConditionedRoad(x, z, 14.0f, roadGrid) || IsNearConditionedBuilding(x, z, 36.0f, bldgGrid);

    private static Dictionary<(int, int), List<(float X, float Z, float Rad)>>? BuildLocalBuildingFilterGrid(
        LoadedWorldSimScene? scene, float cx, float cz, float radius)
    {
        var bldgs = scene?.Buildings;
        if (bldgs == null || bldgs.Count == 0) return null;
        const float cell = 40f;
        float r2 = radius * radius;
        var grid = new Dictionary<(int, int), List<(float, float, float)>>(64);
        for (int i = 0; i < bldgs.Count; i++)
        {
            var b = bldgs[i];
            float dx = b.X - cx, dz = b.Z - cz;
            if (dx * dx + dz * dz > r2) continue;
            var key = ((int)MathF.Floor(b.X / cell), (int)MathF.Floor(b.Z / cell));
            if (!grid.TryGetValue(key, out var bucket)) grid[key] = bucket = new List<(float, float, float)>(8);
            bucket.Add((b.X, b.Z, 0.5f * MathF.Max(b.Width, b.Depth)));
        }
        return grid.Count > 0 ? grid : null;
    }

    private static bool IsNearConditionedBuilding(
        float x, float z, float maxClearM,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? grid)
    {
        if (grid == null || grid.Count == 0) return false;
        const float cell = 40f;
        int gx = (int)MathF.Floor(x / cell), gz = (int)MathF.Floor(z / cell);
        for (int ox = -1; ox <= 1; ox++)
        for (int oz = -1; oz <= 1; oz++)
            if (CellHasBuildingWithin(x, z, gx + ox, gz + oz, maxClearM, grid)) return true;
        return false;
    }

    private static bool CellHasBuildingWithin(
        float x, float z, int cx, int cz, float maxClearM,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>> grid)
    {
        if (!grid.TryGetValue((cx, cz), out var bucket)) return false;
        for (int k = 0; k < bucket.Count; k++)
        {
            var b = bucket[k];
            float lim = maxClearM + b.Rad;
            float dx = x - b.X, dz = z - b.Z;
            if (dx * dx + dz * dz <= lim * lim) return true;
        }
        return false;
    }

    private static void AppendPolysInBox(
        List<DressPoly> list, float minX, float maxX, float minZ, float maxZ,
        HashSet<DressPoly> seen, List<object> dst, int cap,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>>? powerRoadGrid = null)
    {
        for (int i = 0; i < list.Count && dst.Count < cap; i++)
        {
            var pl = list[i];
            if (pl.MaxX < minX || pl.MinX > maxX || pl.MaxZ < minZ || pl.MinZ > maxZ) continue;
            if (!seen.Add(pl)) continue;
            if (powerRoadGrid != null && string.Equals(pl.Cat, "streetEdge", StringComparison.Ordinal))
                continue;
            if (powerRoadGrid != null && string.Equals(pl.Cat, "power", StringComparison.Ordinal)
                && !IsPowerPolyNearConditionedRoad(pl.Pts, powerRoadGrid))
                continue;
            dst.Add(new { c = pl.Cat, p = pl.Prefab, piece = pl.Piece, pts = pl.Pts });
        }
    }

    private static Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>>? BuildLocalRoadFilterGrid(
        LoadedWorldSimScene? scene, float cx, float cz, float radius)
    {
        if (scene == null) return null;
        var roads = scene.QueryPolylinesNear(cx, cz, radius);
        if (roads.Count == 0) return null;
        var grid = new Dictionary<(int, int), List<(float, float, float, float, float)>>(roads.Count * 4);
        for (var r = 0; r < roads.Count; r++)
            IndexRoadIntoFilterGrid(roads[r], grid);
        return grid;
    }

    private static void IndexRoadIntoFilterGrid(
        RoadPolyline rd, Dictionary<(int, int), List<(float, float, float, float, float)>> grid)
    {
        var pts = rd.pointsXZ;
        if (pts == null || pts.Count < 2) return;
        var hw = MathF.Max(2.4f, rd.widthMeters * 0.5f);
        for (var i = 1; i < pts.Count; i++)
            InsertSegIntoFilterGrid(pts[i - 1].x, pts[i - 1].y, pts[i].x, pts[i].y, hw, grid);
    }

    private static void InsertSegIntoFilterGrid(
        float ax, float az, float bx, float bz, float hw,
        Dictionary<(int, int), List<(float, float, float, float, float)>> grid)
    {
        const float cell = 28f;
        int x0 = (int)MathF.Floor(MathF.Min(ax, bx) / cell), x1 = (int)MathF.Floor(MathF.Max(ax, bx) / cell);
        int z0 = (int)MathF.Floor(MathF.Min(az, bz) / cell), z1 = (int)MathF.Floor(MathF.Max(az, bz) / cell);
        for (int gx = x0; gx <= x1; gx++)
        for (int gz = z0; gz <= z1; gz++)
        {
            if (!grid.TryGetValue((gx, gz), out var bucket)) grid[(gx, gz)] = bucket = new List<(float, float, float, float, float)>(8);
            bucket.Add((ax, az, bx, bz, hw));
        }
    }

    private static bool IsPowerPolyNearConditionedRoad(
        float[] pts, Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> grid)
    {
        int n = pts.Length / 3;
        if (n < 2) return false;
        for (int i = 0; i < n; i++)
            if (!IsNearConditionedRoad(pts[i * 3], pts[i * 3 + 2], 19.0f, grid)) return false;
        for (int i = 1; i < n; i++)
        {
            float mx = 0.5f * (pts[(i - 1) * 3] + pts[i * 3]);
            float mz = 0.5f * (pts[(i - 1) * 3 + 2] + pts[i * 3 + 2]);
            if (!IsNearConditionedRoad(mx, mz, 24.0f, grid)) return false;
        }
        return true;
    }

    private static bool IsNearConditionedRoad(
        float x, float z, float maxClearM,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> grid)
    {
        const float cell = 28f;
        int gx = (int)MathF.Floor(x / cell), gz = (int)MathF.Floor(z / cell);
        for (int ox = -1; ox <= 1; ox++)
        for (int oz = -1; oz <= 1; oz++)
            if (CellHasRoadWithin(x, z, gx + ox, gz + oz, maxClearM, grid)) return true;
        return false;
    }

    private static bool CellHasRoadWithin(
        float x, float z, int cx, int cz, float maxClearM,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> grid)
    {
        if (!grid.TryGetValue((cx, cz), out var bucket)) return false;
        for (int k = 0; k < bucket.Count; k++)
        {
            var seg = bucket[k];
            float abx = seg.Bx - seg.Ax, abz = seg.Bz - seg.Az;
            float l2 = abx * abx + abz * abz;
            float t = l2 > 1e-5f ? Math.Clamp(((x - seg.Ax) * abx + (z - seg.Az) * abz) / l2, 0f, 1f) : 0f;
            float dx = x - (seg.Ax + abx * t), dz = z - (seg.Az + abz * t);
            float lim = maxClearM + seg.Hw;
            if (dx * dx + dz * dz <= lim * lim) return true;
        }
        return false;
    }
}
