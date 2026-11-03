// P0d tuning regressions: trait exclusivity (F3), residential occupations (F4), wealth spread (F5) and the
// beg amount side (F6). These pin the lab targets that the numbers in artifacts/npc-dialogue/p0d/report.md cite.
using System;
using NUnit.Framework;
using Zombera.Social;

namespace Zombera.Tests.Social
{
    [TestFixture]
    public sealed class P0dTuningTests
    {
        private const int ProfileCount = 10000;

        [Test]
        public void UnknownTraitNamesAreNeverExclusive()
        {
            Assert.IsTrue(TraitTable.AreExclusive("brave", "cowardly"), "pair halves are exclusive");
            Assert.IsTrue(TraitTable.AreExclusive("cowardly", "brave"), "exclusivity is symmetric");

            Assert.IsFalse(TraitTable.AreExclusive("pious", null), "free trait + null");
            Assert.IsFalse(TraitTable.AreExclusive(null, "cowardly"), "null first name");
            Assert.IsFalse(TraitTable.AreExclusive("pious", "nonsense"), "free trait + unknown name");
            Assert.IsFalse(TraitTable.AreExclusive("brave", "nonsense"), "paired trait + unknown name");
            Assert.IsFalse(TraitTable.AreExclusive("pious", "cynical"), "both free");
            Assert.IsFalse(TraitTable.AreExclusive("brave", "brave"), "a trait is not its own partner");
        }

        [Test]
        public void ResidentialAdultsAreRarelyUnemployedAndRetiredIsMostly62Plus()
        {
            NamePoolSet names = NamePoolsForTests.Create();
            var counts = new ResidentialOccupationCounts();
            for (int seed = 0; seed < ProfileCount; seed++)
            {
                NpcProfile profile = GenerateResidential(seed, names);
                counts.Accumulate(profile);
            }

            Assert.AreEqual(ProfileCount, counts.Residents, "residents");
            Assert.GreaterOrEqual(counts.RetiredShareOf62Plus, 0.82, "retired share of 62+ is " + counts.RetiredShareOf62Plus + " (target 0.85)");
            Assert.LessOrEqual(counts.RetiredShareOf62Plus, 0.88, "retired share of 62+ is " + counts.RetiredShareOf62Plus + " (target 0.85)");
            Assert.GreaterOrEqual(counts.StudentShareOf18To24, 0.31, "student share of 18-24 is " + counts.StudentShareOf18To24 + " (target 0.35)");
            Assert.LessOrEqual(counts.StudentShareOf18To24, 0.39, "student share of 18-24 is " + counts.StudentShareOf18To24 + " (target 0.35)");
            Assert.GreaterOrEqual(counts.UnemployedShareOfWorkingAge, 0.06, "unemployed share of 25-61 is " + counts.UnemployedShareOfWorkingAge);
            Assert.LessOrEqual(counts.UnemployedShareOfWorkingAge, 0.10, "unemployed share of 25-61 is " + counts.UnemployedShareOfWorkingAge);
            Assert.LessOrEqual(counts.UnemployedShareOfResidents, 0.12, "unemployed share of residents is " + counts.UnemployedShareOfResidents);
        }

        [Test]
        public void WealthNeverSaturatesAndEveryInteriorHistogramBinFills()
        {
            NamePoolSet names = NamePoolsForTests.Create();
            var bins = new int[10];
            int atMax = 0;
            const int count = 20000;
            for (int i = 0; i < count; i++)
            {
                NpcSeedInputs inputs = NpcProfileGeneratorTests.Inputs(i);
                inputs.HouseKind = (NpcHouseKind)(i % 7);
                inputs.Storeys = i % 15; // includes the 15-storey CityCore towers that used to pin WealthMax
                inputs.WorkKind = NpcWorkKind.Resident;
                NpcProfile profile = NpcProfileGenerator.Generate(inputs, names);
                bins[Math.Min(9, profile.Wealth / 10)]++;
                if (profile.Wealth >= SocialTuning.WealthMax)
                {
                    atMax++;
                }
            }

            Assert.LessOrEqual(atMax * 100, 3 * count, "persons at WealthMax: " + atMax + "/" + count);
            for (int bin = 1; bin < bins.Length - 1; bin++)
            {
                Assert.Greater(bins[bin], 0, "interior wealth bin " + bin + " (lo " + (bin * 10) + ") is empty");
            }
        }

        [Test]
        public void BegAmountStaysAtOrBelowTenPercentOfCarriedCashBeforeACrit()
        {
            var profile = new NpcProfile { Cash = 2000 };
            Assert.AreEqual(130, SocialConsequenceApplier.ComputeBegAmount(profile, Check(SocialOutcome.Success, 0.5f)), "round(2000 x 0.065)");
            Assert.AreEqual(200, SocialConsequenceApplier.ComputeBegAmount(profile, Check(SocialOutcome.Success, 1f)), "2000 x 0.10");
            Assert.AreEqual(400, SocialConsequenceApplier.ComputeBegAmount(profile, Check(SocialOutcome.CritSuccess, 1f)), "crit x2");
            Assert.LessOrEqual(SocialConsequenceApplier.ComputeBegAmount(profile, Check(SocialOutcome.CritSuccess, 1f)), profile.Cash, "never more than carried cash");
        }

        private static NpcProfile GenerateResidential(int seed, NamePoolSet names)
        {
            NpcSeedInputs inputs = NpcProfileGeneratorTests.Inputs(seed);
            inputs.HouseKind = NpcHouseKind.Residential;
            inputs.WorkKind = NpcWorkKind.Resident;
            return NpcProfileGenerator.Generate(inputs, names);
        }

        private static SocialCheckResult Check(SocialOutcome outcome, float margin)
        {
            return new SocialCheckResult { Outcome = outcome, Chance = 26, Margin01 = margin };
        }

        private sealed class ResidentialOccupationCounts
        {
            public int Residents;
            public int RetiredAt62Plus;
            public int Age62Plus;
            public int Students18To24;
            public int Age18To24;
            public int UnemployedWorkingAge;
            public int WorkingAge;
            public int UnemployedAll;

            public double RetiredShareOf62Plus
            {
                get { return Age62Plus == 0 ? 0.0 : (double)RetiredAt62Plus / Age62Plus; }
            }

            public double StudentShareOf18To24
            {
                get { return Age18To24 == 0 ? 0.0 : (double)Students18To24 / Age18To24; }
            }

            public double UnemployedShareOfWorkingAge
            {
                get { return WorkingAge == 0 ? 0.0 : (double)UnemployedWorkingAge / WorkingAge; }
            }

            public double UnemployedShareOfResidents
            {
                get { return Residents == 0 ? 0.0 : (double)UnemployedAll / Residents; }
            }

            public void Accumulate(NpcProfile profile)
            {
                Residents++;
                bool retired = string.Equals(profile.Occupation, OccupationCatalog.Retired.Name, StringComparison.Ordinal);
                bool student = string.Equals(profile.Occupation, OccupationCatalog.Student.Name, StringComparison.Ordinal);
                bool unemployed = string.Equals(profile.Occupation, OccupationCatalog.Unemployed.Name, StringComparison.Ordinal);
                if (unemployed)
                {
                    UnemployedAll++;
                }

                if (profile.Age >= SocialTuning.RetirementAge)
                {
                    Age62Plus++;
                    Assert.IsFalse(unemployed, "62+ must be retired or in work, not unemployed");
                    Assert.IsFalse(student, "62+ must not be a student");
                    if (retired)
                    {
                        RetiredAt62Plus++;
                    }
                }
                else if (profile.Age <= SocialTuning.StudentMaxAge)
                {
                    Age18To24++;
                    if (student)
                    {
                        Students18To24++;
                    }
                }
                else
                {
                    WorkingAge++;
                    if (unemployed)
                    {
                        UnemployedWorkingAge++;
                    }
                }
            }
        }
    }
}
