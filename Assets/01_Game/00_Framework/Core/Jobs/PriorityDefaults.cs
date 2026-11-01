// Rule-6 skill-based priority defaults and the explicit player presets (never writes a priority 1).
using System;
using System.Collections.Generic;

namespace Zombera.Jobs
{
    public static class PriorityDefaults
    {
        private const int TopRankCount = 2;
        private const int TopRankMinLevel = 20;
        private const int SkilledMinLevel = 10;
        private const int MedicMinLevel = 10;

        // Full 11-column rows in JobColumns order:
        // Guard, Patrol, Medic, Construct, Repair, Landscape, Craft, Cook, Haul, Scavenge, Farm.
        private static readonly byte[] BuilderRow = { 3, 3, 0, 2, 2, 3, 4, 4, 3, 4, 4 };
        private static readonly byte[] ScavengerRow = { 3, 3, 0, 4, 4, 4, 4, 4, 3, 2, 4 };
        private static readonly byte[] GuardRow = { 2, 2, 0, 4, 4, 4, 4, 4, 3, 4, 4 };
        private static readonly byte[] MedicRow = { 3, 3, 2, 4, 4, 4, 4, 4, 3, 4, 4 };
        private static readonly byte[] AllRounderRow = { 3, 3, 3, 3, 3, 3, 3, 3, 3, 3, 3 };

        public static void Generate(IJobWorker member, IReadOnlyList<IJobWorker> squad, MemberJobProfile into)
        {
            if (member == null || into == null)
            {
                return;
            }

            into.LastPreset = (byte)JobPreset.Suggested;
            if (member.IsPlayerLeader)
            {
                WriteLeaderRow(into);
                return;
            }

            for (var column = 0; column < JobColumns.Count; column++)
            {
                if (into.IsPlayerSet(column))
                {
                    continue;
                }

                into.SetGenerated(column, ValueFor(member, squad, column));
            }
        }

        public static void ApplyPreset(JobPreset preset, MemberJobProfile into) =>
            ApplyPreset(preset, null, null, into);

        public static void ApplyPreset(
            JobPreset preset,
            IJobWorker member,
            IReadOnlyList<IJobWorker> squad,
            MemberJobProfile into)
        {
            if (into == null)
            {
                return;
            }

            into.LastPreset = (byte)preset;
            if (preset == JobPreset.Suggested)
            {
                Generate(member, squad, into);
                return;
            }

            var row = RowFor(preset);
            for (var column = 0; column < JobColumns.Count; column++)
            {
                into.SetGenerated(column, row[column]);
            }
        }

        private static void WriteLeaderRow(MemberJobProfile into)
        {
            for (var column = 0; column < JobColumns.Count; column++)
            {
                if (!into.IsPlayerSet(column))
                {
                    into.SetGenerated(column, 0);
                }
            }
        }

        private static byte ValueFor(IJobWorker member, IReadOnlyList<IJobWorker> squad, int column)
        {
            var columnId = JobColumns.IdAt(column);
            if (columnId == JobColumns.Guard || columnId == JobColumns.Patrol)
            {
                return 3;
            }

            var skillKey = JobColumns.SkillKeyAt(column);
            var level = member.LevelOf(skillKey);
            var topRanked = level >= TopRankMinLevel && IsTopRanked(member, squad, skillKey, level);
            return ValueForLevel(columnId, level, topRanked);
        }

        /// <summary>
        ///     The value a new member with no level in the column's skill would be generated with. Used for
        ///     a column an older save predates, so it arrives switched on at its normal default instead of Off.
        /// </summary>
        public static byte DefaultForUnskilled(int column) =>
            ValueForLevel(JobColumns.IdAt(column), 0, false);

        private static byte ValueForLevel(string columnId, int level, bool topRanked)
        {
            if (string.IsNullOrEmpty(columnId))
            {
                return 0;
            }

            if (columnId == JobColumns.Guard || columnId == JobColumns.Patrol)
            {
                return 3;
            }

            if (columnId == JobColumns.Medic && level < MedicMinLevel)
            {
                return 0;
            }

            if (topRanked)
            {
                return 2;
            }

            return level >= SkilledMinLevel ? (byte)3 : (byte)4;
        }

        private static bool IsTopRanked(
            IJobWorker member,
            IReadOnlyList<IJobWorker> squad,
            string skillKey,
            int memberLevel)
        {
            var count = squad?.Count ?? 0;
            var better = 0;
            for (var i = 0; i < count; i++)
            {
                var other = squad[i];
                if (other == null || other.IsPlayerLeader || other.WorkerId == member.WorkerId)
                {
                    continue;
                }

                var otherLevel = other.LevelOf(skillKey);
                if (otherLevel > memberLevel ||
                    (otherLevel == memberLevel && other.WorkerId < member.WorkerId))
                {
                    better++;
                }
            }

            return better < TopRankCount;
        }

        private static byte[] RowFor(JobPreset preset)
        {
            switch (preset)
            {
                case JobPreset.Builder: return BuilderRow;
                case JobPreset.Scavenger: return ScavengerRow;
                case JobPreset.Guard: return GuardRow;
                case JobPreset.Medic: return MedicRow;
                default: return AllRounderRow;
            }
        }
    }
}
