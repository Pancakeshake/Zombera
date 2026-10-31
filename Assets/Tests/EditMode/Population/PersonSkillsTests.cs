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

        private static readonly int[] IdentitySeeds = { 1, 12345 };

        // The PRE-change table, hard-coded verbatim so the identity test cannot silently follow a production
        // edit: keys 0-21 (no 5, the retired Toughness slot), 16 rolled skills, in ascending key order.
        private const int ReferenceOldSkillCount = 16;

        private static readonly ReferenceRow[] ReferenceOldTable =
        {
            new ReferenceRow(0, false),
            new ReferenceRow(1, true),
            new ReferenceRow(2, true),
            new ReferenceRow(3, true),
            new ReferenceRow(4, true),
            new ReferenceRow(6, false),
            new ReferenceRow(7, false),
            new ReferenceRow(8, false),
            new ReferenceRow(9, true),
            new ReferenceRow(10, true),
            new ReferenceRow(11, false),
            new ReferenceRow(12, true),
            new ReferenceRow(13, true),
            new ReferenceRow(14, true),
            new ReferenceRow(15, true),
            new ReferenceRow(16, true),
            new ReferenceRow(17, true),
            new ReferenceRow(18, true),
            new ReferenceRow(19, true),
            new ReferenceRow(20, true),
            new ReferenceRow(21, true)
        };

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
                    if (!spec.Rolled) continue;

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
        public void AppendingDrivingLeavesEveryExistingRolledLevelUnchanged()
        {
            for (var s = 0; s < IdentitySeeds.Length; s++)
            {
                var worldSeed = IdentitySeeds[s];
                for (var person = 0; person < 10000; person++)
                {
                    var block = PersonSkills.Roll(person, worldSeed);
                    var reference = ReferenceRoll(person, worldSeed);
                    AssertSameRolledLevels(block, reference, person, worldSeed);
                    Assert.That(block[PersonStatKeys.Driving],
                        Is.EqualTo(default(PersonSkillBlock)[PersonStatKeys.Driving]),
                        "person " + person + " seed " + worldSeed + ": Driving must keep the block default");
                }
            }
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
            Assert.That(driving[PersonStatKeys.Driving], Is.EqualTo(77),
                "an override may still set the non-rolled Driving key");
            Assert.That(driving[PersonStatKeys.Perception], Is.EqualTo(rolled[PersonStatKeys.Perception]),
                "setting Driving must not disturb the rolled keys");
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
            // Obtained by running this exact loop against f92de5daa with DayOneDump --roll.
            const ulong baselineHash = 11542255209877004589UL;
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

        private static void AssertSpecialtyBands(PersonSkillBlock block, int person)
        {
            var specialties = 0;
            var normal = 0;
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (spec.Tier != PersonStatTier.Skill || !spec.Rolled) continue;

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
            Assert.That(normal, Is.EqualTo(PersonStatKeys.CountRolled(PersonStatTier.Skill) - specialties),
                "person " + person + " every non-specialty rolled skill is in the low band");
        }

        // ── A self-contained copy of the PRE-change roll. It deliberately does not read PersonSkills' constants
        //    or table: only PersonSeed.Of and the storage type are shared, so a future production edit cannot
        //    silently redefine the reference the identity test compares against. ──────────────────────────────

        private static void AssertSameRolledLevels(
            PersonSkillBlock actual, PersonSkillBlock reference, int personId, int worldSeed)
        {
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (spec.Key == PersonStatKeys.Driving) continue;
                Assert.That(actual[spec.Key], Is.EqualTo(reference[spec.Key]),
                    "person " + personId + " seed " + worldSeed + " key " + spec.Name);
            }
        }

        private static PersonSkillBlock ReferenceRoll(int personId, int worldSeed)
        {
            var state = PersonSeed.Of(worldSeed, personId);
            var specialtyCount = 1 + (int)(ReferenceNext(ref state) % 2UL);
            var firstSpecialty = ReferencePickSkillOrdinal(ref state, -1);
            var secondSpecialty = specialtyCount > 1 ? ReferencePickSkillOrdinal(ref state, firstSpecialty) : -1;
            return ReferenceBuildBlock(ref state, firstSpecialty, secondSpecialty);
        }

        private static PersonSkillBlock ReferenceBuildBlock(
            ref ulong state, int firstSpecialty, int secondSpecialty)
        {
            var block = default(PersonSkillBlock);
            var skillOrdinal = 0;
            for (var i = 0; i < ReferenceOldTable.Length; i++)
            {
                var row = ReferenceOldTable[i];
                if (!row.IsSkill)
                {
                    block = block.WithLevel(row.Key, ReferenceRollAttribute(ref state));
                    continue;
                }

                var isSpecialty = skillOrdinal == firstSpecialty || skillOrdinal == secondSpecialty;
                var level = isSpecialty ? ReferenceRollSpecialty(ref state) : ReferenceRollNormalSkill(ref state);
                block = block.WithLevel(row.Key, level);
                skillOrdinal++;
            }

            return block;
        }

        private static int ReferencePickSkillOrdinal(ref ulong state, int avoid)
        {
            if (avoid < 0) return (int)(ReferenceNext(ref state) % (ulong)ReferenceOldSkillCount);

            var pick = (int)(ReferenceNext(ref state) % (ulong)(ReferenceOldSkillCount - 1));
            return pick >= avoid ? pick + 1 : pick;
        }

        private static int ReferenceRollAttribute(ref ulong state)
        {
            const int min = 30;
            const int max = 70;
            var span = (ulong)(max - min + 1);
            var low = (int)(ReferenceNext(ref state) % span);
            var high = (int)(ReferenceNext(ref state) % span);
            return min + (low + high) / 2;
        }

        private static int ReferenceRollNormalSkill(ref ulong state)
        {
            const int min = 1;
            const int max = 39;
            var span = (ulong)(max - min + 1);
            var low = (int)(ReferenceNext(ref state) % span);
            var high = (int)(ReferenceNext(ref state) % span);
            return min + (low < high ? low : high);
        }

        private static int ReferenceRollSpecialty(ref ulong state)
        {
            const int min = 40;
            const int max = 90;
            var span = (ulong)(max - min + 1);
            return min + (int)(ReferenceNext(ref state) % span);
        }

        private static ulong ReferenceNext(ref ulong state)
        {
            state += 0x9E3779B97F4A7C15UL;
            var z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        private readonly struct ReferenceRow
        {
            public ReferenceRow(int key, bool isSkill)
            {
                Key = key;
                IsSkill = isSkill;
            }

            public int Key { get; }
            public bool IsSkill { get; }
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
