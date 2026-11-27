// Checks the swept walking footprint against the union of the room's floor rectangles.
#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class RoomPropPlacer
    {
        private static bool HasConnectedRoomShape(IReadOnlyList<Rect> parts, IReadOnlyList<RoomDoorway> doors,
            List<Rect> obstacles, List<AccessTarget> approaches, float step)
        {
            var area = parts[0];
            foreach (var part in parts)
                area = Rect.MinMaxRect(Mathf.Min(area.xMin, part.xMin), Mathf.Min(area.yMin, part.yMin),
                    Mathf.Max(area.xMax, part.xMax), Mathf.Max(area.yMax, part.yMax));

            foreach (var door in doors)
            {
                if (!AddShapeDoorApproach(parts, door.Position, approaches,
                        obstacles.Count == 0 ? WalkwayRadius : WalkwayStep))
                    return false;
            }

            return HasConnectedApproaches(Inset(area, WalkwayRadius), obstacles, approaches, parts, step);
        }

        private static bool AddShapeDoorApproach(IReadOnlyList<Rect> parts, Vector2 door,
            List<AccessTarget> approaches, float doorwayApproach)
        {
            var best = float.MaxValue;
            var entry = default(Vector2);
            foreach (var part in parts)
            {
                var pad = Inset(part, WalkwayRadius);
                if (pad.width < 0f || pad.height < 0f)
                    continue;
                var candidate = new Vector2(Mathf.Clamp(door.x, pad.xMin, pad.xMax),
                    Mathf.Clamp(door.y, pad.yMin, pad.yMax));
                var distance = (candidate - door).sqrMagnitude;
                if (distance >= best)
                    continue;
                best = distance;
                entry = candidate;
            }

            const float MaxOpeningOffset = WalkwayRadius + .75f;
            if (best > MaxOpeningOffset * MaxOpeningOffset)
                return false;
            approaches.Add(new AccessTarget(Rect.MinMaxRect(entry.x - doorwayApproach, entry.y - doorwayApproach,
                entry.x + doorwayApproach, entry.y + doorwayApproach)));
            return true;
        }

        private static bool FloorCoversWalkway(IReadOnlyList<Rect> parts, Vector2 a, Vector2 b)
        {
            if (parts == null)
                return true;

            var swept = Rect.MinMaxRect(Mathf.Min(a.x, b.x) - WalkwayRadius,
                Mathf.Min(a.y, b.y) - WalkwayRadius, Mathf.Max(a.x, b.x) + WalkwayRadius,
                Mathf.Max(a.y, b.y) + WalkwayRadius);
            var covered = 0f;
            foreach (var part in parts)
                covered += SharedArea(part, swept);

            // RoomVolume decomposition is disjoint, so seam coverage adds without double counting.
            return covered >= swept.width * swept.height - .00001f;
        }
    }
}
#endif
