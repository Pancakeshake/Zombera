using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CityLotFlow
    {
        /// <summary>
        ///     A curved outlier reached by one long hashed link that wanders out to a point and back
        ///     reads as a zigzag, not a street. Replace it with the straight span when that span keeps
        ///     the street grade and stays clear of blocks and water; otherwise leave it alone.
        /// </summary>
        public static int StraightenDetourLinks(List<CityNamedArea> blocks, List<RoadPolyline> roads,
            LandformField field, InlandWaterFootprintPlan water, float seaLevel, float gradeLimit)
        {
            if (roads == null)
                return 0;
            var changed = 0;
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                var points = road?.pointsXZ;
                if (points == null || points.Count < 3 || points.Count > 8 || road.id >= 0 ||
                    road.profileY != null)
                    continue;
                var a = points[0];
                var b = points[^1];
                var direct = Vector2.Distance(a, b);
                if (direct < 100f)
                    continue;
                var length = PolylineLength(points);
                if (length < 300f || length < direct * 1.6f)
                    continue;
                var grade = Mathf.Abs(GroundAt(field, b) - GroundAt(field, a)) / direct;
                if (grade > gradeLimit)
                    continue;
                if (!ConnectorClear(a, b, blocks, null, field, water, seaLevel))
                    continue;
                road.pointsXZ = new List<Vector2> { a, b };
                road.profileY = null;
                changed++;
            }

            return changed;
        }

        private static float GroundAt(LandformField field, Vector2 point)
        {
            var x = Mathf.Clamp(Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize),
                0, field.Width - 1);
            var z = Mathf.Clamp(Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize),
                0, field.Height - 1);
            return field.WorldHeights[field.Index(x, z)];
        }
    }
}
