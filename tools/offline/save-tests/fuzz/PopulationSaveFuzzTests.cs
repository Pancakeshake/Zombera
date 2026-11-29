// Seeded fuzz of the population save (PopulationSavePayload + PopulationDeltaCodec, hand-written JSON):
// lossless round trip, version-1 delta documents still load, and corrupt payloads that never throw
// and never apply a person with an undefined state or a non-finite position.
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using NUnit.Framework;
using Zombera.World.Population;

namespace Zombera.SaveFuzz
{
    [TestFixture]
    public sealed class PopulationSaveFuzzTests
    {
        [Test]
        public void RandomDeltas_RoundTripThroughPayload()
        {
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var payload = RandomPayload(seed, out var current, out var owned);
                Assert.IsTrue(PopulationSavePayload.TryLoad(payload, out var data), "seed " + seed);
                Assert.AreEqual(seed, data.Seed, "seed " + seed);
                Assert.AreEqual(1, data.Cities.Count, "seed " + seed);

                var delta = data.Cities[0].DeltaJson;
                CollectionAssert.AreEqual(owned, PopulationDeltaCodec.ReadGenerationOwned(delta), "seed " + seed);
                var restored = BuildStore(seed);
                PopulationDeltaCodec.Load(delta, restored);
                Assert.AreEqual(0, PopulationDeltaCodec.Compare(current, restored, out var diff), "seed " + seed + ": " + diff);
                Assert.AreEqual(payload, PopulationSavePayload.Save(data.Seed, data.WorldTime, data.Cities), "seed " + seed);
            }
        }

        [Test]
        public void VersionOneDeltaDocuments_StillLoad()
        {
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                RandomPayload(seed, out var current, out _);
                var delta = PopulationDeltaCodec.Save(current, BuildStore(seed), seed, "city", null)
                    .Replace("\"version\":2", "\"version\":1");
                var restored = BuildStore(seed);
                PopulationDeltaCodec.Load(delta, restored);
                Assert.AreEqual(0, PopulationDeltaCodec.Compare(current, restored, out var diff), "seed " + seed + ": " + diff);
            }
        }

        [Test]
        public void UnknownPayloadVersions_AreRefused()
        {
            var payload = RandomPayload(7, out _, out _);
            foreach (var version in new[] { "0", "2" })
            {
                var other = payload.Replace("{\"version\":1,", "{\"version\":" + version + ",");
                Assert.IsFalse(PopulationSavePayload.TryLoad(other, out _), "version " + version);
            }
        }

        [Test]
        public void CorruptPersonRecords_KeepTheRegeneratedPerson()
        {
            var store = new PopulationStore();
            store.AddPerson(0, 0, -1, 0, 0, 0, 12f, 34f, 5f, 0);
            const string delta = "{\"version\":2,\"persons\":[{\"id\":0,\"state\":1,\"xBits\":-1},{\"id\":0,\"state\":99}]}";

            Assert.AreEqual(0, PopulationDeltaCodec.Load(delta, store));
            Assert.AreEqual(0, store.State[0]);
            Assert.AreEqual(12f, store.X[0]);
        }

        [Test]
        public void NonStringCityField_DoesNotHangTheLoader()
        {
            const string payload = "{\"version\":1,\"seed\":3,\"worldTimeBits\":0,\"cities\":[{\"id\":5,\"delta\":\"{}\"}]}";
            // Run off-thread so a regression fails in 5 s instead of hanging the whole suite.
            var load = Task.Run(() => PopulationSavePayload.TryLoad(payload, out _));
            Assert.IsTrue(load.Wait(TimeSpan.FromSeconds(5)), "TryLoad spun forever on a non-string city id");
        }

        [Test]
        public void CorruptPayloads_NeverThrowOrApplyInvalidPeople()
        {
            var failures = new List<string>();
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var rng = new Random(seed);
                var bytes = Encoding.UTF8.GetBytes(RandomPayload(seed, out _, out _));
                Check(failures, seed, "truncate", FuzzMutations.Truncate(bytes, rng));
                Check(failures, seed, "flip", FuzzMutations.FlipByte(bytes, rng));
                Check(failures, seed, "garbage", FuzzMutations.Garbage(rng));
            }

            Assert.IsEmpty(failures, string.Join("\n", failures.GetRange(0, Math.Min(10, failures.Count))));
        }

        private static void Check(List<string> failures, int seed, string mutation, byte[] bytes)
        {
            var label = mutation + " seed " + seed;
            try
            {
                if (!PopulationSavePayload.TryLoad(Encoding.UTF8.GetString(bytes), out var data)) return;
                foreach (var city in data.Cities)
                {
                    var store = BuildStore(seed);
                    PopulationDeltaCodec.ReadGenerationOwned(city.DeltaJson);
                    PopulationDeltaCodec.Load(city.DeltaJson, store);
                    var problem = FirstInvalid(store);
                    if (problem != null) failures.Add(label + ": " + problem);
                }
            }
            catch (Exception exception)
            {
                failures.Add(label + ": " + exception.GetType().Name + " " + exception.Message);
            }
        }

        private static string FirstInvalid(PopulationStore store)
        {
            for (var i = 0; i < store.PersonCount; i++)
            {
                if (store.State[i] < 0 || store.State[i] >= PopulationStates.Count) return "person " + i + " state " + store.State[i];
                if (!FuzzMutations.IsFinite(store.X[i]) || !FuzzMutations.IsFinite(store.Z[i]) || !FuzzMutations.IsFinite(store.RiseAt[i]))
                {
                    return "person " + i + " non-finite position/riseAt";
                }
            }

            return null;
        }

        private static string RandomPayload(int seed, out PopulationStore current, out int[] owned)
        {
            var rng = new Random(seed ^ 0x5A5A);
            current = BuildStore(seed);
            for (var i = 0; i < current.PersonCount; i++)
            {
                if (rng.Next(3) != 0) continue;
                current.State[i] = rng.Next(0, PopulationStates.Count);
                current.CellId[i] = rng.Next(-1, 64);
                current.HomeHouseId[i] = rng.Next(-1, 20);
                current.X[i] = FuzzMutations.Float(rng, 2000f);
                current.Z[i] = FuzzMutations.Float(rng, 2000f);
                current.RiseAt[i] = (float)rng.NextDouble() * 10000f;
            }

            for (var h = 0; h < current.HouseholdCount; h++)
            {
                if (rng.Next(3) != 0) continue;
                current.SummaryState[h] = rng.Next(0, PopulationStates.Count);
                current.HouseholdHouseId[h] = rng.Next(-1, 20);
            }

            owned = new int[rng.Next(0, 4)];
            for (var i = 0; i < owned.Length; i++) owned[i] = rng.Next(0, 20);

            var delta = PopulationDeltaCodec.Save(current, BuildStore(seed), seed, FuzzMutations.Text(rng, allowNull: false), owned);
            var cities = new[] { new PopulationCityDelta { CityId = "city-" + rng.Next(100), DeltaJson = delta } };
            return PopulationSavePayload.Save(seed, (float)rng.NextDouble() * 5000f, cities);
        }

        // The freshly generated city the delta is keyed against: same seed, same store.
        private static PopulationStore BuildStore(int seed)
        {
            var rng = new Random(seed);
            var store = new PopulationStore();
            var people = rng.Next(0, 40);
            for (var i = 0; i < people; i++)
            {
                store.AddPerson(i, rng.Next(0, 10), rng.Next(-1, 20), rng.Next(0, 8), rng.Next(0, PopulationStates.Count),
                    rng.Next(0, 64), FuzzMutations.Float(rng, 2000f), FuzzMutations.Float(rng, 2000f),
                    (float)rng.NextDouble() * 100f, rng.Next(0, 4));
            }

            var households = rng.Next(0, 10);
            for (var h = 0; h < households; h++)
            {
                store.AddHousehold(rng.Next(0, 20), rng.Next(0, 64), 0, 0, rng.Next(2) == 0, rng.Next(0, PopulationStates.Count));
            }

            return store;
        }
    }
}
