// Refuses ocean-ring, undersized, oversized, unprotected-by-registry, over-volume and fully
// protected orders, and applies the lattice snap before any volume is measured.
// A null source is NOT "nothing protected": a player order needs a live IStructureProtectionSource.

using System;

namespace Zombera.Landscaping
{
    public static class LandscapeOrderValidator
    {
        public const float MinBrushSideMeters = 2f;
        public const float HardMaxBrushSideMeters = 64f;

        public static LandscapeValidation Validate(LandscapeOrder order, ITerrainSurfaceSource surfaces,
                                                   IProtectionSource protection, float eased01)
        {
            if (order == null)
            {
                throw new ArgumentNullException(nameof(order));
            }

            if (order.Brush == null)
            {
                throw new ArgumentNullException(nameof(order.Brush));
            }

            LandscapeLimits limits = LandscapeLimits.FromEased(eased01);
            if (WorldSampleGrid.IsOceanRing(order.TileX, order.TileZ))
            {
                return LandscapeValidation.Refuse(LandscapeRefusal.OceanRing, order.Brush, limits);
            }

            BrushShape snapped = LandscapeSampling.SnapNarrowAxis(order.Brush);
            float narrow = LandscapeSampling.NarrowSide(snapped);
            if (narrow < MinBrushSideMeters)
            {
                return LandscapeValidation.Refuse(LandscapeRefusal.BrushTooSmall, snapped, limits);
            }

            float longest = LandscapeSampling.LongSide(snapped);
            if (narrow > limits.MaxBrushSide || longest > HardMaxBrushSideMeters)
            {
                return LandscapeValidation.Refuse(LandscapeRefusal.BrushTooLarge, snapped, limits);
            }

            if (!HasStructureProtection(protection))
            {
                return LandscapeValidation.Refuse(LandscapeRefusal.ProtectionUnavailable, snapped, limits);
            }

            LandscapeSampling.BuildPlan(order.Op, order.Params, snapped, surfaces,
                                        out float[] target, out float cut, out float fill);
            if (IsAllProtected(snapped, surfaces, protection))
            {
                return LandscapeValidation.Refuse(LandscapeRefusal.AllProtected, snapped, limits);
            }

            float volume = NominalVolume(order.Op, order.Params, snapped, cut, fill);
            if (volume > limits.MaxVolume)
            {
                return LandscapeValidation.Refuse(LandscapeRefusal.VolumeTooLarge, snapped, limits);
            }

            return new LandscapeValidation(true, LandscapeRefusal.None, snapped, volume, limits);
        }

        private static float NominalVolume(LandscapeOp op, in OpParams parameters, BrushShape brush,
                                           float cut, float fill)
        {
            if (op == LandscapeOp.Lower || op == LandscapeOp.Raise)
            {
                return LandscapeSampling.Area(brush) * Math.Abs(parameters.Amount);
            }

            return cut + fill;
        }

        /// <summary>True only for a registered, currently-live structure source; roads/water do not count.</summary>
        private static bool HasStructureProtection(IProtectionSource protection)
        {
            return protection is IStructureProtectionSource structure && structure.IsAvailable;
        }

        private static bool IsAllProtected(BrushShape brush, ITerrainSurfaceSource surfaces,
                                           IProtectionSource protection)
        {
            if (protection == null)
            {
                // Validate refuses before this runs; a null source must never read as "nothing protected".
                return true;
            }

            LandscapeSampling.GetSampleRect(brush, out int x0, out int z0, out int width, out int height);
            int count = width * height;
            var current = new float[count];
            if (!LandscapeSurfaceIO.TryRead(surfaces, x0, z0, width, height, current))
            {
                return true;
            }

            var weights = new float[count];
            brush.FillWeights(x0, z0, width, height, weights);
            var mask = new ProtectionMask(x0, z0, width, height);
            protection.Stamp(mask, new HeightPatch(x0, z0, width, height, current));
            float free = 0f;
            float total = 0f;
            for (int i = 0; i < count; i++)
            {
                if (weights[i] <= 0f)
                {
                    continue;
                }

                total += weights[i];
                free += weights[i] * (1f - mask.GetBlend(i));
            }

            return total > 0f && free <= 1e-4f;
        }
    }
}
