using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Chooses the eight largest lake-sized hollows before any river walk runs.</summary>
    public static partial class LakeBasinPlanner
    {
        /// <summary>
        ///     Adds the largest hollow lakes, not the first ones met, until the plan reaches <paramref name="maxLakes" />.
        ///     <see cref="FindBasins" /> already returns them largest first, so this only skips the ones already there.
        /// </summary>
        internal static int PreselectLargestHollowLakes(
            HydrologyPlan plan, LandformField field, HydrologyProfile profile, float[] filled, bool[] padCore,
            int maxLakes)
        {
            if (plan?.WaterClass == null || field == null || profile == null || filled == null)
                return 0;
            if ((plan.Lakes?.Length ?? 0) >= maxLakes)
                return 0;
            var count = field.Width * field.Height;
            var flooded = new bool[count];
            for (var i = 0; i < count; i++)
                flooded[i] = filled[i] - field.WorldHeights[i] > FloodToleranceMeters;
            var labels = new int[count];
            System.Array.Fill(labels, -1);
            var stack = new int[count];
            var candidates = new List<Basin>(64);
            var label = 0;
            for (var seed = 0; seed < count; seed++)
            {
                if (!flooded[seed] || labels[seed] >= 0)
                    continue;
                var basin = ScanBasin(plan, field, filled, flooded, labels, stack, seed, label++);
                if (basin == null || basin.Cells * field.CellSize * field.CellSize < MinLakeAreaMetersSq)
                    continue;
                if (!IsLakeSizedHollow(plan, field, basin, padCore))
                    continue;
                candidates.Add(basin);
            }

            candidates.Sort((a, b) =>
            {
                var byArea = b.Cells.CompareTo(a.Cells);
                return byArea != 0 ? byArea : a.RepresentativeIndex.CompareTo(b.RepresentativeIndex);
            });
            var added = 0;
            for (var b = 0; b < candidates.Count && (plan.Lakes?.Length ?? 0) < maxLakes; b++)
            {
                // ScanHollow re-floods from the cell it is given, so give it the candidate's deepest cell:
                // the component's first flooded cell can sit on the slope and re-scan a hollow too small to keep.
                var start = DeepestCell(field, candidates[b]);
                if (!TryAddHollowLake(plan, field, profile, filled, start, padCore,
                        out _, out _, out _, out _, out _))
                    continue;
                added++;
            }

            return added;
        }

        private static int DeepestCell(LandformField field, Basin basin)
        {
            var best = basin.RepresentativeIndex;
            var bestHeight = float.MaxValue;
            for (var i = 0; i < basin.Indices.Count; i++)
            {
                var index = basin.Indices[i];
                var height = field.WorldHeights[index];
                if (height >= bestHeight)
                    continue;
                best = index;
                bestHeight = height;
            }

            return best;
        }

        /// <summary>
        ///     A lake-sized hollow without a pad core: the rule the eight-largest choice is made by. The planner's
        ///     84 m pad clearance is a placement preference, not part of this choice.
        /// </summary>
        private static bool IsLakeSizedHollow(
            HydrologyPlan plan, LandformField field, Basin basin, bool[] padCore)
        {
            var area = basin.Cells * field.CellSize * field.CellSize;
            if (area > MaxLakeAreaMetersSq)
                return false;
            var depth = basin.SpillWorldY - basin.MinWorldY;
            if (depth < MinLakeDepthMeters || depth > MaxLakeDepthMeters || basin.MinWorldY < 0.5f)
                return false;
            var margin = EdgeMarginCells;
            if (basin.MinX <= margin || basin.MinZ <= margin ||
                basin.MaxX >= plan.Width - 1 - margin || basin.MaxZ >= plan.Height - 1 - margin)
                return false;
            for (var i = 0; i < basin.Indices.Count; i++)
            {
                var index = basin.Indices[i];
                if (index < 0 || index >= plan.WaterClass.Length)
                    return false;
                if (plan.WaterClass[index] != WorldWaterClass.None)
                    return false;
                if (padCore != null && padCore[index])
                    return false;
            }

            return true;
        }
    }
}
