// Scope: S1 lab invariants - fire save codec fuzzing, save-filter monotonicity and structure-demolition save/reload.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.World.Fire;

namespace Zombera.Fire.Tests.Invariants
{
    [TestFixture]
    public sealed class FireSaveInvariantTests
    {
        private const int Seeds = 1000;
        private static readonly string[] Keys = { null, "", "campfire", "molotov", "structure-17", "feür-火" };

        [SetUp, TearDown]
        public void ResetCache() => FireSaveCache.Clear();

        [Test]
        public void Codec_RandomRecordsRoundTripBitExact()
        {
            for (var seed = 0; seed < Seeds; seed++)
            {
                var random = new Random(seed);
                var records = RandomRecords(random, random.Next(0, 12));
                var decoded = FireSaveCodec.Decode(FireSaveCodec.Encode(records));
                Assert.That(decoded.Count, Is.EqualTo(records.Count), "seed " + seed);
                for (var i = 0; i < records.Count; i++) AssertSame(records[i], decoded[i], seed);
            }
        }

        [Test]
        public void Codec_EveryTruncationThrowsFormatException()
        {
            var bytes = Convert.FromBase64String(FireSaveCodec.Encode(RandomRecords(new Random(7), 4)));
            for (var length = 1; length < bytes.Length; length++)
            {
                var truncated = Convert.ToBase64String(bytes, 0, length);
                Assert.Throws<FormatException>(() => FireSaveCodec.Decode(truncated), "length " + length);
            }
        }

        [Test]
        public void Codec_HugeRecordCountIsRejectedAsCorrupt()
        {
            var payload = Payload(writer => { writer.Write(FireSaveCodec.Version); writer.Write(int.MaxValue); });
            Assert.Throws<FormatException>(() => FireSaveCodec.Decode(payload));
        }

        [Test]
        public void Codec_HugeStringLengthIsRejectedAsCorrupt()
        {
            var payload = Payload(writer =>
            {
                writer.Write(FireSaveCodec.Version);
                writer.Write(1);
                writer.Write((byte)FireSaveKind.Structure);
                writer.Write(int.MaxValue);
            });
            Assert.Throws<FormatException>(() => FireSaveCodec.Decode(payload));
        }

        [Test]
        public void Codec_RandomByteCorruptionDecodesOrThrowsFormatException()
        {
            for (var seed = 0; seed < Seeds; seed++)
            {
                var random = new Random(seed);
                var bytes = Convert.FromBase64String(FireSaveCodec.Encode(RandomRecords(random, 1 + random.Next(4))));
                var flips = 1 + random.Next(3);
                for (var f = 0; f < flips; f++) bytes[1 + random.Next(bytes.Length - 1)] = (byte)random.Next(256);
                var corrupt = Convert.ToBase64String(bytes);
                try { FireSaveCodec.Decode(corrupt); }
                catch (FormatException) { }
                catch (Exception other) { Assert.Fail("seed " + seed + " threw " + other.GetType().Name); }
            }
        }

        [Test]
        public void ShouldSave_NeverReturnsOnceAFireIsDroppedAndSurvivesTheCodec()
        {
            for (var seed = 0; seed < Seeds; seed++)
            {
                var random = new Random(seed);
                var record = RandomRecord(random);
                var reloaded = FireSaveCodec.Decode(FireSaveCodec.Encode(new[] { record }))[0];
                var dropped = false;
                for (var hour = 0.0; hour < 48.0; hour += 0.25)
                {
                    var saved = FireSaveRules.ShouldSave(record, hour);
                    Assert.That(FireSaveRules.ShouldSave(reloaded, hour), Is.EqualTo(saved), "seed " + seed);
                    Assert.That(saved && dropped, Is.False, "seed " + seed + " came back at hour " + hour);
                    dropped |= !saved;
                }
            }
        }

        [Test]
        public void Demolition_DropsOnlyThatStructureAcrossSaveAndReload()
        {
            FireSaveCache.Set(new[] { Structure("a"), Structure("b"), Free(1f), Free(2f) });

            Assert.That(FireSaveCache.Remove("a"), Is.True);
            Assert.That(FireSaveCache.Remove("a"), Is.False, "second demolition finds nothing");

            var reloaded = SaveAndReload(new List<FireSaveRecord>());
            Assert.That(CountStructure(reloaded, "a"), Is.Zero);
            Assert.That(CountStructure(reloaded, "b"), Is.EqualTo(1));
            Assert.That(CountKind(reloaded, FireSaveKind.FreeStanding), Is.Zero, "free fires are not stashed structure records");
        }

        [Test]
        public void Reload_LiveStructureWinsOverStashAndIdsStayUnique()
        {
            FireSaveCache.Set(new[] { Structure("a", 1f), Structure("b", 2f), Free(3f) });
            var live = new List<FireSaveRecord> { Structure("a", 9f) };

            var reloaded = SaveAndReload(live);

            Assert.That(CountStructure(reloaded, "a"), Is.EqualTo(1));
            Assert.That(CountStructure(reloaded, "b"), Is.EqualTo(1));
            Assert.That(reloaded.Find(r => r.StructureId == "a").X, Is.EqualTo(9f));
        }

        [Test]
        public void Reload_BumpsGenerationAndHandsFreeFiresOutOnce()
        {
            var before = FireSaveCache.Generation;
            FireSaveCache.Set(new[] { Free(1f), Structure("a"), Free(2f) });
            Assert.That(FireSaveCache.Generation, Is.GreaterThan(before));

            var taken = new List<FireSaveRecord>();
            Assert.That(FireSaveCache.TakeFreeStanding(taken), Is.EqualTo(2));
            Assert.That(FireSaveCache.TakeFreeStanding(taken), Is.Zero, "a second spawn pass must not duplicate fires");
            Assert.That(FireSaveCache.Count, Is.EqualTo(1));
        }

        [Test]
        public void CacheFuzz_MatchesModelAndKeepsOneRecordPerStructure()
        {
            for (var seed = 0; seed < 200; seed++)
            {
                FireSaveCache.Clear();
                var model = new Dictionary<string, float>();
                var random = new Random(seed);
                for (var step = 0; step < 100; step++) ApplyRandomOp(random, model, seed);

                var all = new List<FireSaveRecord>();
                FireSaveCache.CopyStructureRecords(all);
                Assert.That(all.Count, Is.EqualTo(model.Count), "seed " + seed);
                foreach (var record in all) Assert.That(model[record.StructureId], Is.EqualTo(record.X), "seed " + seed);
            }
        }

        private static void ApplyRandomOp(Random random, Dictionary<string, float> model, int seed)
        {
            var id = "s" + random.Next(6);
            switch (random.Next(3))
            {
                case 0:
                    var x = (float)random.Next(1000);
                    FireSaveCache.Put(Structure(id, x));
                    model[id] = x;
                    break;
                case 1:
                    Assert.That(FireSaveCache.Remove(id), Is.EqualTo(model.Remove(id)), "seed " + seed);
                    break;
                default:
                    var had = model.TryGetValue(id, out var expectedX);
                    Assert.That(FireSaveCache.TryTake(id, out var taken), Is.EqualTo(had), "seed " + seed);
                    if (had) Assert.That(taken.X, Is.EqualTo(expectedX), "seed " + seed);
                    model.Remove(id);
                    break;
            }
        }

        private static List<FireSaveRecord> SaveAndReload(List<FireSaveRecord> live)
        {
            FireSaveCache.CopyStructureRecords(live);
            FireSaveCache.Set(FireSaveCodec.Decode(FireSaveCodec.Encode(live)));
            var reloaded = new List<FireSaveRecord>();
            FireSaveCache.CopyStructureRecords(reloaded);
            return reloaded;
        }

        private static int CountStructure(List<FireSaveRecord> records, string id) =>
            records.FindAll(r => r.Kind == FireSaveKind.Structure && r.StructureId == id).Count;

        private static int CountKind(List<FireSaveRecord> records, FireSaveKind kind) =>
            records.FindAll(r => r.Kind == kind).Count;

        private static FireSaveRecord Structure(string id, float x = 0f) => new FireSaveRecord
        {
            Kind = FireSaveKind.Structure, StructureId = id, DefKey = "campfire", X = x,
            BurnEndGameHour = 100.0, Phase = FirePhase.Burning,
        };

        private static FireSaveRecord Free(float x) => new FireSaveRecord
        {
            Kind = FireSaveKind.FreeStanding, DefKey = "molotov", X = x, RemainingSeconds = 30f, Phase = FirePhase.Burning,
        };

        private static List<FireSaveRecord> RandomRecords(Random random, int count)
        {
            var records = new List<FireSaveRecord>(count);
            for (var i = 0; i < count; i++) records.Add(RandomRecord(random));
            return records;
        }

        private static FireSaveRecord RandomRecord(Random random) => new FireSaveRecord
        {
            Kind = random.Next(2) == 0 ? FireSaveKind.Structure : FireSaveKind.FreeStanding,
            StructureId = Keys[random.Next(Keys.Length)],
            DefKey = Keys[random.Next(Keys.Length)],
            X = (float)(random.NextDouble() * 4000 - 2000),
            Y = (float)(random.NextDouble() * 200),
            Z = (float)(random.NextDouble() * 4000 - 2000),
            BurnEndGameHour = random.Next(3) == 0 ? 0.0 : random.NextDouble() * 48.0,
            RemainingSeconds = (float)(random.NextDouble() * 60.0),
            Phase = (FirePhase)random.Next(4),
        };

        private static void AssertSame(FireSaveRecord expected, FireSaveRecord actual, int seed)
        {
            var message = "seed " + seed;
            Assert.That(actual.Kind, Is.EqualTo(expected.Kind), message);
            Assert.That(actual.StructureId, Is.EqualTo(expected.StructureId), message);
            Assert.That(actual.DefKey, Is.EqualTo(expected.DefKey), message);
            Assert.That(actual.X, Is.EqualTo(expected.X), message);
            Assert.That(actual.Y, Is.EqualTo(expected.Y), message);
            Assert.That(actual.Z, Is.EqualTo(expected.Z), message);
            Assert.That(actual.BurnEndGameHour, Is.EqualTo(expected.BurnEndGameHour), message);
            Assert.That(actual.RemainingSeconds, Is.EqualTo(expected.RemainingSeconds), message);
            Assert.That(actual.Phase, Is.EqualTo(expected.Phase), message);
        }

        private static string Payload(Action<BinaryWriter> write)
        {
            using var memory = new MemoryStream();
            using (var writer = new BinaryWriter(memory)) write(writer);
            return Convert.ToBase64String(memory.ToArray());
        }
    }
}
