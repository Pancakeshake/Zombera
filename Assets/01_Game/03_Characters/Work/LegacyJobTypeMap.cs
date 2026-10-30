// Legacy bridge: the six live WorkJobType rows map onto v1 type ids, columns and skills.
// New code never switches on WorkJobType; this table is the only place that does.
// The Looting row stays for the legacy profile UI/migration only: containers now post "search", so the
// poster never emits "loot", but an old saved profile still carries a Looting priority for Scavenge.
using Zombera.Jobs;

namespace Zombera.Characters.Work
{
    public static class LegacyJobTypeMap
    {
        public static readonly WorkJobType[] All =
        {
            WorkJobType.Looting,
            WorkJobType.Mining,
            WorkJobType.Building,
            WorkJobType.Guarding,
            WorkJobType.Cooking,
            WorkJobType.Crafting
        };

        private static readonly string[] TypeIds =
        {
            "loot",      // Looting
            "landscape", // Mining
            "build",     // Building
            "guard",     // Guarding
            "cook",      // Cooking (reserved: no poster yet)
            "craft"      // Crafting
        };

        private static readonly string[] ColumnIds =
        {
            JobColumns.Scavenge,
            JobColumns.Landscape,
            JobColumns.Construct,
            JobColumns.Guard,
            JobColumns.Cook,
            JobColumns.Craft
        };

        public static string TypeIdOf(WorkJobType jobType)
        {
            var index = (int)jobType;
            return (uint)index < TypeIds.Length ? TypeIds[index] : null;
        }

        public static string ColumnIdOf(WorkJobType jobType)
        {
            var index = (int)jobType;
            return (uint)index < ColumnIds.Length ? ColumnIds[index] : null;
        }

        public static int ColumnIndexOf(WorkJobType jobType) => JobColumns.IndexOf(ColumnIdOf(jobType));

        public static string SkillKeyOf(WorkJobType jobType) => JobColumns.SkillKeyOf(ColumnIdOf(jobType));

        // Maps a board column back to the legacy row so the current Jobs tab keeps rendering.
        public static bool TryGetJobType(int columnIndex, out WorkJobType jobType)
        {
            for (var i = 0; i < All.Length; i++)
            {
                if (JobColumns.IndexOf(ColumnIdOf(All[i])) == columnIndex)
                {
                    jobType = All[i];
                    return true;
                }
            }

            jobType = default;
            return false;
        }
    }
}
