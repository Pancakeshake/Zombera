using System;

namespace Zombera.Audio
{
    /// <summary>What the per-step ground probe found. Terrain wins over a house interior.</summary>
    [Flags]
    public enum SfxSurfaceFlags
    {
        None = 0,
        Terrain = 1,
        HouseInterior = 2
    }

    public enum SfxSurface
    {
        Concrete = 0,
        Dirt = 1,
        Wood = 2
    }

    /// <summary>Pure surface rules shared by <see cref="SfxFootstepTracker" /> and the EditMode tests.</summary>
    public static class SfxSurfaceClassifier
    {
        public const string TagConcrete = "footstep.concrete";
        public const string TagDirt = "footstep.dirt";
        public const string TagWood = "footstep.wood";

        public static SfxSurface Classify(SfxSurfaceFlags flags)
        {
            if ((flags & SfxSurfaceFlags.Terrain) != 0) return SfxSurface.Dirt;
            if ((flags & SfxSurfaceFlags.HouseInterior) != 0) return SfxSurface.Wood;
            return SfxSurface.Concrete;
        }

        public static SfxCueKind KindFor(SfxSurface surface)
        {
            switch (surface)
            {
                case SfxSurface.Dirt: return SfxCueKind.FootstepDirt;
                case SfxSurface.Wood: return SfxCueKind.FootstepWood;
                default: return SfxCueKind.FootstepConcrete;
            }
        }

        public static string TagFor(SfxSurface surface)
        {
            switch (surface)
            {
                case SfxSurface.Dirt: return TagDirt;
                case SfxSurface.Wood: return TagWood;
                default: return TagConcrete;
            }
        }
    }
}
