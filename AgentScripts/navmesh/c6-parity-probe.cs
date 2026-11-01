#if UNITY_EDITOR
// c6-parity-probe.cs — NavMesh c6/bd slot: the PARITY-ONLY probe for the INCLUSIVE LOWER TILE EDGE.
//
// WHAT CHANGED FROM THE BAKING PROBE. The old probe ran BakeTilesIntersectingBounds, which rewrites the fingerprint
// manifest and, for every MISS, deletes+recreates that tile's .asset and .meta under
// Assets/01_Game/02_World/Streaming/Resources/NavMeshTiles and rewrites
// Library/ZomberaNavMeshTileCache/fingerprints-<hash>.json. This version answers the same boundary question WITHOUT
// the bake: it walks the production source gather for all 143 baked tiles, computes the production fingerprint with
// the production TileFingerprintPass (never calling Save), compares it with the manifest read read-only, and builds
// only the tiles of interest in memory with NavMeshBuilder.BuildNavMeshData - never CreateAsset.
//
// WHAT IT WRITES (the whole list):
//   * artifacts/navmesh-fix/c6-parity-nowrite-<label>.txt  (this probe, via Finish)
//   * artifacts/navmesh-fix/c6-order-<x>_<z>.txt           (the order test, via Finish)
//   * artifacts/jobs/last-job.txt                           (written by EditorJobQueue, not by this probe)
//   * Unity's console / Editor.log                          (Debug lines, outside the repo)
// The probe opens no file under Assets/ or Library/ for WRITING; cacheFilesTouched is measured from file mtimes
// (+ length + sha256) of the tile folder and the manifest folder before and after the pass, and a non-zero value
// FAILS the run.
//
// MANIFEST ROW (fixed 2026-10-31). The first run printed manifestEntriesRead=0 in the same report where the
// production pass read 143 entries and this probe's own lastPassComplete/lastPassUtc parsed. The typed
// JsonUtility read had silently dropped the probe's [Serializable] entry list (the probe type is compiled at
// runtime, unlike the precompiled production reader), so the row measured the serializer, not the file. It now
// reads the manifest text directly and prints manifestFileTokens as an independent count; a disagreement sets
// manifestReadMismatch=true instead of hiding it.
//
// THE NO-PERSISTENCE CALL MAP (production file:line, verified before the code below was written):
//   BuildTileBounds                     StreamingNavMeshTileService.BakeSync.cs:137-151   pure arithmetic
//   BuildNavMeshSources                 BakeSync.cs:163-208                              only sources.Add
//     EnsureBlockerRegistryForBake      BlockerRegistry.cs:92-111                        in-memory lists + Debug.Log
//     RebuildBlockerRegistry            BlockerRegistry.cs:127-161                       in-memory lists + Debug.Log
//     AppendNavMeshBlockerSources       StreamingNavMeshBlockerSources.cs:139-194        only sources.Add
//   CollectAgentTypeIds                 BakeSync.cs:249-273                              reads _cachedNavMeshAgents
//   EnsureSceneObjectCachesFresh        Queueing.cs:279-292                              FindObjectsByType only
//   TileFingerprintPass.Begin           TileFingerprintPass.cs:72-77                      manifest Load (read)
//     ResolveNavMeshCacheSettingsHash   NavMeshCache.cs:244-279                          reads settings
//     NavMeshTileFingerprintManifest.Load  NavMeshTileFingerprintManifest.cs:97-129     File.Exists + ReadAllText
//   TileFingerprintPass.BeginTile       TileFingerprintPass.cs:86-144                    in-memory dictionaries
//     HashTerrainDataContent            TileFingerprint.cs:118-165                       GetHeights/GetHoles (read)
//     HashMeshContent                   TileFingerprint.cs:177-233                       mesh reads / GetAssetDependencyHash
//     NavMeshTileFingerprintManifest.TryHit  NavMeshTileFingerprintManifest.cs:134-152  FileInfo metadata (read)
//   NOT CALLED, so the only persistence in the chain is unreachable:
//     NavMeshTileFingerprintManifest.Save  :225-252   (the only File.WriteAllText)
//     RecordWritten / RecordPassOutcome / Forget / DropMissingAssets  :155-219  (dirty flags only)
//     TryWriteCachedTileNavMesh           NavMeshCache.Editor.cs:35-55  (AssetDatabase.CreateAsset/DeleteAsset)
//     EnsureAssetFolder / PruneOtherGenerationCachedTiles  NavMeshCache.Editor.cs:85-130
//   The geometry path only reads Resources (NavMeshCache.cs:187) and registers NavMeshData in memory
//   (NavMesh.AddNavMeshData) for the duration of one CalculateTriangulation, removing it in a finally; the built
//   object is DestroyImmediate'd and has no asset. No public read-only API triangulates an unregistered NavMeshData.
//
// ENTRIES (each QUEUES one bounded EditorJobQueue job; quote-proof aliases avoid CLI quoting):
//   C6ParityProbe.QueueBefore()             -> artifacts/navmesh-fix/c6-parity-nowrite-before.txt
//   C6ParityProbe.QueueAfter()              -> artifacts/navmesh-fix/c6-parity-nowrite-after.txt
//   C6ParityProbe.Queue("label")            -> artifacts/navmesh-fix/c6-parity-nowrite-<label>.txt
//   C6ParityProbe.QueueOrderTest(0, 1)      -> artifacts/navmesh-fix/c6-order-0_1.txt
//
// ACTIVATION (unchanged from parity-inactive-report.md). Run All's bake saw all 144 terrains active; a saved
// World.unity opens with 114 off, and both TerrainAdoption and BuildNavMeshSources DROP an inactive terrain. So the
// pass activates every terrain in memory, restores the exact captured activeSelf set in the single exit, verifies
// it, and only then clears the dirty flag in memory. It never saves a scene.
//
// BUDGET (stated, enforced, no yielding). EditorJobQueue runs one synchronous delegate on EditorApplication.update;
// it has no yield/continuation API, so this job cannot suspend between tiles without a second queued job, which the
// brief forbids. The mitigation is a hard time budget and a hard build cap, checked inside the loop:
//   total job 300 s; the 143-tile gather 180 s; geometry builds 4 (two reserved for (0,1)/(1,1)).
// Estimate: c5 fingerprintMs=1494.7 for 143 tiles; c2-build2's all-hit QueueNavMesh stage was 4.9 s; the registry
// build was 3627 ms in c6-parity-before; an in-memory build is the 2.0-2.7 s per-tile Recast cost. So the expected
// pass is < 60 s of work plus the 20-40 s scene open. On exhaustion the pass reports RESULT=BUDGET, restores, and
// fails rather than continuing.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using Zombera.Core;
using Zombera.Editor;
using Zombera.Systems;
using Zombera.World;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.CityPipeline.WorldBuilder.LiveEdit;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;

public static class C6ParityProbe
{
    private const string WorldScenePath = "Assets/00_Scenes/00_Game/World.unity";
    private const string ManifestFolderRelative = "Library/ZomberaNavMeshTileCache";
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int MaxListedBoxes = 60;
    private const int MaxListedFiles = 20;

    // Fixed budgets. The gather takes ~1.5 s of fingerprint work plus the overlap queries; the builds are the only
    // multi-second blocks and are capped at 4. See the header for the estimate and why yielding is impossible here.
    private const double TotalBudgetSeconds = 300d;
    private const double GatherBudgetSeconds = 180d;
    private const int MaxGeometryBuilds = 4;
    private const int FocusReserve = 2;              // (0,1) and (1,1) always get a build slot
    private const int MaxTrianglesPerSnapshot = 500000;

    // PrepareState floors. Run All on World.unity: 144 tiles, 143 baked + 1 submerged skip, 252,843 registry
    // colliders. The 143 floors allow the one tile that legitimately has no terrain / needs no bake.
    private const int RequiredTerrainTiles = 143;
    private const int RequiredContentReadyTiles = 143;
    private const int RequiredRegistryColliders = 250000;

    private static readonly StringBuilder Details = new(16384);
    private static readonly List<WorldTileInfo> TileBuffer = new(256);
    private static readonly List<GameObject> RootBuffer = new(512);
    private static readonly List<string> NameBuffer = new(64);

    private static string _outputFile = "c6-parity-nowrite-unknown.txt";
    private static string _result = "FAIL";
    private static string _resultReason;

    // The cache guard is set once per pass, after the output folders are snapshotted, and resolved by the single
    // exit: every report then carries cacheFilesTouched, including a pass that refuses half-way through.
    private static WatchedSnapshot _cacheBefore;
    private static bool _cacheChecked;
    private static int _cacheTouched;

    // Set for exactly one pass, restored by Finish. A saved World.unity opens in the published spawn-region
    // state (114 of 144 terrains off), but Run All bakes BEFORE that stage switches the tiles off.
    private static TerrainActivationScope _activeTerrainScope;

    private static readonly WorldTileCoord Focus01 = new(0, 1);
    private static readonly WorldTileCoord Focus11 = new(1, 1);

    // ---------------------------------------------------------------- entry points

    /// <summary>Queues the parity-only pass on World.unity; the label names the output file.</summary>
    public static string Queue(string label)
    {
        var safe = SanitizeLabel(label);
        if (safe == null) return "REFUSED: label must be 1..40 chars of A-Z a-z 0-9 _ -";
        if (!EditorJobQueue.TryBegin("navmesh c6: parity nowrite '" + safe + "'", () => RunParity(safe), out var error))
            return "REFUSED: " + error;
        return "QUEUED 'navmesh c6: parity nowrite " + safe + "' -> " +
               OutputPath("c6-parity-nowrite-" + safe + ".txt");
    }

    public static string QueueBefore() => Queue("before");

    public static string QueueAfter() => Queue("after");

    /// <summary>Queues the source-order A/B for one tile. Builds in memory and writes no cache or scene.</summary>
    public static string QueueOrderTest(int x, int z)
    {
        if (x < -1000 || x > 1000 || z < -1000 || z > 1000) return "REFUSED: coord out of range";
        var name = "navmesh c6: source-order " + x + "," + z;
        if (!EditorJobQueue.TryBegin(name, () => RunOrderTest(x, z), out var error)) return "REFUSED: " + error;
        return "QUEUED '" + name + "' -> " + OutputPath("c6-order-" + x + "_" + z + ".txt");
    }

    // ---------------------------------------------------------------- parity pass

    private static EditorJobResult RunParity(string label)
    {
        // A Stopwatch, not Time.realtimeSinceStartup: the engine timer is reset by a play-mode transition.
        var started = System.Diagnostics.Stopwatch.StartNew();
        Details.Clear();
        Details.AppendLine("job=navmesh c6 parity probe (no-write)");
        Details.AppendLine("label=" + label);
        Details.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        _outputFile = "c6-parity-nowrite-" + label + ".txt";
        _result = "FAIL";
        _resultReason = null;
        _cacheBefore = null;
        _cacheChecked = false;
        _cacheTouched = 0;
        try
        {
            return RunParityPass(label, started);
        }
        catch (Exception exception)
        {
            return Finish(false, exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static EditorJobResult RunParityPass(string label, System.Diagnostics.Stopwatch elapsed)
    {
        _activeTerrainScope = null;
        var worldDirtyAtEntry = LoadedSceneDirty(WorldScenePath);
        Details.AppendLine("worldDirtyAtEntry=" + worldDirtyAtEntry);
        if (worldDirtyAtEntry)
            return Finish(false, "REFUSE sceneDirtyAtEntry: World.unity has unsaved changes, so the in-memory " +
                                 "scene is not the saved one Run All baked - reopen it without saving");
        Details.AppendLine("dirtyClearedBefore=" + SceneDirtiness.ClearForTests("navmesh c6: before " + label));
        var openWatch = System.Diagnostics.Stopwatch.StartNew();
        var sceneError = EnsureWorldActive(out var sceneNote);
        openWatch.Stop();
        Details.AppendLine("sceneOpened=" + sceneNote + " openMs=" +
                           openWatch.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
        Details.AppendLine("openScenes=" + DescribeOpenScenes());
        if (sceneError != null) return Finish(false, sceneError);

        var index = UnityEngine.Object.FindFirstObjectByType<WorldTileContentIndex>(FindObjectsInactive.Include);
        if (index == null) return Finish(false, "no WorldTileContentIndex in the scene");
        var backend = FindBackend(index);
        if (backend == null) return Finish(false, "no WorldBuilderService with a TileCatalog in the scene");
        var catalog = backend.TileCatalog;
        var service = PickServiceForBackend(backend);
        if (service == null) return Finish(false, "no StreamingNavMeshTileService in the backend's scene");

        var reflectionError = ProductionApi.Resolve();
        if (reflectionError != null) return Finish(false, "REFUSE reflectionIncomplete: " + reflectionError);

        // Run All's bake saw all 144 terrains active. A saved World.unity opens in the spawn-region state, and BOTH
        // TerrainAdoption and BuildNavMeshSources drop an inactive terrain. Activate for this pass; Finish restores.
        _activeTerrainScope = TerrainActivationScope.TryActivateAll(out var activationError);
        if (_activeTerrainScope == null) return Finish(false, activationError);
        Details.AppendLine(_activeTerrainScope.Describe());

        var prepareError = PrepareParityState(backend, catalog, service, ref index);
        if (prepareError != null) return Finish(false, prepareError);
        if (!catalog.TryGetWorldBoundsXZ(out var fullMapRect, requireAllocatedTerrain: true))
            return Finish(false, "catalog has no allocated-terrain world bounds after PrepareState");

        AppendWorldHeader(backend, catalog, service, index, fullMapRect);
        AppendContentActivation(index);
        Details.AppendLine("registryCollidersBeforeGather=" + service.BlockerRegistryColliderCount);

        // THE CACHE GUARD. Snapshot every file in the two output folders (mtime + length + sha256) before the pass.
        var cacheBefore = WatchedSnapshot.Capture(out var cacheError);
        Details.AppendLine("cacheGuardStarted=" + (cacheBefore != null ? "true" : "false"));
        if (cacheBefore == null) return Finish(false, "REFUSE cacheGuard: " + cacheError);
        _cacheBefore = cacheBefore;

        // The measurement needs an empty live NavMesh: CalculateTriangulation returns EVERY registered instance, so
        // one built tile cannot be isolated while another is registered. Clearing is in-memory native state only;
        // nothing is saved and a bake/reopen rebuilds it. Reported, not hidden.
        var liveBefore = CaptureTriangulation();
        Details.AppendLine("liveNavMeshTrianglesBeforeClear=" + liveBefore.TriangleCount);
        Details.AppendLine("liveNavMeshBytesCleared=false reason=none-persisted");
        NavMesh.RemoveAllNavMeshData();
        Details.AppendLine("liveNavMeshCleared=true");

        var gather = GatherAndFingerprint(service, backend, catalog, elapsed);
        if (gather.Error != null) return Finish(false, gather.Error);
        AppendManifest(service, gather);
        AppendRegistryBins(service, index);
        AppendPlanEdgeLimits(index);

        // The gather above ran the production BuildNavMeshSources for every tile, which is where the tunnel-floor
        // scene fill happens. 7 here means a session that never ran a world build still baked the floors; 0 with
        // 7 scene markers would be the pre-fix defect, and every affected tile would then be a fingerprint MISS.
        Details.AppendLine("tunnelFloors=" + TunnelRuntimeRegistry.FloorCount);

        var geometry = AppendGeometry(service, gather, elapsed);
        Details.AppendLine("liveNavMeshTrianglesAfterGeometry=" + CaptureTriangulation().TriangleCount);
        Details.AppendLine("hitsProven=" + (gather.HitsProven ? "true" : "false"));
        Details.AppendLine("bytesProven=false reason=NavMeshData has no public byte serialisation, and " +
                           "AssetDatabase.CreateAsset would write under Assets/");
        Details.AppendLine("areaProven=" + (gather.HitsProven && geometry != null && geometry.Passed
            ? "true"
            : "false") + " reason=" + (gather.HitsProven
            ? "inMemoryBuildMatchesCachedTile"
            : "fingerprintPassUnavailable"));

        // THE CACHE GUARD, AFTER. Any mtime/length/hash change is a failed run: this probe must write nothing under
        // the tile or NavMesh output folders, and the manifest is the file the old bake always rewrote.
        var touched = CheckCacheGuard();

        var tilesAccounted = gather.FingerprintTiles + gather.SubmergedSkipped + gather.MissingTerrain +
                             gather.NoSources;
        Details.AppendLine("tilesSeen=" + gather.TilesSeen + " tileEntries=" + gather.TileEntries +
                           " fingerprintTiles=" + gather.FingerprintTiles +
                           " submergedSkipped=" + gather.SubmergedSkipped +
                           " missingTerrain=" + gather.MissingTerrain +
                           " noSources=" + gather.NoSources +
                           " tilesAccounted=" + tilesAccounted);
        Details.AppendLine("fingerprintHits=" + (gather.HitsProven ? gather.Hits : -1));
        Details.AppendLine("fingerprintMisses=" + (gather.HitsProven ? gather.Misses : -1));
        Details.AppendLine("fingerprintMissTiles=" + (gather.HitsProven ? gather.MissTiles : "unavailable"));
        Details.AppendLine("fingerprintMissTileCount=" + gather.MissCoords.Count);
        for (var i = 0; i < gather.MissCoords.Count; i++)
            Details.AppendLine("fingerprintMissTile=" + CoordToken(gather.MissCoords[i]));
        Details.AppendLine("weakFingerprints=" + gather.WeakFingerprints);
        Details.AppendLine("fingerprintMs=" + F(gather.FingerprintMs));
        Details.AppendLine("gatherMs=" + gather.GatherMs.ToString(CultureInfo.InvariantCulture));
        Details.AppendLine("fingerprintProven=" + (gather.HitsProven ? "true" : "false"));
        if (!gather.HitsProven) Details.AppendLine("fingerprintFallbackReason=" + gather.FallbackReason);

        var cacheOk = touched == 0;
        var tilesOk = gather.FingerprintTiles >= RequiredContentReadyTiles &&
                      tilesAccounted == gather.TileEntries;
        var fingerprintOk = gather.HitsProven && gather.Misses == 0 && gather.Hits == gather.FingerprintTiles;
        var geometryOk = geometry != null && geometry.Passed;
        var ok = cacheOk && tilesOk && fingerprintOk && geometryOk && !gather.BudgetHit;
        if (gather.BudgetHit || (geometry != null && geometry.BudgetHit))
        {
            _result = "BUDGET";
            _resultReason = "RESULT=BUDGET: the stated budget/cap was reached before the pass could prove " +
                            "every required tile";
            if (!cacheOk) _resultReason += "; AND cacheFilesTouched=" + touched;
        }
        else
        {
            _result = ok ? "PASS" : "FAIL";
            if (!ok)
                _resultReason = !cacheOk
                    ? "REFUSE cacheTouched: " + touched + " file(s) under the tile/manifest output folders changed"
                    : !tilesOk
                        ? "REFUSE tilesUnaccounted: " + tilesAccounted + " != " + gather.TileEntries +
                          " (or fewer than " + RequiredContentReadyTiles + " fingerprinted)"
                        : !fingerprintOk
                            ? "REFUSE fingerprintParity: hits=" + gather.Hits + " misses=" + gather.Misses +
                              " of " + gather.FingerprintTiles + " fingerprinted tile(s)"
                            : "REFUSE geometryMismatch: at least one required tile's in-memory build does not " +
                              "match its cached tile";
        }

        Details.AppendLine("probeElapsedMs=" + elapsed.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
        Details.AppendLine(_activeTerrainScope != null
            ? "dirtyClearedAfter=deferred reason=terrainActivationScope"
            : "dirtyClearedAfter=" + SceneDirtiness.ClearForTests("navmesh c6: after " + label));
        return Finish(ok, ok ? null : _resultReason);
    }

    private static void AppendWorldHeader(
        WorldBuilderService backend, WorldTileCatalog catalog, StreamingNavMeshTileService service,
        WorldTileContentIndex index, Rect fullMapRect)
    {
        Details.AppendLine("scene=" + SceneManager.GetActiveScene().name);
        Details.AppendLine("scenePath=" + SceneManager.GetActiveScene().path);
        Details.AppendLine("catalogTiles=" + catalog.Count);
        Details.AppendLine("fullMapRect=" + FormatRect(fullMapRect));
        Details.AppendLine("seaLevelWorldY=" + F(ResolveSeaLevel(backend)));
        Details.AppendLine("boundsPadding=" + F(Mathf.Max(0f, MovementGroundingSettings.Active.NavMeshTileBoundsPadding)));
        Details.AppendLine("tileOriginXZ=" + FormatVector2(index.OriginXZ));
        Details.AppendLine("tileSizeMeters=" + F(index.TileSizeMeters));
        Details.AppendLine("primaryAgentTypeId=" + service.PrimaryAgentTypeId);
        Details.AppendLine("navMeshCacheFolder=" + StreamingNavMeshTileService.NavMeshCacheFolderPath);
        Details.AppendLine("settingsHash=" +
                           service.ResolveNavMeshCacheSettingsHashForDiagnostics()
                               .ToString("x8", CultureInfo.InvariantCulture));
        Details.AppendLine("contentIndexVersion=" + index.Version);
        Details.AppendLine("contentIndexTiles=" + index.TileEntryCount + " spanning=" + index.SpanningEntryCount);
    }

    // ---------------------------------------------------------------- prepare state

    /// <summary>
    ///     Rebuilds the state a freshly opened World.unity does not have: the catalog (not serialized), the terrain
    ///     binding and every tile's ContentReady state. Returns null when the state is parity-valid.
    /// </summary>
    private static string PrepareParityState(
        WorldBuilderService backend, WorldTileCatalog catalog, StreamingNavMeshTileService service,
        ref WorldTileContentIndex index)
    {
        Details.AppendLine("prepare.begin=true");
        Details.AppendLine("prepare.backend=" + HierarchyPath(backend.transform));
        Details.AppendLine("prepare.service=" + HierarchyPath(service.transform));
        Details.AppendLine("prepare.index=" + HierarchyPath(index.transform));
        Details.AppendLine("prepare.sceneDirtyBefore=" + SceneDirty());
        Details.AppendLine("prepare.sceneDirtyExpectedActivation=" + (_activeTerrainScope != null));
        Details.AppendLine("prepare.catalogTilesBefore=" + catalog.Count);
        Details.AppendLine("prepare.tilesWithTerrainBefore=" + CountTilesWithTerrain(catalog));
        Details.AppendLine("prepare.tilesWithActiveTerrainBefore=" + CountTilesWithActiveTerrain(catalog));
        Details.AppendLine("prepare.contentReadyBefore=" + CountTilesAtOrAbove(catalog, WorldTileState.ContentReady));
        AppendIndexCounts("prepare.indexBefore", index);
        AppendRootCounts("prepare.rootsBefore", index);
        Details.AppendLine("prepare.registryCollidersBefore=" + service.BlockerRegistryColliderCount);

        var seaLevel = ResolveSeaLevel(backend);
        Details.AppendLine("prepare.seaLevelWorldY=" + F(seaLevel));
        if (float.IsNaN(seaLevel))
            return "REFUSE seaLevelUnavailable: the backend has no hydrology profile, so the bake's submerged-tile " +
                   "skip cannot be reproduced";

        var terrains = UnityEngine.Object.FindObjectsByType<Terrain>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        Details.AppendLine("prepare.sceneTerrains=" + terrains.Length + " active=" + CountActiveTerrains(terrains));
        if (!TryDeriveSession(index, terrains, out var session, out var sessionError))
            return "REFUSE sessionUnavailable: " + sessionError;
        Details.AppendLine("prepare.session=" + DescribeSession(session));

        catalog.Configure(session);
        var adopted = TerrainAdoption.Adopt(catalog, session, WorldTileState.ContentReady, out var adoptError);
        Details.AppendLine("prepare.adopted=" + adopted + " adoptNote=" +
                           (string.IsNullOrEmpty(adoptError) ? "none" : adoptError));
        Details.AppendLine("prepare.catalogTiles=" + catalog.Count +
                           " tilesWithTerrain=" + CountTilesWithTerrain(catalog) +
                           " tilesWithActiveTerrain=" + CountTilesWithActiveTerrain(catalog) +
                           " contentReady=" + CountTilesAtOrAbove(catalog, WorldTileState.ContentReady));

        var indexError = EnsureContentIndex(ref index);
        if (indexError != null) return indexError;

        Details.AppendLine("prepare.rewoundToContentReady=" + RewindAllTilesToContentReady(catalog));
        Details.AppendLine("prepare.contentReadyAfterRewind=" +
                           CountTilesAtOrAbove(catalog, WorldTileState.ContentReady));

        var registryWatch = System.Diagnostics.Stopwatch.StartNew();
        var registryError = RebuildBlockerRegistry(service);
        registryWatch.Stop();
        Details.AppendLine("prepare.registryBuildMs=" + registryWatch.ElapsedMilliseconds);
        if (registryError != null) return registryError;
        Details.AppendLine("prepare.registryCollidersAfter=" + service.BlockerRegistryColliderCount);
        Details.AppendLine("prepare.registryIndexMatches=" +
                           (ReferenceEquals(ResolveRegistryIndex(service), index) ? "true" : "false"));
        if (!ReferenceEquals(ResolveRegistryIndex(service), index))
            return "REFUSE registryIndexMismatch: the registry was built from a different WorldTileContentIndex";

        AppendIndexCounts("prepare.indexAfter", index);
        AppendRootCounts("prepare.rootsAfter", index);
        Details.AppendLine("prepare.sceneDirtyAfter=" + SceneDirty());
        return CheckPreparedState(catalog, index, service);
    }

    /// <summary>Refuses an EMPTY content index; this probe does not rebuild it (the grouping pass moves objects).</summary>
    private static string EnsureContentIndex(ref WorldTileContentIndex index)
    {
        if (index.TileEntryCount > 0)
        {
            Details.AppendLine("prepare.contentIndexRebuilt=false");
            return null;
        }

        return "REFUSE contentIndexEmpty: '" + index.name + "' has 0 tile entries; this probe does not rebuild it";
    }

    /// <summary>The parity floors plus the dirty-scene refusal, each with a stable token in the reason.</summary>
    private static string CheckPreparedState(
        WorldTileCatalog catalog, WorldTileContentIndex index, StreamingNavMeshTileService service)
    {
        var withTerrain = CountTilesWithTerrain(catalog);
        var withActiveTerrain = CountTilesWithActiveTerrain(catalog);
        var contentReady = CountTilesAtOrAbove(catalog, WorldTileState.ContentReady);
        var registry = service.BlockerRegistryColliderCount;
        var dirty = SceneDirty();
        var dirtyExpected = _activeTerrainScope != null;
        Details.AppendLine("prepare.check tilesWithTerrain=" + withTerrain +
                           " tilesWithActiveTerrain=" + withActiveTerrain +
                           " contentReady=" + contentReady +
                           " indexTileEntries=" + index.TileEntryCount +
                           " registryColliders=" + registry +
                           " sceneDirty=" + dirty +
                           " sceneDirtyExpected=" + dirtyExpected);
        if (dirty && !dirtyExpected)
            return "REFUSE sceneDirty: PrepareState dirtied the open scene; a parity read there would not match Run All's";
        if (withTerrain < RequiredTerrainTiles)
            return "REFUSE terrainsShort: " + withTerrain + " tile(s) hold a terrain, need >= " + RequiredTerrainTiles;
        if (withActiveTerrain < RequiredTerrainTiles)
            return "REFUSE terrainsInactive: only " + withActiveTerrain + " tile(s) hold a terrain that is " +
                   "activeInHierarchy, need >= " + RequiredTerrainTiles + "; BuildNavMeshSources drops an " +
                   "inactive terrain, so the source set would not be Run All's";
        if (contentReady < RequiredContentReadyTiles)
            return "REFUSE contentReadyShort: " + contentReady + " tile(s) reached ContentReady, need >= " +
                   RequiredContentReadyTiles;
        if (index.TileEntryCount == 0)
            return "REFUSE contentIndexEmpty: 0 tile entries means an empty registry";
        if (registry < RequiredRegistryColliders)
            return "REFUSE registryCollidersShort: " + registry + " collider(s), need >= " + RequiredRegistryColliders +
                   " (Run All measured 252843)";
        return null;
    }

    /// <summary>Builds the session the standing terrains describe (same derivation as the baking probe).</summary>
    private static bool TryDeriveSession(
        WorldTileContentIndex index, Terrain[] terrains, out WorldMapSession session, out string error)
    {
        session = default;
        error = null;
        var tileSize = index.TileSizeMeters > 0f ? index.TileSizeMeters : WorldMapSizeSettings.TileSizeMeters;
        var origin = index.OriginXZ;
        var fromIndex = index.TileEntryCount > 0;
        if (!fromIndex && !TryMinTerrainCorner(terrains, out origin))
        {
            error = "no terrain with TerrainData in the open scene";
            return false;
        }

        var maxX = 0;
        var maxZ = 0;
        var counted = 0;
        for (var i = 0; i < terrains.Length; i++)
        {
            var terrain = terrains[i];
            if (terrain == null || terrain.terrainData == null) continue;
            var position = terrain.transform.position;
            var x = Mathf.RoundToInt((position.x - origin.x) / tileSize);
            var z = Mathf.RoundToInt((position.z - origin.y) / tileSize);
            if (x < 0 || z < 0)
            {
                error = "terrain '" + terrain.name + "' maps to (" + x + "," + z + ") below the derived origin";
                return false;
            }

            if (x > maxX) maxX = x;
            if (z > maxZ) maxZ = z;
            counted++;
        }

        if (counted == 0)
        {
            error = "no terrain with TerrainData in the open scene";
            return false;
        }

        var side = Mathf.Max(maxX, maxZ) + 1;
        session = WorldMapSession.Create(WorldMapSizeTierDefaults.Default, 1, 1, origin, side, tileSize);
        Details.AppendLine("prepare.sessionDerived=" + (fromIndex ? "indexOrigin" : "terrainMinCorner") +
                           " terrains=" + counted);
        return true;
    }

    private static bool TryMinTerrainCorner(Terrain[] terrains, out Vector2 origin)
    {
        origin = default;
        var found = false;
        var minX = float.MaxValue;
        var minZ = float.MaxValue;
        for (var i = 0; i < terrains.Length; i++)
        {
            var terrain = terrains[i];
            if (terrain == null || terrain.terrainData == null) continue;
            var position = terrain.transform.position;
            minX = Mathf.Min(minX, position.x);
            minZ = Mathf.Min(minZ, position.z);
            found = true;
        }

        if (found) origin = new Vector2(minX, minZ);
        return found;
    }

    private static int CountActiveTerrains(Terrain[] terrains)
    {
        var count = 0;
        for (var i = 0; i < terrains.Length; i++)
            if (terrains[i] != null && terrains[i].gameObject.activeInHierarchy) count++;
        return count;
    }

    private static int CountTilesWithTerrain(WorldTileCatalog catalog)
    {
        TileBuffer.Clear();
        catalog.CopyTilesAtOrAbove(WorldTileState.None, TileBuffer);
        var count = 0;
        for (var i = 0; i < TileBuffer.Count; i++)
            if (WorldTileInfoUtility.TryGetLiveTerrain(TileBuffer[i], out _)) count++;
        return count;
    }

    /// <summary>Tiles whose terrain the BAKE would actually emit (BuildNavMeshSources requires activeInHierarchy).</summary>
    private static int CountTilesWithActiveTerrain(WorldTileCatalog catalog)
    {
        TileBuffer.Clear();
        catalog.CopyTilesAtOrAbove(WorldTileState.None, TileBuffer);
        var count = 0;
        for (var i = 0; i < TileBuffer.Count; i++)
            if (WorldTileInfoUtility.TryGetLiveTerrain(TileBuffer[i], out var terrain) &&
                terrain.gameObject.activeInHierarchy)
                count++;
        return count;
    }

    private static int CountTilesAtOrAbove(WorldTileCatalog catalog, WorldTileState state)
    {
        TileBuffer.Clear();
        catalog.CopyTilesAtOrAbove(state, TileBuffer);
        return TileBuffer.Count;
    }

    private static void AppendIndexCounts(string prefix, WorldTileContentIndex index)
    {
        if (index == null)
        {
            Details.AppendLine(prefix + "=absent");
            return;
        }

        Details.AppendLine(prefix + " tileEntries=" + index.TileEntryCount +
                           " liveTiles=" + index.TileCount +
                           " members=" + index.MemberCount +
                           " spanningEntries=" + index.SpanningEntryCount +
                           " version=" + index.Version +
                           " origin=" + FormatVector2(index.OriginXZ) +
                           " tileSize=" + F(index.TileSizeMeters));
    }

    private static string DescribeSession(WorldMapSession session) =>
        "side=" + session.TilesPerSide + " tileSize=" + F(session.TileSizeMeters) +
        " origin=" + FormatVector2(session.WorldOriginXZ);

    private static void AppendRootCounts(string prefix, WorldTileContentIndex index)
    {
        CountIndexRoots(index, out var contentRoots, out _, out _, out var spanningRoots, out _);
        Details.AppendLine(prefix + " contentRoots=" + contentRoots + " spanningRoots=" + spanningRoots);
    }

    private static void AppendContentActivation(WorldTileContentIndex index)
    {
        CountIndexRoots(index, out var contentTotal, out var contentInactive, out var contentInactiveSelf,
            out var spanningTotal, out var spanningInactive);
        Details.AppendLine("contentRoots=" + contentTotal + " contentRootsInactive=" + contentInactive +
                           " contentRootsInactiveSelf=" + contentInactiveSelf);
        Details.AppendLine("spanningRoots=" + spanningTotal + " spanningInactive=" + spanningInactive);
    }

    /// <summary>Live index roots by state. <c>contentInactiveSelf</c> separates "root off" from "parent off".</summary>
    private static void CountIndexRoots(
        WorldTileContentIndex index,
        out int contentRoots, out int contentInactive, out int contentInactiveSelf,
        out int spanningRoots, out int spanningInactive)
    {
        contentRoots = 0;
        contentInactive = 0;
        contentInactiveSelf = 0;
        for (var i = 0; i < index.TileEntryCount; i++)
        {
            index.CopyContent(i, RootBuffer);
            for (var r = 0; r < RootBuffer.Count; r++)
            {
                var root = RootBuffer[r];
                if (root == null) continue;
                contentRoots++;
                if (!root.activeInHierarchy) contentInactive++;
                if (!root.activeSelf) contentInactiveSelf++;
            }
        }

        spanningRoots = 0;
        spanningInactive = 0;
        for (var i = 0; i < index.SpanningEntryCount; i++)
        {
            var root = index.GetSpanning(i, out _);
            if (root == null) continue;
            spanningRoots++;
            if (!root.activeInHierarchy) spanningInactive++;
        }
    }

    /// <summary>Invokes the service's own in-memory registry rebuild; returns null on success.</summary>
    private static string RebuildBlockerRegistry(StreamingNavMeshTileService service)
    {
        var method = typeof(StreamingNavMeshTileService).GetMethod(
            "RebuildBlockerRegistryForPipelinePass", PrivateInstance);
        if (method == null)
            return "REFUSE registryRebuildUnavailable: private RebuildBlockerRegistryForPipelinePass was not found";

        try
        {
            method.Invoke(service, null);
        }
        catch (TargetInvocationException exception)
        {
            var inner = exception.InnerException;
            return "REFUSE registryRebuildFailed: " +
                   (inner != null ? inner.GetType().Name + ": " + inner.Message : exception.Message);
        }

        return null;
    }

    private static WorldTileContentIndex ResolveRegistryIndex(StreamingNavMeshTileService service) =>
        typeof(StreamingNavMeshTileService).GetField("_blockerRegistryIndex", PrivateInstance)?.GetValue(service)
            as WorldTileContentIndex;

    private static bool SceneDirty()
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).isDirty)
                return true;
        return false;
    }

    private static bool LoadedSceneDirty(string scenePath)
    {
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded && scene.isDirty &&
                string.Equals(scene.path, scenePath, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static string HierarchyPath(Transform transform)
    {
        var path = transform.name;
        var parent = transform.parent;
        var guard = 0;
        while (parent != null && guard++ < 14)
        {
            path = parent.name + "/" + path;
            parent = parent.parent;
        }

        return path;
    }

    // ---------------------------------------------------------------- source gather + fingerprint (read-only)

    /// <summary>
    ///     The production private members this pass calls. Every one is a READ on the bake path; the writers
    ///     (manifest Save, RecordWritten, TryWriteCachedTileNavMesh) are deliberately absent.
    /// </summary>
    private static class ProductionApi
    {
        public static MethodInfo BuildTileBounds;
        public static MethodInfo BuildNavMeshSources;
        public static MethodInfo EnsureSceneObjectCachesFresh;
        public static MethodInfo CollectAgentTypeIds;
        public static MethodInfo IsFullySubmerged;
        public static MethodInfo BuildCacheResourcePath;

        public static Type PassType;
        public static MethodInfo PassBegin;
        public static MethodInfo PassBeginTile;
        public static MethodInfo PassTryGetDecision;
        public static MethodInfo PassFormatMissTiles;
        public static PropertyInfo PassHits;
        public static PropertyInfo PassMisses;
        public static PropertyInfo PassWeak;
        public static PropertyInfo PassFingerprintMs;
        public static PropertyInfo PassManifestLoaded;
        public static PropertyInfo PassManifestEntries;
        public static FieldInfo PassFingerprints;

        public static string Resolve()
        {
            var service = typeof(StreamingNavMeshTileService);
            BuildTileBounds = service.GetMethod("BuildTileBounds", PrivateInstance);
            BuildNavMeshSources = service.GetMethod("BuildNavMeshSources", PrivateInstance);
            EnsureSceneObjectCachesFresh = service.GetMethod("EnsureSceneObjectCachesFresh", PrivateInstance);
            CollectAgentTypeIds = service.GetMethod("CollectAgentTypeIds", PrivateInstance);
            IsFullySubmerged = service.GetMethod("IsFullySubmerged", BindingFlags.Static | BindingFlags.NonPublic);
            BuildCacheResourcePath = service.GetMethod("BuildNavMeshCacheResourcePath", PrivateInstance);

            PassType = service.GetNestedType("TileFingerprintPass", BindingFlags.NonPublic);
            if (PassType != null)
            {
                PassBegin = PassType.GetMethod("Begin", BindingFlags.Static | BindingFlags.Public);
                PassBeginTile = PassType.GetMethod("BeginTile", BindingFlags.Instance | BindingFlags.Public);
                PassTryGetDecision = PassType.GetMethod(
                    "TryGetDecision", BindingFlags.Instance | BindingFlags.Public);
                PassFormatMissTiles = PassType.GetMethod(
                    "FormatMissTileCoords", BindingFlags.Instance | BindingFlags.Public);
                PassHits = PassType.GetProperty("Hits", BindingFlags.Instance | BindingFlags.Public);
                PassMisses = PassType.GetProperty("Misses", BindingFlags.Instance | BindingFlags.Public);
                PassWeak = PassType.GetProperty("WeakFingerprints", BindingFlags.Instance | BindingFlags.Public);
                PassFingerprintMs = PassType.GetProperty(
                    "FingerprintMs", BindingFlags.Instance | BindingFlags.Public);
                PassManifestLoaded = PassType.GetProperty(
                    "ManifestLoaded", BindingFlags.Instance | BindingFlags.Public);
                PassManifestEntries = PassType.GetProperty(
                    "ManifestEntryCount", BindingFlags.Instance | BindingFlags.Public);
                PassFingerprints = PassType.GetField(
                    "_fingerprintsByAgentType", BindingFlags.Instance | BindingFlags.NonPublic);
            }

            var missing = new List<string>();
            AddMissing(missing, BuildTileBounds, "BuildTileBounds");
            AddMissing(missing, BuildNavMeshSources, "BuildNavMeshSources");
            AddMissing(missing, EnsureSceneObjectCachesFresh, "EnsureSceneObjectCachesFresh");
            AddMissing(missing, CollectAgentTypeIds, "CollectAgentTypeIds");
            AddMissing(missing, IsFullySubmerged, "IsFullySubmerged");
            AddMissing(missing, BuildCacheResourcePath, "BuildNavMeshCacheResourcePath");
            AddMissing(missing, PassType, "TileFingerprintPass");
            AddMissing(missing, PassBegin, "TileFingerprintPass.Begin");
            AddMissing(missing, PassBeginTile, "TileFingerprintPass.BeginTile");
            AddMissing(missing, PassTryGetDecision, "TileFingerprintPass.TryGetDecision");
            AddMissing(missing, PassHits, "TileFingerprintPass.Hits");
            AddMissing(missing, PassMisses, "TileFingerprintPass.Misses");
            AddMissing(missing, PassWeak, "TileFingerprintPass.WeakFingerprints");
            AddMissing(missing, PassFingerprintMs, "TileFingerprintPass.FingerprintMs");
            AddMissing(missing, PassManifestLoaded, "TileFingerprintPass.ManifestLoaded");
            AddMissing(missing, PassManifestEntries, "TileFingerprintPass.ManifestEntryCount");
            AddMissing(missing, PassFingerprints, "TileFingerprintPass._fingerprintsByAgentType");
            AddMissing(missing, PassFormatMissTiles, "TileFingerprintPass.FormatMissTileCoords");
            return missing.Count == 0 ? null : string.Join(", ", missing);
        }

        private static void AddMissing(List<string> missing, object member, string name)
        {
            if (member == null) missing.Add(name);
        }
    }

    /// <summary>One tile's read-only parity record.</summary>
    private sealed class TileProbe
    {
        public WorldTileCoord Coord;
        public int SourceCount;
        public int RegistryOnly;
        public bool Hit;
        public bool HitProven;
        public string ComputedFingerprint = "unavailable";
        public string ManifestFingerprint = "absent";
        public bool ManifestEntryPresent;
        public bool ManifestIdentityMatch;
        public bool AssetExists;
    }

    private sealed class GatherResult
    {
        public readonly List<TileProbe> Tiles = new();
        public readonly List<WorldTileCoord> MissCoords = new();
        public readonly Dictionary<WorldTileCoord, List<NavMeshBuildSource>> GeometrySources = new();
        public readonly Dictionary<WorldTileCoord, Bounds> GeometryBounds = new();
        public int TileEntries;
        public int TilesSeen;
        public int FingerprintTiles;
        public int SubmergedSkipped;
        public int MissingTerrain;
        public int NoSources;
        public int Hits;
        public int Misses;
        public int WeakFingerprints;
        public int MissCopies;
        public int DroppedMissCopies;
        public float FingerprintMs;
        public string MissTiles = "none";
        public bool HitsProven;
        public string FallbackReason;
        public bool BudgetHit;
        public long GatherMs;
        public string Error;
    }

    private static GatherResult GatherAndFingerprint(
        StreamingNavMeshTileService service, WorldBuilderService backend, WorldTileCatalog catalog,
        System.Diagnostics.Stopwatch elapsed)
    {
        var result = new GatherResult();
        var gatherWatch = System.Diagnostics.Stopwatch.StartNew();
        var seaLevel = ResolveSeaLevel(backend);

        ProductionApi.EnsureSceneObjectCachesFresh.Invoke(service, new object[] { true });

        object pass = null;
        try
        {
            pass = ProductionApi.PassBegin.Invoke(null, new object[] { service });
        }
        catch (Exception exception)
        {
            // Includes a reflection access failure on the private nested type: fall back to the membership read
            // rather than pretending a fingerprint was computed.
            result.FallbackReason = DescribeException(exception);
        }

        if (pass == null)
        {
            result.HitsProven = false;
            if (string.IsNullOrEmpty(result.FallbackReason))
                result.FallbackReason = "TileFingerprintPass.Begin returned null";
            Details.AppendLine("fingerprintMode=manifestMembership reason=" + result.FallbackReason);
        }
        else
        {
            result.HitsProven = true;
            Details.AppendLine("fingerprintMode=productionTileFingerprintPass");
            Details.AppendLine("fingerprintPassManifestLoaded=" + ReadBool(ProductionApi.PassManifestLoaded, pass));
            Details.AppendLine("fingerprintPassManifestEntries=" +
                               ReadInt(ProductionApi.PassManifestEntries, pass));
        }

        TileBuffer.Clear();
        catalog.CopyTilesAtOrAbove(WorldTileState.ContentReady, TileBuffer);
        TileBuffer.Sort(CompareTiles);
        result.TileEntries = TileBuffer.Count;
        Details.AppendLine("gather.start tiles=" + result.TileEntries + " budgetSeconds=" + F((float)GatherBudgetSeconds));

        for (var i = 0; i < TileBuffer.Count; i++)
        {
            if (elapsed.Elapsed.TotalSeconds > TotalBudgetSeconds ||
                gatherWatch.Elapsed.TotalSeconds > GatherBudgetSeconds)
            {
                result.BudgetHit = true;
                Details.AppendLine("gather.budgetHit=true visited=" + result.TilesSeen +
                                   " of " + result.TileEntries);
                break;
            }

            var info = TileBuffer[i];
            result.TilesSeen++;
            if (info.Terrain == null || info.Terrain.terrainData == null)
            {
                result.MissingTerrain++;
                Details.AppendLine("tileSource=" + CoordToken(info.Coord) + " skipped=missingTerrain");
                continue;
            }

            bool submerged;
            try
            {
                submerged = (bool)ProductionApi.IsFullySubmerged.Invoke(
                    null, new object[] { info.Terrain, seaLevel });
            }
            catch (TargetInvocationException exception)
            {
                result.Error = "REFUSE submergedRuleFailed: " + Describe(exception);
                return result;
            }

            if (submerged)
            {
                result.SubmergedSkipped++;
                Details.AppendLine("tileSource=" + CoordToken(info.Coord) + " skipped=submerged");
                continue;
            }

            Bounds bounds;
            List<NavMeshBuildSource> sources;
            HashSet<int> agentTypeIds;
            try
            {
                bounds = (Bounds)ProductionApi.BuildTileBounds.Invoke(
                    service, new object[] { info.Terrain, info.WorldRectXZ });
                sources = (List<NavMeshBuildSource>)ProductionApi.BuildNavMeshSources.Invoke(
                    service, new object[] { info.Terrain, bounds, info.Coord });
                agentTypeIds = (HashSet<int>)ProductionApi.CollectAgentTypeIds.Invoke(service, null);
            }
            catch (TargetInvocationException exception)
            {
                result.Error = "REFUSE sourceGatherFailed at " + CoordToken(info.Coord) + ": " + Describe(exception);
                return result;
            }

            if (sources == null)
            {
                result.Error = "REFUSE sourceGatherNull at " + CoordToken(info.Coord);
                return result;
            }

            if (sources.Count == 0)
            {
                result.NoSources++;
                Details.AppendLine("tileSource=" + CoordToken(info.Coord) + " skipped=noSources");
                continue;
            }

            var agentTypeId = FirstAgentType(agentTypeIds, service.PrimaryAgentTypeId);
            var hit = false;
            var hitProven = false;
            if (pass != null)
            {
                try
                {
                    ProductionApi.PassBeginTile.Invoke(
                        pass, new object[] { info.Coord, bounds, sources, agentTypeIds });
                }
                catch (TargetInvocationException exception)
                {
                    result.Error = "REFUSE fingerprintFailed at " + CoordToken(info.Coord) + ": " +
                                   Describe(exception);
                    return result;
                }

                var anyMiss = false;
                foreach (var id in agentTypeIds)
                {
                    if (!TryDecision(pass, id, out var decision)) continue;
                    hitProven = true;
                    if (!decision) anyMiss = true;
                }

                hit = !anyMiss;
            }

            result.FingerprintTiles++;
            var record = new TileProbe
            {
                Coord = info.Coord,
                SourceCount = sources.Count,
                RegistryOnly = service.LastRegistryOnlySourceCount,
                Hit = hit,
                HitProven = hitProven
            };
            if (pass != null)
            {
                record.ComputedFingerprint = ReadComputedFingerprint(pass, agentTypeId);
                if (!hit)
                {
                    result.Misses++;
                    result.MissCoords.Add(info.Coord);
                }
                else
                {
                    result.Hits++;
                }
            }

            result.Tiles.Add(record);
            Details.AppendLine("tileSource=" + CoordToken(info.Coord) +
                               " state=" + info.State +
                               " count=" + sources.Count +
                               " registryOnly=" + service.LastRegistryOnlySourceCount +
                               " agent=" + agentTypeId +
                               (pass != null ? " hit=" + (hit ? "true" : "false") : " hit=unverified") +
                               " decisionProven=" + (hitProven ? "true" : "false") +
                               " bounds=" + FormatBounds(bounds));

            // Build-source copies for the geometry phase. Keep (0,1) and (1,1) unconditionally, and at most
            // MaxGeometryBuilds - FocusReserve misses; any further miss is reported as budget-truncated.
            var isFocus = info.Coord == Focus01 || info.Coord == Focus11;
            var isMiss = pass != null && !hit;
            if (isFocus)
            {
                result.GeometrySources[info.Coord] = new List<NavMeshBuildSource>(sources);
                result.GeometryBounds[info.Coord] = bounds;
            }
            else if (isMiss && result.MissCopies < MaxGeometryBuilds - FocusReserve)
            {
                result.MissCopies++;
                result.GeometrySources[info.Coord] = new List<NavMeshBuildSource>(sources);
                result.GeometryBounds[info.Coord] = bounds;
            }
            else if (isMiss)
            {
                result.DroppedMissCopies++;
            }
        }

        result.GatherMs = gatherWatch.ElapsedMilliseconds;
        if (pass != null)
        {
            result.Hits = ReadInt(ProductionApi.PassHits, pass);
            result.Misses = ReadInt(ProductionApi.PassMisses, pass);
            result.WeakFingerprints = ReadInt(ProductionApi.PassWeak, pass);
            result.FingerprintMs = ReadFloat(ProductionApi.PassFingerprintMs, pass);
            try
            {
                result.MissTiles = (string)ProductionApi.PassFormatMissTiles.Invoke(pass, null);
            }
            catch (TargetInvocationException exception)
            {
                result.MissTiles = "unavailable";
                Details.AppendLine("fingerprintMissTilesError=" + Describe(exception));
            }
        }

        if (result.DroppedMissCopies > 0)
        {
            result.BudgetHit = true;
            Details.AppendLine("geometryCopiesDropped=" + result.DroppedMissCopies +
                               " cap=" + MaxGeometryBuilds + " focusReserve=" + FocusReserve);
        }

        return result;
    }

    private static int FirstAgentType(HashSet<int> ids, int fallback)
    {
        if (ids != null)
            foreach (var id in ids) return id;
        return fallback;
    }

    private static bool TryDecision(object pass, int agentTypeId, out bool hit)
    {
        hit = false;
        if (pass == null || ProductionApi.PassTryGetDecision == null) return false;
        var args = new object[] { agentTypeId, false };
        var ok = (bool)ProductionApi.PassTryGetDecision.Invoke(pass, args);
        if (ok) hit = (bool)args[1];
        return ok;
    }

    private static string ReadComputedFingerprint(object pass, int agentTypeId)
    {
        if (pass == null || ProductionApi.PassFingerprints == null) return "unavailable";
        if (!(ProductionApi.PassFingerprints.GetValue(pass) is IDictionary map)) return "unavailable";
        if (!map.Contains(agentTypeId)) return "unavailable";
        return map[agentTypeId] is ulong value
            ? value.ToString("x16", CultureInfo.InvariantCulture)
            : "unavailable";
    }

    // ---------------------------------------------------------------- manifest read + compare

    /// <summary>One manifest entry, read from the JSON TEXT rather than through JsonUtility.</summary>
    /// <remarks>
    ///     WHY NOT JsonUtility. Measured in c6-parity-nowrite-before.txt: the production manifest class
    ///     (NavMeshTileFingerprintManifest, precompiled into Zombera.World.dll) read 143 entries from
    ///     fingerprints-6a1f04f9.json in the SAME run this probe reported manifestEntriesRead=0, while the same
    ///     document's lastPassComplete/lastPassUtc parsed correctly. JsonUtility returned the document with its
    ///     entry list dropped - the probe's row type lives in the runtime-compiled probe assembly, and the
    ///     serializer silently skips a generic list of a type it has no layout for. A measurement row must not
    ///     depend on that. This reader uses only string operations, and manifestFileTokens is an independent
    ///     count of the same file, so the two numbers cross-check each other instead of both trusting one parser.
    /// </remarks>
    private sealed class ManifestTextEntry
    {
        public string File;
        public string Fingerprint;
        public long Length;
        public long LastWriteUtcTicks;
    }

    private static int CountManifestFileTokens(string text) => CountToken(text, "\"file\":");

    private static int CountToken(string text, string token)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += token.Length;
        }

        return count;
    }

    /// <summary>Reads every entry block of a pretty-printed manifest. False only when an entry is malformed.</summary>
    private static bool TryReadManifest(
        string text, out Dictionary<string, ManifestTextEntry> entries, out string error)
    {
        entries = new Dictionary<string, ManifestTextEntry>(StringComparer.Ordinal);
        error = null;
        var index = 0;
        while (true)
        {
            var fileAt = text.IndexOf("\"file\":", index, StringComparison.Ordinal);
            if (fileAt < 0) break;
            var nextFileAt = text.IndexOf("\"file\":", fileAt + 6, StringComparison.Ordinal);
            var blockEnd = nextFileAt < 0 ? text.Length : nextFileAt;

            if (!TryReadString(text, fileAt, blockEnd, "file", out var file) ||
                !TryReadString(text, fileAt, blockEnd, "fingerprint", out var fingerprint) ||
                !TryReadLong(text, fileAt, blockEnd, "length", out var length) ||
                !TryReadLong(text, fileAt, blockEnd, "lastWriteUtcTicks", out var ticks))
            {
                error = "unreadable entry at " + fileAt.ToString(CultureInfo.InvariantCulture);
                return false;
            }

            entries[file] = new ManifestTextEntry
            {
                File = file,
                Fingerprint = fingerprint,
                Length = length,
                LastWriteUtcTicks = ticks
            };
            index = blockEnd;
        }

        return entries.Count > 0;
    }

    private static bool TryReadString(string text, int start, int end, string key, out string value)
    {
        value = null;
        var keyAt = text.IndexOf("\"" + key + "\":", start, Math.Max(0, end - start), StringComparison.Ordinal);
        if (keyAt < 0) return false;

        var quote = text.IndexOf('"', keyAt + key.Length + 3);
        if (quote < 0 || quote >= end) return false;

        var builder = new StringBuilder();
        for (var i = quote + 1; i < end; i++)
        {
            var character = text[i];
            if (character == '\\' && i + 1 < end)
            {
                i++;
                builder.Append(text[i] == 'n' ? '\n' : text[i]);
                continue;
            }

            if (character == '"')
            {
                value = builder.ToString();
                return true;
            }

            builder.Append(character);
        }

        return false;
    }

    private static bool TryReadLong(string text, int start, int end, string key, out long value)
    {
        value = 0;
        var keyAt = text.IndexOf("\"" + key + "\":", start, Math.Max(0, end - start), StringComparison.Ordinal);
        if (keyAt < 0) return false;

        var i = keyAt + key.Length + 3;
        while (i < end && (text[i] == ' ' || text[i] == '\t')) i++;
        var numberStart = i;
        if (i < end && (text[i] == '-' || text[i] == '+')) i++;
        while (i < end && text[i] >= '0' && text[i] <= '9') i++;
        if (i == numberStart) return false;

        return long.TryParse(text.Substring(numberStart, i - numberStart), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out value);
    }

    private static bool TryReadBool(string text, string key, out bool value)
    {
        value = false;
        var keyAt = text.IndexOf("\"" + key + "\":", StringComparison.Ordinal);
        if (keyAt < 0) return false;

        // ToJson(prettyPrint) writes a space after the colon, so the value never starts at the key offset.
        var i = keyAt + key.Length + 3;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) i++;
        if (string.CompareOrdinal(text, i, "true", 0, 4) == 0)
        {
            value = true;
            return true;
        }

        if (string.CompareOrdinal(text, i, "false", 0, 5) != 0) return false;
        value = false;
        return true;
    }

    /// <summary>
    ///     Reads the same manifest the production pass loaded (read-only) and records, per tile, whether the entry,
    ///     its fingerprint and the asset's file identity agree with what this pass computed.
    /// </summary>
    private static void AppendManifest(StreamingNavMeshTileService service, GatherResult gather)
    {
        var settingsHash = service.ResolveNavMeshCacheSettingsHashForDiagnostics()
            .ToString("x8", CultureInfo.InvariantCulture);
        var relative = ManifestFolderRelative + "/fingerprints-" + settingsHash + ".json";
        var path = Path.Combine(ProjectRoot, relative);
        Details.AppendLine("manifestPath=" + relative);
        Details.AppendLine("manifestPresent=" + File.Exists(path));
        var entries = new Dictionary<string, ManifestTextEntry>(StringComparer.Ordinal);
        var manifestFileTokens = 0;
        var manifestTextParse = "absent";
        var lastPassComplete = "absent";
        var lastPassUtc = "absent";
        if (File.Exists(path))
        {
            try
            {
                var text = File.ReadAllText(path);
                manifestFileTokens = CountManifestFileTokens(text);
                if (TryReadManifest(text, out entries, out var readError))
                {
                    manifestTextParse = "ok";
                    lastPassComplete = TryReadBool(text, "lastPassComplete", out var complete)
                        ? complete.ToString()
                        : "absent";
                    lastPassUtc = TryReadString(text, 0, text.Length, "lastPassUtc", out var utc)
                        ? utc
                        : "absent";
                }
                else
                {
                    manifestTextParse = "unreadable: " + (readError ?? "no entries");
                }
            }
            catch (Exception exception)
            {
                manifestTextParse = "unreadable: " + exception.GetType().Name + ": " + exception.Message;
            }

            Details.AppendLine("manifestLength=" + new FileInfo(path).Length);
            Details.AppendLine("manifestSha256=" + Sha256(path));
        }

        Details.AppendLine("manifestEntriesRead=" + entries.Count);
        Details.AppendLine("manifestFileTokens=" + manifestFileTokens);
        Details.AppendLine("manifestTextParse=" + manifestTextParse);
        if (entries.Count != manifestFileTokens) Details.AppendLine("manifestReadMismatch=true");
        Details.AppendLine("manifestLastPassComplete=" + lastPassComplete);
        Details.AppendLine("manifestLastPassUtc=" + lastPassUtc);

        var matches = 0;
        var fingerprintMismatches = 0;
        var entryAbsent = 0;
        var identityMismatches = 0;
        var assetAbsent = 0;
        var agentTypeId = service.PrimaryAgentTypeId;
        for (var i = 0; i < gather.Tiles.Count; i++)
        {
            var tile = gather.Tiles[i];
            var fileName = "tile_" + tile.Coord.X + "_" + tile.Coord.Z + "_a" + agentTypeId + "_" +
                           settingsHash + ".asset";
            var assetRelative = StreamingNavMeshTileService.NavMeshCacheFolderPath + "/" + fileName;
            var assetFile = Path.Combine(ProjectRoot, assetRelative);
            tile.AssetExists = File.Exists(assetFile);
            if (!tile.AssetExists) assetAbsent++;
            if (!entries.TryGetValue(fileName, out var entry))
            {
                entryAbsent++;
                continue;
            }

            tile.ManifestEntryPresent = true;
            tile.ManifestFingerprint = entry.Fingerprint ?? "absent";
            var assetInfo = tile.AssetExists ? new FileInfo(assetFile) : null;
            tile.ManifestIdentityMatch = assetInfo != null &&
                                         entry.Length == assetInfo.Length &&
                                         entry.LastWriteUtcTicks == assetInfo.LastWriteTimeUtc.Ticks;
            var fingerprintMatch = string.Equals(
                tile.ComputedFingerprint, tile.ManifestFingerprint, StringComparison.OrdinalIgnoreCase);
            if (fingerprintMatch) matches++;
            else fingerprintMismatches++;
            if (!tile.ManifestIdentityMatch) identityMismatches++;

            if (tile.Coord == Focus01 || tile.Coord == Focus11 || !tile.Hit)
                Details.AppendLine("tileManifest=" + CoordToken(tile.Coord) +
                                   " file=" + fileName +
                                   " entryPresent=true" +
                                   " computed=" + tile.ComputedFingerprint +
                                   " recorded=" + tile.ManifestFingerprint +
                                   " fingerprintMatch=" + (fingerprintMatch ? "true" : "false") +
                                   " assetExists=" + (tile.AssetExists ? "true" : "false") +
                                   " identityMatch=" + (tile.ManifestIdentityMatch ? "true" : "false"));
        }

        Details.AppendLine("manifestFingerprintMatches=" + matches +
                           " manifestFingerprintMismatches=" + fingerprintMismatches +
                           " manifestEntryAbsent=" + entryAbsent +
                           " manifestIdentityMismatches=" + identityMismatches +
                           " manifestAssetAbsent=" + assetAbsent);
        Details.AppendLine("manifestMembershipHits=" + (gather.Tiles.Count - entryAbsent) +
                           " of " + gather.Tiles.Count +
                           " (entry present; fingerprint is what proves a hit, see fingerprintProven)");
    }

    // ---------------------------------------------------------------- registry bins / PlanEdge limits

    private static void AppendRegistryBins(StreamingNavMeshTileService service, WorldTileContentIndex index)
    {
        var registry = typeof(StreamingNavMeshTileService).GetField("_blockerRegistry", PrivateInstance)
            ?.GetValue(service) as IList;
        var bins = typeof(StreamingNavMeshTileService).GetField("_blockerRegistryBins", PrivateInstance)
            ?.GetValue(service) as IDictionary;
        if (registry == null || bins == null)
        {
            Details.AppendLine("blockerRegistryRead=unavailable " +
                               "reason=private _blockerRegistry/_blockerRegistryBins not found");
            return;
        }

        var padding = Mathf.Max(0f, MovementGroundingSettings.Active.NavMeshTileBoundsPadding);
        var tileSize = index.TileSizeMeters > 0f ? index.TileSizeMeters : 1000f;
        var limitX = index.OriginXZ.x + tileSize + padding;   // tile (0,1)'s padded max X: 0 + 1000 + 16 = 1016
        var minXField = registry.Count > 0
            ? registry[0].GetType().GetField("MinX", BindingFlags.Instance | BindingFlags.Public)
            : null;

        Details.AppendLine("blockerRegistryRead=reflection");
        Details.AppendLine("blockerRegistryEntries=" + registry.Count);
        Details.AppendLine("paddedLimitX=" + F(limitX));
        Details.AppendLine("blockerRegistryMinXAtLimit=" + CountMinX(registry, minXField, limitX, null));
        Details.AppendLine("blockerRegistryMinXEq1016=" + CountMinX(registry, minXField, 1016f, null));

        var bin = bins[new WorldTileCoord(0, 1)] as IList;
        Details.AppendLine("blockerBin01Count=" + (bin != null ? bin.Count : -1));
        Details.AppendLine("blockerBin01MinXAtLimit=" + CountMinX(registry, minXField, limitX, bin));
        Details.AppendLine("blockerBin01MinXEq1016=" + CountMinX(registry, minXField, 1016f, bin));
    }

    private static int CountMinX(IList registry, FieldInfo minXField, float value, IList bin)
    {
        if (registry == null || minXField == null) return -1;
        var count = 0;
        var total = bin != null ? bin.Count : registry.Count;
        for (var i = 0; i < total; i++)
        {
            var index = bin != null ? (int)bin[i] : i;
            if (index < 0 || index >= registry.Count) continue;
            if (minXField.GetValue(registry[index]) is float minX && minX == value) count++;
        }

        return count;
    }

    private static void AppendPlanEdgeLimits(WorldTileContentIndex index)
    {
        var boxes = UnityEngine.Object.FindObjectsByType<BoxCollider>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        var padding = Mathf.Max(0f, MovementGroundingSettings.Active.NavMeshTileBoundsPadding);
        var tileSize = index.TileSizeMeters > 0f ? index.TileSizeMeters : 1000f;
        var matrix = new float[16];
        var byTile = new Dictionary<WorldTileCoord, int>();
        var scanned = 0;
        var limitBoxes = 0;
        var listed = 0;
        for (var i = 0; i < boxes.Length; i++)
        {
            var box = boxes[i];
            if (box == null || box.transform.name != "PlanEdges") continue;
            scanned++;
            var transform = box.transform;
            for (var f = 0; f < 16; f++) matrix[f] = transform.localToWorldMatrix[f];
            NavMeshBlockerRegistryRules.TransformLocalBoxAabb(
                box.center.x, box.center.y, box.center.z,
                Mathf.Abs(box.size.x) * 0.5f, Mathf.Abs(box.size.y) * 0.5f, Mathf.Abs(box.size.z) * 0.5f,
                matrix, out var minX, out _, out var minZ, out var maxX, out _, out var maxZ);
            var limits = DescribeLimits(minX, maxX, minZ, maxZ, index.OriginXZ, tileSize, padding);
            if (limits == "none") continue;

            limitBoxes++;
            AddClosedSpan(byTile, minX, maxX, minZ, maxZ, index.OriginXZ, tileSize, padding);
            if (listed >= MaxListedBoxes) continue;
            listed++;
            Details.AppendLine("planEdgeLimitBox=" + box.name +
                               " parent=" + (transform.parent != null ? transform.parent.name : "-") +
                               " minX=" + F(minX) + " maxX=" + F(maxX) + " minZ=" + F(minZ) + " maxZ=" + F(maxZ) +
                               " limits=" + limits);
        }

        Details.AppendLine("planEdgeBoxesScanned=" + scanned);
        Details.AppendLine("planEdgeLimitBoxes=" + limitBoxes);
        Details.AppendLine("planEdgeLimitBoxListed=" + listed);
        Details.AppendLine("planEdgeLimitTileCount=" + byTile.Count);
        NameBuffer.Clear();
        foreach (var pair in byTile) NameBuffer.Add(CoordToken(pair.Key) + "=" + pair.Value);
        NameBuffer.Sort(StringComparer.Ordinal);
        for (var i = 0; i < NameBuffer.Count; i++) Details.AppendLine("planEdgeLimitTile=" + NameBuffer[i]);
    }

    private static void AddClosedSpan(
        Dictionary<WorldTileCoord, int> byTile, float minX, float maxX, float minZ, float maxZ,
        Vector2 origin, float tileSize, float padding)
    {
        var minTileX = ClosedLowerTile(minX - padding, origin.x, tileSize);
        var maxTileX = UpperTile(maxX + padding, origin.x, tileSize);
        var minTileZ = ClosedLowerTile(minZ - padding, origin.y, tileSize);
        var maxTileZ = UpperTile(maxZ + padding, origin.y, tileSize);
        var span = (long)(maxTileX - minTileX + 1) * (maxTileZ - minTileZ + 1);
        if (span > NavMeshBlockerRegistryRules.MaxBinsPerCollider)
        {
            minTileX = maxTileX = UpperTile(minX, origin.x, tileSize);
            minTileZ = maxTileZ = UpperTile(minZ, origin.y, tileSize);
        }

        for (var x = minTileX; x <= maxTileX; x++)
            for (var z = minTileZ; z <= maxTileZ; z++)
            {
                var coord = new WorldTileCoord(x, z);
                byTile[coord] = byTile.TryGetValue(coord, out var n) ? n + 1 : 1;
            }
    }

    private static string DescribeLimits(
        float minX, float maxX, float minZ, float maxZ, Vector2 origin, float tileSize, float padding)
    {
        var builder = new StringBuilder(64);
        AppendLimit(builder, "minX", minX, origin.x, tileSize, padding);
        AppendLimit(builder, "maxX", maxX, origin.x, tileSize, padding);
        AppendLimit(builder, "minZ", minZ, origin.y, tileSize, padding);
        AppendLimit(builder, "maxZ", maxZ, origin.y, tileSize, padding);
        return builder.Length == 0 ? "none" : builder.ToString();
    }

    private static void AppendLimit(
        StringBuilder builder, string axis, float value, float origin, float tileSize, float padding)
    {
        if (!(tileSize > 0f)) return;
        double v = value, o = origin, p = padding, t = tileSize;
        var high = (v - o - p) / t;
        if (high == Math.Floor(high))
            AppendPart(builder, axis + "@maxTile" + ((long)high - 1).ToString(CultureInfo.InvariantCulture));
        var low = (v - o + p) / t;
        if (low == Math.Floor(low))
            AppendPart(builder, axis + "@minTile" + ((long)low).ToString(CultureInfo.InvariantCulture));
    }

    private static void AppendPart(StringBuilder builder, string part)
    {
        if (builder.Length > 0) builder.Append(';');
        builder.Append(part);
    }

    private static int ClosedLowerTile(float value, float origin, float tileSize)
    {
        var quotient = (value - origin) / (double)tileSize;
        var tile = Math.Floor(quotient);
        if (tile == quotient) tile -= 1d;
        return ClampTile(tile);
    }

    private static int UpperTile(float value, float origin, float tileSize) =>
        ClampTile(Math.Floor((value - origin) / (double)tileSize));

    private static int ClampTile(double tile)
    {
        if (tile < -1000000d) return -1000000;
        if (tile > 1000000d) return 1000000;
        return (int)tile;
    }

    // ---------------------------------------------------------------- geometry (in memory only)

    private sealed class GeometryResult
    {
        public bool Passed = true;
        public bool BudgetHit;
        public int Compared;
        public int FocusBuilt;
    }

    /// <summary>
    ///     For every MISS and always for (0,1) and (1,1): build the tile in memory with the production build
    ///     settings, and compare triangle count, sorted vertices, sorted triangle hashes and XZ/3D area with the
    ///     cached tile loaded read-only. No asset is created; the built object is destroyed.
    /// </summary>
    private static GeometryResult AppendGeometry(
        StreamingNavMeshTileService service, GatherResult gather, System.Diagnostics.Stopwatch elapsed)
    {
        var result = new GeometryResult();
        var candidates = new List<WorldTileCoord>();
        // Focus first: the cap must never cost (0,1)/(1,1) their required build.
        AddCandidate(candidates, Focus01);
        AddCandidate(candidates, Focus11);
        for (var i = 0; i < gather.MissCoords.Count; i++) AddCandidate(candidates, gather.MissCoords[i]);
        Details.AppendLine("geometryCandidates=" + candidates.Count +
                           " cap=" + MaxGeometryBuilds +
                           " focusRequired=" + CoordToken(Focus01) + ";" + CoordToken(Focus11));
        Details.AppendLine("bytesCompared=false reason=NavMeshData has no public byte serialisation, and " +
                           "AssetDatabase.CreateAsset would write under Assets/");
        Details.AppendLine("geometryRegistration=temporary addRemovePerMeasurement=true " +
                           "reason=no read-only triangulation API for an unregistered NavMeshData; " +
                           "the built object is never left registered and is DestroyImmediate'd");

        var builds = 0;
        var agentTypeId = service.PrimaryAgentTypeId;
        for (var i = 0; i < candidates.Count; i++)
        {
            var coord = candidates[i];
            if (builds >= MaxGeometryBuilds || elapsed.Elapsed.TotalSeconds > TotalBudgetSeconds)
            {
                result.BudgetHit = true;
                Details.AppendLine("geometrySkipped=" + CoordToken(coord) + " reason=budget builds=" + builds);
                result.Passed = false;
                continue;
            }

            if (!gather.GeometrySources.TryGetValue(coord, out var sources) ||
                !gather.GeometryBounds.TryGetValue(coord, out var bounds))
            {
                Details.AppendLine("tileBuild=" + CoordToken(coord) + " absent=true reason=noCopiedSources");
                result.Passed = false;
                continue;
            }

            var cached = LoadCachedTile(service, coord, agentTypeId, out var resourcePath, out var loadError);
            if (cached == null)
            {
                Details.AppendLine("tileBuild=" + CoordToken(coord) + " cached=absent resource=" + resourcePath +
                                   " error=" + (loadError ?? "null"));
                result.Passed = false;
                continue;
            }

            if (!MeasureIsolated(cached, out var cachedSnapshot, out var cachedError))
            {
                Details.AppendLine("tileBuild=" + CoordToken(coord) + " cachedMeasure=failed error=" + cachedError);
                result.Passed = false;
                continue;
            }

            builds++;
            NavMeshData built = null;
            TriSnapshot builtSnapshot = null;
            var buildMs = 0f;
            try
            {
                built = BuildInMemory(sources, bounds, agentTypeId, out buildMs);
                if (built == null)
                {
                    Details.AppendLine("tileBuild=" + CoordToken(coord) + " built=null");
                    result.Passed = false;
                    continue;
                }

                if (!MeasureIsolated(built, out builtSnapshot, out var buildError))
                {
                    Details.AppendLine("tileBuild=" + CoordToken(coord) + " builtMeasure=failed error=" + buildError);
                    result.Passed = false;
                    continue;
                }
            }
            finally
            {
                if (built != null) UnityEngine.Object.DestroyImmediate(built);
            }

            var triangleCountEqual = builtSnapshot.TriangleCount == cachedSnapshot.TriangleCount;
            var verticesEqual = SortedVerticesEqual(builtSnapshot, cachedSnapshot);
            var triangleHashesEqual = LongsEqual(
                builtSnapshot.SortedTriangleHashes, cachedSnapshot.SortedTriangleHashes);
            var areasEqual = IntsEqual(builtSnapshot.SortedAreas, cachedSnapshot.SortedAreas);
            var areaEqual = Mathf.Abs(builtSnapshot.AreaXzM2 - cachedSnapshot.AreaXzM2) <= 0.01f &&
                            Mathf.Abs(builtSnapshot.Area3dM2 - cachedSnapshot.Area3dM2) <= 0.01f;
            var match = triangleCountEqual && verticesEqual && triangleHashesEqual && areaEqual;
            result.Compared++;
            if (!match) result.Passed = false;
            if (coord == Focus01 || coord == Focus11) result.FocusBuilt++;

            Details.AppendLine("tileBuild=" + CoordToken(coord) +
                               " agent=" + agentTypeId +
                               " sources=" + sources.Count +
                               " buildMs=" + F(buildMs) +
                               " sourceBounds=" + FormatBounds(bounds) +
                               " cachedSourceBounds=" + FormatBounds(cached.sourceBounds) +
                               " cachedBoundsMatch=" + (CachedBoundsMatch(cached.sourceBounds, bounds) ? "true" : "false"));
            Details.AppendLine("tileBuild=" + CoordToken(coord) +
                               " builtTriangles=" + builtSnapshot.TriangleCount +
                               " cachedTriangles=" + cachedSnapshot.TriangleCount +
                               " triangleCountEqual=" + (triangleCountEqual ? "true" : "false") +
                               " sortedVertexPositionsEqual=" + (verticesEqual ? "true" : "false") +
                               " sortedTriangleHashMultisetEqual=" + (triangleHashesEqual ? "true" : "false") +
                               " areasMultisetEqual=" + (areasEqual ? "true" : "false") +
                               " areaEqual=" + (areaEqual ? "true" : "false"));
            Details.AppendLine("tileBuildArea=" + CoordToken(coord) +
                               " builtAreaXzM2=" + F(builtSnapshot.AreaXzM2) +
                               " cachedAreaXzM2=" + F(cachedSnapshot.AreaXzM2) +
                               " builtArea3dM2=" + F(builtSnapshot.Area3dM2) +
                               " cachedArea3dM2=" + F(cachedSnapshot.Area3dM2));
            Details.AppendLine("tileBuildHash=" + CoordToken(coord) +
                               " builtSetHash=" + builtSnapshot.SortedSetHash.ToString("x16") +
                               " cachedSetHash=" + cachedSnapshot.SortedSetHash.ToString("x16") +
                               " match=" + (match ? "true" : "false"));
        }

        if (result.FocusBuilt < 2)
        {
            Details.AppendLine("geometryFocusBuilt=" + result.FocusBuilt + " required=2");
            if (!result.BudgetHit) result.Passed = false;
        }

        Details.AppendLine("geometryCompared=" + result.Compared +
                           " geometryPassed=" + (result.Passed ? "true" : "false"));
        return result;
    }

    private static void AddCandidate(List<WorldTileCoord> candidates, WorldTileCoord coord)
    {
        for (var i = 0; i < candidates.Count; i++) if (candidates[i] == coord) return;
        candidates.Add(coord);
    }

    private static NavMeshData LoadCachedTile(
        StreamingNavMeshTileService service, WorldTileCoord coord, int agentTypeId,
        out string resourcePath, out string error)
    {
        error = null;
        resourcePath = "unavailable";
        try
        {
            resourcePath = (string)ProductionApi.BuildCacheResourcePath.Invoke(
                service, new object[] { coord, agentTypeId });
        }
        catch (TargetInvocationException exception)
        {
            error = Describe(exception);
            return null;
        }

        // READ-ONLY: Resources.Load reads the imported asset; it does not use AssetDatabase and cannot write.
        var cached = Resources.Load<NavMeshData>(resourcePath);
        if (cached == null) error = "Resources.Load returned null";
        return cached;
    }

    private static NavMeshData BuildInMemory(
        List<NavMeshBuildSource> sources, Bounds bounds, int agentTypeId, out float buildMs)
    {
        var settings = NavMesh.GetSettingsByID(agentTypeId);
        MovementGroundingSettings.Active.ApplyNavMeshBuildSettings(ref settings);
        var started = Time.realtimeSinceStartup;
        // NOT AssetDatabase.CreateAsset: this object lives in memory only and is destroyed by the caller.
        var data = NavMeshBuilder.BuildNavMeshData(
            settings, sources, bounds, Vector3.zero, Quaternion.identity);
        buildMs = (Time.realtimeSinceStartup - started) * 1000f;
        return data;
    }

    /// <summary>
    ///     Reads one NavMeshData's triangles. There is no public read-only triangulation API for an UNREGISTERED
    ///     NavMeshData, so it is registered for exactly one CalculateTriangulation call and removed in a finally.
    ///     It is never persisted, never left registered, and the live NavMesh is verified empty afterwards.
    /// </summary>
    private static bool MeasureIsolated(NavMeshData data, out TriSnapshot snapshot, out string error)
    {
        snapshot = null;
        error = null;
        if (data == null)
        {
            error = "null data";
            return false;
        }

        var before = CaptureTriangulation();
        if (before.TriangleCount != 0)
        {
            error = "live NavMesh is not empty before the measurement (" + before.TriangleCount + " triangles)";
            return false;
        }

        NavMeshDataInstance instance = default;
        var added = false;
        try
        {
            instance = NavMesh.AddNavMeshData(data);
            if (!instance.valid)
            {
                error = "NavMesh.AddNavMeshData returned an invalid instance";
                return false;
            }

            added = true;
            snapshot = CaptureTriangulation();
            if (snapshot.TriangleCount > MaxTrianglesPerSnapshot)
            {
                error = "triangulation exceeds the snapshot cap (" + snapshot.TriangleCount + ")";
                snapshot = null;
                return false;
            }
        }
        finally
        {
            if (added && instance.valid) instance.Remove();
        }

        var after = CaptureTriangulation();
        if (after.TriangleCount != 0)
        {
            error = "live NavMesh was not restored after the measurement (" + after.TriangleCount + " triangles)";
            return false;
        }

        return true;
    }

    private static bool CachedBoundsMatch(Bounds cached, Bounds expected)
    {
        const float toleranceMeters = 1f;
        return Mathf.Abs(cached.center.x - expected.center.x) <= toleranceMeters
               && Mathf.Abs(cached.center.y - expected.center.y) <= toleranceMeters
               && Mathf.Abs(cached.center.z - expected.center.z) <= toleranceMeters
               && Mathf.Abs(cached.size.x - expected.size.x) <= toleranceMeters
               && Mathf.Abs(cached.size.z - expected.size.z) <= toleranceMeters;
    }

    // ---------------------------------------------------------------- order test

    private static EditorJobResult RunOrderTest(int x, int z)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        Details.Clear();
        Details.AppendLine("job=navmesh c6 source-order test (no-write)");
        Details.AppendLine("coord=" + x + "," + z);
        Details.AppendLine("utc=" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        _outputFile = "c6-order-" + x + "_" + z + ".txt";
        _result = "FAIL";
        _resultReason = null;
        _cacheBefore = null;
        _cacheChecked = false;
        _cacheTouched = 0;
        try
        {
            return RunOrderTestPass(new WorldTileCoord(x, z), started);
        }
        catch (Exception exception)
        {
            return Finish(false, exception.GetType().Name + ": " + exception.Message);
        }
    }

    private static EditorJobResult RunOrderTestPass(WorldTileCoord coord, System.Diagnostics.Stopwatch elapsed)
    {
        _activeTerrainScope = null;
        var worldDirtyAtEntry = LoadedSceneDirty(WorldScenePath);
        Details.AppendLine("worldDirtyAtEntry=" + worldDirtyAtEntry);
        if (worldDirtyAtEntry)
            return Finish(false, "REFUSE sceneDirtyAtEntry: World.unity has unsaved changes; reopen it without saving");
        Details.AppendLine("dirtyClearedBefore=" + SceneDirtiness.ClearForTests("navmesh c6: before order test"));
        var sceneError = EnsureWorldActive(out var sceneNote);
        Details.AppendLine("sceneOpened=" + sceneNote);
        Details.AppendLine("openScenes=" + DescribeOpenScenes());
        if (sceneError != null) return Finish(false, sceneError);

        var reflectionError = ProductionApi.Resolve();
        if (reflectionError != null) return Finish(false, "REFUSE reflectionIncomplete: " + reflectionError);

        _activeTerrainScope = TerrainActivationScope.TryActivateAll(out var activationError);
        if (_activeTerrainScope == null) return Finish(false, activationError);
        Details.AppendLine(_activeTerrainScope.Describe());

        var backend = FindBackend();
        var catalog = backend != null ? backend.TileCatalog : null;
        if (catalog == null) return Finish(false, "no WorldBuilderService with a TileCatalog");
        if (!catalog.TryGetTile(coord, out var info)) return Finish(false, "catalog has no tile " + coord);
        var service = PickServiceForBackend(backend);
        if (service == null) return Finish(false, "no StreamingNavMeshTileService in the backend's scene");
        if (info.Terrain == null) return Finish(false, "tile " + coord + " has no terrain");

        var cacheBefore = WatchedSnapshot.Capture(out var cacheError);
        if (cacheBefore == null) return Finish(false, "REFUSE cacheGuard: " + cacheError);
        _cacheBefore = cacheBefore;
        var liveBefore = CaptureTriangulation();
        Details.AppendLine("liveNavMeshTrianglesBeforeClear=" + liveBefore.TriangleCount);
        NavMesh.RemoveAllNavMeshData();
        Details.AppendLine("liveNavMeshCleared=true");

        ProductionApi.EnsureSceneObjectCachesFresh.Invoke(service, new object[] { true });
        Bounds bounds;
        List<NavMeshBuildSource> sources;
        try
        {
            bounds = (Bounds)ProductionApi.BuildTileBounds.Invoke(
                service, new object[] { info.Terrain, info.WorldRectXZ });
            sources = (List<NavMeshBuildSource>)ProductionApi.BuildNavMeshSources.Invoke(
                service, new object[] { info.Terrain, bounds, info.Coord });
        }
        catch (TargetInvocationException exception)
        {
            return Finish(false, "REFUSE sourceGatherFailed: " + Describe(exception));
        }

        if (sources == null || sources.Count == 0) return Finish(false, "source gather returned no sources");
        var normal = new List<NavMeshBuildSource>(sources);
        var reversed = new List<NavMeshBuildSource>(normal);
        reversed.Reverse();
        var agentTypeIds = (HashSet<int>)ProductionApi.CollectAgentTypeIds.Invoke(service, null);
        var agentTypeId = FirstAgentType(agentTypeIds, service.PrimaryAgentTypeId);

        Details.AppendLine("scene=" + SceneManager.GetActiveScene().name);
        Details.AppendLine("tileState=" + info.State);
        Details.AppendLine("agent=" + agentTypeId);
        Details.AppendLine("sources=" + normal.Count + " reversed=" + reversed.Count);
        Details.AppendLine("registryOnlySources=" + service.LastRegistryOnlySourceCount);
        Details.AppendLine("tileBounds=" + FormatBounds(bounds));
        Details.AppendLine("sourceMultisetEqual=" + SourceMultisetsEqual(normal, reversed));

        // The production fingerprint is order-independent by construction (perSource is sorted). Prove it on this
        // tile with two single-tile production passes - no bake, no manifest write.
        var fingerprintOrderEqual = FingerprintOrderEqual(service, coord, bounds, normal, reversed, agentTypeId);

        if (elapsed.Elapsed.TotalSeconds > TotalBudgetSeconds)
        {
            _result = "BUDGET";
            _resultReason = "RESULT=BUDGET: the stated budget was reached before the builds";
            return Finish(false, _resultReason);
        }

        var normalBuild = BuildInMemory(normal, bounds, agentTypeId, out var normalMs);
        if (normalBuild == null) return Finish(false, "NavMeshBuilder.BuildNavMeshData returned null (normal)");
        TriSnapshot normalSnapshot;
        string measureError;
        try
        {
            if (!MeasureIsolated(normalBuild, out normalSnapshot, out measureError))
                return Finish(false, "normal build measurement failed: " + measureError);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(normalBuild);
        }

        if (elapsed.Elapsed.TotalSeconds > TotalBudgetSeconds)
        {
            _result = "BUDGET";
            _resultReason = "RESULT=BUDGET: the stated budget was reached before the reversed build";
            return Finish(false, _resultReason);
        }

        var reversedBuild = BuildInMemory(reversed, bounds, agentTypeId, out var reversedMs);
        if (reversedBuild == null) return Finish(false, "NavMeshBuilder.BuildNavMeshData returned null (reversed)");
        TriSnapshot reversedSnapshot;
        try
        {
            if (!MeasureIsolated(reversedBuild, out reversedSnapshot, out measureError))
                return Finish(false, "reversed build measurement failed: " + measureError);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(reversedBuild);
        }

        var cached = LoadCachedTile(service, coord, agentTypeId, out var resourcePath, out var loadError);
        var cachedMatched = false;
        var cachedSnapshot = new TriSnapshot();
        if (cached == null)
        {
            Details.AppendLine("cachedTile=absent resource=" + resourcePath + " error=" + (loadError ?? "null"));
        }
        else if (!MeasureIsolated(cached, out cachedSnapshot, out measureError))
        {
            Details.AppendLine("cachedTile=unmeasurable error=" + measureError);
        }
        else
        {
            cachedMatched = normalSnapshot.TriangleCount == cachedSnapshot.TriangleCount &&
                            SortedVerticesEqual(normalSnapshot, cachedSnapshot) &&
                            LongsEqual(normalSnapshot.SortedTriangleHashes, cachedSnapshot.SortedTriangleHashes) &&
                            Mathf.Abs(normalSnapshot.AreaXzM2 - cachedSnapshot.AreaXzM2) <= 0.01f &&
                            Mathf.Abs(normalSnapshot.Area3dM2 - cachedSnapshot.Area3dM2) <= 0.01f;
        }

        var triangleCountEqual = normalSnapshot.TriangleCount == reversedSnapshot.TriangleCount;
        var verticesEqual = SortedVerticesEqual(normalSnapshot, reversedSnapshot);
        var hashesEqual = LongsEqual(
            normalSnapshot.SortedTriangleHashes, reversedSnapshot.SortedTriangleHashes);
        var areasEqual = IntsEqual(normalSnapshot.SortedAreas, reversedSnapshot.SortedAreas);
        var areaEqual = Mathf.Abs(normalSnapshot.AreaXzM2 - reversedSnapshot.AreaXzM2) <= 0.01f &&
                        Mathf.Abs(normalSnapshot.Area3dM2 - reversedSnapshot.Area3dM2) <= 0.01f;
        var orderIndependent = triangleCountEqual && verticesEqual && hashesEqual && areaEqual;

        Details.AppendLine("normal.buildMs=" + F(normalMs));
        Details.AppendLine("normal.triangulationTriangles=" + normalSnapshot.TriangleCount);
        Details.AppendLine("normal.walkableAreaXzM2=" + F(normalSnapshot.AreaXzM2));
        Details.AppendLine("normal.triArea3dM2=" + F(normalSnapshot.Area3dM2));
        Details.AppendLine("normal.sortedTriangleSetHash=" + normalSnapshot.SortedSetHash.ToString("x16"));
        Details.AppendLine("reversed.buildMs=" + F(reversedMs));
        Details.AppendLine("reversed.triangulationTriangles=" + reversedSnapshot.TriangleCount);
        Details.AppendLine("reversed.walkableAreaXzM2=" + F(reversedSnapshot.AreaXzM2));
        Details.AppendLine("reversed.triArea3dM2=" + F(reversedSnapshot.Area3dM2));
        Details.AppendLine("reversed.sortedTriangleSetHash=" + reversedSnapshot.SortedSetHash.ToString("x16"));
        Details.AppendLine("cached.triangulationTriangles=" + cachedSnapshot.TriangleCount);
        Details.AppendLine("cached.walkableAreaXzM2=" + F(cachedSnapshot.AreaXzM2));
        Details.AppendLine("cachedMatchesNormalBuild=" + (cachedMatched ? "true" : "false"));
        Details.AppendLine("triangleCountEqual=" + (triangleCountEqual ? "true" : "false"));
        Details.AppendLine("sortedVertexPositionsEqual=" + (verticesEqual ? "true" : "false"));
        Details.AppendLine("sortedTriangleHashMultisetEqual=" + (hashesEqual ? "true" : "false"));
        Details.AppendLine("areasMultisetEqual=" + (areasEqual ? "true" : "false"));
        Details.AppendLine("areaEqual=" + (areaEqual ? "true" : "false"));
        Details.AppendLine("fingerprintOrderEqual=" + (fingerprintOrderEqual ? "true" : "false"));
        Details.AppendLine("bytesCompared=false reason=NavMeshData has no public byte serialisation, and " +
                           "AssetDatabase.CreateAsset would write under Assets/");
        Details.AppendLine("geometryRegistration=temporary addRemovePerMeasurement=true " +
                           "reason=no read-only triangulation API for an unregistered NavMeshData; the built " +
                           "object is never left registered and is DestroyImmediate'd");
        Details.AppendLine("verdict=" + (orderIndependent ? "orderIndependent" : "ORDER_DEPENDENT"));
        Details.AppendLine("liveNavMeshTrianglesAfterGeometry=" + CaptureTriangulation().TriangleCount);

        var touched = CheckCacheGuard();

        var ok = touched == 0 && orderIndependent && cachedMatched;
        _result = ok ? "PASS" : "FAIL";
        if (!ok)
            _resultReason = touched != 0
                ? "REFUSE cacheTouched: " + touched + " file(s) under the tile/manifest output folders changed"
                : !orderIndependent
                    ? "REFUSE orderDependent: reversing the sources changed the built signature"
                    : "REFUSE cachedMismatch: the normal in-memory build does not match the cached tile";
        Details.AppendLine("probeElapsedMs=" + elapsed.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture));
        return Finish(ok, ok ? null : _resultReason);
    }

    /// <summary>Two single-tile production fingerprint passes, normal vs reversed; no manifest write.</summary>
    private static bool FingerprintOrderEqual(
        StreamingNavMeshTileService service, WorldTileCoord coord, Bounds bounds,
        List<NavMeshBuildSource> normal, List<NavMeshBuildSource> reversed, int agentTypeId)
    {
        try
        {
            var passA = ProductionApi.PassBegin.Invoke(null, new object[] { service });
            var setA = new HashSet<int> { agentTypeId };
            ProductionApi.PassBeginTile.Invoke(passA, new object[] { coord, bounds, normal, setA });
            var hashA = ReadComputedFingerprint(passA, agentTypeId);

            var passB = ProductionApi.PassBegin.Invoke(null, new object[] { service });
            var setB = new HashSet<int> { agentTypeId };
            ProductionApi.PassBeginTile.Invoke(passB, new object[] { coord, bounds, reversed, setB });
            var hashB = ReadComputedFingerprint(passB, agentTypeId);
            Details.AppendLine("fingerprintOrderA=" + hashA + " fingerprintOrderB=" + hashB);
            return hashA == hashB;
        }
        catch (Exception exception)
        {
            Details.AppendLine("fingerprintOrderError=" + DescribeException(exception));
            return false;
        }
    }

    // ---------------------------------------------------------------- cache guard

    /// <summary>
    ///     Every file under the two output folders, with mtime ticks, length and sha256. Read-only; the comparison
    ///     is what proves the pass wrote nothing there.
    /// </summary>
    private sealed class WatchedSnapshot
    {
        private readonly Dictionary<string, WatchedFile> _files;

        private WatchedSnapshot(Dictionary<string, WatchedFile> files)
        {
            _files = files;
        }

        public int Count => _files.Count;
        public long TotalBytes { get; private set; }

        public static WatchedSnapshot Capture(out string error)
        {
            error = null;
            var files = new Dictionary<string, WatchedFile>(StringComparer.OrdinalIgnoreCase);
            try
            {
                AddFolder(files, Path.Combine(ProjectRoot, StreamingNavMeshTileService.NavMeshCacheFolderPath));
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
                files[path] = new WatchedFile(
                    info.LastWriteTimeUtc.Ticks, info.Length, Sha256(path));
            }
        }

        /// <summary>Returns the number of files added, removed, re-timed, resized or re-hashed, logging each.</summary>
        public static int Compare(WatchedSnapshot before, WatchedSnapshot after)
        {
            var touched = 0;
            foreach (var pair in before._files)
            {
                if (!after._files.TryGetValue(pair.Key, out var now))
                {
                    touched++;
                    if (touched <= MaxListedFiles) Details.AppendLine("cacheTouchedFile=-" + pair.Key);
                    continue;
                }

                if (now.Ticks == pair.Value.Ticks && now.Length == pair.Value.Length &&
                    string.Equals(now.Sha256, pair.Value.Sha256, StringComparison.Ordinal))
                    continue;
                touched++;
                if (touched <= MaxListedFiles)
                    Details.AppendLine("cacheTouchedFile=~" + pair.Key +
                                       " mtimeBefore=" + pair.Value.Ticks + " mtimeAfter=" + now.Ticks +
                                       " lenBefore=" + pair.Value.Length + " lenAfter=" + now.Length +
                                       " shaBefore=" + Short(pair.Value.Sha256) + " shaAfter=" + Short(now.Sha256));
            }

            foreach (var pair in after._files)
                if (!before._files.ContainsKey(pair.Key))
                {
                    touched++;
                    if (touched <= MaxListedFiles) Details.AppendLine("cacheTouchedFile=+" + pair.Key);
                }

            if (touched > MaxListedFiles) Details.AppendLine("cacheTouchedFileListTruncated=" + touched);
            return touched;
        }

        private readonly struct WatchedFile
        {
            public readonly long Ticks;
            public readonly long Length;
            public readonly string Sha256;

            public WatchedFile(long ticks, long length, string sha256)
            {
                Ticks = ticks;
                Length = length;
                Sha256 = sha256 ?? string.Empty;
            }
        }
    }

    // ---------------------------------------------------------------- triangulation snapshot

    private sealed class TriSnapshot
    {
        public int TriangleCount;
        public long[] SortedTriangleHashes = Array.Empty<long>();
        public Vector3[] SortedVertices = Array.Empty<Vector3>();
        public int[] SortedAreas = Array.Empty<int>();
        public float AreaXzM2;
        public float Area3dM2;
        public ulong SortedSetHash;
    }

    private static TriSnapshot CaptureTriangulation()
    {
        var triangulation = NavMesh.CalculateTriangulation();
        var vertices = triangulation.vertices ?? Array.Empty<Vector3>();
        var indices = triangulation.indices ?? Array.Empty<int>();
        var areas = triangulation.areas ?? Array.Empty<int>();
        var count = indices.Length / 3;
        var snapshot = new TriSnapshot
        {
            TriangleCount = count,
            SortedTriangleHashes = new long[count],
            SortedVertices = new Vector3[count * 3],
            SortedAreas = new int[areas.Length]
        };
        Array.Copy(areas, snapshot.SortedAreas, areas.Length);
        Array.Sort(snapshot.SortedAreas);
        for (var t = 0; t < count; t++)
        {
            var a = vertices[indices[t * 3]];
            var b = vertices[indices[t * 3 + 1]];
            var c = vertices[indices[t * 3 + 2]];
            SortVertices(ref a, ref b, ref c);
            snapshot.SortedVertices[t * 3] = a;
            snapshot.SortedVertices[t * 3 + 1] = b;
            snapshot.SortedVertices[t * 3 + 2] = c;
            snapshot.SortedTriangleHashes[t] = (long)HashTriangle(a, b, c);
            var cross = Vector3.Cross(b - a, c - a);
            snapshot.Area3dM2 += cross.magnitude * 0.5f;
            snapshot.AreaXzM2 += Mathf.Abs(cross.y) * 0.5f;
        }

        Array.Sort(snapshot.SortedTriangleHashes);
        Array.Sort(snapshot.SortedVertices, VectorComparer.Instance);
        snapshot.SortedSetHash = HashSortedTriangles(snapshot.SortedTriangleHashes);
        return snapshot;
    }

    private static void SortVertices(ref Vector3 a, ref Vector3 b, ref Vector3 c)
    {
        if (Compare(a, b) > 0) Swap(ref a, ref b);
        if (Compare(b, c) > 0) Swap(ref b, ref c);
        if (Compare(a, b) > 0) Swap(ref a, ref b);
    }

    private static void Swap(ref Vector3 left, ref Vector3 right)
    {
        var temp = left;
        left = right;
        right = temp;
    }

    private static int Compare(Vector3 left, Vector3 right)
    {
        var value = left.x.CompareTo(right.x);
        if (value != 0) return value;
        value = left.y.CompareTo(right.y);
        return value != 0 ? value : left.z.CompareTo(right.z);
    }

    private static ulong HashTriangle(Vector3 a, Vector3 b, Vector3 c) =>
        Fold(Fold(Fold(14695981039346656037UL, a), b), c);

    private static ulong Fold(ulong hash, Vector3 value) => Fold(Fold(Fold(hash, value.x), value.y), value.z);

    private static ulong Fold(ulong hash, float value) =>
        unchecked((hash ^ (uint)BitConverter.SingleToInt32Bits(value)) * 1099511628211UL);

    private static ulong HashSortedTriangles(long[] values)
    {
        var hash = 14695981039346656037UL;
        for (var i = 0; i < values.Length; i++) hash = unchecked((hash ^ (ulong)values[i]) * 1099511628211UL);
        return hash;
    }

    private static bool SortedVerticesEqual(TriSnapshot a, TriSnapshot b)
    {
        if (a.SortedVertices.Length != b.SortedVertices.Length) return false;
        for (var i = 0; i < a.SortedVertices.Length; i++)
        {
            var left = a.SortedVertices[i];
            var right = b.SortedVertices[i];
            if (left.x != right.x || left.y != right.y || left.z != right.z) return false;
        }

        return true;
    }

    private static bool LongsEqual(long[] a, long[] b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    private static bool IntsEqual(int[] a, int[] b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    private static bool SourceMultisetsEqual(List<NavMeshBuildSource> a, List<NavMeshBuildSource> b)
    {
        if (a.Count != b.Count) return false;
        var left = new ulong[a.Count];
        var right = new ulong[b.Count];
        for (var i = 0; i < a.Count; i++) left[i] = HashSource(a[i]);
        for (var i = 0; i < b.Count; i++) right[i] = HashSource(b[i]);
        Array.Sort(left);
        Array.Sort(right);
        return LongsEqual(left, right);
    }

    private static ulong HashSource(NavMeshBuildSource source)
    {
        var hash = unchecked((14695981039346656037UL ^ (uint)source.shape) * 1099511628211UL);
        hash = unchecked((hash ^ (uint)source.area) * 1099511628211UL);
        hash = unchecked((hash ^ (ulong)(source.sourceObject != null ? source.sourceObject.GetInstanceID() : 0)) *
                          1099511628211UL);
        hash = Fold(hash, source.size);
        var matrix = source.transform;
        for (var i = 0; i < 16; i++) hash = Fold(hash, matrix[i]);
        return hash;
    }

    private static bool LongsEqual(ulong[] a, ulong[] b)
    {
        if (a.Length != b.Length) return false;
        for (var i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }

    // ---------------------------------------------------------------- shared lookup / formatting

    private static WorldBuilderService FindBackend() => FindBackend(
        UnityEngine.Object.FindFirstObjectByType<WorldTileContentIndex>(FindObjectsInactive.Include));

    private static WorldBuilderService FindBackend(WorldTileContentIndex index)
    {
        var backends = UnityEngine.Object.FindObjectsByType<WorldBuilderService>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        WorldBuilderService best = null;
        var bestScore = int.MinValue;
        for (var i = 0; i < backends.Length; i++)
        {
            var candidate = backends[i];
            if (candidate == null || candidate.TileCatalog == null) continue;
            var score = candidate.TileCatalog.Count * 4;
            if (index != null && candidate.transform == index.transform) score += 2;
            if (candidate.Profile != null && candidate.Profile.Hydrology != null) score += 1;
            if (score <= bestScore) continue;
            best = candidate;
            bestScore = score;
        }

        return best;
    }

    private static StreamingNavMeshTileService PickServiceForBackend(WorldBuilderService backend)
    {
        var services = UnityEngine.Object.FindObjectsByType<StreamingNavMeshTileService>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (services == null || services.Length == 0) return null;
        var scene = backend != null ? backend.gameObject.scene : default;
        for (var i = 0; i < services.Length; i++)
            if (services[i] != null && services[i].gameObject.scene == scene)
                return services[i];
        return services[0];
    }

    private static float ResolveSeaLevel(WorldBuilderService backend)
    {
        var hydrology = backend != null && backend.Profile != null ? backend.Profile.Hydrology : null;
        return hydrology != null ? hydrology.SeaLevelWorldY : float.NaN;
    }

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

    private static int CompareTiles(WorldTileInfo left, WorldTileInfo right)
    {
        var value = left.Coord.X.CompareTo(right.Coord.X);
        return value != 0 ? value : left.Coord.Z.CompareTo(right.Coord.Z);
    }

    private static string DescribeOpenScenes()
    {
        var builder = new StringBuilder(64);
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (i > 0) builder.Append('|');
            builder.Append(scene.name).Append(scene.isDirty ? ":dirty" : ":clean");
        }

        return builder.Length > 0 ? builder.ToString() : "none";
    }

    private static string EnsureWorldActive(out string note)
    {
        note = "already-active";
        var active = SceneManager.GetActiveScene();
        if (string.Equals(active.path, WorldScenePath, StringComparison.OrdinalIgnoreCase) && SceneManager.sceneCount == 1)
            return null;
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (scene.isLoaded && scene.isDirty)
                return "open scene '" + scene.name + "' is dirty; refusing to switch (no save prompt allowed)";
        }

        EditorSceneManager.OpenScene(WorldScenePath, OpenSceneMode.Single);
        note = "opened";
        return null;
    }

    private static string ProjectRoot => Directory.GetParent(Application.dataPath)?.FullName ?? Application.dataPath;

    private static string OutputPath(string fileName) =>
        Path.Combine(ProjectRoot, "artifacts", "navmesh-fix", fileName);

    private static string SanitizeLabel(string label)
    {
        if (string.IsNullOrEmpty(label) || label.Length > 40) return null;
        for (var i = 0; i < label.Length; i++)
        {
            var c = label[i];
            if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_')
                continue;
            return null;
        }

        return label;
    }

    private static string CoordToken(WorldTileCoord coord) =>
        coord.X.ToString(CultureInfo.InvariantCulture) + "," + coord.Z.ToString(CultureInfo.InvariantCulture);

    private static string Short(string hash) =>
        string.IsNullOrEmpty(hash) ? "absent" : hash.Substring(0, Mathf.Min(16, hash.Length));

    private static string Sha256(string path)
    {
        using var sha = SHA256.Create();
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var hash = sha.ComputeHash(stream);
        var builder = new StringBuilder(hash.Length * 2);
        for (var i = 0; i < hash.Length; i++) builder.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
        return builder.ToString();
    }

    private static int ReadInt(PropertyInfo property, object target) =>
        property != null ? (int)property.GetValue(target) : -1;

    private static float ReadFloat(PropertyInfo property, object target) =>
        property != null ? (float)property.GetValue(target) : 0f;

    private static bool ReadBool(PropertyInfo property, object target) =>
        property != null && (bool)property.GetValue(target);

    private static string Describe(TargetInvocationException exception)
    {
        var inner = exception.InnerException;
        return inner != null ? inner.GetType().Name + ": " + inner.Message : exception.Message;
    }

    private static string DescribeException(Exception exception) =>
        exception is TargetInvocationException invocation ? Describe(invocation)
        : exception.GetType().Name + ": " + exception.Message;

    private static string F(float value) => value.ToString("F3", CultureInfo.InvariantCulture);

    private static string FormatRect(Rect value) =>
        "(x=" + F(value.x) + " z=" + F(value.y) + " w=" + F(value.width) + " h=" + F(value.height) + ")";

    private static string FormatVector2(Vector2 value) => "(" + F(value.x) + "," + F(value.y) + ")";

    private static string FormatBounds(Bounds value) =>
        "(min=" + F(value.min.x) + "," + F(value.min.y) + "," + F(value.min.z) +
        " max=" + F(value.max.x) + "," + F(value.max.y) + "," + F(value.max.z) + ")";

    /// <summary>
    ///     Snapshot-compares the two output folders once per pass and records the verdict. Called by the normal path
    ///     and again by <see cref="Finish" />, so an early refusal still reports cacheFilesTouched.
    /// </summary>
    private static int CheckCacheGuard()
    {
        if (_cacheChecked) return _cacheTouched;
        _cacheChecked = true;
        if (_cacheBefore == null)
        {
            _cacheTouched = 0;
            Details.AppendLine("cacheFilesTouched=notMeasured reason=passRefusedBeforeSnapshot");
            return 0;
        }

        var after = WatchedSnapshot.Capture(out var error);
        if (after == null)
        {
            _cacheTouched = -1;
            Details.AppendLine("cacheFilesTouched=-1 reason=cacheGuardAfterFailed: " + error);
            return -1;
        }

        _cacheTouched = WatchedSnapshot.Compare(_cacheBefore, after);
        Details.AppendLine("cacheFilesWatched=" + _cacheBefore.Count +
                           " cacheFilesWatchedAfter=" + after.Count +
                           " cacheBytesWatched=" + _cacheBefore.TotalBytes);
        Details.AppendLine("cacheFilesTouched=" + _cacheTouched);
        Details.AppendLine("cacheWritten=0");
        Details.AppendLine("cacheWritersNotCalled=NavMeshTileFingerprintManifest.Save,TryWriteCachedTileNavMesh," +
                           "AssetDatabase.CreateAsset,AssetDatabase.DeleteAsset,EnsureAssetFolder," +
                           "PruneOtherGenerationCachedTiles");
        return _cacheTouched;
    }

    /// <summary>
    ///     The single exit: writes the report and, when this pass activated terrains, restores the exact activeSelf
    ///     set, verifies it, and ONLY THEN clears the dirty flag in memory. Restoring here means every refusal path
    ///     restores too. Nothing is ever saved.
    /// </summary>
    private static EditorJobResult Finish(bool ok, string error)
    {
        var scope = _activeTerrainScope;
        _activeTerrainScope = null;
        if (scope != null)
        {
            if (scope.Restore(out var restoreDetail))
            {
                Details.AppendLine("terrainActivation.restored=true " + restoreDetail);
                Details.AppendLine("dirtyClearedAfterRestore=" +
                                   SceneDirtiness.ClearForTests("navmesh c6: after terrain restore"));
                if (SceneDirty())
                {
                    ok = false;
                    error = "REFUSE sceneDirtyAfterRestore: the terrain activation was restored but the scene is " +
                            "still dirty";
                }
            }
            else
            {
                Details.AppendLine("terrainActivation.restored=false " + restoreDetail);
                ok = false;
                error = "REFUSE sceneRestoreFailed: " + restoreDetail +
                        "; do NOT save this scene - reopen World.unity without saving";
            }
        }

        // The cache guard is measured at the single exit too, so a refusal after the snapshot still reports it.
        var cacheTouched = CheckCacheGuard();
        if (_cacheBefore != null && cacheTouched != 0)
        {
            ok = false;
            _result = "FAIL";
            _resultReason = "REFUSE cacheTouched: " + cacheTouched +
                            " file(s) under the tile/manifest output folders changed";
            if (string.IsNullOrEmpty(error)) error = _resultReason;
        }

        // A budget result is not a pass even if every counter happened to line up.
        if (string.Equals(_result, "BUDGET", StringComparison.Ordinal))
        {
            ok = false;
            if (string.IsNullOrEmpty(error)) error = _resultReason ?? "RESULT=BUDGET";
        }
        else if (!ok && string.Equals(_result, "PASS", StringComparison.Ordinal))
        {
            // Restore/verification can fail after the counters were computed; the report must not then read PASS.
            _result = "FAIL";
            if (string.IsNullOrEmpty(_resultReason)) _resultReason = error;
        }

        Details.AppendLine("sceneDirtyAtFinish=" + SceneDirty());
        Details.AppendLine("RESULT=" + _result);
        Details.AppendLine("resultReason=" + (_resultReason ?? string.Empty));
        Details.AppendLine("ok=" + (ok ? "true" : "false"));
        Details.AppendLine("error=" + (error ?? string.Empty));
        Details.AppendLine("writes=artifacts/navmesh-fix/" + _outputFile);
        Details.AppendLine("writesUnderAssets=0 writesUnderLibrary=0");
        var path = OutputPath(_outputFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ProjectRoot);
        File.WriteAllText(path, Details.ToString(), new UTF8Encoding(false));
        if (ok) return EditorJobResult.Success(Details.ToString());
        return EditorJobResult.Failure(error ?? "probe failed", Details.ToString() + "\nwritten=" + path);
    }

    // ---------------------------------------------------------------- small data types

    /// <summary>
    ///     Activates every scene terrain for one pass and restores exactly the <c>activeSelf</c> values it found.
    /// </summary>
    private sealed class TerrainActivationScope
    {
        private readonly Terrain[] _terrains;
        private readonly bool[] _wasActiveSelf;
        private readonly int _inactiveBefore;
        private readonly int _activeInHierarchyBefore;

        private TerrainActivationScope(
            Terrain[] terrains, bool[] wasActiveSelf, int inactiveBefore, int activeInHierarchyBefore)
        {
            _terrains = terrains;
            _wasActiveSelf = wasActiveSelf;
            _inactiveBefore = inactiveBefore;
            _activeInHierarchyBefore = activeInHierarchyBefore;
        }

        public static TerrainActivationScope TryActivateAll(out string error)
        {
            error = null;
            var terrains = UnityEngine.Object.FindObjectsByType<Terrain>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (terrains == null || terrains.Length == 0)
            {
                error = "REFUSE terrainActivationFailed: the open scene has no Terrain";
                return null;
            }

            var wasActiveSelf = new bool[terrains.Length];
            var inactive = 0;
            var activeInHierarchyBefore = CountActiveTerrains(terrains);
            for (var i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (terrain == null) continue;
                wasActiveSelf[i] = terrain.gameObject.activeSelf;
                if (wasActiveSelf[i]) continue;
                inactive++;
                if (terrain.terrainData != null) terrain.gameObject.SetActive(true);
            }

            var scope = new TerrainActivationScope(
                terrains, wasActiveSelf, inactive, activeInHierarchyBefore);
            for (var i = 0; i < terrains.Length; i++)
            {
                var terrain = terrains[i];
                if (terrain == null || terrain.terrainData == null) continue;
                if (terrain.gameObject.activeInHierarchy) continue;

                var reason = "terrain '" + terrain.name + "' is still inactive after SetActive(true) - an " +
                             "ancestor is inactive";
                scope.Restore(out var restored);
                error = "REFUSE terrainActivationFailed: " + reason + " (restore=" + restored + ")";
                return null;
            }

            return scope;
        }

        public string Describe() =>
            "terrainActivation terrains=" + _terrains.Length +
            " inactiveBefore=" + _inactiveBefore +
            " activeInHierarchyBefore=" + _activeInHierarchyBefore +
            " activeInHierarchyAfterActivation=" + CountActiveTerrains(_terrains) +
            " inactiveWithData=" + CountInactiveWithData();

        public bool Restore(out string detail)
        {
            var changed = 0;
            var mismatches = 0;
            for (var i = 0; i < _terrains.Length; i++)
            {
                var terrain = _terrains[i];
                if (terrain == null)
                {
                    mismatches++;
                    continue;
                }

                if (terrain.gameObject.activeSelf == _wasActiveSelf[i]) continue;
                terrain.gameObject.SetActive(_wasActiveSelf[i]);
                changed++;
                if (terrain.gameObject.activeSelf != _wasActiveSelf[i]) mismatches++;
            }

            var activeInHierarchyAfter = CountActiveTerrains(_terrains);
            if (activeInHierarchyAfter != _activeInHierarchyBefore) mismatches++;

            detail = "terrains=" + _terrains.Length +
                     " inactiveBefore=" + _inactiveBefore +
                     " activeInHierarchyBefore=" + _activeInHierarchyBefore +
                     " restored=" + changed +
                     " mismatches=" + mismatches +
                     " activeInHierarchyAfter=" + activeInHierarchyAfter;
            return mismatches == 0;
        }

        private int CountInactiveWithData()
        {
            var count = 0;
            for (var i = 0; i < _terrains.Length; i++)
                if (_terrains[i] != null && _terrains[i].terrainData != null && !_wasActiveSelf[i]) count++;
            return count;
        }
    }

    private sealed class VectorComparer : IComparer<Vector3>
    {
        public static readonly VectorComparer Instance = new();

        public int Compare(Vector3 left, Vector3 right) => C6ParityProbe.Compare(left, right);
    }
}
#endif
