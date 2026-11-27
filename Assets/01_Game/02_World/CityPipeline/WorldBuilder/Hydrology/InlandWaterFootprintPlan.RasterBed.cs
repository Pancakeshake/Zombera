using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Measures excavated cells against the water surface the carver stamped at the same coordinates.
    public sealed partial class InlandWaterFootprintPlan
    {
        private bool RiverBedMatchesRaster(LandformField field, Vector2 sample, float clearance, float tolerance)
        {
            var plan = SourcePlan;
            if (InteriorBedMask == null || InteriorBedMask.Length != field.WorldHeights.Length ||
                plan == null || plan.Width != field.Width || plan.Height != field.Height)
                return false;

            ResolveKernelOrigin(field, sample, out var x0, out var z0);
            var found = false;
            for (var i = 0; i < 4; i++)
            {
                var x = x0 + (i & 1);
                var z = z0 + (i >> 1);
                if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                    continue;
                var index = field.Index(x, z);
                if (!InteriorBedMask[index] || plan.WaterClass[index] != WorldWaterClass.River)
                    continue;

                var bedLevel = plan.SurfaceWorldY[index] - clearance;
                if (field.WorldHeights[index] > bedLevel + tolerance)
                    return false;
                found = true;
            }

            return found;
        }
    }
}
