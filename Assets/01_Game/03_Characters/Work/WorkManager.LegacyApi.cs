// Legacy priority API shim for the current Jobs tab (retires with P3's grid). Reads/writes an attached
// MemberJobProfile through LegacyJobTypeMap + JobSaveMigration: 1-9 on the surface, 1-4 in the board.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkManager
    {
        public IReadOnlyDictionary<string, WorkAssignmentProfile> Profiles => _profiles;

        public WorkAssignmentProfile GetOrCreateProfile(SquadMember member)
        {
            if (member == null)
            {
                return null;
            }

            member.RefreshReferences();
            var memberId = member.MemberId;
            if (string.IsNullOrWhiteSpace(memberId))
            {
                return null;
            }

            if (_profiles.TryGetValue(memberId, out var existing))
            {
                if (existing.MemberProfile == null)
                {
                    AttachBoardProfile(member, existing);
                }

                return existing;
            }

            var profile = new WorkAssignmentProfile { memberId = memberId };
            AttachBoardProfile(member, profile);
            _profiles[memberId] = profile;
            return profile;
        }

        private void AttachBoardProfile(SquadMember member, WorkAssignmentProfile profile)
        {
            if (_board == null || !_factsByMember.TryGetValue(member, out var facts))
            {
                return;
            }

            var memberProfile = _board.Profiles.GetOrCreate(facts.WorkerId, facts.SaveKey);
            profile.Attach(memberProfile, NotifyChanged);
        }

        public WorkPriorityLevel GetPriority(SquadMember member, WorkJobType jobType) =>
            GetOrCreateProfile(member)?.GetPriority(jobType) ?? WorkPriorityLevel.Off;

        public void SetPriority(SquadMember member, WorkJobType jobType, WorkPriorityLevel level)
        {
            var profile = GetOrCreateProfile(member);
            if (profile != null)
            {
                profile.SetPriority(jobType, level);
            }
        }

        public void ApplyProfileToAll(WorkAssignmentProfile template)
        {
            if (template == null)
            {
                return;
            }

            _suppressNotify = true;
            foreach (var pair in _profiles)
            {
                if (pair.Value != null)
                {
                    CopyPriorities(template, pair.Value);
                }
            }

            _suppressNotify = false;
            NotifyChanged();
        }

        public void ResetProfileToDefaults(SquadMember member)
        {
            if (member == null)
            {
                return;
            }

            member.RefreshReferences();
            var memberId = member.MemberId;
            if (string.IsNullOrWhiteSpace(memberId) || _board == null ||
                !_factsByMember.TryGetValue(member, out var facts))
            {
                return;
            }

            var memberProfile = _board.Profiles.GetOrCreate(facts.WorkerId, facts.SaveKey);
            // "Reset to suggested" is an explicit player action: drop the old player-set bits first.
            memberProfile.PlayerSetMask = 0;
            PriorityDefaults.Generate(facts, _rosterWorkers, memberProfile);
            var shim = new WorkAssignmentProfile { memberId = memberId };
            shim.Attach(memberProfile, NotifyChanged);
            _profiles[memberId] = shim;
            NotifyChanged();
        }

        public List<WorkAssignmentProfile> CaptureProfiles()
        {
            for (var i = 0; i < _rosterWorkers.Count; i++)
            {
                if (_rosterWorkers[i] is SquadWorkerFacts facts)
                {
                    GetOrCreateProfile(facts.Member);
                }
            }

            var output = new List<WorkAssignmentProfile>(_profiles.Count);
            foreach (var pair in _profiles)
            {
                output.Add(pair.Value);
            }

            return output;
        }

        public void RestoreProfiles(IReadOnlyList<WorkAssignmentProfile> profiles, bool manualEnabled)
        {
            ImportLegacyProfiles(profiles, manualEnabled);
            manualPrioritiesEnabled = manualEnabled;
            NotifyChanged();
        }

        /// <summary>Retired: the board scheduler decides now. Kept so older call sites keep compiling.</summary>
        public bool TryAssignNextTask(SquadMember member, out WorkTaskDescriptor assignedTask)
        {
            _ = member;
            assignedTask = default;
            return false;
        }

        /// <summary>Retired: the board owns task state.</summary>
        public void MarkTaskInProgress(string memberId)
        {
            _ = memberId;
        }

        /// <summary>Retired: the board owns task state.</summary>
        public void CompleteTask(string memberId, string taskId, bool failed = false)
        {
            _ = memberId;
            _ = taskId;
            _ = failed;
        }

        // Read-only compatibility projection for JobsTabMemberCardBuilder's status line.
        public bool TryGetActiveTask(string memberId, out WorkTaskDescriptor task)
        {
            task = default;
            if (string.IsNullOrEmpty(memberId) || _board == null || !SquadManager.HasInstance)
            {
                return false;
            }

            var members = SquadManager.Instance.SquadMembers;
            for (var i = 0; i < members.Count; i++)
            {
                var member = members[i];
                if (member == null || !string.Equals(member.MemberId, memberId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!_factsByMember.TryGetValue(member, out var facts) ||
                    !_board.TryGetClaim(facts.WorkerId, out var claim) ||
                    !_board.TryGetJob(claim.Id, out var view))
                {
                    return false;
                }

                task = new WorkTaskDescriptor(
                    "job:" + claim.Id.Value,
                    LegacyTypeOf(view.TypeId),
                    new Vector3(claim.WorkPoint.X, 0f, claim.WorkPoint.Z));
                task.state = view.State == JobState.InProgress || view.State == JobState.Reserved
                    ? WorkTaskState.InProgress
                    : WorkTaskState.Available;
                return true;
            }

            return false;
        }

        public static bool CanMemberPerformJob(SquadMember member, WorkJobType jobType)
        {
            if (member == null || member.GetComponent<NavMeshAgent>() == null)
            {
                return false;
            }

            return jobType switch
            {
                WorkJobType.Building => true,
                WorkJobType.Looting => member.Unit?.Inventory != null,
                WorkJobType.Crafting => member.Unit?.Inventory != null,
                _ => false
            };
        }

        private static WorkJobType LegacyTypeOf(string typeId)
        {
            var column = JobColumns.IndexOf(JobColumns.ColumnOfType(typeId));
            return LegacyJobTypeMap.TryGetJobType(column, out var jobType) ? jobType : WorkJobType.Looting;
        }

        private static void CopyPriorities(WorkAssignmentProfile source, WorkAssignmentProfile destination)
        {
            var jobTypes = LegacyJobTypeMap.All;
            for (var i = 0; i < jobTypes.Length; i++)
            {
                destination.SetPriority(jobTypes[i], source.GetPriority(jobTypes[i]));
            }
        }
    }
}
