using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // P16 R14: a river bridge lands on the street it serves. The water trim stops each street a ribbon margin short of
    // the bank, so a deck end is left a few metres off the street; DropDeadEndBridges then drops the crossing and the
    // town splits into street networks on each bank (R186be: 3704 built lots off the main network).
    public static partial class CityLotFlow
    {
        // The ribbon margin (up to 10 m) plus one street segment that the trim drops whole.
        private const float BridgeLandingReach = 30f;

        /// <summary>Extends each river bridge end that no street meets to the nearest street point within
        /// <see cref="BridgeLandingReach" />, on the end's own bank. Returns the number of ends landed.</summary>
        public static int LandBridgeEnds(List<RoadPolyline> roads)
        {
            var landed = 0;
            foreach (var bridge in roads)
            {
                if (!bridge.isOrganicRiverBridge || bridge.pointsXZ == null || bridge.pointsXZ.Count < 2)
                    continue;
                if (LandBridgeEnd(roads, bridge, true))
                    landed++;
                if (LandBridgeEnd(roads, bridge, false))
                    landed++;
            }
            return landed;
        }

        private static bool LandBridgeEnd(List<RoadPolyline> roads, RoadPolyline bridge, bool start)
        {
            var points = bridge.pointsXZ;
            var end = start ? points[0] : points[^1];
            var far = start ? points[^1] : points[0];
            var gap = NearestStreetPoint(roads, end, out var landing);
            // Already on a street, out of reach, or the nearest street is on the far bank.
            if (gap <= 1f || gap > BridgeLandingReach || Vector2.Distance(landing, far) <= Vector2.Distance(landing, end))
                return false;
            var profile = bridge.profileY;
            var aligned = profile != null && profile.Count == points.Count;
            if (start)
                points.Insert(0, landing);
            else
                points.Add(landing);
            if (aligned)
                profile.Insert(start ? 0 : profile.Count, start ? profile[0] : profile[^1]);
            return true;
        }

        private static float NearestStreetPoint(List<RoadPolyline> roads, Vector2 point, out Vector2 nearest)
        {
            nearest = point;
            var best = float.MaxValue;
            foreach (var road in roads)
            {
                if (road.isOrganicRiverBridge || road.pointsXZ == null)
                    continue;
                for (var i = 1; i < road.pointsXZ.Count; i++)
                {
                    var candidate = ClosestOnSegment(point, road.pointsXZ[i - 1], road.pointsXZ[i]);
                    var distance = Vector2.Distance(point, candidate);
                    if (distance >= best)
                        continue;
                    best = distance;
                    nearest = candidate;
                }
            }
            return best;
        }

        private static Vector2 ClosestOnSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            return length < 1e-6f ? a : a + delta * Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
        }
    }
}
