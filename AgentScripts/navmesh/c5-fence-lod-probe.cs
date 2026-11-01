#if UNITY_EDITOR
// c5-fence-lod-probe.cs — NavMesh c5b slot, PLAY MODE: prove the blocker registry is blind to the fence LOD switch.
//
// Run AFTER PlayTestHarness.ArmDeepCapture() (a world session is streaming and the player unit exists):
//   step 1  C5FenceLodProbe.Start()   (or .QueueStart() to run it as an EditorJobQueue job)
//   step 2  wait for the rebake, then C5FenceLodProbe.Read()
// Output: artifacts/navmesh-fix/c5-fence-lod.txt
//
// WHAT IT DOES:
//   1. finds a catalog tile more than 130 m from the player that contains fence groups the manager currently has
//      FAR (FenceProxyManager.DescribePass() reports groupsFar / collidersDisabled > 0);
//   2. counts that tile's blocker sources through the service's OWN source path (private BuildNavMeshSources via
//      reflection) while the fences are LOD-disabled;
//   3. forces every fence group NEAR and counts again. The two counts MUST be equal: FenceProxyGroup.SetFar only
//      flips collider.enabled, and the registry includes a collider disabled that way. Before c5b the far count was
//      lower, because Physics.OverlapBoxNonAlloc cannot see a disabled collider;
//   4. requests RequestRegionRebake on that tile with NOTHING moved, and records the completion status and the
//      service's LastBlockerSourceCount from inside the RegionRebakeCompleted handler.
//
// It leaves the groups NEAR (the near state is the canonical one for a rebake of unchanged geometry) and moves
// nothing else. No scene is saved.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Editor;
using Zombera.NavMeshRegions;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

public static class C5FenceLodProbe
{
    private const float FarDistanceMeters = 130f;

    private static readonly StringBuilder Details = new();
    private static readonly List<WorldTileInfo> TileBuffer = new(256);
    private static readonly List<Unit> PlayerBuffer = new(4);

    private static StreamingNavMeshTileService _service;
    private static FenceProxyManager _manager;
    private static int _requestId = -1;
    private static bool _subscribed;

    private static string OutputPath =>
        Path.Combine(Directory.GetParent(Application.dataPath).FullName,
            "artifacts", "navmesh-fix", "c5-fence-lod.txt");

    public static string QueueStart()
    {
        if (EditorJobQueue.TryBegin("navmesh c5b: fence LOD probe (start)", Start, out var error))
            return "QUEUED 'navmesh c5b: fence LOD probe (start)' -> " + EditorJobQueue.StatusPath;
        return "REFUSED: " + error;
    }

    public static string QueueRead()
    {
        if (EditorJobQueue.TryBegin("navmesh c5b: fence LOD probe (read)", Read, out var error))
            return "QUEUED 'navmesh c5b: fence LOD probe (read)' -> " + EditorJobQueue.StatusPath;
        return "REFUSED: " + error;
    }

    /// <summary>Step 1: measure far vs near, then request the unchanged-geometry rebake.</summary>
    public static EditorJobResult Start()
    {
        Details.Clear();
        Details.AppendLine("job=navmesh c5b fence LOD probe");
        Details.AppendLine("phase=start");
        Details.AppendLine("isPlaying=" + Application.isPlaying);

        if (!Application.isPlaying) return Finish(false, "not in play mode");

        _service = FindDrivingService();
        if (_service == null) return Finish(false, "no StreamingNavMeshTileService is driving the runtime NavMesh");

        var manager = UnityEngine.Object.FindFirstObjectByType<FenceProxyManager>(FindObjectsInactive.Include);
        if (manager == null) return Finish(false, "no FenceProxyManager in the scene");
        _manager = manager;

        var catalog = FindCatalog();
        if (catalog == null) return Finish(false, "no WorldTileCatalog in the scene");

        var player = ResolvePlayerPosition(out var playerNote);
        Details.AppendLine("player=" + FormatVector(player) + " (" + playerNote + ")");
        Details.AppendLine("fenceDescribeBefore=" + manager.DescribePass());

        var groups = ReadFenceGroups(manager);
        Details.AppendLine("fenceGroups=" + groups.Count + " farGroups=" + CountFar(groups));

        if (!catalog.TryGetWorldBoundsXZ(out var fullMapRect, requireAllocatedTerrain: true))
            return Finish(false, "catalog has no allocated-terrain world bounds");

        if (!TryPickFarTile(catalog, fullMapRect, groups, player, out var tile, out var farGroupsInTile))
            return Finish(false, "no catalog tile >" + FarDistanceMeters +
                                " m from the player holds a far fence group (farGroups=" + CountFar(groups) + ")");

        Details.AppendLine("tile=" + tile.Coord + " rect=" + FormatRect(tile.WorldRectXZ));
        Details.AppendLine("farGroupsInTile=" + farGroupsInTile);
        Details.AppendLine("distanceToTileMeters=" + DistanceToRectXZ(player, tile.WorldRectXZ)
            .ToString("F1", System.Globalization.CultureInfo.InvariantCulture));

        var coordinates = new object[] { tile.Terrain, BuildPaddedBakeBounds(tile), tile.Coord };
        var sourceMethod = ResolveBuildNavMeshSources();
        if (sourceMethod == null) return Finish(false, "BuildNavMeshSources(Terrain,Bounds,WorldTileCoord) not found");

        var registryColliders = _service.BlockerRegistryColliderCount;
        Details.AppendLine("registryColliders=" + registryColliders);

        var farCount = CountBlockerSources(sourceMethod, coordinates, out var farTotalSources);
        Details.AppendLine("farState=" + manager.DescribePass());
        Details.AppendLine("farBlockerSourceCount=" + farCount + " farTotalSources=" + farTotalSources);

        ForceAllGroupsNear(groups);
        Details.AppendLine("nearState=" + manager.DescribePass());

        var nearCount = CountBlockerSources(sourceMethod, coordinates, out var nearTotalSources);
        Details.AppendLine("nearBlockerSourceCount=" + nearCount + " nearTotalSources=" + nearTotalSources);
        Details.AppendLine("countsEqual=" + (farCount == nearCount));
        Details.AppendLine("lodDisabledAfterForcingNear=" + ReadLodDisabled(manager));

        if (farCount != nearCount)
        {
            return Finish(false, "registry parity FAILED: farBlockerSourceCount=" + farCount +
                                " nearBlockerSourceCount=" + nearCount);
        }

        SubscribeOnce();
        var requestBounds = RequestBoundsInsideTile(tile);
        _requestId = _service.RequestRegionRebake(requestBounds, NavMeshRegionReason.Other);
        Details.AppendLine("requestId=" + _requestId + " requestBounds=" +
                           FormatBounds(requestBounds));
        if (_requestId < 0) return Finish(false, "RequestRegionRebake was refused");

        WriteDetails();
        return EditorJobResult.Success(Details.ToString());
    }

    /// <summary>Step 2: report the completion line the handler appended, if it has arrived.</summary>
    public static EditorJobResult Read()
    {
        if (!File.Exists(OutputPath)) return EditorJobResult.Failure("no probe output file", "run Start first");

        Details.Clear();
        Details.AppendLine("job=navmesh c5b fence LOD probe");
        Details.AppendLine("phase=read");
        Details.AppendLine("requestId=" + _requestId);

        var text = File.ReadAllText(OutputPath);
        Details.AppendLine("completionRecorded=" + text.Contains("completed|"));
        Details.AppendLine("output=" + text);

        WriteDetails();
        return text.Contains("completed|")
            ? EditorJobResult.Success(Details.ToString())
            : EditorJobResult.Failure("rebake has not completed yet", Details.ToString());
    }

    /// <summary>
    ///     Subscribes ONE handler that appends the completion line and the service's blocker count at that moment.
    ///     The service's LastBlockerSourceCount is per-collection, so reading it here is the only honest way to
    ///     report what the rebake itself collected.
    /// </summary>
    private static void SubscribeOnce()
    {
        if (_subscribed) return;
        _subscribed = true;

        _service.RegionRebakeCompleted += result =>
        {
            var line = "completed|requestId=" + result.RequestId +
                       "|status=" + result.Status +
                       "|promotedToFullTile=" + result.PromotedToFullTile +
                       "|elapsedMs=" + result.ElapsedMs.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
                       "|failure=" + (result.FailureReason ?? string.Empty) +
                       "|lastBlockerSourceCount=" + _service.LastBlockerSourceCount +
                       "|lastRegistryOnlySourceCount=" + _service.LastRegistryOnlySourceCount +
                       "|lodState=" + (_manager != null ? _manager.DescribePass() : "n/a") +
                       "\n";
            File.AppendAllText(OutputPath, line);
        };
    }

    // ---------------------------------------------------------------- measurement

    private static int CountBlockerSources(MethodInfo method, object[] arguments, out int totalSources)
    {
        var sources = method.Invoke(_service, arguments) as List<UnityEngine.AI.NavMeshBuildSource>;
        totalSources = sources != null ? sources.Count : -1;
        return _service.LastBlockerSourceCount;
    }

    private static MethodInfo ResolveBuildNavMeshSources() =>
        typeof(StreamingNavMeshTileService).GetMethod(
            "BuildNavMeshSources",
            BindingFlags.Instance | BindingFlags.NonPublic,
            null,
            new[] { typeof(Terrain), typeof(Bounds), typeof(WorldTileCoord) },
            null);

    /// <summary>
    ///     The tile whose rect is farther than the far threshold from the player and whose rect holds the most FAR
    ///     fence groups. A far group there means its colliders are LOD-disabled in the live scene right now.
    /// </summary>
    private static bool TryPickFarTile(
        WorldTileCatalog catalog, Rect fullMapRect, IList groups, Vector3 player,
        out WorldTileInfo best, out int farGroupsInTile)
    {
        best = default;
        farGroupsInTile = 0;
        var found = false;
        TileBuffer.Clear();
        catalog.CopyTilesIntersecting(fullMapRect, TileBuffer);

        for (var i = 0; i < TileBuffer.Count; i++)
        {
            var tile = TileBuffer[i];
            if (tile.Terrain == null) continue;
            if (DistanceToRectXZ(player, tile.WorldRectXZ) <= FarDistanceMeters) continue;

            var far = CountFarGroupsOverlapping(groups, tile.WorldRectXZ);
            if (far <= farGroupsInTile) continue;

            best = tile;
            farGroupsInTile = far;
            found = true;
        }

        return found;
    }

    private static int CountFarGroupsOverlapping(IList groups, Rect rect)
    {
        var count = 0;
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            if (group == null || !IsFar(group)) continue;
            if (GroupBoundsXZ(group).Overlaps(rect)) count++;
        }

        return count;
    }

    // ---------------------------------------------------------------- reflection over FenceProxyGroup

    private static IList ReadFenceGroups(FenceProxyManager manager)
    {
        var field = typeof(FenceProxyManager).GetField("_groups", BindingFlags.Instance | BindingFlags.NonPublic);
        return field?.GetValue(manager) as IList ?? new List<object>();
    }

    private static bool IsFar(object group)
    {
        var property = group.GetType().GetProperty("IsFar", BindingFlags.Instance | BindingFlags.Public);
        return property != null && (bool)property.GetValue(group);
    }

    private static Rect GroupBoundsXZ(object group)
    {
        var field = group.GetType().GetField("WorldBounds", BindingFlags.Instance | BindingFlags.Public);
        var bounds = field != null ? (Bounds)field.GetValue(group) : default;
        return Rect.MinMaxRect(
            bounds.min.x, bounds.min.z, bounds.max.x, bounds.max.z);
    }

    private static int CountFar(IList groups)
    {
        var count = 0;
        for (var i = 0; i < groups.Count; i++) if (IsFar(groups[i])) count++;
        return count;
    }

    private static void ForceAllGroupsNear(IList groups)
    {
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            if (group == null) continue;

            // The group type is internal, so its SetFar is resolved from the instance rather than a typeof.
            var setFar = group.GetType().GetMethod("SetFar", BindingFlags.Instance | BindingFlags.Public);
            setFar?.Invoke(group, new object[] { false });
        }
    }

    private static string ReadLodDisabled(FenceProxyManager manager)
    {
        // Internal property on purpose: the probe is another assembly, so reflection is the honest route.
        var property = typeof(FenceProxyManager).GetProperty(
            "LodDisabledColliderCount", BindingFlags.Static | BindingFlags.NonPublic);
        return property != null ? property.GetValue(null).ToString() : manager.DescribePass();
    }

    // ---------------------------------------------------------------- scene lookups

    private static StreamingNavMeshTileService FindDrivingService()
    {
        var services = UnityEngine.Object.FindObjectsByType<StreamingNavMeshTileService>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (var i = 0; i < services.Length; i++)
            if (services[i] != null && services[i].IsDrivingRuntimeNavMesh) return services[i];
        return null;
    }

    private static WorldTileCatalog FindCatalog()
    {
        var backends = UnityEngine.Object.FindObjectsByType<WorldBuilderService>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        WorldTileCatalog best = null;
        for (var i = 0; i < backends.Length; i++)
        {
            var catalog = backends[i] != null ? backends[i].TileCatalog : null;
            if (catalog == null) continue;
            if (best == null || catalog.Count > best.Count) best = catalog;
        }

        return best;
    }

    private static Vector3 ResolvePlayerPosition(out string note)
    {
        if (UnitManager.Instance != null)
        {
            var players = UnitManager.Instance.GetUnitsByRole(UnitRole.Player, PlayerBuffer);
            if (players.Count > 0 && players[0] != null)
            {
                note = "UnitManager player";
                return players[0].transform.position;
            }
        }

        var camera = Camera.main;
        note = camera != null ? "Camera.main fallback" : "world origin fallback";
        return camera != null ? camera.transform.position : Vector3.zero;
    }

    // ---------------------------------------------------------------- geometry helpers

    private static Bounds BuildPaddedBakeBounds(WorldTileInfo tile)
    {
        var profile = MovementGroundingSettings.Active;
        var padding = Mathf.Max(0f, profile.NavMeshTileBoundsPadding);
        var rect = tile.WorldRectXZ;
        var terrainSizeY = tile.Terrain != null && tile.Terrain.terrainData != null
            ? tile.Terrain.terrainData.size.y
            : 0f;
        var terrainY = tile.Terrain != null ? tile.Terrain.transform.position.y : 0f;

        return new Bounds(
            new Vector3(rect.x + rect.width * 0.5f, terrainY + terrainSizeY * 0.5f, rect.y + rect.height * 0.5f),
            new Vector3(rect.width + padding * 2f,
                Mathf.Max(terrainSizeY + 8f, profile.NavMeshVerticalHalfExtent * 2f),
                rect.height + padding * 2f));
    }

    private static Bounds RequestBoundsInsideTile(WorldTileInfo tile)
    {
        var rect = tile.WorldRectXZ;
        var terrainY = tile.Terrain != null ? tile.Terrain.transform.position.y : 0f;
        return new Bounds(
            new Vector3(rect.center.x, terrainY + 5f, rect.center.y),
            new Vector3(1f, 10f, 1f));
    }

    private static float DistanceToRectXZ(Vector3 point, Rect rect)
    {
        var dx = Mathf.Max(Mathf.Max(rect.xMin - point.x, 0f), point.x - rect.xMax);
        var dz = Mathf.Max(Mathf.Max(rect.yMin - point.z, 0f), point.z - rect.yMax);
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    private static string FormatVector(Vector3 value) =>
        "(" + value.x.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "," +
        value.y.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + "," +
        value.z.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + ")";

    private static string FormatRect(Rect value) =>
        "(x=" + value.x.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
        " z=" + value.y.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
        " w=" + value.width.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) +
        " h=" + value.height.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + ")";

    private static string FormatBounds(Bounds value) =>
        "center" + FormatVector(value.center) + " size" + FormatVector(value.size);

    private static void WriteDetails()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath) ?? "artifacts");
        File.WriteAllText(OutputPath, Details.ToString());
    }

    private static EditorJobResult Finish(bool ok, string error)
    {
        Details.AppendLine("ok=" + (ok ? "true" : "false"));
        Details.AppendLine("error=" + (error ?? string.Empty));
        WriteDetails();
        return ok
            ? EditorJobResult.Success(Details.ToString())
            : EditorJobResult.Failure(error ?? "probe failed", Details.ToString());
    }
}
#endif
