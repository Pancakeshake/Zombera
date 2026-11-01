#if UNITY_EDITOR
// c5-parity-probe.cs — NavMesh c5b slot: prove the activation-independent blocker registry makes a POST-BUILD bake
// see the same blockers the world-build pipeline saw.
//
// Entry point: C5ParityProbe.Queue()   (EditorJobQueue; the bake never runs inside a tool call)
// Scene:       opens World_Gen SINGLE inside the job when it is not already active (refuses if any open scene is
//              dirty, so no save prompt can appear); NEVER saves; dirty flags cleared in memory before and after.
// Output:      artifacts/navmesh-fix/c5-parity.txt — the content-off state, the full-map bake report, the two registry
//              tokens, the PER-MISS TILE COORDINATES (one per line, so a miss can be tied to its cache asset), and the
//              layer-7 colliders in the scene that are NOT in the registry.
//
// WHAT IT DOES, in order (NOTHING IS MOVED OR EDITED):
//   1. records the current content activation state from WorldTileContentIndex;
//   2. clears the baked NavMesh (TunnelNavMeshBakeHooks.ClearBakedNavMesh) and rewinds every tile to ContentReady
//      through WorldTileCatalog.TryTransition - the public backend transition API, not a state write;
//   3. calls TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds(fullMapRect, seaLevel) and records the report.
//
// EXPECTED, from c2's measurement in the same state (109 hits / 34 misses): with the registry unioning in the
// blockers that content-off removed, this pass reads fingerprintHits=143 fingerprintMisses=0. registryOnlySources
// should be > 0 here - those are exactly the content-off colliders - while the same number is 0 in an all-active
// pipeline build. This file measures and records; it does not fail the job on an unexpected count, because a count is
// evidence, not an assertion.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

public static class C5ParityProbe
{
    private const string WorldGenScene = "Assets/00_Scenes/01_Test_Dev/World_Gen/World_Gen.unity";

    private static readonly StringBuilder Details = new();
    private static readonly List<WorldTileInfo> TileBuffer = new(256);
    private static readonly List<GameObject> RootBuffer = new(256);

    public static string Queue()
    {
        if (EditorJobQueue.TryBegin("navmesh c5b: blocker registry parity probe", Run, out var error))
            return "QUEUED 'navmesh c5b: blocker registry parity probe' -> " + EditorJobQueue.StatusPath;
        return "REFUSED: " + error;
    }

    private static EditorJobResult Run()
    {
        Details.Clear();
        Details.AppendLine("job=navmesh c5b blocker registry parity probe");
        Details.AppendLine("dirtyClearedBefore=" + SceneDirtiness.ClearForTests("navmesh c5b: before parity probe"));

        var sceneError = EnsureWorldGenActive();
        if (sceneError != null) return Finish(false, sceneError);

        var backend = FindBackend();
        if (backend == null) return Finish(false, "no WorldBuilderService with a non-empty TileCatalog");
        var catalog = backend.TileCatalog;
        if (catalog == null) return Finish(false, "backend has no TileCatalog");

        if (!catalog.TryGetWorldBoundsXZ(out var fullMapRect, requireAllocatedTerrain: true))
            return Finish(false, "catalog has no allocated-terrain world bounds");

        var service = PickServiceForBackend(backend);
        if (service == null) return Finish(false, "no StreamingNavMeshTileService in the backend's scene");

        var index = UnityEngine.Object.FindFirstObjectByType<WorldTileContentIndex>(
            FindObjectsInactive.Include);
        if (index == null) return Finish(false, "no WorldTileContentIndex in the scene");

        var seaLevel = ResolveSeaLevel(backend);
        var profile = MovementGroundingSettings.Active;

        Details.AppendLine("scene=" + SceneManager.GetActiveScene().name);
        Details.AppendLine("catalogTiles=" + catalog.Count);
        Details.AppendLine("fullMapRect=" + FormatRect(fullMapRect));
        Details.AppendLine("seaLevelWorldY=" + seaLevel.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
        Details.AppendLine("boundsPadding=" + Mathf.Max(0f, profile.NavMeshTileBoundsPadding)
            .ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
        Details.AppendLine("contentIndexVersion=" + index.Version);
        Details.AppendLine("contentIndexTiles=" + index.TileEntryCount + " spanning=" + index.SpanningEntryCount);
        AppendContentActivation(index);

        // Before the bake: so a rebuild the pass forces is visible as a change in the token rather than assumed.
        Details.AppendLine("registryCollidersBeforeBake=" + service.BlockerRegistryColliderCount);

        TunnelNavMeshBakeHooks.ClearBakedNavMesh?.Invoke();
        var rewound = RewindAllTilesToContentReady(catalog);
        Details.AppendLine("rewoundToContentReady=" + rewound);

        if (TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds == null)
            return Finish(false, "bake hook not registered (is the c5b StreamingNavMeshTileService compiled in?)");

        var report = TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds(fullMapRect, seaLevel);
        Details.AppendLine("report=" + report);
        Details.AppendLine("fingerprintHits=" + ExtractInt(report, "fingerprintHits="));
        Details.AppendLine("fingerprintMisses=" + ExtractInt(report, "fingerprintMisses="));
        AppendFingerprintMissTiles(report);
        Details.AppendLine("baked=" + ExtractInt(report, "baked="));
        Details.AppendLine("trisBeforePrune=" + ExtractInt(report, "trisBeforePrune="));
        Details.AppendLine("afterBake=" + ExtractInt(report, "afterBake="));
        Details.AppendLine("sumPerTileLiveTris=" + ExtractToken(report, "sumPerTileLiveTris="));
        Details.AppendLine("registryColliders=" + ExtractInt(report, "registryColliders="));
        Details.AppendLine("registryOnlySources=" + ExtractInt(report, "registryOnlySources="));
        Details.AppendLine("registryCollidersAfterBake=" + service.BlockerRegistryColliderCount);
        Details.AppendLine("lastBlockerSourceCount=" + service.LastBlockerSourceCount +
                           " lastRegistryOnlySourceCount=" + service.LastRegistryOnlySourceCount);
        Details.AppendLine("lodDisabledColliders=" + ReadLodDisabledColliderCount());
        AppendRegistryCoverage(service);

        Details.AppendLine("dirtyClearedAfter=" + SceneDirtiness.ClearForTests("navmesh c5b: after parity probe"));
        return Finish(true, null);
    }

    /// <summary>
    ///     Records WHICH tiles missed, one per line, from the report's <c>fingerprintMissTiles=x,z;x,z</c> token.
    /// </summary>
    /// <remarks>
    ///     The count alone cannot be acted on. This is the list the orchestrator compares against the cache assets:
    ///     a MISS on a content-off tile is the tunnel-floor/blocker hole showing itself, and a MISS anywhere else is
    ///     a different problem. <c>none</c> (every tile hit) and <c>absent</c> (the report has no such token) are
    ///     both printed explicitly, so neither can be read as zero misses.
    /// </remarks>
    private static void AppendFingerprintMissTiles(string report)
    {
        var value = ExtractToken(report, "fingerprintMissTiles=");

        // "absent" is distinct from "none": a report built before c5c does not carry the token, and reading that as
        // zero misses would hide the very list this probe exists to record.
        Details.AppendLine("fingerprintMissTiles=" + (value ?? "absent"));
        if (value == null || value == "none") return;

        var tiles = value.Split(';');
        Details.AppendLine("fingerprintMissTileCount=" + tiles.Length);
        for (var i = 0; i < tiles.Length; i++)
            Details.AppendLine("fingerprintMissTile=" + tiles[i]);
    }

    /// <summary>Counts inactive content/spanning members, so "content-off" is a measured state, not an assumption.</summary>
    private static void AppendContentActivation(WorldTileContentIndex index)
    {
        var contentTotal = 0;
        var contentInactive = 0;
        var contentInactiveSelf = 0;

        for (var i = 0; i < index.TileEntryCount; i++)
        {
            index.CopyContent(i, RootBuffer);
            for (var r = 0; r < RootBuffer.Count; r++)
            {
                var root = RootBuffer[r];
                if (root == null) continue;

                contentTotal++;
                if (!root.activeInHierarchy) contentInactive++;
                if (!root.activeSelf) contentInactiveSelf++;
            }
        }

        var spanningTotal = 0;
        var spanningInactive = 0;
        for (var i = 0; i < index.SpanningEntryCount; i++)
        {
            var root = index.GetSpanning(i, out _);
            if (root == null) continue;

            spanningTotal++;
            if (!root.activeInHierarchy) spanningInactive++;
        }

        Details.AppendLine("contentRoots=" + contentTotal +
                           " contentRootsInactive=" + contentInactive +
                           " contentRootsInactiveSelf=" + contentInactiveSelf);
        Details.AppendLine("spanningRoots=" + spanningTotal + " spanningInactive=" + spanningInactive);
    }

    /// <summary>
    ///     Every layer-7 collider in the scene that the registry does NOT hold. That residual is the documented
    ///     limit of an index-owned registry: layer-7 geometry outside every indexed content root.
    /// </summary>
    private static void AppendRegistryCoverage(StreamingNavMeshTileService service)
    {
        var colliders = UnityEngine.Object.FindObjectsByType<Collider>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        var layer7 = 0;
        var emittable = 0;
        var notInRegistry = 0;
        var notInRegistryEmittable = 0;

        for (var i = 0; i < colliders.Length; i++)
        {
            var collider = colliders[i];
            if (collider == null) continue;
            if (collider.gameObject.layer != StreamingNavMeshTileService.NavMeshBlockerLayer) continue;

            layer7++;
            var canEmit = CanEmitBlockerSource(collider);
            if (canEmit) emittable++;
            if (service.IsBlockerRegistered(collider)) continue;

            notInRegistry++;
            if (canEmit) notInRegistryEmittable++;
        }

        Details.AppendLine("sceneLayer7Colliders=" + layer7 + " sceneLayer7Emittable=" + emittable);
        Details.AppendLine("sceneLayer7NotInRegistry=" + notInRegistry +
                           " sceneLayer7NotInRegistryEmittable=" + notInRegistryEmittable);
    }

    /// <summary>Mirrors TryBuildBlockerSource's shape order without calling it: MeshFilter, Box, MeshCollider.</summary>
    private static bool CanEmitBlockerSource(Collider collider)
    {
        var filter = collider.transform.GetComponent<MeshFilter>();
        if (filter != null && filter.sharedMesh != null) return true;
        if (collider is BoxCollider) return true;
        return collider is MeshCollider meshCollider && meshCollider.sharedMesh != null;
    }

    /// <summary>Rewinds every tile above ContentReady through the public backend transition API.</summary>
    private static int RewindAllTilesToContentReady(WorldTileCatalog catalog)
    {
        TileBuffer.Clear();
        catalog.CopyTilesAtOrAbove(WorldTileState.None, TileBuffer);

        var rewound = 0;
        for (var i = 0; i < TileBuffer.Count; i++)
        {
            var coord = TileBuffer[i].Coord;
            if (!catalog.TryGetTile(coord, out var info)) continue;
            if (info.State <= WorldTileState.ContentReady) continue;
            if (catalog.TryTransition(coord, info.State, WorldTileState.ContentReady)) rewound++;
        }

        return rewound;
    }

    private static WorldBuilderService FindBackend()
    {
        var backends = UnityEngine.Object.FindObjectsByType<WorldBuilderService>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        WorldBuilderService best = null;
        for (var i = 0; i < backends.Length; i++)
        {
            var candidate = backends[i];
            if (candidate == null || candidate.TileCatalog == null) continue;
            if (best == null || candidate.TileCatalog.Count > best.TileCatalog.Count) best = candidate;
        }

        return best;
    }

    /// <summary>The same service/backend pairing BakeTilesForBoundsEditor uses: prefer the backend's own scene.</summary>
    private static StreamingNavMeshTileService PickServiceForBackend(WorldBuilderService backend)
    {
        var services = UnityEngine.Object.FindObjectsByType<StreamingNavMeshTileService>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (services == null || services.Length == 0) return null;

        var scene = backend != null ? backend.gameObject.scene : default;
        for (var i = 0; i < services.Length; i++)
        {
            if (services[i] != null && services[i].gameObject.scene == scene) return services[i];
        }

        return services[0];
    }

    private static float ResolveSeaLevel(WorldBuilderService backend)
    {
        var hydrology = backend != null && backend.Profile != null ? backend.Profile.Hydrology : null;
        return hydrology != null ? hydrology.SeaLevelWorldY : float.NaN;
    }

    /// <summary>The manager's LOD set size is internal; a diagnostic probe reads it by reflection.</summary>
    private static int ReadLodDisabledColliderCount()
    {
        var property = typeof(FenceProxyManager).GetProperty(
            "LodDisabledColliderCount", System.Reflection.BindingFlags.Static |
                                        System.Reflection.BindingFlags.NonPublic);
        return property != null && property.GetValue(null) is int count ? count : -1;
    }

    private static int ExtractInt(string report, string token)
    {
        var text = ExtractToken(report, token);
        return text != null && int.TryParse(text, out var value) ? value : -1;
    }

    private static string ExtractToken(string report, string token)
    {
        if (string.IsNullOrEmpty(report)) return null;
        var at = report.IndexOf(token, StringComparison.Ordinal);
        if (at < 0) return null;

        at += token.Length;
        var end = at;
        while (end < report.Length && report[end] != ' ') end++;
        return end > at ? report.Substring(at, end - at) : null;
    }

    private static string EnsureWorldGenActive()
    {
        if (string.Equals(SceneManager.GetActiveScene().name, "World_Gen", StringComparison.OrdinalIgnoreCase))
            return null;

        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded && scene.isDirty)
                return "open scene '" + scene.name + "' is dirty; refusing to switch scenes (no save prompt allowed)";
        }

        EditorSceneManager.OpenScene(WorldGenScene, OpenSceneMode.Single);
        return null;
    }

    private static string FormatRect(Rect value) =>
        "(x=" + value.x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        " z=" + value.y.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        " w=" + value.width.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
        " h=" + value.height.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + ")";

    private static EditorJobResult Finish(bool ok, string error)
    {
        Details.AppendLine("ok=" + (ok ? "true" : "false"));
        Details.AppendLine("error=" + (error ?? string.Empty));
        var path = Path.Combine(
            Directory.GetParent(Application.dataPath).FullName, "artifacts", "navmesh-fix", "c5-parity.txt");
        File.WriteAllText(path, Details.ToString());
        return ok
            ? EditorJobResult.Success(Details.ToString())
            : EditorJobResult.Failure(error ?? "probe failed", Details.ToString());
    }
}
#endif
