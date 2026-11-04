using System;
using NUnit.Framework;
using Zombera.Characters;
using Zombera.Core.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     Guards the mirrored key table against enum drift: <c>Zombera.Core</c> cannot reference
    ///     <c>Zombera.Gameplay</c> (where <c>UnitStatTypes.cs</c> lives), so this test assembly — which references
    ///     both — is the place that proves the int constants still match <c>UnitStatKey</c>,
    ///     <c>UnitAttributeType</c> and <c>UnitSkillType</c>.
    /// </summary>
    [TestFixture]
    public sealed class PersonStatKeysTests
    {
        // Table keys that are deliberately ahead of UnitStatKey. Keep this set explicit instead of a "+N"
        // arithmetic: the test then fails the moment the enum catches up, rather than accepting a stale count.
        // This file lands with Vehicle Driving P2, which adds UnitStatKey.Driving = 23 / UnitSkillType.Driving = 17,
        // so Driving is not pending. Landscaping (22) is reserved and is deliberately not in the table at all.
        private static readonly int[] PendingKeys = { 19, 20 };

        [Test]
        public void PublishedKeyConstantsMatchTheUnitStatKeyValues()
        {
            var pairs = new (int Constant, UnitStatKey Key)[]
            {
                (PersonStatKeys.Strength, UnitStatKey.Strength),
                (PersonStatKeys.Shooting, UnitStatKey.Shooting),
                (PersonStatKeys.Melee, UnitStatKey.Melee),
                (PersonStatKeys.Medical, UnitStatKey.Medical),
                (PersonStatKeys.Engineering, UnitStatKey.Engineering),
                (PersonStatKeys.Constitution, UnitStatKey.Constitution),
                (PersonStatKeys.Agility, UnitStatKey.Agility),
                (PersonStatKeys.Endurance, UnitStatKey.Endurance),
                (PersonStatKeys.Scavenging, UnitStatKey.Scavenging),
                (PersonStatKeys.Stealth, UnitStatKey.Stealth),
                (PersonStatKeys.Perception, UnitStatKey.Perception),
                (PersonStatKeys.Crafting, UnitStatKey.Crafting),
                (PersonStatKeys.Cooking, UnitStatKey.Cooking),
                (PersonStatKeys.Vigilance, UnitStatKey.Vigilance),
                (PersonStatKeys.Negotiation, UnitStatKey.Negotiation),
                (PersonStatKeys.Mechanics, UnitStatKey.Mechanics),
                (PersonStatKeys.Leadership, UnitStatKey.Leadership)
            };

            foreach (var pair in pairs)
            {
                Assert.That(pair.Constant, Is.EqualTo((int)pair.Key), pair.Key.ToString());
                Assert.That(PersonStatKeys.IsRollable(pair.Constant), Is.True, pair.Key.ToString());
            }

            Assert.That(PersonStatKeys.Toughness, Is.EqualTo((int)UnitStatKey.Toughness));
            Assert.That(PersonStatKeys.TryGetSpec(PersonStatKeys.Toughness, out _), Is.False,
                "the retired Toughness slot must never be in the table");
        }

        [Test]
        public void EveryTrainableUnitStatKeyIsInTheTableExactlyOnce()
        {
            var expected = 0;
            foreach (UnitStatKey key in Enum.GetValues(typeof(UnitStatKey)))
            {
                if (key == UnitStatKey.Toughness)
                {
                    Assert.That(PersonStatKeys.TryGetSpec((int)key, out _), Is.False,
                        "retired Toughness must stay out");
                    continue;
                }

                expected++;
                Assert.That(PersonStatKeys.TryGetSpec((int)key, out var spec), Is.True, key.ToString());
                Assert.That(spec.Key, Is.EqualTo((int)key), key.ToString());
                Assert.That(spec.Name, Is.EqualTo(key.ToString()), key.ToString());
            }

            var inEnum = 0;
            var ahead = 0;
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var key = PersonStatKeys.Spec(i).Key;
                if (Enum.IsDefined(typeof(UnitStatKey), key))
                {
                    inEnum++;
                    continue;
                }

                // A row may be ahead of the enum once it is a claimed table id. Any enum member
                // that catches up later is covered by the loop above and needs no edit here.
                if (key >= UnitStatCatalog.FirstExtendedKey) ahead++;
            }

            Assert.That(inEnum, Is.EqualTo(expected), "one table row per current, non-retired UnitStatKey");
            Assert.That(PersonStatKeys.Count, Is.EqualTo(expected + PendingKeys.Length + ahead),
                "the table is every current key plus the explicit pending set and claimed table rows");
        }

        [Test]
        public void PendingKeysAreAbsentFromTheEnumAndPresentInTheTable()
        {
            for (var i = 0; i < PendingKeys.Length; i++)
            {
                var key = PendingKeys[i];
                Assert.That(Array.IndexOf(PendingKeys, key), Is.EqualTo(i), "PendingKeys must not repeat " + key);
                Assert.That(Enum.IsDefined(typeof(UnitStatKey), key), Is.False,
                    "PendingKeys entry " + key + " is now in UnitStatKey; remove it from PendingKeys");
                Assert.That(PersonStatKeys.TryGetSpec(key, out var spec), Is.True,
                    "PendingKeys entry " + key + " must be in the table");
                Assert.That(spec.Key, Is.EqualTo(key));
                Assert.That(string.IsNullOrEmpty(spec.Name), Is.False, "PendingKeys entry " + key + " needs a name");
            }

            // The set is exact in both directions: a table key the enum does not know is either a
            // claimed table row (>= 26) or must be listed in PendingKeys.
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var key = PersonStatKeys.Spec(i).Key;
                if (Enum.IsDefined(typeof(UnitStatKey), key)) continue;
                if (key >= UnitStatCatalog.FirstExtendedKey) continue;
                Assert.That(Array.IndexOf(PendingKeys, key), Is.GreaterThanOrEqualTo(0),
                    "table key " + key + " is not in UnitStatKey and is not listed in PendingKeys");
            }
        }

        [Test]
        public void TableKeysAreUniqueAndAscending()
        {
            var previous = -1;
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                Assert.That(spec.Key, Is.GreaterThan(previous), "slot " + i);
                Assert.That(string.IsNullOrEmpty(spec.Name), Is.False, "slot " + i + " needs a name");
                previous = spec.Key;
            }
        }

        [Test]
        public void TableTiersMatchTheAttributeAndSkillEnums()
        {
            foreach (UnitAttributeType attribute in Enum.GetValues(typeof(UnitAttributeType)))
            {
                var statKey = (UnitStatKey)Enum.Parse(typeof(UnitStatKey), attribute.ToString());
                Assert.That(PersonStatKeys.TryGetSpec((int)statKey, out var spec), Is.True, attribute.ToString());
                Assert.That(spec.Tier, Is.EqualTo(PersonStatTier.Attribute), attribute.ToString());
            }

            foreach (UnitSkillType skill in Enum.GetValues(typeof(UnitSkillType)))
            {
                var statKey = (UnitStatKey)Enum.Parse(typeof(UnitStatKey), skill.ToString());
                Assert.That(PersonStatKeys.TryGetSpec((int)statKey, out var spec), Is.True, skill.ToString());
                Assert.That(spec.Tier, Is.EqualTo(PersonStatTier.Skill), skill.ToString());
            }

            Assert.That(PersonStatKeys.CountOf(PersonStatTier.Attribute),
                Is.EqualTo(Enum.GetValues(typeof(UnitAttributeType)).Length +
                           CountPending(PersonStatTier.Attribute)));
            Assert.That(PersonStatKeys.CountOf(PersonStatTier.Skill),
                Is.EqualTo(Enum.GetValues(typeof(UnitSkillType)).Length +
                           CountPending(PersonStatTier.Skill) +
                           CountAhead(PersonStatTier.Skill)),
                "current skills + the explicit pending skills + claimed rows ahead of the enum");
        }

        [Test]
        public void ComingSkillsSitAfterTheCurrentEnumAndAreRollable()
        {
            Assert.That(PersonStatKeys.Thieving, Is.EqualTo(18));
            Assert.That(PersonStatKeys.Charm, Is.EqualTo(19));
            Assert.That(PersonStatKeys.Intimidation, Is.EqualTo(20));
            Assert.That(PersonStatKeys.Takedown, Is.EqualTo(21));

            for (var key = PersonStatKeys.Thieving; key <= PersonStatKeys.Takedown; key++)
            {
                Assert.That(key, Is.GreaterThan((int)UnitStatKey.Leadership), "coming keys are appended, never inserted");
                Assert.That(PersonStatKeys.IsRollable(key), Is.True, "coming key " + key);
            }

            Assert.That(PersonStatKeys.IsRollable(PersonStatKeys.MaxKey + 1), Is.False);
            Assert.That(PersonStatKeys.IsRollable(-1), Is.False);
        }

        [Test]
        public void DrivingElectricianAndSmithingAreAppendedNonRolledSkills()
        {
            Assert.That(PersonStatKeys.Driving, Is.EqualTo(23),
                "Vehicle Driving claims 23 in skill-ids.md; 22 is reserved for Landscaping");
            Assert.That(PersonStatKeys.Electrician, Is.EqualTo(24), "Electrician is appended after Driving");
            Assert.That(PersonStatKeys.Smithing, Is.EqualTo(25), "Smithing is appended after Electrician");
            Assert.That(PersonStatKeys.MaxKey, Is.EqualTo(PersonStatKeys.LastClaimedKey));
            Assert.That(PersonStatKeys.MaxKey, Is.LessThan(PersonStatKeys.SlotCount));
            Assert.That(PersonStatKeys.TryGetSpec(22, out _), Is.False, "22 must stay free for Landscaping");

            // Data-driven so later rows keep passing: every row below Driving is rolled, every row
            // at Driving or above is not.
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var row = PersonStatKeys.Spec(i);
                Assert.That(row.Rolled, Is.EqualTo(row.Key < PersonStatKeys.Driving),
                    "row " + row.Name + " (" + row.Key + ") has the wrong roll flag");
            }

            var playerTrained = new[]
            {
                PersonStatKeys.Driving,
                PersonStatKeys.Electrician,
                PersonStatKeys.Smithing
            };
            for (var i = 0; i < playerTrained.Length; i++)
            {
                var key = playerTrained[i];
                Assert.That(PersonStatKeys.IsRollable(key), Is.False,
                    key + " is player-trained, so the NPC roll must not draw it");
                Assert.That(PersonStatKeys.TryGetSpec(key, out var spec), Is.True,
                    key + " must still occupy a table row and a block slot");
                Assert.That(spec.Tier, Is.EqualTo(PersonStatTier.Skill));
                Assert.That(spec.Rolled, Is.False);
            }

            Assert.That(PersonStatKeys.CountRolled(PersonStatTier.Attribute),
                Is.EqualTo(PersonStatKeys.CountOf(PersonStatTier.Attribute)),
                "every attribute is still rolled");
        }

        [Test]
        public void BlockCoversKeysUpToSixtyThreeAndIgnoresOutOfRange()
        {
            foreach (var key in new[] { 26, 32, 56, 63 })
            {
                var block = default(PersonSkillBlock).WithLevel(key, 50 + key % 50);
                Assert.That(block[key], Is.EqualTo(50 + key % 50), "key " + key + " must round-trip");
            }

            var original = default(PersonSkillBlock).WithLevel(26, 42);
            Assert.That(original.WithLevel(64, 99), Is.EqualTo(original), "key 64 is out of range");
            Assert.That(original.WithLevel(-1, 99), Is.EqualTo(original), "negative keys are ignored");
            Assert.That(original[64], Is.Zero);
            Assert.That(original[-1], Is.Zero);
        }

        [Test]
        public void FourWordConstructorEqualsEightWordWithZeroUpperWordsAndKeepsTheSameHash()
        {
            var four = new PersonSkillBlock(1UL, 2UL, 3UL, 4UL);
            var eight = new PersonSkillBlock(1UL, 2UL, 3UL, 4UL, 0UL, 0UL, 0UL, 0UL);

            Assert.That(four, Is.EqualTo(eight));
            Assert.That(four.GetHashCode(), Is.EqualTo(eight.GetHashCode()));
            Assert.That(four.IsEmpty, Is.False);
        }

        private static int CountAhead(PersonStatTier tier)
        {
            var count = 0;
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (Enum.IsDefined(typeof(UnitStatKey), spec.Key)) continue;
                if (spec.Tier == tier && spec.Key >= UnitStatCatalog.FirstExtendedKey) count++;
            }

            return count;
        }

        private static int CountPending(PersonStatTier tier)
        {
            var count = 0;
            for (var i = 0; i < PendingKeys.Length; i++)
            {
                if (PersonStatKeys.TryGetSpec(PendingKeys[i], out var spec) && spec.Tier == tier) count++;
            }

            return count;
        }
    }
}
