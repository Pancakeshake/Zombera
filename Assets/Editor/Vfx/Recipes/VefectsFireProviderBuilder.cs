using UnityEditor;
using UnityEngine;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>
    ///     Builds the Vefects Free Fire provider from the pack prefabs IN PLACE. It loads pack assets read-only, never
    ///     imports, dirties or saves them; only generated definitions and the provider asset are written.
    /// </summary>
    public static class VefectsFireProviderBuilder
    {
        public static bool PackExists()
        {
            return AssetDatabase.IsValidFolder(VefectsFireCatalog.PackFolder);
        }

        public static VfxPackProvider Build()
        {
            if (!PackExists()) return null;

            var definitions = new VfxEffectDefinition[VefectsFireCatalog.All.Length];
            for (var i = 0; i < definitions.Length; i++)
            {
                definitions[i] = CreateDefinition(VefectsFireCatalog.All[i]);
            }

            return WriteProvider(definitions);
        }

        private static VfxEffectDefinition CreateDefinition(VefectsFireEntry entry)
        {
            var near = AssetDatabase.LoadAssetAtPath<GameObject>(entry.NearPath);
            var mid = AssetDatabase.LoadAssetAtPath<GameObject>(entry.MidPath);
            return VfxRecipeUtility.CreateOrUpdateDefinition(
                entry.DefinitionPath,
                entry.KeyId,
                near,
                mid,
                null,
                entry.Category,
                entry.Overdraw,
                1,
                4,
                true);
        }

        private static VfxPackProvider WriteProvider(VfxEffectDefinition[] definitions)
        {
            var path = VefectsFireCatalog.ProviderPath;
            var provider = AssetDatabase.LoadAssetAtPath<VfxPackProvider>(path);
            var isNew = provider == null;
            if (isNew) provider = ScriptableObject.CreateInstance<VfxPackProvider>();

            var serialized = new SerializedObject(provider);
            serialized.FindProperty("providerId").stringValue = VefectsFireCatalog.ProviderId;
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
    }
}
