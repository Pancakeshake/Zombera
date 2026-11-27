using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    public static partial class CountrysidePlanner
    {
        private const float RoadFenceStepMeters = 10f;
        private const float RoadFenceVergeMeters = 3f;
        private const float RoadFenceMinRunMeters = 30f;
        private const float RoadFenceSimplifyMeters = 2f;

        private static void BuildRoadFences(Context context)
        {
            if (context.Roads.Count == 0)
                return;
            var trace = new BoundaryTrace(context);
            var run = new List<Vector2>();
            for (var r = 0; r < context.Roads.Count; r++)
            {
                var road = context.Roads[r];
                if (road == null || road.Points == null || road.Points.Length < 2)
                    continue;
                var halfWidth = Mathf.Max(0f, road.WidthMeters) * 0.5f;
                for (var side = -1; side <= 1; side += 2)
                {
                    run.Clear();
                    var runLength = 0f;
                    var lastDirection = Vector2.zero;
                    for (var i = 0; i < road.Points.Length - 1; i++)
                    {
                        var a = road.Points[i];
                        var b = road.Points[i + 1];
                        var delta = b - a;
                        var length = delta.magnitude;
                        if (length < 0.01f)
                            continue;
                        var direction = delta / length;
                        lastDirection = direction;
                        var n = Mathf.Max(1, Mathf.CeilToInt(length / RoadFenceStepMeters));
                        for (var k = 0; k < n; k++)
                            AppendRoadFenceSample(context, trace, run, ref runLength,
                                a + delta * ((float)k / n), direction, side, halfWidth);
                    }

                    if (lastDirection.sqrMagnitude > 0f)
                        AppendRoadFenceSample(context, trace, run, ref runLength,
                            road.Points[road.Points.Length - 1], lastDirection, side, halfWidth);
                    FlushRoadFenceRun(context, trace, run, runLength);
                }
            }
        }

        private static void AppendRoadFenceSample(Context context, BoundaryTrace trace, List<Vector2> run,
            ref float runLength, Vector2 p, Vector2 direction, int side, float halfWidth)
        {
            var normal = Perp(direction) * side;
            var fence = p + normal * (halfWidth + RoadFenceVergeMeters);
            var reach = halfWidth + RoadFenceVergeMeters;
            // A road can fill two raster cells across, so look one and two cells out for the field.
            var fenced = (FieldAt(context, p + normal * (reach + 0.75f * context.Cell)) ||
                          FieldAt(context, p + normal * (reach + 1.5f * context.Cell))) &&
                         ClearsRoads(context, fence, RoadFenceVergeMeters - 0.5f);
            if (!fenced)
            {
                FlushRoadFenceRun(context, trace, run, runLength);
                runLength = 0f;
                return;
            }

            if (run.Count > 0)
                runLength += Vector2.Distance(run[run.Count - 1], fence);
            run.Add(fence);
        }

        private static bool FieldAt(Context context, Vector2 point)
        {
            var cell = CellAt(context, point);
            return cell >= 0 && context.FieldOf[cell] >= 0;
        }

        private static void FlushRoadFenceRun(Context context, BoundaryTrace trace, List<Vector2> run,
            float runLength)
        {
            if (run.Count >= 2 && runLength >= RoadFenceMinRunMeters)
            {
                SimplifyRange(trace, run, 0, run.Count - 1, RoadFenceSimplifyMeters, trace.Simplified);
                for (var i = 1; i < trace.Simplified.Count; i++)
                    AddBoundary(context, RoadFence, trace.Simplified[i - 1], trace.Simplified[i]);
            }

            run.Clear();
        }
    }
}
