using UnityEngine;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Procedural soft dust puff used by the in-house impact/fallback definition.</summary>
    public static class DustPuffRecipe
    {
        private const int Size = 64;

        public static VfxEffectDefinition Generate()
        {
            var texture = VfxRecipeUtility.CreateTexture(
                VfxRecipeUtility.TextureRoot + "/DustPuff.png",
                Size,
                Size,
                BuildPixels());

            var material = VfxRecipeUtility.CreateOrUpdateMaterial(
                VfxRecipeUtility.MaterialRoot + "/DustPuff.mat",
                "Universal Render Pipeline/Particles/Unlit",
                texture,
                new Color(0.68f, 0.62f, 0.52f, 0.55f));

            var prefab = VfxRecipeUtility.CreateParticlePrefab(
                VfxRecipeUtility.PrefabRoot + "/VFX_DustPuff.prefab",
                "VFX_DustPuff",
                material,
                new Color(0.68f, 0.62f, 0.52f, 0.55f),
                0.8f,
                1.2f,
                0.45f,
                10);

            return VfxRecipeUtility.CreateOrUpdateDefinition(
                VfxRecipeUtility.DefinitionRoot + "/DustPuff.asset",
                "impact.bullet.concrete",
                prefab,
                prefab,
                prefab,
                VfxCategory.Impact,
                OverdrawClass.Small,
                6,
                32);
        }

        private static Color[] BuildPixels()
        {
            var pixels = new Color[Size * Size];
            for (var y = 0; y < Size; y++)
            {
                for (var x = 0; x < Size; x++)
                {
                    var dx = (x + 0.5f) / Size * 2f - 1f;
                    var dy = (y + 0.5f) / Size * 2f - 1f;
                    var radial = 1f - Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                    var noise = 0.65f + 0.35f * Mathf.Sin(x * 1.7f + y * 2.3f);
                    var alpha = Mathf.Clamp01(radial * radial * noise);
                    pixels[y * Size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            return pixels;
        }
    }
}
