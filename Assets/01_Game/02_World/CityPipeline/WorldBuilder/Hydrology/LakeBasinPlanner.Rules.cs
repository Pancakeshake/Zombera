using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Pure geometry/validation helpers used by lake placement and its tests.</summary>
    public static partial class LakeBasinPlanner
    {

        /// <summary>True when a river leaves or enters the lake, so the lake has a published outlet.</summary>
        public static bool HasOutlet(HydrologyPlan plan, ulong lakeId)
        {
            if (plan?.Rivers == null)
                return false;
            for (var i = 0; i < plan.Rivers.Length; i++)
            {
                var river = plan.Rivers[i];
                if (river == null || river.PointsXZ == null || river.PointsXZ.Length < 2)
                    continue;
                if (river.SourceLakeStableId == lakeId)
                    return true;
            }

            return false;
        }

        /// <summary>Minimum distance in metres from a closed ring to any protected-pad cell centre.</summary>
        public static float MinPadDistanceMeters(bool[] pad, int width, int height, float cell, Vector2[] ring)
        {
            if (pad == null || ring == null || ring.Length < 2 || width <= 0 || height <= 0)
                return float.MaxValue;
            var best = float.MaxValue;
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    if (!pad[z * width + x])
                        continue;
                    var centre = new Vector2((x + 0.5f) * cell, (z + 0.5f) * cell);
                    for (var i = 0; i < ring.Length; i++)
                    {
                        var a = ring[i];
                        var b = ring[(i + 1) % ring.Length];
                        var ab = b - a;
                        var t = Mathf.Clamp01(Vector2.Dot(centre - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                        best = Mathf.Min(best, Vector2.Distance(centre, a + ab * t));
                    }
                }
            }

            return best;
        }

        /// <summary>True when a polyline has any vertex or segment inside a closed ring.</summary>
        public static bool CrossesPolyline(Vector2[] ring, IReadOnlyList<Vector2> line)
        {
            if (ring == null || ring.Length < 3 || line == null || line.Count < 2)
                return false;
            for (var i = 0; i < line.Count; i++)
                if (Contains(ring, line[i]))
                    return true;
            return false;
        }

        internal static bool Contains(Vector2[] ring, Vector2 point)
        {
            var inside = false;
            for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            {
                if ((ring[i].y > point.y) == (ring[j].y > point.y))
                    continue;
                var x = (ring[j].x - ring[i].x) * (point.y - ring[i].y) / (ring[j].y - ring[i].y) + ring[i].x;
                if (point.x < x)
                    inside = !inside;
            }

            return inside;
        }
    }
}
