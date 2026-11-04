using System.IO;
using UnityEditor;
using UnityEngine;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>
    ///     Builds the Vefects Explosions/Zap provider from the pack prefabs IN PLACE. Pack assets are only loaded,
    ///     never imported, dirtied or saved; the builder writes its own definition assets and provider under
    ///     Generated/Providers. Run it from the Generate In-House step in a Unity slot (the pack is not in the lab).
    /// </summary>
    public static class VefectsExplosionProviderBuilder
    {
        public static bool PackExists()
        {
            return AssetDatabase.IsValidFolder(VefectsExplosionTable.ExplosionPackFolder)
                   || AssetDatabase.IsValidFolder(VefectsExplosionTable.ZapPackFolder);
        }

        public static VfxPackProvider Build()
        {
            if (!PackExists()) return null;

            var rows = VefectsExplosionPlan.Build();
            VfxRecipeUtility.EnsureFolder(VefectsExplosionTable.DefinitionRoot);
            VfxRecipeUtility.EnsureFolder(VefectsExplosionTable.ProviderFolder);
            LogMissingPrefabs();

            var definitions = new VfxEffectDefinition[rows.Length];
            for (var i = 0; i < rows.Length; i++) definitions[i] = CreateDefinition(rows[i]);
            return WriteProvider(definitions);
        }

        private static VfxEffectDefinition CreateDefinition(VefectsExplosionPlanRow row)
        {
            var near = AssetDatabase.LoadAssetAtPath<GameObject>(row.NearPath);
            if (near == null) Debug.LogWarning("[Vfx] Vefects explosion prefab missing for " + row.KeyId);

            var mid = row.MidStripped ? near : AssetDatabase.LoadAssetAtPath<GameObject>(row.MidPath);
            var definition = VfxRecipeUtility.CreateOrUpdateDefinition(
                row.DefinitionPath,
                row.KeyId,
                near,
                mid,
                null,
                row.Category,
                row.Overdraw,
                row.Prewarm,
                row.Max,
                row.LongLived);
            VfxRecipeUtility.ConfigureExplosionDefinition(
                definition, row.MidStripped, row.LargeNearCap, row.LightSeconds);
            return definition;
        }

        private static VfxPackProvider WriteProvider(VfxEffectDefinition[] definitions)
        {
            var path = VefectsExplosionTable.ProviderPath;
            var provider = AssetDatabase.LoadAssetAtPath<VfxPackProvider>(path);
            var isNew = provider == null;
            if (isNew) provider = ScriptableObject.CreateInstance<VfxPackProvider>();

            var serialized = new SerializedObject(provider);
            serialized.FindProperty("providerId").stringValue = VefectsExplosionTable.ProviderId;
            var array = serialized.FindProperty("definitions");
            array.arraySize = definitions.Length;
            for (var i = 0; i < definitions.Length; i++)
            {
                array.GetArrayElementAtIndex(i).objectReferenceValue = definitions[i];
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
            if (isNew) AssetDatabase.CreateAsset(provider, path);
            else EditorUtility.SetDirty(provider);
            AssetDatabase.SaveAssetIfDirty(provider);
            return provider;
        }

        private static void LogMissingPrefabs()
        {
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var missing = VefectsExplosionTable.MissingPrefabKeys(projectRoot);
            for (var i = 0; i < missing.Length; i++)
            {
                Debug.LogWarning("[Vfx] Vefects explosion/provider key has no prefab: " + missing[i]);
            }
        }
    }
}
