using System.Runtime.InteropServices;
using NUnit.Framework;
using Zombera.Core.Population;
using Zombera.World.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     The deterministic, storage-free person roll: same (personId, worldSeed) gives the same block, attributes
    ///     roll 1-10, every rolled skill starts at level 1, and an anonymous id rolls nothing.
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
        public void EveryRolledSkillIsLevelOne()
        {
            for (var person = 0; person < 2000; person++)
            {
                var block = PersonSkills.Roll(person, Seed);
                for (var i = 0; i < PersonStatKeys.Count; i++)
                {
                    var spec = PersonStatKeys.Spec(i);
                    if (spec.Tier != PersonStatTier.Skill || !spec.Rolled) continue;
                    Assert.That(block[spec.Key], Is.EqualTo(PersonSkills.MinSkillLevel),
                        "person " + person + " " + spec.Name);
                }
            }
        }

        [Test]
        public void AttributesRollOneToTenSkewedLow()
        {
            long total = 0;
            long count = 0;
            long tens = 0;
            for (var person = 0; person < 10000; person++)
            {
                var block = PersonSkills.Roll(person, Seed);
                for (var i = 0; i < PersonStatKeys.Count; i++)
                {
                    var spec = PersonStatKeys.Spec(i);
                    if (spec.Tier != PersonStatTier.Attribute) continue;

                    var level = block[spec.Key];
                    Assert.That(level, Is.InRange(PersonSkills.MinAttributeLevel,
                        PersonSkills.MaxAttributeLevel), "person " + person + " " + spec.Name);
                    total += level;
                    count++;
                    if (level == PersonSkills.MaxAttributeLevel) tens++;
                }
            }

            var mean = total / (double)count;
            var tenShare = tens / (double)count;
            Assert.That(mean, Is.InRange(3.3, 4.3), "the lower of two 1..10 draws has mean about 3.85");
            Assert.That(tenShare, Is.LessThan(0.03), "a 10 needs both draws to be 10");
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

            var driving = PersonSkills.Roll(7, Seed, new FixedOverrides(PersonStatKeys.Driving, 77));
            Assert.That(driving[PersonStatKeys.Driving], Is.EqualTo(PersonSkills.MaxSpecialtyLevel),
                "an override may still set the non-rolled Driving key, clamped to the skill cap");
            Assert.That(driving[PersonStatKeys.Perception], Is.EqualTo(rolled[PersonStatKeys.Perception]),
                "setting Driving must not disturb the rolled keys");
        }

        [Test]
        public void OverrideAboveTheCapIsClampedForSkillsOnly()
        {
            var skill = PersonSkills.Roll(7, Seed, new FixedOverrides(PersonStatKeys.Melee, 80));
            var attribute = PersonSkills.Roll(7, Seed, new FixedOverrides(PersonStatKeys.Strength, 70));

            Assert.That(skill[PersonStatKeys.Melee], Is.EqualTo(PersonSkills.MaxSpecialtyLevel),
                "a skill override is capped at 50");
            Assert.That(attribute[PersonStatKeys.Strength], Is.EqualTo(70),
                "an attribute override is not capped");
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
        public void BlockIsSixtyFourBytesWithHeadroomOverTheLargestKey()
        {
            Assert.That(Marshal.SizeOf(typeof(PersonSkillBlock)), Is.EqualTo(64));
            Assert.That(PersonStatKeys.SlotCount % 8, Is.Zero, "one byte per slot needs whole words");
            Assert.That(PersonStatKeys.SlotCount, Is.GreaterThan(PersonStatKeys.MaxKey),
                "appending a key needs no storage change until the slot count");
        }

        [Test]
        public void RollHashIsFrozenAcrossTheTableAppend()
        {
            // Obtained with DayOneDump --roll on feat/skills-xp-curve after Q12 (attributes 1-10).
            // This also guards the stream: a non-rolled row consumes no value, so appending one must not move it.
            const ulong baselineHash = 12613182727699592888UL;
            var hash = 14695981039346656037UL;

            foreach (var seed in new[] { 1, 7, 42 })
            {
                for (var person = 0; person < 5000; person++)
                {
                    var block = PersonSkills.Roll(person, seed);
                    for (var key = 0; key <= 23; key++)
                    {
                        hash = Fnv1a(hash, (byte)key);
                        hash = Fnv1a(hash, (byte)block[key]);
                    }
                }
            }

            Assert.That(hash, Is.EqualTo(baselineHash),
                "the person roll changed for keys 0-23; appending non-rolled rows must consume no stream value");
        }

        [Test]
        public void ModelForwarderUsesTheSharedSeed()
        {
            Assert.That(PopulationIds.PersonSeed(Seed, 77), Is.EqualTo(PersonSeed.Of(Seed, 77)),
                "PopulationIds.PersonSeed must forward to the one shared helper");
        }

        private static ulong Fnv1a(ulong hash, byte value)
        {
            hash ^= value;
            return hash * 1099511628211UL;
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
