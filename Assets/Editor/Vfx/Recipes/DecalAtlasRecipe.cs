using UnityEngine;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>Procedural 4×4 decal atlas and the URP Shader Graph decal material.</summary>
    public static class DecalAtlasRecipe
    {
        private const int AtlasSize = 256;

        public static Material Generate()
        {
            var texture = VfxRecipeUtility.CreateTexture(
                VfxRecipeUtility.TextureRoot + "/DecalAtlas.png",
                AtlasSize,
                AtlasSize,
                BuildPixels());

            return VfxRecipeUtility.CreateOrUpdateMaterial(
                VfxRecipeUtility.MaterialRoot + "/DecalHole.mat",
                "Shader Graphs/Decal",
                texture,
                Color.white,
                material =>
                {
                    // URP's Shader Graphs/Decal names its albedo Base_Map, not _BaseMap.
                    if (material.HasProperty("Base_Map")) material.SetTexture("Base_Map", texture);
                    if (material.HasProperty("_DecalBlend")) material.SetFloat("_DecalBlend", 1f);
                    if (material.HasProperty("_NormalBlend")) material.SetFloat("_NormalBlend", 0f);
                });
        }

        private static Color[] BuildPixels()
        {
            var pixels = new Color[AtlasSize * AtlasSize];
            for (var y = 0; y < AtlasSize; y++)
            {
                for (var x = 0; x < AtlasSize; x++)
                {
                    var cellX = x / (AtlasSize / 4);
                    var cellY = y / (AtlasSize / 4);
                    var localX = (x % (AtlasSize / 4)) / (AtlasSize / 4f) * 2f - 1f;
                    var localY = (y % (AtlasSize / 4)) / (AtlasSize / 4f) * 2f - 1f;
                    var radius = Mathf.Sqrt(localX * localX + localY * localY);
                    if (cellX + cellY * 4 == VfxDecalPool.ScorchCell)
                    {
                        pixels[y * AtlasSize + x] = new Color(0.05f, 0.045f, 0.04f, SootAlpha(localX, localY, radius));
                        continue;
                    }

                    var edge = 0.35f + 0.25f * ((cellX + cellY) % 4) / 3f;
                    var alpha = Mathf.Clamp01((edge - radius) * 8f);
                    pixels[y * AtlasSize + x] = new Color(0.09f, 0.08f, 0.07f, alpha);
                }
            }

            return pixels;
        }

        // Irregular soot stamp: gently lobed edge, wide feather, dense core.
        private static float SootAlpha(float localX, float localY, float radius)
        {
            var angle = Mathf.Atan2(localY, localX);
            var edge = 0.85f + 0.05f * Mathf.Sin(angle * 3f) + 0.03f * Mathf.Sin(angle * 7f + 1.3f);
            var feather = Mathf.Clamp01((edge - radius) / 0.6f);
            return feather * feather * 0.95f;
        }
    }
}
