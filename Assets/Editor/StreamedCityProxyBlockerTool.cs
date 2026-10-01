#if UNITY_EDITOR
// StreamedCityProxyBlockerTool.cs
// APPLYING THE SHELL-BLOCKER RULE TO THE PROXIES THAT ALREADY EXIST.
//
// WHY THIS IS A PREFAB EDIT AND NOT A RE-BAKE. BuildingProxyBaker would produce the same prefabs, but it also
// regenerates _ProxyMeshes.asset - up to 47 MB of geometry across the 26 - so applying a collider change through
// it rewrites meshes nothing asked to change. This pass touches only the two things the fix is about: the
// footprint BoxCollider on the root, and the blocker child. Meshes, materials and GUIDs are left exactly as they
// are, so every one of the 4,506 placed instances rolls forward without the scene being rebuilt.
//
// WHY THE FIX IS NEEDED AT ALL. A placed building's only collider was one BoxCollider over the whole footprint,
// on layer 0. The NavMesh bake collects blockers by LAYER, so no part of any building was ever in the NavMesh
// (measured: 4,506 colliders, 0 on layer 7) and every unit walked through every wall. The box was also wrong as
// collision: it sealed the doorway the player is meant to walk through.
//
// IDEMPOTENT, because the MCP client re-runs a timed-out call about ten times and this project has been bitten
// by that twice. Re-running replaces the blocker rather than stacking a second one.

using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Applies the shell-blocker rule to the shipped proxy prefabs, in place.
    /// </summary>
    /// <remarks>
    ///     Public because the MCP script bridge compiles into its own assembly, so an <c>internal</c> tool cannot
    ///     be driven from a script-execute call and would have to go through a menu click instead.
    /// </remarks>
    public static class StreamedCityProxyBlockerTool
    {
        private const string MenuPath = "Tools/World/Buildings/Apply Shell Blockers To Proxies";

        [MenuItem(MenuPath, priority = 92)]
        private static void MenuApply()
        {
            var report = ApplyToAllProxies();
            Debug.Log("[StreamedCityProxyBlockerTool] " + report);

            if (report.Failed.Count == 0)
                return;

            for (var i = 0; i < report.Failed.Count; i++)
                Debug.LogWarning("[StreamedCityProxyBlockerTool] could not fix " + report.Failed[i]);
        }

        /// <summary>Every proxy prefab under the project's proxy folder.</summary>
        public static StreamedCityProxyBlockerReport ApplyToAllProxies() =>
            Apply(CollectProxyPrefabPaths());

        /// <summary>Same pass over an explicit list of proxy prefab paths.</summary>
        public static StreamedCityProxyBlockerReport Apply(IReadOnlyList<string> proxyPaths)
        {
            var report = new StreamedCityProxyBlockerReport();
            if (proxyPaths == null) return report;

            for (var i = 0; i < proxyPaths.Count; i++)
            {
                var path = proxyPaths[i];
                if (string.IsNullOrWhiteSpace(path) ||
                    !path.EndsWith(".prefab", System.StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                ApplyToOne(path, report);
            }

            AssetDatabase.SaveAssets();
            return report;
        }

        private static void ApplyToOne(string path, StreamedCityProxyBlockerReport report)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            if (root == null)
            {
                report.Failed.Add(path + " (could not be loaded)");
                return;
            }

            try
            {
                var removed = RemoveFootprintBoxColliders(root);

                // disableShadowsOnProxyRenderers only affects NEW renderers, and this pass adds none - the
                // helper builds a child with a collider and no renderer.
                var helper = new StreamedCityProxyGeometryHelper(disableShadowsOnProxyRenderers: false);
                if (!helper.EnsureProxyShellBlocker(root, out var failure))
                {
                    report.Failed.Add(System.IO.Path.GetFileName(path) + ": " + failure);
                    return;
                }

                PrefabUtility.SaveAsPrefabAsset(root, path, out var saved);
                if (!saved)
                {
                    report.Failed.Add(System.IO.Path.GetFileName(path) + ": SaveAsPrefabAsset failed");
                    return;
                }

                report.Updated++;
                report.BoxCollidersRemoved += removed;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        ///     Removes BoxColliders that sit ON THE ROOT - the footprint box - and leaves every other collider
        ///     alone.
        /// </summary>
        /// <remarks>
        ///     Scoped to the root deliberately. A collider anywhere else on a proxy is not the footprint box, and a
        ///     blanket <c>GetComponentsInChildren</c> sweep would delete the blocker child this pass has just
        ///     written.
        /// </remarks>
        private static int RemoveFootprintBoxColliders(GameObject root)
        {
            var boxes = root.GetComponents<BoxCollider>();
            for (var i = 0; i < boxes.Length; i++)
            {
                if (boxes[i] != null)
                    Object.DestroyImmediate(boxes[i], true);
            }

            return boxes.Length;
        }

        private static List<string> CollectProxyPrefabPaths()
        {
            var paths = BuildingProxyBaker.CollectSourcePrefabPaths(StreamedCityProxyPaths.ProxyFolder);

            // The proxy meshes live beside the prefabs and share the *.prefab filter's folder, so anything that is
            // not a prefab has already been dropped by CollectSourcePrefabPaths - but assert the suffix rather
            // than assume it, because a _ProxyMeshes.asset reaching LoadPrefabContents would fail the whole run.
            for (var i = paths.Count - 1; i >= 0; i--)
            {
                if (paths[i].EndsWith(BuildingProxyBaker.ProxyMeshAssetSuffix, System.StringComparison.OrdinalIgnoreCase))
                    paths.RemoveAt(i);
            }

            return paths;
        }
    }

    /// <summary>Where the shipped proxies live. One definition, shared with the probe that measures them.</summary>
    public static class StreamedCityProxyPaths
    {
        public const string ProxyFolder = "Assets/02_Shared/Proxies/Buildings_Complete";
    }

    /// <summary>What one <see cref="StreamedCityProxyBlockerTool.ApplyToAllProxies" /> run did.</summary>
    public sealed class StreamedCityProxyBlockerReport
    {
        /// <summary>Prefabs written. A prefab already carrying a correct blocker is still written, never
        /// double-collidered.</summary>
        public int Updated;

        /// <summary>Footprint BoxColliders deleted across the run - the shape this pass exists to remove.</summary>
        public int BoxCollidersRemoved;

        /// <summary>Prefabs that could not be fixed, each with its reason. Never silently skipped.</summary>
        public readonly List<string> Failed = new();

        public override string ToString() =>
            "updated=" + Updated + " boxCollidersRemoved=" + BoxCollidersRemoved + " failed=" + Failed.Count;
    }
}
#endif
