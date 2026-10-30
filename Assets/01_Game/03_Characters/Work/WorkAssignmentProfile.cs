using System;
using Zombera.Jobs;

namespace Zombera.Characters.Work
{
    /// <summary>
    ///     Legacy priority row kept only so the current Jobs tab and version-0 saves keep working.
    ///     When attached to a <see cref="MemberJobProfile" /> it is a live 1-9 view over the 1-4 board profile:
    ///     reads show 1/3/5/7 and writes migrate 1-9 onto 1-4 (<see cref="JobSaveMigration.MigrateLegacyPriority" />).
    ///     Retires with the Jobs tab when P3 ships the grid.
    /// </summary>
    [Serializable]
    public sealed class WorkAssignmentProfile
    {
        public string memberId = string.Empty;
        public int lootingPriority;
        public int miningPriority;
        public int buildingPriority;
        public int guardingPriority;
        public int cookingPriority;
        public int craftingPriority;

        [NonSerialized] private MemberJobProfile _profile;
        [NonSerialized] private Action _changed;

        public MemberJobProfile MemberProfile => _profile;

        internal void Attach(MemberJobProfile profile, Action changed)
        {
            _profile = profile;
            _changed = changed;
            if (profile == null)
            {
                return;
            }

            // Keep the serialized legacy fields truthful for an older reader of memberProfiles.
            var jobTypes = LegacyJobTypeMap.All;
            for (var i = 0; i < jobTypes.Length; i++)
            {
                SetRaw(jobTypes[i], (int)DisplayOf(profile.Effective(LegacyJobTypeMap.ColumnIndexOf(jobTypes[i]))));
            }
        }

        public WorkPriorityLevel GetPriority(WorkJobType jobType)
        {
            if (_profile != null)
            {
                return DisplayOf(_profile.Effective(LegacyJobTypeMap.ColumnIndexOf(jobType)));
            }

            return (WorkPriorityLevel)GetRaw(jobType);
        }

        public void SetPriority(WorkJobType jobType, WorkPriorityLevel level)
        {
            SetRaw(jobType, (int)level);
            WriteThrough(jobType, level);
            _changed?.Invoke();
        }

        public WorkPriorityLevel CyclePriority(WorkJobType jobType)
        {
            var current = GetPriority(jobType);
            var next = current switch
            {
                WorkPriorityLevel.Off => WorkPriorityLevel.Priority9,
                WorkPriorityLevel.Priority9 => WorkPriorityLevel.Priority8,
                WorkPriorityLevel.Priority8 => WorkPriorityLevel.Priority7,
                WorkPriorityLevel.Priority7 => WorkPriorityLevel.Priority6,
                WorkPriorityLevel.Priority6 => WorkPriorityLevel.Priority5,
                WorkPriorityLevel.Priority5 => WorkPriorityLevel.Priority4,
                WorkPriorityLevel.Priority4 => WorkPriorityLevel.Priority3,
                WorkPriorityLevel.Priority3 => WorkPriorityLevel.Priority2,
                WorkPriorityLevel.Priority2 => WorkPriorityLevel.Priority1,
                _ => WorkPriorityLevel.Off
            };

            SetPriority(jobType, next);
            return next;
        }

        public static WorkAssignmentProfile CreateDefault(string memberId)
        {
            var profile = new WorkAssignmentProfile { memberId = memberId };
            profile.SetPriority(WorkJobType.Building, WorkPriorityLevel.Priority3);
            return profile;
        }

        public void ApplyPreset(WorkPriorityPreset preset)
        {
            SetAll(WorkPriorityLevel.Off);

            switch (preset)
            {
                case WorkPriorityPreset.Builder:
                    SetPriority(WorkJobType.Building, WorkPriorityLevel.Priority1);
                    SetPriority(WorkJobType.Mining, WorkPriorityLevel.Priority2);
                    SetPriority(WorkJobType.Crafting, WorkPriorityLevel.Priority4);
                    break;
                case WorkPriorityPreset.Crafter:
                    SetPriority(WorkJobType.Crafting, WorkPriorityLevel.Priority1);
                    SetPriority(WorkJobType.Cooking, WorkPriorityLevel.Priority2);
                    SetPriority(WorkJobType.Building, WorkPriorityLevel.Priority4);
                    break;
                case WorkPriorityPreset.Scavenger:
                    SetPriority(WorkJobType.Looting, WorkPriorityLevel.Priority1);
                    SetPriority(WorkJobType.Guarding, WorkPriorityLevel.Priority3);
                    break;
                case WorkPriorityPreset.Guard:
                    SetPriority(WorkJobType.Guarding, WorkPriorityLevel.Priority1);
                    SetPriority(WorkJobType.Looting, WorkPriorityLevel.Priority4);
                    break;
                case WorkPriorityPreset.Balanced:
                    SetPriority(WorkJobType.Looting, WorkPriorityLevel.Priority3);
                    SetPriority(WorkJobType.Building, WorkPriorityLevel.Priority3);
                    SetPriority(WorkJobType.Guarding, WorkPriorityLevel.Priority3);
                    SetPriority(WorkJobType.Crafting, WorkPriorityLevel.Priority4);
                    SetPriority(WorkJobType.Cooking, WorkPriorityLevel.Priority4);
                    break;
            }
        }

        private void SetAll(WorkPriorityLevel level)
        {
            var jobTypes = LegacyJobTypeMap.All;
            for (var i = 0; i < jobTypes.Length; i++)
            {
                SetPriority(jobTypes[i], level);
            }
        }

        private void WriteThrough(WorkJobType jobType, WorkPriorityLevel level)
        {
            if (_profile == null)
            {
                return;
            }

            var column = LegacyJobTypeMap.ColumnIndexOf(jobType);
            if (column < 0)
            {
                return;
            }

            _profile.SetByPlayer(column, (int)JobSaveMigration.MigrateLegacyPriority((int)level));
        }

        private static WorkPriorityLevel DisplayOf(int effective)
        {
            switch (effective)
            {
                case 1: return WorkPriorityLevel.Priority1;
                case 2: return WorkPriorityLevel.Priority3;
                case 3: return WorkPriorityLevel.Priority5;
                case 4: return WorkPriorityLevel.Priority7;
                default: return WorkPriorityLevel.Off;
            }
        }

        private int GetRaw(WorkJobType jobType)
        {
            return jobType switch
            {
                WorkJobType.Looting => lootingPriority,
                WorkJobType.Mining => miningPriority,
                WorkJobType.Building => buildingPriority,
                WorkJobType.Guarding => guardingPriority,
                WorkJobType.Cooking => cookingPriority,
                WorkJobType.Crafting => craftingPriority,
                _ => 0
            };
        }

        private void SetRaw(WorkJobType jobType, int value)
        {
            switch (jobType)
            {
                case WorkJobType.Looting: lootingPriority = value; break;
                case WorkJobType.Mining: miningPriority = value; break;
                case WorkJobType.Building: buildingPriority = value; break;
                case WorkJobType.Guarding: guardingPriority = value; break;
                case WorkJobType.Cooking: cookingPriority = value; break;
                case WorkJobType.Crafting: craftingPriority = value; break;
            }
        }
    }
}
