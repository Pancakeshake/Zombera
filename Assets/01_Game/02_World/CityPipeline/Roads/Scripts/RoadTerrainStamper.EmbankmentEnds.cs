// RoadTerrainStamper.EmbankmentEnds: collects the ramp ends the embankment pass stamps, and finds one by crossing.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    public static partial class RoadTerrainStamper
    {
        private static List<RampEnd> CollectRampEnds(
            IReadOnlyList<WaterCrossing> crossings, RoadNetworkSettings settings)
        {
            var ends = new List<RampEnd>(16);
            var slope = Mathf.Max(0.25f, settings.RampSideSlope);
            var toe = Mathf.Max(0f, settings.RampToeBlendMeters);
            var shoulder = Mathf.Max(0f, settings.terrainShoulderMeters);
            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                AddEnd(ends, crossing.EntryRampProfile, crossing.StableId, crossing.RoadId,
                    crossing.RoadClass, true, shoulder, slope, toe);
                AddEnd(ends, crossing.ExitRampProfile, crossing.StableId, crossing.RoadId,
                    crossing.RoadClass, false, shoulder, slope, toe);
            }

            return ends;
        }

        private static void AddEnd(
            List<RampEnd> ends,
            BridgeRampProfile profile,
            ulong crossingId,
            int roadId,
            RoadClass roadClass,
            bool entry,
            float shoulder,
            float slope,
            float toe)
        {
            if (profile == null || !profile.Walked)
                return;

            var crest = profile.CrestHalfWidth(shoulder);
            var reach = crest + BridgeRampEmbankment.RequiredRunMeters(
                profile.MaxAbsRise + RampLateralGroundMarginMeters, slope) + toe;
            var outer = profile.ApproachXZ + profile.OutwardXZ * profile.RampMeters;
            var minX = Mathf.Min(profile.ApproachXZ.x, outer.x) - reach;
            var maxX = Mathf.Max(profile.ApproachXZ.x, outer.x) + reach;
            var minZ = Mathf.Min(profile.ApproachXZ.y, outer.y) - reach;
            var maxZ = Mathf.Max(profile.ApproachXZ.y, outer.y) + reach;
            ends.Add(new RampEnd
            {
                CrossingId = crossingId,
                RoadId = roadId,
                RoadClass = roadClass,
                Entry = entry,
                Profile = profile,
                CrestHalfWidth = crest,
                Reach = reach,
                BoundsXZ = Rect.MinMaxRect(minX, minZ, maxX, maxZ)
            });
        }

        private static RampEnd FindEnd(List<RampEnd> ends, ulong crossingId, bool entry)
        {
            for (var i = 0; i < ends.Count; i++)
            {
                if (ends[i].CrossingId == crossingId && ends[i].Entry == entry)
                    return ends[i];
            }

            return null;
        }
    }
}
