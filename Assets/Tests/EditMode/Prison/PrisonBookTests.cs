// Scope: prisoner and sentence storage, swap-remove correctness and due collection.
using System.Collections.Generic;
using NUnit.Framework;

namespace Zombera.Prison.Tests
{
    /// <summary>The book is the save-order store behind every prison.</summary>
    public sealed class PrisonBookTests
    {
        private static PrisonerRecord Prisoner(int id, float resistance)
        {
            return new PrisonerRecord
            {
                Key = PrisonerKey.Person(id),
                HoldSite = HoldSiteKind.PlayerBase,
                HoldSiteId = 10UL,
                HoldPointId = id,
                Resistance = resistance,
                Awake = true
            };
        }

        [Test]
        public void Add_RefusesSquadMembersAndDuplicates()
        {
            var book = new PrisonBook();
            var squad = Prisoner(1, 10f);
            squad.Key = new PrisonerKey(PrisonerKind.SquadMember, 1UL, 2UL);
            Assert.That(book.Add(squad), Is.False);
            Assert.That(book.Count, Is.EqualTo(0));

            Assert.That(book.Add(Prisoner(1, 10f)), Is.True);
            Assert.That(book.Add(Prisoner(1, 20f)), Is.False);
            Assert.That(book.Count, Is.EqualTo(1));
        }

        [Test]
        public void Remove_SwapRemovesAndKeepsLookupsRight()
        {
            var book = new PrisonBook();
            book.Add(Prisoner(1, 10f));
            book.Add(Prisoner(2, 20f));
            book.Add(Prisoner(3, 30f));

            Assert.That(book.Remove(PrisonerKey.Person(1)), Is.True);
            Assert.That(book.Count, Is.EqualTo(2));
            Assert.That(book.Contains(PrisonerKey.Person(1)), Is.False);

            int index;
            Assert.That(book.TryGetIndex(PrisonerKey.Person(3), out index), Is.True);
            Assert.That(book.At(index).Key, Is.EqualTo(PrisonerKey.Person(3)));
            Assert.That(book.At(index).Resistance, Is.EqualTo(30f));

            Assert.That(book.TryGetIndex(PrisonerKey.Person(2), out index), Is.True);
            Assert.That(book.At(index).Key, Is.EqualTo(PrisonerKey.Person(2)));
            Assert.That(book.Remove(PrisonerKey.Person(99)), Is.False);
        }

        [Test]
        public void At_ReturnsWritableRef()
        {
            var book = new PrisonBook();
            book.Add(Prisoner(1, 10f));
            book.At(0).Resistance = 77f;
            Assert.That(book.At(0).Resistance, Is.EqualTo(77f));
            Assert.That(book.TryGetIndex(PrisonerKey.Person(1), out var index), Is.True);
            Assert.That(index, Is.EqualTo(0));
        }

        [Test]
        public void Clear_EmptiesPrisonersAndSentences()
        {
            var book = new PrisonBook();
            book.Add(Prisoner(1, 10f));
            book.AddSentence(Sentence(2, 50.0));
            book.Clear();
            Assert.That(book.Count, Is.EqualTo(0));
            Assert.That(book.SentenceCount, Is.EqualTo(0));
            Assert.That(book.Contains(PrisonerKey.Person(1)), Is.False);
        }

        [Test]
        public void Sentences_AddRemoveAndDuplicate()
        {
            var book = new PrisonBook();
            Assert.That(book.AddSentence(Sentence(5, 100.0)), Is.True);
            Assert.That(book.AddSentence(Sentence(5, 200.0)), Is.False);
            Assert.That(book.SentenceCount, Is.EqualTo(1));

            var record = book.SentenceAt(0);
            Assert.That(record.Key, Is.EqualTo(PrisonerKey.Person(5)));
            Assert.That(record.GovernmentSiteId, Is.EqualTo(900UL));
            Assert.That(record.CellAnchor, Is.EqualTo(4L));
            Assert.That(record.ReleaseAtGameHour, Is.EqualTo(100.0));
            Assert.That(record.EscapeCooldownUntilHour, Is.EqualTo(12.0));

            Assert.That(book.RemoveSentence(PrisonerKey.Person(5)), Is.True);
            Assert.That(book.SentenceCount, Is.EqualTo(0));
            Assert.That(book.RemoveSentence(PrisonerKey.Person(5)), Is.False);
        }

        [Test]
        public void CollectDue_AppendsDueKeysOnly()
        {
            var book = new PrisonBook();
            book.AddSentence(Sentence(1, 10.0));
            book.AddSentence(Sentence(2, 20.0));
            book.AddSentence(Sentence(3, 30.0));

            var due = new List<PrisonerKey>();
            Assert.That(book.CollectDue(20.0, due), Is.EqualTo(2));
            Assert.That(due.Count, Is.EqualTo(2));
            Assert.That(due.Contains(PrisonerKey.Person(1)), Is.True);
            Assert.That(due.Contains(PrisonerKey.Person(2)), Is.True);
            Assert.That(book.SentenceCount, Is.EqualTo(3), "collecting never removes");

            var later = new List<PrisonerKey>();
            Assert.That(book.CollectDue(5.0, later), Is.EqualTo(0));
            Assert.That(book.CollectDue(100.0, later), Is.EqualTo(3));
        }

        [Test]
        public void Sentences_SwapRemoveKeepsRemainingSentences()
        {
            var book = new PrisonBook();
            book.AddSentence(Sentence(1, 10.0));
            book.AddSentence(Sentence(2, 20.0));
            book.AddSentence(Sentence(3, 30.0));

            Assert.That(book.RemoveSentence(PrisonerKey.Person(1)), Is.True);
            Assert.That(book.SentenceCount, Is.EqualTo(2));

            var due = new List<PrisonerKey>();
            Assert.That(book.CollectDue(100.0, due), Is.EqualTo(2));
            Assert.That(due.Contains(PrisonerKey.Person(2)), Is.True);
            Assert.That(due.Contains(PrisonerKey.Person(3)), Is.True);
        }

        private static PrisonBook.SentenceRecord Sentence(int personId, double releaseAt)
        {
            return new PrisonBook.SentenceRecord
            {
                Key = PrisonerKey.Person(personId),
                GovernmentSiteId = 900UL,
                CellAnchor = 4L,
                ReleaseAtGameHour = releaseAt,
                EscapeCooldownUntilHour = 12.0
            };
        }
    }
}
