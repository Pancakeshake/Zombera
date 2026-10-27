// Seeded synthetic polyline generator for the differential test. Two corpora:
//
//  * Fair      - every road is one the OLD builder and OURS both accept (width >= 5 m so both derive
//                >= 2 lanes, total length >= 5 m so neither length gate fires, >= 2 points, non-null).
//                Any topology difference there can only come from the weld/quantise policy.
//  * Divergence - deliberately feeds the input classes where the two builders disagree by design
//                (duplicate roads, 1-lane widths, degenerate/short polylines) so those are measured
//                separately instead of being mixed into the agreement percentage.
//
// Every case carries its seed, family and exact coordinates so a disagreement is reproducible.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;
using Random = System.Random;

namespace Zombera.OfflineCrosscheck
{
    internal sealed class CrossCase
    {
        public int Id;
        public int Seed;
        public string Family;
        public bool Fair;
        public List<RoadPolyline> Roads;

        public string Describe()
        {
            return "case=" + Id + " seed=" + Seed + " family=" + Family + " " + Program.DescribeRoads(Roads);
        }
    }

    internal static class CaseGenerator
    {
        public const int BaseSeed = 20260217;

        public static readonly string[] FairFamilies =
        {
            "grid-exact", "grid-jitter", "straddle", "weld-radius", "chain", "t-junction",
            "four-way", "dead-ends", "curvy", "loops", "random-shared", "random-jitter"
        };

        public static readonly string[] DivergenceFamilies =
        {
            "duplicates", "low-width", "degenerate", "zero-length", "short-0.2"
        };

        private static readonly float[] Widths = { 5f, 6f, 7f, 9f, 10f, 12f, 14f, 16f };

        public static List<CrossCase> GenerateAll(int perFairFamily, int perDivergenceFamily)
        {
            var cases = new List<CrossCase>(FairFamilies.Length * perFairFamily +
                                            DivergenceFamilies.Length * perDivergenceFamily);
            var id = 0;
            for (var f = 0; f < FairFamilies.Length; f++)
            {
                for (var i = 0; i < perFairFamily; i++)
                {
                    var seed = BaseSeed + f * 10007 + i * 7919;
                    cases.Add(new CrossCase
                    {
                        Id = id++,
                        Seed = seed,
                        Family = FairFamilies[f],
                        Fair = true,
                        Roads = Build(FairFamilies[f], new Random(seed))
                    });
                }
            }

            for (var f = 0; f < DivergenceFamilies.Length; f++)
            {
                for (var i = 0; i < perDivergenceFamily; i++)
                {
                    var seed = BaseSeed + 500000 + f * 10007 + i * 7919;
                    cases.Add(new CrossCase
                    {
                        Id = id++,
                        Seed = seed,
                        Family = DivergenceFamilies[f],
                        Fair = false,
                        Roads = Build(DivergenceFamilies[f], new Random(seed))
                    });
                }
            }

            return cases;
        }

        private static List<RoadPolyline> Build(string family, Random rng)
        {
            switch (family)
            {
                case "grid-exact": return GridExact(rng);
                case "grid-jitter": return GridJitter(rng);
                case "straddle": return Straddle(rng);
                case "weld-radius": return WeldRadius(rng);
                case "chain": return Chain(rng);
                case "t-junction": return Star(rng, 3, 0f);
                case "four-way": return Star(rng, 4, 0f);
                case "dead-ends": return DeadEnds(rng);
                case "curvy": return Curvy(rng);
                case "loops": return Loops(rng);
                case "random-shared": return RandomShared(rng, 0f);
                case "random-jitter": return RandomShared(rng, 0.15f);
                case "duplicates": return Duplicates(rng);
                case "low-width": return LowWidth(rng);
                case "degenerate": return Degenerate(rng);
                case "zero-length": return ZeroLength(rng);
                case "short-0.2": return ShortRoad(rng);
                default: throw new ArgumentOutOfRangeException(nameof(family), family, null);
            }
        }

        // ---- helpers -------------------------------------------------------------------------

        private static RoadPolyline Road(int id, Random rng, float width, params Vector2[] points)
        {
            return new RoadPolyline
            {
                id = id,
                roadClass = (RoadClass)rng.Next(3),
                widthMeters = width,
                pointsXZ = new List<Vector2>(points)
            };
        }

        private static float W(Random rng) => Widths[rng.Next(Widths.Length)];

        private static float J(Random rng, float amount) =>
            (float)((rng.NextDouble() * 2.0 - 1.0) * amount);

        private static Vector2 V(float x, float z) => new(x, z);

        private static Vector2 Polar(Vector2 origin, float angle, float radius) =>
            new(origin.x + Mathf.Cos(angle) * radius, origin.y + Mathf.Sin(angle) * radius);

        // ---- fair families -------------------------------------------------------------------

        private static List<RoadPolyline> GridExact(Random rng)
        {
            var cols = rng.Next(2, 5);
            var rows = rng.Next(2, 5);
            var spacing = 20f + rng.Next(0, 15);
            Vector2 P(int c, int r) => V(c * spacing, r * spacing);

            var roads = new List<RoadPolyline>();
            var id = 0;
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols - 1; c++)
                if (rng.NextDouble() >= 0.1)
                    roads.Add(Road(id++, rng, W(rng), P(c, r), P(c + 1, r)));

            for (var c = 0; c < cols; c++)
            for (var r = 0; r < rows - 1; r++)
                if (rng.NextDouble() >= 0.1)
                    roads.Add(Road(id++, rng, W(rng), P(c, r), P(c, r + 1)));

            return roads;
        }

        private static List<RoadPolyline> GridJitter(Random rng)
        {
            var cols = rng.Next(2, 5);
            var rows = rng.Next(2, 5);
            var spacing = 20f + rng.Next(0, 15);
            // Control family: each road endpoint gets its own perturbation, but a 0.5 m quantise cell is
            // centred on an integer coordinate, so +/-0.2 m around a grid node always stays inside one
            // cell. Both builders must therefore keep agreeing - it proves the corpus cannot manufacture
            // a disagreement by itself. Genuine boundary straddles live in the "straddle" family.
            Vector2 P(int c, int r) => V(c * spacing + J(rng, 0.2f), r * spacing + J(rng, 0.2f));

            var roads = new List<RoadPolyline>();
            var id = 0;
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols - 1; c++)
                if (rng.NextDouble() >= 0.1)
                    roads.Add(Road(id++, rng, W(rng), P(c, r), P(c + 1, r)));

            for (var c = 0; c < cols; c++)
            for (var r = 0; r < rows - 1; r++)
                if (rng.NextDouble() >= 0.1)
                    roads.Add(Road(id++, rng, W(rng), P(c, r), P(c, r + 1)));

            return roads;
        }

        /// <summary>
        ///     Two road ends separated by 5 mm .. 0.445 m, deliberately placed either side of an old
        ///     quantise boundary (x = 0.25 + 0.5 k, because the key is RoundToInt(x * 2)).
        /// </summary>
        private static List<RoadPolyline> Straddle(Random rng)
        {
            var boundary = 0.25f + 0.5f * rng.Next(-8, 9);
            var gap = 0.005f + (float)rng.NextDouble() * 0.44f;
            var z = 20f * (1 + rng.Next(3));
            var half = gap * 0.5f;
            var a = V(boundary - half, z);
            var b = V(boundary + half, z);

            var roads = new List<RoadPolyline>
            {
                Road(0, rng, W(rng), V(a.x - 30f, z), a),
                Road(1, rng, W(rng), b, V(b.x + 30f, z))
            };

            var variant = rng.Next(3);
            if (variant > 0) roads.Add(Road(2, rng, W(rng), a, V(a.x, z + 25f)));
            if (variant > 1) roads.Add(Road(3, rng, W(rng), b, V(b.x, z - 25f)));
            return roads;
        }

        /// <summary>Two road ends 0.55 .. 1.40 m apart along one axis, so the old builder's cell key always differs.</summary>
        private static List<RoadPolyline> WeldRadius(Random rng)
        {
            var x = 30f * rng.Next(-2, 3);
            var z = 20f * (1 + rng.Next(3));
            var gap = 0.55f + (float)rng.NextDouble() * 0.85f;
            var roads = new List<RoadPolyline>
            {
                Road(0, rng, W(rng), V(x - 40f, z), V(x, z)),
                Road(1, rng, W(rng), V(x + gap, z), V(x + gap + 40f, z))
            };

            if (rng.Next(2) == 0)
                roads.Add(Road(2, rng, W(rng), V(x + gap, z + 30f), V(x + gap, z)));
            return roads;
        }

        /// <summary>3-4 road ends spaced 0.15 .. 1.40 m apart: OURS merges transitively, the old builder rarely does.</summary>
        private static List<RoadPolyline> Chain(Random rng)
        {
            var count = 3 + rng.Next(2);
            var spacing = 0.15f + (float)rng.NextDouble() * 1.25f;
            var z = 30f * rng.Next(-2, 3);
            var roads = new List<RoadPolyline>();
            for (var i = 0; i < count; i++)
            {
                var start = V(i * spacing, z);
                var angle = i * Mathf.PI * 2f / count + J(rng, 0.15f);
                var length = 25f + rng.Next(0, 15);
                var dir = V(Mathf.Cos(angle), Mathf.Sin(angle));
                var mid = start + dir * (length * 0.5f) + V(-dir.y, dir.x) * J(rng, 2f);
                var end = start + dir * length;
                roads.Add(Road(i, rng, W(rng), start, mid, end));
            }

            return roads;
        }

        private static List<RoadPolyline> Star(Random rng, int arms, float centreJitter)
        {
            var centre = V(J(rng, centreJitter), J(rng, centreJitter));
            var roads = new List<RoadPolyline>();
            for (var i = 0; i < arms; i++)
            {
                var angle = i * Mathf.PI * 2f / arms + J(rng, 0.18f);
                var length = 18f + (float)rng.NextDouble() * 25f;
                var dir = V(Mathf.Cos(angle), Mathf.Sin(angle));
                var mid = centre + dir * (length * 0.5f) + V(-dir.y, dir.x) * J(rng, 2.5f);
                var end = centre + dir * length;
                roads.Add(Road(i, rng, W(rng), centre, mid, end));
            }

            return roads;
        }

        private static List<RoadPolyline> DeadEnds(Random rng)
        {
            var count = 2 + rng.Next(4);
            var roads = new List<RoadPolyline>();
            for (var i = 0; i < count; i++)
            {
                var cursor = V(i * 70f + rng.Next(20), rng.Next(-40, 40));
                var points = new List<Vector2> { cursor };
                var steps = 1 + rng.Next(3);
                var dir = V(1f, 0f);
                for (var s = 0; s < steps; s++)
                {
                    var turn = J(rng, 0.9f);
                    dir = V(
                        dir.x * Mathf.Cos(turn) - dir.y * Mathf.Sin(turn),
                        dir.x * Mathf.Sin(turn) + dir.y * Mathf.Cos(turn));
                    cursor += dir * (10f + (float)rng.NextDouble() * 20f);
                    points.Add(cursor);
                }

                roads.Add(Road(i, rng, W(rng), points.ToArray()));
            }

            return roads;
        }

        private static List<RoadPolyline> Curvy(Random rng)
        {
            var arms = 3 + rng.Next(3);
            var centre = V(rng.Next(-20, 21), rng.Next(-20, 21));
            var roads = new List<RoadPolyline>();
            for (var i = 0; i < arms; i++)
            {
                var angle = i * Mathf.PI * 2f / arms + J(rng, 0.12f);
                var dir = V(Mathf.Cos(angle), Mathf.Sin(angle));
                var perp = V(-dir.y, dir.x);
                var points = new List<Vector2> { centre };
                var interior = 3 + rng.Next(6);
                var length = 25f + (float)rng.NextDouble() * 25f;
                for (var s = 1; s <= interior; s++)
                {
                    var t = s / (float)(interior + 1);
                    points.Add(centre + dir * (length * t) + perp * J(rng, 2.5f));
                }

                points.Add(centre + dir * length);
                roads.Add(Road(i, rng, W(rng), points.ToArray()));
            }

            return roads;
        }

        private static List<RoadPolyline> Loops(Random rng)
        {
            var centre = V(rng.Next(0, 100), rng.Next(0, 100));
            var radius = 10f + rng.Next(15);
            var verts = 4 + rng.Next(5);
            var loop = new List<Vector2>();
            for (var i = 0; i < verts; i++)
            {
                var angle = i * Mathf.PI * 2f / verts;
                loop.Add(Polar(centre, angle, radius * (0.85f + (float)rng.NextDouble() * 0.3f)));
            }

            loop.Add(loop[0]);
            var roads = new List<RoadPolyline> { Road(0, rng, W(rng), loop.ToArray()) };

            if (rng.Next(2) == 0)
            {
                var shared = loop[1];
                var second = new List<Vector2> { shared };
                var secondRadius = 8f + rng.Next(10);
                var secondCentre = shared + V(30f + rng.Next(20), 0f);
                for (var i = 0; i < 5; i++)
                {
                    var angle = i * Mathf.PI * 2f / 5f;
                    second.Add(Polar(secondCentre, angle, secondRadius * (0.85f + (float)rng.NextDouble() * 0.3f)));
                }

                second.Add(shared);
                roads.Add(Road(1, rng, W(rng), second.ToArray()));
            }

            if (rng.Next(2) == 0)
            {
                var spur = loop[2];
                roads.Add(Road(2, rng, W(rng), spur, spur + V(30f, 12f)));
            }

            return roads;
        }

        private static List<RoadPolyline> RandomShared(Random rng, float endpointJitter)
        {
            var poolSize = 6 + rng.Next(5);
            var pool = new List<Vector2>(poolSize);
            for (var i = 0; i < poolSize; i++) pool.Add(V(J(rng, 80f), J(rng, 80f)));

            var count = 3 + rng.Next(5);
            var roads = new List<RoadPolyline>();
            for (var i = 0; i < count; i++)
            {
                var a = rng.Next(poolSize);
                var b = rng.Next(poolSize - 1);
                if (b >= a) b++;
                var start = pool[a] + V(J(rng, endpointJitter), J(rng, endpointJitter));
                var end = pool[b] + V(J(rng, endpointJitter), J(rng, endpointJitter));
                var points = new List<Vector2> { start };
                var interior = rng.Next(0, 4);
                for (var s = 0; s < interior; s++) points.Add(V(J(rng, 80f), J(rng, 80f)));
                points.Add(end);
                roads.Add(Road(i, rng, W(rng), points.ToArray()));
            }

            return roads;
        }

        // ---- divergence families -------------------------------------------------------------

        private static List<RoadPolyline> Duplicates(Random rng)
        {
            var length = 20f + (float)rng.NextDouble() * 20f;
            var a = V(rng.Next(-30, 31), rng.Next(-30, 31));
            var b = a + V(length, rng.Next(-10, 11));
            var roads = new List<RoadPolyline> { Road(0, rng, W(rng), a, b) };
            if (rng.Next(2) == 0) roads.Add(Road(1, rng, W(rng), V(a.x, a.y + 25f), V(b.x, b.y + 25f)));

            // Exact copy, reversed copy, or a copy displaced by less than DuplicateToleranceMeters.
            var copyMode = rng.Next(3);
            var offset = V(0f, 0f);
            if (copyMode == 2) offset = V(J(rng, 0.2f), J(rng, 0.2f));
            roads.Add(copyMode == 1
                ? Road(2, rng, W(rng), b + offset, a + offset)
                : Road(2, rng, W(rng), a + offset, b + offset));
            return roads;
        }

        private static List<RoadPolyline> LowWidth(Random rng)
        {
            var roads = Star(rng, 3 + rng.Next(2), 0f);
            var narrow = roads[rng.Next(roads.Count)];
            narrow.widthMeters = 2f + (float)rng.NextDouble() * 2.4f; // 2.0 .. 4.4 -> 1 lane
            if (rng.Next(2) == 0)
            {
                var second = roads[rng.Next(roads.Count)];
                second.widthMeters = 2f + (float)rng.NextDouble() * 2.4f;
            }

            return roads;
        }

        private static List<RoadPolyline> Degenerate(Random rng)
        {
            var roads = new List<RoadPolyline>
            {
                Road(0, rng, W(rng), V(0f, 0f), V(20f, 0f)),
                Road(1, rng, W(rng), V(20f, 0f), V(20f, 20f))
            };
            switch (rng.Next(4))
            {
                case 0:
                    roads.Add(new RoadPolyline
                    {
                        id = 2, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = new List<Vector2>()
                    });
                    break;
                case 1:
                    roads.Add(Road(2, rng, W(rng), V(5f, 5f)));
                    break;
                case 2:
                    roads.Add(null);
                    break;
                default:
                    roads.Add(new RoadPolyline
                    {
                        id = 2, roadClass = RoadClass.Local, widthMeters = 6f, pointsXZ = null
                    });
                    break;
            }

            return roads;
        }

        private static List<RoadPolyline> ZeroLength(Random rng)
        {
            var p = V(rng.Next(-10, 11), rng.Next(-10, 11));
            return new List<RoadPolyline>
            {
                Road(0, rng, W(rng), V(0f, 0f), V(25f, 0f)),
                Road(1, rng, W(rng), V(25f, 0f), V(25f, 25f)),
                Road(2, rng, W(rng), p, p, p)
            };
        }

        private static List<RoadPolyline> ShortRoad(Random rng)
        {
            var a = V(0f, 0f);
            var b = V(25f, 0f);
            return new List<RoadPolyline>
            {
                Road(0, rng, W(rng), a, b),
                Road(1, rng, W(rng), b, b + V(0.1f + (float)rng.NextDouble() * 0.1f, 0f))
            };
        }
    }
}
