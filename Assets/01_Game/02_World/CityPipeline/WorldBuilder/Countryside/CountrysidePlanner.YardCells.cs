using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private const float YardBuildingMarginMeters = 3f;

        private static void MarkYardCells(Context context, Farm farm)
        {
            foreach (var building in farm.Buildings)
            {
                if (building.Kind != "Farmyard")
                    AddBuildingYardCells(context, farm, building);
            }

            foreach (var cell in farm.YardCells)
                context.YardCell[cell] = true;
        }

        private static void AddBuildingYardCells(Context context, Farm farm, CountrysideBuilding building)
        {
            var min = building.Corners[0];
            var max = building.Corners[0];
            foreach (var corner in building.Corners)
            {
                min = Vector2.Min(min, corner);
                max = Vector2.Max(max, corner);
            }

            // A bounding-box overlap of the grown corners is enough: a cell clipping the box is yard too.
            var x0 = Mathf.Max(0,
                Mathf.FloorToInt((min.x - YardBuildingMarginMeters - context.In.OriginXZ.x) / context.Cell));
            var x1 = Mathf.Min(context.Cw - 1,
                Mathf.FloorToInt((max.x + YardBuildingMarginMeters - context.In.OriginXZ.x) / context.Cell));
            var z0 = Mathf.Max(0,
                Mathf.FloorToInt((min.y - YardBuildingMarginMeters - context.In.OriginXZ.y) / context.Cell));
            var z1 = Mathf.Min(context.Ch - 1,
                Mathf.FloorToInt((max.y + YardBuildingMarginMeters - context.In.OriginXZ.y) / context.Cell));
            for (var z = z0; z <= z1; z++)
            {
                for (var x = x0; x <= x1; x++)
                    AddYardCell(context, farm, z * context.Cw + x);
            }
        }

        private static void AddYardCell(Context context, Farm farm, int cell)
        {
            if (!context.Eligible[cell] || context.RoadCell[cell] || context.YardCell[cell] ||
                farm.YardCells.Contains(cell))
                return;
            farm.YardCells.Add(cell);
        }
    }
}
