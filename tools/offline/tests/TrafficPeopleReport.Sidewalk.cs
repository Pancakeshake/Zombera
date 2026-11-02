// False-stop sampling for the traffic-people report: offset sidewalk centrelines and walkers.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace Zombera.OfflineTests
{
    public sealed partial class TrafficPeopleReport
    {
        private static void AppendFalseStops(StringBuilder sb, IReadOnlyList<RoadPolyline> roads,
            TrafficLaneGraph graph)
        {
            sb.AppendLine("## False stops: real sidewalk walkers for 180 s");
            sb.AppendLine();
            // The crowd assembly is not linked into this harness (its shims only expose a centreline
            // stub), so the real SidewalkGraphBuilder cannot run here. Use the same offset math it calls
            // (RoadMeshBuilder.OffsetPolyline) to sample the sidewalk centrelines the builder would make.
            var sidewalk = BuildSidewalkPolylines(roads, 2.5f);
            if (sidewalk.Count == 0)
            {
                sb.AppendLine("No sidewalk paths could be sampled offline; false stops not measured.");
                sb.AppendLine();
                return;
            }

            var samples = SampleSidewalkWalkers(sidewalk, 24, 180f);
            sb.Append("SidewalkGraphBuilder cannot run in this harness (the crowd assembly is shimmed " +
                      "to a centreline stub), so these are sampled offset sidewalk centrelines: paths=")
                .Append(sidewalk.Count).Append(", 24 walkers at 1.2-1.5 m/s for 180 s, ").Append(samples.Count)
                .AppendLine(" samples. A hit at a lane corridor further than 15 m from any graph node is " +
                            "counted as a sidewalk-only (false) stop; near a node it is a junction crossing.");
            sb.AppendLine();
            sb.AppendLine("| half width m | corridor hits | at a junction crossing | only on sidewalk | " +
                          "false-stop rate |");
            sb.AppendLine("|---|---:|---:|---:|---:|");
            foreach (var halfWidth in new[] { 1.5f, 2f })
            {
                var hits = 0;
                var crossing = 0;
                for (var s = 0; s < samples.Count; s++)
                {
                    var sample = samples[s];
                    if (!IsNearAnyLane(graph, sample, halfWidth)) continue;
                    hits++;
                    if (NearNode(graph, sample, 15f)) crossing++;
                }

                var falseStops = hits - crossing;
                var rate = samples.Count == 0 ? 0.0 : (double)falseStops / samples.Count;
                sb.Append("| ").Append(F(halfWidth)).Append(" | ").Append(hits).Append(" | ")
                    .Append(crossing).Append(" | ").Append(falseStops).Append(" | ").Append(Pct(rate))
                    .AppendLine(" |");
            }

            sb.AppendLine();
            sb.AppendLine("| corridor m | class | mean speed m/s (off -> on) | joins/min (off -> on) |");
            sb.AppendLine("|---|---|---|---:|");
            var off = MeasureCityRun(roads, graph, 0f, out _);
            var on = MeasureCityRun(roads, graph, 1.5f, out var perClass);
            for (var c = 0; c < ClassSpeeds.Length; c++)
            {
                sb.Append("| 1.5 | ").Append(ClassNames[c]).Append(" | ").Append(F(off.ClassSpeed(c)))
                    .Append(" -> ").Append(F(perClass.Length > c ? perClass[c] : 0f)).Append(" | ")
                    .Append(F(off.JoinsPerMinute)).Append(" -> ").Append(F(on.JoinsPerMinute))
                    .AppendLine(" |");
            }

            sb.AppendLine();
            sb.AppendLine("Chosen half width: 1.5 m. A 6 m road puts its sidewalk centre 4.25 m from the " +
                          "lane centreline, so 2.0 m still excludes it; 1.5 m leaves a car-width margin " +
                          "between a person standing on the kerb and the corridor. The offset path means " +
                          "civilians only reach a lane corridor while crossing a corner link, which is why " +
                          "the target is about no sidewalk-only stops.");
            sb.AppendLine();
        }

        /// <summary>Section the turn report reuses: chosen turning settings with the people search on.</summary>
        private static List<Vector2[]> BuildSidewalkPolylines(IReadOnlyList<RoadPolyline> roads,
            float sidewalkWidthMeters)
        {
            var paths = new List<Vector2[]>(roads.Count * 2);
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                var offset = Mathf.Max(0f, road.widthMeters) * 0.5f + sidewalkWidthMeters * 0.5f;
                if (offset < 0.1f) continue;
                paths.Add(RoadMeshBuilder.OffsetPolyline(road.pointsXZ, offset).ToArray());
                paths.Add(RoadMeshBuilder.OffsetPolyline(road.pointsXZ, -offset).ToArray());
            }

            return paths;
        }

        private static List<Vector3> SampleSidewalkWalkers(List<Vector2[]> paths, int count, float seconds)
        {
            var samples = new List<Vector3>(count * 400);
            var rng = new System.Random(Seed);
            var pathIndex = new int[count];
            var distance = new float[count];
            var direction = new int[count];
            var speed = new float[count];
            var lengths = new float[paths.Count];
            for (var p = 0; p < paths.Count; p++) lengths[p] = PathLength(paths[p]);
            for (var i = 0; i < count; i++)
            {
                pathIndex[i] = rng.Next(paths.Count);
                distance[i] = (float)rng.NextDouble() * lengths[pathIndex[i]];
                direction[i] = rng.Next(2) == 0 ? 1 : -1;
                speed[i] = 1.2f + (float)rng.NextDouble() * 0.3f;
            }

            var ticks = Mathf.RoundToInt(seconds / Dt);
            for (var tick = 0; tick < ticks; tick++)
            {
                for (var i = 0; i < count; i++)
                {
                    var path = paths[pathIndex[i]];
                    var length = lengths[pathIndex[i]];
                    distance[i] += speed[i] * Dt * direction[i];
                    if (distance[i] > length)
                    {
                        distance[i] = Mathf.Max(0f, 2f * length - distance[i]);
                        direction[i] = -1;
                    }
                    else if (distance[i] < 0f)
                    {
                        distance[i] = Mathf.Min(length, -distance[i]);
                        direction[i] = 1;
                    }

                    if (tick % 15 != 0) continue;
                    var point = PointAlong(path, length, distance[i]);
                    samples.Add(new Vector3(point.x, 0f, point.y));
                }
            }

            return samples;
        }

        private static float PathLength(Vector2[] path)
        {
            var length = 0f;
            for (var i = 0; i + 1 < path.Length; i++) length += Vector2.Distance(path[i], path[i + 1]);
            return length;
        }

        private static Vector2 PointAlong(Vector2[] path, float length, float distance)
        {
            var travelled = 0f;
            for (var i = 0; i + 1 < path.Length; i++)
            {
                var segment = Vector2.Distance(path[i], path[i + 1]);
                if (segment <= 0.0001f) continue;
                if (travelled + segment >= distance)
                    return Vector2.Lerp(path[i], path[i + 1], (distance - travelled) / segment);
                travelled += segment;
            }

            return path[path.Length - 1];
        }

        private static bool NearNode(TrafficLaneGraph graph, Vector3 position, float radius)
        {
            var radiusSquared = radius * radius;
            for (var i = 0; i < graph.NodeCount; i++)
            {
                var node = graph.Nodes[i].Position;
                var dx = node.x - position.x;
                var dz = node.z - position.z;
                if (dx * dx + dz * dz <= radiusSquared) return true;
            }

            return false;
        }

        private static bool IsNearAnyLane(TrafficLaneGraph graph, Vector3 position, float halfWidth)
        {
            var halfSq = halfWidth * halfWidth;
            for (var i = 0; i < graph.LaneCount; i++)
            {
                var lane = graph.Lanes[i];
                for (var s = 0; s + 1 < lane.Points.Length; s++)
                {
                    if (DistancePointSegmentSquared(position, lane.Points[s], lane.Points[s + 1]) <= halfSq)
                        return true;
                }
            }

            return false;
        }

        private static float DistancePointSegmentSquared(Vector3 point, Vector3 a, Vector3 b)
        {
            var abX = b.x - a.x;
            var abZ = b.z - a.z;
            var apX = point.x - a.x;
            var apZ = point.z - a.z;
            var lengthSquared = abX * abX + abZ * abZ;
            var t = lengthSquared > 0.000001f ? Mathf.Clamp01((apX * abX + apZ * abZ) / lengthSquared) : 0f;
            var dx = apX - abX * t;
            var dz = apZ - abZ * t;
            return dx * dx + dz * dz;
        }

        // ------------------------------------------------------------------ data

    }
}

