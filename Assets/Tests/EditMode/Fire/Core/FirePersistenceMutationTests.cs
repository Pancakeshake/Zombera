// Scope: fire save diagnostics, cache hand-offs and deterministic spread after reload.
using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Zombera.World.Fire;

namespace Zombera.Fire.Tests
{
    [TestFixture]
    public sealed class FireSpreadMutationTests
    {
        [TestCase(4456288, 0)]
        [TestCase(4456289, 1)]
        public void ReloadedSpread_OnlyIgnitesAboveTheSavedWorldsRoll(int chanceUnits, int expected)
        {
            var saved = new FireSpreadState { Seed = 23, LastStep = 0 };
            FireSaveCodec.Decode(FireSaveCodec.Encode(null, saved), out var restored);
            // For this world's first step, the roll for source 31 and target 100 is 4456288 / 2^24.
            var tuning = new FireSpreadTuning { StepGameHours = 1d, BaseChance = chanceUnits / 16777216f };
            var nodes = new[]
            {
                new FireSpreadNode { Id = 31, Burning = true },
                new FireSpreadNode { Id = 100, Flammability01 = 1f }
            };
            var hits = new[] { -1 };

            Assert.That(FireSpread.Step(ref restored, tuning, 1d, nodes, nodes.Length, hits), Is.EqualTo(expected));
            Assert.That(hits[0], Is.EqualTo(expected == 0 ? -1 : 1));
        }

        [Test]
        public void TwoSourcesIgniteTheSameNeighbourAtTheRadiusOnlyOnce()
        {
            var state = new FireSpreadState();
            var tuning = new FireSpreadTuning { BaseChance = 1f, Radius = 5f };
            var nodes = new[]
            {
                new FireSpreadNode { Id = 1, Burning = true },
                new FireSpreadNode { Id = 2, Burning = true },
                new FireSpreadNode { Id = 3, X = 3f, Z = 4f, Flammability01 = 1f }
            };
            var hits = new int[3];
            Assert.That(FireSpread.Step(ref state, tuning, 1d, nodes, nodes.Length, hits), Is.EqualTo(1));
            Assert.That(hits[0], Is.EqualTo(2));
        }

        [TestCase(1, 2, 3)]
        [TestCase(2, 1, 3)]
        [TestCase(2, 2, 2)]
        public void SpreadHonoursConfiguredCapOutputCapacityAndActiveNodeCount(int cap, int slots, int active)
        {
            var state = new FireSpreadState();
            var tuning = new FireSpreadTuning { BaseChance = 1f, MaxIgnitionsPerStep = cap };
            var nodes = new[]
            {
                new FireSpreadNode { Id = 1, Burning = true },
                new FireSpreadNode { Id = 2, Flammability01 = 1f },
                new FireSpreadNode { Id = 3, Flammability01 = 1f }
            };
            var hits = new int[slots];
            Assert.That(FireSpread.Step(ref state, tuning, 1d, nodes, active, hits), Is.EqualTo(1));
            Assert.That(hits[0], Is.EqualTo(1));
        }

        [TestCase(0.5f, 0.5f, 0.1875f)]
        [TestCase(2f, 2f, 0.25f)]
        public void ChanceScalesByClampedFlammabilityAndWetness(float flammability, float wetness, float expected)
        {
            var target = new FireSpreadNode { Flammability01 = flammability, Wetness01 = wetness };
            var tuning = new FireSpreadTuning { BaseChance = 0.5f, WetnessDamping = 0.5f };
            Assert.That(FireSpread.Chance(tuning, target), Is.EqualTo(expected));
        }

        [TestCase("t")]
        [TestCase("nodes")]
        [TestCase("ignited")]
        public void SpreadRejectsMissingInputsEvenForAnAlreadyRolledStep(string missing)
        {
            var state = new FireSpreadState { LastStep = 1 };
            var tuning = missing == "t" ? null : FireSpreadTuning.Default;
            var nodes = missing == "nodes" ? null : Array.Empty<FireSpreadNode>();
            var hits = missing == "ignited" ? null : Array.Empty<int>();
            Assert.That(() => FireSpread.Step(ref state, tuning, 0d, nodes, 0, hits),
                Throws.TypeOf<ArgumentNullException>().With.Property("ParamName").EqualTo(missing));
        }
    }

    [TestFixture]
    public sealed class FirePersistenceMutationTests
    {
        private static string Payload(byte version, int count, int remainingBytes)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(version);
            writer.Write(count);
            writer.Write(new byte[remainingBytes]);
            return Convert.ToBase64String(stream.ToArray());
        }

        [Test]
        public void Decode_UnknownVersionReportsTheVersionEvenWithACompleteTrailer()
        {
            var encoded = Payload(3, 0, 12);
            Assert.That(() => FireSaveCodec.Decode(encoded),
                Throws.TypeOf<FormatException>().With.Message.EqualTo("Unsupported fire save version 3."));
        }

        [Test]
        public void Decode_TruncatedSpreadTrailerReportsUnexpectedEnd()
        {
            var encoded = Payload(2, 0, 11);
            Assert.That(() => FireSaveCodec.Decode(encoded),
                Throws.TypeOf<FormatException>().With.Message.EqualTo("Fire save payload ended unexpectedly."));
        }

        [Test]
        public void Decode_NegativeCountReportsInvalidCount()
        {
            var encoded = Payload(1, -1, 0);
            Assert.That(() => FireSaveCodec.Decode(encoded),
                Throws.TypeOf<FormatException>().With.Message.EqualTo("Fire save record count is negative."));
        }

        [Test]
        public void Decode_OneByteShortOfMinimumRecordRejectsCountBeforeReadingFields()
        {
            // A v1 record needs 34 bytes even when both strings have no content.
            var encoded = Payload(1, 1, 33);
            Assert.That(() => FireSaveCodec.Decode(encoded),
                Throws.TypeOf<FormatException>().With.Message.EqualTo("Fire save record count exceeds the payload."));
        }

        [Test]
        public void Decode_UnknownRecordKindReportsInvalidRecord()
        {
            var record = new FireSaveRecord { Kind = (FireSaveKind)200, Phase = FirePhase.Burning };
            var encoded = FireSaveCodec.Encode(new[] { record });
            Assert.That(() => FireSaveCodec.Decode(encoded),
                Throws.TypeOf<FormatException>().With.Message.EqualTo("Fire save record has an unknown kind or phase."));
        }
    }

    [TestFixture] // Unity's bundled NUnit has no NonParallelizable; its runner is serial anyway.
    public sealed class FireCacheMutationTests
    {
        [SetUp]
        public void SetUp() => FireSaveCache.Clear();

        [TearDown]
        public void TearDown() => FireSaveCache.Clear();

        private static FireSaveRecord Record(FireSaveKind kind, string id, float x)
        {
            return new FireSaveRecord { Kind = kind, StructureId = id, X = x };
        }

        [Test]
        public void Set_NullStartsAnEmptyLoadGeneration()
        {
            FireSaveCache.Put(Record(FireSaveKind.Structure, "oven", 1f));
            var generation = FireSaveCache.Generation;
            FireSaveCache.Set(null);
            Assert.That(FireSaveCache.Generation, Is.EqualTo(generation + 1));
            Assert.That(FireSaveCache.Count, Is.Zero);
        }

        [Test]
        public void Put_DeduplicatesOnlyIdentifiedStructures()
        {
            var free = Record(FireSaveKind.FreeStanding, "oven", 1f);
            var structure = Record(FireSaveKind.Structure, "oven", 2f);
            FireSaveCache.Put(free);
            FireSaveCache.Put(structure);
            FireSaveCache.Put(free);
            structure.X = 3f;
            FireSaveCache.Put(structure);

            Assert.That(FireSaveCache.Count, Is.EqualTo(3));
            Assert.That(FireSaveCache.TryTake("oven", out var restored), Is.True);
            Assert.That(restored, Is.EqualTo(structure));
        }

        [Test]
        public void CopyStructureRecords_NullDestinationLeavesTheStructureStaged()
        {
            FireSaveCache.Put(Record(FireSaveKind.Structure, "oven", 2f));
            FireSaveCache.CopyStructureRecords(null);
            Assert.That(FireSaveCache.Count, Is.EqualTo(1));
        }

        [Test]
        public void CopyStructureRecords_FreeRecordWithMatchingKeyDoesNotHideTheStructure()
        {
            var free = Record(FireSaveKind.FreeStanding, "oven", 1f);
            var structure = Record(FireSaveKind.Structure, "oven", 2f);
            FireSaveCache.Put(structure);
            var output = new List<FireSaveRecord> { free };
            FireSaveCache.CopyStructureRecords(output);
            Assert.That(output, Is.EqualTo(new[] { free, structure }));
        }

        [Test]
        public void EmptyKeysCannotTakeOrRemoveUnidentifiedStructures()
        {
            FireSaveCache.Put(Record(FireSaveKind.Structure, null, 2f));
            Assert.That(FireSaveCache.Remove(null), Is.False);
            Assert.That(FireSaveCache.TryTake(string.Empty, out _), Is.False);
            Assert.That(FireSaveCache.Count, Is.EqualTo(1));
        }

        [Test]
        public void Remove_LeavesFreeRecordWithMatchingKeyAvailableForSpawn()
        {
            var free = Record(FireSaveKind.FreeStanding, "oven", 1f);
            FireSaveCache.Set(new[] { free, Record(FireSaveKind.Structure, "oven", 2f) });
            Assert.That(FireSaveCache.Remove("oven"), Is.True);
            var spawns = new List<FireSaveRecord>();
            Assert.That(FireSaveCache.TakeFreeStanding(spawns), Is.EqualTo(1));
            Assert.That(spawns, Is.EqualTo(new[] { free }));
        }

        [Test]
        public void TakeFreeStanding_MovesAdjacentFiresInOrderAndLeavesStructuresStaged()
        {
            var first = Record(FireSaveKind.FreeStanding, null, 1f);
            var second = Record(FireSaveKind.FreeStanding, null, 2f);
            var structure = Record(FireSaveKind.Structure, "oven", 3f);
            FireSaveCache.Set(new[] { first, second, structure });
            var spawns = new List<FireSaveRecord>();
            Assert.That(FireSaveCache.TakeFreeStanding(spawns), Is.EqualTo(2));
            Assert.That(spawns, Is.EqualTo(new[] { first, second }));
            Assert.That(FireSaveCache.TryTake("oven", out var remaining), Is.True);
            Assert.That(remaining, Is.EqualTo(structure));
            Assert.That(FireSaveCache.Count, Is.Zero);
        }
    }
}
