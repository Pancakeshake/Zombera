using UnityEngine;

namespace Zombera.Vfx.Editor
{
    /// <summary>Builds the seven procedural particle textures and one shared material per texture id.</summary>
    public static class InHouseTextureRecipe
    {
        private const int TextureCount = 7;
        private const int PuffSize = 64;
        private const int SparkWidth = 32;
        private const int SparkHeight = 128;
        private const int DetailSize = 64;

        public static Texture2D[] GenerateTextures()
        {
            var textures = new Texture2D[TextureCount];
            for (var i = 0; i < TextureCount; i++)
            {
                var id = (InHouseTexture)i;
                textures[i] = VfxRecipeUtility.CreateTexture(
                    TexturePath(id),
                    Width(id),
                    Height(id),
                    BuildPixels(id));
            }

            return textures;
        }

        public static Material[] GenerateMaterials(Texture2D[] textures)
        {
            var materials = new Material[TextureCount];
            for (var i = 0; i < TextureCount; i++)
            {
                materials[i] = VfxRecipeUtility.CreateOrUpdateMaterial(
                    MaterialPath((InHouseTexture)i),
                    "Universal Render Pipeline/Particles/Unlit",
                    textures[i],
                    Color.white);
            }

            return materials;
        }

        public static string TexturePath(InHouseTexture id)
        {
            switch (id)
            {
                case InHouseTexture.Puff: return VfxRecipeUtility.TextureRoot + "/DustPuff.png";
                case InHouseTexture.Spark: return VfxRecipeUtility.TextureRoot + "/SparkStreak.png";
                case InHouseTexture.Chunk: return VfxRecipeUtility.TextureRoot + "/Chunk.png";
                case InHouseTexture.Droplet: return VfxRecipeUtility.TextureRoot + "/Droplet.png";
                case InHouseTexture.Ring: return VfxRecipeUtility.TextureRoot + "/Ring.png";
                case InHouseTexture.Flash: return VfxRecipeUtility.TextureRoot + "/Flash.png";
                default: return VfxRecipeUtility.TextureRoot + "/Wisp.png";
            }
        }

        public static string MaterialPath(InHouseTexture id)
        {
            switch (id)
            {
                case InHouseTexture.Puff: return VfxRecipeUtility.MaterialRoot + "/DustPuff.mat";
                case InHouseTexture.Spark: return VfxRecipeUtility.MaterialRoot + "/SparkBurst.mat";
                case InHouseTexture.Chunk: return VfxRecipeUtility.MaterialRoot + "/Chunk.mat";
                case InHouseTexture.Droplet: return VfxRecipeUtility.MaterialRoot + "/Droplet.mat";
                case InHouseTexture.Ring: return VfxRecipeUtility.MaterialRoot + "/Ring.mat";
                case InHouseTexture.Flash: return VfxRecipeUtility.MaterialRoot + "/Flash.mat";
                default: return VfxRecipeUtility.MaterialRoot + "/Wisp.mat";
            }
        }

        private static int Width(InHouseTexture id) => id == InHouseTexture.Spark ? SparkWidth : Size(id);

        private static int Height(InHouseTexture id) => id == InHouseTexture.Spark ? SparkHeight : Size(id);

        private static int Size(InHouseTexture id) => id == InHouseTexture.Puff ? PuffSize : DetailSize;

        private static Color[] BuildPixels(InHouseTexture id)
        {
            switch (id)
            {
                case InHouseTexture.Puff: return BuildPuff();
                case InHouseTexture.Spark: return BuildSpark();
                case InHouseTexture.Chunk: return BuildChunk();
                case InHouseTexture.Droplet: return BuildDroplet();
                case InHouseTexture.Ring: return BuildRing();
                case InHouseTexture.Flash: return BuildFlash();
                default: return BuildWisp();
            }
        }

        private static Color[] BuildPuff()
        {
            var pixels = new Color[PuffSize * PuffSize];
            for (var y = 0; y < PuffSize; y++)
            {
                for (var x = 0; x < PuffSize; x++)
                {
                    var dx = (x + 0.5f) / PuffSize * 2f - 1f;
                    var dy = (y + 0.5f) / PuffSize * 2f - 1f;
                    var radial = 1f - Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                    var noise = 0.65f + 0.35f * Mathf.Sin(x * 1.7f + y * 2.3f);
                    pixels[y * PuffSize + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(radial * radial * noise));
                }
            }

            return pixels;
        }

        private static Color[] BuildSpark()
        {
            var pixels = new Color[SparkWidth * SparkHeight];
            for (var y = 0; y < SparkHeight; y++)
            {
                var v = (y + 0.5f) / SparkHeight;
                var taper = 1f - Mathf.Abs(v * 2f - 1f);
                for (var x = 0; x < SparkWidth; x++)
                {
                    var u = (x + 0.5f) / SparkWidth * 2f - 1f;
                    var alpha = Mathf.Clamp01((1f - Mathf.Abs(u)) * taper);
                    pixels[y * SparkWidth + x] = new Color(1f, 1f, 1f, alpha * alpha);
                }
            }

            return pixels;
        }

        private static Color[] BuildChunk()
        {
            var pixels = new Color[DetailSize * DetailSize];
            for (var y = 0; y < DetailSize; y++)
            {
                for (var x = 0; x < DetailSize; x++)
                {
                    var dx = Mathf.Abs((x + 0.5f) / DetailSize * 2f - 1f);
                    var dy = Mathf.Abs((y + 0.5f) / DetailSize * 2f - 1f);
                    var edge = 0.55f + 0.22f * Mathf.Sin(x * 0.7f) * Mathf.Cos(y * 0.9f);
                    var alpha = dx < edge && dy < edge ? Mathf.Clamp01((edge - Mathf.Max(dx, dy)) * 8f) : 0f;
                    pixels[y * DetailSize + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            return pixels;
        }

        private static Color[] BuildDroplet()
        {
            var pixels = new Color[DetailSize * DetailSize];
            for (var y = 0; y < DetailSize; y++)
            {
                var v = (y + 0.5f) / DetailSize;
                var width = Mathf.Sin(v * Mathf.PI) * 0.45f;
                for (var x = 0; x < DetailSize; x++)
                {
                    var u = (x + 0.5f) / DetailSize * 2f - 1f;
                    var alpha = Mathf.Clamp01(1f - Mathf.Abs(u) / Mathf.Max(width, 0.02f));
                    pixels[y * DetailSize + x] = new Color(1f, 1f, 1f, alpha * alpha);
                }
            }

            return pixels;
        }

        private static Color[] BuildRing()
        {
            var pixels = new Color[DetailSize * DetailSize];
            for (var y = 0; y < DetailSize; y++)
            {
                for (var x = 0; x < DetailSize; x++)
                {
                    var dx = (x + 0.5f) / DetailSize * 2f - 1f;
                    var dy = (y + 0.5f) / DetailSize * 2f - 1f;
                    var radius = Mathf.Sqrt(dx * dx + dy * dy);
                    var alpha = Mathf.Clamp01(1f - Mathf.Abs(radius - 0.68f) * 7f);
                    pixels[y * DetailSize + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            return pixels;
        }

        private static Color[] BuildFlash()
        {
            var pixels = new Color[DetailSize * DetailSize];
            for (var y = 0; y < DetailSize; y++)
            {
                for (var x = 0; x < DetailSize; x++)
                {
                    var dx = (x + 0.5f) / DetailSize * 2f - 1f;
                    var dy = (y + 0.5f) / DetailSize * 2f - 1f;
                    var radius = Mathf.Sqrt(dx * dx + dy * dy);
                    var glow = Mathf.Clamp01(1f - radius * radius);
                    var rays = Mathf.Clamp01((Mathf.Abs(dx) < 0.06f || Mathf.Abs(dy) < 0.06f) ? 0.55f : 0f);
                    pixels[y * DetailSize + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(glow * glow + rays));
                }
            }

            return pixels;
        }

        private static Color[] BuildWisp()
        {
            var pixels = new Color[DetailSize * DetailSize];
            for (var y = 0; y < DetailSize; y++)
            {
                var v = (y + 0.5f) / DetailSize;
                for (var x = 0; x < DetailSize; x++)
                {
                    var u = (x + 0.5f) / DetailSize * 2f - 1f;
                    var wander = Mathf.Sin(v * 7f) * 0.18f;
                    var width = 0.5f * (1f - v) + 0.08f;
                    var alpha = Mathf.Clamp01(1f - Mathf.Abs(u - wander) / width) * (1f - v * 0.5f);
                    pixels[y * DetailSize + x] = new Color(1f, 1f, 1f, alpha * alpha * 0.7f);
                }
            }

            return pixels;
        }
    }
}
