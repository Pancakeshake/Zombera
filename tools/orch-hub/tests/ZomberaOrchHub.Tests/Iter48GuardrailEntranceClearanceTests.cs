using System.Buffers.Binary;
using UnityEngine;
using Xunit;
using Zombera.World.Population;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace ZomberaOrchHub.Tests;

public sealed class Iter48GuardrailEntranceClearanceTests
{
    private const string WbParRoot = @"A:\ZomberaTemp\wb-par";
    private static readonly Lazy<LoadedWorldSimScene?> CachedSeed1 = new(() => SeedExists("seed-1") ? LoadScene("seed-1") : null);
    private static readonly Lazy<LoadedWorldSimScene?> CachedSeed2 = new(() => SeedExists("seed-2") ? LoadScene("seed-2") : null);

    [Fact]
    public void Seed1Shot06ForegroundHouseB3578_ZeroGuardrailOrTerminalVerticesInPavedDrivewayOpening()
    {
        var s1 = CachedSeed1.Value;
        if (s1 == null) return;

        var b = s1.Buildings[3578];
        // Exact unity-realistic-lots-access.js driveway for bldg#3578 (X=967.5, Z=10226, W=11.39, D=12.0, pref=+1 -> north -Z)
        // Driveway center Z = 10226 - (6.0 + 2.25) = 10217.75; concrete apron [10216.20..10219.30], flare [10215.60..10219.90]
        const float driveEdgeNorthZ = 10216.20f;
        const float driveFlareNorthZ = 10215.60f;
        const float driveEdgeSouthZ = 10219.90f;

        var zrm = RoadMeshStreamBuilder.BuildBinary(s1, 960f, 10180f, 180f, out var triCount, out _, out _);
        Assert.True(triCount > 400);

        int drivewayRailTris = 0, flareZoneRailTris = 0, bendRailTris = 0;
        float maxRailZNearHouse = float.NegativeInfinity;
        float minRailZOnBend = float.PositiveInfinity;

        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            if (!IsGuardrailTriangle(zrm, off)) continue;

            var ax = ReadF(zrm, off, 0); var az = ReadF(zrm, off, 2);
            var bx = ReadF(zrm, off, 9); var bz = ReadF(zrm, off, 11);
            var cx = ReadF(zrm, off, 18); var cz = ReadF(zrm, off, 20);
            var minX = MathF.Min(ax, MathF.Min(bx, cx));
            var maxX = MathF.Max(ax, MathF.Max(bx, cx));
            var minZ = MathF.Min(az, MathF.Min(bz, cz));
            var maxZ = MathF.Max(az, MathF.Max(bz, cz));

            // Focus on rd#16635 left-side bend next to bldg#3578 (x in [960..978], z in [10186..10234])
            if (maxX < 960f || minX > 978f || maxZ < 10186f || minZ > 10234f) continue;

            if (maxZ > maxRailZNearHouse && minZ <= 10225f) maxRailZNearHouse = maxZ;
            if (minZ < minRailZOnBend && maxZ <= driveFlareNorthZ) minRailZOnBend = minZ;
            if (maxZ >= driveEdgeNorthZ && minZ <= driveEdgeSouthZ) drivewayRailTris++;
            if (maxZ >= driveFlareNorthZ - 0.70f && minZ <= driveEdgeSouthZ + 0.50f) flareZoneRailTris++;
            if (maxZ <= driveFlareNorthZ - 0.50f && minZ >= 10187f) bendRailTris++;
        }

        float clearPastEdge = driveEdgeNorthZ - maxRailZNearHouse;
        float clearPastFlare = driveFlareNorthZ - maxRailZNearHouse;
        float bendSpanZ = maxRailZNearHouse - minRailZOnBend;
        Console.WriteLine($"  [DIAG #5 Shot06 bldg#3578] b=({b.X:F1},{b.Z:F1}) drivewayRailTris={drivewayRailTris} flareZoneRailTris={flareZoneRailTris} bendRailTris={bendRailTris} railZ=[{minRailZOnBend:F2}..{maxRailZNearHouse:F2}] spanZ={bendSpanZ:F1}m clearPastEdge={clearPastEdge:F2}m clearPastFlare={clearPastFlare:F2}m");

        Assert.Equal(0, drivewayRailTris);
        Assert.Equal(0, flareZoneRailTris);
        Assert.True(clearPastEdge >= 1.50f, $"Expected guardrail terminal >=1.50m clear of concrete driveway edge ({driveEdgeNorthZ:F2}), got maxRailZ={maxRailZNearHouse:F2} ({clearPastEdge:F2}m)");
        Assert.True(bendRailTris >= 40 && bendSpanZ >= 24.0f, $"Expected full downhill mountain-bend guardrail preserved north of driveway, got tris={bendRailTris} spanZ={bendSpanZ:F1}m");
    }

    [Fact]
    public void Seed1AndSeed2Areas_ZeroGuardrailVerticesInResidentialDrivewayOpenings()
    {
        var s1 = CachedSeed1.Value;
        var s2 = CachedSeed2.Value;
        if (s1 == null || s2 == null) return;

        var m1 = AuditAreaDriveways(s1, 960f, 10180f, 180f);
        var m2 = AuditAreaDriveways(s1, 1583.4f, 10277.7f, 260f);
        var m3 = AuditAreaDriveways(s2, 9208f, 9460f, 260f);

        Console.WriteLine($"  [DIAG #5 Multi-Area] s1Shot06(driveways={m1.Driveways},railTris={m1.TotalRailTris},hits={m1.Hits}) | s1City(driveways={m2.Driveways},railTris={m2.TotalRailTris},hits={m2.Hits}) | s2City(driveways={m3.Driveways},railTris={m3.TotalRailTris},hits={m3.Hits})");

        Assert.Equal(0, m1.Hits);
        Assert.Equal(0, m2.Hits);
        Assert.Equal(0, m3.Hits);
        Assert.True(m1.TotalRailTris >= 100, $"Expected mountain guardrails preserved in Shot 06, got {m1.TotalRailTris}");
    }

    private static (int Driveways, int TotalRailTris, int Hits) AuditAreaDriveways(
        LoadedWorldSimScene scene, float cx, float cz, float radius)
    {
        var zrm = RoadMeshStreamBuilder.BuildBinary(scene, cx, cz, radius, out var triCount, out _, out _);
        var roads = scene.QueryPolylinesNear(cx, cz, radius + 30f);
        var mouths = CollectResidentialDrivewayMouths(scene, roads, cx, cz, radius);

        int railTris = 0, hits = 0;
        for (var t = 0; t < triCount; t++)
        {
            var off = 16 + t * 27 * 4;
            if (!IsGuardrailTriangle(zrm, off)) continue;
            railTris++;
            var ax = ReadF(zrm, off, 0); var az = ReadF(zrm, off, 2);
            var bx = ReadF(zrm, off, 9); var bz = ReadF(zrm, off, 11);
            var cxT = ReadF(zrm, off, 18); var czT = ReadF(zrm, off, 20);
            var mx = (ax + bx + cxT) / 3f; var mz = (az + bz + czT) / 3f;

            for (var i = 0; i < mouths.Count; i++)
            {
                var m = mouths[i];
                if (PointInMouth(ax, az, m) || PointInMouth(bx, bz, m) || PointInMouth(cxT, czT, m) || PointInMouth(mx, mz, m))
                {
                    hits++;
                    break;
                }
            }
        }
        return (mouths.Count, railTris, hits);
    }

    private readonly record struct DrivewayMouthZone(float Cx, float Cz, float Tx, float Tz, float Nx, float Nz, float HalfAlong, float HalfCross);

    private static bool PointInMouth(float x, float z, DrivewayMouthZone m)
    {
        var dx = x - m.Cx; var dz = z - m.Cz;
        return MathF.Abs(dx * m.Tx + dz * m.Tz) <= m.HalfAlong && MathF.Abs(dx * m.Nx + dz * m.Nz) <= m.HalfCross;
    }

    private static List<DrivewayMouthZone> CollectResidentialDrivewayMouths(
        LoadedWorldSimScene scene, List<RoadPolyline> roads, float cx, float cz, float radius)
    {
        var list = new List<DrivewayMouthZone>();
        var r2 = (radius - 10f) * (radius - 10f);
        for (var i = 0; i < scene.Buildings.Count; i++)
        {
            var b = scene.Buildings[i];
            if (b.Kind != HouseKind.Residential && !string.Equals(b.Use, "house", StringComparison.OrdinalIgnoreCase)) continue;
            if ((b.X - cx) * (b.X - cx) + (b.Z - cz) * (b.Z - cz) > r2) continue;

            if (!FindNearestRoadSeg(roads, b.X, b.Z, out var rx, out var rz, out var rtx, out var rtz, out var rHw, out var rDist)) continue;
            if (rDist > 26f) continue;
            var bc = MathF.Cos(b.YawRad); var bs = MathF.Sin(b.YawRad);
            var dx = rx - b.X; var dz = rz - b.Z;
            var px = dx * bc - dz * bs; var pz = dx * bs + dz * bc;
            var k = MathF.Abs(px) - b.Width * 0.5f > MathF.Abs(pz) - b.Depth * 0.5f ? (px >= 0 ? 1 : 3) : (pz >= 0 ? 0 : 2);
            var fy = b.YawRad + k * (MathF.PI * 0.5f);
            var fc = MathF.Cos(fy); var fs = MathF.Sin(fy);
            var lotW = (k & 1) == 1 ? b.Depth : b.Width;
            var lotD = (k & 1) == 1 ? b.Width : b.Depth;
            var hs = Math.Sin((b.X - 5f) * 12.9898 + (b.Z + 11f) * 78.233) * 43758.5453;
            var pref = (hs - Math.Floor(hs)) > 0.5 ? 1f : -1f;
            var sx = pref * (lotW * 0.5f + 2.25f);
            var sz = lotD * 0.5f + 0.73f;
            var mx = b.X + sx * fc + sz * fs;
            var mz = b.Z - sx * fs + sz * fc;
            if (!FindNearestRoadSeg(roads, mx, mz, out var mrx, out var mrz, out var mtx, out var mtz, out var mHw, out var mDist)) continue;
            if (mDist > 22f) continue;
            var mnx = -mtz; var mnz = mtx;
            if ((mx - mrx) * mnx + (mz - mrz) * mnz < 0f) { mnx = -mnx; mnz = -mnz; }
            var edgeX = mrx + mnx * (mHw + 1.85f);
            var edgeZ = mrz + mnz * (mHw + 1.85f);
            var drop = MathF.Max(0f, scene.Terrain.Sample(mrx, mrz) - scene.Terrain.Sample(edgeX, edgeZ));
            if (drop > 1.20f) continue;
            // Audit concrete apron opening (halfW = 1.55m + 0.60m curb flare = 2.15m)
            list.Add(new DrivewayMouthZone(edgeX, edgeZ, mtx, mtz, mnx, mnz, 2.15f, 1.45f));
        }
        return list;
    }

    private static bool FindNearestRoadSeg(
        List<RoadPolyline> roads, float x, float z,
        out float rx, out float rz, out float tx, out float tz, out float hw, out float dist)
    {
        rx = rz = tx = tz = hw = 0f; dist = float.MaxValue;
        var bestD2 = float.MaxValue;
        for (var r = 0; r < roads.Count; r++)
        {
            var pts = roads[r].pointsXZ;
            var rHw = MathF.Max(2.4f, roads[r].widthMeters * 0.5f);
            for (var i = 1; i < pts.Count; i++)
            {
                var ax = pts[i - 1].x; var az = pts[i - 1].y;
                var abx = pts[i].x - ax; var abz = pts[i].y - az;
                var l2 = abx * abx + abz * abz;
                if (l2 < 1e-4f) continue;
                var t = Math.Clamp(((x - ax) * abx + (z - az) * abz) / l2, 0f, 1f);
                var qx = ax + abx * t; var qz = az + abz * t;
                var d2 = (x - qx) * (x - qx) + (z - qz) * (z - qz);
                if (d2 >= bestD2) continue;
                bestD2 = d2; rx = qx; rz = qz;
                var len = MathF.Sqrt(l2);
                tx = abx / len; tz = abz / len; hw = rHw;
            }
        }
        if (bestD2 < float.MaxValue) { dist = MathF.Sqrt(bestD2); return true; }
        return false;
    }

    private static bool IsGuardrailTriangle(byte[] zrm, int off)
    {
        var r = ReadF(zrm, off, 6); var g = ReadF(zrm, off, 7); var bl = ReadF(zrm, off, 8);
        return (bl > r + 0.04f && bl >= 0.45f) || (r >= 0.90f && g >= 0.65f && bl <= 0.16f);
    }

    private static float ReadF(byte[] buf, int off, int idx) =>
        BinaryPrimitives.ReadSingleLittleEndian(buf.AsSpan(off + idx * 4, 4));

    private static bool SeedExists(string seedId)
    {
        var dir = Path.Combine(WbParRoot, "viewer-current", seedId, "scene");
        return File.Exists(Path.Combine(dir, "scene.json")) && File.Exists(Path.Combine(dir, "terrain.bin"));
    }

    private static LoadedWorldSimScene LoadScene(string seedId)
    {
        var dir = Path.Combine(WbParRoot, "viewer-current", seedId, "scene");
        return WorldSimSceneLoader.Load(Path.Combine(dir, "scene.json"), Path.Combine(dir, "terrain.bin"));
    }
}
