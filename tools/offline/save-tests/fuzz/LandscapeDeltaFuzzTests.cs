// Seeded fuzz of the landscaping per-tile delta payload (TileDeltaStore.Encode/Decode): lossless
// round trip, and corrupt payloads that must throw FormatException or decode to a usable store.
// The format version lives in LandscapeTileRecord, not in this payload, so there is no old-version class.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using Zombera.Landscaping;

namespace Zombera.SaveFuzz
{
    [TestFixture]
    public sealed class LandscapeDeltaFuzzTests
    {
        [Test]
        public void RandomStores_RoundTripByteForByte()
        {
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var encoded = RandomStore(new Random(seed)).Encode();
                Assert.AreEqual(encoded, TileDeltaStore.Decode(encoded).Encode(), "seed " + seed);
            }
        }

        [Test]
        public void CorruptPayloads_FailWithFormatExceptionOrDecode()
        {
            var failures = new List<string>();
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var rng = new Random(seed);
                var bytes = Convert.FromBase64String(RandomStore(rng).Encode());
                Check(failures, seed, "truncate", Convert.ToBase64String(FuzzMutations.Truncate(bytes, rng)));
                Check(failures, seed, "flip", Convert.ToBase64String(FuzzMutations.FlipByte(bytes, rng)));
                Check(failures, seed, "garbage", Convert.ToBase64String(FuzzMutations.Garbage(rng)));
                Check(failures, seed, "not-base64", FuzzMutations.Text(rng, allowNull: false));
            }

            Assert.IsEmpty(failures, string.Join("\n", failures.GetRange(0, Math.Min(10, failures.Count))));
        }

        private static void Check(List<string> failures, int seed, string mutation, string payload)
        {
            try
            {
                TileDeltaStore.Decode(payload).Encode();
            }
            catch (FormatException)
            {
                // Clean rejection: the documented corrupt-payload type for this codec.
            }
            catch (Exception exception)
            {
                failures.Add(mutation + " seed " + seed + ": " + exception.GetType().Name + " " + exception.Message);
            }
        }

        private static TileDeltaStore RandomStore(Random rng)
        {
            var store = new TileDeltaStore(rng.Next(-20, 20), rng.Next(-20, 20), rng.Next(), "fp");
            var rects = rng.Next(0, 5);
            for (var r = 0; r < rects; r++)
            {
                var width = rng.Next(1, 40);
                var height = rng.Next(1, 40);
                var deltas = new float[width * height];
                // Positive only, so overlapping rects never cancel a chunk back to all-zero.
                for (var i = 0; i < deltas.Length; i++) deltas[i] = 0.01f + (float)rng.NextDouble() * 3f;
                store.AddDelta(
                    rng.Next(0, LandscapeConstants.SamplesPerTile - width),
                    rng.Next(0, LandscapeConstants.SamplesPerTile - height),
                    width,
                    height,
                    deltas);
            }

            return store;
        }
    }
}
