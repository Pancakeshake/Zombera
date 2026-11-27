#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    // Street-first blocks are rectangles between streets. Lots line every side of the rectangle,
    // back to back across the block; the middle is yard when the block is deeper than two lots.
    internal static partial class CityPrefabResidentialLotBuilder
    {
        private const float FrontageLotWidthMeters = 24f;
        private const float FrontageLotDepthMeters = 26f;
        private const float MinFrontageLotSideMeters = 9f;
        private const float MinInteriorSideMeters = 12f;

        public static List<CityGroundLot> PlanStreetFirstLots(CityNamedArea block, System.Random rng,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>,
                (Vector2 Start, Vector2 End)?> onLot)
        {
            var parcels = new List<CityGroundLot>();
            _ = rng;

            // The R58 grid keeps its fixed 24 x 26 m lot. Only the new street-front blocks (and
            // their ring scale) carry an explicit lot scale, so City/Metropolis output is unchanged.
            var scale = block.lotScaleExplicit ? Mathf.Clamp(block.LotSizeScale, 0.45f, 1.6f) : 1f;
            var lotWidth = FrontageLotWidthMeters * scale;
            var lotDepth = FrontageLotDepthMeters * scale;
            if (block.outlineXZ != null && block.outlineXZ.Length > 4)
                return PlanPolygonFrontageLots(block, lotWidth, onLot);
            if (!LocalFrame(block, out var origin, out var axisU, out var axisV, out var width, out var height) ||
                width < 12f || height < 12f)
                return parcels;

            if (block.frontageOnly)
            {
                // One row of lots on the street side only; the back edge is open land.
                var frontageDepth = Mathf.Min(LotDepthPerWidthPreferred * lotWidth, height * 0.9f);
                AddRow(parcels, block, origin, axisU, axisV, 0f, width, 0f, frontageDepth,
                    -axisV, frontAtEnd: false, RowLotWidth(frontageDepth, lotWidth), onLot);
                return parcels;
            }

            var rowDepth = RowDepth(height * 0.5f, lotWidth); // P16 L1: rows meet mid-block
            var rowWidth = RowLotWidth(rowDepth, lotWidth);
            var sideDepth = Mathf.Min(lotDepth, width * 0.5f);
            // P16 L1: end lots face the short streets over the full height, so rows that meet mid-block do not cost the ends their lots.
            var ends = width >= 2f * sideDepth + MinInteriorSideMeters ? sideDepth : 0f;

            AddRow(parcels, block, origin, axisU, axisV, ends, width - ends, 0f, rowDepth,
                -axisV, frontAtEnd: false, rowWidth, onLot);
            AddRow(parcels, block, origin, axisU, axisV, ends, width - ends, height - rowDepth, height,
                axisV, frontAtEnd: true, rowWidth, onLot);
            if (ends <= 0f)
                return parcels;

            AddColumn(parcels, block, origin, axisU, axisV, 0f, ends, 0f, height,
                -axisU, frontAtEnd: false, lotWidth, onLot);
            AddColumn(parcels, block, origin, axisU, axisV, width - ends, width, 0f, height,
                axisU, frontAtEnd: true, lotWidth, onLot);
            return parcels;
        }

        /// <summary>
        ///     Local frame from the block outline. Blocks are rotated quads, so lots and their
        ///     frontage follow the street axis instead of the world axis.
        /// </summary>
        private static bool LocalFrame(CityNamedArea block, out Vector2 origin, out Vector2 axisU,
            out Vector2 axisV, out float width, out float height)
        {
            origin = default;
            axisU = Vector2.right;
            axisV = Vector2.up;
            width = 0f;
            height = 0f;
            var outline = block.outlineXZ;
            if (outline != null && outline.Length == 4)
            {
                var u = outline[1] - outline[0];
                var v = outline[3] - outline[0];
                if (u.sqrMagnitude > 1e-4f && v.sqrMagnitude > 1e-4f)
                {
                    origin = outline[0];
                    width = u.magnitude;
                    height = v.magnitude;
                    axisU = u / width;
                    axisV = v / height;
                    return true;
                }
            }

            var bounds = block.boundsXZ;
            origin = new Vector2(bounds.xMin, bounds.yMin);
            width = bounds.width;
            height = bounds.height;
            return width > 0f && height > 0f;
        }

        private static void AddRow(List<CityGroundLot> parcels, CityNamedArea block, Vector2 origin,
            Vector2 axisU, Vector2 axisV, float from, float to, float depthFrom, float depthTo,
            Vector2 outward, bool frontAtEnd, float lotWidth,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>,
                (Vector2 Start, Vector2 End)?> onLot)
        {
            var length = to - from;
            var depth = Mathf.Abs(depthTo - depthFrom);
            if (length < MinFrontageLotSideMeters || depth < MinFrontageLotSideMeters)
                return;
            var count = Mathf.Max(1, Mathf.RoundToInt(length / lotWidth));
            var width = length / count;
            for (var i = 0; i < count; i++)
            {
                var left = from + i * width;
                var right = left + width;
                if (right - left < MinFrontageLotSideMeters)
                    continue;
                var a = origin + axisU * left + axisV * depthFrom;
                var b = origin + axisU * right + axisV * depthFrom;
                var c = origin + axisU * right + axisV * depthTo;
                var d = origin + axisU * left + axisV * depthTo;
                AddLot(parcels, block, new[] { a, b, c, d }, Cardinal(outward),
                    frontAtEnd ? c : a, frontAtEnd ? d : b, onLot);
            }
        }

        private static void AddColumn(List<CityGroundLot> parcels, CityNamedArea block, Vector2 origin,
            Vector2 axisU, Vector2 axisV, float from, float to, float depthFrom, float depthTo,
            Vector2 outward, bool frontAtEnd, float lotWidth,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>,
                (Vector2 Start, Vector2 End)?> onLot)
        {
            var length = depthTo - depthFrom;
            var depth = to - from;
            if (length < MinFrontageLotSideMeters || depth < MinFrontageLotSideMeters)
                return;
            var count = Mathf.Max(1, Mathf.RoundToInt(length / lotWidth));
            var width = length / count;
            for (var i = 0; i < count; i++)
            {
                var top = depthFrom + i * width;
                var bottom = top + width;
                if (bottom - top < MinFrontageLotSideMeters)
                    continue;
                var a = origin + axisU * from + axisV * top;
                var b = origin + axisU * to + axisV * top;
                var c = origin + axisU * to + axisV * bottom;
                var d = origin + axisU * from + axisV * bottom;
                AddLot(parcels, block, new[] { a, b, c, d }, Cardinal(outward),
                    frontAtEnd ? b : a, frontAtEnd ? c : d, onLot);
            }
        }

        private static void AddLot(List<CityGroundLot> parcels, CityNamedArea block,
            Vector2[] corners, BlockFace face, Vector2 streetStart, Vector2 streetEnd,
            Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>,
                (Vector2 Start, Vector2 End)?> onLot)
        {
            var bounds = BoundsOf(corners);
            onLot?.Invoke(block, bounds, face, corners, (streetStart, streetEnd));
            parcels.Add(new CityGroundLot
            {
                Bounds = new[] { bounds.xMin, bounds.yMin, bounds.xMax, bounds.yMax },
                Outline = ToJagged(corners),
                Face = face.ToString(),
                Street = new[]
                {
                    new[] { streetStart.x, streetStart.y },
                    new[] { streetEnd.x, streetEnd.y }
                },
                DistrictType = block.districtType,
                StreetFirst = true
            });
        }

        private static BlockFace Cardinal(Vector2 outward) =>
            Mathf.Abs(outward.x) > Mathf.Abs(outward.y)
                ? (outward.x > 0f ? BlockFace.East : BlockFace.West)
                : (outward.y > 0f ? BlockFace.North : BlockFace.South);

        private static Rect BoundsOf(Vector2[] corners)
        {
            var min = corners[0];
            var max = corners[0];
            for (var i = 1; i < corners.Length; i++)
            {
                min = Vector2.Min(min, corners[i]);
                max = Vector2.Max(max, corners[i]);
            }

            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private static float[][] ToJagged(Vector2[] points)
        {
            var result = new float[points.Length][];
            for (var i = 0; i < points.Length; i++)
                result[i] = new[] { points[i].x, points[i].y };
            return result;
        }
    }
}
#endif
