// Decision 5: a population person maps to the profile fields; a failed lookup and a c: key stay civilian.
using NUnit.Framework;
using Zombera.Factions;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class CrowdNpcProfileSourceTests
    {
        private sealed class FakeLookup : ICrowdPersonLookup
        {
            private readonly bool _found;
            private readonly CrowdPersonFacts _facts;

            public FakeLookup(bool found, CrowdPersonFacts facts)
            {
                _found = found;
                _facts = facts;
            }

            public bool TryGetPerson(int personId, out CrowdPersonFacts facts)
            {
                facts = _found ? _facts : default(CrowdPersonFacts);
                return _found;
            }
        }

        private static CrowdNpcProfileSource Source(ICrowdPersonLookup lookup)
        {
            return new CrowdNpcProfileSource(NamePoolsForTests.Create(), () => 1234, lookup);
        }

        private static CrowdPersonFacts PoliceFact(int personId)
        {
            return new CrowdPersonFacts(personId, "Deadspring", "HumanFemale", true, 3, 0);
        }

        [Test]
        public void PersonFactsMapToTheProfileFields()
        {
            var key = NpcKey.Person(42);
            var source = Source(new FakeLookup(true, PoliceFact(42)));

            Assert.IsTrue(source.TryGetProfile(key, out var profile));
            Assert.AreEqual(key, profile.Key);
            Assert.AreEqual(42, profile.PersonId);
            Assert.AreEqual(NpcSeedSource.Population, profile.SeedSource);
            Assert.AreEqual("civilians", profile.Faction);
            Assert.AreEqual("Deadspring", profile.HomePlace);
            Assert.AreEqual(85, profile.Wealth, "HouseholdWealth.Wealthy maps to the top profile band");
            Assert.AreEqual("police", profile.Occupation);
            Assert.AreEqual("government", profile.FactionId, "police are government, not survivors");
            Assert.AreEqual(FactionTierIds.PoliceOfficer, profile.BaseTierId);
            Assert.IsFalse(string.IsNullOrEmpty(profile.FirstName));
            Assert.IsFalse(string.IsNullOrEmpty(profile.LastName));
        }

        [Test]
        public void NonPoliceKeepsTheGeneratedCivilianOccupation()
        {
            var key = NpcKey.Person(43);
            var facts = new CrowdPersonFacts(43, "Deadspring", "HumanMale", false, 1, 0);
            var source = Source(new FakeLookup(true, facts));

            Assert.IsTrue(source.TryGetProfile(key, out var profile));
            Assert.AreNotEqual("police", profile.Occupation);
            Assert.AreEqual(35, profile.Wealth);
            Assert.AreEqual("survivor.neutral", profile.FactionId);
            Assert.AreEqual(FactionTierIds.SurvivorGroup, profile.BaseTierId);
            Assert.AreEqual(NpcSeedSource.Population, profile.SeedSource);
        }

        [Test]
        public void FailedPersonLookupGivesACivilianNotASurvivor()
        {
            var key = NpcKey.Person(999);
            var source = Source(new FakeLookup(false, default(CrowdPersonFacts)));

            Assert.IsTrue(source.TryGetProfile(key, out var profile));
            Assert.AreEqual(-1, profile.PersonId, "a gone person must not claim an id");
            Assert.AreEqual(NpcSeedSource.Crowd, profile.SeedSource);
            Assert.AreNotEqual(NpcSeedSource.Survivor, profile.SeedSource);
            Assert.AreEqual("civilians", profile.Faction);
            Assert.AreEqual(CrowdNpcProfileSource.NeutralHome, profile.HomePlace);
        }

        [Test]
        public void CrowdKeyGivesACivilianWithNoPersonId()
        {
            var key = NpcKey.Crowd(7);
            var source = Source(null);

            Assert.IsTrue(source.TryGetProfile(key, out var profile));
            Assert.AreEqual(-1, profile.PersonId);
            Assert.AreEqual(NpcSeedSource.Crowd, profile.SeedSource);
            Assert.AreEqual("civilians", profile.Faction);
            Assert.AreEqual(CrowdNpcProfileSource.NeutralHome, profile.HomePlace);
            Assert.AreEqual(key, profile.Key);
            Assert.AreEqual("survivor.neutral", profile.FactionId);
            Assert.AreEqual(FactionTierIds.SurvivorGroup, profile.BaseTierId);
        }

        [Test]
        public void NullLookupDoesNotThrow()
        {
            var source = Source(null);
            Assert.DoesNotThrow(() => source.TryGetProfile(NpcKey.Person(5), out _));
        }

        [Test]
        public void GenerationIsStableForTheSameKeyAndSeed()
        {
            var key = NpcKey.Crowd(9);
            var first = Source(null);
            var second = Source(null);

            Assert.IsTrue(first.TryGetProfile(key, out var a));
            Assert.IsTrue(second.TryGetProfile(key, out var b));
            Assert.AreEqual(a.FirstName, b.FirstName);
            Assert.AreEqual(a.LastName, b.LastName);
            Assert.AreEqual(a.Age, b.Age);
            Assert.AreEqual(a.Traits.Length, b.Traits.Length);
        }
    }
}
