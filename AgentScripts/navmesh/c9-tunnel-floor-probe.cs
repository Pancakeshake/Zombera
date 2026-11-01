#if UNITY_EDITOR
// c9-tunnel-floor-probe.cs — the ONE Unity-only read left by the tunnel-floors slot.
//
// QUESTION. With the tunnel-floor patch applied, does a bake in a session that did NOT run the world build keep
// the tunnel floors? Offline facts this probe measures in the live session: TunnelRuntimeRegistry.FloorCount at
// join, how many registered floors overlap tile (9,8), the tile's NavMesh triangle count and a tunnel-interior
// NavMesh.SamplePosition result, before and after one runtime region rebake of that tile.
//
// WHY TILE (9,8). Read from the saved World.unity offline: the 7 TunnelNavFloor markers sit on 7 Bore objects
// under [SYSTEMS]/WorldBuilder/MountainTunnels/Tunnel_R*. One of them (stable 9438644276401158027) is stretched
// 854 m from its entry at (9007, 58.8, 8392) down to (8159, 34.3, 8288) - the only floor whose world AABB crosses
// tile (9,8), and the case the breach proof's region rebake ran on. Its Kit socket puts the entry 14 local units
// behind the Bore transform (Socket_Start at local z=-14, Socket_End at z=-4, scaleZ = length/10), which is how
// this probe derives a point inside the bore rather than hard-coding one.
//
// ENTRY POINTS (call from `unity command eval` while the world session is in Playing; no job is queued here):
//   C9TunnelFloorProbe.Begin()   arms one measurement pass -> artifacts/navmesh-fix/c9-tunnel-floor-probe.txt
//   C9TunnelFloorProbe.Status()  "armed|finished|idle" + the last written file
//
// WHAT DECIDES PASS. The per-tile TRIANGLE COUNT is the discriminator: tile (8,8)'s bake is padded 16 m past
// x=9000, so its data can still carry a few metres of this floor and a bare SamplePosition can succeed even
// after (9,8) loses its own copy. `sampleKept` is therefore reported as support, not as the proof.
//
// WHAT IT DOES NOT DO. No EditorJobQueue booking, no AssetDatabase/EditorSceneManager save API, no tile cache
// write, no scene edit. The only mutation is the production RequestRegionRebake over the patch that contains the
// tunnel floor - the same call the wall-breach path makes, whose asset-backed tiles are updated on an
// Object.Instantiate copy (StreamingNavMeshTileService.RegionRebake.cs) so no cached asset is touched.
//
// BUDGET. One request, one completion, 120 s deadline; every step is a single bounded loop (<= 10 markers,
// <= one tile's indices). On a deadline the pass writes what it has and reports BUDGET rather than waiting.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.NavMeshRegions;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

public static class C9TunnelFloorProbe
{
    private const string OutputFile = "c9-tunnel-floor-probe.txt";
    private const int TileX = 9;
    private const int TileZ = 8;
    private const float SampleRadiusMeters = 4f;
    private const float TileSizeMeters = 1000f;
    private const float SocketStartLocalZ = -14f;
    private const float AuthoredBoreLengthMeters = 10f;
    private const double BudgetSeconds = 120d;

    private static readonly StringBuilder Report = new(4096);
    private static readonly List<MeshCollider> FloorBuffer = new(16);
    private static readonly BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static StreamingNavMeshTileService _service;
    private static WorldTileCoord _coord;
    private static Rect _tileRect;
    private static Vector3 _tunnelSample;
    private static bool _tunnelSampleResolved;

    private static int _floorCountBefore;
    private static int _sceneMarkers;
    private static int _floorsOnTile;
    private static int _trisTotalBefore;
    private static int _trisInTileBefore;
    private static bool _sampleHitBefore;
    private static Vector3 _samplePositionBefore;

    private static int _requestId = -1;
    private static DateTime _deadlineUtc;
    private static bool _armed;
    private static bool _finished;

    /// <summary>Arms the one measurement pass. Returns the immediate state, or a refusal reason.</summary>
    public static string Begin()
    {
        if (_armed) return "REFUSED: a pass is already armed (C9TunnelFloorProbe.Status())";
        if (!Application.isPlaying) return "REFUSED: enter play mode, join the world, then call Begin()";

        _service = FindDrivingService();
        if (_service == null) return "REFUSED: no StreamingNavMeshTileService is driving the runtime NavMesh";

        _coord = new WorldTileCoord(TileX, TileZ);
        if (!TryResolveTileRect(out _tileRect, out var rectNote))
            return "REFUSED: tile (" + TileX + "," + TileZ + ") rect unavailable: " + rectNote;

        _finished = false;
        _armed = true;
        _requestId = -1;
        Report.Clear();
        _floorCountBefore = TunnelRuntimeRegistry.FloorCount;
        _sceneMarkers = UnityEngine.Object.FindObjectsByType<TunnelNavFloor>(
            FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
        _floorsOnTile = CountRegisteredFloorsOnTile();
        CountTriangles(out _trisTotalBefore, out _trisInTileBefore);
        _sampleHitBefore = TrySampleTunnel(out _samplePositionBefore);

        if (!_tunnelSampleResolved)
        {
            Finish("no-tunnel-sample", "no TunnelNavFloor marker has a point inside tile (" + TileX + "," + TileZ + ")");
            return "REFUSED: no bore point lands inside tile (" + TileX + "," + TileZ + ")";
        }

        var patch = new Bounds(_tunnelSample, new Vector3(8f, 60f, 8f));
        _requestId = _service.RequestRegionRebake(patch, NavMeshRegionReason.Structure);
        if (_requestId < 0)
        {
            Finish("request-refused", "RequestRegionRebake returned -1");
            return "REFUSED: RequestRegionRebake returned -1 (see the service's region-refusal log)";
        }

        _service.RegionRebakeCompleted += OnRegionCompleted;
        EditorApplication.update += OnUpdate;
        _deadlineUtc = DateTime.UtcNow.AddSeconds(BudgetSeconds);

        return "ARMED requestId=" + _requestId +
               " tile=(" + TileX + "," + TileZ + ")" +
               " floorCount=" + _floorCountBefore +
               " floorsOnTile=" + _floorsOnTile +
               " sample=" + Format(_tunnelSample) +
               " trisInTile=" + _trisInTileBefore;
    }

    /// <summary>"armed", "finished" or "idle", plus the last written file.</summary>
    public static string Status()
    {
        var state = _finished ? "finished" : _armed ? "armed" : "idle";
        return state + " requestId=" + _requestId +
               " output=" + OutputPath() +
               (File.Exists(OutputPath()) ? " exists" : " missing");
    }

    // ------------------------------------------------------------------ completion

    private static void OnRegionCompleted(NavMeshRegionResult result)
    {
        if (!_armed || result.RequestId != _requestId) return;

        // One merged request can raise one result per region; wait for the whole request to settle.
        if (_service != null && _service.IsRegionRebakePending(_requestId)) return;

        CaptureAfter();
        Finish("completed", result.Status + " elapsedMs=" + result.ElapsedMs.ToString("F1", CultureInfo.InvariantCulture));
    }

    private static void OnUpdate()
    {
        if (!_armed || _finished) return;
        if (DateTime.UtcNow < _deadlineUtc) return;

        CaptureAfter();
        Finish("timeout", "no completion within " + BudgetSeconds.ToString(CultureInfo.InvariantCulture) + " s");
    }

    private static void CaptureAfter()
    {
        CountTriangles(out var totalAfter, out var inTileAfter);
        var sampleHitAfter = TrySampleTunnel(out var sampleAfter);

        Report.AppendLine("floorCountAfter=" + TunnelRuntimeRegistry.FloorCount);
        Report.AppendLine("trisTotalAfter=" + totalAfter);
        Report.AppendLine("trisInTileAfter=" + inTileAfter);
        Report.AppendLine("sampleAfter=hit:" + sampleHitAfter + " position:" + Format(sampleAfter));
        Report.AppendLine("trianglesKept=" + (inTileAfter >= _trisInTileBefore));
        Report.AppendLine("sampleKept=" + sampleHitAfter);
        Report.AppendLine("trisDelta=" + (inTileAfter - _trisInTileBefore));
    }

    private static void Finish(string status, string detail)
    {
        if (_finished) return;
        _finished = true;
        _armed = false;

        if (_service != null) _service.RegionRebakeCompleted -= OnRegionCompleted;
        EditorApplication.update -= OnUpdate;

        if (Report.Length == 0)
        {
            Report.AppendLine("job=navmesh c9 tunnel-floor probe");
            Report.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
            Report.AppendLine("tile=" + TileX + "," + TileZ);
            Report.AppendLine("tileRect=" + Format(_tileRect));
            Report.AppendLine("sceneMarkers=" + _sceneMarkers);
            Report.AppendLine("floorCountBefore=" + _floorCountBefore);
            Report.AppendLine("floorsOnTile=" + _floorsOnTile);
            Report.AppendLine("trisTotalBefore=" + _trisTotalBefore);
            Report.AppendLine("trisInTileBefore=" + _trisInTileBefore);
            Report.AppendLine("sampleBefore=hit:" + _sampleHitBefore + " position:" + Format(_samplePositionBefore));
            Report.AppendLine("tunnelSample=" + Format(_tunnelSample));
            Report.AppendLine("requestId=" + _requestId);
        }

        Report.AppendLine("status=" + status);
        Report.AppendLine("detail=" + detail);

        var pass = _requestId >= 0
                   && _floorCountBefore > 0
                   && _floorsOnTile > 0
                   && Report.ToString().Contains("trianglesKept=True")
                   && Report.ToString().Contains("sampleKept=True");
        Report.AppendLine("RESULT=" + (status == "timeout" ? "BUDGET" : pass ? "PASS" : "FAIL"));
        Report.AppendLine("reason=" + BuildReason(status, pass));

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(OutputPath()) ?? "artifacts/navmesh-fix");
            File.WriteAllText(OutputPath(), Report.ToString());
        }
        catch (Exception exception)
        {
            Debug.LogWarning("[C9TunnelFloorProbe] could not write '" + OutputPath() + "': " +
                             exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static string BuildReason(string status, bool pass)
    {
        if (status == "timeout") return "the region request did not complete inside the budget";
        if (_floorCountBefore <= 0)
            return "FloorCount was 0 at join although the scene holds " + _sceneMarkers + " TunnelNavFloor marker(s)";
        if (_floorsOnTile <= 0)
            return "no registered floor overlaps tile (" + TileX + "," + TileZ + ")";
        if (!pass) return "the rebake changed the tile's triangle count or lost the tunnel SamplePosition";
        return "FloorCount held, the tile kept its floor triangles and the tunnel point stayed on the NavMesh";
    }

    // ------------------------------------------------------------------ reads

    private static StreamingNavMeshTileService FindDrivingService()
    {
        var services = UnityEngine.Object.FindObjectsByType<StreamingNavMeshTileService>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (var i = 0; i < services.Length; i++)
            if (services[i] != null && services[i].IsDrivingRuntimeNavMesh) return services[i];
        return null;
    }

    /// <summary>The tile's world XZ rect from the service's own stream, not a hard-coded 1 km assumption.</summary>
    private static bool TryResolveTileRect(out Rect rect, out string note)
    {
        rect = new Rect(TileX * TileSizeMeters, TileZ * TileSizeMeters, TileSizeMeters, TileSizeMeters);
        note = "fallback " + TileSizeMeters + " m grid from the tile coord";

        var field = typeof(StreamingNavMeshTileService).GetField("worldTileStream", PrivateInstance);
        if (field == null) return true;

        if (!(field.GetValue(_service) is WorldTileStreamSource stream) || !stream.TryGetTile(_coord, out var tile))
            return true;

        rect = tile.WorldRectXZ;
        note = "stream rect";
        return true;
    }

    private static int CountRegisteredFloorsOnTile()
    {
        FloorBuffer.Clear();
        var bounds = new Bounds(
            new Vector3(_tileRect.center.x, 0f, _tileRect.center.y),
            new Vector3(_tileRect.width, 4000f, _tileRect.height));
        TunnelRuntimeRegistry.CollectFloorsIntersecting(bounds, FloorBuffer);
        return FloorBuffer.Count;
    }

    /// <summary>Total triangles, and those whose centroid falls inside the tile's nominal XZ rect.</summary>
    private static void CountTriangles(out int total, out int inTile)
    {
        total = 0;
        inTile = 0;
        var triangulation = NavMesh.CalculateTriangulation();
        var indices = triangulation.indices;
        if (indices == null || indices.Length < 3) return;

        total = indices.Length / 3;
        var vertices = triangulation.vertices;
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = vertices[indices[i]];
            var b = vertices[indices[i + 1]];
            var c = vertices[indices[i + 2]];
            var x = (a.x + b.x + c.x) / 3f;
            var z = (a.z + b.z + c.z) / 3f;
            if (x < _tileRect.xMin || x >= _tileRect.xMax) continue;
            if (z < _tileRect.yMin || z >= _tileRect.yMax) continue;
            inTile++;
        }
    }

    /// <summary>
    ///     Samples the NavMesh at the bore point and resolves that point from the scene's markers on first use.
    /// </summary>
    private static bool TrySampleTunnel(out Vector3 position)
    {
        position = default;
        if (!_tunnelSampleResolved)
        {
            _tunnelSampleResolved = TryResolveTunnelSample(out _tunnelSample);
            if (!_tunnelSampleResolved) return false;
        }

        var filter = new NavMeshQueryFilter
        {
            agentTypeID = _service.PrimaryAgentTypeId,
            areaMask = NavMesh.AllAreas
        };
        if (!NavMesh.SamplePosition(_tunnelSample, out var hit, SampleRadiusMeters, filter)) return false;
        position = hit.position;
        return true;
    }

    /// <summary>
    ///     The first point of any scene bore that lies inside the tile, derived from the Kit socket convention
    ///     (Socket_Start at local z=-14 of a 10 m authored module, stretched on local Z).
    /// </summary>
    private static bool TryResolveTunnelSample(out Vector3 point)
    {
        point = default;
        var markers = UnityEngine.Object.FindObjectsByType<TunnelNavFloor>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        for (var m = 0; m < markers.Length; m++)
        {
            var marker = markers[m];
            if (marker == null) continue;

            var bore = marker.transform;
            var scaleZ = bore.lossyScale.z;
            if (scaleZ <= 0.01f) continue;

            var entry = bore.position + bore.forward * (SocketStartLocalZ * scaleZ);
            var length = AuthoredBoreLengthMeters * scaleZ;
            for (var distance = 1f; distance < length; distance += 1f)
            {
                var candidate = entry + bore.forward * distance;
                if (candidate.x < _tileRect.xMin || candidate.x >= _tileRect.xMax) continue;
                if (candidate.z < _tileRect.yMin || candidate.z >= _tileRect.yMax) continue;
                point = candidate;
                return true;
            }
        }

        return false;
    }

    // ------------------------------------------------------------------ formatting

    private static string Format(Vector3 value) =>
        "(" + value.x.ToString("F1", CultureInfo.InvariantCulture) + "," +
        value.y.ToString("F1", CultureInfo.InvariantCulture) + "," +
        value.z.ToString("F1", CultureInfo.InvariantCulture) + ")";

    private static string Format(Rect rect) =>
        "x[" + rect.xMin.ToString("F1", CultureInfo.InvariantCulture) + "," +
        rect.xMax.ToString("F1", CultureInfo.InvariantCulture) + "] z[" +
        rect.yMin.ToString("F1", CultureInfo.InvariantCulture) + "," +
        rect.yMax.ToString("F1", CultureInfo.InvariantCulture) + "]";

    private static string OutputPath()
    {
        var root = Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;
        return Path.Combine(root, "artifacts", "navmesh-fix", OutputFile);
    }
}
#endif
