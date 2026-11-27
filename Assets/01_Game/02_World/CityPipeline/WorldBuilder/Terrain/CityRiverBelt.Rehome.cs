using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CityRiverBelt
    {
        // Every town-lot pass can take land from a town. The town gets those lots back on free ground
        // inside the same block, never in the river belt and never on raised or wet ground.
        public static IReadOnlyList<CityGroundLot> ReserveLots(
            IReadOnlyList<CityGroundLot> lots, CityNamedArea block, LandformField field,
            InlandWaterFootprintPlan water, byte[] waterMask, float seaLevel,
            (byte[] Sites, byte[] Tiers)? terrace, int siteIndex)
        {
            var plan = water?.SourcePlan;
            if (plan?.WaterClass == null || lots.Count == 0)
                return lots;

            var kept = new List<CityGroundLot>(lots.Count);
            var lost = new List<CityGroundLot>();
            foreach (var lot in lots)
                if (Overlaps(plan, LotFootprintRect(lot), BankMarginMeters))
                    lost.Add(lot);
                else
                    kept.Add(lot);
            if (lost.Count == 0)
                return lots;

            var sites = terrace is { } maps && System.Array.IndexOf(maps.Sites, (byte)(siteIndex + 1)) >= 0
                ? maps.Sites : null;
            var mask = sites != null ? (byte)(siteIndex + 1) : (byte)0;
            foreach (var lot in lost)
            {
                var moved = TryRehomeLot(lot, block, kept, field, plan, waterMask, seaLevel, sites, mask);
                if (moved != null)
                    kept.Add(moved);
            }
            return kept;
        }

        private static CityGroundLot TryRehomeLot(
            CityGroundLot lot, CityNamedArea block, List<CityGroundLot> kept,
            LandformField field, HydrologyPlan plan, byte[] waterMask, float seaLevel,
            byte[] sites, byte mask)
        {
            var source = LotFootprintRect(lot);
            if (source.width < 1f || source.height < 1f)
                return null;
            var bounds = block.boundsXZ;
            var best = source;
            var bestDistance = float.MaxValue;
            for (var z = bounds.yMin; z + source.height <= bounds.yMax; z += 3f)
            for (var x = bounds.xMin; x + source.width <= bounds.xMax; x += 3f)
            {
                var candidate = Rect.MinMaxRect(x, z, x + source.width, z + source.height);
                // The block is a rotated face of the grid: its AABB corners are not town land.
                if (!InsideBlock(block, candidate))
                    continue;
                if (CarvedBeltContains(plan, candidate))
                    continue;
                var free = true;
                for (var k = 0; k < kept.Count; k++)
                {
                    if (!LotFootprintRect(kept[k]).Overlaps(Expand(candidate, 1f)))
                        continue;
                    free = false;
                    break;
                }
                if (!free || !LotGroundDry(candidate, field, plan, waterMask, seaLevel, sites, mask))
                    continue;
                var distance = (candidate.center - source.center).sqrMagnitude;
                if (distance >= bestDistance)
                    continue;
                best = candidate;
                bestDistance = distance;
            }
            if (bestDistance == float.MaxValue)
                return null;
            var delta = best.center - source.center;
            var lotBounds = LotRect(lot);
            return new CityGroundLot
            {
                Bounds = new[] { lotBounds.xMin + delta.x, lotBounds.yMin + delta.y,
                    lotBounds.xMax + delta.x, lotBounds.yMax + delta.y },
                Face = lot.Face,
                Outline = Translate(lot.Outline, delta),
                Street = Translate(lot.Street, delta),
                DistrictType = lot.DistrictType,
                CommercialKind = lot.CommercialKind
            };
        }

        private static bool CarvedBeltContains(HydrologyPlan plan, Rect rect) =>
            Overlaps(plan, rect, BankMarginMeters);

        private static bool InsideBlock(CityNamedArea block, Rect rect)
        {
            var outline = block.outlineXZ;
            if (outline == null || outline.Length < 3)
                return true;
            var points = new[]
            {
                new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMax, rect.yMin),
                new Vector2(rect.xMax, rect.yMax), new Vector2(rect.xMin, rect.yMax), rect.center
            };
            for (var p = 0; p < points.Length; p++)
                if (!InsideOutline(outline, points[p]))
                    return false;
            return true;
        }

        private static bool InsideOutline(IReadOnlyList<Vector2> outline, Vector2 point)
        {
            var inside = false;
            var j = outline.Count - 1;
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[j];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
                j = i;
            }

            return inside;
        }

        private static bool LotGroundDry(Rect rect, LandformField field, HydrologyPlan plan, byte[] waterMask,
            float seaLevel, byte[] sites, byte mask)
        {
            var points = new[]
            {
                rect.center, new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMin, rect.yMax),
                new Vector2(rect.xMax, rect.yMin), new Vector2(rect.xMax, rect.yMax)
            };
            for (var i = 0; i < points.Length; i++)
            {
                var x = Mathf.FloorToInt((points[i].x - field.OriginXZ.x) / field.CellSize);
                var z = Mathf.FloorToInt((points[i].y - field.OriginXZ.y) / field.CellSize);
                if (!CityLotFlow.InGrid(field, x, z) ||
                    !CityLotFlow.IsDryCell(field, plan, waterMask, seaLevel, sites, mask, z * field.Width + x))
                    return false;
            }
            return true;
        }

        private static Rect LotRect(CityGroundLot lot) =>
            Rect.MinMaxRect(lot.Bounds[0], lot.Bounds[1], lot.Bounds[2], lot.Bounds[3]);

        // The lot is the whole parcel, frontage included; the building rect alone would let an outline
        // edge sit in the river band.
        private static Rect LotFootprintRect(CityGroundLot lot)
        {
            var outline = lot.Outline;
            if (outline == null || outline.Length == 0)
                return LotRect(lot);
            var minX = outline[0][0];
            var minZ = outline[0][1];
            var maxX = minX;
            var maxZ = minZ;
            for (var i = 1; i < outline.Length; i++)
            {
                minX = Mathf.Min(minX, outline[i][0]);
                minZ = Mathf.Min(minZ, outline[i][1]);
                maxX = Mathf.Max(maxX, outline[i][0]);
                maxZ = Mathf.Max(maxZ, outline[i][1]);
            }
            return Rect.MinMaxRect(minX, minZ, maxX, maxZ);
        }

        private static Rect Expand(Rect rect, float meters) =>
            Rect.MinMaxRect(rect.xMin - meters, rect.yMin - meters, rect.xMax + meters, rect.yMax + meters);

        private static float[][] Translate(float[][] points, Vector2 delta)
        {
            if (points == null)
                return null;
            var result = new float[points.Length][];
            for (var i = 0; i < points.Length; i++)
            {
                if (points[i] == null || points[i].Length < 2)
                {
                    result[i] = points[i];
                    continue;
                }
                result[i] = new[] { points[i][0] + delta.x, points[i][1] + delta.y };
            }
            return result;
        }
    }
}
