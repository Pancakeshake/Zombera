using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private const float YardHalfAlong = 30f; // compact hill-farm yard: a 90 x 70 m level yard rarely fits this terrain
        private const float YardHalfAway = 22f;
        private const float LaneYardInsetMeters = 11f;

        private static void PlaceFarmsteads(Context context)
        {
            foreach (var road in context.Roads)
            {
                if (road.Rank > 2)
                    continue;
                WalkPolyline(road.Points, context.Set.FarmRoadStepMeters, (point, tangent) =>
                {
                    TryFarmSide(context, road, point, tangent, Perp(tangent));
                    TryFarmSide(context, road, point, tangent, -Perp(tangent));
                });
            }
            PlaceOpenLandFarms(context);
        }

        private static void TryFarmSide(Context context, CountrysideRoad road, Vector2 roadPoint,
            Vector2 tangent, Vector2 away)
        {
            var sample = context.FarmSample++;
            var setback = Mathf.Lerp(context.Set.FarmSetbackMin, context.Set.FarmSetbackMax,
                Hash01(context.In.Seed, road.Id, sample, 3));
            // Roads run through town ribbons, so walk the lane out until it reaches open land.
            for (var reach = 0f; reach <= context.Set.FarmLaneMaxMeters; reach += 30f)
            {
                var cell = CellAt(context, roadPoint + away * (setback + reach));
                if (cell < 0 || context.TownDist[cell] > context.Set.FarmMaxTownMeters)
                    return;
                if (context.TownDist[cell] < context.Set.FarmMinTownMeters)
                    continue;
                if (TryFarmAt(context, road, roadPoint, tangent, away, roadPoint + away * (setback + reach), sample))
                    return;
            }
        }

        private static bool TryFarmAt(Context context, CountrysideRoad road, Vector2 roadPoint, Vector2 tangent,
            Vector2 away, Vector2 center, int sample)
        {
            var spacing = context.Set.FarmSpacingMeters + (Hash01(context.In.Seed, road.Id, sample, 4) * 2f - 1f) * 100f;
            if (!FarmsClear(context, center, spacing))
                return false;
            if (!AcceptYard(context, center, tangent, away, out var yardCells) ||
                !BuildLane(context, roadPoint, center - away * LaneYardInsetMeters, out var lane))
                return false;
            var buildings = BuildBuildings(context, center, tangent, away);
            if (buildings == null)
                return false;

            var farm = new Farm
            {
                Id = context.Farms.Count,
                RoadId = road.Id,
                RoadPoint = roadPoint,
                Center = center,
                U = tangent,
                V = away,
                YawDeg = Mathf.Atan2(tangent.x, tangent.y) * Mathf.Rad2Deg,
                Lane = lane,
                Buildings = buildings,
                YardCells = yardCells
            };
            MarkYardCells(context, farm);
            context.Farms.Add(farm);
            context.Plan.Farmsteads.Add(new CountrysideFarmstead
            {
                Id = farm.Id,
                RoadId = road.Id,
                Center = center,
                YawDeg = farm.YawDeg,
                Lane = lane,
                Buildings = buildings
            });
            return true;
        }

        private static bool FarmsClear(Context context, Vector2 center, float spacing)
        {
            foreach (var farm in context.Farms)
            {
                if (Vector2.Distance(farm.Center, center) < spacing)
                    return false;
            }

            return true;
        }

        private static bool AcceptYard(Context context, Vector2 center, Vector2 along, Vector2 away,
            out List<int> cells)
        {
            cells = new List<int>();
            var extent = YardHalfAlong + YardHalfAway;
            var x0 = Mathf.Max(0, Mathf.FloorToInt((center.x - extent - context.In.OriginXZ.x) / context.Cell));
            var x1 = Mathf.Min(context.Cw - 1,
                Mathf.CeilToInt((center.x + extent - context.In.OriginXZ.x) / context.Cell));
            var z0 = Mathf.Max(0, Mathf.FloorToInt((center.y - extent - context.In.OriginXZ.y) / context.Cell));
            var z1 = Mathf.Min(context.Ch - 1,
                Mathf.CeilToInt((center.y + extent - context.In.OriginXZ.y) / context.Cell));
            var minHeight = float.MaxValue;
            var maxHeight = float.MinValue;
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                {
                    var index = z * context.Cw + x;
                    var offset = CellCenter(context, index) - center;
                    if (Mathf.Abs(Vector2.Dot(offset, along)) > YardHalfAlong ||
                        Mathf.Abs(Vector2.Dot(offset, away)) > YardHalfAway)
                        continue;
                    if (!context.Eligible[index] || context.RoadCell[index] ||
                        context.Slope[index] > context.Set.BuildSlopeDeg)
                        return false;
                    cells.Add(index);
                    minHeight = Mathf.Min(minHeight, context.H[index]);
                    maxHeight = Mathf.Max(maxHeight, context.H[index]);
                }
            }

            return cells.Count > 0 && maxHeight - minHeight <= context.Set.MaxYardRiseMeters;
        }

        private static bool BuildingsClear(Context context, List<CountrysideBuilding> buildings)
        {
            foreach (var building in buildings)
            {
                foreach (var corner in building.Corners)
                {
                    if (!BuildCellOk(context, corner))
                        return false;
                }
            }

            return true;
        }

        private static bool BuildCellOk(Context context, Vector2 point)
        {
            var cell = CellAt(context, point);
            return cell >= 0 && context.Eligible[cell] && !context.RoadCell[cell] && FineSlopeOk(context, point) &&
                   context.Slope[cell] <= context.Set.BuildSlopeDeg && ClearsRoads(context, point, 4f) &&
                   FloodClear(context, point, cell);
        }

        private static bool BuildLane(Context context, Vector2 from, Vector2 to, out Vector2[] lane)
        {
            var points = new List<Vector2>();
            SampleStraight(from, to, 15f, points);
            // Walk back from the yard: past the start road's own raster (60 m), a road cell is a nearer road, so the lane starts there.
            var first = 0;
            for (var i = points.Count - 1; i >= 2; i--)
            {
                var cell = CellAt(context, points[i]);
                if (cell >= 0 && i >= 4 && context.RoadCell[cell])
                {
                    first = i;
                    break;
                }
                if (cell < 0 || context.IsWater[cell] || context.Slope[cell] > 16f)
                {
                    lane = null;
                    return false;
                }
            }

            points.RemoveRange(0, first);
            lane = points.ToArray();
            return true;
        }

        private static void SampleStraight(Vector2 from, Vector2 to, float step, List<Vector2> points)
        {
            points.Add(from);
            var delta = to - from;
            var length = delta.magnitude;
            if (length < 0.01f)
                return;
            var direction = delta / length;
            for (var travelled = step; travelled < length - 0.01f; travelled += step)
                points.Add(from + direction * travelled);
            points.Add(to);
        }

        private static List<CountrysideBuilding> BuildBuildings(Context context, Vector2 center, Vector2 along,
            Vector2 away)
        {
            var buildings = new List<CountrysideBuilding>();
            var placed = new List<FarmRect>();
            if (!AddBuilding(context, buildings, placed, center, along, away, "Farmhouse", -29f, 6f, 17f, 13f) ||
                !AddBuilding(context, buildings, placed, center, along, away, "Barn", 23f, 7f, 25f, 19f))
                return null;
            AddBuilding(context, buildings, placed, center, along, away, "MachineShed", 22f, 30f, 20f, 12f);
            AddBuilding(context, buildings, placed, center, along, away, "Farmyard", -1f, 2f, 19f, 26f);
            return buildings;
        }

        private static bool AddBuilding(Context context, List<CountrysideBuilding> buildings, List<FarmRect> placed,
            Vector2 center, Vector2 along, Vector2 away, string kind, float localX, float localZ, float width,
            float depth)
        {
            if (!TryPlaceBuilding(context, center, along, away, kind, localX, localZ, width, depth, placed,
                    out var building))
                return false;
            buildings.Add(building);
            return true;
        }
    }
}
