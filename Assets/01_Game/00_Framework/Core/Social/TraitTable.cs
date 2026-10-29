// The 20 personality traits: 8 exclusive pairs + 4 free traits. Trait masks keep the check path allocation-free.
using System;

namespace Zombera.Social
{
    public static class TraitTable
    {
        public const int ProfileTraitCount = 3;
        public const int TraitCount = 20;

        private static readonly string[] Names =
        {
            "brave", "cowardly",
            "greedy", "generous",
            "suspicious", "trusting",
            "flirtatious", "shy",
            "hot-headed", "calm",
            "kind", "cruel",
            "talkative", "quiet",
            "proud", "humble",
            "pious", "cynical", "loyal", "opportunist"
        };

        /// <summary>Index of the opposing half of an exclusive pair, or -1 for a free trait.</summary>
        private static readonly int[] ExclusivePartner =
        {
            1, 0, 3, 2, 5, 4, 7, 6, 9, 8, 11, 10, 13, 12, 15, 14,
            -1, -1, -1, -1
        };

        public static int Count
        {
            get { return TraitCount; }
        }

        public static string NameOf(int index)
        {
            return index >= 0 && index < TraitCount ? Names[index] : null;
        }

        public static int IndexOf(string name)
        {
            if (name == null)
            {
                return -1;
            }

            for (int i = 0; i < TraitCount; i++)
            {
                if (string.Equals(Names[i], name, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        public static bool IsValidTrait(string name)
        {
            return IndexOf(name) >= 0;
        }

        public static int PartnerOf(int index)
        {
            return index >= 0 && index < TraitCount ? ExclusivePartner[index] : -1;
        }

        public static bool AreExclusive(int a, int b)
        {
            return a >= 0 && ExclusivePartner[a] == b;
        }

        /// <summary>
        /// True only when both names are known traits and they are the two halves of a pair. An unknown or
        /// null second name is never exclusive with anything (a free trait's partner index is -1, which an
        /// unknown name also resolves to, so the partner must be checked before comparing).
        /// </summary>
        public static bool AreExclusive(string a, string b)
        {
            int indexA = IndexOf(a);
            if (indexA < 0)
            {
                return false;
            }

            int partner = ExclusivePartner[indexA];
            return partner >= 0 && IndexOf(b) == partner;
        }

        public static bool HasExclusivePair(int mask)
        {
            for (int i = 0; i < TraitCount; i++)
            {
                if ((mask & (1 << i)) == 0)
                {
                    continue;
                }

                int partner = ExclusivePartner[i];
                if (partner >= 0 && (mask & (1 << partner)) != 0)
                {
                    return true;
                }
            }

            return false;
        }

        public static int MaskOf(string[] traits)
        {
            int mask = 0;
            if (traits == null)
            {
                return mask;
            }

            for (int i = 0; i < traits.Length; i++)
            {
                int index = IndexOf(traits[i]);
                if (index >= 0)
                {
                    mask |= 1 << index;
                }
            }

            return mask;
        }

        public static bool Has(int mask, int traitIndex)
        {
            return traitIndex >= 0 && traitIndex < TraitCount && (mask & (1 << traitIndex)) != 0;
        }

        public static string[] AllNames()
        {
            var copy = new string[TraitCount];
            Array.Copy(Names, copy, TraitCount);
            return copy;
        }
    }
}
