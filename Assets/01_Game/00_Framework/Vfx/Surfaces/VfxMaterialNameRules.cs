using System;

namespace Zombera.Vfx.Runtime
{
    /// <summary>
    ///     Ordered case-insensitive material-name rules from World Lab/traffic. Pure: no Unity object access,
    ///     no allocation after the first call for a given string.
    /// </summary>
    public static class VfxMaterialNameRules
    {
        public static SurfaceKind Match(string materialName)
        {
            if (string.IsNullOrEmpty(materialName)) return SurfaceKind.Unknown;

            if (Has(materialName, "Brick")) return SurfaceKind.Brick;
            if (Has(materialName, "Plaster") || Has(materialName, "Stucco") || Has(materialName, "Drywall"))
                return SurfaceKind.Plaster;
            if (Has(materialName, "Concrete") || Has(materialName, "Cement") || Has(materialName, "Stone"))
                return SurfaceKind.Concrete;
            if (Has(materialName, "Metal") || Has(materialName, "Steel") || Has(materialName, "Iron")
                || Has(materialName, "Tin") || Has(materialName, "Car") || Has(materialName, "Paint")
                || Has(materialName, "Chrome") || Has(materialName, "Vehicle"))
                return SurfaceKind.Metal;
            if (Has(materialName, "Glass") || Has(materialName, "Window")) return SurfaceKind.Glass;
            if (Has(materialName, "Wood") || Has(materialName, "Plank") || Has(materialName, "Timber"))
                return SurfaceKind.Wood;
            return SurfaceKind.Unknown;
        }

        private static bool Has(string value, string token)
        {
            return value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
