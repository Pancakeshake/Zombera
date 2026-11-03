using Zombera.Vfx;
using Zombera.Vfx.Runtime;

namespace Zombera.Vfx.Editor
{
    public static partial class InHouseCatalog
    {
        internal static readonly InHouseEffect[] Blood =
        {
            new InHouseEffect("blood.burst.small", "BloodSmall", VfxCategory.Blood, OverdrawClass.Small,
                4, 24, InHouseTexture.Droplet, new InHouseColor(0.55f, 0.03f, 0.04f, 0.9f),
                0.55f, 2.2f, 0.11f, 10, 0.7f, InHouseShape.Sphere, true, false),
            new InHouseEffect("blood.burst.large", "BloodLarge", VfxCategory.Blood, OverdrawClass.Medium,
                3, 20, InHouseTexture.Droplet, new InHouseColor(0.45f, 0.02f, 0.03f, 0.95f),
                0.8f, 2.8f, 0.2f, 18, 0.8f, InHouseShape.Sphere, true, false)
        };

        internal static readonly InHouseEffect[] Movement =
        {
            new InHouseEffect("movement.footstep.dust", "FootstepDust", VfxCategory.Movement, OverdrawClass.Tiny,
                6, 24, InHouseTexture.Puff, new InHouseColor(0.65f, 0.6f, 0.5f, 0.35f),
                0.55f, 0.8f, 0.22f, 4, 0.04f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("movement.footstep.mud", "FootstepMud", VfxCategory.Movement, OverdrawClass.Tiny,
                5, 20, InHouseTexture.Droplet, new InHouseColor(0.32f, 0.25f, 0.16f, 0.55f),
                0.6f, 1f, 0.16f, 4, 0.12f, InHouseShape.Hemisphere, true, false),
            new InHouseEffect("movement.splash", "FootstepSplash", VfxCategory.Movement, OverdrawClass.Tiny,
                5, 20, InHouseTexture.Droplet, new InHouseColor(0.7f, 0.88f, 1f, 0.7f),
                0.5f, 1.4f, 0.12f, 6, 0.35f, InHouseShape.Cone, true, false)
        };

        internal static readonly InHouseEffect[] Weapon =
        {
            new InHouseEffect("weapon.barrel_smoke", "BarrelSmoke", VfxCategory.Weapon, OverdrawClass.Small,
                4, 16, InHouseTexture.Wisp, new InHouseColor(0.5f, 0.5f, 0.5f, 0.3f),
                1.4f, 0.5f, 0.24f, 5, -0.02f, InHouseShape.Cone, false, false)
        };

        internal static readonly InHouseEffect[] Explosions =
        {
            new InHouseEffect("explosion.small", "ExplosionSmall", VfxCategory.Explosion, OverdrawClass.Large,
                3, 8, InHouseTexture.Flash, new InHouseColor(1f, 0.55f, 0.15f, 1f),
                0.5f, 3f, 1.1f, 24, 0.2f, InHouseShape.Sphere, true, true),
            new InHouseEffect("explosion.medium", "ExplosionMedium", VfxCategory.Explosion, OverdrawClass.Huge,
                3, 8, InHouseTexture.Flash, new InHouseColor(1f, 0.45f, 0.1f, 1f),
                0.7f, 4f, 1.6f, 32, 0.22f, InHouseShape.Sphere, true, true),
            new InHouseEffect("explosion.large", "ExplosionLarge", VfxCategory.Explosion, OverdrawClass.Huge,
                2, 6, InHouseTexture.Flash, new InHouseColor(1f, 0.35f, 0.08f, 1f),
                0.9f, 5f, 2.2f, 40, 0.25f, InHouseShape.Sphere, true, true)
        };
    }
}
