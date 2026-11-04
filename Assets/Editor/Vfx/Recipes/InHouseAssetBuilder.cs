using UnityEngine;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Everything one Generate run created, kept for the verifier.</summary>
    public sealed class InHouseAssetSet
    {
        public Texture2D[] Textures;
        public Material[] Materials;
        public VfxEffectDefinition[] Definitions;
        public InHouseProvider Provider;
        public VfxPackProvider FireProvider;
        public VfxPackProvider ExplosionProvider;
        public VfxSettings Settings;
        public InHouseImpactRow[] Rows;
    }

    /// <summary>Orchestrates textures, materials, prefabs, definitions, provider and settings.</summary>
    public static class InHouseAssetBuilder
    {
        private const int TextureCount = 7;

        public static InHouseAssetSet Build()
        {
            var set = new InHouseAssetSet
            {
                Textures = InHouseTextureRecipe.GenerateTextures(),
                Rows = InHouseImpactRows.Build()
            };
            if (set.Textures.Length != TextureCount) return set;

            set.Materials = InHouseTextureRecipe.GenerateMaterials(set.Textures);
            var decalMaterial = DecalAtlasRecipe.Generate();
            set.Definitions = new VfxEffectDefinition[InHouseCatalog.All.Length];
            for (var i = 0; i < InHouseCatalog.All.Length; i++)
            {
                set.Definitions[i] = CreateDefinition(InHouseCatalog.All[i], set.Materials);
            }

            set.FireProvider = VefectsFireProviderBuilder.Build();
            set.ExplosionProvider = VefectsExplosionProviderBuilder.Build();
            set.Provider = InHouseSettingsWriter.WriteProvider(set.Definitions);
            set.Settings = InHouseSettingsWriter.WriteSettings(
                set.Provider,
                set.FireProvider,
                set.ExplosionProvider,
                decalMaterial,
                set.Rows);
            return set;
        }

        private static VfxEffectDefinition CreateDefinition(InHouseEffect effect, Material[] materials)
        {
            var near = effect.FarOnly
                ? null
                : InHousePrefabRecipe.Create(effect, effect.BurstCount, string.Empty, materials);
            var mid = effect.HasMid && !effect.FarOnly
                ? InHousePrefabRecipe.Create(effect, effect.MidCount, InHousePrefabRecipe.MidSuffix, materials)
                : null;
            var far = effect.HasFar
                ? InHousePrefabRecipe.Create(effect, 1, InHousePrefabRecipe.FarSuffix, materials)
                : null;

            return VfxRecipeUtility.CreateOrUpdateDefinition(
                VfxRecipeUtility.DefinitionRoot + "/" + effect.Name + ".asset",
                effect.KeyId,
                near,
                mid,
                far,
                effect.Category,
                effect.Overdraw,
                effect.Prewarm,
                effect.Max,
                effect.LongLived);
        }
    }
}
