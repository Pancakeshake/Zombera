using System;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Terrain/material names to <see cref="SurfaceKind" />. Ordered substring rules from design §3.5.</summary>
    public static class VfxSurfaceRules
    {
        public const float RainMudThreshold = 0.35f;

        public static SurfaceKind TerrainLayerToKind(string layerName)
        {
            if (string.IsNullOrEmpty(layerName)) return SurfaceKind.Unknown;

            if (Has(layerName, "Grass") || Has(layerName, "Meadow") || Has(layerName, "Jungle"))
                return SurfaceKind.Grass;
            if (Has(layerName, "Sand") || Has(layerName, "Desert"))
                return SurfaceKind.Sand;
            if (Has(layerName, "Dirt") || Has(layerName, "ForestFloor") || Has(layerName, "BlackDirt"))
                return SurfaceKind.Dirt;
            if (Has(layerName, "SwampMud"))
                return SurfaceKind.Mud;
            if (Has(layerName, "Asphalt") || Has(layerName, "Concrete"))
                return SurfaceKind.Concrete;
            if (Has(layerName, "Cliff") || Has(layerName, "Rock") || Has(layerName, "Lava"))
                return SurfaceKind.Concrete;
            if (Has(layerName, "Snow") || Has(layerName, "Ice") || Has(layerName, "Frozen"))
                return SurfaceKind.Snow;
            return SurfaceKind.Unknown;
        }

        public static SurfaceKind PhysicsMaterialToKind(string materialName)
        {
            if (string.IsNullOrEmpty(materialName)) return SurfaceKind.Unknown;
            if (Has(materialName, "Zombie")) return SurfaceKind.Zombie;
            if (Has(materialName, "Flesh") || Has(materialName, "Blood")) return SurfaceKind.Flesh;
            if (Has(materialName, "Mud")) return SurfaceKind.Mud;
            if (Has(materialName, "Snow") || Has(materialName, "Ice") || Has(materialName, "Frozen"))
                return SurfaceKind.Snow;
            if (Has(materialName, "Brick")) return SurfaceKind.Brick;
            if (Has(materialName, "Plaster")) return SurfaceKind.Plaster;
            if (Has(materialName, "Metal") || Has(materialName, "Steel") || Has(materialName, "Iron"))
                return SurfaceKind.Metal;
            if (Has(materialName, "Wood")) return SurfaceKind.Wood;
            if (Has(materialName, "Glass")) return SurfaceKind.Glass;
            if (Has(materialName, "Water")) return SurfaceKind.Water;
            if (Has(materialName, "Dirt") || Has(materialName, "Soil")) return SurfaceKind.Dirt;
            if (Has(materialName, "Grass") || Has(materialName, "Meadow")) return SurfaceKind.Grass;
            if (Has(materialName, "Sand") || Has(materialName, "Desert")) return SurfaceKind.Sand;
            if (Has(materialName, "Concrete") || Has(materialName, "Asphalt") || Has(materialName, "Stone"))
                return SurfaceKind.Concrete;
            return SurfaceKind.Unknown;
        }

        public static SurfaceKind LayerDefault(int layer)
        {
            return layer == 4 ? SurfaceKind.Water : SurfaceKind.Unknown;
        }

        public static SurfaceKind ApplyRain(SurfaceKind kind, float rain01)
        {
            if (rain01 <= RainMudThreshold) return kind;
            return kind == SurfaceKind.Dirt || kind == SurfaceKind.Grass ? SurfaceKind.Mud : kind;
        }

        private static bool Has(string value, string token)
        {
            return value.IndexOf(token, StringComparison.Ordinal) >= 0;
        }
    }
}
