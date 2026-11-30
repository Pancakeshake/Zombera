// WorldScenePacker.ReserveDressing.Layout.cs - Populates each detected Community Nature
// Reserve with its central lookout clearing, winding trail network, woodland edge groves,
// scattered interior copses, hedgerow understory shrubs, benches, boulders, and meadow beds.

using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Services;

public sealed partial class WorldScenePacker
{
    private static readonly string[] ReserveTreePrefabs =
        ["SM_Tree_Gum", "Tree_Pine", "SM_Tree_Street", "Tree_Spruce"];
    private static readonly string[] ReserveShrubPrefabs =
        ["SM_Shrub_Mound", "SM_Shrub_Upright", "SM_Shrub_Spiky"];

    private static void DressSingleReserve(
        List<ReserveCell> cells, WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid,
        List<PocketParkZone> pocketParks,
        ReserveLayer layer)
    {
        bool isMajor = cells.Count >= ReserveMajorMinCells;
        var clearing = PickClearingCell(cells, pocketParks);
        bool placeClearing = isMajor && !IsNearPocketParkZone(clearing.X, clearing.Z, pocketParks, 4f);
        var anchors = FindReserveTrailAnchors(clearing, terrain, water, roadGrid, bldgGrid, poleGrid, pocketParks);
        if (!isMajor && anchors.Count > 2) anchors.RemoveRange(2, anchors.Count - 2);
        var trails = EmitReserveTrailNetwork(clearing, anchors, placeClearing, terrain, water, roadGrid, bldgGrid, poleGrid, pocketParks, layer);

        if (placeClearing)
        {
            layer.Clearings.Add((clearing.X, clearing.Z));
            AddReserveItem(layer, new DressItem("street", "Reserve_Clearing_Node",
                clearing.X, clearing.Y, clearing.Z, ReserveHash01(clearing.X, clearing.Z, 3) * 360f, 1f, 1f, 1f));
            EmitClearingAccents(clearing, trails, terrain, water, roadGrid, bldgGrid, pocketParks, layer);
        }
        EmitTrailsideBenches(trails, clearing, terrain, water, roadGrid, bldgGrid, poleGrid, pocketParks, layer);
        EmitReserveGrovesAndMeadows(cells, clearing, placeClearing, trails, terrain, water, roadGrid, bldgGrid, pocketParks, layer);
        layer.ReserveCount++;
    }

    private static List<float[]> EmitReserveTrailNetwork(
        ReserveCell clearing, List<TrailAnchor> anchors, bool hasClearing,
        WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid,
        List<PocketParkZone> pocketParks,
        ReserveLayer layer)
    {
        var trails = new List<float[]>(6);
        var midPts = new List<(float X, float Z, float Ang)>(4);
        float startTrim = hasClearing ? 5.4f : 0f;

        for (int i = 0; i < anchors.Count; i++)
        {
            var a = anchors[i];
            float sign = (i % 2 == 0) ? 1f : -1f;
            float amp = sign * Math.Clamp(a.Dist * 0.10f, 6f, 14f);
            var pts = BuildWindingTrailPoly(clearing.X, clearing.Z, a.Rx, a.Rz, startTrim, amp, terrain, water, roadGrid, bldgGrid, poleGrid, pocketParks);
            if (pts == null) continue;
            trails.Add(pts);
            AddReservePoly(layer, "street", "Reserve_Trail_Gravel", 3.0f, pts);
            IndexReserveTrailForClearance(layer, pts, markStartMouth: false, markEndMouth: true);
            int mi = (pts.Length / 3) / 2;
            midPts.Add((pts[mi * 3], pts[mi * 3 + 2], a.Angle));
        }

        if (hasClearing && midPts.Count >= 2)
            TryEmitReserveCrossLoop(midPts, terrain, water, roadGrid, bldgGrid, poleGrid, pocketParks, trails, layer);
        return trails;
    }

    private static void TryEmitReserveCrossLoop(
        List<(float X, float Z, float Ang)> midPts, WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid,
        List<PocketParkZone> pocketParks,
        List<float[]> trails, ReserveLayer layer)
    {
        for (int i = 0; i < midPts.Count; i++)
        for (int j = i + 1; j < midPts.Count; j++)
        {
            float dist = MathF.Sqrt((midPts[i].X - midPts[j].X) * (midPts[i].X - midPts[j].X)
                + (midPts[i].Z - midPts[j].Z) * (midPts[i].Z - midPts[j].Z));
            if (dist < 42f || dist > 175f) continue;
            var loopPts = BuildWindingTrailPoly(midPts[i].X, midPts[i].Z, midPts[j].X, midPts[j].Z, 0f, 9f, terrain, water, roadGrid, bldgGrid, poleGrid, pocketParks);
            if (loopPts == null) continue;
            trails.Add(loopPts);
            AddReservePoly(layer, "street", "Reserve_Trail_Gravel", 3.0f, loopPts);
            IndexReserveTrailForClearance(layer, loopPts, markStartMouth: false, markEndMouth: false);
            return;
        }
    }

    private static void EmitClearingAccents(
        ReserveCell clearing, List<float[]> trails, WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        List<PocketParkZone> pocketParks, ReserveLayer layer)
    {
        for (int i = 0; i < 6; i++)
        {
            float ang = i * (MathF.PI / 3f) + ReserveHash01(clearing.X + i, clearing.Z, 11) * 0.45f;
            float r = 9.2f + ReserveHash01(clearing.Z, clearing.X + i, 17) * 3.0f;
            float x = clearing.X + MathF.Cos(ang) * r, z = clearing.Z + MathF.Sin(ang) * r;
            if (IsWaterOrShore(x, z, terrain, water, 2.0f, 1) || IsNearAnyTrail(x, z, 4.4f, trails)) continue;
            if (IsNearPocketParkZone(x, z, pocketParks, -4f)) continue;
            if (IsNearConditionedRoad(x, z, 12f, roadGrid) || IsNearConditionedBuilding(x, z, 12f, bldgGrid)) continue;
            float y = terrain.Sample(x, z);
            if (i % 2 == 0)
            {
                float sc = 0.85f + ReserveHash01(x, z, 23) * 0.40f;
                AddReserveItem(layer, new DressItem("cliffs", "SM_Shore_Boulder_Round_M", x, y - 0.12f, z, ang * 57.3f, sc, sc, sc));
            }
            else
            {
                float sc = 0.90f + ReserveHash01(x, z, 29) * 0.30f;
                AddReserveItem(layer, new DressItem("trees", "SM_Tree_Gum", x, y, z, ang * 57.3f, sc, sc, sc));
            }
        }
    }

    private static void EmitTrailsideBenches(
        List<float[]> trails, ReserveCell clearing, WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        Dictionary<(int, int), List<(float X, float Z)>>? poleGrid,
        List<PocketParkZone> pocketParks, ReserveLayer layer)
    {
        int placed = 0;
        for (int t = 0; t < trails.Count && placed < 6; t++)
        {
            var pts = trails[t];
            int n = pts.Length / 3;
            if (n < 5) continue;
            int idx = n / 2;
            float ax = pts[(idx - 1) * 3], az = pts[(idx - 1) * 3 + 2];
            float bx = pts[(idx + 1) * 3], bz = pts[(idx + 1) * 3 + 2];
            float dx = bx - ax, dz = bz - az, l = MathF.Sqrt(dx * dx + dz * dz);
            if (l < 1f) continue;
            float nx = -dz / l, nz = dx / l;
            float side = (t % 2 == 0) ? 1f : -1f;
            float x = pts[idx * 3] + nx * side * 3.1f, z = pts[idx * 3 + 2] + nz * side * 3.1f;
            if ((x - clearing.X) * (x - clearing.X) + (z - clearing.Z) * (z - clearing.Z) < 18f * 18f) continue;
            if (IsWaterOrShore(x, z, terrain, water, 2.0f, 0) || SampleReserveSlope(terrain, x, z, 4f) > 0.18f) continue;
            if (IsNearPocketParkZone(x, z, pocketParks) || IsNearAnyPole(x, z, 2.2f, poleGrid) || IsNearAnyTrail(x, z, 2.6f, trails)) continue;
            if (IsNearConditionedRoad(x, z, 10f, roadGrid) || IsNearConditionedBuilding(x, z, 10f, bldgGrid)) continue;
            float yawDeg = MathF.Atan2(-nx * side, -nz * side) * (180f / MathF.PI);
            AddReserveItem(layer, new DressItem("street", "Bench_Wood", x, terrain.Sample(x, z), z, yawDeg, 1f, 1f, 1f));
            placed++;
        }
    }

    private static void EmitReserveGrovesAndMeadows(
        List<ReserveCell> cells, ReserveCell clearing, bool hasClearing, List<float[]> trails, WorldTerrainSampler terrain,
        SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        List<PocketParkZone> pocketParks, ReserveLayer layer)
    {
        var placedTrees = new List<(float X, float Z)>(260);
        int treeCap = Math.Min(260, Math.Max(60, cells.Count * 3));
        int shrubCap = Math.Min(210, Math.Max(42, (int)(cells.Count * 2.2f)));
        int meadowCap = Math.Min(26, Math.Max(6, cells.Count / 3));
        float clearRad = hasClearing ? 11.5f : 4.5f;
        int shrubs = 0, meadows = 0;

        for (int i = 0; i < cells.Count; i++)
        {
            var c = cells[i];
            bool isEdge = c.Dr <= 48f || c.Db <= 50f;
            float nGrove = 0.60f * SmoothNoise2D(c.X * 0.019f, c.Z * 0.019f)
                + 0.40f * SmoothNoise2D(c.X * 0.045f + 13.7f, c.Z * 0.045f - 29.1f);
            float nMeadow = SmoothNoise2D(c.X * 0.029f + 37.2f, c.Z * 0.029f - 19.4f);

            if (placedTrees.Count < treeCap && ((isEdge && nGrove > 0.16f) || (!isEdge && nGrove > 0.35f)))
            {
                int count = isEdge ? 5 : 4;
                shrubs += EmitGroveInCell(c, count, isEdge, clearRad, clearing, trails, terrain, water, roadGrid, bldgGrid, pocketParks, placedTrees, treeCap, shrubs, shrubCap, layer);
            }
            else if (meadows < meadowCap && c.Slope <= 0.15f && nMeadow > 0.36f)
            {
                if (TryEmitMeadowInCell(c, clearRad, clearing, trails, terrain, water, roadGrid, bldgGrid, pocketParks, layer))
                    meadows++;
            }
            else if (shrubs < shrubCap && (isEdge || ReserveHash01(c.X, c.Z, 41) > 0.42f))
            {
                if (TryEmitShrubSpot(c.X, c.Z, clearRad, clearing, trails, terrain, water, roadGrid, bldgGrid, pocketParks, layer))
                    shrubs++;
            }
        }
    }

    private static int EmitGroveInCell(
        ReserveCell cell, int treeCount, bool isEdge, float clearRad, ReserveCell clearing, List<float[]> trails,
        WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        List<PocketParkZone> pocketParks,
        List<(float X, float Z)> placedTrees, int treeCap, int curShrubs, int shrubCap, ReserveLayer layer)
    {
        int addedTrees = 0, addedShrubs = 0;
        int attempts = treeCount + 4;
        for (int k = 0; k < attempts && addedTrees < treeCount && placedTrees.Count < treeCap; k++)
        {
            float ox = (ReserveHash01(cell.Gx * 7 + k, cell.Gz * 13, 53) - 0.5f) * 19.0f;
            float oz = (ReserveHash01(cell.Gz * 11, cell.Gx * 5 + k, 67) - 0.5f) * 19.0f;
            float tx = cell.X + ox, tz = cell.Z + oz;
            if (!IsSpotValidForReserveProp(tx, tz, clearRad, 4.6f, 12.0f, 12.0f, clearing, trails, terrain, water, roadGrid, bldgGrid, pocketParks, layer))
                continue;
            if (IsTooCloseToPointList(tx, tz, 6.0f, placedTrees)) continue;

            placedTrees.Add((tx, tz));
            addedTrees++;
            float y = terrain.Sample(tx, tz);
            float hPick = ReserveHash01(tx, tz, 79);
            string pref = isEdge && hPick < 0.46f ? "SM_Tree_Gum"
                : ReserveTreePrefabs[(int)(hPick * ReserveTreePrefabs.Length) % ReserveTreePrefabs.Length];
            float sc = 1.00f + ReserveHash01(tz, tx, 83) * 0.62f;
            float yaw = ReserveHash01(tx + 3f, tz - 5f, 89) * 360f;
            AddReserveItem(layer, new DressItem("trees", pref, tx, y, tz, yaw, sc, sc, sc));

            if (curShrubs + addedShrubs < shrubCap && ReserveHash01(tx, tz, 97) > 0.28f)
            {
                float sa = ReserveHash01(tz, tx, 101) * MathF.PI * 2f;
                float sr = 2.6f + ReserveHash01(tx, tz, 107) * 2.4f;
                if (TryEmitShrubSpot(tx + MathF.Cos(sa) * sr, tz + MathF.Sin(sa) * sr, MathF.Max(4.0f, clearRad - 2.0f), clearing, trails, terrain, water, roadGrid, bldgGrid, pocketParks, layer))
                    addedShrubs++;
            }
        }
        return addedShrubs;
    }

    private static bool TryEmitShrubSpot(
        float x, float z, float clearRad, ReserveCell clearing, List<float[]> trails, WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        List<PocketParkZone> pocketParks, ReserveLayer layer)
    {
        if (!IsSpotValidForReserveProp(x, z, clearRad, 3.4f, 12.0f, 12.0f, clearing, trails, terrain, water, roadGrid, bldgGrid, pocketParks, layer))
            return false;
        float h = ReserveHash01(x, z, 113);
        string pref = ReserveShrubPrefabs[(int)(h * ReserveShrubPrefabs.Length) % ReserveShrubPrefabs.Length];
        float sc = 1.25f + ReserveHash01(z, x, 127) * 0.85f;
        AddReserveItem(layer, new DressItem("trees", pref, x, terrain.Sample(x, z), z, h * 360f, sc, sc, sc));
        return true;
    }

    private static bool TryEmitMeadowInCell(
        ReserveCell cell, float clearRad, ReserveCell clearing, List<float[]> trails, WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        List<PocketParkZone> pocketParks, ReserveLayer layer)
    {
        float mx = cell.X + (ReserveHash01(cell.Gx, cell.Gz, 131) - 0.5f) * 11f;
        float mz = cell.Z + (ReserveHash01(cell.Gz, cell.Gx, 137) - 0.5f) * 11f;
        if (SampleReserveSlope(terrain, mx, mz, 5f) > 0.15f) return false;
        if (!IsSpotValidForReserveProp(mx, mz, clearRad + 1.0f, 4.6f, 14.0f, 14.0f, clearing, trails, terrain, water, roadGrid, bldgGrid, pocketParks, layer))
            return false;
        float sc = 1.05f + ReserveHash01(mx, mz, 149) * 0.50f;
        float yaw = ReserveHash01(mz, mx, 151) * 360f;
        AddReserveItem(layer, new DressItem("trees", "Reserve_Meadow_Patch", mx, terrain.Sample(mx, mz), mz, yaw, sc, 1f, sc));
        return true;
    }

    private static bool IsSpotValidForReserveProp(
        float x, float z, float clearClearM, float trailClearM, float roadClearM, float bldgClearM,
        ReserveCell clearing, List<float[]> trails, WorldTerrainSampler terrain, SeedWaterGrid? water,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<(float X, float Z, float Rad)>>? bldgGrid,
        List<PocketParkZone> pocketParks, ReserveLayer layer)
    {
        if ((x - clearing.X) * (x - clearing.X) + (z - clearing.Z) * (z - clearing.Z) < clearClearM * clearClearM) return false;
        if (IsWaterOrShore(x, z, terrain, water, 2.0f, 1)) return false;
        if (SampleReserveSlope(terrain, x, z, 5f) > 0.28f) return false;
        if (IsNearConditionedRoad(x, z, roadClearM, roadGrid)) return false;
        if (IsNearConditionedBuilding(x, z, bldgClearM, bldgGrid)) return false;
        if (IsNearPocketParkZone(x, z, pocketParks, -4f)) return false;
        if (IsPointNearReserveTrailOrClearing(x, z, layer, trailClearM, MathF.Max(trailClearM, 3.6f), clearClearM)) return false;
        return !IsNearAnyTrail(x, z, trailClearM, trails);
    }

    private static void AddReserveItem(ReserveLayer layer, DressItem it)
    {
        var key = ((int)MathF.Floor(it.X / DressingCellM), (int)MathF.Floor(it.Z / DressingCellM));
        if (!layer.Items.TryGetValue(key, out var list)) layer.Items[key] = list = new List<DressItem>(32);
        list.Add(it);
        layer.TotalItems++;
    }

    private static void AddReservePoly(ReserveLayer layer, string cat, string prefab, float piece, float[] pts)
    {
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < pts.Length; i += 3)
        {
            if (pts[i] < minX) minX = pts[i]; if (pts[i] > maxX) maxX = pts[i];
            if (pts[i + 2] < minZ) minZ = pts[i + 2]; if (pts[i + 2] > maxZ) maxZ = pts[i + 2];
        }
        var pl = new DressPoly(cat, prefab, piece, minX, maxX, minZ, maxZ, pts);
        int gx0 = (int)MathF.Floor(minX / DressingCellM), gx1 = (int)MathF.Floor(maxX / DressingCellM);
        int gz0 = (int)MathF.Floor(minZ / DressingCellM), gz1 = (int)MathF.Floor(maxZ / DressingCellM);
        for (int gx = gx0; gx <= gx1; gx++)
        for (int gz = gz0; gz <= gz1; gz++)
        {
            if (!layer.Polys.TryGetValue((gx, gz), out var list)) layer.Polys[(gx, gz)] = list = new List<DressPoly>(4);
            list.Add(pl);
        }
        layer.TotalPolys++;
    }

    private static bool IsNearAnyTrail(float x, float z, float pad, List<float[]> trails)
    {
        float pad2 = pad * pad;
        for (int t = 0; t < trails.Count; t++)
        {
            var pts = trails[t];
            for (int i = 3; i < pts.Length; i += 3)
            {
                float ax = pts[i - 3], az = pts[i - 1], abx = pts[i] - ax, abz = pts[i + 2] - az;
                float l2 = abx * abx + abz * abz;
                float u = l2 > 1e-4f ? Math.Clamp(((x - ax) * abx + (z - az) * abz) / l2, 0f, 1f) : 0f;
                float dx = x - (ax + abx * u), dz = z - (az + abz * u);
                if (dx * dx + dz * dz < pad2) return true;
            }
        }
        return false;
    }

    private static bool IsTooCloseToPointList(float x, float z, float minDist, List<(float X, float Z)> pts)
    {
        float d2 = minDist * minDist;
        for (int i = 0; i < pts.Count; i++)
        {
            float dx = pts[i].X - x, dz = pts[i].Z - z;
            if (dx * dx + dz * dz < d2) return true;
        }
        return false;
    }

    private static bool IsWaterOrShore(float x, float z, WorldTerrainSampler terrain, SeedWaterGrid? water, float minClearY, int padCells)
    {
        float sea = water?.SeaLevel ?? 0f;
        if (terrain.Sample(x, z) <= sea + minClearY) return true;
        if (water?.Mask == null || water.W <= 0 || water.H <= 0 || water.Cell <= 0f) return false;
        int ix = (int)MathF.Floor((x - water.Ox) / water.Cell), iz = (int)MathF.Floor((z - water.Oz) / water.Cell);
        for (int ox = -padCells; ox <= padCells; ox++)
        for (int oz = -padCells; oz <= padCells; oz++)
        {
            int xx = ix + ox, zz = iz + oz;
            if (xx >= 0 && xx < water.W && zz >= 0 && zz < water.H && water.Mask[zz * water.W + xx] > 0) return true;
        }
        return false;
    }

    private static float SampleReserveSlope(WorldTerrainSampler terrain, float x, float z, float step)
    {
        float y = terrain.Sample(x, z);
        float d0 = MathF.Abs(terrain.Sample(x + step, z) - y), d1 = MathF.Abs(terrain.Sample(x - step, z) - y);
        float d2 = MathF.Abs(terrain.Sample(x, z + step) - y), d3 = MathF.Abs(terrain.Sample(x, z - step) - y);
        return MathF.Max(MathF.Max(d0, d1), MathF.Max(d2, d3)) / step;
    }

    private static float NearestRoadEdgeDistance(
        float x, float z, Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> grid, float capM)
    {
        const float cell = 28f;
        int rad = Math.Clamp((int)MathF.Ceiling(capM / cell), 1, 6);
        int gx = (int)MathF.Floor(x / cell), gz = (int)MathF.Floor(z / cell);
        float best = capM;
        for (int ox = -rad; ox <= rad; ox++)
        for (int oz = -rad; oz <= rad; oz++)
        {
            if (!grid.TryGetValue((gx + ox, gz + oz), out var bucket)) continue;
            for (int k = 0; k < bucket.Count; k++)
            {
                var s = bucket[k];
                float abx = s.Bx - s.Ax, abz = s.Bz - s.Az, l2 = abx * abx + abz * abz;
                float t = l2 > 1e-5f ? Math.Clamp(((x - s.Ax) * abx + (z - s.Az) * abz) / l2, 0f, 1f) : 0f;
                float d = MathF.Sqrt((x - (s.Ax + abx * t)) * (x - (s.Ax + abx * t)) + (z - (s.Az + abz * t)) * (z - (s.Az + abz * t))) - s.Hw;
                if (d < best) best = d;
            }
        }
        return best;
    }

    private static float NearestBuildingEdgeDistance(
        float x, float z, Dictionary<(int, int), List<(float X, float Z, float Rad)>>? grid, float capM)
    {
        if (grid == null || grid.Count == 0) return capM;
        const float cell = 40f;
        int rad = Math.Clamp((int)MathF.Ceiling(capM / cell), 1, 5);
        int gx = (int)MathF.Floor(x / cell), gz = (int)MathF.Floor(z / cell);
        float best = capM;
        for (int ox = -rad; ox <= rad; ox++)
        for (int oz = -rad; oz <= rad; oz++)
        {
            if (!grid.TryGetValue((gx + ox, gz + oz), out var bucket)) continue;
            for (int k = 0; k < bucket.Count; k++)
            {
                var b = bucket[k];
                float d = MathF.Sqrt((x - b.X) * (x - b.X) + (z - b.Z) * (z - b.Z)) - b.Rad;
                if (d < best) best = d;
            }
        }
        return best;
    }

    private static float ReserveHash01(float a, float b, int salt)
    {
        int h = ((int)MathF.Round(a * 10f) * 374761393) ^ ((int)MathF.Round(b * 10f) * 668265263) ^ (salt * 1442695041);
        h = (h ^ (h >> 13)) * 1274126177;
        return ((uint)(h ^ (h >> 16))) / 4294967296f;
    }

    private static float SmoothNoise2D(float x, float z)
    {
        int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
        float fx = x - ix, fz = z - iz;
        float u = fx * fx * (3f - 2f * fx), v = fz * fz * (3f - 2f * fz);
        float n00 = ReserveHash01(ix, iz, 7), n10 = ReserveHash01(ix + 1, iz, 7);
        float n01 = ReserveHash01(ix, iz + 1, 7), n11 = ReserveHash01(ix + 1, iz + 1, 7);
        return (n00 * (1f - u) + n10 * u) * (1f - v) + (n01 * (1f - u) + n11 * u) * v;
    }
}
