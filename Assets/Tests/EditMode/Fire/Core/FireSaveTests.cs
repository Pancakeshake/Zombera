// Scope: offline tests for the fire save codec and the save filter.
using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Zombera.Fire.Tests
{
    [TestFixture]
    public sealed class FireSaveTests
    {
        private static FireSaveRecord StructureRecord()
        {
            return new FireSaveRecord
            {
                Kind = FireSaveKind.Structure,
                StructureId = "structure-17",
                DefKey = "campfire",
                X = 1.5f,
                Y = 0.25f,
                Z = -3.75f,
                BurnEndGameHour = 12.5,
                RemainingSeconds = 0f,
                Phase = FirePhase.Burning,
            };
        }

        private static FireSaveRecord FreeRecord()
        {
            return new FireSaveRecord
            {
                Kind = FireSaveKind.FreeStanding,
                StructureId = null,
                DefKey = "molotov",
                X = -2f,
                Y = 0f,
                Z = 8f,
                BurnEndGameHour = 0.0,
                RemainingSeconds = 12.5f,
                Phase = FirePhase.Burning,
            };
        }

        [Test]
        public void Codec_RoundTripsStructureRecord()
        {
            var records = new List<FireSaveRecord> { StructureRecord() };

            var decoded = FireSaveCodec.Decode(FireSaveCodec.Encode(records));

            Assert.That(decoded.Count, Is.EqualTo(1));
            Assert.That(decoded[0].Kind, Is.EqualTo(FireSaveKind.Structure));
            Assert.That(decoded[0].StructureId, Is.EqualTo("structure-17"));
            Assert.That(decoded[0].DefKey, Is.EqualTo("campfire"));
            Assert.That(decoded[0].X, Is.EqualTo(1.5f).Within(1e-4f));
            Assert.That(decoded[0].Y, Is.EqualTo(0.25f).Within(1e-4f));
            Assert.That(decoded[0].Z, Is.EqualTo(-3.75f).Within(1e-4f));
            Assert.That(decoded[0].BurnEndGameHour, Is.EqualTo(12.5).Within(1e-9));
            Assert.That(decoded[0].RemainingSeconds, Is.EqualTo(0f).Within(1e-4f));
            Assert.That(decoded[0].Phase, Is.EqualTo(FirePhase.Burning));
        }

        [Test]
        public void Codec_RoundTripsNullStrings()
        {
            var records = new List<FireSaveRecord> { FreeRecord() };

            var decoded = FireSaveCodec.Decode(FireSaveCodec.Encode(records));

            Assert.That(decoded.Count, Is.EqualTo(1));
            Assert.That(decoded[0].StructureId == null, Is.True);
            Assert.That(decoded[0].DefKey, Is.EqualTo("molotov"));
            Assert.That(decoded[0].RemainingSeconds, Is.EqualTo(12.5f).Within(1e-4f));
        }

        [Test]
        public void Codec_NullDefKeyRoundTripsAsNull()
        {
            var record = StructureRecord();
            record.DefKey = null;
            var records = new List<FireSaveRecord> { record };

            var decoded = FireSaveCodec.Decode(FireSaveCodec.Encode(records));

            Assert.That(decoded[0].DefKey == null, Is.True);
        }

        [Test]
        public void Codec_MultipleRecordsKeepOrder()
        {
            var records = new List<FireSaveRecord> { StructureRecord(), FreeRecord() };

            var decoded = FireSaveCodec.Decode(FireSaveCodec.Encode(records));

            Assert.That(decoded.Count, Is.EqualTo(2));
            Assert.That(decoded[0].StructureId, Is.EqualTo("structure-17"));
            Assert.That(decoded[1].StructureId == null, Is.True);
        }

        [Test]
        public void Codec_EmptyListDecodesEmpty()
        {
            var records = new List<FireSaveRecord>();

            var encoded = FireSaveCodec.Encode(records);
            var decoded = FireSaveCodec.Decode(encoded);

            Assert.That(encoded.Length, Is.GreaterThan(0));
            Assert.That(decoded.Count, Is.EqualTo(0));
        }

        [Test]
        public void Codec_NullInput_ReturnsEmptyList()
        {
            var decoded = FireSaveCodec.Decode(null);

            Assert.That(decoded.Count, Is.EqualTo(0));
        }

        [Test]
        public void Codec_EmptyString_ReturnsEmptyList()
        {
            var decoded = FireSaveCodec.Decode(string.Empty);

            Assert.That(decoded.Count, Is.EqualTo(0));
        }

        [Test]
        public void Codec_UnknownVersionThrowsFormatException()
        {
            var payload = Convert.ToBase64String(new byte[] { 2 });

            Assert.Throws<FormatException>(() => FireSaveCodec.Decode(payload));
        }

        [Test]
        public void Codec_UnknownPhaseByteThrowsFormatException()
        {
            var bytes = Convert.FromBase64String(FireSaveCodec.Encode(new List<FireSaveRecord> { FreeRecord() }));
            // The phase is the record's last byte, just before the 12-byte spread trailer (seed + last step).
            bytes[bytes.Length - 13] = 201;

            Assert.Throws<FormatException>(() => FireSaveCodec.Decode(Convert.ToBase64String(bytes)));
        }

        [Test]
        public void ShouldSave_FreeStandingAboveTenSeconds()
        {
            var record = FreeRecord();
            record.RemainingSeconds = 10.5f;

            Assert.That(FireSaveRules.ShouldSave(in record, 0.0), Is.True);
        }

        [Test]
        public void ShouldSave_FreeStandingAtTenSeconds()
        {
            var record = FreeRecord();
            record.RemainingSeconds = 10f;

            Assert.That(FireSaveRules.ShouldSave(in record, 0.0), Is.False);
        }

        [Test]
        public void ShouldSave_FreeStandingBelowTenSeconds()
        {
            var record = FreeRecord();
            record.RemainingSeconds = 9f;

            Assert.That(FireSaveRules.ShouldSave(in record, 0.0), Is.False);
        }

        [Test]
        public void ShouldSave_StructureBurningNotExpired()
        {
            var record = StructureRecord();
            record.BurnEndGameHour = 10.0;

            Assert.That(FireSaveRules.ShouldSave(in record, 5.0), Is.True);
        }

        [Test]
        public void ShouldSave_StructureExpired()
        {
            var record = StructureRecord();
            record.BurnEndGameHour = 10.0;

            Assert.That(FireSaveRules.ShouldSave(in record, 11.0), Is.False);
        }

        [Test]
        public void ShouldSave_StructureOut()
        {
            var record = StructureRecord();
            record.Phase = FirePhase.Out;

            Assert.That(FireSaveRules.ShouldSave(in record, 0.0), Is.False);
        }

        [Test]
        public void ShouldSave_StructureIgniting()
        {
            var record = StructureRecord();
            record.Phase = FirePhase.Igniting;
            record.BurnEndGameHour = 10.0;

            Assert.That(FireSaveRules.ShouldSave(in record, 5.0), Is.True);
        }

        [Test]
        public void ShouldSave_PermanentStructureWithNoClock()
        {
            var record = StructureRecord();
            record.BurnEndGameHour = 0.0;

            Assert.That(FireSaveRules.ShouldSave(in record, 1000.0), Is.True);
        }
    }
}
