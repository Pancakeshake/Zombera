// Seeded lane-graph case generator. Every case carries its seed, family and exact coordinates so a
// failure can be reproduced by reading the assertion message. Families deliberately mix the shapes the
// brief calls out: jittered grids, T/4-way/5-way junctions, dead ends, near-touching endpoints that
// straddle weld-hash cell edges, duplicates, degenerate polylines, short segments, switchbacks, mixed
// road classes, shuffled order and greedy weld chains.

using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;
using Zombera.World.Roads;

namespace Zombera.OfflineTests
{
    internal static class LaneGraphGenerator
    {
        public const int BaseSeed = 20260101;
        public const int FamilyCount = 13;
        public const int PerFamily = 40;

        private static readonly string[] Families =
        {
            "grid", "t-junction", "four-way", "five-star", "dead-ends", "near-touch",
            "duplicates", "degenerate", "short-segments", "switchbacks", "mixed-classes",
            "random-soup", "weld-chain"
        };

        public static List<LaneCase> GenerateAll()
        {
            var cases = new List<LaneCase>(FamilyCount * PerFamily);
            for (var i = 0; i < FamilyCount * PerFamily; i++)
            {
                var family = Families[i % FamilyCount];
                var seed = BaseSeed + i * 7;
                cases.Add(Generate(family, seed));
            }

            return cases;
        }

        public static LaneCase Generate(string family, int seed)
        {
            var rng = new Random(seed);
            var settings = Fixtures.Settings();
            List<RoadPolyline> roads;
            switch (family)
            {
                case "grid": roads = Grid(rng); break;
                case "t-junction": roads = Star(rng, 3); break;
                case "four-way": roads = Star(rng, 4); break;
                case "five-star": roads = Star(rng, 5); break;
                case "dead-ends": roads = DeadEnds(rng, seed); break;
                case "near-touch": roads = NearTouch(rng); break;
                case "duplicates": roads = Duplicates(rng); break;
                case "degenerate": roads = Degenerate(rng); break;
                case "short-segments": roads = ShortSegments(rng); break;
                case "switchbacks": roads = Switchbacks(rng); break;
                case "mixed-classes": roads = MixedClasses(rng, seed); break;
                case "weld-chain": roads = WeldChain(rng); break;
                default: roads = RandomSoup(rng, seed); break;
            }

            Shuffle(rng, roads);
            return new LaneCase
            {
                Seed = seed,
                Family = family,
                Roads = roads,
                Settings = settings,
                // Random soup roads routinely double back / cross themselves, where "left of the
                // centreline" has no single answer; handedness is covered by every other family.
                CheckHandedness = family != "random-soup"
            };
        }

        public static LaneCase Fixed(string family, int seed, List<RoadPolyline> roads)
        {
            return new LaneCase
            {
                Seed = seed,
                Family = family,
                Roads = roads,
                Settings = Fixtures.Settings()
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

        private static RoadClass RandomClass(Random rng)
        {
            return (rng.Next(3)) switch
            {
                0 => RoadClass.Highway,
                1 => RoadClass.Arterial,
                _ => RoadClass.Local
            };
        }

        private static float Jitter(Random rng, float amount)
        {
            return (float)((rng.NextDouble() * 2.0 - 1.0) * amount);
        }

        private static List<RoadPolyline> Grid(Random rng)
        {
            var cols = rng.Next(2, 5);
            var rows = rng.Next(2, 5);
            var spacing = 18f + rng.Next(0, 15);
            var jitter = 0.4f;
            var nodes = new Vector2[cols, rows];
            for (var c = 0; c < cols; c++)
            {
                for (var r = 0; r < rows; r++)
                {
                    nodes[c, r] = new Vector2(
                        c * spacing + Jitter(rng, jitter),
                        r * spacing + Jitter(rng, jitter));
                }
            }

            var roads = new List<RoadPolyline>();
            var id = 0;
            var width = 6f + rng.Next(0, 7);
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < cols - 1; c++)
                {
                    if (rng.NextDouble() < 0.06) continue;
                    roads.Add(Fixtures.Road(id++, RandomClass(rng), width, nodes[c, r], nodes[c + 1, r]));
                }
            }

            for (var c = 0; c < cols; c++)
            {
                for (var r = 0; r < rows - 1; r++)
                {
                    if (rng.NextDouble() < 0.06) continue;
                    roads.Add(Fixtures.Road(id++, RandomClass(rng), width, nodes[c, r], nodes[c, r + 1]));
                }
            }

            return roads;
        }

        private static List<RoadPolyline> Star(Random rng, int arms)
        {
            var roads = new List<RoadPolyline>();
            var startAngle = rng.NextDouble() * Math.PI * 2.0;
            var bend = 0.25f;
            for (var i = 0; i < arms; i++)
            {
                var angle = startAngle + i * Mathf.PI * 2f / arms + Jitter(rng, 0.08f);
                var length = 18f + (float)rng.NextDouble() * 28f;
                var dir = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
                var centre = new Vector2(Jitter(rng, 0.1f), Jitter(rng, 0.1f));
                var mid = centre + dir * (length * 0.5f);
                mid += new Vector2(-dir.y, dir.x) * Jitter(rng, bend * length * 0.15f);
                var end = centre + dir * length;
                roads.Add(Fixtures.Road(i, RandomClass(rng), 6f + rng.Next(0, 7), centre, mid, end));
            }

            return roads;
        }

        private static List<RoadPolyline> DeadEnds(Random rng, int seed)
        {
            var count = 1 + rng.Next(0, 4);
            var roads = new List<RoadPolyline>();
            for (var i = 0; i < count; i++)
            {
                var origin = new Vector2(seed % 97 + i * 60f, i * 37f - 70f);
                var points = new List<Vector2> { origin };
                var cursor = origin;
                var dir = new Vector2(1f, 0f);
                var steps = 1 + rng.Next(0, 3);
                for (var s = 0; s < steps; s++)
                {
                    var turn = Jitter(rng, 0.9f);
                    dir = new Vector2(
                        dir.x * (float)Math.Cos(turn) - dir.y * (float)Math.Sin(turn),
                        dir.x * (float)Math.Sin(turn) + dir.y * (float)Math.Cos(turn));
                    cursor += dir * (10f + (float)rng.NextDouble() * 30f);
                    points.Add(cursor);
                }

                if (rng.NextDouble() < 0.2) points.Add(points[0]);
                roads.Add(Fixtures.Road(i, RandomClass(rng), 6f, points.ToArray()));
            }

            return roads;
        }

        private static List<RoadPolyline> NearTouch(Random rng)
        {
            var roads = new List<RoadPolyline>();
            var pairs = 1 + rng.Next(0, 3);
            var id = 0;
            for (var i = 0; i < pairs; i++)
            {
                var cell = rng.Next(-5, 6);
                var gap = 0.1f + (float)rng.NextDouble() * 1.3f;
                var boundary = cell * 1.5f;
                var x0 = boundary - gap * 0.5f;
                var x1 = boundary + gap * 0.5f;
                var z = i * 40f;
                var perp = Jitter(rng, 0.2f);
                roads.Add(Fixtures.Road(id++, RandomClass(rng), 6f,
                    new Vector2(-40f, z), new Vector2(x0, z + perp)));
                roads.Add(Fixtures.Road(id++, RandomClass(rng), 6f,
                    new Vector2(x1, z + perp), new Vector2(40f, z + perp * 2f)));
            }

            return roads;
        }

        private static List<RoadPolyline> Duplicates(Random rng)
        {
            var length = 10f + (float)rng.NextDouble() * 30f;
            var a = new Vector2(0f, 0f);
            var b = new Vector2(length, 0f);
            var roads = new List<RoadPolyline>
            {
                Fixtures.Road(0, RandomClass(rng), 6f, a, b),
                Fixtures.Road(1, RandomClass(rng), 6f, a, b)
            };

            if (rng.Next(2) == 0)
            {
                roads.Add(Fixtures.Road(2, RandomClass(rng), 6f,
                    new Vector2(length * 0.5f, -20f), new Vector2(length * 0.5f, 20f)));
            }

            if (rng.Next(3) == 0)
            {
                roads.Add(Fixtures.Road(3, RandomClass(rng), 6f, b, a));
            }

            return roads;
        }

        private static List<RoadPolyline> Degenerate(Random rng)
        {
            var roads = new List<RoadPolyline>
            {
                Fixtures.Road(0, RoadClass.Local, 6f, new Vector2(0f, 0f), new Vector2(0f, 20f))
            };

            switch (rng.Next(4))
            {
                case 0:
                    roads.Add(new RoadPolyline
                    {
                        id = 1,
                        roadClass = RoadClass.Local,
                        widthMeters = 6f,
                        pointsXZ = new List<Vector2>()
                    });
                    break;
                case 1:
                    roads.Add(Fixtures.Road(1, RoadClass.Local, 6f, new Vector2(3f, 3f)));
                    break;
                case 2:
                    roads.Add(Fixtures.Road(1, RoadClass.Local, 6f,
                        new Vector2(5f, 5f), new Vector2(5f, 5f), new Vector2(5f, 5f)));
                    break;
                default:
                    roads.Add(null);
                    break;
            }

            return roads;
        }

        private static List<RoadPolyline> ShortSegments(Random rng)
        {
            var points = new List<Vector2>();
            var cursor = new Vector2(0f, 0f);
            var steps = rng.Next(2, 12);
            for (var i = 0; i < steps; i++)
            {
                cursor += new Vector2(0.02f + (float)rng.NextDouble() * 0.18f, Jitter(rng, 0.03f));
                points.Add(cursor);
            }

            var roads = new List<RoadPolyline>
            {
                Fixtures.Road(0, RoadClass.Local, 6f, points.ToArray()),
                Fixtures.Road(1, RoadClass.Local, 6f, new Vector2(20f, 0f), new Vector2(20f, 20f))
            };
            return roads;
        }

        private static List<RoadPolyline> Switchbacks(Random rng)
        {
            var turn = 20f + (float)rng.NextDouble() * 50f;
            var rad = turn * Mathf.Deg2Rad;
            var a = new Vector2(0f, 0f);
            var b = new Vector2(30f, 0f);
            var dir = new Vector2((float)Math.Cos(rad), (float)Math.Sin(rad));
            var c = b + dir * 25f;
            var d = c + new Vector2(-dir.y, dir.x) * 20f;
            var roads = new List<RoadPolyline>
            {
                Fixtures.Road(0, RoadClass.Local, 6f, a, b, c, d),
                Fixtures.Road(1, RoadClass.Local, 6f, new Vector2(0f, 40f), new Vector2(40f, 40f))
            };
            return roads;
        }

        private static List<RoadPolyline> MixedClasses(Random rng, int seed)
        {
            var roads = new List<RoadPolyline>();
            var count = 3 + rng.Next(0, 4);
            var nodes = new List<Vector2>();
            for (var i = 0; i < count; i++)
            {
                var angle = rng.NextDouble() * Math.PI * 2.0;
                var radius = 10f + (float)rng.NextDouble() * 50f;
                var end = new Vector2((float)Math.Cos(angle) * radius, (float)Math.Sin(angle) * radius);
                var start = nodes.Count > 0 && rng.Next(2) == 0
                    ? nodes[rng.Next(nodes.Count)]
                    : new Vector2(Jitter(rng, 40f) + seed % 11, Jitter(rng, 40f));
                nodes.Add(start);
                var widths = new[] { 2f, 3f, 4f, 5f, 6f, 7f, 9f, 12f, 16f };
                var width = widths[rng.Next(widths.Length)];
                roads.Add(Fixtures.Road(i, RandomClass(rng), width, start, end));
            }

            return roads;
        }

        private static List<RoadPolyline> RandomSoup(Random rng, int seed)
        {
            var roads = new List<RoadPolyline>();
            var count = 2 + rng.Next(0, 6);
            for (var i = 0; i < count; i++)
            {
                var points = new List<Vector2>();
                var cursor = new Vector2(Jitter(rng, 60f), Jitter(rng, 60f));
                points.Add(cursor);
                var steps = 1 + rng.Next(0, 4);
                for (var s = 0; s < steps; s++)
                {
                    cursor += new Vector2(Jitter(rng, 30f), Jitter(rng, 30f));
                    points.Add(cursor);
                }

                if (i > 0 && rng.Next(3) != 0) points[0] = new Vector2(Jitter(rng, 3f), Jitter(rng, 3f));
                roads.Add(Fixtures.Road(i, RandomClass(rng), 4f + rng.Next(0, 10), points.ToArray()));
            }

            return roads;
        }

        private static List<RoadPolyline> WeldChain(Random rng)
        {
            // Three endpoints 1.4 m apart inside a 1.5 m weld radius: a greedy single-pass welder's node
            // count depends on insertion order (0,1.4,2.8 chains differently from 1.4,0,2.8).
            var baseX = 1.5f * rng.Next(-3, 4);
            return new List<RoadPolyline>
            {
                Fixtures.Road(0, RoadClass.Local, 6f, new Vector2(baseX, 0f), new Vector2(70f, 0f)),
                Fixtures.Road(1, RoadClass.Local, 6f, new Vector2(baseX + 1.4f, 0f), new Vector2(70f, 30f)),
                Fixtures.Road(2, RoadClass.Local, 6f, new Vector2(baseX + 2.8f, 0f), new Vector2(70f, -30f))
            };
        }
    }
}
