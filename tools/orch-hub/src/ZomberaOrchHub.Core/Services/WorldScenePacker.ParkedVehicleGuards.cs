// WorldScenePacker.ParkedVehicleGuards.cs - Authoritative OBB exclusion for parked vehicles against
// building footprints, commercial/residential entrance stairs & raised podiums, and road/curb/sidewalk strips.

using Zombera.World.Population;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Services;

public sealed partial class WorldScenePacker
{
    private const float ParkedCarHalfW = 0.95f;
    private const float ParkedCarHalfL = 2.35f;
    private const float ParkedMotoHalfW = 0.55f;
    private const float ParkedMotoHalfL = 1.20f;
    private const float ParkedSidewalkClearM = 2.25f;
    private const float CommWallPodiumPadM = 1.65f;
    private const float ResWallPodiumPadM = 1.10f;
    private const float CommFrontStairPadM = 4.20f;
    private const float ResFrontStairPadM = 2.60f;
    private const float BldgObbCellM = 40f;

    private readonly record struct BuildingObbGuard(
        float X, float Z, float Hw, float Hd, float Cos, float Sin, bool IsCommercial, int StreetFaceMask);

    private static Dictionary<(int, int), List<BuildingObbGuard>>? BuildLocalBuildingObbGrid(
        LoadedWorldSimScene? scene,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>>? roadGrid,
        float cx, float cz, float radius)
    {
        var bldgs = scene?.Buildings;
        if (bldgs == null || bldgs.Count == 0) return null;

        float r2 = radius * radius;
        var grid = new Dictionary<(int, int), List<BuildingObbGuard>>(64);
        for (int i = 0; i < bldgs.Count; i++)
        {
            var b = bldgs[i];
            float dx = b.X - cx, dz = b.Z - cz;
            if (dx * dx + dz * dz > r2 || b.Width <= 0.1f || b.Depth <= 0.1f) continue;

            float hw = b.Width * 0.5f, hd = b.Depth * 0.5f;
            float cos = MathF.Cos(b.YawRad), sin = MathF.Sin(b.YawRad);
            bool isComm = b.Kind != HouseKind.Residential
                && !string.Equals(b.Use, "house", StringComparison.OrdinalIgnoreCase);
            int faceMask = ComputeStreetFaceMask(b.X, b.Z, hw, hd, cos, sin, isComm, roadGrid);
            var guard = new BuildingObbGuard(b.X, b.Z, hw, hd, cos, sin, isComm, faceMask);
            InsertBuildingObbIntoGrid(guard, grid);
        }
        return grid.Count > 0 ? grid : null;
    }

    private static int ComputeStreetFaceMask(
        float bx, float bz, float hw, float hd, float cos, float sin, bool isComm,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>>? roadGrid)
    {
        if (roadGrid == null || roadGrid.Count == 0) return 0;
        float maxFaceRoadM = isComm ? 14.0f : 11.0f;
        int mask = 0;
        // Local +X -> (+cos, -sin), -X -> (-cos, +sin), +Z -> (+sin, +cos), -Z -> (-sin, -cos)
        if (IsNearConditionedRoad(bx + hw * cos, bz - hw * sin, maxFaceRoadM, roadGrid)) mask |= 1;
        if (IsNearConditionedRoad(bx - hw * cos, bz + hw * sin, maxFaceRoadM, roadGrid)) mask |= 2;
        if (IsNearConditionedRoad(bx + hd * sin, bz + hd * cos, maxFaceRoadM, roadGrid)) mask |= 4;
        if (IsNearConditionedRoad(bx - hd * sin, bz - hd * cos, maxFaceRoadM, roadGrid)) mask |= 8;
        return mask;
    }

    private static void InsertBuildingObbIntoGrid(
        BuildingObbGuard b, Dictionary<(int, int), List<BuildingObbGuard>> grid)
    {
        float pad = b.IsCommercial ? CommFrontStairPadM + 1.5f : ResFrontStairPadM + 1.0f;
        float ex = MathF.Abs(b.Cos) * (b.Hw + pad) + MathF.Abs(b.Sin) * (b.Hd + pad);
        float ez = MathF.Abs(b.Sin) * (b.Hw + pad) + MathF.Abs(b.Cos) * (b.Hd + pad);
        int gx0 = (int)MathF.Floor((b.X - ex) / BldgObbCellM), gx1 = (int)MathF.Floor((b.X + ex) / BldgObbCellM);
        int gz0 = (int)MathF.Floor((b.Z - ez) / BldgObbCellM), gz1 = (int)MathF.Floor((b.Z + ez) / BldgObbCellM);
        for (int gx = gx0; gx <= gx1; gx++)
        for (int gz = gz0; gz <= gz1; gz++)
        {
            if (!grid.TryGetValue((gx, gz), out var bucket)) grid[(gx, gz)] = bucket = new List<BuildingObbGuard>(6);
            bucket.Add(b);
        }
    }

    private static bool IsParkedCarClearOfBuildingsStairsAndSidewalks(
        DressItem it,
        Dictionary<(int, int), List<(float Ax, float Az, float Bx, float Bz, float Hw)>> roadGrid,
        Dictionary<(int, int), List<BuildingObbGuard>>? bldgObbGrid)
    {
        bool isMoto = IsMotorcyclePrefab(it.Prefab);
        float hw = isMoto ? ParkedMotoHalfW : ParkedCarHalfW;
        float hl = isMoto ? ParkedMotoHalfL : ParkedCarHalfL;
        float yawRad = it.Yaw * (MathF.PI / 180f);
        float cv = MathF.Cos(yawRad), sv = MathF.Sin(yawRad);

        Span<(float X, float Z)> pts = stackalloc (float, float)[9];
        FillVehicleObbSamplePoints(it.X, it.Z, cv, sv, hw, hl, pts);

        for (int i = 0; i < pts.Length; i++)
        {
            if (IsNearConditionedRoad(pts[i].X, pts[i].Z, ParkedSidewalkClearM, roadGrid))
                return false;
        }
        if (bldgObbGrid == null || bldgObbGrid.Count == 0) return true;
        return !DoesVehicleObbHitBuildingOrStair(it.X, it.Z, cv, sv, hw, hl, pts, bldgObbGrid);
    }

    private static bool IsMotorcyclePrefab(string prefab) =>
        prefab.Contains("Harley", StringComparison.OrdinalIgnoreCase)
        || prefab.Contains("Moto", StringComparison.OrdinalIgnoreCase)
        || prefab.Contains("Bike", StringComparison.OrdinalIgnoreCase);

    private static void FillVehicleObbSamplePoints(
        float cx, float cz, float cv, float sv, float hw, float hl, Span<(float X, float Z)> pts)
    {
        float rx = hw * cv, rz = -hw * sv;
        float fx = hl * sv, fz = hl * cv;
        pts[0] = (cx, cz);
        pts[1] = (cx + rx + fx, cz + rz + fz);
        pts[2] = (cx - rx + fx, cz - rz + fz);
        pts[3] = (cx + rx - fx, cz + rz - fz);
        pts[4] = (cx - rx - fx, cz - rz - fz);
        pts[5] = (cx + fx, cz + fz);
        pts[6] = (cx - fx, cz - fz);
        pts[7] = (cx + rx, cz + rz);
        pts[8] = (cx - rx, cz - rz);
    }

    private static bool DoesVehicleObbHitBuildingOrStair(
        float cx, float cz, float cv, float sv, float hw, float hl,
        ReadOnlySpan<(float X, float Z)> pts,
        Dictionary<(int, int), List<BuildingObbGuard>> bldgObbGrid)
    {
        int gx = (int)MathF.Floor(cx / BldgObbCellM), gz = (int)MathF.Floor(cz / BldgObbCellM);
        for (int ox = -1; ox <= 1; ox++)
        for (int oz = -1; oz <= 1; oz++)
        {
            if (!bldgObbGrid.TryGetValue((gx + ox, gz + oz), out var bucket)) continue;
            for (int k = 0; k < bucket.Count; k++)
            {
                if (VehicleIntersectsBuildingOrStair(cx, cz, cv, sv, hw, hl, pts, bucket[k]))
                    return true;
            }
        }
        return false;
    }

    private static bool VehicleIntersectsBuildingOrStair(
        float cx, float cz, float cv, float sv, float hw, float hl,
        ReadOnlySpan<(float X, float Z)> pts, BuildingObbGuard b)
    {
        float wallPad = b.IsCommercial ? CommWallPodiumPadM : ResWallPodiumPadM;
        float frontPad = b.IsCommercial ? CommFrontStairPadM : ResFrontStairPadM;
        float widePad = b.IsCommercial ? 1.50f : 0.90f;

        for (int i = 0; i < pts.Length; i++)
        {
            if (PointHitsBuildingOrFrontStair(pts[i].X, pts[i].Z, b, wallPad, frontPad, widePad))
                return true;
        }
        return BuildingCornerInsideVehicleObb(cx, cz, cv, sv, hw, hl, b, wallPad);
    }

    private static bool PointHitsBuildingOrFrontStair(
        float px, float pz, BuildingObbGuard b, float wallPad, float frontPad, float widePad)
    {
        float dx = px - b.X, dz = pz - b.Z;
        float lx = dx * b.Cos - dz * b.Sin;
        float lz = dx * b.Sin + dz * b.Cos;
        if (MathF.Abs(lx) <= b.Hw + wallPad && MathF.Abs(lz) <= b.Hd + wallPad) return true;
        if (b.StreetFaceMask == 0) return false;

        if ((b.StreetFaceMask & 1) != 0 && lx >= b.Hw - 0.5f && lx <= b.Hw + frontPad && MathF.Abs(lz) <= b.Hd + widePad) return true;
        if ((b.StreetFaceMask & 2) != 0 && lx <= -b.Hw + 0.5f && lx >= -b.Hw - frontPad && MathF.Abs(lz) <= b.Hd + widePad) return true;
        if ((b.StreetFaceMask & 4) != 0 && lz >= b.Hd - 0.5f && lz <= b.Hd + frontPad && MathF.Abs(lx) <= b.Hw + widePad) return true;
        if ((b.StreetFaceMask & 8) != 0 && lz <= -b.Hd + 0.5f && lz >= -b.Hd - frontPad && MathF.Abs(lx) <= b.Hw + widePad) return true;
        return false;
    }

    private static bool BuildingCornerInsideVehicleObb(
        float cx, float cz, float cv, float sv, float hw, float hl, BuildingObbGuard b, float pad)
    {
        float bw = b.Hw + pad, bd = b.Hd + pad;
        for (int sx = -1; sx <= 1; sx += 2)
        for (int sz = -1; sz <= 1; sz += 2)
        {
            float wx = b.X + sx * bw * b.Cos + sz * bd * b.Sin;
            float wz = b.Z - sx * bw * b.Sin + sz * bd * b.Cos;
            float dx = wx - cx, dz = wz - cz;
            float vlx = dx * cv - dz * sv;
            float vlz = dx * sv + dz * cv;
            if (MathF.Abs(vlx) <= hw && MathF.Abs(vlz) <= hl) return true;
        }
        return false;
    }
}
