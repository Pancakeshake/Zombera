// CityLotProfilePlanner partial: which lots front a main road (arterial or highway), so fuel and shops go there.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityLotProfilePlanner
    {
        private const float MainRoadReachMeters = 30f;
        private const int ServoMainRoadBonus = 60;
        private const int ShopMainRoadBonus = 25;
        private static readonly HashSet<CityGroundLot> MainRoadLots = new();

        /// <summary>Marks the lots whose centre is within 30 m of an arterial or highway centreline. Pass null to clear.</summary>
        public static void UseServiceRoads(IReadOnlyList<RoadPolyline> roads, IReadOnlyList<CityGroundLot> lots)
        {
            MainRoadLots.Clear();
            if (roads == null || lots == null)
                return;

            for (var i = 0; i < lots.Count; i++)
            {
                var bounds = lots[i]?.Bounds;
                if (bounds == null || bounds.Length != 4)
                    continue;
                var centre = new Vector2((bounds[0] + bounds[2]) * 0.5f, (bounds[1] + bounds[3]) * 0.5f);
                if (NearAnyMainRoad(centre, roads))
                    MainRoadLots.Add(lots[i]);
            }
        }

        private static int RoadBonus(CityGroundLot lot, string service)
        {
            if (!MainRoadLots.Contains(lot))
                return 0;
            if (service == "servo")
                return ServoMainRoadBonus;
            return IsShopUse(service) ? ShopMainRoadBonus : 0;
        }

        private static bool IsShopUse(string service) =>
            service is "store" or "pub" or "pharmacy" or "supermarket" or "hardware" or "post office";

        private static bool IsMainRoad(RoadPolyline road) =>
            road != null && (road.roadClass != RoadClass.Local || road.widthMeters >= 9f);

        private static bool NearAnyMainRoad(Vector2 centre, IReadOnlyList<RoadPolyline> roads)
        {
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (!IsMainRoad(road))
                    continue;
                var points = road.pointsXZ;
                if (points == null || points.Count < 2)
                    continue;
                if (NearRoad(centre, points))
                    return true;
            }

            return false;
        }

        private static bool NearRoad(Vector2 centre, List<Vector2> points)
        {
            var reachSq = MainRoadReachMeters * MainRoadReachMeters;
            for (var i = 1; i < points.Count; i++)
            {
                if (!SegmentBoxContains(centre, points[i - 1], points[i]))
                    continue;
                if (PointSegmentDistanceSq(centre, points[i - 1], points[i]) <= reachSq)
                    return true;
            }

            return false;
        }

        // The first servo is dealt before roads are known: move it to the outermost plain main-road lot, where the highway enters.
        private static void FrontServo(IReadOnlyList<CityGroundLot> lots, Vector2 centre)
        {
            if (MainRoadLots.Count == 0)
                return;

            var servo = -1;
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (lot == null || lot.Use != "servo")
                    continue;
                if (MainRoadLots.Contains(lot))
                    return;
                if (servo < 0)
                    servo = i;
            }

            if (servo < 0)
                return;

            var best = PlainMainRoadLot(lots, centre, 1f, true);
            if (best >= 0)
                SwapProfile(lots[servo], lots[best]);
        }

        // A small place keeps its shops on the main street near the centre, not on the back streets.
        // A city keeps its corner stores. Every place puts each supermarket on the main road nearest it (R77 towns: 16 of 60 stood off one).
        private static void FrontShops(IReadOnlyList<CityGroundLot> lots, Vector2 centre, CitySiteType siteType)
        {
            // Pub, pharmacy and supermarket before the many stores take the main-street lots (R92 towns: 6 of 30 pharmacies, 14 of 30 pubs fronted one).
            // A town's main street is at its centre; a city's pubs and pharmacies keep their own suburb and take the main road nearest it.
            var town = siteType <= CitySiteType.Town;
            FrontUse(lots, centre, "pub", !town);
            FrontUse(lots, centre, "pharmacy", !town);
            FrontUse(lots, centre, "supermarket", true);
            if (town)
                FrontUse(lots, centre, "store", false);
            else
                FrontBig(lots, "hospital");
        }

        private const float HospitalSiteReachMeters = 1000f;

        // A hospital takes the biggest plain main-road lot within 1 km of where the quota put it (R100: 3 of 18 city hospitals on a main road).
        private static void FrontBig(IReadOnlyList<CityGroundLot> lots, string use)
        {
            for (var i = 0; i < lots.Count; i++)
            {
                if (lots[i]?.Use != use || !CentreOf(lots[i], out var own))
                    continue;
                var best = -1;
                var bestArea = MainRoadLots.Contains(lots[i]) ? AreaOf(lots[i]) : 0f;
                for (var j = 0; j < lots.Count; j++)
                {
                    var lot = lots[j];
                    if (!MainRoadLots.Contains(lot) || !HasBuilding(lot) || !IsMixBase(lot.Use) || AreaOf(lot) <= bestArea ||
                        !CentreOf(lot, out var at) || Vector2.Distance(at, own) > HospitalSiteReachMeters)
                        continue;
                    best = j;
                    bestArea = AreaOf(lot);
                }
                if (best >= 0)
                    SwapProfile(lots[i], lots[best]);
            }
        }

        private static void FrontUse(IReadOnlyList<CityGroundLot> lots, Vector2 centre, string shop, bool nearOwn)
        {
            for (var i = 0; i < lots.Count; i++)
            {
                if (lots[i]?.Use != shop || MainRoadLots.Contains(lots[i]))
                    continue;
                var near = nearOwn && CentreOf(lots[i], out var own) ? own : centre;
                var best = PlainMainRoadLot(lots, near, -1f, true);
                if (best < 0)
                    return;
                SwapProfile(lots[i], lots[best]);
            }
        }

        private static void SwapProfile(CityGroundLot a, CityGroundLot b)
        {
            (a.Use, b.Use) = (b.Use, a.Use);
            (a.Floors, b.Floors) = (b.Floors, a.Floors);
            (a.HeightMeters, b.HeightMeters) = (b.HeightMeters, a.HeightMeters);
        }

        // sign 1 picks the outermost plain lot, -1 the one nearest the point; mainRoadOnly keeps to main-road lots.
        private static int PlainMainRoadLot(IReadOnlyList<CityGroundLot> lots, Vector2 point, float sign,
            bool mainRoadOnly)
        {
            var best = -1;
            var farthest = float.MinValue;
            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];
                if (lot == null || (mainRoadOnly && !MainRoadLots.Contains(lot)) || !HasBuilding(lot) ||
                    !IsMixBase(lot.Use) || !CentreOf(lot, out var at))
                    continue;
                var distance = sign * Vector2.Distance(at, point);
                if (distance <= farthest)
                    continue;
                farthest = distance;
                best = i;
            }

            return best;
        }

        // Grow the segment box by the reach first, so far segments cost no distance maths.
        private static bool SegmentBoxContains(Vector2 centre, Vector2 a, Vector2 b)
        {
            var reach = MainRoadReachMeters;
            return centre.x >= Mathf.Min(a.x, b.x) - reach && centre.x <= Mathf.Max(a.x, b.x) + reach &&
                   centre.y >= Mathf.Min(a.y, b.y) - reach && centre.y <= Mathf.Max(a.y, b.y) + reach;
        }
    }
}
