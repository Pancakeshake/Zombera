using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>
    ///     Scene-free lot subdivision for the WorldBuilder and the offline map review; the editor lot
    ///     pass uses the same planner. The callback receives each planned lot for fence-run export.
    /// </summary>
    public static class CityLotSubdivision
    {
        public static List<CityGroundLot> Plan(
            CityNamedArea block, System.Random rng,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>, (Vector2 Start, Vector2 End)?> onLot = null)
        {
            if (block.templateLot)
                return PlanTemplateLot(block, onLot);
#if UNITY_EDITOR
            return CityPrefabResidentialLotBuilder.PlanLots(block, rng, onLot);
#else
            _ = block;
            _ = rng;
            _ = onLot;
            return new List<CityGroundLot>();
#endif
        }

        public static float SizeScale(CityNamedArea block) => block.LotSizeScale;

        /// <summary>
        ///     A tested piece's lot is already a parcel: keep its polygon and edge street instead of
        ///     cutting the block again. Its pad stays the piece's design step above the real anchor.
        /// </summary>
        private static List<CityGroundLot> PlanTemplateLot(CityNamedArea block,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>, (Vector2 Start, Vector2 End)?> onLot)
        {
            var lots = new List<CityGroundLot>(1);
            var outline = block.outlineXZ;
            if (outline == null || outline.Length < 3)
                return lots;
            var front = block.OpenFrontage;
            var street = front != null && front.Length >= 2
                ? new[] { new[] { front[0].x, front[0].y }, new[] { front[1].x, front[1].y } }
                : null;
            var bounds = block.boundsXZ;
            lots.Add(new CityGroundLot
            {
                Bounds = new[] { bounds.xMin, bounds.yMin, bounds.xMax, bounds.yMax },
                Outline = ToArray(outline), Face = "Template", Street = street,
                DistrictType = block.districtType, StreetFirst = true,
                TemplatePadZ = block.templatePadZ, TemplatePadBaseY = block.templatePadBaseY
            });
            onLot?.Invoke(block, bounds, null, outline,
                street != null
                    ? (new Vector2(street[0][0], street[0][1]), new Vector2(street[1][0], street[1][1]))
                    : null);
            return lots;
        }

        private static float[][] ToArray(IReadOnlyList<Vector2> points)
        {
            var result = new float[points.Count][];
            for (var i = 0; i < points.Count; i++)
                result[i] = new[] { points[i].x, points[i].y };
            return result;
        }
    }
}
