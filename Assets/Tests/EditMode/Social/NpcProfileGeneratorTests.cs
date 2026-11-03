// Profile generator invariants (PLAN 10): traits/adults over 10,000 seeds, sex from body id, stable JSON.
using System;
using System.Text;
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class NpcProfileGeneratorTests
    {
        [Test]
        public void EveryGeneratedProfilePassesTheProfileInvariants()
        {
            NamePoolSet names = NamePoolsForTests.Create();
            for (int seed = 0; seed < 10000; seed++)
            {
                NpcProfile profile = NpcProfileGenerator.Generate(Inputs(seed), names);
                string context = "seed " + seed.ToString(System.Globalization.CultureInfo.InvariantCulture);
                Assert.IsTrue(profile.IsValid(), context + ": profile should be valid");
                Assert.GreaterOrEqual(profile.Age, 18, context);
                Assert.LessOrEqual(profile.Age, 80, context);
                Assert.AreEqual(3, profile.Traits.Length, context);
                Assert.IsFalse(TraitTable.HasExclusivePair(TraitTable.MaskOf(profile.Traits)), context + ": exclusive trait pair");
                for (int t = 0; t < profile.Traits.Length; t++)
                {
                    Assert.IsTrue(TraitTable.IsValidTrait(profile.Traits[t]), context + ": unknown trait " + profile.Traits[t]);
                }

                Assert.GreaterOrEqual(profile.Likes.Length, 2, context);
                Assert.LessOrEqual(profile.Likes.Length, 4, context);
                Assert.GreaterOrEqual(profile.Dislikes.Length, 2, context);
                Assert.LessOrEqual(profile.Dislikes.Length, 4, context);
                AssertPoolEntries(profile.Likes, LikeDislikePools.Likes, context);
                AssertPoolEntries(profile.Dislikes, LikeDislikePools.Dislikes, context);
                AssertNoOverlap(profile.Likes, profile.Dislikes, context);
                Assert.IsTrue(!profile.HasNickname || !string.Equals(profile.Nickname, profile.FirstName, StringComparison.Ordinal), context + ": nickname repeats first name");
                Assert.GreaterOrEqual(profile.Wealth, 0, context);
                Assert.LessOrEqual(profile.Wealth, 100, context);
                Assert.GreaterOrEqual(profile.Cash, 0, context);
                Assert.LessOrEqual(profile.Cash, SocialTuning.CashMax, context);
                Assert.GreaterOrEqual(profile.BackstoryHooks.Length, 1, context);
                Assert.LessOrEqual(profile.BackstoryHooks.Length, 3, context);
                for (int h = 0; h < profile.BackstoryHooks.Length; h++)
                {
                    Assert.LessOrEqual(profile.BackstoryHooks[h].Length, 180, context + ": hook too long");
                }

                AssertStatRange(profile.BaseStats.Trust, -100, 100, context);
                AssertStatRange(profile.BaseStats.Mood, -100, 100, context);
                AssertStatRange(profile.BaseStats.Fear, 0, 100, context);
                AssertStatRange(profile.BaseStats.Hunger, 0, 100, context);
                AssertStatRange(profile.BaseStats.Attraction, 0, 40, context);
            }
        }

        [Test]
        public void SexComesFromTheBodyIdRacePrefix()
        {
            NamePoolSet names = NamePoolsForTests.Create();
            NpcSeedInputs male = Inputs(11);
            male.BodyId = "Civilian_HumanMale_0007";
            NpcSeedInputs female = Inputs(11);
            female.BodyId = "Civilian_HumanFemale_0007";
            Assert.AreEqual(NpcSex.Male, NpcProfileGenerator.Generate(male, names).Sex);
            Assert.AreEqual(NpcSex.Female, NpcProfileGenerator.Generate(female, names).Sex);
        }

        [Test]
        public void RetireeHouseholdRoleProducesTheSixtyToEightyBand()
        {
            NamePoolSet names = NamePoolsForTests.Create();
            for (int seed = 0; seed < 200; seed++)
            {
                NpcSeedInputs inputs = Inputs(seed);
                inputs.WorkKind = NpcWorkKind.Retiree;
                NpcProfile profile = NpcProfileGenerator.Generate(inputs, names);
                Assert.GreaterOrEqual(profile.Age, 60, "seed " + seed);
                Assert.LessOrEqual(profile.Age, 80, "seed " + seed);
                if ((inputs.HouseKind == NpcHouseKind.Residential || inputs.HouseKind == NpcHouseKind.Apartment)
                    && profile.Age >= SocialTuning.RetirementAge)
                {
                    // P0d F4: 85% of 62+ are retired; the rest take a working trade, never unemployment.
                    Assert.AreNotEqual(OccupationCatalog.Unemployed.Name, profile.Occupation, "seed " + seed);
                    Assert.AreNotEqual(OccupationCatalog.Student.Name, profile.Occupation, "seed " + seed);
                }
            }
        }

        [Test]
        public void HomePlaceAndKeyAreCarriedThrough()
        {
            NamePoolSet names = NamePoolsForTests.Create();
            NpcSeedInputs inputs = Inputs(4242);
            inputs.HomePlace = "Alder Street, Deadspring";
            inputs.NpcKey = "p:4242";
            NpcProfile profile = NpcProfileGenerator.Generate(inputs, names);
            Assert.AreEqual("Alder Street, Deadspring", profile.HomePlace);
            Assert.AreEqual("p:4242", profile.Key.Format());
            Assert.AreEqual(4242, profile.PersonId);
        }

        internal static NpcSeedInputs Inputs(int seed)
        {
            return new NpcSeedInputs
            {
                Seed = (ulong)seed * 11400714819323198485UL + 12345UL,
                BodyId = seed % 2 == 0 ? "HumanMale" : "HumanFemale",
                HouseKind = (NpcHouseKind)(seed % 7),
                Storeys = seed % 5,
                WorkKind = seed % 11 == 0 ? NpcWorkKind.Retiree : NpcWorkKind.Resident,
                HouseholdSize = 1 + seed % 6,
                HomePlace = "Juniper Lane, Deadspring",
                SeedSource = "population",
                PersonId = seed,
                NpcKey = "p:" + seed.ToString(System.Globalization.CultureInfo.InvariantCulture)
            };
        }

        private static void AssertPoolEntries(string[] selected, string[] pool, string context)
        {
            for (int i = 0; i < selected.Length; i++)
            {
                bool found = false;
                for (int p = 0; p < pool.Length; p++)
                {
                    if (string.Equals(selected[i], pool[p], StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                }

                Assert.IsTrue(found, context + ": '" + selected[i] + "' is not in its pool");
            }
        }

        private static void AssertNoOverlap(string[] likes, string[] dislikes, string context)
        {
            for (int i = 0; i < likes.Length; i++)
            {
                for (int j = 0; j < dislikes.Length; j++)
                {
                    Assert.AreNotEqual(likes[i], dislikes[j], context + ": like and dislike overlap");
                }
            }
        }

        private static void AssertStatRange(int value, int min, int max, string context)
        {
            Assert.GreaterOrEqual(value, min, context);
            Assert.LessOrEqual(value, max, context);
        }
    }
}
