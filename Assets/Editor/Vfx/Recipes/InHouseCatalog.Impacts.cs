using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    public static partial class InHouseCatalog
    {
        internal static readonly InHouseEffect[] Impacts =
        {
            new InHouseEffect("impact.bullet.concrete", "DustPuff", VfxCategory.Impact, OverdrawClass.Small,
                6, 32, InHouseTexture.Puff, new InHouseColor(0.68f, 0.62f, 0.52f, 0.55f),
                0.8f, 1.2f, 0.45f, 10, 0.08f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("impact.bullet.metal", "SparkBurst", VfxCategory.Impact, OverdrawClass.Tiny,
                4, 24, InHouseTexture.Spark, new InHouseColor(1f, 0.72f, 0.22f, 1f),
                0.35f, 3.5f, 0.12f, 12, 0.35f, InHouseShape.Cone, true, false),
            new InHouseEffect("impact.bullet.wood", "WoodSplinters", VfxCategory.Impact, OverdrawClass.Small,
                6, 32, InHouseTexture.Chunk, new InHouseColor(0.55f, 0.4f, 0.22f, 1f),
                0.7f, 2.4f, 0.12f, 9, 0.7f, InHouseShape.Cone, true, false),
            new InHouseEffect("impact.bullet.dirt", "DirtPuff", VfxCategory.Impact, OverdrawClass.Small,
                8, 32, InHouseTexture.Puff, new InHouseColor(0.45f, 0.33f, 0.2f, 0.72f),
                0.9f, 1.3f, 0.42f, 11, 0.1f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("impact.bullet.sand", "SandPuff", VfxCategory.Impact, OverdrawClass.Small,
                8, 32, InHouseTexture.Puff, new InHouseColor(0.78f, 0.68f, 0.45f, 0.65f),
                0.85f, 1.4f, 0.4f, 10, 0.12f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("impact.bullet.grass", "GrassPuff", VfxCategory.Impact, OverdrawClass.Small,
                7, 32, InHouseTexture.Puff, new InHouseColor(0.42f, 0.5f, 0.26f, 0.6f),
                0.75f, 1.2f, 0.35f, 8, 0.1f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("impact.bullet.snow", "SnowPuff", VfxCategory.Impact, OverdrawClass.Small,
                7, 28, InHouseTexture.Puff, new InHouseColor(0.9f, 0.93f, 0.97f, 0.62f),
                0.9f, 1.1f, 0.38f, 10, 0.16f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("impact.bullet.mud", "MudPuff", VfxCategory.Impact, OverdrawClass.Small,
                7, 32, InHouseTexture.Droplet, new InHouseColor(0.3f, 0.23f, 0.14f, 0.78f),
                0.95f, 1.5f, 0.32f, 12, 0.15f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("impact.bullet.glass", "GlassShards", VfxCategory.Impact, OverdrawClass.Tiny,
                5, 24, InHouseTexture.Chunk, new InHouseColor(0.75f, 0.9f, 1f, 0.85f),
                0.6f, 3f, 0.1f, 14, 0.8f, InHouseShape.Sphere, true, false),
            new InHouseEffect("impact.bullet.water", "WaterSplash", VfxCategory.Impact, OverdrawClass.Small,
                7, 32, InHouseTexture.Droplet, new InHouseColor(0.65f, 0.85f, 1f, 0.78f),
                0.75f, 2.6f, 0.18f, 16, 0.45f, InHouseShape.Cone, true, false),
            new InHouseEffect("impact.blunt.dust", "BluntDust", VfxCategory.Impact, OverdrawClass.Small,
                6, 28, InHouseTexture.Puff, new InHouseColor(0.6f, 0.55f, 0.46f, 0.55f),
                1f, 1.1f, 0.5f, 9, 0.06f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("impact.blocked.sparks", "BlockedSparks", VfxCategory.Impact, OverdrawClass.Tiny,
                4, 20, InHouseTexture.Spark, new InHouseColor(1f, 0.85f, 0.3f, 1f),
                0.3f, 4f, 0.1f, 10, 0.3f, InHouseShape.Cone, false, false),
            new InHouseEffect("impact.blocked.dust", "BlockedDust", VfxCategory.Impact, OverdrawClass.Small,
                5, 24, InHouseTexture.Puff, new InHouseColor(0.55f, 0.52f, 0.45f, 0.5f),
                0.8f, 1f, 0.38f, 7, 0.05f, InHouseShape.Hemisphere, false, false),
            new InHouseEffect("impact.vehicle.scrape", "VehicleScrape", VfxCategory.Impact, OverdrawClass.Tiny,
                4, 24, InHouseTexture.Spark, new InHouseColor(0.95f, 0.55f, 0.2f, 1f),
                0.45f, 4.5f, 0.11f, 8, 0.4f, InHouseShape.Cone, false, false)
        };
    }
}
