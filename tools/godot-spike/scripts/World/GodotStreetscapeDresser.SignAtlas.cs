// Catalogs without a signed facade use the same lettering as the baked kit signs.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private Texture2D[] _wordTex;
        private Texture2D[] WordTextures => _wordTex ??= BuildWordTextures();

        private static Texture2D[] BuildWordTextures()
        {
            string[] profiles = { "supermarket", "clinic", "bakery", "cafe", "mechanic", "pharmacy", "deli", "hardware-store" };
            using var atlas = GD.Load<Texture2D>(StorefrontLettering.Artwork).GetImage();
            if (atlas.IsCompressed()) atlas.Decompress();
            var words = new Texture2D[profiles.Length];
            for (int i = 0; i < words.Length; i++)
            {
                using var cropped = atlas.GetRegion(StorefrontLettering.Region(profiles[i], false));
                cropped.GenerateMipmaps();
                words[i] = ImageTexture.CreateFromImage(cropped);
            }
            return words;
        }
    }
}
