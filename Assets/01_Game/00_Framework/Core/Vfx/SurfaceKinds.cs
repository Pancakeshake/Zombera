using Zombera.Building;

namespace Zombera.Vfx
{
    /// <summary>Maps building material tiers to impact surfaces without referencing the building assembly.</summary>
    public static class SurfaceKinds
    {
        public static SurfaceKind FromMaterialClass(MaterialClass materialClass)
        {
            switch (materialClass)
            {
                case MaterialClass.Wood: return SurfaceKind.Wood;
                case MaterialClass.ScrapMetal: return SurfaceKind.Metal;
                case MaterialClass.SheetMetal: return SurfaceKind.Metal;
                case MaterialClass.ConcreteBrick: return SurfaceKind.Concrete;
                default: return SurfaceKind.Unknown;
            }
        }
    }
}
