// Asset half of HousePlanBaker: writes/updates the HousePlanAsset (plan + chunk references + weights) through a
// SerializedObject, so the runtime asset keeps serialized-field ownership of its data, and binds that asset to the
// source prefab root's HouseIdentity (adding the component the first time only).

#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Interiors;
using Zombera.World.City.Interiors;

namespace Zombera.World.City.Editor.Interiors
{
    public static partial class HousePlanBaker
    {
        private static bool TryWritePlanAsset(
            string prefabPath,
            HousePlanData plan,
            HouseChunkSet chunks,
            out HousePlanAsset asset,
            out string reason)
        {
            asset = null;
            reason = null;

            var folder = ResolveChunkFolder(prefabPath);
            EnsureFolder(folder);
            var baseName = Path.GetFileNameWithoutExtension(prefabPath);
            var assetPath = folder + "/" + baseName + "_Plan.asset";

            asset = AssetDatabase.LoadAssetAtPath<HousePlanAsset>(assetPath);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<HousePlanAsset>();
                AssetDatabase.CreateAsset(asset, assetPath);
            }

            asset.EditorSetPlan(plan);
            var serialized = new SerializedObject(asset);
            serialized.FindProperty("_archetypeKey").stringValue = baseName;
            SetObjectArray(serialized.FindProperty("_storeyChunks"), chunks.Storeys);
            serialized.FindProperty("_roofChunk").objectReferenceValue = chunks.Roof;
            SetIntArray(serialized.FindProperty("_chunkWeights"), chunks.Weights);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            return true;
        }

        private static bool TryBindSourceIdentity(
            GameObject contents, string prefabPath, HousePlanAsset asset, out string reason)
        {
            reason = null;
            var identity = contents.GetComponent<HouseIdentity>();
            if (identity == null) identity = contents.AddComponent<HouseIdentity>();

            var serialized = new SerializedObject(identity);
            serialized.FindProperty("_plan").objectReferenceValue = asset;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            PrefabUtility.SaveAsPrefabAsset(contents, prefabPath, out var saved);
            if (saved) return true;
            reason = "SaveAsPrefabAsset failed for source prefab " + prefabPath;
            return false;
        }

        private static void SetObjectArray(SerializedProperty property, GameObject[] values)
        {
            property.arraySize = values.Length;
            for (var i = 0; i < values.Length; i++)
                property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static void SetIntArray(SerializedProperty property, int[] values)
        {
            property.arraySize = values.Length;
            for (var i = 0; i < values.Length; i++)
                property.GetArrayElementAtIndex(i).intValue = values[i];
        }
    }
}
#endif
