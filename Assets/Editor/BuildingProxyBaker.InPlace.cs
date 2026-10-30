// In-place half of BuildingProxyBaker: rebuild a stale proxy without deleting it, so its prefab GUID - and the
// mesh asset's GUID - survive and the git-tracked StreamedCityCatalog keeps resolving. The bake steps are shared
// with TryBuildProxy through TryBuildProxyCore, so the two paths cannot drift.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    internal static partial class BuildingProxyBaker
    {
        /// <summary>
        ///     Rebuilds an existing proxy in place. Reports <paramref name="created" /> when the proxy prefab (or its
        ///     mesh asset) did not exist before, so the caller knows the catalog may need re-wiring.
        /// </summary>
        internal static bool TryRebuildProxyInPlace(
            string sourcePrefabPath,
            string proxyOutputFolder,
            string relativeSubFolder,
            out string proxyPrefabPath,
            out bool created,
            out string failureReason)
        {
            proxyPrefabPath = null;
            created = false;
            failureReason = string.Empty;

            if (!TryResolveProxyTarget(sourcePrefabPath, proxyOutputFolder, relativeSubFolder,
                    out proxyPrefabPath, out var meshAssetPath, out failureReason))
                return false;

            created = AssetDatabase.LoadAssetAtPath<Object>(proxyPrefabPath) == null;
            return TryBuildProxyCore(sourcePrefabPath, proxyPrefabPath, meshAssetPath,
                enableGpuInstancingOnSourceMaterials: true, preserveExistingAssets: true, out failureReason);
        }

        /// <summary>Resolves the source prefab's GUID-suffixed proxy name; null when the source is missing.</summary>
        private static string ResolveProxyName(string sourcePrefabPath)
        {
            var sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePrefabPath);
            if (sourcePrefab == null)
                return null;

            var sourceGuid = AssetDatabase.AssetPathToGUID(sourcePrefabPath);
            var guidSuffix = !string.IsNullOrWhiteSpace(sourceGuid) && sourceGuid.Length >= 8
                ? sourceGuid[..8]
                : "noguid";
            return sourcePrefab.name + "_" + guidSuffix + "_Proxy";
        }

        private static bool TryResolveProxyTarget(
            string sourcePrefabPath,
            string proxyOutputFolder,
            string relativeSubFolder,
            out string proxyPrefabPath,
            out string meshAssetPath,
            out string failureReason)
        {
            proxyPrefabPath = null;
            meshAssetPath = null;
            failureReason = string.Empty;

            var proxyName = ResolveProxyName(sourcePrefabPath);
            if (proxyName == null)
            {
                failureReason = "Source prefab could not be loaded: " + sourcePrefabPath;
                return false;
            }

            proxyPrefabPath = ResolveProxyPrefabPath(proxyOutputFolder, relativeSubFolder, proxyName);
            if (string.IsNullOrWhiteSpace(proxyPrefabPath))
            {
                failureReason = "Proxy output folder is invalid: " + proxyOutputFolder;
                return false;
            }

            meshAssetPath = proxyPrefabPath[..^".prefab".Length] + ProxyMeshAssetSuffix;
            return true;
        }

        /// <summary>The body shared by the delete-and-recreate and in-place paths; steps stay in TryBuildProxy order.</summary>
        private static bool TryBuildProxyCore(
            string sourcePrefabPath,
            string proxyPrefabPath,
            string meshAssetPath,
            bool enableGpuInstancingOnSourceMaterials,
            bool preserveExistingAssets,
            out string failureReason)
        {
            failureReason = string.Empty;
            var prefabGuidBefore = preserveExistingAssets
                ? AssetDatabase.AssetPathToGUID(proxyPrefabPath)
                : string.Empty;

            GameObject sourceRoot = null;
            GameObject proxyRoot = null;

            try
            {
                using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: load source"))
                    sourceRoot = PrefabUtility.LoadPrefabContents(sourcePrefabPath);
                if (sourceRoot == null)
                {
                    failureReason = "Could not load prefab contents: " + sourcePrefabPath;
                    return false;
                }

                if (enableGpuInstancingOnSourceMaterials)
                    using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: gpu instancing"))
                        EnableGpuInstancingOnMaterials(sourceRoot);

                using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: instantiate"))
                {
                    proxyRoot = Object.Instantiate(sourceRoot);
                    proxyRoot.name = Path.GetFileNameWithoutExtension(proxyPrefabPath);
                }

                // StairSockets survive the visual-only strip so door-path
                // generation still finds path origins on proxy prefabs.
                var stairSockets = new List<Vector3>();
                using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: collect sockets"))
                    CollectStairSocketPositions(proxyRoot.transform, stairSockets);

                using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: strip to visual"))
                    StripToVisualHierarchy(proxyRoot.transform);

                // Identity is a non-visual component, so it must be re-added after the strip above.
                CarryHouseIdentity(sourceRoot, proxyRoot);

                // The delete-and-recreate path batches both asset imports for speed. The in-place path cannot
                // batch: WriteMeshAssetInPlace persists the rewritten bundle before renderers are spawned and
                // the prefab is saved.
                var batched = !preserveExistingAssets;
                if (batched)
                    AssetDatabase.StartAssetEditing();
                try
                {
                    GeometryHelper.PreserveExistingMeshAsset = preserveExistingAssets;
                    if (!TryCollapseProxy(proxyRoot, meshAssetPath, out var combineFailure))
                    {
                        failureReason = combineFailure;
                        return false;
                    }

                    if (!TryApplyProxyPostSteps(sourceRoot, proxyRoot, stairSockets, out var stepFailure))
                    {
                        failureReason = stepFailure;
                        return false;
                    }

                    if (!TrySaveProxy(proxyRoot, proxyPrefabPath, out var saveFailure))
                    {
                        failureReason = saveFailure;
                        return false;
                    }
                }
                finally
                {
                    GeometryHelper.PreserveExistingMeshAsset = false;
                    if (batched)
                    {
                        using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: flush imports"))
                            AssetDatabase.StopAssetEditing();
                    }
                }

                // Verify after StopAssetEditing: a deferred import must land before the GUID is trustworthy.
                if (!TryVerifyPrefabGuid(prefabGuidBefore, proxyPrefabPath, out failureReason))
                    return false;

                return true;
            }
            catch (Exception exception)
            {
                failureReason = exception.Message;
                return false;
            }
            finally
            {
                if (proxyRoot != null)
                    Object.DestroyImmediate(proxyRoot);

                if (sourceRoot != null)
                    PrefabUtility.UnloadPrefabContents(sourceRoot);
            }
        }

        private static bool TryCollapseProxy(
            GameObject proxyRoot, string meshAssetPath, out string failureReason)
        {
            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: collapse meshes"))
            {
                if (!GeometryHelper.TryCollapseMeshRenderersSplit(proxyRoot, meshAssetPath,
                        ResolveInteriorClassifier(proxyRoot.transform), out var combineFailure))
                {
                    failureReason = combineFailure;
                    return false;
                }
            }

            failureReason = string.Empty;
            return true;
        }

        private static bool TryApplyProxyPostSteps(
            GameObject sourceRoot, GameObject proxyRoot, List<Vector3> stairSockets, out string failureReason)
        {
            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: interior cull LOD"))
                AddInteriorCullLod(proxyRoot, InteriorCullMeters);

            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: recreate sockets"))
                RecreateStairSockets(proxyRoot.transform, stairSockets);

            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: remove colliders"))
                RemoveAllColliders(proxyRoot);

            // The shell IS the building's collision and its bake shape - see
            // StreamedCityProxyGeometryHelper.ShellBlocker.cs. Without it a unit walks through every wall,
            // because the bake collects blockers by layer and this proxy had nothing on that layer.
            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: shell blocker"))
            {
                if (!GeometryHelper.EnsureProxyShellBlocker(proxyRoot, out var blockerFailure))
                {
                    failureReason = blockerFailure;
                    return false;
                }
            }

            // Markers are read from the SOURCE root: StripToVisualHierarchy has already removed every
            // non-visual component from the proxy, PropNavBlocker included.
            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: nav blockers"))
                EmitNavBlockers(sourceRoot.transform, proxyRoot.transform);

            failureReason = string.Empty;
            return true;
        }

        private static bool TrySaveProxy(
            GameObject proxyRoot, string proxyPrefabPath, out string failureReason)
        {
            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: save"))
            {
                PrefabUtility.SaveAsPrefabAsset(proxyRoot, proxyPrefabPath, out var saveOk);
                if (saveOk)
                {
                    failureReason = string.Empty;
                    return true;
                }
            }

            failureReason = "SaveAsPrefabAsset failed for " + proxyPrefabPath;
            return false;
        }

        private static bool TryVerifyPrefabGuid(string guidBefore, string proxyPrefabPath, out string failureReason)
        {
            failureReason = string.Empty;
            if (string.IsNullOrEmpty(guidBefore))
                return true;

            var guidAfter = AssetDatabase.AssetPathToGUID(proxyPrefabPath);
            if (string.Equals(guidBefore, guidAfter, StringComparison.Ordinal))
                return true;

            failureReason = "Proxy prefab GUID changed after in-place save: " + proxyPrefabPath;
            return false;
        }
    }
}
#endif
