// Scope: S1 lab invariants - burn damage totals under any tick slicing, and hazard safe points.
using System;
using NUnit.Framework;

namespace Zombera.Fire.Tests.Invariants
{
    [TestFixture]
    public sealed class FireDamageInvariantTests
    {
        private const int Seeds = 500;

        [Test]
        public void BurnTable_TotalDamageIsIndependentOfTickSlicing()
        {
            for (var seed = 0; seed < Seeds; seed++)
            {
                var random = new Random(seed);
                var units = 1 + random.Next(8);
                var seconds = new float[units];
                var dps = new float[units];
                var table = new BurnTable(16);
                for (var u = 0; u < units; u++)
                {
                    seconds[u] = (float)(random.NextDouble() * 10.0);
                    dps[u] = (float)(random.NextDouble() * 20.0);
                    Assert.That(table.Apply(u, seconds[u], dps[u], 100 + u), Is.True);
                }

                var dealt = RunRandomTicks(random, table, units, out var elapsed);

                for (var u = 0; u < units; u++)
                {
                    var expected = dps[u] * Math.Min(seconds[u], elapsed);
                    Assert.That(dealt[u], Is.EqualTo(expected).Within(1e-3 + expected * 1e-4), "seed " + seed + " unit " + u);
                }
            }
        }

        [Test]
        public void BurnTable_NeverEmitsNegativeOrForeignRowsAndEmptiesWhenSpent()
        {
            for (var seed = 0; seed < Seeds; seed++)
            {
                var random = new Random(seed);
                var table = new BurnTable(8);
                for (var u = 0; u < 8; u++) table.Apply(u, (float)random.NextDouble() * 3f, 5f, u);

                var output = new BurnDamage[8];
                var elapsed = 0f;
                while (elapsed < 3.01f)
                {
                    var dt = (float)(random.NextDouble() * 0.4 - 0.1);
                    elapsed += Math.Max(dt, 0f);
                    var written = table.Tick(dt, output);
                    for (var i = 0; i < written; i++)
                    {
                        Assert.That(output[i].Amount, Is.GreaterThanOrEqualTo(0f), "seed " + seed);
                        Assert.That(output[i].SourceId, Is.EqualTo(output[i].UnitId), "seed " + seed);
                    }
                }

                Assert.That(table.Count, Is.Zero, "seed " + seed + ": 3 s budgets must be spent after 3 s of ticks");
            }
        }

        [Test]
        public void Hazard_SafePointLeavesEveryDisjointCircleWithMarginOrStays()
        {
            const float margin = 0.5f;
            for (var seed = 0; seed < Seeds; seed++)
            {
                var random = new Random(seed);
                var set = new FireHazardSet(16);
                var circles = 1 + random.Next(6);
                for (var c = 0; c < circles; c++)
                {
                    // Centres 40 m apart with radii under 15 m keep every gap wider than two margins.
                    set.Set(c, c * 40f, (float)random.NextDouble() * 10f, 1f + (float)random.NextDouble() * 14f);
                }

                var fromX = (float)(random.NextDouble() * circles * 40.0 - 20.0);
                var fromZ = (float)(random.NextDouble() * 30.0 - 10.0);
                var startedInside = set.IsInside(fromX, fromZ, out _);
                set.NearestSafePoint(fromX, fromZ, margin, out var x, out var z);

                Assert.That(set.IsInside(x, z, out var id), Is.False, "seed " + seed + " still inside " + id);
                // Only a point that starts inside is pushed, so only it is owed the margin.
                if (startedInside) AssertMarginKept(set, circles, x, z, margin, seed);
                else Assert.That((x, z), Is.EqualTo((fromX, fromZ)), "seed " + seed + " moved a safe point");
            }
        }

        private static float[] RunRandomTicks(Random random, BurnTable table, int units, out float elapsed)
        {
            var dealt = new float[units];
            var output = new BurnDamage[16];
            elapsed = 0f;
            while (elapsed < 12f)
            {
                var dt = (float)(random.NextDouble() * 0.5);
                elapsed += dt;
                var written = table.Tick(dt, output);
                for (var i = 0; i < written; i++) dealt[output[i].UnitId] += output[i].Amount;
            }

            return dealt;
        }

        private static void AssertMarginKept(FireHazardSet set, int circles, float x, float z, float margin, int seed)
        {
            // Probe a ring just inside the margin: no point on it may be inside a circle.
            for (var step = 0; step < 16; step++)
            {
                var angle = step * Math.PI / 8.0;
                var probeX = x + (float)Math.Cos(angle) * (margin - 0.01f);
                var probeZ = z + (float)Math.Sin(angle) * (margin - 0.01f);
                Assert.That(set.IsInside(probeX, probeZ, out _), Is.False, "seed " + seed + " margin broken (" + circles + " circles)");
            }
        }
    }
}
