using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        /// <summary>R65: put every lot back on the pre-city ground, so the block is a hill with a
        /// street cut through it instead of a plateau carved down to the street.</summary>
        public static void RestoreLotGround(LandformField field, LandformField ground, HydrologyPlan water,
            IReadOnlyList<CityGroundLot> lots)
        {
            if (field?.WorldHeights == null || ground?.WorldHeights == null ||
                ground.WorldHeights.Length != field.WorldHeights.Length || lots == null)
                return;
            for (var l = 0; l < lots.Count; l++)
            {
                var lot = lots[l];
                var outline = lot?.Outline;
                var footprint = lot?.Building;
                if (outline == null || outline.Length < 3)
                    continue;
                var x0 = Mathf.Clamp(Mathf.FloorToInt((MinX(outline) - field.OriginXZ.x) / field.CellSize),
                    0, field.Width - 1);
                var z0 = Mathf.Clamp(Mathf.FloorToInt((MinZ(outline) - field.OriginXZ.y) / field.CellSize),
                    0, field.Height - 1);
                var x1 = Mathf.Clamp(Mathf.CeilToInt((MaxX(outline) - field.OriginXZ.x) / field.CellSize),
                    x0, field.Width - 1);
                var z1 = Mathf.Clamp(Mathf.CeilToInt((MaxZ(outline) - field.OriginXZ.y) / field.CellSize),
                    z0, field.Height - 1);
                var points = FootprintPoints(outline);
                var footprintPoints = footprint != null && footprint.Length >= 3
                    ? FootprintPoints(footprint) : null;
                for (var z = z0; z <= z1; z++)
                for (var x = x0; x <= x1; x++)
                {
                    var index = field.Index(x, z);
                    if (water?.WaterClass != null && water.WaterClass[index] != WorldWaterClass.None)
                        continue;
                    var center = field.CellCenterXZ(x, z);
                    var inFootprint = footprintPoints != null && Inside(center, footprintPoints);
                    if (!Inside(center, points) && !inFootprint)
                        continue;
                    field.WorldHeights[index] = ground.WorldHeights[index];
                }
            }
        }

        /// <summary>Records where the finished lot level steps over the shared edge and leaves a
        /// vacant edge as the graded bank. The wall never crosses a building or a street.</summary>
        public static void AddLotEdgeWalls(LandformField field, LandformField ground, IReadOnlyList<RoadPolyline> roads,
            IReadOnlyList<CityGroundLot> lots, List<TownLayoutWall> walls)
        {
            if (ground?.WorldHeights == null)
                return;
            AddLotEdgeWalls(field, ground.WorldHeights, roads, lots, walls);
        }
    }
}
