// Seeded fuzz of the house-wall breach save payload (HouseWallBreachRules.Encode/TryDecode): lossless
// round trip, other versions refused, and corrupt payloads that never throw and are all-or-nothing.
using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using Zombera.World.Building.Navigation;

namespace Zombera.SaveFuzz
{
    [TestFixture]
    public sealed class WallBreachFuzzTests
    {
        [Test]
        public void RandomBreachSets_RoundTripByteForByte()
        {
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var payload = HouseWallBreachRules.Encode(RandomEntries(new Random(seed)));
                var decoded = new List<HouseWallBreachEntry>();
                Assert.IsTrue(HouseWallBreachRules.TryDecode(payload, decoded, out var error), "seed " + seed + ": " + error);
                Assert.AreEqual(payload, HouseWallBreachRules.Encode(decoded), "seed " + seed);
            }
        }

        [Test]
        public void OtherVersions_AreRefused()
        {
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var payload = HouseWallBreachRules.Encode(RandomEntries(new Random(seed)));
                foreach (var version in new[] { "v0", "v2" })
                {
                    var decoded = new List<HouseWallBreachEntry>();
                    var old = payload.Replace(HouseWallBreachRules.PayloadHeader, "house-wall-breach " + version);
                    Assert.IsFalse(HouseWallBreachRules.TryDecode(old, decoded, out _), version + " seed " + seed);
                    Assert.IsEmpty(decoded, version + " seed " + seed);
                }
            }
        }

        [Test]
        public void CorruptPayloads_NeverThrowAndAreAllOrNothing()
        {
            var failures = new List<string>();
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var rng = new Random(seed);
                var bytes = Encoding.UTF8.GetBytes(HouseWallBreachRules.Encode(RandomEntries(rng)));
                Check(failures, seed, "truncate", FuzzMutations.Truncate(bytes, rng));
                Check(failures, seed, "flip", FuzzMutations.FlipByte(bytes, rng));
                Check(failures, seed, "garbage", FuzzMutations.Garbage(rng));
            }

            Assert.IsEmpty(failures, string.Join("\n", failures.GetRange(0, Math.Min(10, failures.Count))));
        }

        private static void Check(List<string> failures, int seed, string mutation, byte[] bytes)
        {
            var label = mutation + " seed " + seed;
            var decoded = new List<HouseWallBreachEntry>();
            try
            {
                if (!HouseWallBreachRules.TryDecode(Encoding.UTF8.GetString(bytes), decoded, out _))
                {
                    if (decoded.Count > 0) failures.Add(label + ": refused payload left " + decoded.Count + " entries");
                    return;
                }

                var problem = FirstInvalid(decoded);
                if (problem != null) failures.Add(label + ": " + problem);
            }
            catch (Exception exception)
            {
                failures.Add(label + ": " + exception.GetType().Name + " " + exception.Message);
            }
        }

        private static string FirstInvalid(List<HouseWallBreachEntry> entries)
        {
            foreach (var entry in entries)
            {
                if (string.IsNullOrEmpty(entry.HouseKey)) return "empty house key";
                for (var i = 0; i < entry.Edges.Count; i++)
                {
                    if (entry.Edges[i] < 0) return "negative edge";
                    if (i > 0 && entry.Edges[i] <= entry.Edges[i - 1]) return "edges not ascending";
                }
            }

            return null;
        }

        private static List<HouseWallBreachEntry> RandomEntries(Random rng)
        {
            var entries = new List<HouseWallBreachEntry>();
            var count = rng.Next(0, 6);
            for (var i = 0; i < count; i++)
            {
                var entry = new HouseWallBreachEntry
                {
                    HouseKey = HouseWallBreachRules.HouseKeyFor(
                        FuzzMutations.Text(rng, allowNull: false),
                        FuzzMutations.Float(rng, 4000f),
                        FuzzMutations.Float(rng, 4000f),
                        FuzzMutations.Float(rng, 720f)),
                    SourceHash = rng.Next(3) == 0 ? string.Empty : rng.Next().ToString("x8"),
                };
                var edges = rng.Next(0, 8);
                for (var e = 0; e < edges; e++) HouseWallBreachRules.TryAddEdge(entry.Edges, rng.Next(0, 2000));
                entries.Add(entry);
            }

            return entries;
        }
    }
}
