namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Raises dry ground beside river or lake water to that water's surface, so no level water stands above a dry neighbour.</summary>
    public static class HydrologySpillSeal
    {
        // Reconcile drops the class of solver cells no ribbon claimed but keeps their dug ground: those sat up to 17 m under the water beside them.
        public static int Apply(float[] heights, HydrologyPlan plan)
        {
            if (heights == null || plan?.WaterClass == null || heights.Length != plan.Width * plan.Height) return -1;
            var exclusionMask = plan.PreserveRiverCellsOnPadWrites ? null : plan.PadProtectionMask;
            var raised = 0;
            for (var i = 0; i < heights.Length; i++)
            {
                if (plan.WaterClass[i] != WorldWaterClass.None || (exclusionMask != null && i < exclusionMask.Length && exclusionMask[i])) continue;
                var surface = MaxWetNeighbourSurface(plan, i % plan.Width, i / plan.Width);
                if (surface <= heights[i]) continue;
                heights[i] = surface;
                raised++;
            }
            return raised;
        }

        private static float MaxWetNeighbourSurface(HydrologyPlan plan, int x, int z)
        {
            var best = float.NegativeInfinity;
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                int nx = x + dx, nz = z + dz;
                if ((dx == 0 && dz == 0) || nx < 0 || nz < 0 || nx >= plan.Width || nz >= plan.Height) continue;
                var n = nz * plan.Width + nx;
                var c = plan.WaterClass[n];
                if ((c == WorldWaterClass.River || c == WorldWaterClass.Lake) && plan.SurfaceWorldY[n] > best) best = plan.SurfaceWorldY[n];
            }
            return best;
        }
    }
}
