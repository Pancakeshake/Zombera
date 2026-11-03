// Scope: save round trip, clear-on-restore and dropped-row accounting.
using NUnit.Framework;

namespace Zombera.Prison.Tests
{
    /// <summary>Capture and restore must lose nothing that resolves, and must clear first.</summary>
    public sealed class PrisonSaveMapperTests
    {
        [Test]
        public void Capture_KnownZeroRows()
        {
            var data = PrisonSaveMapper.Capture(new PrisonBook());
            Assert.That(data, Is.Not.Null);
            Assert.That(data.version, Is.EqualTo(1));
            Assert.That(data.prisoners.Length, Is.EqualTo(0));
            Assert.That(data.sentences.Length, Is.EqualTo(0));
        }

        [Test]
        public void RoundTrip_ThreePrisonersAndTwoSentences()
        {
            var book = new PrisonBook();
            var first = Record(PrisonerKey.Person(1), HoldSiteKind.PlayerBase, 42UL, 7L, RestraintQuality.Q1);
            first.Hunger01 = 0.125f;
            first.Mood01 = 0.25f;
            first.Resistance = 30.5f;
            first.HpFraction = 0.9f;
            first.InjuryHp = 0.05f;
            first.HoursHeld = 12.5f;
            first.LastFedDay = 3;
            first.EscapeCooldownUntilHour = 123.5;
            first.Labour = true;
            first.Awake = false;
            first.KnownBounty = 500L;

            var second = Record(
                new PrisonerKey(PrisonerKind.Person, ulong.MaxValue, ulong.MaxValue),
                HoldSiteKind.GovernmentSite,
                ulong.MaxValue,
                long.MaxValue,
                RestraintQuality.Q3);
            second.Resistance = 0f;

            var third = Record(PrisonerKey.Person(3), HoldSiteKind.FactionSite, 9UL, -4L, RestraintQuality.Q0);
            third.KnownBounty = -25L;
            third.Mood01 = 1f;

            Assert.That(book.Add(first), Is.True);
            Assert.That(book.Add(second), Is.True);
            Assert.That(book.Add(third), Is.True);

            var sentenceA = Sentence(PrisonerKey.Person(11), ulong.MaxValue, long.MinValue, 500.25, 0.0);
            var sentenceB = Sentence(
                new PrisonerKey(PrisonerKind.SquadMember, ulong.MaxValue, 1UL),
                77UL,
                -3L,
                0.0,
                99.5);
            Assert.That(book.AddSentence(sentenceA), Is.True);
            Assert.That(book.AddSentence(sentenceB), Is.True);

            var data = PrisonSaveMapper.Capture(book);
            var restored = new PrisonBook();
            var dropped = PrisonSaveMapper.Restore(restored, data, null, null);

            Assert.That(dropped, Is.EqualTo(0));
            Assert.That(restored.Count, Is.EqualTo(3));
            Assert.That(restored.SentenceCount, Is.EqualTo(2));

            AssertRecordEqual(first, restored.At(0));
            AssertRecordEqual(second, restored.At(1));
            AssertRecordEqual(third, restored.At(2));
            AssertSentenceEqual(sentenceA, restored.SentenceAt(0));
            AssertSentenceEqual(sentenceB, restored.SentenceAt(1));
        }

        [Test]
        public void Restore_EmptyPayloadClearsLoadedBook()
        {
            var book = new PrisonBook();
            book.Add(Record(PrisonerKey.Person(1), HoldSiteKind.PlayerBase, 1UL, 1L, RestraintQuality.Q1));
            book.Add(Record(PrisonerKey.Person(2), HoldSiteKind.PlayerBase, 1UL, 2L, RestraintQuality.Q1));
            book.Add(Record(PrisonerKey.Person(3), HoldSiteKind.PlayerBase, 1UL, 3L, RestraintQuality.Q1));
            book.AddSentence(Sentence(PrisonerKey.Person(1), 1UL, 1L, 10.0, 0.0));
            book.AddSentence(Sentence(PrisonerKey.Person(2), 1UL, 2L, 20.0, 0.0));

            var dropped = PrisonSaveMapper.Restore(book, new PrisonSaveData(), null, null);

            Assert.That(dropped, Is.EqualTo(0));
            Assert.That(book.Count, Is.EqualTo(0));
            Assert.That(book.SentenceCount, Is.EqualTo(0));
        }

        [Test]
        public void Restore_NullPayloadClearsAndDropsNothing()
        {
            var book = new PrisonBook();
            book.Add(Record(PrisonerKey.Person(1), HoldSiteKind.PlayerBase, 1UL, 1L, RestraintQuality.Q1));
            book.AddSentence(Sentence(PrisonerKey.Person(2), 1UL, 2L, 20.0, 0.0));

            var dropped = PrisonSaveMapper.Restore(book, null, null, null);

            Assert.That(dropped, Is.EqualTo(0));
            Assert.That(book.Count, Is.EqualTo(0));
            Assert.That(book.SentenceCount, Is.EqualTo(0));
        }

        [Test]
        public void Restore_DropsUnresolvedKeyAndHoldRows()
        {
            var data = new PrisonSaveData();
            data.prisoners = new[]
            {
                Row(1, 10UL),
                Row(2, 999UL),
                Row(3, 10UL)
            };
            data.sentences = new[]
            {
                SentenceRow(4, 10UL),
                SentenceRow(5, 999UL)
            };

            var book = new PrisonBook();
            var dropped = PrisonSaveMapper.Restore(
                book,
                data,
                key => key != PrisonerKey.Person(3),
                (kind, siteId, anchor) => siteId != 999UL);

            Assert.That(dropped, Is.EqualTo(3));
            Assert.That(book.Count, Is.EqualTo(1));
            Assert.That(book.SentenceCount, Is.EqualTo(1));
            Assert.That(book.Contains(PrisonerKey.Person(1)), Is.True);
            Assert.That(book.Contains(PrisonerKey.Person(3)), Is.False);
            Assert.That(book.SentenceAt(0).Key, Is.EqualTo(PrisonerKey.Person(4)));
        }

        [Test]
        public void Restore_DropsMalformedHi()
        {
            var row = Row(7, 10UL);
            row.hi = "not-a-number";

            var data = new PrisonSaveData();
            data.prisoners = new[] { row };

            var book = new PrisonBook();
            var dropped = PrisonSaveMapper.Restore(book, data, null, null);

            Assert.That(dropped, Is.EqualTo(1));
            Assert.That(book.Count, Is.EqualTo(0));
        }

        [Test]
        public void Restore_DropsDuplicateRows()
        {
            var data = new PrisonSaveData();
            data.prisoners = new[] { Row(7, 10UL), Row(7, 10UL) };

            var book = new PrisonBook();
            var dropped = PrisonSaveMapper.Restore(book, data, null, null);

            Assert.That(dropped, Is.EqualTo(1));
            Assert.That(book.Count, Is.EqualTo(1));
        }

        private static PrisonerRecord Record(
            PrisonerKey key,
            HoldSiteKind site,
            ulong siteId,
            long holdPointId,
            RestraintQuality restraint)
        {
            return new PrisonerRecord
            {
                Key = key,
                HoldSite = site,
                HoldSiteId = siteId,
                HoldPointId = holdPointId,
                Restraint = restraint,
                Hunger01 = 0f,
                Mood01 = 0.5f,
                Resistance = 50f,
                HpFraction = 1f,
                InjuryHp = 0f,
                HoursHeld = 0f,
                LastFedDay = -1,
                EscapeCooldownUntilHour = 0.0,
                Labour = false,
                Awake = true,
                KnownBounty = 0L
            };
        }

        private static PrisonBook.SentenceRecord Sentence(
            PrisonerKey key,
            ulong siteId,
            long cellAnchor,
            double releaseAt,
            double cooldown)
        {
            return new PrisonBook.SentenceRecord
            {
                Key = key,
                GovernmentSiteId = siteId,
                CellAnchor = cellAnchor,
                ReleaseAtGameHour = releaseAt,
                EscapeCooldownUntilHour = cooldown
            };
        }

        private static PrisonerSaveRow Row(int personId, ulong siteId)
        {
            return new PrisonerSaveRow
            {
                kind = (int)PrisonerKind.Person,
                hi = "0",
                lo = personId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                holdSite = (int)HoldSiteKind.PlayerBase,
                holdSiteId = siteId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                holdPointId = personId,
                restraint = (int)RestraintQuality.Q1,
                hunger01 = 0.1f,
                mood01 = 0.4f,
                resistance = 25f,
                hpFraction = 0.8f,
                injuryHp = 0.02f,
                hoursHeld = 4f,
                lastFedDay = 1,
                escapeCooldownUntilHour = 30.0,
                labour = false,
                awake = true,
                knownBounty = 100L
            };
        }

        private static SentenceSaveRow SentenceRow(int personId, ulong siteId)
        {
            return new SentenceSaveRow
            {
                kind = (int)PrisonerKind.Person,
                hi = "0",
                lo = personId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                governmentSiteId = siteId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                cellAnchor = personId,
                releaseAtGameHour = 48.0,
                escapeCooldownUntilHour = 0.0
            };
        }

        private static void AssertRecordEqual(PrisonerRecord expected, PrisonerRecord actual)
        {
            Assert.That(actual.Key, Is.EqualTo(expected.Key));
            Assert.That(actual.HoldSite, Is.EqualTo(expected.HoldSite));
            Assert.That(actual.HoldSiteId, Is.EqualTo(expected.HoldSiteId));
            Assert.That(actual.HoldPointId, Is.EqualTo(expected.HoldPointId));
            Assert.That(actual.Restraint, Is.EqualTo(expected.Restraint));
            Assert.That(actual.Hunger01, Is.EqualTo(expected.Hunger01));
            Assert.That(actual.Mood01, Is.EqualTo(expected.Mood01));
            Assert.That(actual.Resistance, Is.EqualTo(expected.Resistance));
            Assert.That(actual.HpFraction, Is.EqualTo(expected.HpFraction));
            Assert.That(actual.InjuryHp, Is.EqualTo(expected.InjuryHp));
            Assert.That(actual.HoursHeld, Is.EqualTo(expected.HoursHeld));
            Assert.That(actual.LastFedDay, Is.EqualTo(expected.LastFedDay));
            Assert.That(actual.EscapeCooldownUntilHour, Is.EqualTo(expected.EscapeCooldownUntilHour));
            Assert.That(actual.Labour, Is.EqualTo(expected.Labour));
            Assert.That(actual.Awake, Is.EqualTo(expected.Awake));
            Assert.That(actual.KnownBounty, Is.EqualTo(expected.KnownBounty));
        }

        private static void AssertSentenceEqual(PrisonBook.SentenceRecord expected, PrisonBook.SentenceRecord actual)
        {
            Assert.That(actual.Key, Is.EqualTo(expected.Key));
            Assert.That(actual.GovernmentSiteId, Is.EqualTo(expected.GovernmentSiteId));
            Assert.That(actual.CellAnchor, Is.EqualTo(expected.CellAnchor));
            Assert.That(actual.ReleaseAtGameHour, Is.EqualTo(expected.ReleaseAtGameHour));
            Assert.That(actual.EscapeCooldownUntilHour, Is.EqualTo(expected.EscapeCooldownUntilHour));
        }
    }
}
