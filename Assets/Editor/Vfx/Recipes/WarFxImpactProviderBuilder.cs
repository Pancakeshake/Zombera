using UnityEditor;
using UnityEngine;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>
    /// Builds the WarFX bullet-impact provider from the owned JMO pack prefabs IN PLACE. Pack prefabs are
    /// loaded read-only; only generated definitions and the provider asset are written.
    /// </summary>
    public static class WarFxImpactProviderBuilder
    {
        public static bool PackExists()
        {
            return AssetDatabase.IsValidFolder(WarFxImpactCatalog.PackFolder);
        }

        public static VfxPackProvider Build()
        {
            if (!PackExists()) return null;

            VfxRecipeUtility.EnsureFolder(WarFxImpactCatalog.DefinitionRoot);
            var definitions = new VfxEffectDefinition[WarFxImpactCatalog.All.Length];
            for (var i = 0; i < definitions.Length; i++)
            {
                definitions[i] = CreateDefinition(WarFxImpactCatalog.All[i]);
            }

            return WriteProvider(definitions);
        }

        // WarFX ships no simplified LOD, so Mid reuses the full prefab and Far stays empty.
        private static VfxEffectDefinition CreateDefinition(WarFxImpactEntry entry)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.PrefabPath);
            return VfxRecipeUtility.CreateOrUpdateDefinition(
                entry.DefinitionPath, entry.KeyId, prefab, prefab, null,
                VfxCategory.Impact, OverdrawClass.Small, 4, 16);
        }

        private static VfxPackProvider WriteProvider(VfxEffectDefinition[] definitions)
        {
            var path = WarFxImpactCatalog.ProviderPath;
            var provider = AssetDatabase.LoadAssetAtPath<VfxPackProvider>(path);
            var isNew = provider == null;
            if (isNew) provider = ScriptableObject.CreateInstance<VfxPackProvider>();

            var serialized = new SerializedObject(provider);
            serialized.FindProperty("providerId").stringValue = WarFxImpactCatalog.ProviderId;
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

    /// <summary>One WarFX impact row. Pure data; the builder loads the named pack prefab.</summary>
    public readonly struct WarFxImpactEntry
    {
        public WarFxImpactEntry(string keyId, string name, string prefab)
        {
            KeyId = keyId;
            Name = name;
            Prefab = prefab;
        }

        public string KeyId { get; }
        public string Name { get; }
        public string Prefab { get; }
        public string PrefabPath => WarFxImpactCatalog.PackFolder + "/" + Prefab + ".prefab";
        public string DefinitionPath => WarFxImpactCatalog.DefinitionRoot + "/" + Name + ".asset";
    }

    /// <summary>
    /// Bullet impacts the WarFX pack covers. Its particle shaders are unlit with no LightMode tag, so URP draws
    /// them; the Lit bullet-hole variants use surface shaders and are not used (the DBuffer decal ring draws holes).
    /// Grass, snow, mud, glass, water and flesh stay on the in-house prefabs.
    /// </summary>
    public static class WarFxImpactCatalog
    {
        public const string PackFolder = "Assets/JMO Assets/WarFX/_Effects/Bullet Impacts";
        public const string ProviderId = "WarFX";
        public const string DefinitionRoot = "Assets/01_Game/00_Framework/Vfx/Generated/Definitions/WarFx";
        public const string ProviderPath = "Assets/01_Game/00_Framework/Vfx/Generated/Providers/WarFxImpactProvider.asset";

        public static readonly WarFxImpactEntry[] All =
        {
            new WarFxImpactEntry("impact.bullet.concrete", "BulletConcrete", "WFX_BImpact Concrete NoCollision"),
            new WarFxImpactEntry("impact.bullet.dirt", "BulletDirt", "WFX_BImpact Dirt"),
            new WarFxImpactEntry("impact.bullet.metal", "BulletMetal", "WFX_BImpact Metal"),
            new WarFxImpactEntry("impact.bullet.sand", "BulletSand", "WFX_BImpact Sand"),
            new WarFxImpactEntry("impact.bullet.wood", "BulletWood", "WFX_BImpact Wood NoCollision")
        };
    }
}
