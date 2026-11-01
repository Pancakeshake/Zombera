// c6-post-refresh.cs
// Read-only, play mode: re-measure the 10-28 cross-seam path set so it is comparable with MEASURE-after.md's
// 58/60. The 10-31 spawn (9715.56, 8029.88) moved the coverage probe's path points AND its spawn tile
// (9_8 instead of 9_7), so the current 66/70 is a different question, not a regression.
//
// Part A rebuilds the 60 historical paths: 6 seams x 10 stations, the exact NavMeshCoverageSeams layout
// (PathCount 10, HalfSpanM 100, endpoints edge -/+ 5 m, station = from + (to-from)*(i+0.5)/10) around the
// old spawn (9692.29, 7975.78). Part B re-runs the 4 PathPartial seam rows of the current coverage.json,
// from/to hardcoded, and prints the partial path's last corner - where an agent would stall.
//
// Same queries as the probe: SamplePosition radius 15 m, areaMask NavMesh.AllAreas, the service's primary
// agent type, CalculatePath with that filter, corners via GetCornersNonAlloc. No scene or asset writes, no
// static state carried between calls. Writes artifacts/navmesh-fix/c6-post-refresh.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World;

public static class C6PostRefresh
{
    private const int PathCount = 10;          // NavMeshCoverageSeams.PathCount
    private const float HalfSpanM = 100f;      // NavMeshCoverageSeams.HalfSpanM
    private const float AcrossOffsetM = 5f;    // NavMeshCoverageSeams.MeasurePaths: edge - 5 m .. edge + 5 m
    private const float SnapRadiusM = 15f;     // NavMeshCoverageSampler.TrySnap
    private const int CornerCapacity = 256;    // probe uses 512; 256 is far above any measured path

    // 10-28 spawn, from the run console ("focus=(9692.29, 30.60, 7975.78)"). Not the live spawn:
    // MEASURE-before.md / MEASURE-after.md both state (9692.3, 7975.8).
    private const float OldSpawnX = 9692.29f;
    private const float OldSpawnZ = 7975.78f;

    public static string Run()
    {
        var service = UnityEngine.Object.FindObjectsByType<StreamingNavMeshTileService>(
                FindObjectsInactive.Include, FindObjectsSortMode.None)
            .FirstOrDefault(s => s != null && s.IsDrivingRuntimeNavMesh);
        var agentTypeId = service != null ? service.PrimaryAgentTypeId : 0;
        var filter = new NavMeshQueryFilter { areaMask = NavMesh.AllAreas, agentTypeID = agentTypeId };
        var cases = new List<PathCase>(64);
        BuildPartA(cases);
        BuildPartB(cases);
        var rows = Evaluate(cases, filter);
        var text = Compose(service, agentTypeId, rows);
        var root = Directory.GetParent(Application.dataPath).FullName;
        var directory = Path.Combine(root, "artifacts", "navmesh-fix");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "c6-post-refresh.txt");
        File.WriteAllText(path, text);
        return "ok " + path;
    }

    // ------------------------------------------------------------------ cases

    /// <summary>
    ///     The 6 seams of the 10-28 run. Spawn z 7975.78 &lt; 8000, so the spawn tile was 9_7
    ///     (x 9000..10000, z 7000..8000), whose four edges give the first four seams. The 5 windows then
    ///     contributed only their two city edges: the outdoor windows' west edges need tiles 7_7 / 7_8, which
    ///     were not loaded on 10-28 (both are present in the 10-31 70-path run).
    ///     The two documented 10-28 partials land exactly on this grid: x=10000 z=7950 is 9_7-east station 7,
    ///     and z=8000 x=9702.29 is 9_7-north station 5.
    /// </summary>
    private static void BuildPartA(List<PathCase> cases)
    {
        // spawn tile 9_7 (x 9000..10000, z 7000..8000). x-fixed edges: along centre =
        // clamp(spawn.z, 7100, 7900) = 7900 -> 7800..8000. z-fixed edges: along = spawn.x -> +/- 100 m.
        var alongZFrom = Mathf.Clamp(OldSpawnZ, 7000f + HalfSpanM, 8000f - HalfSpanM) - HalfSpanM;
        var alongZTo = alongZFrom + HalfSpanM * 2f;
        var alongXFrom = OldSpawnX - HalfSpanM;
        var alongXTo = OldSpawnX + HalfSpanM;
        var seams = new[]
        {
            new Seam { Name = "9_7-west", FixedIsX = true, Line = 9000f, From = alongZFrom, To = alongZTo, Label = "x=9000.0" },
            new Seam { Name = "9_7-east", FixedIsX = true, Line = 10000f, From = alongZFrom, To = alongZTo, Label = "x=10000.0" },
            new Seam { Name = "9_7-south", FixedIsX = false, Line = 7000f, From = alongXFrom, To = alongXTo, Label = "z=7000.0" },
            new Seam { Name = "9_7-north", FixedIsX = false, Line = 8000f, From = alongXFrom, To = alongXTo, Label = "z=8000.0" },
            // city-1 window (tile 10_8) nearest edge, and city-2 window (tile 9_8) nearest edge.
            // Both clamp to 8505.02 -> 8405.015625..8605.015625; they are the SAME x=10000 line.
            new Seam { Name = "10_8-west", FixedIsX = true, Line = 10000f, From = 8405.015625f, To = 8605.015625f, Label = "x=10000.0" },
            new Seam { Name = "9_8-east", FixedIsX = true, Line = 10000f, From = 8405.015625f, To = 8605.015625f, Label = "x=10000.0 (same line as 10_8-west)" }
        };
        foreach (var seam in seams)
            AddSeam(cases, seam);
    }

    private static void AddSeam(List<PathCase> cases, Seam seam)
    {
        for (var i = 0; i < PathCount; i++)
        {
            var along = seam.From + (seam.To - seam.From) * (i + 0.5f) / PathCount;
            cases.Add(new PathCase
            {
                Part = "A", Edge = seam.Name, Label = seam.Label + " along=" + Num(along),
                FromX = seam.FixedIsX ? seam.Line - AcrossOffsetM : along,
                FromZ = seam.FixedIsX ? along : seam.Line - AcrossOffsetM,
                ToX = seam.FixedIsX ? seam.Line + AcrossOffsetM : along,
                ToZ = seam.FixedIsX ? along : seam.Line + AcrossOffsetM
            });
        }
    }

    /// <summary>The current coverage run's 4 PathPartial seam rows, from/to copied verbatim from coverage.json.</summary>
    private static void BuildPartB(List<PathCase> cases)
    {
        AddPartial(cases, "seam:tile_9_8-east", 9995f, 8030f, 10005f, 8030f,
            "PathPartial lengthM=8.075 fromSnapM=0.079 toSnapM=0.175 corners=7");
        AddPartial(cases, "seam:tile_9_8-south", 9685.556640625f, 7995f, 9685.556640625f, 8005f,
            "PathPartial lengthM=2.040 fromSnapM=0.674 toSnapM=0.079 corners=2");
        AddPartial(cases, "seam:tile_9_8-north", 9665.556640625f, 8995f, 9665.556640625f, 9005f,
            "PathPartial lengthM=4.508 fromSnapM=0.081 toSnapM=0.058 corners=2");
        AddPartial(cases, "seam:tile_9_8-north", 9805.556640625f, 8995f, 9805.556640625f, 9005f,
            "PathPartial lengthM=7.000 fromSnapM=0.079 toSnapM=0.208 corners=4");
    }

    private static void AddPartial(
        List<PathCase> cases, string edge, float fromX, float fromZ, float toX, float toZ, string recorded)
    {
        cases.Add(new PathCase
        {
            Part = "B", Edge = edge, Recorded = recorded,
            Label = "fromXZ=(" + Num(fromX) + "," + Num(fromZ) + ")",
            FromX = fromX, FromZ = fromZ, ToX = toX, ToZ = toZ
        });
    }

    // ------------------------------------------------------------------ measurement

    private static List<PathRow> Evaluate(List<PathCase> cases, NavMeshQueryFilter filter)
    {
        var rows = new List<PathRow>(cases.Count);
        var path = new NavMeshPath();
        var corners = new Vector3[CornerCapacity];
        foreach (var c in cases) rows.Add(Evaluate(c, filter, path, corners));
        return rows;
    }

    private static PathRow Evaluate(
        PathCase c, NavMeshQueryFilter filter, NavMeshPath path, Vector3[] corners)
    {
        var row = new PathRow { Case = c };
        row.From = new Vector3(c.FromX, GroundY(c.FromX, c.FromZ, out var fromGround), c.FromZ);
        row.To = new Vector3(c.ToX, GroundY(c.ToX, c.ToZ, out var toGround), c.ToZ);
        row.FromHasGround = fromGround;
        row.ToHasGround = toGround;
        row.StraightM = Vector3.Distance(row.From, row.To);
        var fromOk = TrySnap(row.From, filter, out row.SnappedFrom, out row.FromSnapM);
        var toOk = TrySnap(row.To, filter, out row.SnappedTo, out row.ToSnapM);
        if (!fromOk || !toOk)
        {
            row.Status = "NoSnap";
            row.End = row.From;
            return row;
        }

        if (!NavMesh.CalculatePath(row.SnappedFrom, row.SnappedTo, filter, path))
        {
            row.Status = "CalculateFailed";
            row.End = row.SnappedFrom;
            return row;
        }

        row.Status = path.status.ToString();
        row.Corners = path.GetCornersNonAlloc(corners);
        // Points with no terrain height were fed to the probe at y=0 too (NavMeshCoverageSeams.AcrossPoint).
        for (var i = 1; i < row.Corners; i++)
            row.LengthM += Vector3.Distance(corners[i - 1], corners[i]);
        row.End = row.Corners > 0 ? corners[row.Corners - 1] : row.SnappedTo;
        row.Detour = row.StraightM > 0.5f ? row.LengthM / row.StraightM : 0f;
        return row;
    }

    private static bool TrySnap(
        Vector3 point, NavMeshQueryFilter filter, out Vector3 snapped, out float distance)
    {
        snapped = point;
        distance = 0f;
        if (!NavMesh.SamplePosition(point, out var hit, SnapRadiusM, filter)) return false;
        snapped = hit.position;
        distance = Vector3.Distance(point, hit.position);
        return true;
    }

    /// <summary>Ground height from the containing active terrain, the probe's TryGroundY equivalent.</summary>
    private static float GroundY(float x, float z, out bool found)
    {
        foreach (var terrain in Terrain.activeTerrains)
        {
            if (terrain == null || terrain.terrainData == null) continue;
            var position = terrain.transform.position;
            var size = terrain.terrainData.size;
            if (x < position.x || z < position.z || x >= position.x + size.x || z >= position.z + size.z) continue;
            found = true;
            return terrain.SampleHeight(new Vector3(x, 0f, z)) + position.y;
        }

        found = false;
        return 0f;
    }

    // ------------------------------------------------------------------ report

    private static string Compose(
        StreamingNavMeshTileService service, int agentTypeId, List<PathRow> rows)
    {
        var partA = rows.Where(r => r.Case.Part == "A").ToList();
        var partB = rows.Where(r => r.Case.Part == "B").ToList();
        var sb = new StringBuilder(16 * 1024);
        Header(sb, service, agentTypeId);
        AppendSection(sb, "PART A - 10-28 path set rebuilt (6 seams x 10, spawn 9692.29/7975.78)", partA);
        AppendSection(sb, "PART B - current 4 partial seam paths (from/to verbatim from coverage.json)", partB);
        AppendTotals(sb, "ALL", rows);
        return sb.ToString();
    }

    private static void Header(StringBuilder sb, StreamingNavMeshTileService service, int agentTypeId)
    {
        sb.AppendLine("# c6-post-refresh - read-only re-measure of the 10-28 cross-seam path set");
        sb.AppendLine("generatedUtc=" + DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
        sb.AppendLine("unityVersion=" + Application.unityVersion + " isPlaying=" + Application.isPlaying);
        sb.AppendLine("service=" + (service != null ? service.name : "none") + " agentTypeId=" + agentTypeId +
                      " settings=" + DescribeSettings(agentTypeId));
        sb.AppendLine("filter=areaMask=NavMesh.AllAreas(" + NavMesh.AllAreas + ") agentTypeID=" + agentTypeId +
                      " snapRadiusM=" + Num(SnapRadiusM) + " sampleOrigin=terrainHeight cornersCap=" + CornerCapacity);
        sb.AppendLine("partA.spawnOld=(9692.29, 7975.78) from the 10-28 run console; not the live spawn");
        sb.AppendLine("partA.spawnTile=9_7 (z 7975.78 < 8000): 4 tile edges + city windows 10_8-west and 9_8-east");
        sb.AppendLine("partA.absentThen=8_7-west and 8_8-west (their neighbours 7_7/7_8 were not loaded on 10-28; both appear in the 10-31 70-path run)");
        sb.AppendLine("partA.duplicateLine=10_8-west and 9_8-east are the same x=10000 line, so 10 of the 60 points repeat by construction");
        sb.AppendLine("partA.layout=NavMeshCoverageSeams PathCount=10 HalfSpanM=100: station=from+(to-from)*(i+0.5)/10, endpoints=edge-5 m/edge+5 m");
        sb.AppendLine("partA.reference=MEASURE-after.md 2026-10-28: 58/60 PathComplete; MEASURE-before.md: 0/60");
        sb.AppendLine("partB.source=artifacts/probes/navmesh-coverage/coverage.json (2026-10-31 run, 66/70 seam paths complete)");
        sb.AppendLine("status=PathComplete|PathPartial|PathInvalid from NavMeshPathStatus; NoSnap = no surface within 15 m; CalculateFailed = query refused");
        sb.AppendLine();
    }

    private static string DescribeSettings(int agentTypeId)
    {
        try
        {
            var settings = NavMesh.GetSettingsByID(agentTypeId);
            return "radius=" + Num(settings.agentRadius) + " height=" + Num(settings.agentHeight) +
                   " slope=" + Num(settings.agentSlope) + " climb=" + Num(settings.agentClimb) +
                   " voxel=" + Num(settings.voxelSize) + " overrideVoxel=" + settings.overrideVoxelSize;
        }
        catch (Exception exception)
        {
            return "unresolved(" + exception.GetType().Name + ")";
        }
    }

    private static void AppendSection(StringBuilder sb, string title, List<PathRow> rows)
    {
        sb.AppendLine(title);
        for (var i = 0; i < rows.Count; i++) AppendRow(sb, rows[i].Case.Part + (i + 1), rows[i]);
        AppendEdgeTotals(sb, rows);
        AppendTotals(sb, rows.Count > 0 ? rows[0].Case.Part : "?", rows);
    }

    private static void AppendRow(StringBuilder sb, string id, PathRow row)
    {
        sb.Append(id).Append(" edge=").Append(row.Case.Edge).Append(' ').Append(row.Case.Label)
            .Append(" from=").Append(Pt(row.From))
            .Append(" to=").Append(Pt(row.To))
            .Append(" fromSnapM=").Append(Num(row.FromSnapM))
            .Append(" toSnapM=").Append(Num(row.ToSnapM))
            .Append(" status=").Append(row.Status)
            .Append(" lengthM=").Append(Num(row.LengthM))
            .Append(" straightM=").Append(Num(row.StraightM))
            .Append(" detour=").Append(Num(row.Detour))
            .Append(" corners=").Append(row.Corners)
            .Append(row.Case.Part == "B" ? " lastCorner=" : " end=").Append(Pt(row.End));
        if (row.Case.Recorded != null) sb.Append(" recorded=").Append(row.Case.Recorded);
        if (!row.FromHasGround || !row.ToHasGround)
            sb.Append(" noTerrain=").Append((row.FromHasGround ? string.Empty : "from") +
                                           (row.ToHasGround ? string.Empty : "to"));
        sb.AppendLine();
    }

    private static void AppendEdgeTotals(StringBuilder sb, List<PathRow> rows)
    {
        var edges = new List<string>(8);
        foreach (var row in rows)
            if (!edges.Contains(row.Case.Edge)) edges.Add(row.Case.Edge);
        foreach (var edge in edges)
            AppendTotals(sb, "edge " + edge, rows.Where(r => r.Case.Edge == edge).ToList());
    }

    private static void AppendTotals(StringBuilder sb, string label, List<PathRow> rows)
    {
        var counts = Tally(rows);
        var average = counts.Paths > 0 ? counts.LengthM / counts.Paths : 0f;
        sb.AppendLine("--- " + label + " paths=" + counts.Paths + " complete=" + counts.Complete +
                      " partial=" + counts.Partial + " invalid=" + counts.Invalid +
                      " nosnap=" + counts.NoSnap + " failed=" + counts.Failed + " other=" + counts.Other +
                      " cornersTotal=" + counts.Corners + " lengthTotalM=" + Num(counts.LengthM) +
                      " avgLengthM=" + Num(average));
    }

    private static Counts Tally(List<PathRow> rows)
    {
        var counts = new Counts();
        foreach (var row in rows)
        {
            counts.Paths++;
            counts.Corners += row.Corners;
            counts.LengthM += row.LengthM;
            if (row.Status == "PathComplete") counts.Complete++;
            else if (row.Status == "PathPartial") counts.Partial++;
            else if (row.Status == "PathInvalid") counts.Invalid++;
            else if (row.Status == "NoSnap") counts.NoSnap++;
            else if (row.Status == "CalculateFailed") counts.Failed++;
            else counts.Other++;
        }

        return counts;
    }

    private static string Num(float value) => value.ToString("F3", CultureInfo.InvariantCulture);

    private static string Pt(Vector3 point) => "(" + Num(point.x) + "," + Num(point.y) + "," + Num(point.z) + ")";

    // ------------------------------------------------------------------ types

    private sealed class Seam
    {
        public string Name;
        public bool FixedIsX;
        public float Line;
        public float From;
        public float To;
        public string Label;
    }

    private sealed class PathCase
    {
        public string Part;
        public string Edge;
        public string Label;
        public string Recorded;
        public float FromX, FromZ, ToX, ToZ;
    }

    private sealed class PathRow
    {
        public PathCase Case;
        public Vector3 From, To;
        public bool FromHasGround, ToHasGround;
        public Vector3 SnappedFrom, SnappedTo;
        public float FromSnapM, ToSnapM;
        public string Status = "NotRun";
        public float LengthM, StraightM, Detour;
        public int Corners;
        public Vector3 End;
    }

    private struct Counts
    {
        public int Paths, Complete, Partial, Invalid, NoSnap, Failed, Other, Corners;
        public float LengthM;
    }
}
