#region

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

#endregion

namespace Zombera.Characters
{
    /// <summary>Outcome of a city spawn attempt, so the caller can tell "wait" from "impossible".</summary>
    public enum CitySpawnStatus
    {
        /// <summary>A point inside a city was resolved and the caller should spawn there.</summary>
        Selected = 0,

        /// <summary>The world build has not produced a city site plan yet: too early, keep waiting.</summary>
        NoCityYet = 1,

        /// <summary>A city exists but its terrain tiles are not streamed in yet: keep waiting.</summary>
        CityTerrainNotReady = 2
    }

    /// <summary>
    ///     City-first spawn selection: the player always starts inside a city.
    /// </summary>
    /// <remarks>
    ///     WHY THIS IS SEPARATE FROM THE FLATTER-SPAWN PATH. The generic selector picks the flattest point
    ///     anywhere in the deployed tile rect, which on a 12 km world is usually wilderness. This resolves the
    ///     city site plan instead and picks inside a city's own footprint.
    ///
    ///     WHY THERE IS NO FALLBACK. The spawner is explicitly required to start the player in a city, so a
    ///     missing city is a WAIT, not a reason to spawn elsewhere - the caller defers and retries, which is
    ///     the same convention <c>ResolveDefaultSpawnPosition</c> already uses when it returns NaN.
    ///
    ///     WHY SLOPE IS NOT ENFORCED HERE. City ground is flattened by the ApplyCityPads stage, so the flattest
    ///     point inside a pad is flat by construction; requiring a slope threshold as well would only risk
    ///     waiting forever on a pad that happens to be marginally steep, which is a soft-lock rather than a
    ///     safety check. Once the city's terrain exists, the best point in it is used.
    /// </remarks>
    public static partial class SpawnPointSelector
    {
        /// <summary>How far inside the city rect sampling stays, as a fraction, so spawns avoid the rim.</summary>
        private const float CitySpawnEdgeMargin = 0.15f;

        /// <summary>
        ///     Picks the flattest reachable point inside the world's largest city site.
        /// </summary>
        /// <param name="spawn">The chosen world position, valid only when the result is Selected.</param>
        public static CitySpawnStatus TrySelectCitySpawn(
            Scene ownerScene,
            int samples,
            float terrainHeightOffset,
            Func<Vector3, Terrain> resolveTerrain,
            bool logDiagnostics,
            UnityEngine.Object logContext,
            out Vector3 spawn)
        {
            spawn = default;

            var sites = ResolveCitySites();
            if (sites == null || sites.Count == 0)
                return CitySpawnStatus.NoCityYet;

            // The largest site is the main city, and choosing it by area rather than by index keeps the
            // choice stable if the site ordering ever changes.
            WorldCitySite target = null;
            var bestArea = -1f;
            for (var i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site == null)
                    continue;

                var area = Mathf.Max(1f, site.HalfWidthMeters) * Mathf.Max(1f, site.HalfDepthMeters);
                if (area <= bestArea)
                    continue;

                bestArea = area;
                target = site;
            }

            if (target == null)
                return CitySpawnStatus.NoCityYet;

            var rect = CityExclusionBounds.SitePlateauRect(target);
            if (rect.width <= 1f || rect.height <= 1f)
                return CitySpawnStatus.NoCityYet;

            // The inset keeps the spawn off the pad rim, where the flatten blends back into natural ground.
            var minX = Mathf.Lerp(rect.xMin, rect.xMax, CitySpawnEdgeMargin);
            var maxX = Mathf.Lerp(rect.xMin, rect.xMax, 1f - CitySpawnEdgeMargin);
            var minZ = Mathf.Lerp(rect.yMin, rect.yMax, CitySpawnEdgeMargin);
            var maxZ = Mathf.Lerp(rect.yMin, rect.yMax, 1f - CitySpawnEdgeMargin);

            var side = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(Mathf.Max(1, samples))), 1, 16);
            var baseY = FindFirstActiveTerrain(ownerScene)?.transform.position.y ?? 0f;

            var bestSlope = float.PositiveInfinity;
            var bestSpawn = default(Vector3);
            var evaluated = 0;
            var resolveAny = WithInactiveTerrainFallback(resolveTerrain, ownerScene);

            for (var ix = 0; ix < side; ix++)
            {
                for (var iz = 0; iz < side; iz++)
                {
                    var nx = side <= 1 ? 0.5f : ix / (side - 1f);
                    var nz = side <= 1 ? 0.5f : iz / (side - 1f);
                    var candidate = new Vector3(
                        Mathf.Lerp(minX, maxX, nx),
                        baseY,
                        Mathf.Lerp(minZ, maxZ, nz));

                    if (!TryEvaluateSpawnCandidate(
                            candidate,
                            ownerScene,
                            terrainHeightOffset,
                            resolveAny,
                            out var evaluatedSpawn,
                            out var slope))
                        continue;

                    evaluated++;
                    if (slope >= bestSlope)
                        continue;

                    bestSlope = slope;
                    bestSpawn = evaluatedSpawn;
                }
            }

            // Not one sample resolved a terrain: the city's tiles are not streamed in yet. Keep waiting.
            if (evaluated == 0)
                return CitySpawnStatus.CityTerrainNotReady;

            spawn = bestSpawn;
            if (logDiagnostics)
            {
                // The site centre is logged ALONGSIDE the chosen spawn because the two disagreeing is the whole
                // failure mode here: an off-grid city rect produced no valid sample yet still reported a confident
                // spawn, and with only the spawn in the log there was no way to see it. Two coordinates answer it.
                Debug.Log(
                    $"[PlayerSpawner] SpawnPointSelector: city spawn {spawn} in site '{target.DisplayName}' " +
                    $"(bestSlope={bestSlope:0.0}°, samples={evaluated}/{side * side}, rect={rect}, " +
                    $"rectCenter={rect.center}, siteCenterXZ={target.CenterXZ}, " +
                    $"halfExtents={target.HalfWidthMeters}x{target.HalfDepthMeters}).",
                    logContext);
            }

            return CitySpawnStatus.Selected;
        }

        /// <summary>
        ///     A freshly built world is saved with most tiles inactive and no player to stream them in, so the city's
        ///     tile can exist but be inactive. Sample it anyway; streaming activates it around the spawned player.
        /// </summary>
        private static Func<Vector3, Terrain> WithInactiveTerrainFallback(Func<Vector3, Terrain> resolveTerrain, Scene ownerScene)
        {
            Terrain[] sceneTerrains = null;
            return position =>
            {
                var resolved = resolveTerrain?.Invoke(position);
                if (Zombera.World.TerrainResolver.TerrainContainsXZ(resolved, position)) return resolved;

                sceneTerrains ??= UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (var i = 0; i < sceneTerrains.Length; i++)
                {
                    var terrain = sceneTerrains[i];
                    if (terrain != null && terrain.gameObject.scene == ownerScene && Zombera.World.TerrainResolver.TerrainContainsXZ(terrain, position))
                        return terrain;
                }

                return resolved;
            };
        }

        /// <summary>
        ///     City sites for spawn selection: the runtime build's plan when a build has produced one, otherwise
        ///     the region baked into the scene.
        /// </summary>
        /// <remarks>
        ///     WHY THERE IS A BAKED SOURCE. <c>WorldBuilderService.Artifacts.Sites</c> is produced by the
        ///     SelectCitySites stage, and the shipped world is generated by the editor pipeline and merely LOADED
        ///     at runtime - its generation stage is switched off on purpose, because regenerating a 12 km world on
        ///     every boot is the thing that was slow. Reading only the artifacts therefore left this selector
        ///     waiting forever: the shipping configuration produced "waiting for a city spawn (NoCityYet)" on every
        ///     boot, and because the caller has no fallback by design the player never spawned at all.
        ///     The authored CityRegion.asset is the same data in persisted form, so a loaded world can still answer.
        /// </remarks>
        private static IReadOnlyList<WorldCitySite> ResolveCitySites()
        {
            var runtimeSites = ResolveRuntimeBuildCitySites();
            if (runtimeSites != null && runtimeSites.Count > 0)
                return runtimeSites;

            return ResolveBakedRegionCitySites();
        }

        private static IReadOnlyList<WorldCitySite> ResolveRuntimeBuildCitySites()
        {
            var services = UnityEngine.Object.FindObjectsByType<WorldBuilderService>(
                FindObjectsInactive.Include,
                FindObjectsSortMode.None);

            for (var i = 0; i < services.Length; i++)
            {
                var service = services[i];
                if (service == null)
                    continue;

                var sites = service.Artifacts?.Sites?.CitySites;
                if (sites != null && sites.Count > 0)
                    return sites;
            }

            return null;
        }

        /// <summary>
        ///     Adapts the persisted region's <see cref="CityHubSite" /> list to the shape the selector samples.
        /// </summary>
        /// <remarks>
        ///     Only centre and footprint cross over: the selection uses the plateau rect and the display name, and
        ///     carrying the remaining generator-only fields would imply they are honoured here when they are not.
        /// </remarks>
        private static IReadOnlyList<WorldCitySite> ResolveBakedRegionCitySites()
        {
            var region = CityPrefabRoadNetworkBuilder.FindActiveRegionAsset();
            if (region?.sites == null || region.sites.Count == 0)
                return null;

            var adapted = new List<WorldCitySite>(region.sites.Count);

            for (var i = 0; i < region.sites.Count; i++)
            {
                var site = region.sites[i];
                if (site == null)
                    continue;

                adapted.Add(new WorldCitySite
                {
                    DisplayName = string.IsNullOrWhiteSpace(site.displayName) ? "City" : site.displayName,
                    SiteType = site.siteType,
                    CenterXZ = site.centerXZ,
                    HalfWidthMeters = site.halfWidthMeters,
                    HalfDepthMeters = site.halfDepthMeters,
                    LayoutSeed = site.layoutSeed
                });
            }

            return adapted.Count > 0 ? adapted : null;
        }
    }
}
