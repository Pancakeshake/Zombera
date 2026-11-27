using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.Roads
{
    public static partial class HillsideDistrictPlanner
    {
        private static bool RouteClear(LandformField field, InlandWaterFootprintPlan water, float seaLevel,
            District district, Plan plan, List<Vector2> proposed, Vector2 anchor)
        {
            for (var i = 1; i < proposed.Count; i++)
            {
                if (!DryLine(proposed[i - 1], proposed[i], water, field, seaLevel))
                    return false;
                if (SegmentHitsDistrict(district, plan, proposed[i - 1], proposed[i], anchor))
                    return false;
            }

            return !RouteCrosses(proposed);
        }

        /// <summary>A curved bench can fan consecutive parcels over each other; the later one goes.</summary>
        private static bool LotsOverlap(List<CityGroundLot> lots, Vector2[] corners)
        {
            for (var l = 0; l < lots.Count; l++)
            {
                var outline = lots[l].Outline;
                if (outline == null || outline.Length < 3)
                    continue;
                var other = new Vector2[outline.Length];
                for (var i = 0; i < outline.Length; i++)
                    other[i] = new Vector2(outline[i][0], outline[i][1]);
                if (OverlapArea(corners, other) > 1f)
                    return true;
            }

            return false;
        }

        private static float OverlapArea(Vector2[] a, Vector2[] b)
        {
            var subject = new List<Vector2>(a);
            var sign = SignedArea(b) < 0f ? -1f : 1f;
            for (var i = 0; i < b.Length && subject.Count > 0; i++)
            {
                var c = b[i];
                var d = b[(i + 1) % b.Length];
                var input = subject;
                subject = new List<Vector2>(input.Count + 1);
                for (var p = 0; p < input.Count; p++)
                {
                    var from = input[p];
                    var to = input[(p + 1) % input.Count];
                    var fromInside = sign * Side(c, d, from) >= 0f;
                    var toInside = sign * Side(c, d, to) >= 0f;
                    if (fromInside)
                        subject.Add(from);
                    if (fromInside == toInside)
                        continue;
                    var delta = to - from;
                    var edge = d - c;
                    var den = delta.x * edge.y - delta.y * edge.x;
                    if (Mathf.Abs(den) < 1e-6f)
                        continue;
                    var t = ((c.x - from.x) * edge.y - (c.y - from.y) * edge.x) / den;
                    subject.Add(from + delta * t);
                }
            }

            return subject.Count < 3 ? 0f : Mathf.Abs(SignedArea(subject.ToArray())) * 0.5f;
        }

        private static float SignedArea(Vector2[] points)
        {
            var sum = 0f;
            for (var i = 0; i < points.Length; i++)
            {
                var next = points[(i + 1) % points.Length];
                sum += points[i].x * next.y - next.x * points[i].y;
            }

            return sum;
        }

        private static float Side(Vector2 a, Vector2 b, Vector2 point) =>
            (b.x - a.x) * (point.y - a.y) - (b.y - a.y) * (point.x - a.x);
    }
}
