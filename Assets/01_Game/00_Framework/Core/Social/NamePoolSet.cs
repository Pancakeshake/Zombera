// Injected name pools: the host passes the existing first-name arrays; surnames/nicknames default to the core pools.
using System;

namespace Zombera.Social
{
    public sealed class NamePoolSet
    {
        public readonly string[] MaleFirstNames;
        public readonly string[] FemaleFirstNames;
        public readonly string[] Surnames;
        public readonly string[] Nicknames;

        public NamePoolSet(string[] maleFirstNames, string[] femaleFirstNames)
            : this(maleFirstNames, femaleFirstNames, SurnamePool.All, NicknamePool.All)
        {
        }

        public NamePoolSet(string[] maleFirstNames, string[] femaleFirstNames, string[] surnames, string[] nicknames)
        {
            if (maleFirstNames == null || maleFirstNames.Length == 0)
            {
                throw new ArgumentException("At least one male first name is required.", nameof(maleFirstNames));
            }

            if (femaleFirstNames == null || femaleFirstNames.Length == 0)
            {
                throw new ArgumentException("At least one female first name is required.", nameof(femaleFirstNames));
            }

            if (surnames == null || surnames.Length == 0)
            {
                throw new ArgumentException("At least one surname is required.", nameof(surnames));
            }

            MaleFirstNames = maleFirstNames;
            FemaleFirstNames = femaleFirstNames;
            Surnames = surnames;
            Nicknames = nicknames ?? new string[0];
        }

        public string[] FirstNamesFor(NpcSex sex)
        {
            return sex == NpcSex.Female ? FemaleFirstNames : MaleFirstNames;
        }

        public string PickFirstName(NpcSex sex, ISocialRandom random)
        {
            string[] pool = FirstNamesFor(sex);
            int index = PickIndex(random, pool.Length);
            return pool[index];
        }

        public string PickSurname(ISocialRandom random)
        {
            return Surnames[PickIndex(random, Surnames.Length)];
        }

        /// <summary>% of calls that yield a nickname; a nickname that equals the first name is skipped.</summary>
        public string PickNickname(ISocialRandom random, string firstName, int percentChance)
        {
            if (Nicknames.Length == 0 || PickIndex(random, 100) >= percentChance)
            {
                return null;
            }

            int start = PickIndex(random, Nicknames.Length);
            for (int step = 0; step < Nicknames.Length; step++)
            {
                string candidate = Nicknames[(start + step) % Nicknames.Length];
                if (!string.Equals(candidate, firstName, StringComparison.Ordinal))
                {
                    return candidate;
                }
            }

            return null;
        }

        private static int PickIndex(ISocialRandom random, int count)
        {
            if (count <= 1)
            {
                return 0;
            }

            int index = (int)(random.NextFloat01() * count);
            if (index < 0)
            {
                index = 0;
            }

            return index >= count ? count - 1 : index;
        }
    }
}
