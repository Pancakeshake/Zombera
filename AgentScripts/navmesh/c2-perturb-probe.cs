#if UNITY_EDITOR
// c2-perturb-probe.cs — NavMesh c2 slot: prove that ONE moved blocker re-bakes ONLY the tiles whose bake inputs changed.
//
// Entry point: C2PerturbProbe.Queue()   (EditorJobQueue; the bake never runs inside a tool call)
// Scene:       opens World_Gen SINGLE inside the job when it is not already active (refuses if any open scene is dirty,
//              so no save prompt can appear); NEVER saves; dirty flags cleared in memory before and after.
// Output:      artifacts/navmesh-fix/c2-perturb.txt — the chosen blocker, the tiles whose PADDED bake bounds contain it,
//              and the two full-map bake reports.
//
// WHAT IT DOES, in order:
//   1. picks one layer-7 collider that TryBuildBlockerSource actually emits (MeshFilter mesh, Box, or MeshCollider);
//   2. moves its transform +2 m in X;
//   3. clears the baked NavMesh (TunnelNavMeshBakeHooks.ClearBakedNavMesh) and rewinds every tile to ContentReady
//      through WorldTileCatalog.TryTransition - the public backend transition API, not a state write;
//   4. calls TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds(fullMapRect, seaLevel) and records the report;
//   5. moves the blocker back, clears and rewinds again, bakes again — so the manifest ends consistent with the scene.
//
// EXPECTED, from the c2 design: the first bake has fingerprintMisses equal to the affected-tile count (1 or 2) and
// fingerprintHits on the rest; the second bake misses those same tiles again. This file measures and records; it does
// not fail the job on an unexpected count, because a count is evidence, not an assertion.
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

public static class C2PerturbProbe
{
    private const string WorldGenScene = "Assets/00_Scenes/01_Test_Dev/World_Gen/World_Gen.unity";
    private const float MoveMetersX = 2f;

    private static readonly StringBuilder Details = new();
    private static readonly List<WorldTileInfo> TileBuffer = new(256);

    public static string Queue()
    {
        if (EditorJobQueue.TryBegin("navmesh c2: fingerprint perturbation probe", Run, out var error))
            return "QUEUED 'navmesh c2: fingerprint perturbation probe' -> " + EditorJobQueue.StatusPath;
        return "REFUSED: " + error;
    }

    private static EditorJobResult Run()
    {
        Details.Clear();
        Details.AppendLine("job=navmesh c2 fingerprint perturbation probe");
        Details.AppendLine("dirtyClearedBefore=" + SceneDirtiness.ClearForTests("navmesh c2: before probe"));

        var sceneError = EnsureWorldGenActive();
        if (sceneError != null) return Finish(false, sceneError);

        var backend = FindBackend();
        if (backend == null) return Finish(false, "no WorldBuilderService with a non-empty TileCatalog");
        var catalog = backend.TileCatalog;
        if (catalog == null) return Finish(false, "backend has no TileCatalog");

        if (!catalog.TryGetWorldBoundsXZ(out var fullMapRect, requireAllocatedTerrain: true))
            return Finish(false, "catalog has no allocated-terrain world bounds");

        var seaLevel = ResolveSeaLevel(backend);
        var profile = MovementGroundingSettings.Active;
        var padding = Mathf.Max(0f, profile.NavMeshTileBoundsPadding);
        var verticalHalf = profile.NavMeshVerticalHalfExtent;

        Details.AppendLine("scene=" + SceneManager.GetActiveScene().name);
        Details.AppendLine("catalogTiles=" + catalog.Count);
        Details.AppendLine("fullMapRect=" + FormatRect(fullMapRect));
        Details.AppendLine("seaLevelWorldY=" + seaLevel.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));
        Details.AppendLine("boundsPadding=" + padding.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                           " verticalHalfExtent=" + verticalHalf.ToString("F3", System.Globalization.CultureInfo.InvariantCulture));

        var blocker = PickBlocker(out var supportedReason);
        if (blocker == null) return Finish(false, "no layer-7 collider TryBuildBlockerSource can emit (" + supportedReason + ")");

        var originalPosition = blocker.transform.position;
        var movedPosition = originalPosition + new Vector3(MoveMetersX, 0f, 0f);
        Details.AppendLine("blocker=" + DescribeBlocker(blocker));
        Details.AppendLine("blockerOriginalPosition=" + FormatVector(originalPosition));
        Details.AppendLine("blockerMovedPosition=" + FormatVector(movedPosition));

        var affectedAtOriginal = TilesWithPaddedBoundsContaining(
            catalog, originalPosition, padding, verticalHalf);
        var affectedAtMoved = TilesWithPaddedBoundsContaining(
            catalog, movedPosition, padding, verticalHalf);

        var expectedMisses = new HashSet<WorldTileCoord>();
        for (var i = 0; i < affectedAtOriginal.Count; i++) expectedMisses.Add(affectedAtOriginal[i]);
        for (var i = 0; i < affectedAtMoved.Count; i++) expectedMisses.Add(affectedAtMoved[i]);

        Details.AppendLine("affectedTilesAtOriginal=" + affectedAtOriginal.Count);
        AppendTiles("  tileAtOriginal=", catalog, affectedAtOriginal, padding, verticalHalf);
        Details.AppendLine("affectedTilesAtMoved=" + affectedAtMoved.Count);
        AppendTiles("  tileAtMoved=", catalog, affectedAtMoved, padding, verticalHalf);
        Details.AppendLine("expectedFingerprintMisses=" + expectedMisses.Count);

        try
        {
            blocker.transform.position = movedPosition;
            Physics.SyncTransforms();
            Details.AppendLine("blockerMoved=true");
            var first = BakeFullMap(catalog, fullMapRect, seaLevel, "pass1-moved");
            RecordPass("pass1-moved", first, expectedMisses.Count);

            blocker.transform.position = originalPosition;
            Physics.SyncTransforms();
            Details.AppendLine("blockerMovedBack=true");
            var second = BakeFullMap(catalog, fullMapRect, seaLevel, "pass2-restored");
            RecordPass("pass2-restored", second, expectedMisses.Count);
        }
        finally
        {
            // ALWAYS restore the scene, even when a bake throws: the manifest must describe the blocker where it really is.
            blocker.transform.position = originalPosition;
            Physics.SyncTransforms();
        }

        Details.AppendLine("dirtyClearedAfter=" + SceneDirtiness.ClearForTests("navmesh c2: after probe"));
        return Finish(true, null);
    }

    /// <summary>Clears the NavMesh, rewinds every tile to ContentReady, bakes the whole map and returns the report.</summary>
    private static string BakeFullMap(WorldTileCatalog catalog, Rect fullMapRect, float seaLevel, string label)
    {
        TunnelNavMeshBakeHooks.ClearBakedNavMesh?.Invoke();
        var rewound = RewindAllTilesToContentReady(catalog);
        Details.AppendLine(label + ".rewoundToContentReady=" + rewound);

        if (TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds == null)
            return "bake hook not registered";

        return TunnelNavMeshBakeHooks.BakeTilesIntersectingBounds(fullMapRect, seaLevel);
    }

    /// <summary>
    ///     Rewinds tiles to ContentReady through <see cref="WorldTileCatalog.TryTransition" />, the public backend API.
    /// </summary>
    /// <remarks>
    ///     TryTransition only checks the CURRENT state against `expected`; it does not require the next state to be
    ///     later. So one transition per tile is enough for any state above ContentReady, and no private/internal
    ///     InvalidateTo (which also clears the terrain reference) is needed or invented.
    /// </remarks>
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

    private static void RecordPass(string label, string report, int affectedTileCount)
    {
        var misses = ExtractInt(report, "fingerprintMisses=");
        var hits = ExtractInt(report, "fingerprintHits=");
        var expected = affectedTileCount;

        Details.AppendLine(label + ".report=" + report);
        Details.AppendLine(label + ".fingerprintHits=" + hits +
                           " fingerprintMisses=" + misses +
                           " expectedMisses=" + expected +
                           " missesMatchAffectedTiles=" + (misses == expected));
    }

    /// <summary>The tiles whose PADDED bake bounds would contain <paramref name="worldPosition" />.</summary>
    private static List<WorldTileCoord> TilesWithPaddedBoundsContaining(
        WorldTileCatalog catalog, Vector3 worldPosition, float padding, float verticalHalfExtent)
    {
        var probeRect = new Rect(
            worldPosition.x - padding, worldPosition.z - padding,
            Mathf.Max(0.01f, padding * 2f), Mathf.Max(0.01f, padding * 2f));
        TileBuffer.Clear();
        catalog.CopyTilesIntersecting(probeRect, TileBuffer);

        var affected = new List<WorldTileCoord>();
        for (var i = 0; i < TileBuffer.Count; i++)
        {
            var tile = TileBuffer[i];
            var bounds = PaddedBakeBounds(tile, padding, verticalHalfExtent);
            if (bounds.Contains(worldPosition)) affected.Add(tile.Coord);
        }

        return affected;
    }

    private static void AppendTiles(
        string prefix, WorldTileCatalog catalog, List<WorldTileCoord> coords, float padding, float verticalHalfExtent)
    {
        for (var i = 0; i < coords.Count; i++)
        {
            if (!catalog.TryGetTile(coords[i], out var tile)) continue;
            var bounds = PaddedBakeBounds(tile, padding, verticalHalfExtent);
            Details.AppendLine(prefix + coords[i] +
                               " paddedBoundsCenter=" + FormatVector(bounds.center) +
                               " paddedBoundsSize=" + FormatVector(bounds.size));
        }
    }

    /// <summary>The same bounds <c>BuildTileBounds</c> computes, reproduced here because that method is private.</summary>
    private static Bounds PaddedBakeBounds(WorldTileInfo tile, float padding, float verticalHalfExtent)
    {
        var rect = tile.WorldRectXZ;
        var terrain = tile.Terrain;
        var terrainSizeY = terrain != null && terrain.terrainData != null ? terrain.terrainData.size.y : 0f;
        var terrainY = terrain != null ? terrain.transform.position.y : 0f;

        return new Bounds(
            new Vector3(rect.x + rect.width * 0.5f, terrainY + terrainSizeY * 0.5f, rect.y + rect.height * 0.5f),
            new Vector3(
                rect.width + padding * 2f,
                Mathf.Max(terrainSizeY + 8f, verticalHalfExtent * 2f),
                rect.height + padding * 2f));
    }

    /// <summary>
    ///     One layer-7 collider that the bake's blocker pass will actually emit: MeshFilter mesh first, then BoxCollider,
    ///     then MeshCollider with a mesh - mirroring TryBuildBlockerSource's order.
    /// </summary>
    private static Collider PickBlocker(out string reason)
    {
        reason = "no candidates scanned";
        var colliders = UnityEngine.Object.FindObjectsByType<Collider>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        reason = "scanned=" + colliders.Length;

        for (var i = 0; i < colliders.Length; i++)
        {
            var collider = colliders[i];
            if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy) continue;
            if (collider.gameObject.layer != StreamingNavMeshTileService.NavMeshBlockerLayer) continue;

            var filter = collider.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null) return collider;
            if (collider is BoxCollider) return collider;
            if (collider is MeshCollider meshCollider && meshCollider.sharedMesh != null) return collider;
        }

        reason = "no layer-7 collider with a MeshFilter mesh, BoxCollider or MeshCollider";
        return null;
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

    private static float ResolveSeaLevel(WorldBuilderService backend)
    {
        var hydrology = backend != null && backend.Profile != null ? backend.Profile.Hydrology : null;
        return hydrology != null ? hydrology.SeaLevelWorldY : float.NaN;
    }

    private static string DescribeBlocker(Collider collider)
    {
        var shape = collider is BoxCollider ? "BoxCollider"
            : collider is MeshCollider ? "MeshCollider"
            : "MeshFilter";
        return collider.gameObject.name + " (" + shape + ", layer=" + collider.gameObject.layer +
               ") position=" + FormatVector(collider.transform.position);
    }

    private static int ExtractInt(string report, string token)
    {
        if (string.IsNullOrEmpty(report)) return -1;
        var at = report.IndexOf(token, StringComparison.Ordinal);
        if (at < 0) return -1;

        at += token.Length;
        var end = at;
        while (end < report.Length && char.IsDigit(report[end])) end++;
        return end > at && int.TryParse(report.Substring(at, end - at), out var value) ? value : -1;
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

    private static string FormatVector(Vector3 value) =>
        "(" + value.x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "," +
        value.y.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "," +
        value.z.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + ")";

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
            Directory.GetParent(Application.dataPath).FullName, "artifacts", "navmesh-fix", "c2-perturb.txt");
        File.WriteAllText(path, Details.ToString());
        return ok
            ? EditorJobResult.Success(Details.ToString())
            : EditorJobResult.Failure(error ?? "probe failed", Details.ToString());
    }
}
#endif
