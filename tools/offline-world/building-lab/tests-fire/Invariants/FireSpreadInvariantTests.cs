// Scope: S1 lab invariants - fire spread: no ignition through non-flammable material, bounded per step,
// rain damping, same seed same result, and save/reload parity through the v2 fire save codec.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.Building;

namespace Zombera.Fire.Tests.Invariants
{
    [TestFixture]
    public sealed class FireSpreadInvariantTests
    {
        private const int Seeds = 500;
        private const int Steps = 60;

        private static readonly FireSpreadTuning Hot = new FireSpreadTuning { BaseChance = 1f, MaxIgnitionsPerStep = 64 };

        // Wide and likely enough that most random layouts actually spread, so the parity checks are not vacuous.
        private static readonly FireSpreadTuning Lively = new FireSpreadTuning { BaseChance = 0.5f, Radius = 6f };

        [Test]
        public void NonFlammableNodesNeverIgnite()
        {
            for (var seed = 0; seed < Seeds; seed++)
            {
                var nodes = RandomLayout(new Random(seed), 24);
                Simulate(nodes, seed, Hot, 0, Steps);
                for (var i = 0; i < nodes.Length; i++)
                {
                    if (nodes[i].Flammability01 > 0f || i == 0) continue;
                    Assert.That(nodes[i].Burning, Is.False, "seed " + seed + " node " + i);
                }
            }
        }

        [Test]
        public void FireDoesNotJumpABrickGap()
        {
            // wood(burning) - brick - brick - wood, 2 m apart: the far wood is 6 m from the fire, radius is 3 m.
            var nodes = new[]
            {
                Node(0, 0f, MaterialClass.Wood, true),
                Node(1, 2f, MaterialClass.ConcreteBrick, false),
                Node(2, 4f, MaterialClass.ConcreteBrick, false),
                Node(3, 6f, MaterialClass.Wood, false),
            };
            Simulate(nodes, 11, Hot, 0, 500);
            Assert.That(nodes[1].Burning || nodes[2].Burning || nodes[3].Burning, Is.False);
        }

        [Test]
        public void WoodChainBurnsThrough()
        {
            var nodes = new[]
            {
                Node(0, 0f, MaterialClass.Wood, true),
                Node(1, 2f, MaterialClass.Wood, false),
                Node(2, 4f, MaterialClass.Wood, false),
            };
            Simulate(nodes, 11, Hot, 0, 3);
            Assert.That(nodes[2].Burning, Is.True);
        }

        [Test]
        public void EachStepIsBoundedUniqueAndInRadius()
        {
            var t = new FireSpreadTuning { BaseChance = 1f, MaxIgnitionsPerStep = 3 };
            var ignited = new int[16];
            for (var seed = 0; seed < Seeds; seed++)
            {
                var nodes = RandomLayout(new Random(seed), 40);
                var state = new FireSpreadState { Seed = seed, LastStep = -1 };
                var count = FireSpread.Step(ref state, t, HourOf(t, 0), nodes, nodes.Length, ignited);
                Assert.That(count, Is.LessThanOrEqualTo(3), "seed " + seed);
                var seen = new HashSet<int>();
                for (var i = 0; i < count; i++)
                {
                    var n = nodes[ignited[i]];
                    Assert.That(seen.Add(ignited[i]), Is.True, "duplicate, seed " + seed);
                    Assert.That(n.Burning, Is.False);
                    Assert.That(n.Flammability01, Is.GreaterThan(0f));
                    Assert.That(NearestBurning(nodes, n), Is.LessThanOrEqualTo(t.Radius), "seed " + seed);
                }
            }
        }

        [Test]
        public void SameStepRollsOnlyOnceAndSkippedStepsAreNotReplayed()
        {
            var nodes = RandomLayout(new Random(3), 40);
            var state = new FireSpreadState { Seed = 3, LastStep = -1 };
            var ignited = new int[64];
            var t = new FireSpreadTuning { BaseChance = 1f, MaxIgnitionsPerStep = 2 };
            FireSpread.Step(ref state, t, HourOf(t, 0), nodes, nodes.Length, ignited);
            Assert.That(FireSpread.Step(ref state, t, HourOf(t, 0), nodes, nodes.Length, ignited), Is.Zero);
            Assert.That(FireSpread.Step(ref state, t, HourOf(t, 500), nodes, nodes.Length, ignited), Is.LessThanOrEqualTo(2));
            Assert.That(state.LastStep, Is.EqualTo(500));
        }

        [Test]
        public void FullyWetNeighboursNeverIgniteAndRainLowersTheChance()
        {
            var t = new FireSpreadTuning { BaseChance = 1f, WetnessDamping = 1f, MaxIgnitionsPerStep = 64 };
            var nodes = RandomLayout(new Random(5), 30);
            for (var i = 1; i < nodes.Length; i++) nodes[i].Wetness01 = 1f;
            Simulate(nodes, 5, t, 0, Steps);
            for (var i = 1; i < nodes.Length; i++) Assert.That(nodes[i].Burning, Is.False, "node " + i);

            var dry = Node(1, 0f, MaterialClass.Wood, false);
            var wet = dry;
            wet.Wetness01 = 0.5f;
            var d = FireSpreadTuning.Default;
            Assert.That(FireSpread.Chance(d, wet), Is.LessThan(FireSpread.Chance(d, dry)));
        }

        [Test]
        public void SameSeedSameResultAndSeedsDiffer()
        {
            var t = Lively;
            var differ = 0;
            for (var seed = 0; seed < 100; seed++)
            {
                var a = Simulate(RandomLayout(new Random(seed), 40), seed, t, 0, Steps);
                var b = Simulate(RandomLayout(new Random(seed), 40), seed, t, 0, Steps);
                var c = Simulate(RandomLayout(new Random(seed), 40), seed + 1, t, 0, Steps);
                Assert.That(b, Is.EqualTo(a), "seed " + seed);
                if (!Same(a, c)) differ++;
            }

            Assert.That(differ, Is.GreaterThan(10));
        }

        [Test]
        public void SaveReloadMidBurnMatchesAnUnbrokenRun()
        {
            var t = Lively;
            var spreading = 0;
            for (var seed = 0; seed < 200; seed++)
            {
                var unbroken = Simulate(RandomLayout(new Random(seed), 40), seed, t, 0, Steps);
                if (unbroken.Count > 0) spreading++;

                var nodes = RandomLayout(new Random(seed), 40);
                var state = new FireSpreadState { Seed = seed, LastStep = -1 };
                var log = new List<int>();
                Run(nodes, ref state, t, 0, Steps / 2, log);
                FireSaveCodec.Decode(FireSaveCodec.Encode(new List<FireSaveRecord>(), state), out var loaded);
                Run(nodes, ref loaded, t, Steps / 2 - 1, Steps, log); // the save step is replayed and must roll nothing
                Assert.That(log, Is.EqualTo(unbroken), "seed " + seed);
            }

            Assert.That(spreading, Is.GreaterThan(50));
        }

        [Test]
        public void CodecV2RoundTripsSpreadStateAndV1StillLoads()
        {
            var spread = new FireSpreadState { Seed = -7, LastStep = long.MaxValue - 3 };
            var records = new List<FireSaveRecord> { new FireSaveRecord { DefKey = "campfire", Phase = FirePhase.Burning } };
            var decoded = FireSaveCodec.Decode(FireSaveCodec.Encode(records, spread), out var back);
            Assert.That(decoded.Count, Is.EqualTo(1));
            Assert.That(back.Seed, Is.EqualTo(-7));
            Assert.That(back.LastStep, Is.EqualTo(long.MaxValue - 3));

            using var memory = new MemoryStream();
            using (var writer = new BinaryWriter(memory))
            {
                writer.Write((byte)1);
                writer.Write(0);
            }

            var v1 = FireSaveCodec.Decode(Convert.ToBase64String(memory.ToArray()), out var none);
            Assert.That(v1, Is.Empty);
            Assert.That(none.Seed, Is.Zero);
            Assert.That(none.LastStep, Is.Zero);
        }

        [Test]
        public void OnlyWoodIsFlammableByDefault()
        {
            var d = FireSpreadTuning.Default;
            Assert.That(d.FlammabilityOf(MaterialClass.Wood), Is.GreaterThan(0f));
            Assert.That(d.FlammabilityOf(MaterialClass.ScrapMetal), Is.Zero);
            Assert.That(d.FlammabilityOf(MaterialClass.SheetMetal), Is.Zero);
            Assert.That(d.FlammabilityOf(MaterialClass.ConcreteBrick), Is.Zero);
        }

        private static List<int> Simulate(FireSpreadNode[] nodes, int seed, FireSpreadTuning t, int from, int to)
        {
            var state = new FireSpreadState { Seed = seed, LastStep = -1 };
            var log = new List<int>();
            Run(nodes, ref state, t, from, to, log);
            return log;
        }

        // Logs (step * 1000 + node id) for every ignition; ignited nodes burn from the next step on.
        private static void Run(FireSpreadNode[] nodes, ref FireSpreadState state, FireSpreadTuning t, int from, int to, List<int> log)
        {
            var ignited = new int[64];
            for (var step = from; step < to; step++)
            {
                var count = FireSpread.Step(ref state, t, HourOf(t, step), nodes, nodes.Length, ignited);
                for (var i = 0; i < count; i++)
                {
                    nodes[ignited[i]].Burning = true;
                    log.Add(step * 1000 + nodes[ignited[i]].Id);
                }
            }
        }

        private static double HourOf(FireSpreadTuning t, int step) => (step + 0.5) * t.StepGameHours;

        private static FireSpreadNode[] RandomLayout(Random random, int count)
        {
            var materials = (MaterialClass[])Enum.GetValues(typeof(MaterialClass));
            var nodes = new FireSpreadNode[count];
            for (var i = 0; i < count; i++)
            {
                var material = materials[random.Next(materials.Length)];
                nodes[i] = new FireSpreadNode
                {
                    Id = 100 + i,
                    X = (float)(random.NextDouble() * 20.0),
                    Z = (float)(random.NextDouble() * 20.0),
                    Flammability01 = FireSpreadTuning.Default.FlammabilityOf(material),
                    Wetness01 = (float)random.NextDouble() * 0.5f,
                    Burning = i == 0,
                };
            }

            return nodes;
        }

        private static FireSpreadNode Node(int id, float x, MaterialClass material, bool burning)
        {
            return new FireSpreadNode { Id = id, X = x, Flammability01 = FireSpreadTuning.Default.FlammabilityOf(material), Burning = burning };
        }

        private static float NearestBurning(FireSpreadNode[] nodes, FireSpreadNode target)
        {
            var best = float.MaxValue;
            foreach (var n in nodes)
            {
                if (!n.Burning) continue;
                best = Math.Min(best, (float)Math.Sqrt((n.X - target.X) * (n.X - target.X) + (n.Z - target.Z) * (n.Z - target.Z)));
            }

            return best;
        }

        private static bool Same(List<int> a, List<int> b)
        {
            if (a.Count != b.Count) return false;
            for (var i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }
    }
}
