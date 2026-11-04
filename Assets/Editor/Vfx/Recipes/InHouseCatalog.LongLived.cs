using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    /// <summary>
    ///     Looping, rate-driven ambient and locomotion emitters. Their prefabs loop with the authored emission rate as
    ///     the 1.0 reference so <c>VfxService.SetRate</c> scales them without rebuilding the prefab.
    /// </summary>
    public static partial class InHouseCatalog
    {
        internal static readonly InHouseEffect[] LongLivedEffects =
        {
            new InHouseEffect("wheel.dust", "WheelDust", VfxCategory.Movement, OverdrawClass.Small,
                4, 24, InHouseTexture.Puff, new InHouseColor(0.58f, 0.52f, 0.42f, 0.4f),
                3f, 0.7f, 0.38f, 10, 0.02f, InHouseShape.Hemisphere, true, false, true),
            new InHouseEffect("wheel.spray", "WheelSpray", VfxCategory.Movement, OverdrawClass.Tiny,
                4, 24, InHouseTexture.Droplet, new InHouseColor(0.7f, 0.85f, 1f, 0.65f),
                2f, 2.4f, 0.18f, 14, 0.5f, InHouseShape.Cone, true, false, true),
            new InHouseEffect("hoof.dust", "HoofDust", VfxCategory.Movement, OverdrawClass.Small,
                4, 20, InHouseTexture.Puff, new InHouseColor(0.62f, 0.56f, 0.46f, 0.4f),
                3f, 0.5f, 0.32f, 8, 0.02f, InHouseShape.Hemisphere, true, false, true),
            new InHouseEffect("ambient.flies", "AmbientFlies", VfxCategory.Ambient, OverdrawClass.Tiny,
                4, 24, InHouseTexture.Wisp, new InHouseColor(0.05f, 0.07f, 0.03f, 0.85f),
                4f, 0.25f, 0.04f, 12, 0f, InHouseShape.Sphere, true, false, true, false, true),
            new InHouseEffect("ambient.steam", "AmbientSteam", VfxCategory.Ambient, OverdrawClass.Small,
                3, 24, InHouseTexture.Wisp, new InHouseColor(0.86f, 0.88f, 0.9f, 0.22f),
                5f, 0.8f, 0.45f, 8, -0.03f, InHouseShape.Cone, true, false, true),
            new InHouseEffect("ambient.smoke_column", "AmbientSmokeColumn", VfxCategory.Ambient,
                OverdrawClass.Medium, 1, 6, InHouseTexture.Puff, new InHouseColor(0.28f, 0.27f, 0.25f, 0.35f),
                5f, 0.5f, 3f, 1, -0.01f, InHouseShape.Cone, false, true, true, true),
            new InHouseEffect("fire.embers", "FireEmbers", VfxCategory.Ambient, OverdrawClass.Tiny,
                4, 32, InHouseTexture.Spark, new InHouseColor(1f, 0.52f, 0.12f, 0.9f),
                3.5f, 1.2f, 0.06f, 10, -0.02f, InHouseShape.Cone, true, false, true),
            new InHouseEffect("ambient.dust_motes", "AmbientDustMotes", VfxCategory.Ambient,
                OverdrawClass.Tiny, 8, 150, InHouseTexture.Wisp, new InHouseColor(0.92f, 0.88f, 0.78f, 0.25f),
                5f, 0.05f, 0.03f, 40, 0f, InHouseShape.Sphere, true, false, true, false, true),
            new InHouseEffect("wheel.mud", "WheelMud", VfxCategory.Movement, OverdrawClass.Small,
                4, 24, InHouseTexture.Droplet, new InHouseColor(0.3f, 0.23f, 0.14f, 0.7f),
                2.2f, 1.8f, 0.24f, 12, 0.45f, InHouseShape.Cone, true, false, true)
        };
    }
}
