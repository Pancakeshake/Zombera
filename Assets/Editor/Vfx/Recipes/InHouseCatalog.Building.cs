using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    public static partial class InHouseCatalog
    {
        internal static readonly InHouseEffect[] Building =
        {
            new InHouseEffect("build.puff.wood", "BuildPuffWood", VfxCategory.Building, OverdrawClass.Small,
                4, 20, InHouseTexture.Puff, new InHouseColor(0.62f, 0.5f, 0.32f, 0.5f),
                0.9f, 1f, 0.48f, 9, 0.06f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("build.puff.concrete", "BuildPuffConcrete", VfxCategory.Building, OverdrawClass.Small,
                4, 20, InHouseTexture.Puff, new InHouseColor(0.6f, 0.6f, 0.58f, 0.5f),
                0.9f, 1f, 0.48f, 9, 0.06f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("build.sparks.metal", "BuildSparksMetal", VfxCategory.Building, OverdrawClass.Tiny,
                3, 18, InHouseTexture.Spark, new InHouseColor(1f, 0.8f, 0.3f, 1f),
                0.35f, 3.2f, 0.1f, 8, 0.3f, InHouseShape.Cone, false, false),
            new InHouseEffect("build.work.sawdust", "BuildSawdust", VfxCategory.Building, OverdrawClass.Tiny,
                4, 18, InHouseTexture.Chunk, new InHouseColor(0.7f, 0.58f, 0.32f, 0.6f),
                0.7f, 1.6f, 0.08f, 6, 0.5f, InHouseShape.Cone, false, false),
            new InHouseEffect("build.work.hammer_sparks", "BuildHammerSparks", VfxCategory.Building,
                OverdrawClass.Tiny, 3, 18, InHouseTexture.Spark, new InHouseColor(0.95f, 0.85f, 0.45f, 1f),
                0.3f, 3.8f, 0.09f, 7, 0.3f, InHouseShape.Cone, false, false),
            new InHouseEffect("build.work.grit", "BuildGrit", VfxCategory.Building, OverdrawClass.Tiny,
                4, 18, InHouseTexture.Chunk, new InHouseColor(0.55f, 0.55f, 0.52f, 0.65f),
                0.65f, 1.4f, 0.07f, 7, 0.55f, InHouseShape.Cone, false, false),
            new InHouseEffect("build.debris.wood", "BuildDebrisWood", VfxCategory.Building, OverdrawClass.Small,
                3, 20, InHouseTexture.Chunk, new InHouseColor(0.5f, 0.36f, 0.2f, 1f),
                1.1f, 2.6f, 0.15f, 14, 0.8f, InHouseShape.Sphere, true, false),
            new InHouseEffect("build.debris.metal", "BuildDebrisMetal", VfxCategory.Building, OverdrawClass.Small,
                3, 20, InHouseTexture.Chunk, new InHouseColor(0.55f, 0.58f, 0.62f, 1f),
                1.1f, 2.6f, 0.13f, 14, 0.8f, InHouseShape.Sphere, true, false),
            new InHouseEffect("build.debris.concrete", "BuildDebrisConcrete", VfxCategory.Building,
                OverdrawClass.Small, 3, 20, InHouseTexture.Chunk, new InHouseColor(0.62f, 0.6f, 0.56f, 1f),
                1.1f, 2.4f, 0.16f, 14, 0.8f, InHouseShape.Sphere, true, false)
        };

        internal static readonly InHouseEffect[] Crafting =
        {
            new InHouseEffect("craft.workbench", "CraftWorkbench", VfxCategory.Building, OverdrawClass.Tiny,
                3, 16, InHouseTexture.Puff, new InHouseColor(0.68f, 0.58f, 0.38f, 0.45f),
                0.8f, 0.9f, 0.3f, 6, 0.04f, InHouseShape.Hemisphere, false, false),
            new InHouseEffect("craft.forge", "CraftForge", VfxCategory.Building, OverdrawClass.Small,
                2, 12, InHouseTexture.Flash, new InHouseColor(1f, 0.5f, 0.12f, 0.9f),
                0.6f, 1.2f, 0.35f, 8, -0.05f, InHouseShape.Cone, false, false),
            new InHouseEffect("craft.sawhorse", "CraftSawhorse", VfxCategory.Building, OverdrawClass.Tiny,
                3, 16, InHouseTexture.Chunk, new InHouseColor(0.7f, 0.56f, 0.3f, 0.6f),
                0.7f, 1.3f, 0.08f, 6, 0.4f, InHouseShape.Cone, false, false),
            new InHouseEffect("craft.ammo_press", "CraftAmmoPress", VfxCategory.Building, OverdrawClass.Tiny,
                3, 16, InHouseTexture.Spark, new InHouseColor(0.95f, 0.78f, 0.32f, 1f),
                0.35f, 2.8f, 0.09f, 6, 0.3f, InHouseShape.Cone, false, false)
        };
    }
}
