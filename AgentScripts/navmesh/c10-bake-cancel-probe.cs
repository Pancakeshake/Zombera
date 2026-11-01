#if UNITY_EDITOR
// c10-bake-cancel-probe.cs — in-play bake-uaf check: cache gate, RequestTileRebake -> QueueTileBake -> CancelPendingAsyncTileBakeInternal. Entry Begin(); output c10-bake-cancel-probe.txt.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Characters;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Stopwatch = System.Diagnostics.Stopwatch;
public static class C10BakeCancelProbe
{
    private const string OutputFile = "c10-bake-cancel-probe.txt";
    private const double BudgetSeconds = 30d;
    private const float SampleRadiusMeters = 8f, TileToleranceMeters = 4f;
    private const int MaxCandidates = 3, MaxCandidateScan = 24, MaxLoggedErrors = 3;
    private const string TileCacheFolder = "01_Game/02_World/Streaming/Resources/NavMeshTiles";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static readonly BindingFlags Private = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic; // nested types too
    private static readonly StringBuilder Report = new(4096);
    private static readonly Stopwatch Clock = new();
    private static readonly List<WorldTileInfo> Candidates = new(8);
    private static readonly List<Unit> PlayerBuffer = new(4);
    private static readonly List<string> ErrorLines = new(MaxLoggedErrors);
    private enum Step { StartBake, AwaitRetire, AwaitRebake, Finished }
    private static Step _step;
    private static int _retirePolls, _retirePollsUnfinished, _retireFrame = -1;
    private static long _retireMs = -1;
    private static bool _armed, _finished;
    private static StreamingNavMeshTileService _service;
    private static WorldTileInfo _tile;
    private static string _playerSource;
    private static bool _cacheGateBefore = true, _cacheGateFlipped;
    private static int _cacheHitsAtStart, _cacheMissesAtStart, _cacheWritesAtStart;
    private static object _pending;
    private static UnityEngine.Object _data;
    private static bool _opRunningAtStart, _reQueueAccepted, _pendingInRetiring, _dataAliveAtRequeue, _patchPresent;
    private static int _attempts, _retiringAfterRequeue = -1;
    private static bool _aliveWhileUnfinished = true, _opsDoneAtRetire, _dataNullAtRetire;
    private static bool _newPendingSeen, _tileRegistered, _sampleHit;
    private static int _registerFrame = -1, _trianglesInTile;
    private static Vector3 _samplePosition;
    private static float _sampleDistance = -1f;
    private static int _cacheWritesAtEnd = -1;
    private static string _cacheFingerprintStart = "?", _cacheFingerprintEnd = "?";
    private static string _libraryFingerprintStart = "?", _libraryFingerprintEnd = "?";
    private static bool _logHooked;
    public static string Begin()
    {
        if (_armed) return "REFUSED: a pass is already armed (C10BakeCancelProbe.Status())";
        if (!Application.isPlaying) return "REFUSED: enter play mode, join the world, then call Begin()";
        _service = FindDrivingService();
        if (_service == null) return "REFUSED: no StreamingNavMeshTileService is driving the runtime NavMesh";
        RestoreCacheGate();
        var player = PlayerPosition(out _playerSource);
        if (!TryPickCandidates(player, out var note)) return "REFUSED: " + note;
        _finished = false; _armed = false; _step = Step.StartBake; _pending = null; _data = null;
        _opRunningAtStart = false; _reQueueAccepted = false; _pendingInRetiring = false; _dataAliveAtRequeue = false;
        _patchPresent = false; ErrorLines.Clear(); _attempts = 0; _retiringAfterRequeue = -1; _retirePolls = 0;
        _retirePollsUnfinished = 0; _retireFrame = -1; _retireMs = -1; _aliveWhileUnfinished = true;
        _opsDoneAtRetire = false; _dataNullAtRetire = false; _newPendingSeen = false; _tileRegistered = false;
        _trianglesInTile = 0; _sampleHit = false; _sampleDistance = -1f; _registerFrame = -1; _cacheWritesAtEnd = -1;
        _logHooked = false; _cacheGateFlipped = false; _cacheGateBefore = CacheGate();
        _cacheHitsAtStart = _service.CachedTileHits; _cacheMissesAtStart = _service.CachedTileMisses;
        Report.Clear();
        Report.AppendLine("probe=c10 bake-cancel (play mode)");
        Report.AppendLine("utc=" + DateTime.UtcNow.ToString("o", Inv));
        Report.AppendLine("frame=" + Time.frameCount + " scene=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        Report.AppendLine("player=" + V(player) + " (" + _playerSource + ") candidateCount=" + Candidates.Count + " (" + note + ")");
        Report.AppendLine("useAsyncTileBaking=" + FieldValue("useAsyncTileBaking") + " useBakedNavMeshCache=" + _cacheGateBefore);
        _cacheWritesAtStart = _service.WrittenCacheAssetCount;
        _cacheFingerprintStart = Fingerprint(CacheRoot());
        _libraryFingerprintStart = Fingerprint(LibraryCacheRoot());
        Report.AppendLine("cacheStart=" + _cacheFingerprintStart + " libraryStart=" + _libraryFingerprintStart);
        Application.logMessageReceived += OnLog;
        _logHooked = true;
        EditorApplication.update += OnUpdate;
        Clock.Restart();
        _armed = true;
        return "ARMED step=StartBake candidates=" + Candidates.Count +
               " first=(" + Candidates[0].Coord.X + "," + Candidates[0].Coord.Z + ") output=" + OutputPath();
    }
    public static string Status()
    {
        var state = _finished ? "finished" : _armed ? "armed" : "idle";
        return state + " step=" + _step + " output=" + OutputPath() + (File.Exists(OutputPath()) ? " exists" : " missing");
    }
    private static void OnUpdate()
    {
        if (!_armed || _finished) return;
        if (Clock.Elapsed.TotalSeconds > BudgetSeconds)
        {
            Report.AppendLine("budgetStop step=" + _step + " elapsedMs=" + Clock.ElapsedMilliseconds);
            Finish("BUDGET", "the pass did not reach a verdict inside " + BudgetSeconds.ToString(Inv) + " s");
            return;
        }
        try
        {
            if (_step == Step.StartBake) StartAndRequeue();
            else if (_step == Step.AwaitRetire) PollRetirement();
            else if (_step == Step.AwaitRebake) PollRebake();
        }
        catch (Exception exception)
        {
            var inner = exception is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : exception;
            Report.AppendLine("exception=" + inner.GetType().Name + ": " + OneLine(inner.Message, 220));
            Finish("FAIL", "the production call threw " + inner.GetType().Name);
        }
    }
    private static void StartAndRequeue()
    {
        for (var i = 0; i < Candidates.Count && _attempts < MaxCandidates; i++)
        {
            var candidate = Candidates[i];
            _attempts++;
            var startedAt = Clock.ElapsedMilliseconds;
            _cacheGateBefore = CacheGate();
            _cacheGateFlipped = true;
            SetCacheGate(false);
            var during = CacheGate();
            object outcome;
            try { outcome = Call("TryStartAsyncTileBake", candidate); } finally { RestoreCacheGate(); }
            var after = CacheGate();
            Report.AppendLine("start attempt=" + _attempts + " tile=(" + candidate.Coord.X + "," + candidate.Coord.Z + ") outcome=" + (outcome != null ? outcome.ToString() : "null") +
                              " callMs=" + (Clock.ElapsedMilliseconds - startedAt) + " cacheGate before=" + _cacheGateBefore + " during=" + during + " after=" + after);
            var pending = PendingOf(candidate.Coord);
            if (pending == null || !AnyOperationRunning(pending))
            {
                Report.AppendLine("start attempt=" + _attempts + " opsInFlight=0 (no bake in flight for this tile)");
                continue;
            }
            _tile = candidate;
            _pending = pending;
            var ops = Operations(_pending);
            var running = 0;
            var done = 0;
            for (var o = 0; o < ops.Count; o++)
            {
                if (!(ops[o] is AsyncOperation op)) continue;
                if (op.isDone) done++;
                else running++;
            }
            _opRunningAtStart = running > 0;
            _data = FirstData(_pending);
            _patchPresent = RetiringList() != null;
            Report.AppendLine("inFlight tile=(" + _tile.Coord.X + "," + _tile.Coord.Z + ") operations=" + ops.Count + " isDoneFalse=" + running + " isDoneTrue=" + done + " dataNonNull=" + (_data != null) + " patchPresent=" + _patchPresent);
            if (!_patchPresent) { Finish("FAIL", "_retiringAsyncTileBakes is absent, so bake-uaf.patch is not in this build"); return; }
            _reQueueAccepted = _service.RequestTileRebake(_tile.Coord);
            var retiring = RetiringList();
            _retiringAfterRequeue = retiring != null ? retiring.Count : -1;
            _pendingInRetiring = retiring != null && IndexOf(retiring, _pending) >= 0;
            _dataAliveAtRequeue = _data != null;
            Report.AppendLine("requeue accepted=" + _reQueueAccepted + " retiringAfter=" + _retiringAfterRequeue + " pendingInRetiring=" + _pendingInRetiring + " dataNonNull=" + _dataAliveAtRequeue);
            if (!_pendingInRetiring) { Finish("FAIL", "the production re-queue did not park the cancelled bake in _retiringAsyncTileBakes"); return; }
            if (!_dataAliveAtRequeue) { Finish("FAIL", "the NavMeshData was destroyed during the re-queue while its operation was running"); return; }
            _step = Step.AwaitRetire;
            return;
        }
        Finish("FAIL", "no bake in flight, nothing proved (no candidate left an async operation running)");
    }
    private static void PollRetirement()
    {
        var retiring = RetiringList();
        if (retiring != null && IndexOf(retiring, _pending) >= 0)
        {
            _retirePolls++;
            if (!AllOperationsDone(Operations(_pending)))
            {
                _retirePollsUnfinished++;
                if (_data == null) _aliveWhileUnfinished = false;
            }
            return;
        }
        _retireFrame = Time.frameCount;
        _retireMs = Clock.ElapsedMilliseconds;
        _opsDoneAtRetire = AllOperationsDone(Operations(_pending));
        _dataNullAtRetire = _data == null;
        Report.AppendLine("retire frame=" + _retireFrame + " ms=" + _retireMs + " retiringPolls=" + _retirePolls + " pollsWithUnfinishedOps=" + _retirePollsUnfinished +
                          " dataAliveWhileUnfinished=" + _aliveWhileUnfinished + " allOpsDone=" + _opsDoneAtRetire + " dataNull=" + _dataNullAtRetire + " retiringNow=" + (retiring != null ? retiring.Count : -1));
        if (!_aliveWhileUnfinished) { Finish("FAIL", "the retiring NavMeshData was destroyed while an operation was still running"); return; }
        if (!_opsDoneAtRetire) { Finish("FAIL", "the retirement drain destroyed the data before every operation reported done"); return; }
        if (!_dataNullAtRetire) { Finish("FAIL", "the retired bake's NavMeshData is still alive after the drain"); return; }
        _step = Step.AwaitRebake;
    }
    private static void PollRebake()
    {
        var pending = PendingOf(_tile.Coord);
        if (pending != null) _newPendingSeen = true;
        var tiles = TilesMap();
        if (tiles == null || !tiles.Contains(_tile.Coord) || pending != null) return;
        _tileRegistered = true;
        _registerFrame = Time.frameCount;
        CountTrianglesInTile();
        TrySampleOnTile();
        Report.AppendLine("rebake frame=" + _registerFrame + " newAsyncPendingSeen=" + _newPendingSeen + " trianglesInTile=" + _trianglesInTile + " sampleHit=" + _sampleHit +
                          " sample=" + (_sampleHit ? V(_samplePosition) : "none") + " sampleDistanceMeters=" + _sampleDistance.ToString("F2", Inv));
        var errors = ErrorLines.Count;
        _cacheWritesAtEnd = _service.WrittenCacheAssetCount;
        _cacheFingerprintEnd = Fingerprint(CacheRoot());
        _libraryFingerprintEnd = Fingerprint(LibraryCacheRoot());
        var cacheChanged = _cacheWritesAtEnd != _cacheWritesAtStart || _cacheFingerprintEnd != _cacheFingerprintStart ||
                           _libraryFingerprintEnd != _libraryFingerprintStart;
        Report.AppendLine("cacheWritesDelta=" + (_cacheWritesAtEnd - _cacheWritesAtStart) + " cacheEnd=" + _cacheFingerprintEnd +
                          " libraryEnd=" + _libraryFingerprintEnd + " cacheChanged=" + cacheChanged);
        Report.AppendLine("requeue cacheHitsDelta=" + (_service.CachedTileHits - _cacheHitsAtStart) +
                          " cacheMissesDelta=" + (_service.CachedTileMisses - _cacheMissesAtStart) +
                          " loadedFromCache=" + FirstLoadedFromCache());
        Report.AppendLine("logErrors=" + errors + (errors > 0 ? " [" + string.Join(" | ", ErrorLines) + "]" : ""));
        if (!_opRunningAtStart || !_pendingInRetiring) Finish("FAIL", "steps 1-2 did not observe the in-flight cancellation");
        else if (!_opsDoneAtRetire || !_dataNullAtRetire) Finish("FAIL", "step 3 did not observe destroy-after-done");
        else if (!_tileRegistered) Finish("FAIL", "the re-queued bake never registered the tile");
        else if (_trianglesInTile <= 0) Finish("FAIL", "the re-queued tile has no NavMesh triangles inside its rect");
        else if (!_sampleHit) Finish("FAIL", "NavMesh.SamplePosition did not hit on the re-queued tile");
        else if (errors > 0) Finish("FAIL", "an error or exception was logged during the pass");
        else if (cacheChanged) Finish("FAIL", "the tile cache changed during the pass");
        else Finish("PASS", "in-flight cancel parked the data, the drain destroyed it only after every operation was done, and the re-queued bake registered the tile with triangles and a SamplePosition hit; no cache write and no error log");
    }
    private static void Finish(string status, string reason)
    {
        RestoreCacheGate();
        if (_finished) return;
        _finished = true;
        _armed = false;
        _step = Step.Finished;
        EditorApplication.update -= OnUpdate;
        if (_logHooked)
        {
            Application.logMessageReceived -= OnLog;
            _logHooked = false;
        }
        Report.AppendLine("status=" + status);
        Report.AppendLine("cacheGateAtFinish=" + (FieldValue("useBakedNavMeshCache")) + " flipped=" + _cacheGateFlipped);
        Report.AppendLine("reason=" + reason);
        Report.AppendLine("RESULT=" + (status == "FAIL" ? "FAIL: " + reason : status));
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath()) ?? "artifacts/navmesh-fix");
            File.WriteAllText(OutputPath(), Report.ToString());
        } catch (Exception exception)
        { UnityEngine.Debug.LogWarning("[C10BakeCancelProbe] could not write '" + OutputPath() + "': " + exception.GetType().Name + ": " + exception.Message); }
    }
    private static object Call(string method, params object[] args)
    {
        var info = typeof(StreamingNavMeshTileService).GetMethod(method, Private);
        if (info == null) throw new MissingMethodException("StreamingNavMeshTileService." + method);
        return info.Invoke(_service, args);
    }
    private static object FieldValue(string name)
    {
        var field = typeof(StreamingNavMeshTileService).GetField(name, Private);
        return field != null ? field.GetValue(_service) : "missing:" + name;
    }
    private static bool CacheGate() => FieldValue("useBakedNavMeshCache") is bool value && value;
    private static void SetCacheGate(bool value)
    {
        var field = typeof(StreamingNavMeshTileService).GetField("useBakedNavMeshCache", Private);
        if (field == null) throw new MissingFieldException("StreamingNavMeshTileService.useBakedNavMeshCache");
        field.SetValue(_service, value);
    }
    private static void RestoreCacheGate()
    {
        if (!_cacheGateFlipped) return;
        if (_service == null) { _cacheGateFlipped = false; return; }
        try { SetCacheGate(_cacheGateBefore); _cacheGateFlipped = false; }
        catch (Exception exception)
        { UnityEngine.Debug.LogWarning("[C10BakeCancelProbe] could not restore useBakedNavMeshCache: " + exception.GetType().Name); }
    }
    private static object PendingOf(WorldTileCoord coord)
    {
        var map = FieldValue("_pendingAsyncTileBakes") as IDictionary;
        return map != null && map.Contains(coord) ? map[coord] : null;
    }
    private static IList RetiringList() => FieldValue("_retiringAsyncTileBakes") as IList;
    private static IDictionary TilesMap() => FieldValue("_tiles") as IDictionary;
    private static IList Operations(object pending)
    {
        if (pending == null) return Array.Empty<AsyncOperation>();
        return Field(pending, "Operations") as IList ?? Array.Empty<AsyncOperation>();
    }
    private static object Field(object target, string name) => target.GetType().GetField(name, Private)?.GetValue(target);
    private static UnityEngine.Object FirstData(object pending)
    {
        var entry = Field(pending, "Entry");
        var datas = entry != null ? Field(entry, "Datas") as IList : null;
        return datas != null && datas.Count > 0 ? datas[0] as UnityEngine.Object : null;
    }
    private static bool FirstLoadedFromCache()
    {
        var tiles = TilesMap();
        var entry = tiles != null && tiles.Contains(_tile.Coord) ? tiles[_tile.Coord] : null;
        var list = entry != null ? Field(entry, "LoadedFromCache") as IList : null;
        return list != null && list.Count > 0 && list[0] is bool loaded && loaded;
    }
    private static bool AnyOperationRunning(object pending)
    {
        var ops = Operations(pending);
        for (var i = 0; i < ops.Count; i++)
            if (ops[i] is AsyncOperation op && !op.isDone) return true;
        return false;
    }
    private static bool AllOperationsDone(IList ops)
    {
        for (var i = 0; i < ops.Count; i++)
            if (ops[i] is AsyncOperation op && !op.isDone) return false;
        return true;
    }
    private static int IndexOf(IList list, object item)
    {
        if (list == null) return -1;
        for (var i = 0; i < list.Count; i++)
            if (ReferenceEquals(list[i], item)) return i;
        return -1;
    }
    private static StreamingNavMeshTileService FindDrivingService()
    {
        var services = UnityEngine.Object.FindObjectsByType<StreamingNavMeshTileService>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (var i = 0; i < services.Length; i++)
            if (services[i] != null && services[i].IsDrivingRuntimeNavMesh) return services[i];
        return null;
    }
    private static Vector3 PlayerPosition(out string source)
    {
        var manager = UnitManager.Instance;
        if (manager != null)
        {
            var units = manager.GetUnitsByRole(UnitRole.Player, PlayerBuffer);
            if (units != null && units.Count > 0 && units[0] != null)
            {
                source = "UnitManager player";
                return units[0].transform.position;
            }
        }
        var camera = Camera.main;
        source = camera != null ? "Camera.main" : "world origin";
        return camera != null ? camera.transform.position : Vector3.zero;
    }
    private static bool TryPickCandidates(Vector3 player, out string note)
    {
        Candidates.Clear();
        note = "no stream";
        var stream = typeof(StreamingNavMeshTileService)
            .GetField("worldTileStream", Private)?.GetValue(_service) as WorldTileStreamSource;
        if (stream == null) { WriteRefusal(note); return false; }
        var tiles = new List<WorldTileInfo>(64);
        stream.CopyTilesAtOrAbove(WorldTileState.ContentReady, tiles);
        if (tiles.Count == 0) stream.CopyTilesAtOrAbove(WorldTileState.TerrainReady, tiles);
        var terrainNull = 0; var terrainDataNull = 0; var inactive = 0;
        var skippedPlayer = 0; var skippedPending = 0; var skippedNoCache = 0;
        for (var i = 0; i < tiles.Count; i++)
        {
            var tile = tiles[i];
            if (tile.Terrain == null) { terrainNull++; continue; }
            if (tile.Terrain.terrainData == null) { terrainDataNull++; continue; }
            if (!tile.Terrain.gameObject.activeInHierarchy) { inactive++; continue; }
            if (tile.WorldRectXZ.Contains(new Vector2(player.x, player.z))) { skippedPlayer++; continue; }
            if (PendingOf(tile.Coord) != null) { skippedPending++; continue; }
            if (!HasShippedCache(tile)) { skippedNoCache++; continue; }
            Candidates.Add(tile);
        }
        if (Candidates.Count == 0)
        {
            note = "no safe candidate (streamTiles=" + tiles.Count + " terrainNull=" + terrainNull + " terrainDataNull=" + terrainDataNull + " inactive=" + inactive + " underPlayer=" + skippedPlayer +
                   " pending=" + skippedPending + " noCache=" + skippedNoCache + ")";
            WriteRefusal(note);
            return false;
        }
        Candidates.Sort((a, b) => DistanceXz(a.WorldRectXZ, player).CompareTo(DistanceXz(b.WorldRectXZ, player)));
        if (Candidates.Count > MaxCandidateScan) Candidates.RemoveRange(MaxCandidateScan, Candidates.Count - MaxCandidateScan);
        note = "streamTiles=" + tiles.Count + " eligible=" + Candidates.Count + " terrainNull=" + terrainNull + " terrainDataNull=" + terrainDataNull + " inactive=" + inactive +
               " skippedUnderPlayer=" + skippedPlayer + " skippedPending=" + skippedPending + " skippedNoCache=" + skippedNoCache + " nearest=(" + Candidates[0].Coord.X + "," + Candidates[0].Coord.Z + ")";
        return true;
    }
    private static void WriteRefusal(string note)
    {
        var text = new StringBuilder(512);
        text.AppendLine("probe=c10 bake-cancel (play mode)");
        text.AppendLine("utc=" + DateTime.UtcNow.ToString("o", Inv));
        text.AppendLine("frame=" + Time.frameCount + " scene=" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
        text.AppendLine("refusal=" + note);
        text.AppendLine("RESULT=FAIL: " + note);
        try { Directory.CreateDirectory(Path.GetDirectoryName(OutputPath()) ?? "artifacts/navmesh-fix"); File.WriteAllText(OutputPath(), text.ToString()); }
        catch (Exception exception)
        { UnityEngine.Debug.LogWarning("[C10BakeCancelProbe] could not write '" + OutputPath() + "': " + exception.GetType().Name + ": " + exception.Message); }
    }
    private static bool HasShippedCache(WorldTileInfo tile)
    {
        try
        {
            var path = Call("BuildNavMeshCacheResourcePath", tile.Coord, _service.PrimaryAgentTypeId) as string;
            if (string.IsNullOrEmpty(path)) return false;
            var data = Resources.Load<NavMeshData>(path);
            if (data == null) return false;
            var expected = (Bounds)Call("BuildTileBounds", tile.Terrain, tile.WorldRectXZ);
            var cached = data.sourceBounds;
            return Mathf.Abs(cached.center.x - expected.center.x) <= 1f && Mathf.Abs(cached.center.y - expected.center.y) <= 1f &&
                   Mathf.Abs(cached.center.z - expected.center.z) <= 1f && Mathf.Abs(cached.size.x - expected.size.x) <= 1f &&
                   Mathf.Abs(cached.size.z - expected.size.z) <= 1f;
        }
        catch (Exception) { return false; }
    }
    private static float DistanceXz(Rect rect, Vector3 point)
    {
        var dx = rect.x + rect.width * 0.5f - point.x;
        var dz = rect.y + rect.height * 0.5f - point.z;
        return dx * dx + dz * dz;
    }
    private static void CountTrianglesInTile()
    {
        _trianglesInTile = 0;
        var triangulation = NavMesh.CalculateTriangulation();
        var indices = triangulation.indices;
        var vertices = triangulation.vertices;
        if (indices == null || vertices == null || indices.Length < 3) return;
        var rect = _tile.WorldRectXZ;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = vertices[indices[i]];
            var b = vertices[indices[i + 1]];
            var c = vertices[indices[i + 2]];
            var x = (a.x + b.x + c.x) / 3f;
            var z = (a.z + b.z + c.z) / 3f;
            if (x < rect.xMin || x >= rect.xMax || z < rect.yMin || z >= rect.yMax) continue;
            _trianglesInTile++;
        }
    }
    private static void TrySampleOnTile()
    {
        _sampleHit = false;
        _samplePosition = default;
        _sampleDistance = -1f;
        var filter = new NavMeshQueryFilter { agentTypeID = _service.PrimaryAgentTypeId, areaMask = NavMesh.AllAreas };
        var rect = _tile.WorldRectXZ;
        var terrain = _tile.Terrain;
        var points = new[] { 0.5f, 0.5f, 0.3f, 0.5f, 0.7f, 0.3f, 0.7f, 0.7f, 0.3f, 0.7f, 0.5f, 0.8f, 0.2f, 0.2f };
        for (var i = 0; i + 1 < points.Length; i += 2)
        {
            var x = rect.x + rect.width * points[i];
            var z = rect.y + rect.height * points[i + 1];
            var y = terrain.transform.position.y + terrain.SampleHeight(new Vector3(x, 0f, z)) + 2f;
            var query = new Vector3(x, y, z);
            if (!NavMesh.SamplePosition(query, out var hit, SampleRadiusMeters, filter)) continue;
            var tol = TileToleranceMeters;
            if (hit.position.x < rect.xMin - tol || hit.position.x > rect.xMax + tol) continue;
            if (hit.position.z < rect.yMin - tol || hit.position.z > rect.yMax + tol) continue;
            _sampleHit = true;
            _samplePosition = hit.position;
            _sampleDistance = Vector3.Distance(query, hit.position);
            return;
        }
    }
    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (ErrorLines.Count >= MaxLoggedErrors) return;
        ErrorLines.Add(type + ": " + OneLine(condition, 160));
    }
    private static string ProjectRoot() => Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
    private static string CacheRoot() =>
        Path.Combine(ProjectRoot(), "Assets", TileCacheFolder.Replace('/', Path.DirectorySeparatorChar));
    private static string LibraryCacheRoot() => Path.Combine(ProjectRoot(), "Library", "ZomberaNavMeshTileCache");
    private static string Fingerprint(string folder)
    {
        if (!Directory.Exists(folder)) return "absent";
        try
        {
            var files = Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly);
            long bytes = 0;
            long newest = 0;
            for (var i = 0; i < files.Length; i++)
            {
                var info = new FileInfo(files[i]);
                if (!info.Exists) continue;
                bytes += info.Length;
                if (info.LastWriteTimeUtc.Ticks > newest) newest = info.LastWriteTimeUtc.Ticks;
            }
            return "files=" + files.Length + " bytes=" + bytes + " newestWriteUtc=" + newest;
        } catch (Exception exception) { return "error:" + exception.GetType().Name; }
    }
    private static string V(Vector3 value) =>
        "(" + value.x.ToString("F1", Inv) + "," + value.y.ToString("F1", Inv) + "," + value.z.ToString("F1", Inv) + ")";
    private static string OneLine(string text, int max)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var line = text.Replace('\r', ' ').Replace('\n', ' ');
        return line.Length <= max ? line : line.Substring(0, max);
    }
    private static string OutputPath() => Path.Combine(ProjectRoot(), "artifacts", "navmesh-fix", OutputFile);
}
#endif
