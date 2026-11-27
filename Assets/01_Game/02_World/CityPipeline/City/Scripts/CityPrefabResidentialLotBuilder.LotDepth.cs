#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    // P16 L1: lot rows reach the middle of the block (rear lines meet); shallow rows get narrower lots instead of square ones.
    internal static partial class CityPrefabResidentialLotBuilder
    {
        private const float LotDepthPerWidthMax = 3f;
        private const float LotDepthPerWidthPreferred = 1.6f;
        private const float MinRowLotWidthMeters = 12f;

        // The depth a row may take when `available` metres lie between its street and the block's middle.
        private static float RowDepth(float available, float lotWidth) => Mathf.Min(available, LotDepthPerWidthMax * lotWidth);

        // Lot width along a row of this depth: depth/width near 1.6, between min(12, lotWidth) and lotWidth.
        private static float RowLotWidth(float rowDepth, float lotWidth) =>
            Mathf.Clamp(rowDepth / LotDepthPerWidthPreferred, Mathf.Min(MinRowLotWidthMeters, lotWidth), lotWidth);

        private static float InwardDistance(IReadOnlyList<Vector2> outline, Vector2 point, Vector2 direction)
        {
            var best = float.PositiveInfinity;
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var edge = outline[(i + 1) % outline.Count] - a;
                var denom = direction.x * edge.y - direction.y * edge.x;
                if (Mathf.Abs(denom) < 1e-6f) continue;
                var delta = a - point;
                var t = (delta.x * edge.y - delta.y * edge.x) / denom;
                var s = (delta.x * direction.y - delta.y * direction.x) / denom;
                if (t > 0.01f && s >= -1e-4f && s <= 1f + 1e-4f)
                    best = Mathf.Min(best, t);
            }
            return best;
        }
    }
}
#endif
