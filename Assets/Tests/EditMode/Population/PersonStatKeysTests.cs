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
            Assert.That(PersonStatKeys.IsRollable(PersonStatKeys.Toughness), Is.False,
                "the retired Toughness slot must never be rolled");
        }

        [Test]
        public void EveryTrainableUnitStatKeyIsInTheTableExactlyOnce()
        {
            var expected = 0;
            foreach (UnitStatKey key in Enum.GetValues(typeof(UnitStatKey)))
            {
                if (key == UnitStatKey.Toughness)
                {
                    Assert.That(PersonStatKeys.IsRollable((int)key), Is.False, "retired Toughness must stay out");
                    continue;
                }

                expected++;
                Assert.That(PersonStatKeys.TryGetSpec((int)key, out var spec), Is.True, key.ToString());
                Assert.That(spec.Key, Is.EqualTo((int)key), key.ToString());
                Assert.That(spec.Name, Is.EqualTo(key.ToString()), key.ToString());
            }

            var inEnumRange = 0;
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                if (PersonStatKeys.Spec(i).Key <= (int)UnitStatKey.Leadership) inEnumRange++;
            }

            Assert.That(inEnumRange, Is.EqualTo(expected), "one table row per current, non-retired UnitStatKey");
            Assert.That(PersonStatKeys.Count, Is.EqualTo(expected + 4), "the four coming skills are appended");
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
                Is.EqualTo(Enum.GetValues(typeof(UnitAttributeType)).Length));
            Assert.That(PersonStatKeys.CountOf(PersonStatTier.Skill),
                Is.EqualTo(Enum.GetValues(typeof(UnitSkillType)).Length + 4), "current skills + the four coming ones");
        }

        [Test]
        public void ComingSkillsSitAfterTheCurrentEnumAndAreRollable()
        {
            Assert.That(PersonStatKeys.Thieving, Is.EqualTo(18));
            Assert.That(PersonStatKeys.Charm, Is.EqualTo(19));
            Assert.That(PersonStatKeys.Intimidation, Is.EqualTo(20));
            Assert.That(PersonStatKeys.Takedown, Is.EqualTo(21));
            Assert.That(PersonStatKeys.MaxKey, Is.EqualTo(PersonStatKeys.Takedown));

            for (var key = PersonStatKeys.Thieving; key <= PersonStatKeys.Takedown; key++)
            {
                Assert.That(key, Is.GreaterThan((int)UnitStatKey.Leadership), "coming keys are appended, never inserted");
                Assert.That(PersonStatKeys.IsRollable(key), Is.True, "coming key " + key);
            }

            Assert.That(PersonStatKeys.MaxKey, Is.LessThan(PersonStatKeys.SlotCount));
            Assert.That(PersonStatKeys.IsRollable(PersonStatKeys.MaxKey + 1), Is.False);
            Assert.That(PersonStatKeys.IsRollable(-1), Is.False);
        }
    }
}
