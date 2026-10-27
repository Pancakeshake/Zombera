#if UNITY_EDITOR
// WorldTileActivationMenu.cs
// Scope: editor entry points for the per-world-tile content index on the FULL world — rebuild the index,
// switch the world down to the spawn region, switch everything back. Agents call the public statics through
// `unity command eval`; people use the menu. Nothing here deletes an object and nothing here saves a scene.

using UnityEditor;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder.Stages;
using Zombera.World.CityPipeline.WorldBuilder.Tiles;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Menu and agent entry points for <see cref="WorldTileContentIndex"/> on the open world.</summary>
    public static class WorldTileActivationMenu
    {
        private const string LogPrefix = "[WorldTiles] ";
        private const string MenuRoot = "Tools/World/City Pipeline/World Tiles/";

        /// <summary>Same default as WorldBuildRunOptions.QuickplayKeepRadiusMeters, so both name one region.</summary>
        public const float DefaultSpawnRegionRadiusMeters = 1500f;

        [MenuItem(MenuRoot + "Rebuild Tile Index", priority = 620)]
        private static void RebuildIndexFromMenu() => Debug.Log(LogPrefix + RebuildIndex());

        [MenuItem(MenuRoot + "Deactivate Outside Spawn Region (A/B)", priority = 621)]
        private static void DeactivateFromMenu() =>
            Debug.Log(LogPrefix + DeactivateOutsideSpawnRegion(DefaultSpawnRegionRadiusMeters));

        [MenuItem(MenuRoot + "Reactivate All Tiles", priority = 622)]
        private static void ReactivateFromMenu() => Debug.Log(LogPrefix + ReactivateAll());

        /// <summary>Re-runs the grouping pass on the open world. Idempotent.</summary>
        public static string RebuildIndex()
        {
            var root = FindBuilderRoot();
            return root != null ? WorldTileContentGrouping.Build(root, out _) : NoBuilder();
        }

        /// <summary>Leaves only the spawn region active. Reversible with <see cref="ReactivateAll"/>.</summary>
        public static string DeactivateOutsideSpawnRegion(float radiusMeters)
        {
            var root = FindBuilderRoot();
            return root != null
                ? SpawnRegionTileActivation.DeactivateOutsideKeep(root, null, Mathf.Max(1f, radiusMeters))
                : NoBuilder();
        }

        /// <summary>Turns every indexed tile member back on.</summary>
        public static string ReactivateAll()
        {
            var root = FindBuilderRoot();
            return root != null ? SpawnRegionTileActivation.ReactivateAll(root) : NoBuilder();
        }

        private static Transform FindBuilderRoot()
        {
            var found = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(FindObjectsInactive.Include);
            return found != null ? found.transform : null;
        }

        private static string NoBuilder() => "No city builder in the open scene";
    }
}
#endif
