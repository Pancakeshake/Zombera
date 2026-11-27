using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private static void PlaceHouses(Context context)
        {
            var lines = BuildHouseLineIndex(context);
            foreach (var road in context.Roads)
            {
                if (road.Rank < 1)
                    continue;
                WalkPolyline(road.Points, context.Set.HouseRoadStepMeters, (point, tangent) =>
                    TryHouse(context, road, point, tangent, lines));
            }
        }

        private static void TryHouse(Context context, CountrysideRoad road, Vector2 point, Vector2 tangent, HouseLineIndex lines)
        {
            var cell = CellAt(context, point);
            if (cell < 0)
                return;
            var town = context.TownDist[cell];
            if (town <= context.Set.SettledBufferMeters || town > context.Set.HouseMaxTownMeters)
                return;
            var chance = context.Set.HouseDensityAtTown * Mathf.Exp(-town / context.Set.HouseFalloffMeters);
            var sample = context.HouseSample++;
            var seed = context.In.Seed;
            if (Hash01(seed, road.Id, sample, 31) >= chance)
                return;
            var away = Hash01(seed, road.Id, sample, 32) < 0.5f ? Perp(tangent) : -Perp(tangent);
            // Roads follow valleys: when the floor is floodplain or steep, the house stands further back or across the road.
            foreach (var side in HouseSides)
            {
                foreach (var extra in HouseExtraSetbacks)
                {
                    if (TryHouseAt(context, road, point, tangent, away * side, extra, town, lines))
                        return;
                }
            }
        }

        private static readonly float[] HouseSides = { 1f, -1f };
        private static readonly float[] HouseExtraSetbacks = { 0f, 15f, 30f, 45f };

        private static bool TryHouseAt(Context context, CountrysideRoad road, Vector2 point, Vector2 tangent,
            Vector2 away, float extra, float town, HouseLineIndex lines)
        {
            var center = point + away * (road.WidthMeters * 0.5f + context.Set.HouseSetbackMeters + extra);
            var corners = HouseCorners(context, center, tangent, away);
            if (!HouseCellsOk(context, center, corners))
                return false;
            foreach (var corner in corners)
            {
                if (!ClearsRoads(context, corner, 4f))
                    return false;
            }

            if (!HouseClearsLines(lines, center, tangent, away, context.Set.HouseWidth * 0.5f,
                    context.Set.HouseDepth * 0.5f))
                return false;
            if (!HousesClear(context, center) || !FarmsClearHouses(context, center))
                return false;
            var house = new CountrysideHouse
            {
                Id = context.Plan.Houses.Count,
                RoadId = road.Id,
                Center = center,
                YawDeg = Mathf.Atan2(tangent.x, tangent.y) * Mathf.Rad2Deg,
                TownDistanceMeters = town,
                Corners = corners,
                // shortcut: a straight drive with no water/slope check; route it if a stream ever lies across one.
                Drive = new[] { point + away * (road.WidthMeters * 0.5f), center - away * (context.Set.HouseDepth * 0.5f) }
            };
            context.Plan.Houses.Add(house);
            return true;
        }

        private static Vector2[] HouseCorners(Context context, Vector2 center, Vector2 along, Vector2 away)
        {
            var halfWidth = context.Set.HouseWidth * 0.5f;
            var halfDepth = context.Set.HouseDepth * 0.5f;
            return new[]
            {
                center - along * halfWidth - away * halfDepth,
                center + along * halfWidth - away * halfDepth,
                center + along * halfWidth + away * halfDepth,
                center - along * halfWidth + away * halfDepth
            };
        }

        private static bool HouseCellsOk(Context context, Vector2 center, Vector2[] corners)
        {
            if (!HouseCellOk(context, center))
                return false;
            foreach (var corner in corners)
            {
                if (!HouseCellOk(context, corner))
                    return false;
            }

            return true;
        }

        private static bool HouseCellOk(Context context, Vector2 point)
        {
            var cell = CellAt(context, point);
            return cell >= 0 && !context.Blocked[cell] && context.Slope[cell] <= context.Set.BuildSlopeDeg &&
                   FineSlopeOk(context, point) && FloodClear(context, point, cell);
        }

        private static bool HousesClear(Context context, Vector2 center)
        {
            foreach (var house in context.Plan.Houses)
            {
                if (Vector2.Distance(house.Center, center) < context.Set.HouseSpacingMeters)
                    return false;
            }

            return true;
        }

        private static bool FarmsClearHouses(Context context, Vector2 center)
        {
            foreach (var farm in context.Farms)
            {
                if (Vector2.Distance(farm.Center, center) < context.Set.HouseFarmClearMeters)
                    return false;
            }

            return true;
        }
    }
}
