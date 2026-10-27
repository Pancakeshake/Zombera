// Synthetic city generator for the lane-graph perf run.
//
// The real city (PLAN.md ground truth) is 335 road polylines that the old builder turned into
// 335 segments / 242 nodes / 216 junctions / 26 dead ends / max degree 3. This generator reproduces
// that shape without any Unity scene: a jittered square street lattice whose block edges are road
// polylines with jittered interior points, endpoints shared by 2-4 roads exactly as a welded street
// corner. Scale 1 = 335 roads, scale 2 = 670, scale 4 = 1340; the lattice grows so the edge
// occupancy (and therefore junction density) stays roughly constant.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;
using Random = System.Random;

namespace Zombera.OfflinePerf
{
    internal sealed class SyntheticCity
    {
        public int Scale;
        public int Roads;
        public int GridSize;
        public float ExtentMeters;
        public float BlockMeters;
        public List<RoadPolyline> Polylines;
    }

    internal static class CityGenerator
    {
        public const int BaseRoadCount = 335;
        private const float BlockMeters = 45f;

        public static SyntheticCity Generate(int scale, int seed)
        {
            if (scale < 1) throw new ArgumentOutOfRangeException(nameof(scale));
            var roadCount = BaseRoadCount * scale;
            var rng = new Random(seed);

            // ~72% lattice occupancy at every scale keeps average degree (and junction density) steady.
            var grid = 4;
            while (2 * grid * (grid - 1) < roadCount * 1.3) grid++;

            var nodes = new Vector2[grid * grid];
            for (var row = 0; row < grid; row++)
            {
                for (var col = 0; col < grid; col++)
                {
                    var jitterX = ((float)rng.NextDouble() * 2f - 1f) * BlockMeters * 0.16f;
                    var jitterZ = ((float)rng.NextDouble() * 2f - 1f) * BlockMeters * 0.16f;
                    nodes[row * grid + col] = new Vector2(col * BlockMeters + jitterX, row * BlockMeters + jitterZ);
                }
            }

            var edges = new List<(int A, int B)>(2 * grid * (grid - 1));
            for (var row = 0; row < grid; row++)
            {
                for (var col = 0; col < grid - 1; col++)
                {
                    edges.Add((row * grid + col, row * grid + col + 1));
                }
            }

            for (var col = 0; col < grid; col++)
            {
                for (var row = 0; row < grid - 1; row++)
                {
                    edges.Add((row * grid + col, (row + 1) * grid + col));
                }
            }

            Shuffle(rng, edges);
            var polylines = new List<RoadPolyline>(roadCount);
            for (var i = 0; i < roadCount; i++)
            {
                var (a, b) = edges[i];
                polylines.Add(BuildRoad(nodes[a], nodes[b], i, rng));
            }

            return new SyntheticCity
            {
                Scale = scale,
                Roads = roadCount,
                GridSize = grid,
                ExtentMeters = (grid - 1) * BlockMeters,
                BlockMeters = BlockMeters,
                Polylines = polylines
            };
        }

        private static RoadPolyline BuildRoad(Vector2 start, Vector2 end, int id, Random rng)
        {
            var direction = end - start;
            var perpendicular = new Vector2(-direction.y, direction.x).normalized;
            var interior = 2 + rng.Next(2); // 2-3 interior points: exercises the miter-offset path
            var points = new List<Vector2>(interior + 2) { start };
            for (var i = 1; i <= interior; i++)
            {
                var t = i / (float)(interior + 1);
                var bend = ((float)rng.NextDouble() * 2f - 1f) * 2f;
                points.Add(Vector2.Lerp(start, end, t) + perpendicular * bend);
            }

            points.Add(end);

            var roll = rng.Next(10);
            var roadClass = roll < 7 ? RoadClass.Local : roll < 9 ? RoadClass.Arterial : RoadClass.Highway;
            var width = roadClass switch
            {
                RoadClass.Highway => 14f,
                RoadClass.Arterial => 10f,
                _ => 6f
            };

            return new RoadPolyline
            {
                id = id,
                roadClass = roadClass,
                widthMeters = width,
                pointsXZ = points
            };
        }

        private static void Shuffle<T>(Random rng, IList<T> items)
        {
            for (var i = items.Count - 1; i > 0; i--)
            {
                var j = rng.Next(i + 1);
                (items[i], items[j]) = (items[j], items[i]);
            }
        }
    }
}
