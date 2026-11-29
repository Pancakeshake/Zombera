using Zombera.Vfx;

namespace Zombera.Vfx.Editor
{
    /// <summary>One generated settings row. Pure data; the editor writer maps it onto serialized fields.</summary>
    public readonly struct InHouseImpactRow
    {
        public readonly SurfaceKind Surface;
        public readonly ImpactClass Class;
        public readonly string EffectKey;
        public readonly string DecalKey;
        public readonly string SfxCue;
        public readonly float Scale;

        public InHouseImpactRow(
            SurfaceKind surface,
            ImpactClass impactClass,
            string effectKey,
            string decalKey,
            string sfxCue,
            float scale)
        {
            Surface = surface;
            Class = impactClass;
            EffectKey = effectKey;
            DecalKey = decalKey;
            SfxCue = sfxCue;
            Scale = scale;
        }
    }

    /// <summary>Builds all 14 surfaces x 8 classes plus one Unknown fallback row.</summary>
    public static class InHouseImpactRows
    {
        public const int NonUnknownSurfaceCount = 14;
        public const int RowsPerSurface = 10;
        public const int Count = NonUnknownSurfaceCount * RowsPerSurface + 1;

        public static InHouseImpactRow[] Build()
        {
            var rows = new InHouseImpactRow[Count];
            var index = 0;
            for (var value = 1; value <= NonUnknownSurfaceCount; value++)
            {
                AddSurfaceRows(rows, ref index, (SurfaceKind)value);
            }

            rows[index] = new InHouseImpactRow(
                SurfaceKind.Unknown,
                ImpactClass.Bullet,
                "impact.bullet.concrete",
                "decal.hole.concrete",
                "Bullet.ImpactConcrete",
                1f);
            return rows;
        }

        private static void AddSurfaceRows(InHouseImpactRow[] rows, ref int index, SurfaceKind surface)
        {
            var bullet = BulletEffect(surface);
            var bulletDecal = DecalFor(surface);
            var bulletCue = SurfaceCue(surface);
            rows[index++] = new InHouseImpactRow(surface, ImpactClass.Bullet, bullet, bulletDecal, bulletCue, 1f);
            rows[index++] = new InHouseImpactRow(surface, ImpactClass.Pellet, bullet, bulletDecal, bulletCue, 0.7f);
            rows[index++] = Blade(surface);
            rows[index++] = Blunt(surface);
            rows[index++] = new InHouseImpactRow(
                surface, ImpactClass.Blocked, BlockedEffect(surface), string.Empty, string.Empty, 1f);
            rows[index++] = new InHouseImpactRow(
                surface, ImpactClass.Parried, BlockedEffect(surface), string.Empty, string.Empty, 1.5f);
            rows[index++] = VehicleScrape(surface);
            rows[index++] = Splash(surface);
            rows[index++] = Explosion(surface);
            rows[index++] = Destruction(surface);
        }

        private static InHouseImpactRow Explosion(SurfaceKind surface)
        {
            var water = surface == SurfaceKind.Water;
            return new InHouseImpactRow(
                surface, ImpactClass.Explosion,
                water ? "explosion.water" : "explosion.grenade",
                water ? string.Empty : "decal.scorch", string.Empty, 1f);
        }

        private static InHouseImpactRow Destruction(SurfaceKind surface)
        {
            return new InHouseImpactRow(
                surface, ImpactClass.Destruction, DebrisEffect(surface), string.Empty, string.Empty, 1f);
        }

        private static string DebrisEffect(SurfaceKind surface)
        {
            switch (surface)
            {
                case SurfaceKind.Wood: return "build.debris.wood";
                case SurfaceKind.Metal: return "build.debris.metal";
                case SurfaceKind.Water: return "movement.splash";
                default: return "build.debris.concrete";
            }
        }

        private static InHouseImpactRow Blade(SurfaceKind surface)
        {
            if (IsFlesh(surface))
            {
                return new InHouseImpactRow(
                    surface, ImpactClass.Blade, "blood.burst.small", string.Empty, string.Empty, 1f);
            }

            return new InHouseImpactRow(
                surface, ImpactClass.Blade, BulletEffect(surface), string.Empty, string.Empty, 0.6f);
        }

        private static InHouseImpactRow Blunt(SurfaceKind surface)
        {
            if (IsFlesh(surface))
            {
                return new InHouseImpactRow(
                    surface, ImpactClass.Blunt, "blood.burst.large", string.Empty, string.Empty, 0.8f);
            }

            var effect = IsSoftGround(surface) ? "impact.blunt.dust" : BulletEffect(surface);
            return new InHouseImpactRow(surface, ImpactClass.Blunt, effect, string.Empty, string.Empty, 0.6f);
        }

        private static InHouseImpactRow VehicleScrape(SurfaceKind surface)
        {
            var effect = surface == SurfaceKind.Water ? "movement.splash" : "impact.vehicle.scrape";
            return new InHouseImpactRow(
                surface, ImpactClass.VehicleScrape, effect, string.Empty, string.Empty, 1f);
        }

        private static InHouseImpactRow Splash(SurfaceKind surface)
        {
            var effect = surface == SurfaceKind.Water
                ? "movement.splash"
                : surface == SurfaceKind.Mud ? "movement.footstep.mud" : string.Empty;
            return new InHouseImpactRow(surface, ImpactClass.Splash, effect, string.Empty, string.Empty, 1f);
        }

        private static string BulletEffect(SurfaceKind surface)
        {
            switch (surface)
            {
                case SurfaceKind.Metal: return "impact.bullet.metal";
                case SurfaceKind.Wood: return "impact.bullet.wood";
                case SurfaceKind.Dirt: return "impact.bullet.dirt";
                case SurfaceKind.Grass: return "impact.bullet.grass";
                case SurfaceKind.Sand: return "impact.bullet.sand";
                case SurfaceKind.Water: return "impact.bullet.water";
                case SurfaceKind.Glass: return "impact.bullet.glass";
                case SurfaceKind.Flesh:
                case SurfaceKind.Zombie: return "blood.burst.small";
                case SurfaceKind.Mud: return "impact.bullet.mud";
                case SurfaceKind.Snow: return "impact.bullet.snow";
                default: return "impact.bullet.concrete";
            }
        }

        private static string BlockedEffect(SurfaceKind surface)
        {
            return surface == SurfaceKind.Metal ? "impact.blocked.sparks" : "impact.blocked.dust";
        }

        private static bool IsFlesh(SurfaceKind surface)
        {
            return surface == SurfaceKind.Flesh || surface == SurfaceKind.Zombie;
        }

        private static bool IsSoftGround(SurfaceKind surface)
        {
            return surface == SurfaceKind.Dirt
                   || surface == SurfaceKind.Sand
                   || surface == SurfaceKind.Grass
                   || surface == SurfaceKind.Snow
                   || surface == SurfaceKind.Mud;
        }

        private static string SurfaceCue(SurfaceKind surface)
        {
            switch (surface)
            {
                case SurfaceKind.Brick: return "Bullet.ImpactBrick";
                case SurfaceKind.Plaster: return "Bullet.ImpactPlaster";
                case SurfaceKind.Metal: return "Bullet.ImpactMetal";
                case SurfaceKind.Wood: return "Bullet.ImpactWood";
                case SurfaceKind.Dirt: return "Bullet.ImpactDirt";
                case SurfaceKind.Grass: return "Bullet.ImpactGrass";
                case SurfaceKind.Sand: return "Bullet.ImpactSand";
                case SurfaceKind.Water: return "Bullet.ImpactWater";
                case SurfaceKind.Glass: return "Bullet.ImpactGlass";
                case SurfaceKind.Flesh:
                case SurfaceKind.Zombie: return "Bullet.ImpactFlesh";
                case SurfaceKind.Mud: return "Bullet.ImpactMud";
                case SurfaceKind.Snow: return "Bullet.ImpactSnow";
                default: return "Bullet.ImpactConcrete";
            }
        }

        private static string DecalFor(SurfaceKind surface)
        {
            switch (surface)
            {
                case SurfaceKind.Metal: return "decal.hole.metal";
                case SurfaceKind.Wood: return "decal.hole.wood";
                case SurfaceKind.Glass: return "decal.hole.glass";
                case SurfaceKind.Dirt:
                case SurfaceKind.Grass:
                case SurfaceKind.Sand:
                case SurfaceKind.Mud:
                case SurfaceKind.Snow: return "decal.hole.ground";
                case SurfaceKind.Flesh:
                case SurfaceKind.Zombie: return "decal.blood";
                case SurfaceKind.Water: return string.Empty;
                default: return "decal.hole.concrete";
            }
        }
    }
}
