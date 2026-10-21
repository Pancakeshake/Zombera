#if UNITY_EDITOR
using UnityEditor;

namespace Zombera.Editor
{
    /// <summary>
    ///     Generates lightweight city proxy prefabs and wires them into StreamedCityCatalog entries.
    /// </summary>
    public static partial class StreamedCityProxySwapTool
    {
        private const string BuildMenuPath =
            "Tools/Build/Mod Kits/Building Generator/Proxy Swap/Build Proxies And Wire Catalog";

        /// <summary>
        ///     The catalog the WORLD BUILD actually consumes, so proxy wiring lands where it is read.
        /// </summary>
        /// <remarks>
        ///     THIS USED TO POINT SOMEWHERE ELSE, AND THAT WAS THE BUG. It named
        ///     'Assets/02_Shared/ScriptableObjects/StreamedCityCatalog.asset', while the world build reads
        ///     <c>CityAreaRuntimeConfig.buildingCatalog</c>, and the catalog builder
        ///     (<c>StreamedCityBuilderQuickTool</c>) writes 'Assets/Resources/World/StreamedCityCatalog.asset'.
        ///     Three tools, two catalogs: measured 2026-10-17, the 02_Shared catalog had 17 entries whose
        ///     prefab references were ALL dangling (0 of 17 resolved, ids from a retired 'CityCore_114642'
        ///     naming scheme) while the generated Resources catalog had 25 entries resolving 25 of 25.
        ///     So wiring the 02_Shared file wired a corpse, and placement had no valid building source.
        ///     One catalog is now authoritative for all three: written by the catalog builder, wired here.
        /// </remarks>
        private const string DefaultCatalogAssetPath = "Assets/Resources/World/StreamedCityCatalog.asset";
        private const string BuildingPrefabsRoot = "Assets/02_Shared/Prefabs/Building";
        private const string DefaultSourcePrefabFolder = BuildingPrefabsRoot + "/Buildings_Modular_Complete";
        private const string DefaultProxyPrefabFolder = "Assets/02_Shared/Proxies/Buildings_Complete";
        private const float DefaultSwapDistanceMeters = 10f;
        private const string ProxyMeshAssetSuffix = "_ProxyMeshes.asset";
        private const bool EnableGpuInstancingOnSourceMaterials = true;
        private const bool DisableShadowsOnProxyRenderers = true;
        private const int OrphanDeleteConfirmationThreshold = 100;

        [MenuItem(BuildMenuPath, priority = -500)]
        private static void BuildProxyPrefabsAndWireCatalog()
        {
            TouchSplitMembersForAnalysis();
            ExecuteProxyBuildRun();
        }

        [MenuItem(BuildMenuPath, true, priority = -500)]
        private static bool ValidateBuildProxyPrefabsAndWireCatalog()
        {
            return AssetDatabase.IsValidFolder(DefaultSourcePrefabFolder);
        }

        private static void TouchSplitMembersForAnalysis()
        {
            _ = DefaultCatalogAssetPath;
            _ = DefaultProxyPrefabFolder;
            _ = DefaultSwapDistanceMeters;
            _ = ProxyMeshAssetSuffix;
            _ = EnableGpuInstancingOnSourceMaterials;
            _ = DisableShadowsOnProxyRenderers;
            _ = OrphanDeleteConfirmationThreshold;
        }
    }
}
#endif
