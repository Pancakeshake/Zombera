// Scope: value semantics, person widening and the stable text form of PrisonerKey.
using NUnit.Framework;

namespace Zombera.Prison.Tests
{
    /// <summary>Prisoner keys must compare and hash by value and print stably for logs.</summary>
    public sealed class PrisonerKeyTests
    {
        [Test]
        public void Person_WidensIdIntoLo()
        {
            var key = PrisonerKey.Person(7);
            Assert.That(key.Kind, Is.EqualTo(PrisonerKind.Person));
            Assert.That(key.Hi, Is.EqualTo(0UL));
            Assert.That(key.Lo, Is.EqualTo(7UL));
            Assert.That(key.ToString(), Is.EqualTo("person:7"));
        }

        [Test]
        public void Person_NegativeIdWidensThroughUint()
        {
            var key = PrisonerKey.Person(-1);
            Assert.That(key.Lo, Is.EqualTo(4294967295UL));
            Assert.That(key.ToString(), Is.EqualTo("person:4294967295"));
        }

        [Test]
        public void SquadKey_PrintsBothHalvesInHex()
        {
            var key = new PrisonerKey(PrisonerKind.SquadMember, 0x0123456789ABCDEFUL, 0xFEDCBA9876543210UL);
            Assert.That(key.ToString(), Is.EqualTo("squad:0123456789abcdeffedcba9876543210"));
        }

        [Test]
        public void EqualityAndHash_FollowAllThreeParts()
        {
            var a = new PrisonerKey(PrisonerKind.SquadMember, 11UL, 22UL);
            var b = new PrisonerKey(PrisonerKind.SquadMember, 11UL, 22UL);
            var differentKind = new PrisonerKey(PrisonerKind.Person, 11UL, 22UL);
            var differentHi = new PrisonerKey(PrisonerKind.SquadMember, 12UL, 22UL);
            var differentLo = new PrisonerKey(PrisonerKind.SquadMember, 11UL, 23UL);

            Assert.That(a.Equals(b), Is.True);
            Assert.That(a == b, Is.True);
            Assert.That(a != b, Is.False);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(a.Equals(differentKind), Is.False);
            Assert.That(a.Equals(differentHi), Is.False);
            Assert.That(a.Equals(differentLo), Is.False);
            Assert.That(a != differentKind, Is.True);
        }

        [Test]
        public void EqualsObject_AcceptsBoxedKeyOnly()
        {
            var key = PrisonerKey.Person(3);
            object boxed = key;
            Assert.That(key.Equals(boxed), Is.True);
            Assert.That(key.Equals(null), Is.False);
            Assert.That(key.Equals("person:3"), Is.False);
        }
    }
}
