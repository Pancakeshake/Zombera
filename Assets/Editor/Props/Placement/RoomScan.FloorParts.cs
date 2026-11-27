// Keeps the room's full cell outline in the same frame as its primary furnishing rectangle.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    public static partial class RoomScan
    {
        private static Rect[] CollectFloorParts(GameObject room, RoomVolume[] volumes, Vector2 origin)
        {
            var parts = new List<Rect>();
            foreach (var volume in volumes)
            {
                if (volume == null || volume.gameObject != room ||
                    !RoomLayoutFitter.TryResolveRoomRect(volume, out var rect, out _))
                    continue;

                parts.Add(new Rect(rect.xMin - origin.x, rect.yMin - origin.y, rect.width, rect.height));
            }

            return parts.Count > 1 ? parts.ToArray() : null;
        }

        private static bool NearFloorPerimeter(IReadOnlyList<Rect> parts, Vector2 point)
        {
            // An edge shared with a sibling is inside the room. A face sample just across that
            // edge distinguishes real perimeter doors from door-like renderers inside the union.
            foreach (var part in parts)
                if (NearExposedEdge(parts, part, point, true) ||
                    NearExposedEdge(parts, part, point, false))
                    return true;

            return false;
        }

        private static bool NearExposedEdge(IReadOnlyList<Rect> parts, Rect part, Vector2 point, bool vertical)
        {
            var along = vertical ? point.y : point.x;
            var normal = vertical ? point.x : point.y;
            if (along < (vertical ? part.yMin : part.xMin) || along > (vertical ? part.yMax : part.xMax))
                return false;

            var min = vertical ? part.xMin : part.yMin;
            var max = vertical ? part.xMax : part.yMax;
            return IsNearBoundary(parts, normal, along, min, -.05f, vertical) ||
                   IsNearBoundary(parts, normal, along, max, .05f, vertical);
        }

        private static bool IsNearBoundary(IReadOnlyList<Rect> parts, float normal, float along,
            float edge, float outsideOffset, bool vertical)
        {
            const float PerimeterOpeningTolerance = .30f;
            if (Mathf.Abs(normal - edge) > PerimeterOpeningTolerance)
                return false;

            var outside = edge + outsideOffset;
            var sample = vertical ? new Vector2(outside, along) : new Vector2(along, outside);
            foreach (var part in parts)
                if (part.Contains(sample))
                    return false;

            return true;
        }
    }
}
#endif
