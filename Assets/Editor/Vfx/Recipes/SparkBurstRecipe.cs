using UnityEngine;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Procedural spark streak and its additive URP particle prefab.</summary>
    public static class SparkBurstRecipe
    {
        private const int Width = 32;
        private const int Height = 128;

        public static VfxEffectDefinition Generate()
        {
            var texture = VfxRecipeUtility.CreateTexture(
                VfxRecipeUtility.TextureRoot + "/SparkStreak.png",
                Width,
                Height,
                BuildPixels());

            var material = VfxRecipeUtility.CreateOrUpdateMaterial(
                VfxRecipeUtility.MaterialRoot + "/SparkBurst.mat",
                "Universal Render Pipeline/Particles/Unlit",
                texture,
                new Color(1f, 0.72f, 0.22f, 1f));

            var prefab = VfxRecipeUtility.CreateParticlePrefab(
                VfxRecipeUtility.PrefabRoot + "/VFX_SparkBurst.prefab",
                "VFX_SparkBurst",
                material,
                new Color(1f, 0.72f, 0.22f, 1f),
                0.35f,
                3.5f,
                0.12f,
                12);

            return VfxRecipeUtility.CreateOrUpdateDefinition(
                VfxRecipeUtility.DefinitionRoot + "/SparkBurst.asset",
                "impact.bullet.metal",
                prefab,
                prefab,
                prefab,
                VfxCategory.Impact,
                OverdrawClass.Tiny,
                4,
                24);
        }

        private static Color[] BuildPixels()
        {
            var pixels = new Color[Width * Height];
            for (var y = 0; y < Height; y++)
            {
                var v = (y + 0.5f) / Height;
                var taper = 1f - Mathf.Abs(v * 2f - 1f);
                for (var x = 0; x < Width; x++)
                {
                    var u = (x + 0.5f) / Width * 2f - 1f;
                    var alpha = Mathf.Clamp01((1f - Mathf.Abs(u)) * taper);
                    pixels[y * Width + x] = new Color(1f, 1f, 1f, alpha * alpha);
                }
            }

            return pixels;
        }
    }
}
