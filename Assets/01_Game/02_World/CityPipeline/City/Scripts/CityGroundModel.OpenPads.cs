// CityGroundModel partial: open lots placed after the ground passes (a hill town's oval) graded to their level pad.
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    public static partial class CityGroundModel
    {
        // P15 R14: the pad is cut and filled level, then blended back to the ground over a batter; street beds are kept.
        private const float OpenPadBatterMeters = 20f;

        public static int StampOpenPads(LandformField field, IReadOnlyList<CityGroundLot> lots,
            IReadOnlyList<RoadPolyline> roads)
        {
            if (field?.WorldHeights == null || lots == null)
                return 0;
            var street = MarkStreetCells(field, roads);
            var stamped = 0;
            foreach (var lot in lots)
            {
                if (lot == null || lot.Building != null || !(lot.Pad > -1e8f) || lot.Outline == null ||
                    lot.Outline.Length < 3)
                    continue;
                StampOpenPad(field, lot, street);
                stamped++;
            }

            return stamped;
        }

        private static void StampOpenPad(LandformField field, CityGroundLot lot, bool[] street)
        {
            var ring = new Vector2[lot.Outline.Length];
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            for (var i = 0; i < ring.Length; i++)
            {
                ring[i] = new Vector2(lot.Outline[i][0], lot.Outline[i][1]);
                min = Vector2.Min(min, ring[i]);
                max = Vector2.Max(max, ring[i]);
            }

            var x0 = Mathf.Clamp(Mathf.FloorToInt((min.x - OpenPadBatterMeters - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z0 = Mathf.Clamp(Mathf.FloorToInt((min.y - OpenPadBatterMeters - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            var x1 = Mathf.Clamp(Mathf.CeilToInt((max.x + OpenPadBatterMeters - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z1 = Mathf.Clamp(Mathf.CeilToInt((max.y + OpenPadBatterMeters - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            for (var z = z0; z <= z1; z++)
            for (var x = x0; x <= x1; x++)
            {
                var index = field.Index(x, z);
                if (street[index])
                    continue;
                var t = OutsideMeters(ring, field.CellCenterXZ(x, z)) / OpenPadBatterMeters;
                if (t >= 1f)
                    continue;
                field.WorldHeights[index] = Mathf.Lerp(lot.Pad, field.WorldHeights[index], Mathf.SmoothStep(0f, 1f, t));
            }
        }

        private static float OutsideMeters(Vector2[] ring, Vector2 p)
        {
            if (InsideRing(ring, p))
                return 0f;
            var best = float.MaxValue;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                best = Mathf.Min(best, DistanceToSegment(p, ring[j], ring[i]));
            return best;
        }
    }
}
