// WorldScenePacker.ReserveDressing.Guards.cs - Global utility pole deduplication & wire remapping (#9),
// deterministic pocket-park exclusion zones & paved-path tree/planter clearance (#4), and dense
// terrain/pole-validated reserve trail guards matching world-dressing.js evalFenceSlot limits (#6).

using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Services;

public sealed partial class WorldScenePacker
{
    private const float MinUtilityPoleSepM = 14.0f;
    private const float PoleGridCellM = 16.0f;
    private const float WirePoleMatchM = 1.5f;
    private const float MinWireSpanM = 1.5f;

    private const float TrailClearCenterM = 2.8f;
    private const float TrailClearMouthM = 3.5f;
    private const float ClearingClearPropM = 8.2f;
    private const float TrailGridCellM = 32.0f;

    private readonly record struct PocketParkZone(float X, float Z, float Radius, float RoadX, float RoadZ, bool HasRoadLink);
    private readonly record struct TrailSeg(float Ax, float Az, float Bx, float Bz);

    private static (List<DressItem> Kept, List<DressPoly> Polys, Dictionary<(int, int), List<(float X, float Z)>> PoleGrid)
        DeduplicatePowerPolesAndRemapWires(List<DressItem> rawItems, List<DressPoly> rawPolys)
    {
        if (rawItems.Count == 0)
            return (rawItems, rawPolys, new Dictionary<(int, int), List<(float, float)>>());

        var rawGrid = BuildRawPoleIndexGrid(rawItems);
        var wireDegree = CountPoleWireDegrees(rawItems, rawPolys, rawGrid);
        var order = BuildPolePriorityOrder(rawItems, wireDegree);

        var keptGrid = new Dictionary<(int, int), List<int>>(rawItems.Count / 2);
        var remap = new int[rawItems.Count];
        var kept = new List<DressItem>(rawItems.Count);
        var poleGrid = new Dictionary<(int, int), List<(float, float)>>(rawItems.Count / 2);

        for (int o = 0; o < order.Length; o++)
        {
            int idx = order[o];
            var p = rawItems[idx];
            int mergeInto = FindNearestKeptPole(rawItems, keptGrid, p.X, p.Z, MinUtilityPoleSepM);
            if (mergeInto >= 0)
            {
                remap[idx] = mergeInto;
                continue;
            }
            remap[idx] = idx;
            kept.Add(p);
            InsertIntIntoCell(keptGrid, p.X, p.Z, idx);
            InsertPosIntoCell(poleGrid, p.X, p.Z);
        }

        var remappedPolys = new List<DressPoly>(rawPolys.Count);
        for (int i = 0; i < rawPolys.Count; i++)
        {
            var updated = RemapSinglePowerPoly(rawPolys[i], rawItems, rawGrid, remap);
            if (updated != null) remappedPolys.Add(updated);
        }
        return (kept, remappedPolys, poleGrid);
    }

    private static int GetPolePriority(string prefab)
    {
        if (prefab.Contains("Transformer", StringComparison.OrdinalIgnoreCase)) return 3;
        if (prefab.Contains("Strain", StringComparison.OrdinalIgnoreCase)) return 2;
        return 1;
    }

    private static Dictionary<(int, int), List<int>> BuildRawPoleIndexGrid(List<DressItem> poles)
    {
        var grid = new Dictionary<(int, int), List<int>>(poles.Count / 2);
        for (int i = 0; i < poles.Count; i++)
            InsertIntIntoCell(grid, poles[i].X, poles[i].Z, i);
        return grid;
    }

    private static int[] CountPoleWireDegrees(
        List<DressItem> poles, List<DressPoly> polys, Dictionary<(int, int), List<int>> rawGrid)
    {
        var deg = new int[poles.Count];
        for (int i = 0; i < polys.Count; i++)
        {
            var pts = polys[i].Pts;
            for (int k = 0; k < pts.Length; k += 3)
            {
                int match = FindNearestKeptPole(poles, rawGrid, pts[k], pts[k + 2], WirePoleMatchM);
                if (match >= 0) deg[match]++;
            }
        }
        return deg;
    }

    private static int[] BuildPolePriorityOrder(List<DressItem> poles, int[] wireDegree)
    {
        var order = new int[poles.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            int cmp = GetPolePriority(poles[b].Prefab).CompareTo(GetPolePriority(poles[a].Prefab));
            if (cmp != 0) return cmp;
            cmp = wireDegree[b].CompareTo(wireDegree[a]);
            if (cmp != 0) return cmp;
            cmp = poles[a].X.CompareTo(poles[b].X);
            return cmp != 0 ? cmp : poles[a].Z.CompareTo(poles[b].Z);
        });
        return order;
    }

    private static int FindNearestKeptPole(
        List<DressItem> poles, Dictionary<(int, int), List<int>> grid, float x, float z, float maxDist)
    {
        int gx = (int)MathF.Floor(x / PoleGridCellM), gz = (int)MathF.Floor(z / PoleGridCellM);
        float bestD2 = maxDist * maxDist;
        int best = -1;
        for (int ox = -1; ox <= 1; ox++)
        for (int oz = -1; oz <= 1; oz++)
        {
            if (!grid.TryGetValue((gx + ox, gz + oz), out var bucket)) continue;
            for (int k = 0; k < bucket.Count; k++)
            {
                int pi = bucket[k];
                float dx = poles[pi].X - x, dz = poles[pi].Z - z;
                float d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; best = pi; }
            }
        }
        return best;
    }

    private static DressPoly? RemapSinglePowerPoly(
        DressPoly pl, List<DressItem> rawItems, Dictionary<(int, int), List<int>> rawGrid, int[] remap)
    {
        var src = pl.Pts;
        int n = src.Length / 3;
        if (n < 2) return null;

        var buf = new List<float>(src.Length);
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        float minSpan2 = MinWireSpanM * MinWireSpanM;

        for (int i = 0; i < n; i++)
        {
            float vx = src[i * 3], vy = src[i * 3 + 1], vz = src[i * 3 + 2];
            int match = FindNearestKeptPole(rawItems, rawGrid, vx, vz, WirePoleMatchM);
            if (match >= 0 && remap[match] != match)
            {
                var rawP = rawItems[match];
                var keptP = rawItems[remap[match]];
                vx = keptP.X;
                vy = keptP.Y + (vy - rawP.Y);
                vz = keptP.Z;
            }
            if (buf.Count >= 3)
            {
                float dx = vx - buf[buf.Count - 3], dz = vz - buf[buf.Count - 1];
                if (dx * dx + dz * dz < minSpan2) continue;
            }
            buf.Add(vx); buf.Add(vy); buf.Add(vz);
            if (vx < minX) minX = vx; if (vx > maxX) maxX = vx;
            if (vz < minZ) minZ = vz; if (vz > maxZ) maxZ = vz;
        }

        if (buf.Count < 6) return null;
        return new DressPoly(pl.Cat, pl.Prefab, pl.Piece, minX, maxX, minZ, maxZ, buf.ToArray());
    }

    private static void InsertIntIntoCell(Dictionary<(int, int), List<int>> grid, float x, float z, int val)
    {
        var key = ((int)MathF.Floor(x / PoleGridCellM), (int)MathF.Floor(z / PoleGridCellM));
        if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>(4);
        list.Add(val);
    }

    private static void InsertPosIntoCell(Dictionary<(int, int), List<(float X, float Z)>> grid, float x, float z)
    {
        var key = ((int)MathF.Floor(x / PoleGridCellM), (int)MathF.Floor(z / PoleGridCellM));
        if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<(float, float)>(4);
        list.Add((x, z));
    }

    private static bool IsNearAnyPole(
        float x, float z, float minClearM, Dictionary<(int, int), List<(float X, float Z)>>? poleGrid)
    {
        if (poleGrid == null || poleGrid.Count == 0) return false;
        int gx = (int)MathF.Floor(x / PoleGridCellM), gz = (int)MathF.Floor(z / PoleGridCellM);
        float r2 = minClearM * minClearM;
        for (int ox = -1; ox <= 1; ox++)
        for (int oz = -1; oz <= 1; oz++)
        {
            if (!poleGrid.TryGetValue((gx + ox, gz + oz), out var list)) continue;
            for (int i = 0; i < list.Count; i++)
            {
                float dx = list[i].X - x, dz = list[i].Z - z;
                if (dx * dx + dz * dz < r2) return true;
            }
        }
        return false;
    }

    private static float JsFurnishHash01(int x, int z)
    {
        double s = Math.Sin(x * 12.9898 + z * 78.233) * 43758.5453;
        return (float)(s - Math.Floor(s));
    }

    private static List<PocketParkZone> CollectPocketParkZones(
        LoadedWorldSimScene scene, SeedWaterGrid? water, float cx, float cz, float span,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        List<(float X, float Z)>? parkBenchAnchors)
    {
        const float step = 44f;
        var zones = new List<PocketParkZone>(32);
        int g0x = (int)MathF.Floor((cx - span) / step), g1x = (int)MathF.Ceiling((cx + span) / step);
        int g0z = (int)MathF.Floor((cz - span) / step), g1z = (int)MathF.Ceiling((cz + span) / step);
        float sea = water?.SeaLevel ?? 0f;

        for (int gx = g0x; gx <= g1x; gx++)
        for (int gz = g0z; gz <= g1z; gz++)
        {
            float px = gx * step + 22f + (JsFurnishHash01(gx, gz) - 0.5f) * 14f;
            float pz = gz * step + 22f + (JsFurnishHash01(gz + 9, gx - 4) - 0.5f) * 14f;
            if (!TryMakePocketParkZone(px, pz, sea, scene.Terrain, roadGrid, bldgGrid, out var zone)) continue;
            zones.Add(zone);
        }

        if (parkBenchAnchors != null)
        {
            float r2 = (span + 40f) * (span + 40f);
            for (int i = 0; i < parkBenchAnchors.Count; i++)
            {
                var p = parkBenchAnchors[i];
                if ((p.X - cx) * (p.X - cx) + (p.Z - cz) * (p.Z - cz) <= r2)
                    zones.Add(new PocketParkZone(p.X, p.Z, 16f, p.X, p.Z, false));
            }
        }
        return zones;
    }

    private static bool TryMakePocketParkZone(
        float px, float pz, float sea, WorldTerrainSampler terrain,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        out PocketParkZone zone)
    {
        zone = default;
        if (terrain.Sample(px, pz) <= sea + 0.6f) return false;
        if (SampleReserveSlope(terrain, px, pz, 5f) > 0.28f) return false;
        if (IsNearConditionedBuilding(px, pz, 12.0f, bldgGrid)) return false;
        var nearRoad = FindNearestRoadEdgePoint(px, pz, roadGrid, 60f);
        if (!nearRoad.HasValue || nearRoad.Value.EdgeDist < 11.5f) return false;
        if (CountBuildingsWithin(px, pz, 82f, bldgGrid) < 2) return false;
        zone = new PocketParkZone(px, pz, 23.0f, nearRoad.Value.Rx, nearRoad.Value.Rz, true);
        return true;
    }

    private static int CountBuildingsWithin(
        float x, float z, float radius, Dictionary<(int, int), List<(float X, float Z, float Rad)>>? grid)
    {
        if (grid == null || grid.Count == 0) return 0;
        const float cell = 40f;
        int rad = (int)MathF.Ceiling(radius / cell);
        int gx = (int)MathF.Floor(x / cell), gz = (int)MathF.Floor(z / cell);
        float r2 = radius * radius;
        int count = 0;
        for (int ox = -rad; ox <= rad; ox++)
        for (int oz = -rad; oz <= rad; oz++)
        {
            if (!grid.TryGetValue((gx + ox, gz + oz), out var list)) continue;
            for (int i = 0; i < list.Count; i++)
            {
                float dx = list[i].X - x, dz = list[i].Z - z;
                if (dx * dx + dz * dz <= r2 && ++count >= 2) return count;
            }
        }
        return count;
    }

    private static (float EdgeDist, float Rx, float Rz)? FindNearestRoadEdgePoint(
        float x, float z, Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> grid, float maxDist)
    {
        const float cell = 28f;
        int rad = Math.Clamp((int)MathF.Ceiling(maxDist / cell), 1, 4);
        int gx = (int)MathF.Floor(x / cell), gz = (int)MathF.Floor(z / cell);
        float bestEdge = maxDist;
        float bestRx = 0f, bestRz = 0f;
        bool found = false;

        for (int ox = -rad; ox <= rad; ox++)
        for (int oz = -rad; oz <= rad; oz++)
        {
            if (!grid.TryGetValue((gx + ox, gz + oz), out var bucket)) continue;
            for (int k = 0; k < bucket.Count; k++)
            {
                var s = bucket[k];
                float abx = s.Bx - s.Ax, abz = s.Bz - s.Az, l2 = abx * abx + abz * abz;
                float t = l2 > 1e-5f ? Math.Clamp(((x - s.Ax) * abx + (z - s.Az) * abz) / l2, 0f, 1f) : 0f;
                float rx = s.Ax + abx * t, rz = s.Az + abz * t;
                float d = MathF.Sqrt((x - rx) * (x - rx) + (z - rz) * (z - rz)) - s.Hw;
                if (d < bestEdge) { bestEdge = d; bestRx = rx; bestRz = rz; found = true; }
            }
        }
        return found ? (bestEdge, bestRx, bestRz) : null;
    }

    private static bool IsNearPocketParkZone(float x, float z, List<PocketParkZone>? zones, float extraPad = 0f)
    {
        if (zones == null || zones.Count == 0) return false;
        for (int i = 0; i < zones.Count; i++)
        {
            var zne = zones[i];
            float r = zne.Radius + extraPad;
            float dx = x - zne.X, dz = z - zne.Z;
            if (dx * dx + dz * dz <= r * r) return true;
            if (!zne.HasRoadLink) continue;
            float abx = zne.RoadX - zne.X, abz = zne.RoadZ - zne.Z, l2 = abx * abx + abz * abz;
            if (l2 < 1f) continue;
            float u = Math.Clamp(((x - zne.X) * abx + (z - zne.Z) * abz) / l2, 0f, 1f);
            float cx = zne.X + abx * u, cz = zne.Z + abz * u;
            float cr = 7.5f + extraPad;
            if ((x - cx) * (x - cx) + (z - cz) * (z - cz) <= cr * cr) return true;
        }
        return false;
    }

    private static bool ValidateDenseTrailSegment(
        float ax, float az, float bx, float bz, WorldTerrainSampler terrain,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid, List<PocketParkZone>? pocketParks)
    {
        float dx = bx - ax, dz = bz - az, len = MathF.Sqrt(dx * dx + dz * dz);
        if (len < 0.35f) return false;
        float mx = 0.5f * (ax + bx), mz = 0.5f * (az + bz);
        if (IsNearPocketParkZone(mx, mz, pocketParks)) return false;
        if (IsNearAnyPole(ax, az, 2.2f, poleGrid) || IsNearAnyPole(mx, mz, 2.2f, poleGrid) || IsNearAnyPole(bx, bz, 2.2f, poleGrid))
            return false;

        float h0 = terrain.Sample(ax, az), h1 = terrain.Sample(bx, bz), hm = terrain.Sample(mx, mz);
        float dy = h1 - h0, panelLen = MathF.Max(0.5f, len);
        float slope = MathF.Abs(dy) / panelLen;
        float avgEnd = 0.5f * (h0 + h1), sag = hm - avgEnd;
        float halfSlope = MathF.Max(MathF.Abs(hm - h0), MathF.Abs(h1 - hm)) / MathF.Max(0.25f, panelLen * 0.5f);
        float ux = dx / len, uz = dz / len;
        float crossSlope = MathF.Abs(terrain.Sample(mx - uz, mz + ux) - terrain.Sample(mx + uz, mz - ux)) * 0.5f;

        return slope <= 0.27f && MathF.Abs(dy) <= 0.90f && halfSlope <= 0.34f
            && MathF.Abs(sag) <= 0.24f && crossSlope <= 0.32f;
    }

    private static void IndexReserveTrailForClearance(ReserveLayer layer, float[] pts, bool markStartMouth, bool markEndMouth)
    {
        int n = pts.Length / 3;
        if (n < 2) return;
        for (int i = 1; i < n; i++)
        {
            var seg = new TrailSeg(pts[(i - 1) * 3], pts[(i - 1) * 3 + 2], pts[i * 3], pts[i * 3 + 2]);
            int gx0 = (int)MathF.Floor((MathF.Min(seg.Ax, seg.Bx) - TrailClearCenterM) / TrailGridCellM);
            int gx1 = (int)MathF.Floor((MathF.Max(seg.Ax, seg.Bx) + TrailClearCenterM) / TrailGridCellM);
            int gz0 = (int)MathF.Floor((MathF.Min(seg.Az, seg.Bz) - TrailClearCenterM) / TrailGridCellM);
            int gz1 = (int)MathF.Floor((MathF.Max(seg.Az, seg.Bz) + TrailClearCenterM) / TrailGridCellM);
            for (int gx = gx0; gx <= gx1; gx++)
            for (int gz = gz0; gz <= gz1; gz++)
            {
                if (!layer.TrailGrid.TryGetValue((gx, gz), out var list)) layer.TrailGrid[(gx, gz)] = list = new List<TrailSeg>(8);
                list.Add(seg);
            }
        }
        if (markStartMouth) AddReserveMouth(layer, pts[0], pts[2]);
        if (markEndMouth) AddReserveMouth(layer, pts[(n - 1) * 3], pts[(n - 1) * 3 + 2]);
    }

    private static void AddReserveMouth(ReserveLayer layer, float x, float z)
    {
        var key = ((int)MathF.Floor(x / TrailGridCellM), (int)MathF.Floor(z / TrailGridCellM));
        if (!layer.MouthGrid.TryGetValue(key, out var list)) layer.MouthGrid[key] = list = new List<(float, float)>(4);
        list.Add((x, z));
    }

    private static bool IsVegetationOrPlanterItem(DressItem it)
    {
        if (string.Equals(it.Cat, "trees", StringComparison.Ordinal)) return true;
        var p = it.Prefab;
        return p.Contains("Tree", StringComparison.OrdinalIgnoreCase)
            || p.Contains("Pine", StringComparison.OrdinalIgnoreCase)
            || p.Contains("Shrub", StringComparison.OrdinalIgnoreCase)
            || p.Contains("Bush", StringComparison.OrdinalIgnoreCase)
            || p.Contains("Hedge", StringComparison.OrdinalIgnoreCase)
            || p.Contains("Planter", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsBaselineItemBlockedByReserve(DressItem it, ReserveLayer? reserveLayer)
    {
        if (reserveLayer == null || (reserveLayer.TrailGrid.Count == 0 && reserveLayer.Clearings.Count == 0))
            return false;
        if (!IsVegetationOrPlanterItem(it)) return false;
        return IsPointNearReserveTrailOrClearing(it.X, it.Z, reserveLayer, TrailClearCenterM, TrailClearMouthM, ClearingClearPropM);
    }

    private static bool IsPointNearReserveTrailOrClearing(
        float x, float z, ReserveLayer layer, float trailPad, float mouthPad, float clearingPad)
    {
        float c2 = clearingPad * clearingPad;
        for (int i = 0; i < layer.Clearings.Count; i++)
        {
            float dx = layer.Clearings[i].X - x, dz = layer.Clearings[i].Z - z;
            if (dx * dx + dz * dz < c2) return true;
        }
        int gx = (int)MathF.Floor(x / TrailGridCellM), gz = (int)MathF.Floor(z / TrailGridCellM);
        float m2 = mouthPad * mouthPad, t2 = trailPad * trailPad;
        for (int ox = -1; ox <= 1; ox++)
        for (int oz = -1; oz <= 1; oz++)
        {
            var key = (gx + ox, gz + oz);
            if (layer.MouthGrid.TryGetValue(key, out var mouths) && PointHitsAnyPoint(x, z, mouths, m2)) return true;
            if (layer.TrailGrid.TryGetValue(key, out var segs) && PointHitsAnyTrailSeg(x, z, segs, t2)) return true;
        }
        return false;
    }

    private static bool PointHitsAnyPoint(float x, float z, List<(float X, float Z)> pts, float r2)
    {
        for (int i = 0; i < pts.Count; i++)
        {
            float dx = pts[i].X - x, dz = pts[i].Z - z;
            if (dx * dx + dz * dz < r2) return true;
        }
        return false;
    }

    private static bool PointHitsAnyTrailSeg(float x, float z, List<TrailSeg> segs, float r2)
    {
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            float abx = s.Bx - s.Ax, abz = s.Bz - s.Az, l2 = abx * abx + abz * abz;
            float u = l2 > 1e-4f ? Math.Clamp(((x - s.Ax) * abx + (z - s.Az) * abz) / l2, 0f, 1f) : 0f;
            float dx = x - (s.Ax + abx * u), dz = z - (s.Az + abz * u);
            if (dx * dx + dz * dz < r2) return true;
        }
        return false;
    }
}
