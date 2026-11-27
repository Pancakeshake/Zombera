using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Rejects links that fold back on themselves or cross an accepted line away from a shared station.
    public static partial class WorldRailPlanner
    {
        private static bool IsSafeLink(List<WorldRailLink> existing, WorldRailLink link)
        {
            if (SelfIntersects(link.Centerline))
                return false;
            foreach (var other in existing)
                if (LinksCross(link.Centerline, other.Centerline))
                    return false;
            return true;
        }

        private static bool SelfIntersects(IReadOnlyList<Vector3> line)
        {
            for (var i = 0; i + 2 < line.Count; i += 2)
            {
                var a = XZ(line[i]);
                var b = XZ(line[i + 1]);
                for (var j = i + 4; j + 1 < line.Count; j += 2)
                {
                    if (SegmentsCross(a, b, XZ(line[j]), XZ(line[j + 1])))
                        return true;
                }
            }
            return false;
        }

        private static bool LinksCross(IReadOnlyList<Vector3> first, IReadOnlyList<Vector3> second)
        {
            for (var i = 0; i + 1 < first.Count; i++)
            {
                var a = XZ(first[i]);
                var b = XZ(first[i + 1]);
                for (var j = 0; j + 1 < second.Count; j++)
                {
                    if (SegmentsCross(a, b, XZ(second[j]), XZ(second[j + 1])))
                        return true;
                }
            }
            return false;
        }

        private static Vector2 XZ(Vector3 point) => new(point.x, point.z);

        private static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            if (Mathf.Min(a.x, b.x) > Mathf.Max(c.x, d.x) || Mathf.Min(c.x, d.x) > Mathf.Max(a.x, b.x) ||
                Mathf.Min(a.y, b.y) > Mathf.Max(c.y, d.y) || Mathf.Min(c.y, d.y) > Mathf.Max(a.y, b.y))
                return false;
            var abC = Cross(b - a, c - a);
            var abD = Cross(b - a, d - a);
            var cdA = Cross(d - c, a - c);
            var cdB = Cross(d - c, b - c);
            return abC * abD < 0f && cdA * cdB < 0f;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
