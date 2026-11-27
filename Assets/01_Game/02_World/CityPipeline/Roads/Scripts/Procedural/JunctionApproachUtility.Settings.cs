// JunctionApproachUtility.Settings.cs — Unity ScriptableObject RoadNetworkSettings overloads split from
// pure JunctionApproachUtility so offline traffic/crowd hosts never need a RoadNetworkSettings shim (Gate G3).

using System.Collections.Generic;

namespace Zombera.World.Roads
{
    public static partial class JunctionApproachUtility
    {
        public static bool TryGetApproaches(
            JunctionRecord junction,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            out JunctionApproach[] approaches)
            => TryGetArms(junction, roads, settings, out approaches, out _);

        public static bool TryGetArms(
            JunctionRecord junction,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            out JunctionApproach[] approaches,
            out JunctionArm[] arms)
        {
            var stopOffset = settings != null ? settings.junctionStopLineOffsetMeters : 1.8f;
            System.Func<RoadClass, float> resolver = settings != null
                ? settings.ResolveWidthMeters
                : null;
            return TryGetArms(junction, roads, stopOffset, resolver, out approaches, out arms);
        }

        public static void CollectApproaches(
            IReadOnlyList<JunctionRecord> junctions,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            List<JunctionApproach> buffer)
        {
            buffer?.Clear();
            if (buffer == null || junctions == null || junctions.Count == 0)
                return;

            for (var i = 0; i < junctions.Count; i++)
            {
                if (!TryGetApproaches(junctions[i], roads, settings, out var approaches))
                    continue;

                for (var a = 0; a < approaches.Length; a++)
                    buffer.Add(approaches[a]);
            }
        }
    }
}
