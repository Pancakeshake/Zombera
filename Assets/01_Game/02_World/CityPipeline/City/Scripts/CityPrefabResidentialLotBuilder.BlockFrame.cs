#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    // Organic blocks are cut in their minimum-area rectangle frame, so lots and street faces follow
    // the block instead of the world axes.
    internal static partial class CityPrefabResidentialLotBuilder
    {
        private const float AxisAlignedFrameTolerance = 2f;

        private static float ResolveBlockFrameAngle(CityNamedArea block)
        {
            var outline = block.outlineXZ;
            if (outline == null || outline.Length < 3) return 0f;
            var hull = ConvexHull(outline);
            if (hull.Count < 3) return 0f;
            var bestArea = float.PositiveInfinity;
            var bestAngle = 0f;
            for (var i = 0; i < hull.Count; i++)
            {
                var edge = hull[(i + 1) % hull.Count] - hull[i];
                if (edge.sqrMagnitude < 1e-8f) continue;
                var angle = Mathf.Atan2(edge.y, edge.x);
                var area = FrameArea(hull, angle);
                if (area >= bestArea) continue;
                bestArea = area;
                bestAngle = angle;
            }

            var degrees = Mathf.Repeat(bestAngle * Mathf.Rad2Deg, 90f);
            return degrees <= AxisAlignedFrameTolerance || degrees >= 90f - AxisAlignedFrameTolerance ? 0f : degrees;
        }

        private static float FrameArea(IReadOnlyList<Vector2> hull, float angle)
        {
            var u = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var v = new Vector2(-u.y, u.x);
            float minU = float.PositiveInfinity, maxU = float.NegativeInfinity;
            float minV = float.PositiveInfinity, maxV = float.NegativeInfinity;
            for (var i = 0; i < hull.Count; i++)
            {
                var du = Vector2.Dot(hull[i], u);
                var dv = Vector2.Dot(hull[i], v);
                minU = Mathf.Min(minU, du); maxU = Mathf.Max(maxU, du);
                minV = Mathf.Min(minV, dv); maxV = Mathf.Max(maxV, dv);
            }
            return (maxU - minU) * (maxV - minV);
        }

        private static List<Vector2> ConvexHull(IReadOnlyList<Vector2> points)
        {
            var sorted = new List<Vector2>(points);
            sorted.Sort((a, b) => a.x == b.x ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
            var hull = new List<Vector2>(sorted.Count * 2);
            for (var i = 0; i < sorted.Count; i++)
            {
                while (hull.Count >= 2 && Cross(hull[hull.Count - 2], hull[hull.Count - 1], sorted[i]) <= 0f)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(sorted[i]);
            }

            var lowerCount = hull.Count + 1;
            for (var i = sorted.Count - 2; i >= 0; i--)
            {
                while (hull.Count >= lowerCount && Cross(hull[hull.Count - 2], hull[hull.Count - 1], sorted[i]) <= 0f)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(sorted[i]);
            }
            if (hull.Count > 1) hull.RemoveAt(hull.Count - 1);
            return hull;
        }

        private static float Cross(Vector2 origin, Vector2 a, Vector2 b) =>
            (a.x - origin.x) * (b.y - origin.y) - (a.y - origin.y) * (b.x - origin.x);

        private static CityNamedArea RotateBlock(CityNamedArea block, float degrees)
        {
            var copy = new CityNamedArea
            {
                id = block.id, displayName = block.displayName, clusterName = block.clusterName,
                gridX = block.gridX, gridZ = block.gridZ, districtType = block.districtType,
                centerXZ = block.centerXZ, areaSquareMeters = block.areaSquareMeters,
                roundedCorners = block.roundedCorners, arterialCornerRadiusMeters = block.arterialCornerRadiusMeters,
                ExteriorStreetEdges = block.ExteriorStreetEdges, OpenFrontage = block.OpenFrontage,
                LotSizeScale = block.LotSizeScale, lotScaleExplicit = block.lotScaleExplicit,
                frontageOnly = block.frontageOnly, IsResidentialFrontage = block.IsResidentialFrontage,
                streetFirst = block.streetFirst, riverfront = block.riverfront, templateLot = block.templateLot,
                templatePadZ = block.templatePadZ, templatePadBaseY = block.templatePadBaseY
            };
            copy.outlineXZ = RotatePoints(block.outlineXZ, block.centerXZ, degrees);
            copy.boundsXZ = BoundsOf(copy.outlineXZ);
            copy.cityCenterXZ = RotateAbout(block.cityCenterXZ, block.centerXZ, degrees);
            if (block.OpenFrontage is { Length: > 0 })
                copy.OpenFrontage = RotatePoints(block.OpenFrontage, block.centerXZ, degrees);
            if (block.ExteriorStreetEdges != null)
            {
                var edges = new List<(Vector2 Start, Vector2 End)>(block.ExteriorStreetEdges.Count);
                foreach (var edge in block.ExteriorStreetEdges)
                    edges.Add(RotateEdge(edge, block.centerXZ, degrees).Value);
                copy.ExteriorStreetEdges = edges;
            }
            return copy;
        }

        private static Vector2[] RotatePoints(IReadOnlyList<Vector2> points, Vector2 center, float degrees)
        {
            if (points == null || points.Count == 0) return null;
            var radians = degrees * Mathf.Deg2Rad;
            var cos = Mathf.Cos(radians); var sin = Mathf.Sin(radians);
            var result = new Vector2[points.Count];
            for (var i = 0; i < points.Count; i++) result[i] = RotateAbout(points[i], center, cos, sin);
            return result;
        }

        private static Vector2 RotateAbout(Vector2 point, Vector2 center, float degrees)
        {
            var radians = degrees * Mathf.Deg2Rad;
            return RotateAbout(point, center, Mathf.Cos(radians), Mathf.Sin(radians));
        }

        private static Vector2 RotateAbout(Vector2 point, Vector2 center, float cos, float sin)
        {
            var offset = point - center;
            return center + new Vector2(offset.x * cos - offset.y * sin, offset.x * sin + offset.y * cos);
        }

        private static Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>, (Vector2 Start, Vector2 End)?>
            WrapOnLot(CityNamedArea original, Vector2 center, float degrees,
                Action<CityNamedArea, Rect, BlockFace?, IReadOnlyList<Vector2>, (Vector2 Start, Vector2 End)?> onLot)
        {
            if (onLot == null) return null;
            return (_, bounds, face, outline, edge) =>
            {
                var points = RotatePoints(outline, center, degrees) ?? RotatePoints(Corners(bounds), center, degrees);
                onLot(original, BoundsOf(points), RotateFace(face, degrees), points,
                    RotateEdge(edge, center, degrees));
            };
        }

        private static Vector2[] Corners(Rect rect) => new[]
        {
            new Vector2(rect.xMin, rect.yMin), new Vector2(rect.xMax, rect.yMin),
            new Vector2(rect.xMax, rect.yMax), new Vector2(rect.xMin, rect.yMax)
        };

        private static void RotateLotBack(CityGroundLot lot, Vector2 center, float degrees)
        {
            var radians = degrees * Mathf.Deg2Rad;
            var cos = Mathf.Cos(radians); var sin = Mathf.Sin(radians);
            var bounds = Rect.MinMaxRect(lot.Bounds[0], lot.Bounds[1], lot.Bounds[2], lot.Bounds[3]);
            var source = ToPoints(lot.Outline) ?? Corners(bounds);
            var outline = new Vector2[source.Length];
            for (var i = 0; i < source.Length; i++) outline[i] = RotateAbout(source[i], center, cos, sin);
            lot.Outline = ToJagged(outline);
            lot.Bounds = RectBounds(BoundsOf(outline));
            if (lot.Street != null && lot.Street.Length >= 2)
            {
                var a = RotateAbout(new Vector2(lot.Street[0][0], lot.Street[0][1]), center, cos, sin);
                var b = RotateAbout(new Vector2(lot.Street[1][0], lot.Street[1][1]), center, cos, sin);
                lot.Street = new[] { new[] { a.x, a.y }, new[] { b.x, b.y } };
            }
            lot.Face = RotateFace(lot.Face, degrees);
        }

        private static Vector2[] ToPoints(float[][] points)
        {
            if (points == null) return null;
            var result = new Vector2[points.Length];
            for (var i = 0; i < points.Length; i++) result[i] = new Vector2(points[i][0], points[i][1]);
            return result;
        }

        private static BlockFace? RotateFace(BlockFace? face, float degrees) =>
            face is { } value ? RotateFace(value, degrees) : (BlockFace?)null;

        private static BlockFace RotateFace(BlockFace face, float degrees)
        {
            var vector = face switch { BlockFace.North => Vector2.up, BlockFace.South => Vector2.down, BlockFace.East => Vector2.right, _ => Vector2.left };
            var radians = degrees * Mathf.Deg2Rad;
            var cos = Mathf.Cos(radians); var sin = Mathf.Sin(radians);
            var x = vector.x * cos - vector.y * sin;
            var y = vector.x * sin + vector.y * cos;
            return Mathf.Abs(x) >= Mathf.Abs(y) ? (x >= 0f ? BlockFace.East : BlockFace.West)
                : (y >= 0f ? BlockFace.North : BlockFace.South);
        }

        private static string RotateFace(string face, float degrees) =>
            RotateFace(ParseFace(face), degrees).ToString();

        private static BlockFace ParseFace(string face) => face switch
        {
            nameof(BlockFace.North) => BlockFace.North, nameof(BlockFace.South) => BlockFace.South,
            nameof(BlockFace.East) => BlockFace.East, _ => BlockFace.West
        };

        private static (Vector2 Start, Vector2 End)? RotateEdge((Vector2 Start, Vector2 End)? edge, Vector2 center, float degrees)
        {
            if (edge is not { } value) return null;
            var radians = degrees * Mathf.Deg2Rad;
            var cos = Mathf.Cos(radians); var sin = Mathf.Sin(radians);
            return (RotateAbout(value.Start, center, cos, sin), RotateAbout(value.End, center, cos, sin));
        }
    }
}
#endif
