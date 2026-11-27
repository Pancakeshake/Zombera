using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CityLotFlow
    {
        private const float FrontStreetReachMeters = 6f;

        /// <summary>
        ///     A parcel whose declared front edge has no street behind it is not a lot: a trimmed or
        ///     dropped road leaves it landlocked, so it is removed here, before it reaches the plan.
        ///     The review measures the front edge's midpoint to the road edge, so this does too.
        /// </summary>
        public static List<CityGroundLot> KeepLotsWithFrontStreet(List<CityGroundLot> lots,
            IReadOnlyList<RoadPolyline> roads)
        {
            var kept = new List<CityGroundLot>(lots.Count);
            for (var i = 0; i < lots.Count; i++)
                if (HasFrontStreet(lots[i], roads))
                    kept.Add(lots[i]);
            return kept;
        }

        private static bool HasFrontStreet(CityGroundLot lot, IReadOnlyList<RoadPolyline> roads)
        {
            var street = lot.Street;
            if (street == null || street.Length < 2 || roads == null)
                return false;
            var middle = new Vector2((street[0][0] + street[1][0]) * 0.5f,
                (street[0][1] + street[1][1]) * 0.5f);
            for (var r = 0; r < roads.Count; r++)
            {
                var points = roads[r].pointsXZ;
                var reach = Mathf.Max(0f, roads[r].widthMeters * 0.5f) + FrontStreetReachMeters;
                for (var i = 1; i < points.Count; i++)
                    if (DistanceToSegment(middle, points[i - 1], points[i]) <= reach)
                        return true;
            }

            return false;
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var delta = b - a;
            var length = delta.sqrMagnitude;
            var t = length <= 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(point - a, delta) / length);
            return Vector2.Distance(point, a + delta * t);
        }
    }
}
