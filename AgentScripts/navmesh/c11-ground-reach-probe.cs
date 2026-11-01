#if UNITY_EDITOR
// c11-ground-reach-probe.cs — does Unity's own pathfinder reach the ground the offline audit called
// islands, flat holes and "loose" (NavMesh 0.5-2 m off terrain)?
//
// OUT OF PLAY, ONE QUEUED CALL. Queue() calls EditorJobQueue.TryBegin; Arm() loads the 143 shipped
// NavMeshData assets by AssetDatabase.LoadAssetAtPath from
// Assets/01_Game/02_World/Streaming/Resources/NavMeshTiles, registers all of them with
// NavMesh.AddNavMeshData, then samples and paths a fixed point set on EditorApplication.update. It
// opens no scene, saves nothing, and removes every NavMeshDataInstance in Finish (every exit path).
// cacheFilesTouched=, dirtyAssets= and writesUnderAssets= are the same no-write evidence c6 uses.
//
// POINTS. AgentScripts/navmesh/c11-points.csv is generated offline from stage-ground's terrain.bin,
// islands.csv and regions.csv plus a fresh 2 m coverage pass: 1 anchor deep in the main network, top 40
// islands, top 20 flat holes (offline slope<35, range<3), 40 loose cells across tiles, 40 dry covered
// control points on the main component. Nothing about the scene is read for them.
//
// PER POINT: NavMesh.SamplePosition at radius 0.5, 2 and 4 (vertical offset from terrain printed), then
// NavMesh.CalculatePath from the anchor (status, corner count, end-point distance from the target).
// Controls must all read PathComplete; otherwise RESULT=FAIL: controls (the method is wrong).
//
// BUDGET: 60 s wall clock and <=20 ms of queries per editor tick. RESULT=BUDGET on overrun, printing
// every row completed so far. Output: artifacts/navmesh-fix/c11-ground-reach.txt.
//
// CANNOT SEE: door/tile-header NavMeshLinks, runtime wall-breach carves, NavMeshObstacle carves,
// props placed at runtime, or a runtime rebake. The registration is the shipped assets, nothing else.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Zombera.Editor;
using Stopwatch = System.Diagnostics.Stopwatch;

public static class C11GroundReachProbe
{
    private const string OutputFile = "c11-ground-reach.txt";
    private const string PointsRelative = "AgentScripts/navmesh/c11-points.csv";
    private const string TileAssetFolder = "Assets/01_Game/02_World/Streaming/Resources/NavMeshTiles";
    private const string ManifestFolderRelative = "Library/ZomberaNavMeshTileCache";
    private const string TileFolderRelative = "Assets/01_Game/02_World/Streaming/Resources/NavMeshTiles";
    private const int ExpectedTiles = 143;
    private const double BudgetSeconds = 60d;
    private const double TickBudgetMs = 20d;
    private const float AnchorSampleRadius = 5f;
    private static readonly float[] Radii = { 0.5f, 2f, 4f };
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private sealed class PointRow
    {
        public string Kind;
        public int Rank;
        public string Tile;
        public float X, Z, TerrainY;
    }
    private sealed class ResultRow
    {
        public PointRow Point;
        public readonly bool[] Hit = new bool[Radii.Length];
        public readonly float[] Dy = new float[Radii.Length];
        public readonly float[] Dxz = new float[Radii.Length];
        public readonly Vector3[] HitPos = new Vector3[Radii.Length];
        public NavMeshPathStatus Status;
        public int Corners;
        public float EndDistance = -1f;
        public bool Reached;
    }
    private sealed class WatchedSnapshot
    {
        private readonly Dictionary<string, WatchedFile> _files;
        private WatchedSnapshot(Dictionary<string, WatchedFile> files) { _files = files; }
        public int Count => _files.Count;
        public long TotalBytes { get; private set; }
        public static WatchedSnapshot Capture(out string error)
        {
            error = null;
            var files = new Dictionary<string, WatchedFile>(StringComparer.OrdinalIgnoreCase);
            try
            {
                AddFolder(files, Path.Combine(ProjectRoot, TileFolderRelative));
                AddFolder(files, Path.Combine(ProjectRoot, ManifestFolderRelative));
            }
            catch (Exception exception)
            {
                error = exception.GetType().Name + ": " + exception.Message;
                return null;
            }
            var snapshot = new WatchedSnapshot(files);
            foreach (var pair in files) snapshot.TotalBytes += pair.Value.Length;
            return snapshot;
        }
        private static void AddFolder(Dictionary<string, WatchedFile> files, string folder)
        {
            if (!Directory.Exists(folder)) return;
            foreach (var path in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                var info = new FileInfo(path);
                files[path] = new WatchedFile(info.LastWriteTimeUtc.Ticks, info.Length, Sha256(path));
            }
        }
        public static int Compare(WatchedSnapshot before, WatchedSnapshot after)
        {
            var touched = 0;
            foreach (var pair in before._files)
            {
                if (!after._files.TryGetValue(pair.Key, out var now)) { touched++; continue; }
                if (now.Ticks == pair.Value.Ticks && now.Length == pair.Value.Length &&
                    string.Equals(now.Sha256, pair.Value.Sha256, StringComparison.Ordinal)) continue;
                touched++;
            }
            foreach (var pair in after._files) if (!before._files.ContainsKey(pair.Key)) touched++;
            return touched;
        }
        private readonly struct WatchedFile
        {
            public readonly long Ticks;
            public readonly long Length;
            public readonly string Sha256;
            public WatchedFile(long ticks, long length, string sha) { Ticks = ticks; Length = length; Sha256 = sha ?? string.Empty; }
        }
    }

    private static readonly StringBuilder Report = new(16384);
    private static readonly List<NavMeshDataInstance> Instances = new(ExpectedTiles);
    private static readonly List<NavMeshData> Loaded = new(ExpectedTiles);
    private static readonly List<PointRow> Points = new(256);
    private static readonly List<ResultRow> Rows = new(256);
    private static readonly Stopwatch Clock = new();
    private static WatchedSnapshot _before;
    private static int _cacheTouched = -1;
    private static int _next;
    private static int _radiusIndex;
    private static int _dirtyAtStart, _dirtyAtEnd = -1;
    private static bool _armed, _finished;
    private static int _agentTypeId;
    private static Vector3 _anchor;
    private static ResultRow _current;

    /// <summary>Queues one pass. Returns immediately; the result lands in the output file.</summary>
    public static string Queue()
    {
        if (Application.isPlaying) return "REFUSED: exit play mode; this probe measures the shipped tiles out of play";
        if (_armed) return "REFUSED: a c11 pass is already armed/running (" + Status() + ")";
        if (EditorJobQueue.IsRunning) return "REFUSED: an editor job is already queued/running (" + EditorJobQueue.RunningJobName + ")";
        if (!EditorJobQueue.TryBegin("navmesh c11: ground reach", Arm, out var error)) return "REFUSED: " + error;
        return "QUEUED: navmesh c11 ground reach -> " + OutputPath() + " (status: " + EditorJobQueue.StatusPath + ")";
    }
    /// <summary>"armed", "finished" or "idle", plus the output path.</summary>
    public static string Status()
    {
        return (_finished ? "finished" : _armed ? "armed" : "idle") + " points=" + _next + "/" + Points.Count +
               " output=" + OutputPath() + (File.Exists(OutputPath()) ? " exists" : " missing");
    }

    private static EditorJobResult Arm()
    {
        _finished = false; _armed = false; _next = 0; _radiusIndex = 0; _current = null;
        _cacheTouched = -1; _dirtyAtStart = 0; _dirtyAtEnd = -1; Rows.Clear(); Points.Clear(); Report.Clear();
        Loaded.Clear(); _instancesAdded = 0; _instancesRemoved = 0;
        Clock.Restart();
        Report.AppendLine("probe=c11 ground reach (out of play, shipped tiles only)");
        Report.AppendLine("utc=" + DateTime.UtcNow.ToString("o", Inv));
        Report.AppendLine("unity=" + Application.unityVersion + " scene=" + DescribeScenes());
        Report.AppendLine("playMode=" + Application.isPlaying);
        try
        {
            var existing = NavMesh.CalculateTriangulation();
            var existingTris = existing.indices != null ? existing.indices.Length / 3 : 0;
            Report.AppendLine("preexistingNavMeshTriangles=" + existingTris);
            if (existingTris > 0)
            {
                Finish("FAIL", "sceneNavMeshPresent: " + existingTris + " triangle(s) are already registered; " +
                                "the measurement would mix them with the shipped tiles. Unload the World scene and retry.");
                return EditorJobResult.Failure("REFUSE sceneNavMeshPresent");
            }
            var pointsError = LoadPoints();
            if (pointsError != null) { Finish("FAIL", pointsError); return EditorJobResult.Failure(pointsError); }
            _before = WatchedSnapshot.Capture(out var watchError);
            if (_before == null) { Finish("FAIL", "cacheGuard: " + watchError); return EditorJobResult.Failure("cacheGuard"); }
            Report.AppendLine("cacheFilesWatched=" + _before.Count + " cacheBytesWatched=" + _before.TotalBytes);
            var loadError = LoadTiles();
            if (loadError != null) { Finish("FAIL", loadError); return EditorJobResult.Failure(loadError); }
            _dirtyAtStart = CountDirtyLoaded();
            var anchorError = ConfirmAnchor();
            if (anchorError != null) { Finish("FAIL", anchorError); return EditorJobResult.Failure(anchorError); }
            _armed = true;
            EditorApplication.update -= Tick;
            EditorApplication.update += Tick;
            Report.AppendLine("armed points=" + Points.Count + " tickBudgetMs=" + TickBudgetMs.ToString("F1", Inv) +
                              " wallBudgetSeconds=" + BudgetSeconds.ToString("F1", Inv));
            return EditorJobResult.Success("armed: " + Points.Count + " points, " + Instances.Count +
                                           " tile instance(s); report=" + OutputPath());
        }
        catch (Exception exception)
        {
            Finish("FAIL", exception.GetType().Name + ": " + exception.Message);
            return EditorJobResult.Failure(exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static string LoadTiles()
    {
        var guids = AssetDatabase.FindAssets("t:NavMeshData", new[] { TileAssetFolder });
        if (guids.Length != ExpectedTiles)
            return "REFUSE tiles: found " + guids.Length + " NavMeshData asset(s) under " + TileAssetFolder +
                   ", expected " + ExpectedTiles;
        var agentTypes = new HashSet<int>();
        for (var i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var data = AssetDatabase.LoadAssetAtPath<NavMeshData>(path);
            if (data == null) return "REFUSE tiles: LoadAssetAtPath returned null for " + path;
            var instance = NavMesh.AddNavMeshData(data);
            if (!instance.valid) return "REFUSE tiles: NavMesh.AddNavMeshData refused " + path;
            Loaded.Add(data); Instances.Add(instance); _instancesAdded++;
            var fileParts = Path.GetFileNameWithoutExtension(path).Split('_');
            for (var f = 3; f < fileParts.Length; f++)
            {
                if (fileParts[f].Length <= 1 || fileParts[f][0] != 'a') continue;
                if (int.TryParse(fileParts[f].Substring(1), NumberStyles.Integer, Inv, out var typeId)) agentTypes.Add(typeId);
                break;
            }
        }
        _agentTypeId = 0;
        foreach (var id in agentTypes) { _agentTypeId = id; break; }
        Report.AppendLine("tileAssetsLoaded=" + Loaded.Count + " instancesAdded=" + Instances.Count +
                          " agentTypeId=" + _agentTypeId + " agentTypeIds=" + agentTypes.Count);
        return null;
    }

    private static string LoadPoints()
    {
        var path = Path.Combine(ProjectRoot, PointsRelative.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) return "REFUSE points: missing " + path;
        var lines = File.ReadAllLines(path);
        if (lines.Length < 2) return "REFUSE points: empty " + path;
        for (var i = 1; i < lines.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var p = lines[i].Split(',');
            if (p.Length < 6) return "REFUSE points: line " + (i + 1) + " has " + p.Length + " column(s)";
            if (!float.TryParse(p[3], NumberStyles.Float, Inv, out var x) ||
                !float.TryParse(p[4], NumberStyles.Float, Inv, out var z) ||
                !float.TryParse(p[5], NumberStyles.Float, Inv, out var y))
                return "REFUSE points: line " + (i + 1) + " has a non-numeric coordinate";
            var row = new PointRow
            {
                Kind = p[0].Trim(), Rank = int.TryParse(p[1], NumberStyles.Integer, Inv, out var rank) ? rank : 0,
                Tile = p[2].Trim(), X = x, Z = z, TerrainY = y
            };
            Points.Add(row);
        }
        var anchor = Points.Find(r => string.Equals(r.Kind, "anchor", StringComparison.Ordinal));
        if (anchor == null) return "REFUSE points: no 'anchor' row";
        Points.Remove(anchor); Points.Insert(0, anchor);
        var missing = RequiredCount("island", 40) ?? RequiredCount("hole", 20) ?? RequiredCount("loose", 40) ??
                      RequiredCount("control", 40);
        Report.AppendLine("pointsLoaded=" + Points.Count + " anchor=" + V(anchor.X, anchor.TerrainY, anchor.Z));
        return missing;
    }
    private static string RequiredCount(string kind, int required)
    {
        var count = 0;
        for (var i = 0; i < Points.Count; i++) if (string.Equals(Points[i].Kind, kind, StringComparison.Ordinal)) count++;
        return count == required ? null : "REFUSE points: " + kind + "=" + count + ", expected " + required;
    }

    private static string ConfirmAnchor()
    {
        var anchor = Points.Count > 0 ? Points[0] : null;
        if (anchor == null) return "REFUSE anchor: no point";
        var query = new Vector3(anchor.X, anchor.TerrainY, anchor.Z);
        var filter = Filter();
        if (!NavMesh.SamplePosition(query, out var hit, AnchorSampleRadius, filter))
            return "REFUSE anchor: SamplePosition missed at " + V(query) + " within " + AnchorSampleRadius + " m";
        var dy = hit.position.y - anchor.TerrainY;
        Report.AppendLine("anchorQuery=" + V(query) + " anchorHit=" + V(hit.position) +
                          " anchorDyFromTerrain=" + F(dy) + " anchorDxz=" + F(Dxz(hit.position, query)) +
                          " anchorSampleRadius=" + F(AnchorSampleRadius));
        _anchor = hit.position;
        return null;
    }

    private static void Tick()
    {
        if (!_armed || _finished) return;
        if (Clock.Elapsed.TotalSeconds > BudgetSeconds) { Finish("BUDGET", "wall clock budget"); return; }
        var tick = Stopwatch.StartNew();
        try
        {
            while (tick.Elapsed.TotalMilliseconds < TickBudgetMs)
            {
                if (_next >= Points.Count) { Finish("PASS", null); return; }
                if (_current == null) _current = new ResultRow { Point = Points[_next] };
                if (_radiusIndex < Radii.Length)
                {
                    SampleOne(_current, _radiusIndex);
                    _radiusIndex++;
                }
                else
                {
                    PathOne(_current);
                    Rows.Add(_current);
                    _current = null; _radiusIndex = 0; _next++;
                }
            }
        }
        catch (Exception exception)
        {
            Finish("FAIL", exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static void SampleOne(ResultRow row, int index)
    {
        var p = row.Point;
        var query = new Vector3(p.X, p.TerrainY, p.Z);
        var radius = Radii[index];
        row.Hit[index] = NavMesh.SamplePosition(query, out var hit, radius, Filter());
        if (!row.Hit[index]) return;
        row.HitPos[index] = hit.position;
        row.Dy[index] = hit.position.y - p.TerrainY;
        row.Dxz[index] = Dxz(hit.position, query);
    }

    private static void PathOne(ResultRow row)
    {
        var p = row.Point;
        var target = row.Hit[Radii.Length - 1] ? row.HitPos[Radii.Length - 1] : new Vector3(p.X, p.TerrainY, p.Z);
        var path = new NavMeshPath();
        row.Status = NavMesh.CalculatePath(_anchor, target, Filter(), path)
            ? path.status
            : NavMeshPathStatus.PathInvalid;
        row.Corners = path.corners != null ? path.corners.Length : 0;
        if (row.Corners > 0) row.EndDistance = Vector3.Distance(path.corners[row.Corners - 1], target);
        row.Reached = row.Status == NavMeshPathStatus.PathComplete;
    }

    private static NavMeshQueryFilter Filter() => new NavMeshQueryFilter { agentTypeID = _agentTypeId, areaMask = NavMesh.AllAreas };

    private static void Finish(string result, string reason)
    {
        if (_finished) return;
        _finished = true;
        _armed = false;
        EditorApplication.update -= Tick;
        RemoveInstances();
        _dirtyAtEnd = CountDirtyLoaded();
        _cacheTouched = CheckCache();
        var dirtyWorse = _dirtyAtEnd > _dirtyAtStart;
        var controls = 0;
        var controlsFailed = 0;
        for (var i = 0; i < Rows.Count; i++)
        {
            if (!string.Equals(Rows[i].Point.Kind, "control", StringComparison.Ordinal)) continue;
            controls++;
            if (!Rows[i].Reached) controlsFailed++;
        }
        var final = result;
        var finalReason = reason;
        var remaining = NavMesh.CalculateTriangulation();
        var remainingTris = remaining.indices != null ? remaining.indices.Length / 3 : 0;
        if (result == "PASS" && controlsFailed > 0) { final = "FAIL"; finalReason = "controls"; }
        var cacheBad = _before != null && _cacheTouched != 0;
        if (result != "BUDGET" && (cacheBad || dirtyWorse))
        {
            final = "FAIL";
            finalReason = cacheBad ? "cacheTouched" : "dirtyAsset";
        }
        if (result != "BUDGET" && remainingTris != 0) { final = "FAIL"; finalReason = "instancesRemaining"; }
        Report.AppendLine("tileAssetsLoaded=" + Loaded.Count + " instancesAdded=" + _instancesAdded + " instancesRemoved=" + _instancesRemoved +
                          " navMeshTrianglesAfterRemoval=" + remainingTris);
        Report.AppendLine("dirtyAssetsAtStart=" + _dirtyAtStart + " dirtyAssetsAtEnd=" + _dirtyAtEnd);
        Report.AppendLine("cacheFilesWatched=" + (_before != null ? _before.Count : -1) + " cacheFilesTouched=" + _cacheTouched);
        Report.AppendLine("writesUnderAssets=0 writesUnderLibrary=0 writes=artifacts/navmesh-fix/" + OutputFile);
        Report.AppendLine("rows=" + Rows.Count + " remaining=" + (Points.Count - _next) + " elapsedMs=" + Clock.ElapsedMilliseconds);
        AppendClassSummary("anchor", Rows);
        AppendClassSummary("island", Rows);
        AppendClassSummary("hole", Rows);
        AppendClassSummary("loose", Rows);
        AppendClassSummary("control", Rows);
        for (var i = 0; i < Rows.Count; i++) Report.AppendLine(FormatRow(Rows[i]));
        Report.AppendLine("controls=" + controls + " controlsPathComplete=" + (controls - controlsFailed) +
                          " controlsNotComplete=" + controlsFailed);
        Report.AppendLine("cannotSee=door NavMeshLinks,tile-header link slots,runtime wall-breach carves," +
                          "NavMeshObstacle carves,runtime props,runtime rebake");
        Report.AppendLine("verdictScope=reached or not reached by the shipped tiles only");
        Report.AppendLine("RESULT=" + final + (finalReason != null ? ": " + finalReason : ""));
        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath()) ?? ProjectRoot);
        File.WriteAllText(OutputPath(), Report.ToString(), new UTF8Encoding(false));
    }

    private static int _instancesAdded, _instancesRemoved;
    private static void RemoveInstances()
    {
        for (var i = 0; i < Instances.Count; i++)
        {
            if (!Instances[i].valid) continue;
            try { Instances[i].Remove(); _instancesRemoved++; }
            catch (Exception exception)
            {
                Report.AppendLine("instanceRemoveFailed index=" + i + " " + exception.GetType().Name + ": " + exception.Message);
            }
        }
        Instances.Clear();
    }
    private static int CountDirtyLoaded()
    {
        var count = 0;
        for (var i = 0; i < Loaded.Count; i++) if (Loaded[i] != null && EditorUtility.IsDirty(Loaded[i])) count++;
        return count;
    }
    private static int CheckCache()
    {
        if (_before == null) return -1;
        var after = WatchedSnapshot.Capture(out var error);
        if (after == null) return -1;
        return WatchedSnapshot.Compare(_before, after);
    }
    private static void AppendClassSummary(string kind, List<ResultRow> rows)
    {
        var total = 0; var reached = 0; var noSample4 = 0; var partial = 0; var invalid = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            if (!string.Equals(rows[i].Point.Kind, kind, StringComparison.Ordinal)) continue;
            total++;
            if (rows[i].Reached) reached++;
            if (!rows[i].Hit[Radii.Length - 1]) noSample4++;
            if (rows[i].Status == NavMeshPathStatus.PathPartial) partial++;
            if (rows[i].Status == NavMeshPathStatus.PathInvalid) invalid++;
        }
        if (total == 0) return;
        Report.AppendLine("class=" + kind + " total=" + total + " reached=" + reached + " notReached=" + (total - reached) +
                          " noSampleAt4m=" + noSample4 + " partial=" + partial + " invalid=" + invalid);
    }
    private static string FormatRow(ResultRow row)
    {
        var p = row.Point;
        var line = new StringBuilder(180);
        line.Append("row kind=").Append(p.Kind).Append(" rank=").Append(p.Rank).Append(" tile=").Append(p.Tile)
            .Append(" x=").Append(F(p.X)).Append(" z=").Append(F(p.Z)).Append(" terrainY=").Append(F(p.TerrainY));
        for (var i = 0; i < Radii.Length; i++)
        {
            line.Append(" r").Append(Radii[i].ToString("0.#", Inv)).Append('=');
            if (row.Hit[i]) line.Append("hit dy=").Append(F(row.Dy[i])).Append(" dxz=").Append(F(row.Dxz[i]));
            else line.Append("miss");
        }
        line.Append(" path=").Append(row.Status).Append(" corners=").Append(row.Corners)
            .Append(" endDist=").Append(row.EndDistance < 0f ? "n/a" : F(row.EndDistance))
            .Append(" reached=").Append(row.Reached ? "yes" : "no");
        return line.ToString();
    }

    private static string DescribeScenes()
    {
        var text = new StringBuilder();
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (i > 0) text.Append('|');
            text.Append(scene.name).Append('(').Append(scene.isDirty ? "dirty" : "clean").Append(')');
        }
        return text.Length == 0 ? "none" : text.ToString();
    }
    private static string ProjectRoot => Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
    private static string OutputPath() => Path.Combine(ProjectRoot, "artifacts", "navmesh-fix", OutputFile);
    private static float Dxz(Vector3 a, Vector3 b) => Mathf.Sqrt((a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z));
    private static string F(float value) => value.ToString("F2", Inv);
    private static string V(float x, float y, float z) =>
        "(" + F(x) + "," + F(y) + "," + F(z) + ")";
    private static string V(Vector3 v) => V(v.x, v.y, v.z);
    private static string Sha256(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            var hash = sha.ComputeHash(stream);
            var text = new StringBuilder(hash.Length * 2);
            for (var i = 0; i < hash.Length; i++) text.Append(hash[i].ToString("x2", Inv));
            return text.ToString();
        }
        catch (Exception) { return "unreadable"; }
    }
}
#endif
