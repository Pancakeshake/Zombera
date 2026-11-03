// BuildVfxKeys.cs
// Scope: the Unity-free rules behind the build VFX hooks — the material family of a catalogue row's
// first available cost tier, the nine exact effect key ids, and the per-piece effect scale. The
// Unity-side calls and the cached VfxKey values live in 02_World/Building/BuildVfxHooks.cs.
using System;

namespace Zombera.Building
{
    /// <summary>Material family a build effect is keyed by; <see cref="None" /> plays nothing.</summary>
    public enum BuildVfxMaterial
    {
        None = 0,
        Wood = 1,
        Metal = 2,
        Concrete = 3
    }

    /// <summary>Pure key/scale rules for the build completion, work and destruction hooks.</summary>
    public static class BuildVfxKeys
    {
        private const float MinScale = 0.5f;
        private const float MaxScale = 3f;

        // The wall (3 m x 3 m x 0.25 m) is the reference panel, so its largest dimension is the divisor.
        private static readonly float WallLargestDimension = LargestDimension(BuildCatalog.Get("wall"));

        /// <summary>
        /// The material family of the piece's first available cost row (the row at
        /// <see cref="BuildPieceDef.MinTier" />, or the lowest non-empty row after it) with the largest
        /// amount. Only cost lines whose item id maps to a material are considered; a tie keeps the first
        /// in catalogue order, and a row with none returns <see cref="BuildVfxMaterial.None" />.
        /// </summary>
        public static BuildVfxMaterial MaterialOf(BuildPieceDef def)
        {
            if (def == null)
            {
                return BuildVfxMaterial.None;
            }

            var row = FirstAvailableCostRow(def);
            if (row == null || row.Length == 0)
            {
                return BuildVfxMaterial.None;
            }

            var material = BuildVfxMaterial.None;
            var largest = 0;
            for (var i = 0; i < row.Length; i++)
            {
                var candidate = MaterialOfItem(row[i].ItemId);
                if (candidate == BuildVfxMaterial.None || row[i].Count <= largest)
                {
                    continue;
                }

                material = candidate;
                largest = row[i].Count;
            }

            return material;
        }

        /// <summary>Completion effect id for a material, or null when the piece plays nothing.</summary>
        public static string CompletionKey(BuildVfxMaterial material)
        {
            switch (material)
            {
                case BuildVfxMaterial.Wood: return "build.puff.wood";
                case BuildVfxMaterial.Metal: return "build.sparks.metal";
                case BuildVfxMaterial.Concrete: return "build.puff.concrete";
                default: return null;
            }
        }

        /// <summary>Work-tick effect id for a material, or null when the piece plays nothing.</summary>
        public static string WorkKey(BuildVfxMaterial material)
        {
            switch (material)
            {
                case BuildVfxMaterial.Wood: return "build.work.sawdust";
                case BuildVfxMaterial.Metal: return "build.work.hammer_sparks";
                case BuildVfxMaterial.Concrete: return "build.work.grit";
                default: return null;
            }
        }

        /// <summary>Destruction effect id for a material, or null when the piece plays nothing.</summary>
        public static string DestroyedKey(BuildVfxMaterial material)
        {
            switch (material)
            {
                case BuildVfxMaterial.Wood: return "build.debris.wood";
                case BuildVfxMaterial.Metal: return "build.debris.metal";
                case BuildVfxMaterial.Concrete: return "build.debris.concrete";
                default: return null;
            }
        }

        /// <summary>Largest catalogue dimension over the wall's, clamped to 0.5..3.</summary>
        public static float ScaleOf(BuildPieceDef def)
        {
            if (def == null)
            {
                return 1f;
            }

            var scale = LargestDimension(def) / WallLargestDimension;
            if (scale < MinScale)
            {
                return MinScale;
            }

            if (scale > MaxScale)
            {
                return MaxScale;
            }

            return scale;
        }

        private static ItemCost[] FirstAvailableCostRow(BuildPieceDef def)
        {
            var rows = def.CostByTier;
            if (rows == null)
            {
                return null;
            }

            var first = def.MinTier > 0 ? def.MinTier : 1;
            for (var tier = first; tier < rows.Length; tier++)
            {
                var row = rows[tier];
                if (row != null && row.Length > 0)
                {
                    return row;
                }
            }

            return null;
        }

        private static BuildVfxMaterial MaterialOfItem(string itemId)
        {
            switch (itemId)
            {
                case BuildItemIds.WoodPlank:
                    return BuildVfxMaterial.Wood;
                case BuildItemIds.ScrapMetal:
                case BuildItemIds.SheetMetal:
                    return BuildVfxMaterial.Metal;
                case BuildItemIds.Concrete:
                case BuildItemIds.Brick:
                    return BuildVfxMaterial.Concrete;
                default:
                    return BuildVfxMaterial.None;
            }
        }

        private static float LargestDimension(BuildPieceDef def)
        {
            var footprint = def.FootprintMeters;
            return Math.Max(footprint.X, Math.Max(footprint.Y, footprint.Z));
        }
    }
}
