// Mesh-asset half of StreamedCityProxyGeometryHelper: the original create path and the in-place rewrite that
// keeps the _ProxyMeshes.asset GUID. The in-place path is used only when PreserveExistingMeshAsset is set on the
// same helper instance TryBuildProxy uses; every other caller stays on the create path unchanged.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Zombera.Editor
{
    internal sealed partial class StreamedCityProxyGeometryHelper
    {
        /// <summary>When true, WriteMeshAsset's collapse step rewrites the existing bundle instead of recreating it.</summary>
        internal bool PreserveExistingMeshAsset { get; set; }

        private static void WriteMeshAsset(string outputMeshAssetPath, List<ProxyOutput> outputs)
        {
            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: mesh delete old"))
            {
                var existingMeshAsset = AssetDatabase.LoadAssetAtPath<Object>(outputMeshAssetPath);
                if (existingMeshAsset != null)
                    AssetDatabase.DeleteAsset(outputMeshAssetPath);
            }

            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: mesh create asset"))
                AssetDatabase.CreateAsset(outputs[0].Mesh, outputMeshAssetPath);

            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: mesh add sub-assets"))
                for (var i = 1; i < outputs.Count; i++)
                    AssetDatabase.AddObjectToAsset(outputs[i].Mesh, outputMeshAssetPath);

            using (ModularSingleLevelHouseGeneratorTool.Step("  · proxy: mesh persist"))
            {
                // FORCEUPDATE IS CHEAPER THAN SAVING, WHICH IS THE OPPOSITE OF WHAT IT LOOKS LIKE.
                //
                // It reads as redundant — CreateAsset has just created and imported the file, and DeleteAsset
                // already made Unity notice the change — so it was replaced with SaveAssetIfDirty on the mesh
                // objects. MEASURED: that cost 1416 ms for this method against 1267 ms with ForceUpdate, because
                // CreateAsset's import has already happened either way and the save is work ON TOP of it,
                // whereas ForceUpdate only re-runs the importer over a file Unity just read.
                //
                // The real cost here is CreateAsset at 828 ms — writing an 82,000-vertex, 26-submesh mesh into
                // an asset. Reordering cannot avoid it; only writing less mesh would.
                AssetDatabase.ImportAsset(outputMeshAssetPath, ImportAssetOptions.ForceUpdate);
            }
        }

        /// <summary>
        ///     Rewrites the existing mesh bundle in place: matching names copy serialized data into the loaded Mesh
        ///     objects and keep pointing at them, new names are added as sub-assets, and unused sub-assets are
        ///     removed. The main object is never removed, so the asset keeps its identity and GUID.
        /// </summary>
        private static bool TryWriteMeshAssetInPlace(
            string outputMeshAssetPath, List<ProxyOutput> outputs, out string failureReason)
        {
            failureReason = string.Empty;
            var guidBefore = AssetDatabase.AssetPathToGUID(outputMeshAssetPath);
            var main = AssetDatabase.LoadMainAssetAtPath(outputMeshAssetPath) as Mesh;
            if (main == null)
            {
                WriteMeshAsset(outputMeshAssetPath, outputs);
                return TryVerifyMeshGuid(guidBefore, outputMeshAssetPath, out failureReason);
            }

            var existing = LoadExistingMeshes(outputMeshAssetPath);
            var used = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < outputs.Count; i++)
                ApplyOutputInPlace(outputs, i, existing, used, outputMeshAssetPath);

            RemoveUnusedMeshes(existing, used, main);
            EditorUtility.SetDirty(main);
            // Persist before the caller spawns renderers / saves the prefab: new sub-assets and copied mesh data
            // must exist on disk so the prefab's references resolve. Not batched for this in-place path.
            AssetDatabase.SaveAssets();
            RefreshOutputMeshes(outputs, outputMeshAssetPath);
            return TryVerifyMeshGuid(guidBefore, outputMeshAssetPath, out failureReason);
        }

        /// <summary>Re-reads the persisted bundle so spawned MeshFilters point at the live asset objects.</summary>
        private static void RefreshOutputMeshes(List<ProxyOutput> outputs, string outputMeshAssetPath)
        {
            var persisted = LoadExistingMeshes(outputMeshAssetPath);
            for (var i = 0; i < outputs.Count; i++)
            {
                if (persisted.TryGetValue(outputs[i].Name, out var mesh))
                    outputs[i] = new ProxyOutput(outputs[i].Name, mesh, outputs[i].Materials);
            }
        }

        private static Dictionary<string, Mesh> LoadExistingMeshes(string outputMeshAssetPath)
        {
            var meshes = new Dictionary<string, Mesh>(StringComparer.Ordinal);
            var all = AssetDatabase.LoadAllAssetsAtPath(outputMeshAssetPath);
            for (var i = 0; i < all.Length; i++)
            {
                if (all[i] is Mesh mesh && !string.IsNullOrEmpty(mesh.name))
                    meshes[mesh.name] = mesh;
            }

            return meshes;
        }

        private static void ApplyOutputInPlace(
            List<ProxyOutput> outputs,
            int index,
            Dictionary<string, Mesh> existing,
            HashSet<string> used,
            string outputMeshAssetPath)
        {
            var output = outputs[index];
            if (!existing.TryGetValue(output.Name, out var mesh))
            {
                AssetDatabase.AddObjectToAsset(output.Mesh, outputMeshAssetPath);
                used.Add(output.Name);
                return;
            }

            EditorUtility.CopySerialized(output.Mesh, mesh);
            Object.DestroyImmediate(output.Mesh);
            outputs[index] = new ProxyOutput(output.Name, mesh, output.Materials);
            used.Add(output.Name);
            EditorUtility.SetDirty(mesh);
        }

        private static void RemoveUnusedMeshes(
            Dictionary<string, Mesh> existing, HashSet<string> used, Mesh main)
        {
            foreach (var pair in existing)
            {
                if (used.Contains(pair.Key) || ReferenceEquals(pair.Value, main))
                    continue;

                AssetDatabase.RemoveObjectFromAsset(pair.Value);
                Object.DestroyImmediate(pair.Value);
            }
        }

        private static bool TryVerifyMeshGuid(string guidBefore, string outputMeshAssetPath, out string failureReason)
        {
            failureReason = string.Empty;
            if (string.IsNullOrEmpty(guidBefore))
                return true;

            var guidAfter = AssetDatabase.AssetPathToGUID(outputMeshAssetPath);
            if (string.Equals(guidBefore, guidAfter, StringComparison.Ordinal))
                return true;

            failureReason = "Proxy mesh asset GUID changed after in-place write: " + outputMeshAssetPath;
            return false;
        }
    }
}
#endif
