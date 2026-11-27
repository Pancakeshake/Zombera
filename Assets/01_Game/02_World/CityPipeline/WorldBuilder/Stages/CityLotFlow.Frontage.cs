// CityLotFlow partial: frontage - a lane to a built lot that fronts no street, or the lot is dropped.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CityLotFlow
    {
        /// <summary>True when an outline point (else a bounds corner) is within frontage of a road segment.</summary>
        public static bool FrontsStreet(CityGroundLot lot, IReadOnlyList<RoadPolyline> roads)
        {
            if (lot?.Bounds == null || lot.Bounds.Length != 4 || roads == null)
                return true;
            foreach (var road in roads)
            {
                var points = road?.pointsXZ;
                for (var i = 1; points != null && i < points.Count; i++)
                    if (AnyLotPointWithin(lot, points[i - 1], points[i]))
                        return true;
            }
            return false;
        }

        /// <summary>Gives each built lot without frontage a lane to the nearest street, or drops it; returns lanes added and lots dropped.</summary>
        public static (int Lanes, int Dropped) ServeFrontlessLots(
            List<(CityNamedArea Block, IReadOnlyList<CityGroundLot> Lots)> planned,
            List<CityGroundLot> groundLots, List<RoadPolyline> roads)
        {
            var lanes = 0;
            var dropped = 0;
            for (var e = 0; e < planned.Count; e++)
            {
                var kept = new List<CityGroundLot>();
                foreach (var lot in planned[e].Lots)
                {
                    if (FrontsStreet(lot, roads))
                    {
                        kept.Add(lot);
                        continue;
                    }
                    var lane = NearestLane(lot, roads, out var length);
                    if (lot?.Building != null && length <= StreetAccessMeters)
                    {
                        roads.Add(lane);
                        lanes++;
                        kept.Add(lot);
                        continue;
                    }
                    groundLots.Remove(lot);
                    dropped++;
                }
                planned[e] = (planned[e].Block, kept);
            }
            return (lanes, dropped);
        }

        static bool AnyLotPointWithin(CityGroundLot lot, Vector2 a, Vector2 b)
        {
            if (lot.Outline is { Length: >= 3 } outline)
            {
                foreach (var p in outline)
                    if (PointSegmentDistance(new Vector2(p[0], p[^1]), a, b) <= FrontageMeters)
                        return true;
                return false;
            }
            return CornerWithin(lot.Bounds, a, b);
        }

        // Shortest lane from any lot corner to any road; null when there is no road segment (length stays max).
        static RoadPolyline NearestLane(CityGroundLot lot, IReadOnlyList<RoadPolyline> roads, out float length)
        {
            length = float.MaxValue;
            var start = Vector2.zero;
            var end = Vector2.zero;
            foreach (var lotPoint in LotPoints(lot))
                foreach (var road in roads)
                {
                    var points = road?.pointsXZ;
                    for (var i = 1; points != null && i < points.Count; i++)
                    {
                        var nearest = ClosestOnSegment(lotPoint, points[i - 1], points[i]);
                        var distance = Vector2.Distance(lotPoint, nearest);
                        if (distance >= length)
                            continue;
                        length = distance;
                        start = nearest;
                        end = lotPoint;
                    }
                }
            return length == float.MaxValue ? null : new RoadPolyline
            {
                roadClass = RoadClass.Local, widthMeters = 7f, isServiceLane = true,
                pointsXZ = new List<Vector2> { start, end }
            };
        }

        static List<Vector2> LotPoints(CityGroundLot lot)
        {
            if (lot.Outline is { Length: >= 3 } outline)
                return new List<Vector2>(System.Array.ConvertAll(outline, p => new Vector2(p[0], p[^1])));
            var b = lot.Bounds;
            return new List<Vector2>
            {
                new(b[0], b[1]), new(b[2], b[1]), new(b[0], b[3]), new(b[2], b[3])
            };
        }
    }
}
