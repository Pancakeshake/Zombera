using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Gives a shallow filled hollow a fall so the river crosses it downhill.</summary>
    public static partial class LakeBasinPlanner
    {
        /// <summary>
        ///     Gives the filled hollow a fall so the river crosses it downhill: the inlet is raised by
        ///     <see cref="HollowFillFallMeters" /> and the fall runs out at the hollow's downstream end.
        /// </summary>
        internal static void AddHollowFillFall(
            LandformField field, float[] filled, List<int> path, int from, int to)
        {
            var span = to - from;
            if (field == null || filled == null || path == null || span <= 0)
                return;
            for (var k = from; k < to && k < path.Count; k++)
            {
                var index = path[k];
                // Only the cells the fill actually raised: a water body or pad already owns its ground.
                if (index < 0 || index >= filled.Length || field.WorldHeights[index] < filled[index] - 0.05f)
                    continue;
                field.WorldHeights[index] += HollowFillFallMeters * (to - k) / span;
            }
        }

        private const float HollowFillFallMeters = 1f;
    }
}
