// Scope: tier ids for the sub-groups inside a faction (PLAN §11c); used as rank stat-band keys.
using System;

namespace Zombera.Factions
{
    /// <summary>
    /// A tier is a sub-group inside a faction and the key for rank stat bands (PLAN §11c).
    /// The ORDER of this list is persisted as a byte index by Population: append only; never reorder
    /// or remove, because the index is stored.
    /// </summary>
    public static class FactionTierIds
    {
        public const string BanditAmateur = "bandit.amateur";
        public const string BanditThug = "bandit.thug";
        public const string BanditRaider = "bandit.raider";
        public const string BanditWarband = "bandit.warband";
        public const string PoliceOfficer = "police.officer";
        public const string GovernmentArmy = "government.army";
        public const string GovernmentSpecOps = "government.specops";
        public const string SurvivorDeserter = "survivor.deserter";
        public const string IronhavenResident = "ironhaven.resident";
        public const string IronhavenGuard = "ironhaven.guard";
        public const string SurvivorGroup = "survivor.group";

        private static readonly string[] _all =
        {
            BanditAmateur,
            BanditThug,
            BanditRaider,
            BanditWarband,
            PoliceOfficer,
            GovernmentArmy,
            GovernmentSpecOps,
            SurvivorDeserter,
            IronhavenResident,
            IronhavenGuard,
            SurvivorGroup
        };

        /// <summary>Number of known tier ids; lets callers iterate the list without exposing the backing array.</summary>
        public static int Count
        {
            get { return _all.Length; }
        }

        /// <summary>Known tier id at <paramref name="index"/>; null when the index is out of range.</summary>
        public static string At(int index)
        {
            if (index < 0 || index >= _all.Length)
            {
                return null;
            }

            return _all[index];
        }

        /// <summary>Index of <paramref name="tierId"/> in the persisted order (ordinal); -1 when null or unknown.</summary>
        public static int IndexOf(string tierId)
        {
            if (string.IsNullOrEmpty(tierId))
            {
                return -1;
            }

            for (int i = 0; i < _all.Length; i++)
            {
                if (string.Equals(_all[i], tierId, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>True when <paramref name="tierId"/> is one of the known tier ids (ordinal, case-sensitive).</summary>
        public static bool IsKnown(string tierId)
        {
            if (string.IsNullOrEmpty(tierId))
            {
                return false;
            }

            for (int i = 0; i < _all.Length; i++)
            {
                if (string.Equals(_all[i], tierId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
