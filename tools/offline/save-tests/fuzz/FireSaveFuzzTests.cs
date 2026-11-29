// Seeded fuzz of FireSaveCodec: lossless round trip, v1 migration, and corrupt payloads that must
// either throw FormatException or decode to records the fire system can use.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using NUnit.Framework;
using Zombera.Fire;

namespace Zombera.SaveFuzz
{
    [TestFixture]
    public sealed class FireSaveFuzzTests
    {
        private const int SpreadTrailerBytes = 4 + 8;

        [Test]
        public void RandomStates_RoundTripFieldForField()
        {
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var rng = new Random(seed);
                var records = RandomRecords(rng);
                var spread = new FireSpreadState { Seed = rng.Next(int.MinValue, int.MaxValue), LastStep = rng.Next() * 7919L };

                var encoded = FireSaveCodec.Encode(records, spread);
                var decoded = FireSaveCodec.Decode(encoded, out var decodedSpread);

                Assert.AreEqual(Describe(records), Describe(decoded), "seed " + seed);
                Assert.AreEqual(spread.Seed, decodedSpread.Seed, "seed " + seed);
                Assert.AreEqual(spread.LastStep, decodedSpread.LastStep, "seed " + seed);
                Assert.AreEqual(encoded, FireSaveCodec.Encode(decoded, decodedSpread), "re-encode differs, seed " + seed);
            }
        }

        [Test]
        public void V1Payload_MigratesRecordsWithDefaultSpread()
        {
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var rng = new Random(seed);
                var records = RandomRecords(rng);
                var v2 = Convert.FromBase64String(FireSaveCodec.Encode(records, new FireSpreadState { Seed = 9, LastStep = 9 }));
                var v1 = new byte[v2.Length - SpreadTrailerBytes];
                Array.Copy(v2, v1, v1.Length);
                v1[0] = 1;

                var decoded = FireSaveCodec.Decode(Convert.ToBase64String(v1), out var spread);

                Assert.AreEqual(Describe(records), Describe(decoded), "seed " + seed);
                Assert.AreEqual(0, spread.Seed, "seed " + seed);
                Assert.AreEqual(0L, spread.LastStep, "seed " + seed);
            }
        }

        [Test]
        public void CorruptPayloads_FailCleanlyOrDecodeValidRecords()
        {
            var failures = new List<string>();
            for (var seed = 0; seed < FuzzMutations.Seeds; seed++)
            {
                var rng = new Random(seed);
                var payload = Convert.FromBase64String(FireSaveCodec.Encode(RandomRecords(rng), new FireSpreadState { Seed = 1, LastStep = 2 }));
                Check(failures, seed, "truncate", FuzzMutations.Truncate(payload, rng));
                Check(failures, seed, "flip", FuzzMutations.FlipByte(payload, rng));
                Check(failures, seed, "no-spread-v2", StripSpread(payload));
                Check(failures, seed, "garbage", FuzzMutations.Garbage(rng));
                Check(failures, seed, "future-version", WithVersion(payload, (byte)rng.Next(3, 256)));
            }

            Assert.IsEmpty(failures, string.Join("\n", failures.GetRange(0, Math.Min(10, failures.Count))));
        }

        [Test]
        public void NotBase64_ThrowsFormatException()
        {
            Assert.Throws<FormatException>(() => FireSaveCodec.Decode("not base64 !"));
        }

        private static void Check(List<string> failures, int seed, string mutation, byte[] bytes)
        {
            var label = mutation + " seed " + seed;
            try
            {
                var decoded = FireSaveCodec.Decode(Convert.ToBase64String(bytes), out _);
                var problem = FirstInvalid(decoded);
                if (problem != null) failures.Add(label + ": decoded an unusable record, " + problem);
            }
            catch (FormatException)
            {
                // Clean rejection: FireSaveProvider logs it and keeps an empty fire cache.
            }
            catch (Exception exception)
            {
                failures.Add(label + ": " + exception.GetType().Name + " " + exception.Message);
            }
        }

        private static string FirstInvalid(List<FireSaveRecord> records)
        {
            foreach (var record in records)
            {
                if (!Enum.IsDefined(typeof(FireSaveKind), record.Kind)) return "kind " + (int)record.Kind;
                if (!Enum.IsDefined(typeof(FirePhase), record.Phase)) return "phase " + (int)record.Phase;
                if (!FuzzMutations.IsFinite(record.X) || !FuzzMutations.IsFinite(record.Y) || !FuzzMutations.IsFinite(record.Z))
                    return "non-finite position";
                if (!FuzzMutations.IsFinite(record.RemainingSeconds)) return "non-finite remaining seconds";
                if (double.IsNaN(record.BurnEndGameHour) || double.IsInfinity(record.BurnEndGameHour)) return "non-finite burn end";
            }

            return null;
        }

        private static byte[] StripSpread(byte[] payload)
        {
            var copy = new byte[payload.Length - SpreadTrailerBytes];
            Array.Copy(payload, copy, copy.Length);
            return copy;
        }

        private static byte[] WithVersion(byte[] payload, byte version)
        {
            var copy = (byte[])payload.Clone();
            copy[0] = version;
            return copy;
        }

        private static List<FireSaveRecord> RandomRecords(Random rng)
        {
            var count = rng.Next(0, 12);
            var records = new List<FireSaveRecord>(count);
            for (var i = 0; i < count; i++)
            {
                var kind = rng.Next(2) == 0 ? FireSaveKind.Structure : FireSaveKind.FreeStanding;
                records.Add(new FireSaveRecord
                {
                    Kind = kind,
                    StructureId = kind == FireSaveKind.Structure ? rng.Next(1, 100000).ToString(CultureInfo.InvariantCulture) : null,
                    DefKey = FuzzMutations.Text(rng, allowNull: true),
                    X = FuzzMutations.Float(rng, 4000f),
                    Y = FuzzMutations.Float(rng, 200f),
                    Z = FuzzMutations.Float(rng, 4000f),
                    BurnEndGameHour = rng.NextDouble() * 10000.0,
                    RemainingSeconds = (float)(rng.NextDouble() * 600.0),
                    Phase = (FirePhase)rng.Next(0, 4),
                });
            }

            return records;
        }

        private static string Describe(List<FireSaveRecord> records)
        {
            var builder = new StringBuilder();
            foreach (var r in records)
            {
                builder.Append(r.Kind).Append('|').Append(r.StructureId ?? "<null>").Append('|').Append(r.DefKey ?? "<null>")
                    .Append('|').Append(r.X.ToString("R", CultureInfo.InvariantCulture))
                    .Append('|').Append(r.Y.ToString("R", CultureInfo.InvariantCulture))
                    .Append('|').Append(r.Z.ToString("R", CultureInfo.InvariantCulture))
                    .Append('|').Append(r.BurnEndGameHour.ToString("R", CultureInfo.InvariantCulture))
                    .Append('|').Append(r.RemainingSeconds.ToString("R", CultureInfo.InvariantCulture))
                    .Append('|').Append(r.Phase).Append('\n');
            }

            return builder.ToString();
        }
    }
}
