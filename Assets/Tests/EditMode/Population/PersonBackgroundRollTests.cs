using NUnit.Framework;
using Zombera.Core.Population;

namespace Zombera.Tests.Population
{
    /// <summary>
    ///     PLAN.md §9: most people are level 1, a specialist gets a background primary at 10..50 and an
    ///     optional half-strength secondary, and the specialist stream never moves an attribute.
    /// </summary>
    [TestFixture]
    public sealed class PersonBackgroundRollTests
    {
        private const int PersonCount = 5000;
        private const int Age = 40;

        private static readonly int[] Seeds = { 1, 7, 42 };

        private static readonly PersonBackground[] AllBackgrounds =
        {
            PersonBackground.None,
            PersonBackground.Veteran,
            PersonBackground.Police,
            PersonBackground.Medic,
            PersonBackground.Pharmacist,
            PersonBackground.Builder,
            PersonBackground.Mechanic,
            PersonBackground.Electrician,
            PersonBackground.Welder,
            PersonBackground.Machinist,
            PersonBackground.Butcher,
            PersonBackground.Driver,
            PersonBackground.Trader
        };

        [Test]
        public void TwoArgumentRollIsLevelOneInEveryRolledSkillAndAttributesStayInBand()
        {
            foreach (var seed in Seeds)
            {
                for (var person = 0; person < PersonCount; person++)
                {
                    var block = PersonSkills.Roll(person, seed);
                    for (var i = 0; i < PersonStatKeys.Count; i++)
                    {
                        var spec = PersonStatKeys.Spec(i);
                        if (!spec.Rolled) continue;

                        if (spec.Tier == PersonStatTier.Skill)
                        {
                            Assert.That(block[spec.Key], Is.EqualTo(PersonSkills.MinSkillLevel),
                                "seed " + seed + " person " + person + " " + spec.Name);
                            continue;
                        }

                        Assert.That(block[spec.Key],
                            Is.InRange(PersonSkills.MinAttributeLevel, PersonSkills.MaxAttributeLevel),
                            "seed " + seed + " person " + person + " " + spec.Name);
                    }
                }
            }
        }

        [Test]
        public void BackgroundNoneHasOnlyVeteranSpecialists()
        {
            long veteranCount = 0;
            long sampleCount = 0;
            foreach (var seed in Seeds)
            {
                for (var person = 0; person < PersonCount; person++)
                {
                    foreach (var age in new[] { 25, 40, 60 })
                    {
                        var block = PersonSkills.Roll(person, seed, PersonBackground.None, age);
                        sampleCount++;
                        if (!IsSpecialist(block)) continue;

                        Assert.That(IsVeteranBlock(block), Is.True,
                            "seed " + seed + " person " + person + " age " + age +
                            " was a specialist without the Veteran row");
                        veteranCount++;
                    }
                }
            }

            var veteranRate = veteranCount / (double)sampleCount;
            Assert.That(veteranRate, Is.InRange(0.03, 0.05), "veteran draw must stay at 4%");
        }

        [Test]
        public void AgesOutsideTheVeteranRangeHaveNoSpecialists()
        {
            foreach (var seed in Seeds)
            {
                for (var person = 0; person < PersonCount; person++)
                {
                    Assert.That(IsSpecialist(PersonSkills.Roll(person, seed, PersonBackground.None, 18)),
                        Is.False, "seed " + seed + " person " + person + " at 18");
                    Assert.That(IsSpecialist(PersonSkills.Roll(person, seed, PersonBackground.None, 61)),
                        Is.False, "seed " + seed + " person " + person + " at 61");
                }
            }
        }

        [Test]
        public void MedicAtTwentySpecialisesInMedicalOnly()
        {
            long specialistCount = 0;
            long medicalTotal = 0;
            long sampleCount = 0;
            foreach (var seed in Seeds)
            {
                for (var person = 0; person < PersonCount; person++)
                {
                    var block = PersonSkills.Roll(person, seed, PersonBackground.Medic, 20);
                    sampleCount++;
                    var medical = block[PersonStatKeys.Medical];
                    if (medical <= PersonSkills.MinSkillLevel) continue;

                    specialistCount++;
                    medicalTotal += medical;
                    Assert.That(medical, Is.InRange(PersonSkills.MinSpecialistPrimaryLevel,
                        PersonSkills.MaxSpecialtyLevel), "seed " + seed + " person " + person);
                    AssertNoSkillAboveOneExcept(block, PersonStatKeys.Medical);
                }
            }

            var share = specialistCount / (double)sampleCount;
            var mean = medicalTotal / (double)specialistCount;
            Assert.That(share, Is.InRange(0.29, 0.37), "the trade gate is 1 in 3");
            Assert.That(mean, Is.InRange(19.0, 27.0), "primary is the lower of two 10..50 draws");
        }

        [Test]
        public void MechanicSecondaryIsHalfThePrimary()
        {
            foreach (var seed in Seeds)
            {
                for (var person = 0; person < PersonCount; person++)
                {
                    var block = PersonSkills.Roll(person, seed, PersonBackground.Mechanic, 20);
                    var mechanics = block[PersonStatKeys.Mechanics];
                    if (mechanics <= PersonSkills.MinSkillLevel) continue;

                    var expected = mechanics / 2 < 1 ? 1 : mechanics / 2;
                    Assert.That(block[PersonStatKeys.Driving], Is.EqualTo(expected),
                        "seed " + seed + " person " + person + " mechanics " + mechanics);
                }
            }
        }

        [Test]
        public void ElectricianSpecialisesInElectricianWithHalfMechanics()
        {
            Assert.That(PersonBackgrounds.IsLanded(PersonStatKeys.Electrician), Is.True);

            long specialistCount = 0;
            foreach (var seed in Seeds)
            {
                for (var person = 0; person < PersonCount; person++)
                {
                    var block = PersonSkills.Roll(person, seed, PersonBackground.Electrician, 20);
                    var electrician = block[PersonStatKeys.Electrician];
                    if (electrician <= PersonSkills.MinSkillLevel) continue;

                    specialistCount++;
                    Assert.That(electrician, Is.InRange(PersonSkills.MinSpecialistPrimaryLevel,
                        PersonSkills.MaxSpecialtyLevel), "seed " + seed + " person " + person);
                    var expected = electrician / 2 < 1 ? 1 : electrician / 2;
                    Assert.That(block[PersonStatKeys.Mechanics], Is.EqualTo(expected),
                        "seed " + seed + " person " + person + " electrician " + electrician);
                }
            }

            Assert.That(specialistCount, Is.GreaterThan(0));
        }

        [Test]
        public void WelderSpecialisesInSmithingWithHalfMechanics()
        {
            Assert.That(PersonBackgrounds.IsLanded(PersonStatKeys.Smithing), Is.True);

            long specialistCount = 0;
            foreach (var seed in Seeds)
            {
                for (var person = 0; person < PersonCount; person++)
                {
                    var block = PersonSkills.Roll(person, seed, PersonBackground.Welder, 20);
                    var smithing = block[PersonStatKeys.Smithing];
                    if (smithing <= PersonSkills.MinSkillLevel) continue;

                    specialistCount++;
                    Assert.That(smithing, Is.InRange(PersonSkills.MinSpecialistPrimaryLevel,
                        PersonSkills.MaxSpecialtyLevel), "seed " + seed + " person " + person);
                    var expected = smithing / 2 < 1 ? 1 : smithing / 2;
                    Assert.That(block[PersonStatKeys.Mechanics], Is.EqualTo(expected),
                        "seed " + seed + " person " + person + " smithing " + smithing);
                }
            }

            Assert.That(specialistCount, Is.GreaterThan(0));
        }

        [Test]
        public void FromOccupationMapsEveryCatalogTrade()
        {
            AssertMapping("officer", PersonBackground.Police);
            AssertMapping("nurse", PersonBackground.Medic);
            AssertMapping("paramedic", PersonBackground.Medic);
            AssertMapping("pharmacist", PersonBackground.Pharmacist);
            AssertMapping("labourer", PersonBackground.Builder);
            AssertMapping("hardware store owner", PersonBackground.Builder);
            AssertMapping("mechanic", PersonBackground.Mechanic);
            AssertMapping("electrician", PersonBackground.Electrician);
            AssertMapping("welder", PersonBackground.Welder);
            AssertMapping("machinist", PersonBackground.Machinist);
            AssertMapping("butcher", PersonBackground.Butcher);
            AssertMapping("driver", PersonBackground.Driver);
            AssertMapping("shopkeeper", PersonBackground.Trader);

            AssertMapping("OFFICER", PersonBackground.Police);
            AssertMapping("teacher", PersonBackground.None);
            AssertMapping(null, PersonBackground.None);
            AssertMapping(string.Empty, PersonBackground.None);
            AssertMapping("astronaut", PersonBackground.None);
        }

        [Test]
        public void SkillOverrideIsClampedToFiftyOnTheBackgroundRoll()
        {
            var block = PersonSkills.Roll(7, 12345, PersonBackground.Medic, 20,
                new FixedOverrides(PersonStatKeys.Medical, 80));

            Assert.That(block[PersonStatKeys.Medical], Is.EqualTo(PersonSkills.MaxSpecialtyLevel));
        }

        [Test]
        public void BackgroundRollKeepsEveryAttributeFromTheTwoArgumentRoll()
        {
            foreach (var background in AllBackgrounds)
            {
                foreach (var seed in Seeds)
                {
                    for (var person = 0; person < PersonCount; person++)
                    {
                        var plain = PersonSkills.Roll(person, seed);
                        var withBackground = PersonSkills.Roll(person, seed, background, Age);
                        for (var i = 0; i < PersonStatKeys.Count; i++)
                        {
                            var spec = PersonStatKeys.Spec(i);
                            if (spec.Tier != PersonStatTier.Attribute) continue;
                            Assert.That(withBackground[spec.Key], Is.EqualTo(plain[spec.Key]),
                                background + " seed " + seed + " person " + person + " " + spec.Name);
                        }
                    }
                }
            }
        }

        private static void AssertMapping(string occupation, PersonBackground expected)
        {
            Assert.That(PersonBackgrounds.FromOccupation(occupation), Is.EqualTo(expected),
                "occupation '" + occupation + "'");
        }

        private static bool IsSpecialist(PersonSkillBlock block)
        {
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (spec.Tier != PersonStatTier.Skill || !spec.Rolled) continue;
                if (block[spec.Key] > PersonSkills.MinSkillLevel) return true;
            }

            return false;
        }

        private static bool IsVeteranBlock(PersonSkillBlock block)
        {
            return block[PersonStatKeys.Shooting] > PersonSkills.MinSkillLevel &&
                   block[PersonStatKeys.Melee] > PersonSkills.MinSkillLevel;
        }

        private static void AssertNoSkillAboveOneExcept(PersonSkillBlock block, int allowedKey)
        {
            for (var i = 0; i < PersonStatKeys.Count; i++)
            {
                var spec = PersonStatKeys.Spec(i);
                if (spec.Tier != PersonStatTier.Skill || spec.Key == allowedKey) continue;
                Assert.That(block[spec.Key], Is.LessThanOrEqualTo(PersonSkills.MinSkillLevel), spec.Name);
            }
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
