// WorldScenePacker.ReserveDressing.cs - Detects large bounded urban/peri-urban open-space
// voids on post-conditioned road networks and builds deterministic Community Nature Reserve /
// Greenbelt Park spatial layers (central clearing, winding gravel trails, woodland groves).

using System.Collections.Concurrent;
using System.Text.Json;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Services;

public sealed partial class WorldScenePacker
{
    private const float ReserveGridStepM = 20f;
    private const float ReserveMinRoadEdgeM = 12f;
    private const float ReserveMinBldgEdgeM = 14f;
    private const int ReserveMinCells = 18;
    private const int ReserveMajorMinCells = 32;
    private const float ReserveMinDepthM = 40f;

    private readonly ConcurrentDictionary<string, ReserveLayer> _reserveCache = new(StringComparer.OrdinalIgnoreCase);

    private sealed class ReserveLayer
    {
        public LoadedWorldSimScene SceneRef { get; }
        public Dictionary<(int, int), List<DressItem>> Items { get; } = new();
        public Dictionary<(int, int), List<DressPoly>> Polys { get; } = new();
        public Dictionary<(int, int), List<TrailSeg>> TrailGrid { get; } = new();
        public Dictionary<(int, int), List<(float X, float Z)>> MouthGrid { get; } = new();
        public List<(float X, float Z)> Clearings { get; } = new();
        public int ReserveCount { get; set; }
        public int TotalItems { get; set; }
        public int TotalPolys { get; set; }
        public ReserveLayer(LoadedWorldSimScene sceneRef) { SceneRef = sceneRef; }
    }

    private readonly record struct ReserveCell(int Gx, int Gz, float X, float Z, float Y, float Slope, float Dr, float Db);
    private readonly record struct TrailAnchor(float Angle, float Dist, float Ux, float Uz, float Rx, float Rz);

    private ReserveLayer AppendReserveDressing(
        string seedId, LoadedWorldSimScene scene, DressingSeedIndex idx, float cx, float cz, float r, float r2,
        List<object> outItems, List<object> outPolys, HashSet<DressPoly> seenPolys, int maxItems, int maxPolys)
    {
        var layer = GetOrBuildReserveLayer(seedId, scene, idx);
        if (layer.TotalItems == 0 && layer.TotalPolys == 0) return layer;

        int minGx = (int)MathF.Floor((cx - r) / DressingCellM);
        int maxGx = (int)MathF.Floor((cx + r) / DressingCellM);
        int minGz = (int)MathF.Floor((cz - r) / DressingCellM);
        int maxGz = (int)MathF.Floor((cz + r) / DressingCellM);

        for (int gx = minGx; gx <= maxGx && outItems.Count < maxItems; gx++)
        {
            for (int gz = minGz; gz <= maxGz && outItems.Count < maxItems; gz++)
            {
                if (layer.Items.TryGetValue((gx, gz), out var list))
                    AppendItemsInRadius(list, cx, cz, r2, outItems, maxItems);
                if (outPolys.Count < maxPolys && layer.Polys.TryGetValue((gx, gz), out var plist))
                    AppendPolysInBox(plist, cx - r, cx + r, cz - r, cz + r, seenPolys, outPolys, maxPolys);
            }
        }
        return layer;
    }

    private ReserveLayer GetOrBuildReserveLayer(string seedId, LoadedWorldSimScene scene, DressingSeedIndex idx)
    {
        if (_reserveCache.TryGetValue(seedId, out var existing) && ReferenceEquals(existing.SceneRef, scene))
            return existing;
        var water = TryGetWaterGrid(seedId);
        var built = BuildSeedReserveLayer(scene, water, idx.PowerPoleGrid, idx.ParkBenchAnchors);
        _reserveCache[seedId] = built;
        return built;
    }

    private SeedWaterGrid? TryGetWaterGrid(string seedId)
    {
        if (_cache.TryGetValue(seedId, out var packed)) return packed.Water;
        var sceneDir = _worldViewer.ResolveSeedSceneDir(seedId);
        if (string.IsNullOrEmpty(sceneDir)) return null;
        var sceneJson = Path.Combine(sceneDir, "scene.json");
        if (!File.Exists(sceneJson)) return null;
        try
        {
            using var fs = File.OpenRead(sceneJson);
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;
            var crop = root.GetProperty("crop");
            int w = WorldSeedParser.GetInt(crop, "width"), h = WorldSeedParser.GetInt(crop, "height");
            float cell = (float)WorldSeedParser.GetDouble(root, "cellSizeMeters");
            var orig = crop.GetProperty("originXZ");
            float sea = root.TryGetProperty("source", out var srcEl)
                ? (float)WorldSeedParser.GetDouble(srcEl, "seaLevelWorldY") : 0f;
            byte[]? mask = null;
            if (root.TryGetProperty("water", out var wEl) && wEl.TryGetProperty("data", out var wd) && wd.ValueKind == JsonValueKind.String)
                mask = Convert.FromBase64String(wd.GetString() ?? "");
            return new SeedWaterGrid(mask, w, h, cell, orig[0].GetSingle(), orig[1].GetSingle(), sea);
        }
        catch { return null; }
    }

    private static ReserveLayer BuildSeedReserveLayer(
        LoadedWorldSimScene scene, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid,
        List<(float X, float Z)>? parkBenchAnchors)
    {
        var layer = new ReserveLayer(scene);
        if (scene.Cities == null || scene.Cities.Count == 0 || scene.Terrain == null) return layer;

        var globalClaimed = new HashSet<(int, int)>();
        for (int c = 0; c < scene.Cities.Count; c++)
        {
            var st = scene.Cities[c].Settlement;
            float half = MathF.Max(st.HalfExtentX, st.HalfExtentZ);
            if (half < 180f) continue;
            PopulateCityReserves(scene, water, st.CenterX, st.CenterZ, MathF.Min(760f, half + 160f), poleGrid, parkBenchAnchors, globalClaimed, layer);
        }
        return layer;
    }

    private static void PopulateCityReserves(
        LoadedWorldSimScene scene, SeedWaterGrid? water, float cx, float cz, float span,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid,
        List<(float X, float Z)>? parkBenchAnchors,
        HashSet<(int, int)> globalClaimed, ReserveLayer layer)
    {
        var roadGrid = BuildLocalRoadFilterGrid(scene, cx, cz, span + 140f);
        if (roadGrid == null) return;
        var bldgGrid = BuildLocalBuildingFilterGrid(scene, cx, cz, span + 140f);
        var pocketParks = CollectPocketParkZones(scene, water, cx, cz, span + 60f, roadGrid, bldgGrid, parkBenchAnchors);
        var openCells = SampleOpenReserveCells(scene, water, cx, cz, span, roadGrid, bldgGrid);
        if (openCells.Count < ReserveMinCells) return;

        var comps = ExtractReserveComponents(openCells, globalClaimed, roadGrid, pocketParks);
        for (int i = 0; i < comps.Count; i++)
            DressSingleReserve(comps[i], scene.Terrain, water, roadGrid, bldgGrid, poleGrid, pocketParks, layer);
    }

    private static Dictionary<(int, int), ReserveCell> SampleOpenReserveCells(
        LoadedWorldSimScene scene, SeedWaterGrid? water, float cx, float cz, float span,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid)
    {
        var map = new Dictionary<(int, int), ReserveCell>(512);
        int g0x = (int)MathF.Floor((cx - span) / ReserveGridStepM);
        int g1x = (int)MathF.Ceiling((cx + span) / ReserveGridStepM);
        int g0z = (int)MathF.Floor((cz - span) / ReserveGridStepM);
        int g1z = (int)MathF.Ceiling((cz + span) / ReserveGridStepM);
        float span2 = span * span;

        for (int gx = g0x; gx <= g1x; gx++)
        for (int gz = g0z; gz <= g1z; gz++)
        {
            float x = (gx + 0.5f) * ReserveGridStepM, z = (gz + 0.5f) * ReserveGridStepM;
            if ((x - cx) * (x - cx) + (z - cz) * (z - cz) > span2) continue;
            if (IsWaterOrShore(x, z, scene.Terrain, water, 2.0f, 1)) continue;
            float y = scene.Terrain.Sample(x, z);
            float sl = SampleReserveSlope(scene.Terrain, x, z, 8f);
            if (sl > 0.30f) continue;
            float dr = NearestRoadEdgeDistance(x, z, roadGrid, 165f);
            if (dr < ReserveMinRoadEdgeM) continue;
            float db = NearestBuildingEdgeDistance(x, z, bldgGrid, 165f);
            if (db < ReserveMinBldgEdgeM) continue;
            map[(gx, gz)] = new ReserveCell(gx, gz, x, z, y, sl, dr, db);
        }
        return map;
    }

    private static List<List<ReserveCell>> ExtractReserveComponents(
        Dictionary<(int, int), ReserveCell> openCells,
        HashSet<(int, int)> globalClaimed,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        List<PocketParkZone> pocketParks)
    {
        var visited = new HashSet<(int, int)>(openCells.Count);
        var comps = new List<List<ReserveCell>>();
        var q = new Queue<(int, int)>();
        ReadOnlySpan<(int Ox, int Oz)> dirs = [(1, 0), (-1, 0), (0, 1), (0, -1)];

        foreach (var kv in openCells)
        {
            if (visited.Contains(kv.Key) || globalClaimed.Contains(kv.Key)) continue;
            var members = new List<ReserveCell>(64);
            visited.Add(kv.Key);
            q.Enqueue(kv.Key);
            float maxDr = 0f;
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                var cell = openCells[cur];
                members.Add(cell);
                if (cell.Dr > maxDr) maxDr = cell.Dr;
                for (int d = 0; d < dirs.Length; d++)
                {
                    var nk = (cur.Item1 + dirs[d].Ox, cur.Item2 + dirs[d].Oz);
                    if (visited.Add(nk) && openCells.ContainsKey(nk) && !globalClaimed.Contains(nk))
                        q.Enqueue(nk);
                }
            }
            if (members.Count < ReserveMinCells || maxDr < ReserveMinDepthM) continue;
            var deep = PickClearingCell(members, pocketParks);
            if (CountBoundedRoadDirections(deep.X, deep.Z, roadGrid) < 2) continue;
            foreach (var m in members) globalClaimed.Add((m.Gx, m.Gz));
            comps.Add(members);
        }
        return comps;
    }

    private static ReserveCell PickClearingCell(List<ReserveCell> cells, List<PocketParkZone>? pocketParks = null)
    {
        float sx = 0f, sz = 0f;
        for (int i = 0; i < cells.Count; i++) { sx += cells[i].X; sz += cells[i].Z; }
        float mx = sx / cells.Count, mz = sz / cells.Count;

        ReserveCell best = cells[0];
        float bestScore = float.NegativeInfinity;
        for (int i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            float dCen = MathF.Sqrt((c.X - mx) * (c.X - mx) + (c.Z - mz) * (c.Z - mz));
            float depth = MathF.Min(c.Dr, c.Db);
            float slopePen = c.Slope > 0.12f ? (c.Slope - 0.12f) * 260f : c.Slope * 40f;
            float parkPen = IsNearPocketParkZone(c.X, c.Z, pocketParks, 8f) ? 240f : 0f;
            float score = MathF.Min(depth, 90f) * 1.15f - dCen * 0.45f - slopePen - parkPen;
            if (score > bestScore) { bestScore = score; best = c; }
        }
        return best;
    }

    private static int CountBoundedRoadDirections(
        float cx, float cz,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid)
    {
        int hits = 0;
        for (int k = 0; k < 8; k++)
        {
            float ang = k * (MathF.PI * 0.25f);
            float ux = MathF.Cos(ang), uz = MathF.Sin(ang);
            for (float d = 24f; d <= 280f; d += 16f)
            {
                if (IsNearConditionedRoad(cx + ux * d, cz + uz * d, 10f, roadGrid)) { hits++; break; }
            }
        }
        return hits;
    }

    private static List<TrailAnchor> FindReserveTrailAnchors(
        ReserveCell clearing, WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid,
        List<PocketParkZone> pocketParks)
    {
        var cands = new List<TrailAnchor>(16);
        for (int k = 0; k < 16; k++)
        {
            float ang = k * (MathF.PI / 8f);
            float ux = MathF.Cos(ang), uz = MathF.Sin(ang);
            var hit = RaycastRoadEdge(clearing.X, clearing.Z, ux, uz, terrain, water, roadGrid, bldgGrid, poleGrid, pocketParks);
            if (hit.HasValue) cands.Add(new TrailAnchor(ang, hit.Value.Dist, ux, uz, hit.Value.Rx, hit.Value.Rz));
        }
        cands.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        var chosen = new List<TrailAnchor>(4);
        for (int i = 0; i < cands.Count && chosen.Count < 4; i++)
        {
            bool tooClose = false;
            for (int j = 0; j < chosen.Count; j++)
            {
                float dot = cands[i].Ux * chosen[j].Ux + cands[i].Uz * chosen[j].Uz;
                if (dot > 0.35f) { tooClose = true; break; }
            }
            if (!tooClose) chosen.Add(cands[i]);
        }
        return chosen;
    }

    private static (float Dist, float Rx, float Rz)? RaycastRoadEdge(
        float cx, float cz, float ux, float uz, WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid,
        List<PocketParkZone> pocketParks)
    {
        for (float d = 10f; d <= 275f; d += 2.0f)
        {
            float wx = cx + ux * d, wz = cz + uz * d;
            if (IsWaterOrShore(wx, wz, terrain, water, 1.8f, 0)) return null;
            if (SampleReserveSlope(terrain, wx, wz, 5f) > 0.28f) return null;
            if (IsNearConditionedBuilding(wx, wz, 5.5f, bldgGrid)) return null;
            if (IsNearPocketParkZone(wx, wz, pocketParks)) return null;
            if (IsNearAnyPole(wx, wz, 2.2f, poleGrid)) return null;
            float dr = NearestRoadEdgeDistance(wx, wz, roadGrid, 14f);
            if (dr <= 3.1f)
            {
                if (d < 24f) return null;
                float back = dr < 2.95f ? MathF.Min(2.0f, 3.05f - dr) : 0f;
                return (d - back, cx + ux * (d - back), cz + uz * (d - back));
            }
        }
        return null;
    }

    private static float[]? BuildWindingTrailPoly(
        float ax, float az, float bx, float bz, float startTrim, float amp,
        WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid,
        List<PocketParkZone> pocketParks)
    {
        float dx = bx - ax, dz = bz - az, total = MathF.Sqrt(dx * dx + dz * dz);
        if (total < startTrim + 14f) return null;
        float ux = dx / total, uz = dz / total;
        float sx = ax + ux * startTrim, sz = az + uz * startTrim;
        float span = total - startTrim;
        float arcLen = MathF.Sqrt(span * span + (MathF.PI * MathF.Abs(amp)) * (MathF.PI * MathF.Abs(amp)));
        int segs = Math.Clamp((int)MathF.Ceiling(arcLen / 2.6f), 4, 180);
        float px = -uz, pz = ux;

        foreach (float tryAmp in new[] { amp, amp * 0.45f, -amp * 0.45f, 0f })
        {
            var pts = TrySampleTrailCurve(sx, sz, bx, bz, px, pz, segs, tryAmp, terrain, water, roadGrid, bldgGrid, poleGrid, pocketParks);
            if (pts != null) return pts;
        }
        return null;
    }

    private static float[]? TrySampleTrailCurve(
        float sx, float sz, float ex, float ez, float px, float pz, int segs, float amp,
        WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid,
        List<PocketParkZone> pocketParks)
    {
        var pts = new float[(segs + 1) * 3];
        for (int i = 0; i <= segs; i++)
        {
            float t = (float)i / segs;
            float wave = MathF.Sin(MathF.PI * t) * amp + MathF.Sin(MathF.PI * 2f * t) * (amp * 0.22f);
            float x = sx + (ex - sx) * t + px * wave;
            float z = sz + (ez - sz) * t + pz * wave;
            if (IsWaterOrShore(x, z, terrain, water, 1.8f, 0)) return null;
            if (IsNearConditionedBuilding(x, z, 5.2f, bldgGrid)) return null;
            if (IsNearPocketParkZone(x, z, pocketParks)) return null;
            if (IsNearAnyPole(x, z, 2.2f, poleGrid)) return null;
            if (i > 0 && i < segs && IsNearConditionedRoad(x, z, 3.1f, roadGrid)) return null;
            if (i > 0 && !ValidateDenseTrailSegment(pts[(i - 1) * 3], pts[(i - 1) * 3 + 2], x, z, terrain, poleGrid, pocketParks))
                return null;
            pts[i * 3] = x; pts[i * 3 + 1] = terrain.Sample(x, z); pts[i * 3 + 2] = z;
        }
        return pts;
    }
}
