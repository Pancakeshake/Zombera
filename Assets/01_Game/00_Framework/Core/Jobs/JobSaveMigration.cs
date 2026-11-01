// Legacy save migration: the 1-9 priority scale and the six live WorkJobType rows to the v1 grid.
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public readonly struct LegacyProfileMigration
    {
        public readonly byte[] Priorities;
        public readonly ushort FilledMask;
        public readonly ushort PlayerSetMask;

        public LegacyProfileMigration(byte[] priorities, ushort filledMask, ushort playerSetMask)
        {
            Priorities = priorities;
            FilledMask = filledMask;
            PlayerSetMask = playerSetMask;
        }

        // Writes the columns the legacy save supplied, plus Farm's default: the legacy scale predates
        // that column, and leaving it 0 would turn farming off for good.
        public ushort ApplyTo(MemberJobProfile into)
        {
            if (into == null)
            {
                return FilledMask;
            }

            for (var column = 0; column < JobColumns.Count; column++)
            {
                if ((FilledMask & (1 << column)) == 0)
                {
                    if (column == JobColumns.FarmIndex)
                    {
                        into.SetGenerated(column, PriorityDefaults.DefaultForUnskilled(column));
                    }

                    continue;
                }

                if ((PlayerSetMask & (1 << column)) != 0)
                {
                    into.SetByPlayer(column, Priorities[column]);
                }
                else
                {
                    into.SetGenerated(column, Priorities[column]);
                }
            }

            return FilledMask;
        }
    }

    public static class JobSaveMigration
    {
        public static JobPriority MigrateLegacyPriority(int legacy)
        {
            switch (legacy)
            {
                case 0: return JobPriority.Off;
                case 1:
                case 2: return JobPriority.P1;
                case 3:
                case 4: return JobPriority.P2;
                case 5:
                case 6: return JobPriority.P3;
                case 7:
                case 8:
                case 9: return JobPriority.P4;
                default: return JobPriority.Off;
            }
        }

        // The legacy manualPrioritiesEnabled flag off means Simple (ticks); on keeps today's Numbers grid.
        public static PriorityMode ModeForLegacyFlag(bool manualPrioritiesEnabled) =>
            manualPrioritiesEnabled ? PriorityMode.Numbers : PriorityMode.Simple;

        // Legacy rows have no per-member mode, so the wrapper flag decides it for every imported profile.
        public static void ApplyLegacyMode(IReadOnlyList<MemberJobProfile> profiles, bool manualPrioritiesEnabled)
        {
            if (profiles == null)
            {
                return;
            }

            var mode = ModeForLegacyFlag(manualPrioritiesEnabled);
            for (var i = 0; i < profiles.Count; i++)
            {
                if (profiles[i] != null)
                {
                    profiles[i].Mode = mode;
                }
            }
        }

        // Live WorkJobType order: Looting, Mining, Building, Guarding, Cooking, Crafting.
        public static LegacyProfileMigration MigrateLegacyProfile(
            int[] legacySixPriorities,
            string[] legacyJobTypeNames)
        {
            var priorities = new byte[JobColumns.Count];
            ushort mask = 0;
            FillLegacy(legacySixPriorities, legacyJobTypeNames, priorities, ref mask);
            if ((mask & (1 << JobColumns.FarmIndex)) == 0)
            {
                priorities[JobColumns.FarmIndex] = PriorityDefaults.DefaultForUnskilled(JobColumns.FarmIndex);
            }

            return new LegacyProfileMigration(priorities, mask, PlayerSetMaskOf(priorities, mask));
        }

        // Overload for callers that want the mask and the produced 11-column row.
        public static ushort MigrateLegacyProfile(
            int[] legacySixPriorities,
            string[] legacyJobTypeNames,
            out byte[] priorities)
        {
            var migration = MigrateLegacyProfile(legacySixPriorities, legacyJobTypeNames);
            priorities = migration.Priorities;
            return migration.FilledMask;
        }

        // Overload for callers that already own the target row; returns the filled-column mask.
        public static ushort MigrateLegacyProfile(
            int[] legacySixPriorities,
            string[] legacyJobTypeNames,
            MemberJobProfile into) =>
            MigrateLegacyProfile(legacySixPriorities, legacyJobTypeNames).ApplyTo(into);

        public static int ColumnOfLegacyName(string legacyName)
        {
            switch (legacyName)
            {
                case "Looting": return JobColumns.ScavengeIndex;
                case "Mining": return JobColumns.LandscapeIndex;
                case "Building": return JobColumns.ConstructIndex;
                case "Guarding": return JobColumns.GuardIndex;
                case "Cooking": return JobColumns.CookIndex;
                case "Crafting": return JobColumns.CraftIndex;
                default: return -1;
            }
        }

        private static ushort PlayerSetMaskOf(byte[] priorities, ushort filledMask)
        {
            ushort playerSet = 0;
            for (var column = 0; column < JobColumns.Count; column++)
            {
                // Migrated 1s were player-set in the old UI and must keep that flag.
                if ((filledMask & (1 << column)) != 0 && priorities[column] == 1)
                {
                    playerSet |= (ushort)(1 << column);
                }
            }

            return playerSet;
        }

        private static void FillLegacy(
            int[] legacySixPriorities,
            string[] legacyJobTypeNames,
            byte[] priorities,
            ref ushort mask)
        {
            if (legacySixPriorities == null)
            {
                return;
            }

            var count = legacySixPriorities.Length;
            if (legacyJobTypeNames != null && legacyJobTypeNames.Length < count)
            {
                count = legacyJobTypeNames.Length;
            }

            for (var i = 0; i < count; i++)
            {
                var column = ColumnOfLegacyName(LegacyNameAt(legacyJobTypeNames, i));
                if (column < 0)
                {
                    continue;
                }

                priorities[column] = (byte)MigrateLegacyPriority(legacySixPriorities[i]);
                mask |= (ushort)(1 << column);
            }
        }

        private static string LegacyNameAt(string[] names, int index)
        {
            if (names != null && index < names.Length)
            {
                return names[index];
            }

            switch (index)
            {
                case 0: return "Looting";
                case 1: return "Mining";
                case 2: return "Building";
                case 3: return "Guarding";
                case 4: return "Cooking";
                case 5: return "Crafting";
                default: return null;
            }
        }
    }
}
