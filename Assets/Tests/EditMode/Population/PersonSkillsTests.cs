using System.Runtime.InteropServices;
using NUnit.Framework;
using Zombera.Core.Population;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     The deterministic, storage-free person roll: same (personId, worldSeed) gives the same block, the levels
    ///     stay inside their bands, exactly one or two skills are specialties, and an anonymous id rolls nothing.
    /// </summary>
    [TestFixture]
    public sealed class PersonSkillsTests
    {
        private const int Seed = 12345;

        [Test]
        public void SamePersonAndSeedRollTheSameBlock()
        {
            var first = PersonSkills.Roll(42, Seed);
            Assert.That(PersonSkills.Roll(42, Seed), Is.EqualTo(first), "the roll must be a pure function");
            Assert.That(PersonSkills.Roll(42, Seed + 1), Is.Not.EqualTo(first), "a different world re-rolls");
            Assert.That(PersonSkills.Roll(43, Seed), Is.Not.EqualTo(first), "a different person re-rolls");
        }

        [Test]
        public void DifferentPeopleGetDifferentBlocks()
        {
            var previous = PersonSkills.Roll(0, Seed);
            for (var person = 1; person < 256; person++)
            {
                var current = PersonSkills.Roll(person, Seed);
                Assert.That(current, Is.Not.EqualTo(previous), "person " + person);
                previous = current;
            }
        }

        [Test]
        public void AnonymousPersonRollsAnEmptyBlock()
        {
            var block = PersonSkills.Roll(-1, Seed);
            Assert.That(block.IsEmpty, Is.True, "personId -1 means 'not from the population layer'");
            for (var key = -1; key <= PersonStatKeys.MaxKey; key++)
            {
                Assert.That(block[key], Is.Zero, "key " + key);
            }

            Assert.That(PersonSkills.Roll(int.MinValue, Seed).IsEmpty, Is.True, "every negative id is anonymous");
        }

        [Test]
        public void EveryRolledLevelIsInRangeAndOnlyRolledKeysAreNonZero()
        {
            for (var person = 0; person < 200; person++)
            {
                var block = PersonSkills.Roll(person, Seed);
                for (var key = -2; key < PersonStatKeys.SlotCount + 2; key++)
                {
                    var level = block[key];
                    if (!PersonStatKeys.IsRollable(key))
                    {
                        Assert.That(level, Is.Zero, "person " + person + " key " + key);
                        continue;
                    }

                    Assert.That(level, Is.InRange(1, PersonStatKeys.MaxLevel), "person " + person + " key " + key);
                }
            }
        }

        [Test]
        public void EveryPersonHasOneOrTwoSpecialties()
        {
            for (var person = 0; person < 2000; person++) AssertSpecialtyBands(PersonSkills.Roll(person, Seed), person);
        }

        [Test]
        public void AttributesStayCentredMidRange()
        {
            for (var person = 0; person < 500; person++)
            {
                var block = PersonSkills.Roll(person, Seed);
                for (var i = 0; i < PersonStatKeys.Count; i++)
                {
                    var spec = PersonStatKeys.Spec(i);
                    if (spec.Tier != PersonStatTier.Attribute) continue;
                    Assert.That(block[spec.Key], Is.InRange(PersonSkills.MinAttributeLevel,
                        PersonSkills.MaxAttributeLevel), "person " + person + " " + spec.Name);
                }
            }
        }

        [Test]
        public void DistributionOverTenThousandPeopleSkewsLowAndKeepsAttributesCentred()
        {
            long normalTotal = 0;
            long normalCount = 0;
            long specialtyTotal = 0;
            long specialtyCount = 0;
            long attributeTotal = 0;
            long attributeCount = 0;
            for (var person = 0; person < 10000; person++)
            {
                var block = PersonSkills.Roll(person, Seed);
                for (var i = 0; i < PersonStatKeys.Count; i++)
                {
                    var spec = PersonStatKeys.Spec(i);
                    var level = block[spec.Key];
                    if (spec.Tier == PersonStatTier.Attribute)
                    {
                        attributeTotal += level;
                        attributeCount++;
                    }
                    else if (level >= PersonSkills.MinSpecialtyLevel)
                    {
                        specialtyTotal += level;
                        specialtyCount++;
                    }
                    else
                    {
                        normalTotal += level;
                        normalCount++;
                    }
                }
            }

            var normalMean = normalTotal / (double)normalCount;
            var specialtyMean = specialtyTotal / (double)specialtyCount;
            var attributeMean = attributeTotal / (double)attributeCount;

            Assert.That(normalMean, Is.LessThan(30.0), "non-specialty skills must read as mostly low");
            Assert.That(normalMean, Is.GreaterThan(5.0), "the low band must still be rolled, not stuck at 1");
            Assert.That(specialtyMean, Is.InRange(55.0, 75.0), "specialties sit across 40..90");
            Assert.That(attributeMean, Is.InRange(48.0, 52.0), "attributes centre at 50");
        }

        [Test]
        public void OverridesReplaceOnlyTheKeysTheyKnow()
        {
            var overrides = new FixedOverrides(PersonStatKeys.Perception, 99);
            var rolled = PersonSkills.Roll(7, Seed);
            var overridden = PersonSkills.Roll(7, Seed, overrides);

            Assert.That(overridden[PersonStatKeys.Perception], Is.EqualTo(99));
            Assert.That(overridden[PersonStatKeys.Strength], Is.EqualTo(rolled[PersonStatKeys.Strength]),
                "a key the overrides do not name keeps its roll");
            Assert.That(PersonSkills.Roll(-1, Seed, overrides).IsEmpty, Is.True, "overrides never invent a person");
        }

        [Test]
        public void WithLevelClampsAndIgnoresAnOutOfRangeKey()
        {
            var block = PersonSkills.Roll(3, Seed);
            var high = block.WithLevel(PersonStatKeys.Toughness, 500);
            Assert.That(high[PersonStatKeys.Toughness], Is.EqualTo(PersonStatKeys.MaxLevel));
            Assert.That(high.WithLevel(PersonStatKeys.Toughness, -5)[PersonStatKeys.Toughness], Is.Zero);
            Assert.That(block.WithLevel(PersonStatKeys.SlotCount, 50), Is.EqualTo(block));
            Assert.That(block.WithLevel(-1, 50), Is.EqualTo(block));
        }

        [Test]
        public void BlockIsThirtyTwoBytesWithHeadroomOverTheLargestKey()
        {
            Assert.That(Marshal.SizeOf(typeof(PersonSkillBlock)), Is.EqualTo(32));
            Assert.That(PersonStatKeys.SlotCount % 8, Is.Zero, "one byte per slot needs whole words");
            Assert.That(PersonStatKeys.SlotCount, Is.GreaterThan(PersonStatKeys.MaxKey),
                "appending a key needs no storage change until the slot count");
        }

        [Test]
        public void ModelForwarderUsesTheSharedSeed()
        {
            Assert.That(PopulationIds.PersonSeed(Seed, 77), Is.EqualTo(PersonSeed.Of(Seed, 77)),
                "PopulationIds.PersonSeed must forward to the one shared helper");
        }

        private static void AssertSpecialtyBands(PersonSkillBlock block, int person)
        {
            var specialties = 0;
            var normal = 0;
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (spec.Tier != PersonStatTier.Skill) continue;

                var level = block[spec.Key];
                if (level >= PersonSkills.MinSpecialtyLevel)
                {
                    Assert.That(level, Is.InRange(PersonSkills.MinSpecialtyLevel, PersonSkills.MaxSpecialtyLevel),
                        "person " + person + " " + spec.Name);
                    specialties++;
                }
                else
                {
                    Assert.That(level, Is.InRange(PersonSkills.MinSkillLevel, PersonSkills.MaxNormalSkillLevel),
                        "person " + person + " " + spec.Name);
                    normal++;
                }
            }

            Assert.That(specialties, Is.InRange(PersonSkills.MinSpecialties, PersonSkills.MaxSpecialties),
                "person " + person + " specialty count");
            Assert.That(normal, Is.EqualTo(PersonStatKeys.CountOf(PersonStatTier.Skill) - specialties),
                "person " + person + " every non-specialty skill is in the low band");
        }

        private sealed class FixedOverrides : IPersonSkillOverrides
        {
            private readonly int _key;
            private readonly int _level;

            public FixedOverrides(int key, int level)
            {
                _key = key;
                _level = level;
            }

            public bool TryGetLevel(int personId, int key, out int level)
            {
                level = _level;
                return key == _key;
            }
        }
    }
}
