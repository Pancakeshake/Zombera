using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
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
            if (entry.UrpSparks)
            {
                prefab = BuildUrpSparksCopy(prefab, entry.Name);
            }

            return VfxRecipeUtility.CreateOrUpdateDefinition(
                entry.DefinitionPath, entry.KeyId, prefab, prefab, null,
                VfxCategory.Impact, OverdrawClass.Small, 4, 16);
        }

        // WarFX "Additive Alpha8" draws the metal sparks as solid white rods under URP (V3 critic-3).
        // The generated copy draws the same pack textures through URP Particles/Unlit, additive.
        private static GameObject BuildUrpSparksCopy(GameObject prefab, string name)
        {
            if (prefab == null) return null;
            var copy = Object.Instantiate(prefab);
            try
            {
                foreach (var renderer in copy.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    var source = renderer.sharedMaterial;
                    renderer.sharedMaterial = UrpAdditive(source, name);
                    if (renderer.sharedMaterial != source) TintSparks(renderer.GetComponent<ParticleSystem>());
                }

                return PrefabUtility.SaveAsPrefabAsset(copy, VfxRecipeUtility.PrefabRoot + "/WarFx" + name + ".prefab");
            }
            finally
            {
                Object.DestroyImmediate(copy);
            }
        }

        // The pack's spark _TintColor is neutral grey (0.5, doubled to white) and Alpha8 carries no colour,
        // so the sparks read as white rods (V3b critic-4). The user asked to tint them (V4); the tint rides
        // on the copy's start colour because Additive colour mode takes rgb from the particle.
        private static readonly Color SparkTint = new(1f, 0.68f, 0.3f, 1f);

        private static void TintSparks(ParticleSystem system)
        {
            if (system == null) return;
            var main = system.main;
            var start = main.startColor;
            // shortcut: gradient start colours collapse to start.color; the metal pack uses Color/TwoColors only.
            main.startColor = start.mode == ParticleSystemGradientMode.TwoColors
                ? new ParticleSystem.MinMaxGradient(start.colorMin * SparkTint, start.colorMax * SparkTint)
                : new ParticleSystem.MinMaxGradient(start.color * SparkTint);
        }

        private static Material UrpAdditive(Material source, string name)
        {
            if (source == null || source.shader.name != "WFX/Additive Alpha8") return source;
            return VfxRecipeUtility.CreateOrUpdateMaterial(
                VfxRecipeUtility.MaterialRoot + "/WarFx" + name + "_" + source.name.Replace(' ', '_') + ".mat",
                "Universal Render Pipeline/Particles/Unlit",
                source.GetTexture("_MainTex") as Texture2D,
                Color.white,
                SetAdditive);
        }

        private static void SetAdditive(Material material)
        {
            material.SetFloat("_Surface", 1f);
            material.SetFloat("_Blend", 2f);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.One);
            material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            material.SetFloat("_ZWrite", 0f);
            // The WarFX textures import as Alpha8, which samples rgb=0; Additive colour mode takes rgb from the particle.
            material.SetFloat("_ColorMode", 1f);
            material.SetVector("_BaseColorAddSubDiff", new Vector4(1f, 0f, 0f, 0f));
            material.EnableKeyword("_COLORADDSUBDIFF_ON");
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.renderQueue = (int)RenderQueue.Transparent;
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
        public WarFxImpactEntry(string keyId, string name, string prefab, bool urpSparks = false)
        {
            KeyId = keyId;
            Name = name;
            Prefab = prefab;
            UrpSparks = urpSparks;
        }

        public string KeyId { get; }
        public string Name { get; }
        public string Prefab { get; }
        public bool UrpSparks { get; }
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
            new WarFxImpactEntry("impact.bullet.metal", "BulletMetal", "WFX_BImpact Metal", urpSparks: true),
            new WarFxImpactEntry("impact.bullet.sand", "BulletSand", "WFX_BImpact Sand"),
            new WarFxImpactEntry("impact.bullet.wood", "BulletWood", "WFX_BImpact Wood NoCollision")
        };
    }
}
