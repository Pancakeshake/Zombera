using UnityEditor;
using UnityEngine;
using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Writes the InHouse provider and VfxSettings with all values applied before CreateAsset.</summary>
    public static class InHouseSettingsWriter
    {
        public static InHouseProvider WriteProvider(VfxEffectDefinition[] definitions)
        {
            var provider = AssetDatabase.LoadAssetAtPath<InHouseProvider>(VfxRecipeUtility.ProviderPath);
            var isNew = provider == null;
            if (isNew) provider = ScriptableObject.CreateInstance<InHouseProvider>();
            ApplyProvider(provider, definitions);
            if (isNew) AssetDatabase.CreateAsset(provider, VfxRecipeUtility.ProviderPath);
            else EditorUtility.SetDirty(provider);
            AssetDatabase.SaveAssetIfDirty(provider);
            return provider;
        }

        public static VfxSettings WriteSettings(
            InHouseProvider provider,
            VfxPackProvider fireProvider,
            VfxPackProvider explosionProvider,
            Material decalMaterial,
            InHouseImpactRow[] rows)
        {
            var settings = AssetDatabase.LoadAssetAtPath<VfxSettings>(VfxRecipeUtility.SettingsPath);
            var isNew = settings == null;
            if (isNew) settings = ScriptableObject.CreateInstance<VfxSettings>();
            ApplySettings(settings, provider, fireProvider, explosionProvider, decalMaterial, rows);
            if (isNew) AssetDatabase.CreateAsset(settings, VfxRecipeUtility.SettingsPath);
            else EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            return settings;
        }

        private static void ApplyProvider(InHouseProvider provider, VfxEffectDefinition[] definitions)
        {
            var serialized = new SerializedObject(provider);
            serialized.FindProperty("providerId").stringValue = "InHouse";
            var array = serialized.FindProperty("definitions");
            array.arraySize = definitions.Length;
            for (var i = 0; i < definitions.Length; i++)
            {
                array.GetArrayElementAtIndex(i).objectReferenceValue = definitions[i];
            }

            // No generic fallback: every in-house key is explicit, so fire keys resolve to nothing when the
            // Vefects provider is absent (the fire chat accepts that) instead of borrowing an impact puff.
            serialized.FindProperty("fallback").objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ApplySettings(
            VfxSettings settings,
            InHouseProvider provider,
            VfxPackProvider fireProvider,
            VfxPackProvider explosionProvider,
            Material decalMaterial,
            InHouseImpactRow[] rows)
        {
            var serialized = new SerializedObject(settings);
            var providers = serialized.FindProperty("providers");
            var fire = fireProvider != null;
            var explosion = explosionProvider != null;
            var index = 0;
            providers.arraySize = (explosion ? 1 : 0) + (fire ? 1 : 0) + 1;
            if (explosion) providers.GetArrayElementAtIndex(index++).objectReferenceValue = explosionProvider;
            if (fire) providers.GetArrayElementAtIndex(index++).objectReferenceValue = fireProvider;
            providers.GetArrayElementAtIndex(index).objectReferenceValue = provider;
            serialized.FindProperty("decalMaterial").objectReferenceValue = decalMaterial;
            serialized.FindProperty("dustMotesHeightThreshold").floatValue = 12f;
            serialized.FindProperty("fallbackSurface").enumValueIndex = (int)SurfaceKind.Concrete;
            serialized.FindProperty("maxLights").intValue = 6;
            serialized.FindProperty("globalOverdrawCap").floatValue = 1.5f;
            serialized.FindProperty("globalActiveCap").intValue = 64;
            serialized.FindProperty("handleCapacity").intValue = 128;
            WriteCaps(serialized);
            WriteRows(serialized, rows);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void WriteCaps(SerializedObject serialized)
        {
            var caps = serialized.FindProperty("categoryCaps");
            caps.arraySize = VfxCategoryCaps.CategoryCount;
            for (var i = 0; i < VfxCategoryCaps.CategoryCount; i++)
            {
                var category = (VfxCategory)i;
                var cap = VfxCategoryCaps.Default(category);
                var item = caps.GetArrayElementAtIndex(i);
                item.FindPropertyRelative("Category").enumValueIndex = i;
                item.FindPropertyRelative("MaxActive").intValue = cap.MaxActive;
                item.FindPropertyRelative("MaxNewPerFrame").intValue = cap.MaxNewPerFrame;
                item.FindPropertyRelative("OverdrawCap").floatValue = cap.OverdrawCap;
            }
        }

        private static void WriteRows(SerializedObject serialized, InHouseImpactRow[] rows)
        {
            var array = serialized.FindProperty("impactRows");
            array.arraySize = rows.Length;
            for (var i = 0; i < rows.Length; i++)
            {
                var item = array.GetArrayElementAtIndex(i);
                item.FindPropertyRelative("Surface").enumValueIndex = (int)rows[i].Surface;
                item.FindPropertyRelative("Class").enumValueIndex = (int)rows[i].Class;
                item.FindPropertyRelative("EffectKey").stringValue = rows[i].EffectKey;
                item.FindPropertyRelative("DecalKey").stringValue = rows[i].DecalKey;
                item.FindPropertyRelative("SfxCue").stringValue = rows[i].SfxCue;
                item.FindPropertyRelative("Scale").floatValue = rows[i].Scale;
            }
        }
    }
}
