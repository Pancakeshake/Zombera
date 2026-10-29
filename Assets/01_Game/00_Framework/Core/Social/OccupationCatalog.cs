// Occupation table used by the profile generator: per house kind, with the wealth bias and cash factor PLAN 6 names.
using System;

namespace Zombera.Social
{
    public struct OccupationInfo
    {
        public string Name;
        public int WealthBias;
        public float CashFactor;
        public int HungerBias;
    }

    public static class OccupationCatalog
    {
        public static readonly OccupationInfo Retired = Make("retired", -2, 1.6f, -5);
        public static readonly OccupationInfo Unemployed = Make("unemployed", -10, 1.2f, 10);
        public static readonly OccupationInfo Student = Make("community college student", -6, 1.5f, 12);

        private static readonly OccupationInfo[] Commercial =
        {
            Make("shopkeeper", 2, 2.2f, 0),
            Make("clerk", -4, 1.6f, 2),
            Make("barber", -2, 1.8f, 0),
            Make("hardware store owner", 12, 5.4f, -4),
            Make("butcher", 1, 2.0f, -2),
            Make("pharmacist", 8, 2.4f, -3)
        };

        private static readonly OccupationInfo[] Industrial =
        {
            Make("mechanic", 3, 2.0f, 2),
            Make("welder", 4, 2.1f, 2),
            Make("machinist", 3, 2.1f, 1),
            Make("warehouse hand", -6, 1.5f, 6),
            Make("electrician", 6, 2.3f, 0)
        };

        private static readonly OccupationInfo[] Civic =
        {
            Make("nurse", 5, 2.0f, -1),
            Make("paramedic", 2, 2.24f, 0),
            Make("teacher", 3, 1.8f, 0),
            Make("officer", 2, 1.9f, -2),
            Make("librarian", -2, 1.5f, 1),
            Make("social worker", -3, 1.4f, 3)
        };

        private static readonly OccupationInfo[] CityCore =
        {
            Make("office manager", 10, 2.6f, -2),
            Make("lawyer", 18, 3.2f, -4),
            Make("accountant", 12, 2.8f, -3),
            Make("surveyor", 6, 2.2f, 0),
            Make("insurance adjuster", 7, 2.3f, -2)
        };

        private static readonly OccupationInfo[] Other =
        {
            Make("labourer", -5, 1.5f, 8),
            Make("driver", -3, 1.7f, 4),
            Make("cleaner", -8, 1.3f, 7)
        };

        // Fixed city-wide mix of work kinds, in SocialTuning order (P0d F4): Commercial, Industrial, Civic,
        // CityCore, Other. A residential resident has no work house, so the kind is drawn from these weights.
        private static readonly OccupationInfo[][] WorkMix =
        {
            Commercial, Industrial, Civic, CityCore, Other
        };

        private static readonly int[] WorkMixPercents =
        {
            SocialTuning.WorkMixCommercialPercent,
            SocialTuning.WorkMixIndustrialPercent,
            SocialTuning.WorkMixCivicPercent,
            SocialTuning.WorkMixCityCorePercent,
            SocialTuning.WorkMixOtherPercent
        };

        public static OccupationInfo Resolve(NpcHouseKind kind, int age, ISocialRandom random)
        {
            switch (kind)
            {
                case NpcHouseKind.Commercial:
                    return Pick(Commercial, random);
                case NpcHouseKind.Industrial:
                    return Pick(Industrial, random);
                case NpcHouseKind.Civic:
                    return Pick(Civic, random);
                case NpcHouseKind.CityCore:
                    return Pick(CityCore, random);
                case NpcHouseKind.Residential:
                case NpcHouseKind.Apartment:
                    return ResolveResidential(age, random);
                default:
                    return Pick(Other, random);
            }
        }

        /// <summary>
        /// Residential/Apartment adult with no work house (P0d F4). Retired 85% from 62, student 35% up to 24,
        /// unemployed 8% of the remaining working age, otherwise a trade from the city-wide work-kind mix.
        /// "Unemployed" is never the default.
        /// </summary>
        private static OccupationInfo ResolveResidential(int age, ISocialRandom random)
        {
            int roll = Range(random, 0, 99);
            if (age >= SocialTuning.RetirementAge)
            {
                return roll < SocialTuning.RetiredSharePercent ? Retired : PickCityWork(random);
            }

            if (age <= SocialTuning.StudentMaxAge)
            {
                return roll < SocialTuning.StudentSharePercent ? Student : PickCityWork(random);
            }

            if (roll < SocialTuning.UnemployedSharePercent)
            {
                return Unemployed;
            }

            return PickCityWork(random);
        }

        /// <summary>Weighted pick of a work kind, then a uniform trade inside that kind's pool.</summary>
        private static OccupationInfo PickCityWork(ISocialRandom random)
        {
            int roll = Range(random, 0, 99);
            int cumulative = 0;
            for (int i = 0; i < WorkMix.Length; i++)
            {
                cumulative += WorkMixPercents[i];
                if (roll < cumulative)
                {
                    return Pick(WorkMix[i], random);
                }
            }

            return Pick(WorkMix[WorkMix.Length - 1], random);
        }

        private static OccupationInfo Pick(OccupationInfo[] pool, ISocialRandom random)
        {
            return pool[Range(random, 0, pool.Length - 1)];
        }

        private static int Range(ISocialRandom random, int min, int max)
        {
            if (max <= min)
            {
                return min;
            }

            int value = min + (int)(random.NextFloat01() * (max - min + 1));
            return value > max ? max : value;
        }

        private static OccupationInfo Make(string name, int wealthBias, float cashFactor, int hungerBias)
        {
            return new OccupationInfo
            {
                Name = name,
                WealthBias = wealthBias,
                CashFactor = cashFactor,
                HungerBias = hungerBias
            };
        }
    }
}
