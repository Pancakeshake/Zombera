// HydrologySolver partial: valley-floor meanders for routed mountain rivers.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class HydrologySolver
    {
        /// <summary>
        ///     Adds valley-floor meanders to an already routed mountain river. The bend is applied to the final
        ///     polyline (not the guide), so the router cannot straighten it away; it is refused on a pad, on a
        ///     bank more than about a metre high, and through the steep headwater reach.
        /// </summary>
        internal static void MeanderRoutedInsideValley(
            RiverPolyline river, LandformField field, bool[] protectedPads, bool[] riverAllowed,
            HydrologyProfile profile)
        {
            var points = river.PointsXZ;
            if (points == null || points.Length < 20)
                return;
            var total = MeasureRiver(river);
            if (total < 1200f)
                return;

            var result = new List<Vector2>(points.Length);
            var phase = (float)(river.StableId % 6283UL) * 0.001f;
            var distance = 0f;
            var allowRetry = total >= 3000f && Sinuosity(points) < 1.1f;
            result.Add(points[0]);
            for (var i = 1; i < points.Length - 1; i++)
            {
                distance += Vector2.Distance(points[i - 1], points[i]);
                var t = i / (float)(points.Length - 1);
                var envelope = t < 0.3f
                    ? Mathf.Clamp01(t / 0.3f)
                    : t > 0.9f ? Mathf.Clamp01((1f - t) / 0.1f) : 1f;
                var tangent = points[Mathf.Min(points.Length - 1, i + 1)] - points[Mathf.Max(0, i - 1)];
                if (tangent.sqrMagnitude < 0.0001f)
                {
                    result.Add(points[i]);
                    continue;
                }

                var slope = LocalSlope(field, points, i);
                var gentle = Mathf.Clamp01(1f - slope / 0.15f);
                var amplitude = Mathf.Lerp(30f, 60f, gentle) * envelope;
                var wave = Mathf.Sin(2f * Mathf.PI * distance / 405f + phase);
                wave *= 0.75f + 0.25f * Mathf.Sin(distance * 0.0013f + phase * 2f);
                var normal = new Vector2(-tangent.y, tangent.x).normalized;
                // A bend into the uphill bank lifts the fitted surface and fails W1's 0.50 m uphill carve
                // tolerance; try the other side, which drops away from the water and keeps the bend.
                var baseHeight = GroundAt(field, points[i]);
                // A bend inside a river town may only dip a little: the pad write does not raise the
                // far bank, so a deep in-town meander leaves the water above its own bank.
                var maxDrop = IsPadPoint(field, riverAllowed, points[i]) ? 1.9f : 3f;
                var accepted = false;
                var candidate = points[i];
                for (var attempt = 0; attempt < (allowRetry ? 2 : 1) && !accepted; attempt++)
                {
                    var scale = attempt == 0 ? 1f : 0.5f;
                    var offset = normal * (amplitude * wave * scale);
                    for (var side = 1; side >= -1 && !accepted; side -= 2)
                    {
                        var point = points[i] + offset * side;
                        if (IsPadPoint(field, protectedPads, point) ||
                            !TryGround(field, point, out var height) ||
                            height <= profile.SeaLevelWorldY + 0.5f ||
                            height - baseHeight > 0.5f ||
                            baseHeight - height > maxDrop)
                            continue;
                        candidate = point;
                        accepted = true;
                    }
                }

                result.Add(accepted ? candidate : points[i]);
            }

            result.Add(points[points.Length - 1]);
            river.PointsXZ = result.ToArray();
        }

        private static float Sinuosity(IReadOnlyList<Vector2> points)
        {
            var length = 0f;
            for (var i = 1; i < points.Count; i++)
                length += Vector2.Distance(points[i - 1], points[i]);
            var straight = Vector2.Distance(points[0], points[^1]);
            return straight > 1e-6f ? length / straight : 0f;
        }

        private static float LocalSlope(LandformField field, IReadOnlyList<Vector2> points, int index)
        {
            var from = Mathf.Max(0, index - 4);
            var to = Mathf.Min(points.Count - 1, index + 4);
            var span = 0f;
            for (var i = from + 1; i <= to; i++)
                span += Vector2.Distance(points[i - 1], points[i]);
            if (span <= 0.01f)
                return 0f;
            return Mathf.Abs(GroundAt(field, points[to]) - GroundAt(field, points[from])) / span;
        }

        private static float GroundAt(LandformField field, Vector2 point)
        {
            var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
                return 0f;
            return field.WorldHeights[z * field.Width + x];
        }

        private static bool TryGround(LandformField field, Vector2 point, out float height)
        {
            var x = Mathf.FloorToInt((point.x - field.OriginXZ.x) / field.CellSize);
            var z = Mathf.FloorToInt((point.y - field.OriginXZ.y) / field.CellSize);
            if (x < 0 || z < 0 || x >= field.Width || z >= field.Height)
            {
                height = 0f;
                return false;
            }

            height = field.WorldHeights[z * field.Width + x];
            return true;
        }
    }
}
