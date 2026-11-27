using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Horizontal curve and vertical grade measurements for a planned rail centreline.</summary>
    public static class RailGeometry
    {
        public const float MinimumCurveRadiusMeters = 400f;
        public const float MaximumGrade = 0.025f;
        // Station throats are terminal track, not open running line.
        public const float CurveRadiusEndpointTrimMeters = 500f;

        public static float MaxGrade(IReadOnlyList<Vector3> points)
        {
            var worst = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var run = Vector2.Distance(new Vector2(points[i - 1].x, points[i - 1].z),
                    new Vector2(points[i].x, points[i].z));
                if (run > 0.05f)
                    worst = Mathf.Max(worst, Mathf.Abs(points[i].y - points[i - 1].y) / run);
            }
            return worst;
        }

        public static float MinCurveRadius(IReadOnlyList<Vector3> points, float trimMeters = 0f)
        {
            var xz = new Vector2[points.Count];
            for (var i = 0; i < points.Count; i++)
                xz[i] = new Vector2(points[i].x, points[i].z);
            return MinCurveRadius(xz, trimMeters);
        }

        public static float MinCurveRadius(IReadOnlyList<Vector2> points, float trimMeters = 0f)
        {
            if (points.Count < 3)
                return float.PositiveInfinity;
            var spacing = 0f;
            for (var i = 1; i < points.Count; i++)
                spacing += Vector2.Distance(points[i - 1], points[i]);
            spacing /= Mathf.Max(1, points.Count - 1);
            var stride = Mathf.Max(1, Mathf.RoundToInt(20f / Mathf.Max(1f, spacing)));
            var skip = trimMeters <= 0f ? 0 : Mathf.CeilToInt(trimMeters / Mathf.Max(1f, spacing));
            var worst = float.PositiveInfinity;
            for (var i = stride + skip; i + stride < points.Count - skip; i += 1)
            {
                var a = points[i - stride];
                var b = points[i];
                var c = points[i + stride];
                var ab = b - a;
                var bc = c - b;
                var ac = c - a;
                var cross = Mathf.Abs(ab.x * bc.y - ab.y * bc.x);
                if (cross < 1e-7f)
                    continue;
                worst = Mathf.Min(worst, ab.magnitude * bc.magnitude * ac.magnitude / (2f * cross));
            }
            return worst;
        }

        /// <summary>Gaussian-smooth XZ with constant end padding so stations keep their exact footing.</summary>
        public static List<Vector2> SmoothXZ(IReadOnlyList<Vector2> points, float sigmaMeters, float spacingMeters)
        {
            var result = new List<Vector2>(points.Count);
            if (points.Count < 3)
            {
                for (var i = 0; i < points.Count; i++)
                    result.Add(points[i]);
                return result;
            }

            var sigma = Mathf.Max(1f, sigmaMeters / Mathf.Max(1f, spacingMeters));
            var radius = Mathf.CeilToInt(sigma * 3f);
            var weights = new float[radius * 2 + 1];
            var total = 0f;
            for (var i = -radius; i <= radius; i++)
            {
                var weight = Mathf.Exp(-0.5f * i * i / (sigma * sigma));
                weights[i + radius] = weight;
                total += weight;
            }

            for (var i = 0; i < points.Count; i++)
            {
                var x = 0f;
                var z = 0f;
                for (var k = -radius; k <= radius; k++)
                {
                    var index = Mathf.Clamp(i + k, 0, points.Count - 1);
                    var weight = weights[k + radius];
                    x += points[index].x * weight;
                    z += points[index].y * weight;
                }
                result.Add(new Vector2(x / total, z / total));
            }
            return result;
        }

        public static List<Vector2> Resample(IReadOnlyList<Vector2> points, float intervalMeters)
        {
            var result = new List<Vector2> { points[0] };
            var carry = 0f;
            for (var i = 1; i < points.Count; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                var length = Vector2.Distance(a, b);
                if (length < 0.001f)
                    continue;
                var travelled = intervalMeters - carry;
                while (travelled <= length)
                {
                    result.Add(Vector2.Lerp(a, b, travelled / length));
                    travelled += intervalMeters;
                }
                carry = length - (travelled - intervalMeters);
            }
            if ((result[^1] - points[^1]).sqrMagnitude > 0.01f)
                result.Add(points[^1]);
            return result;
        }
    }
}
